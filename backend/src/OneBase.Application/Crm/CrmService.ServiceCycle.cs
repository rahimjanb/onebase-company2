using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// Полный цикл сервисной заявки: диагноз и решение по гарантии, запчасти карточками склада (по артикулу, без дублей номенклатуры), передача на
/// склад и в снабжение (резерв имеющегося, закупка недостающего — заявкой снабжения без согласования), выдача из резерва заявки — гарантийная
/// (WR-, с себестоимостью) или продажей клиенту (SL- и SHP-, цены из согласованного КП, после предоплаты), возврат (RT-; по платной — с
/// исправлением продажи), «ремонт завершён», выполнение с проверками (платная — продажа услуг), отмена (деньги — авансом или к возврату) и
/// возврат в работу. Каждое действие — одна запись в базе (склад, продажа, заявка снабжения, статус и история заявки вместе) внутри повтора
/// при одновременном изменении; действия со складом принимают ключ повтора формы. Статус после действия вычисляет ServiceFlow (ServiceTicketSync).
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Единица новой карточки запчасти, заведённой из заявки.</summary>
    private const string PieceUnit = "шт";

    private DateTimeOffset ServiceNow => clock.GetUtcNow();

    private static string PartLabel(CrmServicePart p) => p.Article is { } a ? $"{a} {p.Name}" : p.Name;

    private static string Qty(decimal q) => ProcurementRules.Quantity(q);

    /// <summary>Артикул для сравнения: заглавные буквы и цифры без пробелов, дефисов, точек и косых.</summary>
    public static string ArticleKeyOf(string? article) => new((article ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static void RequireDiagnosed(CrmServiceTicket t)
    {
        if (t.DiagnosedAt is null || t.Warranty is null)
        {
            throw new FieldConflictException("Сначала запишите диагноз и решение по гарантии.");
        }
    }

    private async Task<CrmServicePart> TicketPartAsync(Guid id, CancellationToken ct) =>
        await db.CrmServiceParts.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Запчасть не найдена.");

    private async Task<string> ClientNameAsync(Guid clientId, CancellationToken ct) =>
        await db.CrmClients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.Name).FirstAsync(ct);

    // ---------- Диагноз ----------

    /// <summary>
    /// Диагноз (причина неисправности), нужные работы и решение по гарантии. Гарантийный случай бесплатен для клиента: стоимость выездов для
    /// клиента должна быть пустой, цены запчастей обнуляются. Решение не меняется, если запчасти уже выданы.
    /// </summary>
    public Task SetDiagnosisAsync(ServiceContext ctx, Guid id, ServiceDiagnosisInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await EditableTicketAsync(ctx, id, ct);
        var diagnosis = Required(input.Diagnosis, 4000, "Диагноз (причина неисправности)");
        var work = Text(input.RequiredWork, 4000, "Какие работы нужны");
        var warranty = input.Warranty ?? throw new FieldValidationException("Укажите, гарантийный ли это случай.");
        if (input.RepairPrice is < 0 or >= MaxValue || (input.RepairPrice is { } rp && decimal.Round(rp, 2) != rp))
        {
            throw new FieldValidationException("Стоимость работ — не меньше нуля, не больше двух знаков после запятой.");
        }

        if (warranty && input.RepairPrice > 0)
        {
            throw new FieldValidationException("Гарантийный случай бесплатен для клиента — стоимость работ для клиента не указывается.");
        }

        await ApplyWarrantyAsync(t, warranty, ct);
        var repair = warranty || input.RepairPrice is null or 0 ? null : input.RepairPrice;
        var repriced = !warranty && repair != t.RepairPrice;
        var first = t.DiagnosedAt is null;
        (t.Diagnosis, t.RequiredWork, t.DiagnosedAt, t.DiagnosedById, t.RepairPrice) = (diagnosis, work, ServiceNow, ctx.UserId, repair);
        var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
        var issued = ServiceTicketSync.ActiveQuote(quotes) is { Status: CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted } q ? q : null;
        serviceSync.Event(t.Id, CrmServiceEventKind.Diagnosis, ctx.UserId,
            $"{(first ? "Диагностика" : "Диагноз изменён")}: {diagnosis}{(work is null ? "" : $". Нужно: {work}")}. "
            + (warranty ? "Гарантийный случай — бесплатно для клиента" : $"Платный ремонт{(repair is { } r ? $", работы — {ProcurementRules.Money(r)} сум" : "")}")
            + (repriced && issued is not null ? $". КП № {issued.Number} выставлено по прежней стоимости работ — соберите новую редакцию КП" : ""));
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.ticket.diagnosis", t.Id, new { t.Number, warranty });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>Гарантийный случай: в проведённых выездах не должно быть стоимости для клиента.</summary>
    private async Task RequireFreeVisitsAsync(Guid ticketId, CancellationToken ct)
    {
        await db.CrmServiceVisits.Where(v => v.TicketId == ticketId).LoadAsync(ct);
        if (db.CrmServiceVisits.Local.Any(v => v.TicketId == ticketId && (v.LaborAmount > 0 || v.VisitFee > 0 || v.DiagnosticsFee > 0)))
        {
            throw new FieldConflictException(
                "В выездах указана стоимость для клиента, а гарантийный случай для него бесплатен — уберите стоимость выезда, диагностики и работ (расходы компании оставьте).");
        }
    }

    // ---------- Запчасти ----------

    /// <summary>
    /// Запчасти для выбора: карточки склада (артикул или название) с остатком и себестоимостью и детали каталога завода, которых на складе ещё
    /// нет. Подходящие к модели оборудования заявки (по каталогу применяемости) — выше.
    /// </summary>
    public async Task<List<ServicePartOption>> ServicePartOptionsAsync(string? query, Guid? ticketId, int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 1, 50);
        var text = query?.Trim().ToLower() ?? "";
        var fits = await FittingKeysAsync(ticketId, ct);
        var items = db.ProcurementItems.AsNoTracking().Where(i => i.IsActive);
        if (text.Length > 0)
        {
            items = items.Where(i => i.Sku.ToLower().Contains(text) || i.Name.ToLower().Contains(text));
        }

        var found = await items.OrderBy(i => i.Sku).Take(200).Select(i => new { i.Id, i.Sku, i.Name, i.UnitCode }).ToListAsync(ct);
        var ids = found.Select(i => i.Id).ToList();
        var warehouse = await stock.DefaultWarehouseIdAsync(ct);
        var balances = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.WarehouseId == warehouse && ids.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => (b.OnHand, b.Reserved), ct);
        var costs = await LastCostsAsync(ids, ct);
        var options = found.Select(i =>
        {
            var (onHand, reserved) = balances.GetValueOrDefault(i.Id);
            return new ServicePartOption(i.Id, null, i.Sku, i.Name, i.UnitCode, onHand, Math.Max(0, onHand - reserved), costs.GetValueOrDefault(i.Id),
                fits.Contains(ArticleKeyOf(i.Sku)));
        }).ToList();

        // Детали каталога завода без карточки склада: при выборе карточка заводится с их артикулом и названием.
        var catalog = db.CrmCatalogParts.AsNoTracking();
        if (text.Length > 0)
        {
            catalog = catalog.Where(p => p.Article.ToLower().Contains(text) || (p.Name != null && p.Name.ToLower().Contains(text)) || (p.NameRu != null && p.NameRu.ToLower().Contains(text)));
        }
        else if (fits.Count > 0)
        {
            catalog = catalog.Where(p => fits.Contains(p.ArticleKey));
        }
        else
        {
            catalog = catalog.Where(_ => false);
        }

        var known = options.Select(o => ArticleKeyOf(o.Article)).ToHashSet();
        var parts = await catalog.OrderBy(p => p.Article).Take(200).Select(p => new { p.Id, p.Article, p.ArticleKey, Name = p.NameRu ?? p.Name ?? p.Article }).ToListAsync(ct);
        options.AddRange(parts.Where(p => !known.Contains(p.ArticleKey)).Select(p => new ServicePartOption(null, p.Id, p.Article, p.Name, null, 0, 0, null, fits.Contains(p.ArticleKey))));
        return options.OrderByDescending(o => o.Fits).ThenByDescending(o => o.ItemId is not null).ThenByDescending(o => o.Available > 0).ThenBy(o => o.Article).Take(take).ToList();
    }

    /// <summary>Ключи артикулов деталей, применяемых на модели оборудования заявки (каталог применяемости, модель — без учёта регистра).</summary>
    private async Task<HashSet<string>> FittingKeysAsync(Guid? ticketId, CancellationToken ct)
    {
        if (ticketId is null)
        {
            return [];
        }

        var model = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Id == ticketId && t.Equipment != null).Select(t => t.Equipment!.Model).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(model))
        {
            return [];
        }

        var name = model.Trim().ToLower();
        return (await db.CrmCatalogUsages.AsNoTracking().Where(u => u.CatalogModel!.Model.ToLower() == name).Select(u => u.Part!.ArticleKey).Distinct().ToListAsync(ct))
            .ToHashSet();
    }

    /// <summary>Последняя цена прихода позиций (сум за единицу учёта) — складская себестоимость.</summary>
    private async Task<Dictionary<Guid, decimal?>> LastCostsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.ProcurementStockMovements.AsNoTracking()
            .Where(m => ids.Contains(m.ItemId) && m.Kind == ProcurementMovementKind.Receipt && m.UnitCost != null && m.Quantity > 0)
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Cost = g.OrderByDescending(m => m.CreatedAt).Select(m => m.UnitCost).First() }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => r.Cost);
    }

    /// <summary>
    /// Карточка склада для строки: выбранная или по артикулу. Артикул без учёта пробелов, дефисов и регистра уже есть — берётся та карточка
    /// (дублей номенклатуры нет); нет — заводится новая (категория «Комплектующие», штуки).
    /// </summary>
    private async Task<ProcurementItem> PartItemAsync(CrmServiceTicket t, ServicePartInput input, CancellationToken ct)
    {
        if (input.StockItemId is { } id)
        {
            var found = await db.ProcurementItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new FieldValidationException("Запчасть не найдена на складе.");
            return found.IsActive ? found : throw new FieldValidationException($"«{found.Sku} {found.Name}» отключена на складе — выберите другую запчасть.");
        }

        if (input.Article is null)
        {
            throw new FieldValidationException("Выберите запчасть по артикулу со склада или укажите артикул и название новой.");
        }

        var article = Required(input.Article, 64, "Артикул");
        var key = ArticleKeyOf(article);
        if (key.Length == 0)
        {
            throw new FieldValidationException("Артикул — буквы и цифры.");
        }

        // В базе — грубый отбор: буквы и цифры артикула по порядку (LIKE «%B%L%T%…%»); точное сравнение ключа — здесь.
        var pattern = "%" + string.Join("%", key.ToCharArray()) + "%";
        var same = (await db.ProcurementItems.Where(i => EF.Functions.Like(i.Sku.ToUpper(), pattern)).ToListAsync(ct))
            .Where(i => ArticleKeyOf(i.Sku) == key).OrderByDescending(i => i.IsActive).ThenBy(i => i.CreatedAt).FirstOrDefault();
        if (same is not null)
        {
            return same.IsActive ? same : throw new FieldValidationException($"Артикул «{same.Sku}» есть на складе, но карточка отключена — включите её на складе.");
        }

        var name = Required(input.Name, 300, "Название запчасти");
        var category = await db.ProcurementCategories.AsNoTracking().Where(c => c.Code == "components" && c.IsActive).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct)
                       ?? await db.ProcurementCategories.AsNoTracking().Where(c => c.IsActive && !c.IsProduction).OrderBy(c => c.SortOrder).Select(c => (Guid?)c.Id)
                           .FirstOrDefaultAsync(ct)
                       ?? throw new FieldConflictException("На складе нет категорий — заведите карточку запчасти на складе.");
        var item = new ProcurementItem
        {
            Sku = article, Name = name, CategoryId = category, UnitCode = PieceUnit, Description = $"Заведена из сервисной заявки №{t.Number}",
        };
        db.ProcurementItems.Add(item);
        db.ProcurementStockBalances.Add(new ProcurementStockBalance { WarehouseId = await stock.DefaultWarehouseIdAsync(ct), ItemId = item.Id });
        return item;
    }

    /// <summary>Цена продажи и сумма строки: гарантия — 0; иначе цена (может быть пустой до КП) и сумма (пусто — количество × цена).</summary>
    private static void PartPrice(CrmServiceTicket t, CrmServicePart part, ServicePartInput input)
    {
        if (t.Warranty == true)
        {
            (part.Price, part.Amount) = (0, 0);
            return;
        }

        if (input.Price is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Цена указана неверно.");
        }

        var price = input.Price is { } p ? Math.Round(p, 2) : (decimal?)null;
        var amount = input.Amount ?? (price is { } x ? Math.Round(part.Quantity * x, 2) : 0);
        if (amount is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Сумма указана неверно.");
        }

        (part.Price, part.Amount) = (price, Math.Round(amount, 2));
    }

    /// <summary>Добавить запчасть карточкой склада (по артикулу). Та же карточка, ещё не переданная на склад, — меняется количество в её строке.</summary>
    public Task<Guid> AddPartAsync(ServiceContext ctx, Guid ticketId, ServicePartInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await EditableTicketAsync(ctx, ticketId, ct);
        if (input.StockItemId is null && input.Article is null)
        {
            // Строка до полного цикла (позиция 1С или название) — без склада, как раньше.
            var legacy = new CrmServicePart { TicketId = t.Id, Name = "" };
            await ApplyPartAsync(legacy, input, ct);
            db.CrmServiceParts.Add(legacy);
            Audit(ctx, "service.part.create", t.Id, new { t.Number, legacy.Name, legacy.Quantity, legacy.Amount });
            await db.SaveChangesAsync(ct);
            return legacy.Id;
        }

        var item = await PartItemAsync(t, input, ct);
        var parts = await serviceSync.StockPartsAsync(t.Id, ct);
        if (parts.Any(p => p.ItemId == item.Id && p.RequestItemId is null))
        {
            throw new FieldConflictException($"«{item.Sku} {item.Name}» уже в списке — измените количество в этой строке.");
        }

        var quantity = Positive(input.Quantity, "Укажите количество.", "Количество должно быть больше нуля.", 3);
        var cost = (await LastCostsAsync([item.Id], ct)).GetValueOrDefault(item.Id);
        var part = new CrmServicePart
        {
            TicketId = t.Id, ItemId = item.Id, Article = item.Sku, Name = item.Name, Quantity = quantity, UnitCost = cost,
            CostSource = cost is null ? null : CrmServiceCostSource.Stock,
        };
        PartPrice(t, part, input);
        db.CrmServiceParts.Add(part);
        serviceSync.Event(t.Id, CrmServiceEventKind.Parts, ctx.UserId, $"Добавлена запчасть {PartLabel(part)} — {Qty(quantity)} {item.UnitCode}");
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.create", t.Id, new { t.Number, part.Article, part.Name, part.Quantity, part.Amount });
        await db.SaveChangesAsync(ct);
        return part.Id;
    });

    /// <summary>
    /// Изменить строку. Строка карточкой склада, уже переданная на склад и в снабжение, меняет только цену (количество и запчасть — отменой
    /// строки или новой строкой). Строка до полного цикла правится как раньше.
    /// </summary>
    public Task UpdatePartAsync(ServiceContext ctx, Guid id, ServicePartInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var part = await TicketPartAsync(id, ct);
        var t = await EditableTicketAsync(ctx, part.TicketId, ct);
        if (part.ItemId is null)
        {
            await ApplyPartAsync(part, input, ct);
            part.UpdatedAt = ServiceNow;
            Audit(ctx, "service.part.update", t.Id, new { t.Number, part.Name, part.Quantity, part.Amount });
            await db.SaveChangesAsync(ct);
            return true;
        }

        if (part.CancelledAt is not null)
        {
            throw new FieldConflictException("Строка отменена — добавьте запчасть заново.");
        }

        var quantity = Positive(input.Quantity ?? part.Quantity, "Укажите количество.", "Количество должно быть больше нуля.", 3);
        var other = input.StockItemId is { } stockId && stockId != part.ItemId;
        if (part.RequestItemId is not null && (quantity != part.Quantity || other))
        {
            throw new FieldConflictException("Строка уже передана на склад и в снабжение — количество и запчасть не меняются: отмените строку или добавьте новую.");
        }

        if (other)
        {
            var item = await PartItemAsync(t, input with { Article = null }, ct);
            var cost = (await LastCostsAsync([item.Id], ct)).GetValueOrDefault(item.Id);
            (part.ItemId, part.Article, part.Name, part.UnitCost, part.CostSource) = (item.Id, item.Sku, item.Name, cost, cost is null ? null : CrmServiceCostSource.Stock);
        }

        var oldPrice = part.Price;
        part.Quantity = quantity;
        PartPrice(t, part, input);
        part.UpdatedAt = ServiceNow;
        var note = "";
        if (t.Warranty == false && part.Price != oldPrice)
        {
            var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
            if (ServiceTicketSync.ActiveQuote(quotes) is { Status: CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted } issued)
            {
                note = $". КП № {issued.Number} выставлено по прежней цене — соберите новую редакцию КП";
            }
        }

        serviceSync.Event(t.Id, CrmServiceEventKind.Parts, ctx.UserId, $"Изменена запчасть {PartLabel(part)} — {Qty(quantity)}{note}");
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.update", t.Id, new { t.Number, part.Article, part.Name, part.Quantity, part.Amount });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>Удалить строку, ещё не переданную на склад (переданную — отменить).</summary>
    public Task DeletePartAsync(ServiceContext ctx, Guid id, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var part = await TicketPartAsync(id, ct);
        var t = await EditableTicketAsync(ctx, part.TicketId, ct);
        if (part.RequestItemId is not null || part.IssuedQty > 0)
        {
            throw new FieldConflictException("Строка уже передана на склад и в снабжение — её не удалить, а отменить (резерв снимется).");
        }

        db.CrmServiceParts.Remove(part);
        if (part.ItemId is not null)
        {
            serviceSync.Event(t.Id, CrmServiceEventKind.Parts, ctx.UserId, $"Удалена запчасть {PartLabel(part)}");
            await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        }

        Audit(ctx, "service.part.delete", t.Id, new { t.Number, part.Name, part.Quantity });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Запчасть больше не нужна: невыданный резерв возвращается в доступное, невыданное не закупается. Ничего не выдано — строка отменена;
    /// часть выдана — строка остаётся на выданное количество.
    /// </summary>
    public Task CancelPartAsync(ServiceContext ctx, Guid id, ServicePartCancelInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var part = await TicketPartAsync(id, ct);
        var t = await EditableTicketAsync(ctx, part.TicketId, ct);
        if (part.ItemId is null)
        {
            throw new FieldConflictException("Это строка до полного цикла — её можно удалить.");
        }

        if (part.CancelledAt is not null || (part.IssuedQty > 0 && part.IssuedQty >= part.Quantity))
        {
            return true;
        }

        var reason = Required(input.Reason, 500, "Причина");
        if (part.RequestItemId is { } requestItem)
        {
            await procurementRequests.ReleaseServiceItemsAsync([requestItem], ctx.UserId, $"Сервисная заявка №{t.Number}: {reason}", ct);
            await supplyProcess.CloseAsync(await RequestsOfItemsAsync([requestItem], ct), ctx.UserId, $"сервисная заявка №{t.Number}: {reason}", ct);
        }

        if (part.IssuedQty > 0)
        {
            part.Quantity = part.IssuedQty;
        }
        else
        {
            part.CancelledAt = ServiceNow;
        }

        part.UpdatedAt = ServiceNow;
        serviceSync.Event(t.Id, CrmServiceEventKind.Parts, ctx.UserId,
            $"{(part.CancelledAt is null ? $"Запчасть {PartLabel(part)}: невыданное больше не нужно (остаётся {Qty(part.Quantity)})" : $"Отменена запчасть {PartLabel(part)}")}: {reason}");
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.cancel", t.Id, new { t.Number, part.Article, part.Name, reason });
        await db.SaveChangesAsync(ct);
        return true;
    });

    // ---------- Склад и снабжение ----------

    /// <summary>
    /// Передать запчасти на склад и в снабжение: строки, ещё не переданные, уходят новой заявкой снабжения «Запчасти для сервиса» — имеющееся
    /// на складе резервируется под заявку, недостающее — к закупке (снабжению — уведомление). Нужен диагноз с решением по гарантии. Повтор
    /// формы с тем же ключом ничего не делает. Возвращает заявку снабжения (null — уже передано этим ключом).
    /// </summary>
    public Task<Guid?> SupplyPartsAsync(ServiceContext ctx, Guid id, ServiceSupplyInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (input.ClientKey is { } key && await procurementRequests.ServiceRequestExistsAsync(ctx.UserId, key, ct))
        {
            return (Guid?)null;
        }

        var t = await EditableTicketAsync(ctx, id, ct);
        RequireDiagnosed(t);
        var lines = (await serviceSync.StockPartsAsync(t.Id, ct)).Where(p => p.RequestItemId is null).ToList();
        if (lines.Count == 0)
        {
            throw new FieldConflictException("Все запчасти уже переданы на склад и в снабжение — добавьте новые строки.");
        }

        var client = await ClientNameAsync(t.ClientId, ct);
        var quoteFirst = t.Warranty == false && !ServiceFlow.Orderable(await serviceSync.FactsAsync(t, ct));
        var (request, items) = await procurementRequests.CreateServiceRequestAsync(new ServiceSupplyRequest(ctx.UserId, t.Id, t.Number, client,
            Enum.Parse<ProcurementPriority>(t.Priority.ToString()), t.DueDate, input.ClientKey,
            lines.Select(l => new ServiceSupplyLine(l.ItemId!.Value, l.Quantity, l.UnitCost, null)).ToList(), quoteFirst, t.ClientId, t.EquipmentId,
            t.Warranty == true), ct);
        if (request.TypeId is not null)
        {
            // Тип для запчастей сервиса выбран в настройках закупок: склад, предоплата по КП, согласование и заказ — процессом типа.
            await supplyProcess.StartAsync(request, ctx.UserId, ct);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            lines[i].RequestItemId = items[i].Id;
            lines[i].UpdatedAt = ServiceNow;
        }

        var text = string.Join("; ", items.Select(i => $"{i.Name}: со склада {Qty(i.FromStock)}, к закупке {Qty(i.ToPurchase)} {i.UnitCode}"));
        serviceSync.Event(t.Id, CrmServiceEventKind.Supply, ctx.UserId, $"Передано на склад и в снабжение — заявка {request.Number}: {text}", "request", request.Id);
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.supply", t.Id, new { t.Number, Request = request.Number, Lines = lines.Count });
        await db.SaveChangesAsync(ct);
        return request.Id;
    });

    /// <summary>
    /// Выдать запчасти по гарантийной заявке из её резерва: документ «Гарантийная выдача» (WR-), получатель — инженер (выдача инженеру и есть
    /// списание), себестоимость — последняя цена прихода. Больше резерва и больше нужного не выдать; повтор формы с тем же ключом возвращает
    /// уже проведённый документ. Платная заявка выдаёт продажей.
    /// </summary>
    public Task<Guid> IssuePartsAsync(ServiceContext ctx, Guid id, ServiceIssueInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (input.ClientKey is { } key
            && await db.ProcurementStockDocuments.AsNoTracking().Where(d => d.ActorId == ctx.UserId && d.ClientKey == key).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct) is { } done)
        {
            return done;
        }

        var t = await EditableTicketAsync(ctx, id, ct);
        RequireDiagnosed(t);
        var lines = await PartLinesAsync(t.Id, input.Lines, ct);
        foreach (var (part, quantity) in lines)
        {
            if (part.RequestItemId is null)
            {
                throw new FieldConflictException($"«{PartLabel(part)}» ещё не передана на склад — сначала передайте запчасти на склад и в снабжение.");
            }

            if (quantity > part.Quantity - part.IssuedQty)
            {
                throw new FieldConflictException($"«{PartLabel(part)}»: нужно ещё {Qty(Math.Max(0, part.Quantity - part.IssuedQty))} — больше не выдать.");
            }
        }

        var costs = await LastCostsAsync(lines.Select(l => l.Part.ItemId!.Value).Distinct().ToList(), ct);
        var receiver = Text(input.Receiver, 200, "Кто получил")
                       ?? (t.EngineerId is { } engineer ? await db.Users.AsNoTracking().Where(u => u.Id == engineer).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null);
        var note = Text(input.Comment, 500, "Комментарий");
        if (t.Warranty != true)
        {
            return await SellPartsAsync(ctx, t, lines, costs, receiver, note, input.ClientKey, ct);
        }

        var client = await ClientNameAsync(t.ClientId, ct);
        var docs = await procurementRequests.IssueForServiceAsync(ProcurementStockDocumentKind.WarrantyIssue, ctx.UserId, t.Id, receiver,
            $"Гарантийный ремонт, заявка №{t.Number}: {client}{(note is null ? "" : $". {note}")}", $"№{t.Number}", input.ClientKey,
            lines.Select(l => new ServiceIssueLine(l.Part.RequestItemId!.Value, l.Quantity, costs.GetValueOrDefault(l.Part.ItemId!.Value) ?? l.Part.UnitCost, PartLabel(l.Part)))
                .ToList(), ct);
        foreach (var (part, quantity) in lines)
        {
            part.IssuedQty += quantity;
            if (costs.GetValueOrDefault(part.ItemId!.Value) is { } cost)
            {
                (part.UnitCost, part.CostSource) = (cost, CrmServiceCostSource.Stock);
            }

            part.UpdatedAt = ServiceNow;
        }

        serviceSync.Event(t.Id, CrmServiceEventKind.Issued, ctx.UserId,
            $"Гарантийная выдача {string.Join(", ", docs.Select(d => d.Number))}: {string.Join(", ", lines.Select(l => $"{PartLabel(l.Part)} — {Qty(l.Quantity)}"))}"
            + (receiver is null ? "" : $"; получил: {receiver}"), "stock", docs[0].Id);
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.issue", t.Id, new { t.Number, Documents = docs.Select(d => d.Number).ToList() });
        await db.SaveChangesAsync(ct);
        return docs[0].Id;
    });

    /// <summary>
    /// Выдача по платной заявке — продажа клиенту: КП согласовано (действующая редакция, не устарело) и внесена предоплата по нему. На каждый склад
    /// резерва — продажа SL- (направление «Запчасти», цены из КП с НДС, строка ссылается на запчасть заявки) и списание из резерва заявки
    /// документом «Отгрузка» (SHP-). Получатель — инженер (выдача ему и есть списание). Сохраняет; возвращает первый складской документ.
    /// </summary>
    private async Task<Guid> SellPartsAsync(ServiceContext ctx, CrmServiceTicket t, IReadOnlyList<(CrmServicePart Part, decimal Quantity)> lines,
        IReadOnlyDictionary<Guid, decimal?> costs, string? receiver, string? note, Guid? clientKey, CancellationToken ct)
    {
        var facts = await serviceSync.FactsAsync(t, ct);
        if (facts.Quote != ServiceQuoteState.Accepted || facts.QuoteOutdated)
        {
            throw new FieldConflictException(facts.QuoteOutdated && facts.Quote == ServiceQuoteState.Accepted
                ? "Запчасти изменились после согласования КП — соберите новую редакцию и согласуйте её с клиентом, затем выдавайте."
                : "Выдача по платной заявке — продажей после того, как клиент согласует КП.");
        }

        if (facts.Paid < facts.Required)
        {
            throw new FieldConflictException($"По КП нужна оплата {Sum(facts.Required)} сум до выдачи, оплачено {Sum(facts.Paid)} — выдача после оплаты.");
        }

        var (quotes, quoteLines) = await serviceSync.QuotesAsync(t.Id, ct);
        var quote = ServiceTicketSync.ActiveQuote(quotes)!;
        var mine = quoteLines.Where(l => l.QuoteId == quote.Id).ToList();
        var gross = GrossOf(quote, mine);
        var requestItems = lines.Select(l => l.Part.RequestItemId!.Value).ToList();
        await db.ProcurementStockReservations.Where(r => requestItems.Contains(r.RequestItemId)).LoadAsync(ct);
        var warehouses = db.ProcurementStockReservations.Local.Where(r => requestItems.Contains(r.RequestItemId) && r.Status == ProcurementReservationStatus.Active)
            .GroupBy(r => r.RequestItemId).ToDictionary(g => g.Key, g => g.First().WarehouseId);
        var units = await db.ProcurementItems.AsNoTracking().Where(i => lines.Select(l => l.Part.ItemId!.Value).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.UnitCode, ct);
        var client = await db.CrmClients.Include(c => c.Directions).FirstAsync(c => c.Id == t.ClientId, ct);
        var direction = await DirectionIdAsync(PartsDirection, ct);
        var date = Today;
        var due = DueDate(null, date, client.PaymentTermDays);
        var sales = new List<(CrmSaleDocument Sale, ProcurementStockDocument Stock)>();
        foreach (var group in lines.GroupBy(l => warehouses.GetValueOrDefault(l.Part.RequestItemId!.Value)))
        {
            var sale = new CrmSaleDocument
            {
                Number = await numbers.NextAsync(SalePrefix, ct), ClientId = client.Id, Client = client, Date = date, ClientKey = sales.Count == 0 ? clientKey : null,
                ServiceTicketId = t.Id, CreatedById = ctx.UserId,
            };
            var docs = await procurementRequests.IssueForServiceAsync(ProcurementStockDocumentKind.Sale, ctx.UserId, t.Id, receiver,
                $"Продажа {sale.Number} по сервисной заявке №{t.Number}: {client.Name}{(note is null ? "" : $". {note}")}", sale.Number, sales.Count == 0 ? clientKey : null,
                group.Select(l => new ServiceIssueLine(l.Part.RequestItemId!.Value, l.Quantity, costs.GetValueOrDefault(l.Part.ItemId!.Value) ?? l.Part.UnitCost, PartLabel(l.Part)))
                    .ToList(), ct);
            (sale.WarehouseId, sale.StockDocumentId) = (docs[0].WarehouseId, docs[0].Id);
            db.CrmSaleDocuments.Add(sale);
            var no = 0;
            foreach (var (part, quantity) in group)
            {
                var priced = mine.Where(l => l.ServicePartId == part.Id).ToList();
                var amount = PartSaleAmount(priced.Sum(l => gross[l.Id]), priced.Sum(l => l.Quantity), part.IssuedQty - part.ReturnedQty, quantity);
                if (amount <= 0)
                {
                    throw new FieldConflictException($"«{PartLabel(part)}»: в КП нет цены этой запчасти — соберите КП заново.");
                }

                sale.Lines.Add(new CrmSale
                {
                    SaleDocumentId = sale.Id, LineNo = ++no, ClientId = client.Id, DirectionId = direction, Date = date, Article = Cut(PartLabel(part), 200), Quantity = quantity,
                    Unit = units.GetValueOrDefault(part.ItemId!.Value), Price = Math.Round(amount / quantity, 2), Amount = amount, DueDate = due,
                    Notes = $"Сервисная заявка №{t.Number}", ItemId = part.ItemId, ServicePartId = part.Id, CreatedById = ctx.UserId,
                });
                part.IssuedQty += quantity;
                if (costs.GetValueOrDefault(part.ItemId!.Value) is { } cost)
                {
                    (part.UnitCost, part.CostSource) = (cost, CrmServiceCostSource.Stock);
                }

                part.UpdatedAt = ServiceNow;
            }

            sales.Add((sale, docs[0]));
            Audit(CrmOf(ctx), "crm.sale.create", "crm.client", client.Id, new { Sale = sale.Id, sale.Number, sale.Date, Amount = sale.Lines.Sum(l => l.Amount), Ticket = t.Number });
        }

        TouchClient(client, date, [direction]);
        serviceSync.Event(t.Id, CrmServiceEventKind.Issued, ctx.UserId,
            $"Выдача клиенту — {string.Join(", ", sales.Select(s => $"продажа {s.Sale.Number} ({s.Stock.Number}) на {Sum(s.Sale.Lines.Sum(l => l.Amount))} сум с НДС"))}: "
            + string.Join(", ", lines.Select(l => $"{PartLabel(l.Part)} — {Qty(l.Quantity)}")) + (receiver is null ? "" : $"; получил: {receiver}"), "sale", sales[0].Sale.Id);
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.issue", t.Id, new { t.Number, Sales = sales.Select(s => s.Sale.Number).ToList(), Documents = sales.Select(s => s.Stock.Number).ToList() });
        await db.SaveChangesAsync(ct);
        return sales[0].Stock.Id;
    }

    /// <summary>Строки выдачи или возврата: запчасти этой заявки карточкой склада, не отменённые; количество больше нуля, до трёх знаков.</summary>
    private async Task<List<(CrmServicePart Part, decimal Quantity)>> PartLinesAsync(Guid ticketId, IReadOnlyList<ServicePartQuantity>? input, CancellationToken ct)
    {
        var lines = (input ?? []).Where(l => l.Quantity != 0).GroupBy(l => l.PartId).Select(g => (Id: g.Key, Quantity: g.Sum(l => l.Quantity))).ToList();
        if (lines.Count == 0)
        {
            throw new FieldValidationException("Укажите запчасти и количество.");
        }

        var parts = (await serviceSync.StockPartsAsync(ticketId, ct)).ToDictionary(p => p.Id);
        return lines.Select(l =>
        {
            var part = parts.GetValueOrDefault(l.Id) ?? throw new FieldValidationException("Запчасть не из этой заявки (или строка отменена).");
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity)
            {
                throw new FieldValidationException($"«{PartLabel(part)}»: количество — больше нуля, не больше трёх знаков после запятой.");
            }

            return (part, l.Quantity);
        }).ToList();
    }

    /// <summary>
    /// Вернуть запчасти на склад: от инженера (не пригодилось) или от клиента, с причиной. Документ «Возврат по сервису» (RT-) на склад, откуда
    /// выдано, по себестоимости выдачи; позиция с партиями — в те партии, из которых выдана. Платная заявка — вместе с исправлением продажи:
    /// возвращённое снимается с продажи, лишние деньги клиента остаются авансом (или возвращаются кассой). Больше выданного не вернуть; повтор
    /// формы с тем же ключом возвращает уже проведённый документ. Возвращённое — свободный остаток.
    /// </summary>
    public Task<Guid> ReturnPartsAsync(ServiceContext ctx, Guid id, ServiceReturnInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (input.ClientKey is { } key
            && await db.ProcurementStockDocuments.AsNoTracking().Where(d => d.ActorId == ctx.UserId && d.ClientKey == key).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct) is { } done)
        {
            return done;
        }

        var t = await EditableTicketAsync(ctx, id, ct);
        RequireDiagnosed(t);
        var sold = t.Warranty == false;
        var from = input.From?.Trim().ToLowerInvariant() switch
        {
            "engineer" => "от инженера",
            "client" => "от клиента",
            _ => throw new FieldValidationException("Укажите, от кого возврат: от инженера или от клиента."),
        };
        var reason = Required(input.Reason, 500, "Причина возврата");
        var lines = await PartLinesAsync(t.Id, input.Lines, ct);
        var requestItems = lines.Select(l => l.Part.RequestItemId).OfType<Guid>().ToList();
        var issues = await db.ProcurementStockMovements.AsNoTracking()
            .Where(m => m.RequestItemId != null && requestItems.Contains(m.RequestItemId.Value)
                        && (m.Kind == ProcurementMovementKind.WarrantyIssue || m.Kind == ProcurementMovementKind.Sale || m.Kind == ProcurementMovementKind.ServiceReturn))
            .Select(m => new { m.RequestItemId, m.WarehouseId, m.BatchId, m.Quantity, m.UnitCost, m.CreatedAt }).ToListAsync(ct);

        // Что и куда вернуть: по каждой строке — склад и партия выдачи, последние выдачи — первыми (выдано минус уже возвращённое).
        var plan = new List<(CrmServicePart Part, Guid Warehouse, Guid? Batch, decimal Quantity, decimal? Cost)>();
        foreach (var (part, quantity) in lines)
        {
            var left = part.IssuedQty - part.ReturnedQty;
            if (quantity > left)
            {
                throw new FieldConflictException($"«{PartLabel(part)}»: выдано и не возвращено {Qty(left)} — больше не вернуть.");
            }

            var need = quantity;
            var sources = issues.Where(m => m.RequestItemId == part.RequestItemId).GroupBy(m => (m.WarehouseId, m.BatchId))
                .Select(g => (g.Key.WarehouseId, g.Key.BatchId, Net: -g.Sum(m => m.Quantity), Last: g.Max(m => m.CreatedAt),
                    Cost: g.Where(m => m.Quantity < 0).OrderByDescending(m => m.CreatedAt).Select(m => m.UnitCost).FirstOrDefault()))
                .Where(s => s.Net > 0).OrderByDescending(s => s.Last).ToList();
            foreach (var s in sources)
            {
                var take = Math.Min(need, s.Net);
                plan.Add((part, s.WarehouseId, s.BatchId, take, s.Cost ?? part.UnitCost));
                need -= take;
                if (need == 0)
                {
                    break;
                }
            }

            if (need > 0)
            {
                throw new FieldConflictException($"«{PartLabel(part)}»: не найдена выдача со склада на {Qty(need)} — вернуть нельзя.");
            }
        }

        var docs = new List<ProcurementStockDocument>();
        foreach (var group in plan.GroupBy(p => p.Warehouse))
        {
            await stock.RequireManualAsync(group.Key, ct);
            var doc = await stock.DocumentAsync(ProcurementStockDocumentKind.ServiceReturn, group.Key, ctx.UserId, ct);
            doc.ServiceTicketId = t.Id;
            doc.Reference = $"№{t.Number}";
            doc.Receiver = from;
            doc.Comment = Cut($"Возврат {from} по заявке №{t.Number}: {reason}", 1000);
            doc.ClientKey = docs.Count == 0 ? input.ClientKey : null;
            docs.Add(doc);
            var balances = await stock.BalancesAsync(group.Key, group.Select(p => p.Part.ItemId!.Value).Distinct(), ct);
            var batchIds = group.Where(p => p.Batch is not null).Select(p => p.Batch!.Value).Distinct().ToList();
            var batches = await db.ProcurementBatches.Where(b => batchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
            foreach (var (part, _, batch, quantity, cost) in group)
            {
                var balance = balances[part.ItemId!.Value];
                if (batch is { } batchId)
                {
                    stock.MoveBatch(doc, balance, await stock.BatchBalanceAsync(group.Key, batches[batchId], ct), ProcurementMovementKind.ServiceReturn, quantity,
                        PartLabel(part), cost, part.RequestItemId);
                }
                else
                {
                    stock.Move(doc, balance, ProcurementMovementKind.ServiceReturn, quantity, PartLabel(part), cost, part.RequestItemId);
                }
            }
        }

        var corrected = sold ? await CorrectSoldPartsAsync(ctx, t, lines, reason, ct) : null;
        foreach (var (part, quantity) in lines)
        {
            part.ReturnedQty += quantity;
            part.UpdatedAt = ServiceNow;
        }

        serviceSync.Event(t.Id, CrmServiceEventKind.Returned, ctx.UserId,
            $"Возврат {from} {string.Join(", ", docs.Select(d => d.Number))}: {string.Join(", ", lines.Select(l => $"{PartLabel(l.Part)} — {Qty(l.Quantity)}"))}. Причина: {reason}"
            + (corrected is { Length: > 0 } ? $". {char.ToUpper(corrected[0])}{corrected[1..]}" : ""),
            "stock", docs[0].Id);
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.part.return", t.Id, new { t.Number, Documents = docs.Select(d => d.Number).ToList(), reason });
        await db.SaveChangesAsync(ct);
        return docs[0].Id;
    });

    // ---------- Ремонт, закрытие, отмена ----------

    /// <summary>Инженер отмечает «ремонт завершён» с результатом; заявку закрывает подтверждение «выполнена».</summary>
    public Task MarkRepairedAsync(ServiceContext ctx, Guid id, ServiceResultInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await EditableTicketAsync(ctx, id, ct);
        var result = Required(input.Result, 4000, "Результат ремонта");
        (t.Resolution, t.RepairedAt, t.RepairedById) = (result, ServiceNow, ctx.UserId);
        serviceSync.Event(t.Id, CrmServiceEventKind.Repaired, ctx.UserId, $"Ремонт завершён: {result}");
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.ticket.repaired", t.Id, new { t.Number });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Выполнить заявку: нужно описать, что сделано (пусто — результат ремонта), все нужные запчасти выданы (ненужные отменены), нет
    /// запланированных выездов; у платной стоимость работ согласована в КП. Платная — выезд, диагностика и работы проводятся продажей услуг
    /// (полная оплата не нужна: долг остаётся в дебиторке). Дата закрытия — от обращения до сегодня; оборудование получает «последний сервис».
    /// </summary>
    public Task CompleteTicketAsync(ServiceContext ctx, Guid id, ServiceCloseInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await db.CrmServiceTickets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, t);
        if (t.Status == CrmServiceStatus.Done && input.ClosedOn is null)
        {
            return true;
        }

        if (t.Status == CrmServiceStatus.Cancelled)
        {
            throw new FieldConflictException("Заявка отменена — сначала верните её в работу.");
        }

        var resolution = Text(input.Resolution, 4000, "Что сделано") ?? t.Resolution ?? throw new FieldValidationException("Опишите, что сделано.");
        if (t.Status != CrmServiceStatus.Done)
        {
            var problems = ServiceFlow.CompletionProblems(await serviceSync.FactsAsync(t, ct));
            if (problems.Count > 0)
            {
                throw new FieldConflictException($"Заявку пока нельзя выполнить: {string.Join("; ", problems)}.");
            }
        }

        var from = t.Status;
        var charges = from == CrmServiceStatus.Done ? [] : await ServiceChargesAsync(t, false, ct);
        await ChangeStatusAsync(t, CrmServiceStatus.Done, resolution, input.ClosedOn, ct);
        var sale = charges.Count > 0 ? await PostServicesSaleAsync(ctx, t, charges, ct) : null;
        t.RepairedAt ??= ServiceNow;
        t.RepairedById ??= ctx.UserId;
        t.UpdatedAt = ServiceNow;
        serviceSync.Event(t.Id, CrmServiceEventKind.Closed, ctx.UserId,
            $"Выполнена {t.ClosedOn:dd.MM.yyyy}: {resolution}"
            + (sale is null ? "" : $". Услуги проданы: {sale.Number} на {Sum(sale.Lines.Sum(l => l.Amount))} сум с НДС ({string.Join(", ", charges.Select(c => c.Name))})"),
            sale is null ? null : "sale", sale?.Id, from, CrmServiceStatus.Done);
        Audit(ctx, "service.ticket.status", t.Id, new { t.Number, Status = nameof(CrmServiceStatus.Done), t.ClosedOn });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Отменить заявку с причиной: выданные запчасти сначала возвращают; невыданный резерв возвращается в доступное, невыданное не
    /// закупается, строки отменены. Платная: проведённые выезды и диагностику можно выставить клиенту (продажа услуг); деньги клиента сверх
    /// проданного — оставить авансом или вернуть (кассе — уведомление, возврат оформляет она).
    /// </summary>
    public Task CancelTicketAsync(ServiceContext ctx, Guid id, ServiceCancelInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await db.CrmServiceTickets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, t);
        if (t.Status == CrmServiceStatus.Cancelled)
        {
            return true;
        }

        if (t.Status == CrmServiceStatus.Done)
        {
            throw new FieldConflictException("Заявка выполнена — отменить её нельзя (можно вернуть в работу).");
        }

        var reason = Required(input.Reason, 4000, "Причина отмены");
        var parts = await serviceSync.StockPartsAsync(t.Id, ct);
        if (parts.FirstOrDefault(p => p.IssuedQty - p.ReturnedQty > 0) is { } issued)
        {
            throw new FieldConflictException($"По заявке выдана запчасть «{PartLabel(issued)}» — сначала оформите возврат выданного.");
        }

        var charges = input.BillServices ? await ServiceChargesAsync(t, true, ct) : [];
        if (input.BillServices && charges.Count == 0)
        {
            throw new FieldConflictException(t.Warranty switch
            {
                true => "Гарантийный случай бесплатен для клиента — выставлять нечего.",
                null => "Без диагноза (решения «платный случай») услуги не выставляются — отмените заявку без выставления или сначала запишите диагноз.",
                _ => "Выставлять нечего: у проведённых выездов нет стоимости выезда, диагностики и работ (или услуги уже проданы).",
            });
        }

        var paid = await serviceSync.PaidAsync(t.Id, ct);
        var left = paid - await SoldAsync(t.Id, ct) - charges.Sum(c => c.Amount);
        CrmServiceCancelMoney? money = null;
        if (left > 0)
        {
            money = Parse<CrmServiceCancelMoney>(input.Money, "Деньги клиента")
                    ?? throw new FieldValidationException($"У клиента по заявке остаются деньги — {Sum(left)} сум: выберите, оставить их авансом или вернуть.");
        }

        var sent = parts.Where(p => p.RequestItemId is not null).Select(p => p.RequestItemId!.Value).ToList();
        await procurementRequests.ReleaseServiceItemsAsync(sent, ctx.UserId, $"Сервисная заявка №{t.Number} отменена: {reason}", ct);
        await supplyProcess.CloseAsync(await RequestsOfItemsAsync(sent, ct), ctx.UserId, $"сервисная заявка №{t.Number} отменена: {reason}", ct);
        foreach (var part in parts)
        {
            part.CancelledAt = ServiceNow;
            part.UpdatedAt = ServiceNow;
        }

        var from = t.Status;
        await ChangeStatusAsync(t, CrmServiceStatus.Cancelled, reason, null, ct);
        var sale = charges.Count > 0 ? await PostServicesSaleAsync(ctx, t, charges, ct) : null;
        t.CancelMoney = money;
        t.UpdatedAt = ServiceNow;
        serviceSync.Event(t.Id, CrmServiceEventKind.Cancelled, ctx.UserId,
            $"Отменена: {reason}{(sent.Count > 0 ? "; резерв снят, невыданное в закупке отменено" : "")}"
            + (sale is null ? "" : $"; выставлено клиенту: {sale.Number} на {Sum(sale.Lines.Sum(l => l.Amount))} сум ({string.Join(", ", charges.Select(c => c.Name))})")
            + (money switch
            {
                CrmServiceCancelMoney.Advance => $"; деньги клиента {Sum(left)} сум остаются авансом",
                CrmServiceCancelMoney.Refund => $"; деньги клиента {Sum(left)} сум — к возврату (касса)",
                _ => "",
            }),
            sale is null ? null : "sale", sale?.Id, from, CrmServiceStatus.Cancelled);
        if (money == CrmServiceCancelMoney.Refund)
        {
            await serviceSync.NotifyCashAsync(ctx.UserId, $"Вернуть клиенту {Sum(left)} сум (заявка №{t.Number} отменена)",
                $"Клиент «{await ClientNameAsync(t.ClientId, ct)}»: заявка отменена, деньги решили вернуть. Причина отмены: {reason}", $"/service/{t.Id}", ct);
        }
        Audit(ctx, "service.ticket.status", t.Id, new { t.Number, Status = nameof(CrmServiceStatus.Cancelled), Money = money?.ToString(), Sale = sale?.Number });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Вернуть в работу: закрытую заявку (дата закрытия снимается) или отметку «ремонт завершён». Проданные при выполнении или отмене услуги
    /// отменяются (будут проданы при выполнении заново), решение по деньгам при отмене снимается. Статус — по фактам заявки.
    /// </summary>
    public Task ReopenTicketAsync(ServiceContext ctx, Guid id, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await db.CrmServiceTickets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, t);
        if (!IsClosed(t.Status) && t.RepairedAt is null)
        {
            return true;
        }

        var from = t.Status;
        var cancelled = IsClosed(from) ? await CancelServicesSalesAsync(ctx, t, $"Сервисная заявка №{t.Number} возвращена в работу — услуги будут проданы при выполнении", ct) : [];
        (t.ClosedOn, t.RepairedAt, t.RepairedById, t.CancelMoney) = (null, null, null, null);
        var next = ServiceFlow.Status(await serviceSync.FactsAsync(t, ct) with { Current = CrmServiceStatus.InProgress });
        t.Status = next;
        t.UpdatedAt = ServiceNow;
        serviceSync.Event(t.Id, CrmServiceEventKind.Reopened, ctx.UserId,
            $"Возвращена в работу: {ServiceFlow.Label(from)} → {ServiceFlow.Label(next)}{(cancelled.Count > 0 ? $"; продажа услуг {string.Join(", ", cancelled)} отменена" : "")}",
            from: from, to: next);
        Audit(ctx, "service.ticket.status", t.Id, new { t.Number, Status = next.ToString() });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>Заявки снабжения позиций (с учётом загруженных в операцию).</summary>
    private async Task<List<Guid>> RequestsOfItemsAsync(IReadOnlyCollection<Guid> requestItemIds, CancellationToken ct) =>
        (await db.ProcurementRequestItems.AsNoTracking().Where(i => requestItemIds.Contains(i.Id)).Select(i => i.RequestId).ToListAsync(ct))
        .Concat(db.ProcurementRequestItems.Local.Where(i => requestItemIds.Contains(i.Id)).Select(i => i.RequestId)).Distinct().ToList();
}

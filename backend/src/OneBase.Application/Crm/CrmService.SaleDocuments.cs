using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// Продажа одной операцией: строки журнала отгрузок и списание товара со склада продаж (склад OneBase по умолчанию) — одной записью в базе.
/// Не хватает товара — не записывается ничего. Ключ повтора формы не даёт провести продажу дважды; одновременные продажи одного товара
/// не уводят остаток в минус (версия строки остатка, повтор по свежим данным). Отмена — с причиной: товар возвращается сторно, строки
/// выпадают из расчётов. Исправление — отмена и новая продажа одной записью. Всё — в журнале исправлений (кто, когда, было, стало, причина).
/// </summary>
public sealed partial class CrmService
{
    private const string SalePrefix = "SL";
    private const int MaxSaleLines = 100;

    private static readonly JsonSerializerOptions ChangeJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    // ---------- Товары склада продаж ----------

    /// <summary>Склад продаж: склад OneBase по умолчанию; отключённый или ведущийся «в таблице» продаж не принимает.</summary>
    private async Task<ProcurementWarehouse> SaleWarehouseAsync(CancellationToken ct)
    {
        var id = await stock.DefaultWarehouseIdAsync(ct);
        var warehouse = await db.ProcurementWarehouses.AsNoTracking().FirstAsync(w => w.Id == id, ct);
        if (!warehouse.IsActive)
        {
            throw new FieldConflictException($"Склад «{warehouse.Name}» отключён — продажи со склада не проводятся.");
        }

        ProcurementStockLedger.CheckOwner(warehouse, ProcurementWarehouseUse.Manual);
        return warehouse;
    }

    /// <summary>
    /// Товары для формы продажи и КП: поиск по артикулу и названию, остаток на складе продаж, резерв, доступно, последняя цена продажи (с
    /// клиентом — его последняя цена, если он товар брал, иначе последняя по всем), последняя закупочная цена прихода (сум за единицу учёта).
    /// Ids — свежие остатки этих товаров (окно отгрузки перед сохранением и после ошибки), и отключённых тоже: они могут быть в исправляемой
    /// продаже.
    /// </summary>
    public async Task<List<CrmStockItem>> StockItemsAsync(string? query, int take, CancellationToken ct, Guid? clientId = null, IReadOnlyCollection<Guid>? ids = null)
    {
        var warehouse = await stock.DefaultWarehouseIdAsync(ct);
        var q = ids is { Count: > 0 } ? db.ProcurementItems.AsNoTracking().Where(i => ids.Contains(i.Id)) : db.ProcurementItems.AsNoTracking().Where(i => i.IsActive);
        if (ids is { Count: > 0 })
        {
            take = ids.Count;
        }
        else if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim().ToLower();
            q = q.Where(i => i.Sku.ToLower().Contains(text) || i.Name.ToLower().Contains(text));
        }

        var items = await q.OrderBy(i => i.Name).ThenBy(i => i.Sku).Take(Math.Clamp(take, 1, MaxSaleLines)).Select(i => new { i.Id, i.Sku, i.Name, i.UnitCode }).ToListAsync(ct);
        var found = items.Select(i => i.Id).ToList();
        var balances = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.WarehouseId == warehouse && found.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => (b.OnHand, b.Reserved), ct);
        var recent = await db.CrmSales.AsNoTracking().Where(s => s.ItemId != null && found.Contains(s.ItemId.Value) && s.Price != null)
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.CreatedAt).Take(2000).Select(s => new { ItemId = s.ItemId!.Value, s.ClientId, s.Price }).ToListAsync(ct);
        var prices = recent.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => (g.FirstOrDefault(s => s.ClientId == clientId) ?? g.First()).Price);
        var incoming = await db.ProcurementStockMovements.AsNoTracking().Where(m => found.Contains(m.ItemId) && m.UnitCost != null && m.Quantity > 0)
            .OrderByDescending(m => m.CreatedAt).Take(2000).Select(m => new { m.ItemId, m.UnitCost }).ToListAsync(ct);
        var costs = incoming.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.First().UnitCost);
        return items.Select(i =>
        {
            var (onHand, reserved) = balances.GetValueOrDefault(i.Id);
            return new CrmStockItem(i.Id, i.Sku, i.Name, i.UnitCode, onHand, reserved, Math.Max(0, onHand - reserved), prices.GetValueOrDefault(i.Id),
                costs.GetValueOrDefault(i.Id));
        }).ToList();
    }

    // ---------- Продажа ----------

    /// <summary>Провести продажу. Повтор с тем же ключом формы возвращает уже проведённую.</summary>
    public Task<CrmSalePosted> CreateSaleDocumentAsync(CrmContext ctx, CrmSaleDocumentInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (await PostedByKeyAsync(input.ClientKey, ct) is { } done)
        {
            return done;
        }

        var doc = await PostSaleAsync(ctx, input, null, ct);
        Audit(ctx, "crm.sale.create", "crm.client", doc.ClientId, new { Sale = doc.Id, doc.Number, doc.Date, Amount = doc.Lines.Sum(l => l.Amount) });
        await db.SaveChangesAsync(ct);
        return Posted(doc);
    });

    /// <summary>
    /// Отменить продажу: причина обязательна; товар возвращается на склад сторно, строки выпадают из журнала, расчётов и сводок. Повторная
    /// отмена ничего не делает.
    /// </summary>
    public Task CancelSaleDocumentAsync(CrmContext ctx, Guid id, CrmCancelInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var doc = await SaleDocumentAsync(id, ct);
        RequireEdit(ctx, doc.Client!.ManagerId, "Клиента");
        if (doc.Status == CrmSaleDocumentStatus.Cancelled)
        {
            return true;
        }

        await RequireNotServiceSaleAsync(doc.ServiceTicketId, ct);

        var reason = Reason(input.Reason, "отмены");
        var before = Snapshot(doc);
        await CancelCoreAsync(ctx, doc, reason, ct);
        Change(ctx, CrmChanges.Sale, doc.Id, CrmChanges.Cancel, doc.ClientId, reason, before, null);
        Audit(ctx, "crm.sale.cancel", "crm.client", doc.ClientId, new { Sale = doc.Id, doc.Number, reason });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Исправить продажу: старая отменяется (товар — сторно), новая проводится одной записью и ссылается на старую; причина обязательна,
    /// в журнале исправлений — было и стало.
    /// </summary>
    public Task<CrmSalePosted> CorrectSaleDocumentAsync(CrmContext ctx, Guid id, CrmSaleDocumentInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (await PostedByKeyAsync(input.ClientKey, ct) is { } done)
        {
            return done;
        }

        var doc = await CorrectCoreAsync(ctx, id, input, ct);
        await db.SaveChangesAsync(ct);
        return Posted(doc);
    });

    /// <summary>
    /// Сохранить продажу из окна отгрузки целиком (причина обязательна). Клиент, дата, товары склада и их количества и число позиций те же —
    /// правка на месте: цены, суммы, позиции без склада, направление, срок оплаты, накладная, продавец, примечание; склад не трогается, номер
    /// продажи прежний, в журнале исправлений — было и стало (ничего не изменилось — ничего не пишется). Иначе — исправление продажи: отмена
    /// со сторно и новая продажа одной записью (CorrectSaleDocumentAsync). Возвращает продажу — прежнюю или новую.
    /// </summary>
    public Task<CrmSalePosted> UpdateSaleDocumentAsync(CrmContext ctx, Guid id, CrmSaleDocumentInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (await PostedByKeyAsync(input.ClientKey, ct) is { } done)
        {
            return done;
        }

        var doc = await SaleDocumentAsync(id, ct);
        RequireEdit(ctx, doc.Client!.ManagerId, "Клиента");
        if (doc.Status == CrmSaleDocumentStatus.Cancelled)
        {
            throw new FieldConflictException($"Продажа {doc.Number} отменена — исправлять нечего.");
        }

        await RequireNotServiceSaleAsync(doc.ServiceTicketId, ct);
        var lines = input.Lines ?? [];
        var current = doc.Lines.Where(l => l.CancelledAt == null).OrderBy(l => l.LineNo).ToList();
        var inPlace = input.ClientId == doc.ClientId && input.Date == doc.Date && lines.Count == current.Count
                      && lines.Zip(current).All(x => x.First.ItemId == x.Second.ItemId
                                                     && (x.Second.ItemId is null || (x.First.Quantity is { } q && Math.Round(q, 3) == x.Second.Quantity)));
        if (!inPlace)
        {
            var corrected = await CorrectCoreAsync(ctx, id, input, ct);
            await db.SaveChangesAsync(ct);
            return Posted(corrected);
        }

        var reason = Reason(input.Reason, "исправления");
        var before = Snapshot(doc);
        var client = await db.CrmClients.Include(c => c.Directions).FirstAsync(c => c.Id == doc.ClientId, ct);
        var due = DueDate(input.DueDate, doc.Date, client.PaymentTermDays);
        var (document, notes) = (Text(input.DocumentNumber, 100, "Номер документа"), Text(input.Notes, 2000, "Примечание"));
        var no = 0;
        foreach (var (line, sale) in lines.Zip(current))
        {
            no++;
            var what = lines.Count == 1 ? "" : $"Позиция {no}: ";
            if (sale.ItemId is null)
            {
                sale.Article = Required(line.Article, 200, $"{what}Позиция".Trim());
                sale.Unit = Text(line.Unit, 16, "Единица");
                sale.Quantity = Positive(line.Quantity, $"{what}укажите количество.", $"{what}количество должно быть больше нуля.", 3);
            }

            if (line.Price is < 0 or >= MaxValue)
            {
                throw new FieldValidationException($"{what}цена указана неверно.");
            }

            sale.Price = line.Price is { } p ? Math.Round(p, 2) : null;
            sale.Amount = Positive(line.Amount ?? (sale.Price is { } x ? sale.Quantity * x : null), $"{what}укажите цену или сумму.", $"{what}сумма должна быть больше нуля.", 2);
            sale.DirectionId = await DictionaryAsync(line.DirectionId ?? input.DirectionId, CrmDictionaryKind.Direction, "Направление", sale.DirectionId, ct);
            sale.ManagerId = await SaleManagerAsync(ctx, client.ManagerId, input.ManagerId, sale.ManagerId, ct);
            (sale.DueDate, sale.DocumentNumber, sale.Notes) = (due, document, Text(line.Notes, 2000, "Примечание") ?? notes);
        }

        var after = Snapshot(doc);
        if (JsonSerializer.Serialize(before, ChangeJson) == JsonSerializer.Serialize(after, ChangeJson))
        {
            return Posted(doc);
        }

        var now = clock.GetUtcNow();
        foreach (var sale in current)
        {
            sale.UpdatedAt = now;
        }

        doc.UpdatedAt = now;
        TouchClient(client, doc.Date, current.Select(l => l.DirectionId));
        Change(ctx, CrmChanges.Sale, doc.Id, CrmChanges.Update, doc.ClientId, reason, before, after);
        Audit(ctx, "crm.sale.update", "crm.client", doc.ClientId, new { Sale = doc.Id, doc.Number, Amount = current.Sum(l => l.Amount), reason });
        await db.SaveChangesAsync(ct);
        return Posted(doc);
    });

    private async Task<CrmSaleDocument> CorrectCoreAsync(CrmContext ctx, Guid id, CrmSaleDocumentInput input, CancellationToken ct)
    {
        var old = await SaleDocumentAsync(id, ct);
        RequireEdit(ctx, old.Client!.ManagerId, "Клиента");
        if (old.Status == CrmSaleDocumentStatus.Cancelled)
        {
            throw new FieldConflictException($"Продажа {old.Number} отменена — исправлять нечего.");
        }

        await RequireNotServiceSaleAsync(old.ServiceTicketId, ct);

        var reason = Reason(input.Reason, "исправления");
        var before = Snapshot(old);
        await CancelCoreAsync(ctx, old, reason, ct);
        var doc = await PostSaleAsync(ctx, input, old, ct);
        Change(ctx, CrmChanges.Sale, old.Id, CrmChanges.Correct, old.ClientId, reason, before, Snapshot(doc));
        Audit(ctx, "crm.sale.correct", "crm.client", doc.ClientId, new { Sale = doc.Id, doc.Number, Replaces = old.Number, reason });
        return doc;
    }

    /// <summary>Продажа целиком: позиции, складские документы, отмена, исправления и журнал изменений.</summary>
    public async Task<CrmSaleDocumentView> GetSaleDocumentAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var doc = await db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Where(d => d.Id == id).Select(d => new
        {
            d.Id, d.Number, d.Date, d.Status, d.StockDocumentId, d.ReversalDocumentId, d.CancelledAt, d.CancelReason, d.ReplacesId, d.CreatedAt,
            Client = new CrmRef(d.ClientId, d.Client!.Name),
            ClientManagerId = d.Client.ManagerId,
            CancelledBy = d.CancelledBy == null ? null : new CrmRef(d.CancelledBy.Id, d.CancelledBy.FullName),
            CreatedBy = d.CreatedBy == null ? null : new CrmRef(d.CreatedBy.Id, d.CreatedBy.FullName),
            Lines = d.Lines.OrderBy(l => l.LineNo).Select(l => new CrmSaleDocumentLine(l.Id, l.Item == null ? null : new CrmRef(l.Item.Id, l.Item.Sku + " " + l.Item.Name),
                l.Article, l.Quantity, l.Unit, l.Price, l.Amount, l.Direction == null ? null : new CrmRef(l.Direction.Id, l.Direction.Name), l.DueDate, l.Notes,
                l.DocumentNumber, l.Manager == null ? null : new CrmRef(l.Manager.Id, l.Manager.FullName))).ToList(),
        }).FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Продажа не найдена.");
        var stockIds = new[] { doc.StockDocumentId, doc.ReversalDocumentId }.OfType<Guid>().ToList();
        var stockNumbers = await db.ProcurementStockDocuments.AsNoTracking().Where(d => stockIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Number, ct);
        var replaces = doc.ReplacesId is { } r
            ? await db.CrmSaleDocuments.AsNoTracking().Where(d => d.Id == r).Select(d => new CrmRef(d.Id, d.Number)).FirstOrDefaultAsync(ct)
            : null;
        var replacedBy = await db.CrmSaleDocuments.AsNoTracking().Where(d => d.ReplacesId == id).Select(d => new CrmRef(d.Id, d.Number)).FirstOrDefaultAsync(ct);
        var changes = await ChangesAsync(CrmChanges.Sale, [id], ct);
        return new CrmSaleDocumentView(doc.Id, doc.Number, doc.Client, doc.Date, doc.Status.ToString(), doc.Lines.Sum(l => l.Amount),
            doc.StockDocumentId is { } s ? stockNumbers.GetValueOrDefault(s) : null, doc.ReversalDocumentId is { } rv ? stockNumbers.GetValueOrDefault(rv) : null,
            doc.CancelledAt, doc.CancelledBy, doc.CancelReason, replaces, replacedBy, doc.CreatedBy, doc.CreatedAt, doc.Lines, changes,
            CanEdit(ctx, doc.ClientManagerId) && doc.Status == CrmSaleDocumentStatus.Posted);
    }

    /// <summary>
    /// Продажа по сервисной заявке исправляется только из заявки: запчасти — возвратом (склад и сумма продажи вместе), услуги — возвратом заявки
    /// в работу. Иначе разойдутся склад, выдача по заявке и её оплата.
    /// </summary>
    private async Task RequireNotServiceSaleAsync(Guid? ticketId, CancellationToken ct)
    {
        if (ticketId is { } id)
        {
            var number = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Id == id).Select(t => t.Number).FirstAsync(ct);
            throw new FieldConflictException(
                $"Это продажа по сервисной заявке №{number} — она исправляется в заявке: запчасти — возвратом, услуги — возвратом заявки в работу.");
        }
    }

    /// <summary>Оплата по сервисной заявке (или возврат денег по ней) исправляется только в кассе сервиса — в заявке.</summary>
    private async Task RequireNotServiceReceiptAsync(CrmReceipt receipt, CancellationToken ct)
    {
        var number = await db.CrmServicePayments.AsNoTracking().Where(p => p.ReceiptId == receipt.Id).Select(p => (int?)p.Ticket!.Number).FirstOrDefaultAsync(ct);
        if (number is not null || receipt.RefundOfId is not null)
        {
            throw new FieldConflictException(number is { } n
                ? $"Это оплата по сервисной заявке №{n} — её отменяют и исправляют в кассе сервиса (в заявке), чтобы не разошлись оплата заявки и журнал."
                : "Это возврат денег клиенту — его отменяют в кассе сервиса (в заявке).");
        }
    }

    /// <summary>Журнал исправлений по записям (новые сверху).</summary>
    private async Task<List<CrmChangeRow>> ChangesAsync(string entity, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.CrmChanges.AsNoTracking().Where(c => c.Entity == entity && ids.Contains(c.EntityId)).OrderByDescending(c => c.CreatedAt)
            .Select(c => new CrmChangeRow(c.Id, c.CreatedAt, c.Actor == null ? null : new CrmRef(c.Actor.Id, c.Actor.FullName), c.Entity, c.EntityId, c.Action, c.Reason,
                c.Before, c.After))
            .ToListAsync(ct);

    private async Task<CrmSalePosted?> PostedByKeyAsync(Guid? key, CancellationToken ct)
    {
        if (key is not { } k)
        {
            return null;
        }

        var doc = await db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Where(d => d.ClientKey == k)
            .Select(d => new { d.Id, d.Number, Line = d.Lines.OrderBy(l => l.LineNo).Select(l => l.Id).FirstOrDefault() }).FirstOrDefaultAsync(ct);
        return doc is null ? null : new CrmSalePosted(doc.Id, doc.Number, doc.Line);
    }

    private static CrmSalePosted Posted(CrmSaleDocument doc) => new(doc.Id, doc.Number, doc.Lines.OrderBy(l => l.LineNo).First().Id);

    /// <summary>Продажа с клиентом и всеми строками (и отменёнными) — для отмены и исправления.</summary>
    private async Task<CrmSaleDocument> SaleDocumentAsync(Guid id, CancellationToken ct) =>
        await db.CrmSaleDocuments.IgnoreQueryFilters().Include(d => d.Client).Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct)
        ?? throw new FieldNotFoundException("Продажа не найдена.");

    /// <summary>
    /// Новая продажа (не сохраняет): клиент и права, дата, срок оплаты, продавец, позиции; товары склада списываются складским документом
    /// «Отгрузка»; клиент становится действующим, направления позиций — его. replaces — исправляемая продажа (уже отменена этой же записью).
    /// </summary>
    private async Task<CrmSaleDocument> PostSaleAsync(CrmContext ctx, CrmSaleDocumentInput input, CrmSaleDocument? replaces, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        var client = await db.CrmClients.Include(c => c.Directions).FirstOrDefaultAsync(c => c.Id == clientId, ct) ?? throw new FieldValidationException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        var date = input.Date ?? throw new FieldValidationException("Укажите дату отгрузки.");
        CheckDate(date, replaces?.Date, "Дата отгрузки");
        var due = DueDate(input.DueDate, date, client.PaymentTermDays);
        var old = replaces?.Lines.OrderBy(l => l.LineNo).FirstOrDefault();
        var direction = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", old?.DirectionId, ct);
        var manager = await SaleManagerAsync(ctx, client.ManagerId, input.ManagerId, old?.ManagerId, ct);
        var (document, notes) = (Text(input.DocumentNumber, 100, "Номер документа"), Text(input.Notes, 2000, "Примечание"));

        var lines = input.Lines ?? [];
        if (lines.Count == 0)
        {
            throw new FieldValidationException("Добавьте позицию.");
        }

        if (lines.Count > MaxSaleLines)
        {
            throw new FieldValidationException($"В одной продаже — до {MaxSaleLines} позиций.");
        }

        var itemIds = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await db.ProcurementItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var keptItems = replaces?.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).ToHashSet() ?? [];
        var doc = new CrmSaleDocument
        {
            Number = await numbers.NextAsync(SalePrefix, ct), ClientId = client.Id, Client = client, Date = date, ClientKey = input.ClientKey, ReplacesId = replaces?.Id,
            CreatedById = ctx.UserId,
        };
        db.CrmSaleDocuments.Add(doc);
        var no = 0;
        foreach (var line in lines)
        {
            no++;
            var what = lines.Count == 1 ? "" : $"Позиция {no}: ";
            string article;
            string? unit;
            ProcurementItem? item = null;
            if (line.ItemId is { } itemId)
            {
                item = items.GetValueOrDefault(itemId) ?? throw new FieldValidationException($"{what}товар не найден на складе.");
                if (!item.IsActive && !keptItems.Contains(item.Id))
                {
                    throw new FieldValidationException($"{what}товар «{item.Name}» отключён — его не продают.");
                }

                article = Cut($"{item.Sku} {item.Name}", 200);
                unit = item.UnitCode;
            }
            else
            {
                article = Required(line.Article, 200, $"{what}Позиция".Trim());
                unit = Text(line.Unit, 16, "Единица");
            }

            var quantity = Positive(line.Quantity, $"{what}укажите количество.", $"{what}количество должно быть больше нуля.", 3);
            if (line.Price is < 0 or >= MaxValue)
            {
                throw new FieldValidationException($"{what}цена указана неверно.");
            }

            var price = line.Price is { } p ? Math.Round(p, 2) : (decimal?)null;
            var amount = Positive(line.Amount ?? (price is { } x ? quantity * x : null), $"{what}укажите цену или сумму.", $"{what}сумма должна быть больше нуля.", 2);
            var lineDirection = line.DirectionId is { } d ? await DictionaryAsync(d, CrmDictionaryKind.Direction, "Направление", old?.DirectionId, ct) : direction;
            doc.Lines.Add(new CrmSale
            {
                SaleDocumentId = doc.Id, LineNo = no, ClientId = client.Id, DirectionId = lineDirection, Date = date, Article = article, Quantity = quantity, Unit = unit,
                Price = price, Amount = amount, DueDate = due, DocumentNumber = document, ManagerId = manager, Notes = Text(line.Notes, 2000, "Примечание") ?? notes,
                ItemId = item?.Id, CreatedById = ctx.UserId,
            });
        }

        if (items.Count > 0)
        {
            await ShipAsync(ctx, doc, items, client.Name, ct);
        }

        TouchClient(client, date, doc.Lines.Select(l => l.DirectionId));
        return doc;
    }

    /// <summary>Списать товары продажи со склада продаж документом «Отгрузка» (SHP-…): позиция с партиями — из годных партий по сроку (FEFO).</summary>
    private async Task ShipAsync(CrmContext ctx, CrmSaleDocument doc, IReadOnlyDictionary<Guid, ProcurementItem> items, string clientName, CancellationToken ct)
    {
        var warehouse = await SaleWarehouseAsync(ct);
        var balances = await stock.BalancesAsync(warehouse.Id, items.Keys, ct);
        var stockDoc = await stock.DocumentAsync(ProcurementStockDocumentKind.Sale, warehouse.Id, ctx.UserId, ct);
        stockDoc.Reference = doc.Number;
        stockDoc.Comment = Cut($"Продажа {doc.Number}: {clientName}", 1000);
        doc.WarehouseId = warehouse.Id;
        doc.StockDocumentId = stockDoc.Id;
        foreach (var line in doc.Lines.Where(l => l.ItemId is not null).OrderBy(l => l.LineNo))
        {
            var item = items[line.ItemId!.Value];
            var label = $"{item.Sku} {item.Name}";
            var balance = balances[item.Id];
            if (stock.Tracks(item.Id))
            {
                foreach (var (batch, quantity) in await stock.PickAsync(balance, warehouse.Name, label, line.Quantity, null, usableOnly: true, keepReserve: true, ct))
                {
                    stock.MoveBatch(stockDoc, balance, batch, ProcurementMovementKind.Sale, -quantity, label);
                }
            }
            else
            {
                stock.Move(stockDoc, balance, ProcurementMovementKind.Sale, -line.Quantity, label);
            }
        }
    }

    /// <summary>Отмена (не сохраняет): товар — сторно складского документа продажи, продажа и строки — с отметкой отмены.</summary>
    private async Task CancelCoreAsync(CrmContext ctx, CrmSaleDocument doc, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (doc.StockDocumentId is { } stockId)
        {
            var original = await db.ProcurementStockDocuments.AsNoTracking().FirstAsync(d => d.Id == stockId, ct);
            var movements = await db.ProcurementStockMovements.AsNoTracking().Where(m => m.DocumentId == stockId).OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).ToListAsync(ct);
            var itemIds = movements.Select(m => m.ItemId).Distinct().ToList();
            var labels = await db.ProcurementItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => $"{i.Sku} {i.Name}", ct);
            var reversal = await stock.DocumentAsync(ProcurementStockDocumentKind.Reversal, original.WarehouseId, ctx.UserId, ct);
            reversal.ReversesDocumentId = original.Id;
            reversal.Reference = original.Number;
            reversal.Comment = Cut($"Отмена продажи {doc.Number}: {reason}", 1000);
            foreach (var m in movements.Where(m => m.Quantity != 0))
            {
                var balance = (await stock.BalancesAsync(m.WarehouseId, [m.ItemId], ct))[m.ItemId];
                var label = labels.GetValueOrDefault(m.ItemId, "Позиция");
                if (m.BatchId is { } batchId)
                {
                    var batch = await db.ProcurementBatches.FirstAsync(b => b.Id == batchId, ct);
                    stock.MoveBatch(reversal, balance, await stock.BatchBalanceAsync(m.WarehouseId, batch, ct), ProcurementMovementKind.Reversal, -m.Quantity, label);
                }
                else
                {
                    stock.Move(reversal, balance, ProcurementMovementKind.Reversal, -m.Quantity, label);
                }
            }

            doc.ReversalDocumentId = reversal.Id;
        }

        doc.Status = CrmSaleDocumentStatus.Cancelled;
        doc.CancelledAt = now;
        doc.CancelledById = ctx.UserId;
        doc.CancelReason = reason;
        doc.UpdatedAt = now;
        foreach (var line in doc.Lines)
        {
            line.CancelledAt ??= now;
        }
    }

    // ---------- Общее ----------

    /// <summary>Срок оплаты: указанный (не раньше отгрузки, не позже года) или дата + отсрочка клиента (по умолчанию 30 дней).</summary>
    private static DateOnly DueDate(DateOnly? requested, DateOnly date, int? termDays)
    {
        var due = requested ?? date.AddDays(termDays ?? DefaultTermDays);
        if (due < date)
        {
            throw new FieldValidationException("Срок оплаты не может быть раньше отгрузки.");
        }

        if (due.DayNumber - date.DayNumber > 366)
        {
            throw new FieldValidationException("Срок оплаты — не позже года после отгрузки.");
        }

        return due;
    }

    /// <summary>Продавец: себя или менеджера клиента может записать любой, другого — руководитель; пусто — менеджер клиента.</summary>
    private async Task<Guid?> SaleManagerAsync(CrmContext ctx, Guid? clientManager, Guid? requested, Guid? current, CancellationToken ct)
    {
        if (requested == current || requested is not { } m)
        {
            return requested;
        }

        if (!ctx.Manages && m != ctx.UserId && m != clientManager)
        {
            throw new FieldForbiddenException("Записать продажу на другого менеджера может руководитель продаж.");
        }

        return await db.Users.AnyAsync(u => u.Id == m && u.IsActive, ct) ? m : throw new FieldValidationException("Менеджер не найден.");
    }

    /// <summary>Клиент купил: лид — всегда действующий, «спящий» и потерянный — если отгрузка свежая; направления позиций — его направления.</summary>
    private void TouchClient(CrmClient client, DateOnly date, IEnumerable<Guid?> directions)
    {
        var revive = client.Status == CrmClientStatus.Lead || (client.Status != CrmClientStatus.Active && date >= Today.AddDays(-ReviveDays));
        if (revive)
        {
            client.Status = CrmClientStatus.Active;
            client.UpdatedAt = clock.GetUtcNow();
        }

        foreach (var d in directions.OfType<Guid>().Distinct())
        {
            if (client.Directions.All(x => x.DirectionId != d) && !db.CrmClientDirections.Local.Any(x => x.ClientId == client.Id && x.DirectionId == d))
            {
                db.CrmClientDirections.Add(new CrmClientDirection { ClientId = client.Id, DirectionId = d });
            }
        }
    }

    private static string Reason(string? value, string what) =>
        Text(value, 1000, "Причина") ?? throw new FieldValidationException($"Укажите причину {what}.");

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    private void Change(CrmContext ctx, string entity, Guid id, string action, Guid? clientId, string reason, object? before, object? after) =>
        db.CrmChanges.Add(new CrmChange
        {
            Entity = entity, EntityId = id, Action = action, ClientId = clientId, ActorId = ctx.UserId, Reason = reason,
            Before = before is null ? null : JsonSerializer.Serialize(before, ChangeJson), After = after is null ? null : JsonSerializer.Serialize(after, ChangeJson),
        });

    /// <summary>Снимок продажи для журнала исправлений.</summary>
    private static object Snapshot(CrmSaleDocument doc) => new
    {
        doc.Number,
        doc.Date,
        Client = doc.Client?.Name,
        Amount = Plain(doc.Lines.Sum(l => l.Amount)),
        Lines = doc.Lines.OrderBy(l => l.LineNo)
            .Select(l => new { l.Article, Quantity = Plain(l.Quantity), l.Unit, Price = Plain(l.Price), Amount = Plain(l.Amount), l.DueDate, l.DocumentNumber, l.Notes, l.DirectionId, l.ManagerId })
            .ToList(),
    };

    /// <summary>Снимок строки журнала для журнала исправлений.</summary>
    private static object Snapshot(CrmSale sale, string? client) => new
    {
        sale.Date, Client = client, sale.Article, Quantity = Plain(sale.Quantity), sale.Unit, Price = Plain(sale.Price), Amount = Plain(sale.Amount), sale.DueDate, sale.DocumentNumber,
        sale.DirectionId, sale.ManagerId, sale.Notes,
    };

    /// <summary>Снимок оплаты для журнала исправлений.</summary>
    private static object Snapshot(CrmReceipt receipt, string? client) => new
    {
        receipt.Date, Client = client, Amount = Plain(receipt.Amount), Method = receipt.Method.ToString(), receipt.DocumentNumber, receipt.DirectionId, receipt.Notes,
    };

    /// <summary>Число без незначащих нулей (70000.00 → 70000): снимки «было» и «стало» сравниваются и читаются одинаково.</summary>
    private static decimal Plain(decimal value) => value / 1.0000000000000000000000000000m;

    private static decimal? Plain(decimal? value) => value is { } v ? Plain(v) : null;
}

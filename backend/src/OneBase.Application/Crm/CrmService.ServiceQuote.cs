using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// КП по платной сервисной заявке — то же КП CRM (номер «ДД/ММ-N», цена по марже CrmQuoteMath, НДС сверху, журнал исправлений), собранное из
/// заявки: проведённые выезды — стоимость выезда, диагностики и работ отдельными строками, стоимость работ по ремонту из диагноза, запчасти —
/// имеющееся на складе по складской себестоимости («в наличии»), недостающее — по цене поставщика из заказа или предложения («под заказ»,
/// инвойс) или по закупке, указанной вручную. Смешанный случай — одно КП, у каждой строки свой источник цены. У заявки одно действующее
/// КП: черновик пересобирается на месте, выставленное или принятое — отменяется с причиной, и собирается новая редакция. Статус КП
/// (выставлено, принято, отказ) меняет статус заявки; заказ недостающего у поставщика — после согласования КП и предоплаты.
/// </summary>
public sealed partial class CrmService
{
    private const string ServiceUnit = "усл.";

    /// <summary>Строка КП из заявки: строка формы КП, что это (выезд, диагностика, работы, запчасть), откуда (строка запчасти или выезд), источник закупки.</summary>
    private sealed record ServiceQuoteLine(CrmQuoteLineInput Line, CrmQuoteServiceKind Kind, Guid? PartId, Guid? VisitId, CrmServiceCostSource? CostSource);

    private static CrmContext QuoteContext(ServiceContext ctx) => new(ctx.UserId, ctx.Manages);

    private static string PercentText(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Собрать КП из платной заявки после диагноза. Черновик действующего КП пересобирается на месте; выставленное или принятое отменяется с
    /// причиной (обязательна) — собирается новая редакция; после отказа клиента — новое КП. Строки запчастей ссылаются на строки заявки, их
    /// сумма в заявке — по КП. Возвращает КП.
    /// </summary>
    public Task<Guid> BuildServiceQuoteAsync(ServiceContext ctx, Guid id, ServiceQuoteInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await EditableTicketAsync(ctx, id, ct);
        RequireDiagnosed(t);
        if (t.Warranty != false)
        {
            throw new FieldConflictException("Гарантийный случай бесплатен для клиента — КП не нужно.");
        }

        var client = await db.CrmClients.AsNoTracking().Where(c => c.Id == t.ClientId)
            .Select(c => new { c.Name, c.ManagerId, Region = c.Region == null ? null : c.Region.Name }).FirstAsync(ct);
        var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
        var previous = ServiceTicketSync.ActiveQuote(quotes);
        var settings = await QuoteSettingsEntityAsync(ct);
        var prepay = Percent(input.PrepaymentPercent, previous?.PrepaymentPercent ?? 100m, 0, 100, "Предоплата");
        var parts = await serviceSync.StockPartsAsync(t.Id, ct);
        var (lines, days) = await ServiceQuoteLinesAsync(t, parts, input.Costs, ct);
        if (lines.Count == 0)
        {
            throw new FieldConflictException("В КП нечего включить: нет стоимости выезда, диагностики и работ, нет запчастей. Укажите стоимость работ в диагнозе или добавьте запчасти.");
        }

        var rates = await db.FinanceRates.AsNoTracking().Where(r => r.Currency == "EUR" || r.Currency == "USD").ToDictionaryAsync(r => r.Currency, r => r.Rate, ct);
        var equipment = t.EquipmentId is { } eq
            ? await db.CrmEquipment.AsNoTracking().Where(e => e.Id == eq)
                .Select(e => new { Manufacturer = e.Manufacturer == null ? null : e.Manufacturer.Name, e.Model, e.SerialNumber }).FirstOrDefaultAsync(ct)
            : null;
        var generatedTerms = prepay == 100 ? "100% предоплата"
            : prepay == 0 ? "Оплата после выполнения работ"
            : $"Предоплата {PercentText(prepay)}%, остаток — после выполнения работ";
        var payment = Text(input.PaymentTerms, 500, "Условия оплаты")
                      ?? (previous is not null && previous.PrepaymentPercent == prepay && previous.PaymentTerms is { } kept ? kept : generatedTerms);
        var hasParts = lines.Any(l => l.Kind == CrmQuoteServiceKind.Part);
        var delivery = Text(input.DeliveryTime, 500, "Срок поставки")
                       ?? (!hasParts ? null
                           : lines.All(l => l.Kind != CrmQuoteServiceKind.Part || l.Line.Source == nameof(CrmQuoteLineSource.Stock)) ? "Запчасти в наличии на складе"
                           : days is { } d ? $"Недостающие запчасти — до {d} дн. с момента оплаты"
                           : settings.DeliveryTime);
        var date = Today;
        var form = new CrmQuoteInput(t.ClientId, t.EquipmentId, null, date, CrmQuoteMath.ValidUntil(date, settings.ValidDays), client.Name, client.Region,
            equipment is null ? null : EquipmentLine(equipment.Manufacturer, equipment.Model, equipment.SerialNumber),
            input.VatPercent ?? previous?.VatPercent ?? settings.VatPercent, input.MarginPercent ?? previous?.MarginPercent ?? settings.MarginPercent,
            input.DutyPercent ?? previous?.DutyPercent ?? settings.DutyPercent, previous?.RoundTo ?? settings.RoundTo,
            rates.TryGetValue("EUR", out var eur) ? eur : previous?.EurRate, rates.TryGetValue("USD", out var usd) ? usd : previous?.UsdRate, 0, "EUR", payment,
            delivery, settings.DeliveryTerms, $"Сервисная заявка №{t.Number}", lines.Select(l => l.Line with { EquipmentId = t.EquipmentId }).ToList());

        var crm = QuoteContext(ctx);
        CrmQuote quote;
        string text;
        if (previous is { Status: CrmQuoteStatus.Draft })
        {
            quote = previous;
            await ApplyQuoteAsync(quote, form, client.Name, ct);
            quote.UpdatedAt = clock.GetUtcNow();
            text = $"КП № {quote.Number} пересобрано";
        }
        else
        {
            string? cancelled = null;
            if (previous is { Status: CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted })
            {
                var reason = Reason(input.Reason, "новой редакции КП (прежнее уже выставлено клиенту)");
                var before = previous.Status.ToString();
                previous.Status = CrmQuoteStatus.Cancelled;
                previous.CancelledAt = clock.GetUtcNow();
                previous.CancelledById = ctx.UserId;
                previous.CancelReason = Cut($"Новая редакция по сервисной заявке №{t.Number}: {reason}", 1000);
                previous.UpdatedAt = clock.GetUtcNow();
                Change(crm, CrmChanges.Quote, previous.Id, CrmChanges.Cancel, previous.ClientId, previous.CancelReason, new { status = before }, null);
                Audit(crm, "crm.quote.cancel", "crm.quote", previous.Id, new { previous.Number, reason });
                cancelled = $"; прежнее КП № {previous.Number} отменено: {reason}";
            }

            quote = new CrmQuote
            {
                Number = "", BuyerName = client.Name, ClientId = t.ClientId, ManagerId = client.ManagerId ?? ctx.UserId, CreatedById = ctx.UserId,
                CopiedFromId = previous?.Id, ServiceTicketId = t.Id,
            };
            await ApplyQuoteAsync(quote, form, client.Name, ct);
            db.CrmQuotes.Add(quote);
            Audit(crm, "crm.quote.create", "crm.quote", quote.Id, new { quote.Number, quote.Total, Ticket = t.Number });
            text = $"Собрано КП № {quote.Number}{cancelled}";
        }

        quote.PrepaymentPercent = prepay;
        var built = quote.Lines.OrderBy(l => l.LineNo).ToList();
        for (var i = 0; i < built.Count; i++)
        {
            (built[i].ServiceKind, built[i].ServicePartId, built[i].ServiceVisitId, built[i].CostSource) = (lines[i].Kind, lines[i].PartId, lines[i].VisitId, lines[i].CostSource);
        }

        SyncPartAmounts(parts, built);
        serviceSync.Event(t.Id, CrmServiceEventKind.Quote, ctx.UserId,
            $"{text}: {ProcurementRules.Money(quote.Total)} сум с НДС, предоплата {PercentText(prepay)}% ({ProcurementRules.Money(ServiceTicketSync.PrepaymentOf(quote))} сум)",
            "quote", quote.Id);
        await serviceSync.RefreshAsync(t, ctx.UserId, ct);
        Audit(ctx, "service.ticket.quote", t.Id, new { t.Number, Quote = quote.Number, quote.Total });
        await db.SaveChangesAsync(ct);
        return quote.Id;
    });

    /// <summary>Сумма строки запчасти в заявке — по строкам КП (без НДС).</summary>
    private void SyncPartAmounts(IEnumerable<CrmServicePart> parts, IReadOnlyCollection<CrmQuoteLine> lines)
    {
        foreach (var part in parts)
        {
            var amount = lines.Where(l => l.ServicePartId == part.Id).Sum(l => l.Amount);
            if (amount != part.Amount)
            {
                (part.Amount, part.UpdatedAt) = (amount, ServiceNow);
            }
        }
    }

    /// <summary>
    /// Строки КП из заявки. Выезды (проведённые, по дате) — стоимость выезда, диагностики и работ отдельными строками; стоимость работ по
    /// ремонту из диагноза; запчасти — часть со склада (переданная в снабжение — сколько зарезервировано из наличия; ещё не переданная — сколько
    /// сейчас свободно) по последней цене прихода, недостающее — по цене поставщика (заказ, иначе выбранное или последнее предложение) или по
    /// закупке вручную. Цена продажи, указанная в строке запчасти, — цена в КП. Возвращает и наибольший срок поставки из предложений, дней.
    /// </summary>
    private async Task<(List<ServiceQuoteLine> Lines, int? DeliveryDays)> ServiceQuoteLinesAsync(CrmServiceTicket t, IReadOnlyList<CrmServicePart> parts,
        IReadOnlyList<ServiceQuoteCost>? costs, CancellationToken ct)
    {
        var result = new List<ServiceQuoteLine>();
        await db.CrmServiceVisits.Where(v => v.TicketId == t.Id).LoadAsync(ct);
        var visits = db.CrmServiceVisits.Local.Where(v => v.TicketId == t.Id && v.Status == CrmServiceVisitStatus.Done).OrderBy(v => v.Date).ThenBy(v => v.CreatedAt);
        foreach (var v in visits)
        {
            var day = v.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            if (v.VisitFee > 0)
            {
                result.Add(Work($"Выезд инженера {day}", v.VisitFee, CrmQuoteServiceKind.Visit, v.Id));
            }

            if (v.DiagnosticsFee > 0)
            {
                result.Add(Work($"Диагностика {day}", v.DiagnosticsFee, CrmQuoteServiceKind.Diagnostics, v.Id));
            }

            if (v.LaborAmount > 0)
            {
                result.Add(Work($"Работы {day}{(string.IsNullOrWhiteSpace(v.Summary) ? "" : $": {v.Summary.Trim()}")}", v.LaborAmount, CrmQuoteServiceKind.Labor, v.Id));
            }
        }

        if (t.RepairPrice is { } repair && repair > 0)
        {
            result.Add(Work($"Работы по ремонту{(string.IsNullOrWhiteSpace(t.RequiredWork) ? "" : $": {t.RequiredWork.Trim()}")}", repair, CrmQuoteServiceKind.Labor, null));
        }

        var manual = new Dictionary<Guid, ServiceQuoteCost>();
        foreach (var c in costs ?? [])
        {
            var part = parts.FirstOrDefault(p => p.Id == c.PartId) ?? throw new FieldValidationException("Своя закупка указана для запчасти не из этой заявки (или строка отменена).");
            if (c.UnitCost is null)
            {
                continue;
            }

            if (c.UnitCost <= 0 || c.UnitCost > ProcurementRules.MaxPrice || decimal.Round(c.UnitCost.Value, 4) != c.UnitCost)
            {
                throw new FieldValidationException($"«{PartLabel(part)}»: закупка — больше нуля, не больше четырёх знаков после запятой.");
            }

            manual[c.PartId] = c;
        }

        int? days = null;
        if (parts.Count == 0)
        {
            return (result, days);
        }

        var itemIds = parts.Select(p => p.ItemId!.Value).Distinct().ToList();
        var requestItemIds = parts.Where(p => p.RequestItemId is not null).Select(p => p.RequestItemId!.Value).ToList();
        await db.ProcurementRequestItems.Where(i => requestItemIds.Contains(i.Id)).LoadAsync(ct);
        var requestItems = db.ProcurementRequestItems.Local.Where(i => requestItemIds.Contains(i.Id)).ToDictionary(i => i.Id);
        var units = await db.ProcurementItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.UnitCode, ct);
        var warehouse = await stock.DefaultWarehouseIdAsync(ct);
        var free = await FreeStockAsync(warehouse, itemIds, ct);
        var stockCosts = await LastCostsAsync(itemIds, ct);
        var invoices = await InvoiceCostsAsync(requestItemIds, ct);
        foreach (var p in parts)
        {
            var label = PartLabel(p);
            var itemId = p.ItemId!.Value;
            decimal fromStock;
            if (p.RequestItemId is { } sent && requestItems.GetValueOrDefault(sent) is { } item)
            {
                fromStock = Math.Min(p.Quantity, item.FromStock);
            }
            else
            {
                var have = free.GetValueOrDefault(itemId);
                fromStock = Math.Min(p.Quantity, have);
                free[itemId] = have - fromStock;
            }

            var toOrder = p.Quantity - fromStock;
            var own = manual.GetValueOrDefault(p.Id);
            var ownCurrency = own is null ? "UZS" : Currency(own.Currency, "UZS", label);
            decimal? price = p.Price is > 0 ? p.Price : null;
            var unit = units.GetValueOrDefault(itemId) ?? PieceUnit;
            if (fromStock > 0)
            {
                (decimal? cost, string currency, CrmServiceCostSource? source) = stockCosts.GetValueOrDefault(itemId) is { } sc ? (sc, "UZS", CrmServiceCostSource.Stock)
                    : own?.UnitCost is { } oc ? (oc, ownCurrency, CrmServiceCostSource.Manual)
                    : price is not null ? ((decimal?)null, "UZS", (CrmServiceCostSource?)null)
                    : throw new FieldConflictException($"«{label}»: у позиции на складе нет себестоимости (не было прихода с ценой) — укажите закупку вручную или цену продажи в строке.");
                result.Add(new ServiceQuoteLine(new CrmQuoteLineInput(itemId, nameof(CrmQuoteLineSource.Stock), p.Article, p.Name, fromStock, unit, cost, currency, null, price),
                    CrmQuoteServiceKind.Part, p.Id, null, source));
            }

            if (toOrder > 0)
            {
                (decimal Price, int? Days)? invoice = p.RequestItemId is { } requestItem && invoices.TryGetValue(requestItem, out var found) ? found : null;
                (decimal? cost, string currency, CrmServiceCostSource? source) = own?.UnitCost is { } oc ? (oc, ownCurrency, CrmServiceCostSource.Manual)
                    : invoice is { } inv ? (inv.Price, "UZS", CrmServiceCostSource.Invoice)
                    : price is not null ? ((decimal?)null, "UZS", (CrmServiceCostSource?)null)
                    : throw new FieldConflictException(p.RequestItemId is null
                        ? $"«{label}»: на складе не хватает {Qty(toOrder)} {unit} — передайте запчасти в снабжение за ценой поставщика (инвойсом) или укажите закупку вручную."
                        : $"«{label}»: цены поставщика на недостающие {Qty(toOrder)} {unit} ещё нет — дождитесь инвойса от снабжения или укажите закупку вручную.");
                if (source == CrmServiceCostSource.Invoice && invoice?.Days is { } d)
                {
                    days = Math.Max(days ?? 0, d);
                }

                result.Add(new ServiceQuoteLine(new CrmQuoteLineInput(itemId, nameof(CrmQuoteLineSource.Order), p.Article, p.Name, toOrder, unit, cost, currency, null, price),
                    CrmQuoteServiceKind.Part, p.Id, null, source));
            }
        }

        return (result, days);

        static ServiceQuoteLine Work(string name, decimal amount, CrmQuoteServiceKind kind, Guid? visitId) =>
            new(new CrmQuoteLineInput(null, nameof(CrmQuoteLineSource.Manual), null, name.Length <= 500 ? name : name[..499] + "…", 1, ServiceUnit, null, "UZS", null, amount),
                kind, null, visitId, null);
    }

    /// <summary>Свободно на складе: на складе − резерв − непригодные партии.</summary>
    private async Task<Dictionary<Guid, decimal>> FreeStockAsync(Guid warehouse, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        var balances = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.WarehouseId == warehouse && itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => b.OnHand - b.Reserved, ct);
        var unusable = await stock.UnusableAsync(warehouse, itemIds, ct);
        return itemIds.ToDictionary(id => id, id => Math.Max(0, balances.GetValueOrDefault(id) - unusable.GetValueOrDefault(id)));
    }

    /// <summary>
    /// Цена поставщика (инвойс) по позициям заявок снабжения, сум за единицу: из заказа поставщику (последний не отменённый), иначе из
    /// предложения (выбранное, иначе последнее не отклонённое); срок поставки из предложения, дней.
    /// </summary>
    private async Task<Dictionary<Guid, (decimal Price, int? Days)>> InvoiceCostsAsync(IReadOnlyCollection<Guid> requestItemIds, CancellationToken ct)
    {
        if (requestItemIds.Count == 0)
        {
            return [];
        }

        var orders = await db.ProcurementPurchaseOrderItems.AsNoTracking()
            .Where(i => requestItemIds.Contains(i.RequestItemId) && i.UnitPrice > 0 && i.Order!.Status != ProcurementOrderStatus.Cancelled)
            .Select(i => new { i.RequestItemId, i.UnitPrice, i.Order!.CreatedAt }).ToListAsync(ct);
        var offers = await db.ProcurementOfferItems.AsNoTracking()
            .Where(i => requestItemIds.Contains(i.RequestItemId) && i.UnitPrice > 0 && i.Offer!.Status != ProcurementOfferStatus.Rejected)
            .Select(i => new { i.RequestItemId, i.UnitPrice, i.Offer!.Status, i.Offer.CreatedAt, i.Offer.DeliveryDays }).ToListAsync(ct);
        var result = new Dictionary<Guid, (decimal Price, int? Days)>();
        foreach (var id in requestItemIds.Distinct())
        {
            var offer = offers.Where(o => o.RequestItemId == id).OrderByDescending(o => o.Status == ProcurementOfferStatus.Selected).ThenByDescending(o => o.CreatedAt)
                .FirstOrDefault();
            if (orders.Where(o => o.RequestItemId == id).OrderByDescending(o => o.CreatedAt).FirstOrDefault() is { } order)
            {
                result[id] = (order.UnitPrice, offer?.DeliveryDays);
            }
            else if (offer is not null)
            {
                result[id] = (offer.UnitPrice, offer.DeliveryDays);
            }
        }

        return result;
    }

    /// <summary>Действующее КП заявки (для просмотра и печати) — как в CRM; null — КП ещё нет.</summary>
    public async Task<CrmQuoteView?> ServiceQuoteAsync(ServiceContext ctx, Guid id, CancellationToken ct)
    {
        var quotes = await db.CrmQuotes.AsNoTracking().Where(q => q.ServiceTicketId == id).ToListAsync(ct);
        return ServiceTicketSync.ActiveQuote(quotes) is { } active ? await GetQuoteAsync(QuoteContext(ctx), active.Id, ct) : null;
    }

    /// <summary>
    /// Статус действующего КП заявки из карточки заявки: Sent — выставлено клиенту, Accepted — клиент согласовал, Rejected — отказ (причина),
    /// Draft — вернуть в черновик (причина). Устаревшее КП (запчасти изменились) не выставить и не принять — сначала новая редакция.
    /// </summary>
    public Task SetServiceQuoteStatusAsync(ServiceContext ctx, Guid id, CrmQuoteStatusInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await EditableTicketAsync(ctx, id, ct);
        var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
        var quote = ServiceTicketSync.ActiveQuote(quotes) ?? throw new FieldConflictException("По заявке ещё нет КП — соберите его.");
        if (await ApplyQuoteStatusAsync(QuoteContext(ctx), quote, input, ct) is { } text)
        {
            await AfterServiceQuoteAsync(quote, ctx.UserId, text, quote.Status == CrmQuoteStatus.Accepted, ct);
            Audit(ctx, "service.ticket.quote_status", t.Id, new { t.Number, Quote = quote.Number, Status = quote.Status.ToString() });
            await db.SaveChangesAsync(ct);
        }

        return true;
    });

    /// <summary>
    /// КП по сервисной заявке — проверки перед сменой статуса: менять можно только действующую редакцию; выставить и принять — если КП не
    /// устарело (запчасти заявки совпадают со строками КП).
    /// </summary>
    private async Task RequireServiceQuoteStatusAsync(CrmQuote quote, CrmQuoteStatus target, CancellationToken ct)
    {
        if (quote.ServiceTicketId is not { } ticketId)
        {
            return;
        }

        var (quotes, lines) = await serviceSync.QuotesAsync(ticketId, ct);
        var number = await db.CrmServiceTickets.AsNoTracking().Where(x => x.Id == ticketId).Select(x => x.Number).FirstAsync(ct);
        if (ServiceTicketSync.ActiveQuote(quotes)?.Id != quote.Id)
        {
            throw new FieldConflictException($"Это не действующая редакция КП по сервисной заявке №{number} — работайте с последней.");
        }

        if (target is CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted
            && ServiceTicketSync.QuoteOutdated(await serviceSync.StockPartsAsync(ticketId, ct), lines.Where(l => l.QuoteId == quote.Id)))
        {
            throw new FieldConflictException($"Запчасти в сервисной заявке №{number} изменились после сборки КП — соберите КП заново из заявки.");
        }
    }

    /// <summary>
    /// КП по сервисной заявке в CRM правится только в ценах и условиях: позиции, их порядок и количество запчастей — из заявки (меняются там,
    /// затем «Собрать КП»).
    /// </summary>
    private async Task RequireServiceQuoteStructureAsync(CrmQuote quote, CrmQuoteInput input, CancellationToken ct)
    {
        if (quote.ServiceTicketId is not { } ticketId)
        {
            return;
        }

        var lines = input.Lines ?? [];
        var existing = quote.Lines.OrderBy(l => l.LineNo).ToList();
        var same = lines.Count == existing.Count && existing.Select((l, i) => (Old: l, New: lines[i])).All(x =>
            x.New.ItemId == x.Old.ItemId
            && string.Equals(x.New.Source ?? x.Old.Source.ToString(), x.Old.Source.ToString(), StringComparison.OrdinalIgnoreCase)
            && (x.Old.ServiceKind != CrmQuoteServiceKind.Part || (x.New.Quantity is { } q && Math.Round(q, 3) == x.Old.Quantity)));
        if (!same)
        {
            var number = await db.CrmServiceTickets.AsNoTracking().Where(x => x.Id == ticketId).Select(x => x.Number).FirstAsync(ct);
            throw new FieldConflictException(
                $"КП собрано из сервисной заявки №{number}: позиции и количество запчастей меняются в заявке (затем «Собрать КП»), здесь — цены, маржа и условия.");
        }
    }

    /// <summary>
    /// После изменения КП по сервисной заявке (статус, отмена, правка): запись в историю заявки, статус заявки по фактам, суммы запчастей по
    /// действующему КП; клиент согласовал и предоплата внесена — снабжению «можно заказывать».
    /// </summary>
    private async Task AfterServiceQuoteAsync(CrmQuote quote, Guid actorId, string text, bool accepted, CancellationToken ct)
    {
        if (quote.ServiceTicketId is not { } ticketId)
        {
            return;
        }

        var t = await db.CrmServiceTickets.FirstAsync(x => x.Id == ticketId, ct);
        serviceSync.Event(t.Id, CrmServiceEventKind.Quote, actorId, text, "quote", quote.Id);
        if (IsClosed(t.Status))
        {
            return;
        }

        var (quotes, lines) = await serviceSync.QuotesAsync(t.Id, ct);
        if (ServiceTicketSync.ActiveQuote(quotes) is { } active)
        {
            SyncPartAmounts(await serviceSync.StockPartsAsync(t.Id, ct), lines.Where(l => l.QuoteId == active.Id).ToList());
        }

        var facts = await serviceSync.RefreshAsync(t, actorId, ct);
        if (accepted)
        {
            await serviceSync.NotifyOrderableAsync(t, facts, actorId, ct);
        }
    }
}

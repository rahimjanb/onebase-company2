using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;
using OneBase.Domain.Work;

namespace OneBase.Application.Crm;

/// <summary>
/// Статус и история сервисной заявки. Факты собираются из базы вместе с изменениями текущей операции, которые ещё не сохранены (DbSet.Local):
/// резерв, выдача, приход и статус заказа меняются в той же записи, что и статус заявки, — склад, статус и история сохраняются одной записью.
/// Вызывается сервисом (CrmService) после каждого действия по заявке и снабжением — после заказа поставщику, его отмены, предложения
/// поставщика, приёмки и покупки по заявке сервиса.
/// </summary>
public sealed class ServiceTicketSync(IAppDbContext db, UserNotifier notifier, TimeProvider clock)
{
    /// <summary>Строки запчастей заявки (с учётом несохранённых), не отменённые и карточкой склада.</summary>
    public async Task<List<CrmServicePart>> StockPartsAsync(Guid ticketId, CancellationToken ct)
    {
        await db.CrmServiceParts.Where(p => p.TicketId == ticketId).LoadAsync(ct);
        return db.CrmServiceParts.Local.Where(p => p.TicketId == ticketId && p.ItemId != null && p.CancelledAt == null).OrderBy(p => p.CreatedAt).ToList();
    }

    /// <summary>Резерв, заказано и поступило по строкам заявок снабжения (с учётом несохранённых изменений).</summary>
    public async Task<Dictionary<Guid, (decimal Reserved, decimal OnOrder, bool Priced, bool Arrived)>> SupplyAsync(IReadOnlyCollection<Guid> requestItemIds,
        CancellationToken ct)
    {
        if (requestItemIds.Count == 0)
        {
            return [];
        }

        await db.ProcurementRequestItems.Where(i => requestItemIds.Contains(i.Id)).LoadAsync(ct);
        await db.ProcurementStockReservations.Where(r => requestItemIds.Contains(r.RequestItemId)).LoadAsync(ct);
        await db.ProcurementPurchaseOrderItems.Include(i => i.Order).Where(i => requestItemIds.Contains(i.RequestItemId)).LoadAsync(ct);
        await db.ProcurementOfferItems.Where(i => requestItemIds.Contains(i.RequestItemId)).LoadAsync(ct);
        var items = db.ProcurementRequestItems.Local.Where(i => requestItemIds.Contains(i.Id)).ToDictionary(i => i.Id);
        var reserved = db.ProcurementStockReservations.Local.Where(r => requestItemIds.Contains(r.RequestItemId) && r.Status == ProcurementReservationStatus.Active)
            .GroupBy(r => r.RequestItemId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity - r.Issued));
        var orders = db.ProcurementPurchaseOrderItems.Local.Where(i => requestItemIds.Contains(i.RequestItemId) && i.Order is { } o && o.Status != ProcurementOrderStatus.Cancelled)
            .ToList();
        var offered = db.ProcurementOfferItems.Local.Where(i => requestItemIds.Contains(i.RequestItemId)).Select(i => i.RequestItemId).ToHashSet();
        return requestItemIds.Distinct().ToDictionary(id => id, id =>
        {
            var mine = orders.Where(i => i.RequestItemId == id).ToList();
            var onOrder = mine.Where(i => i.Order!.Status is ProcurementOrderStatus.Ordered or ProcurementOrderStatus.PartiallyDelivered)
                .Sum(i => Math.Max(0, i.Quantity - i.ReceivedQty - i.ClosedQty));
            var item = items.GetValueOrDefault(id);
            return (reserved.GetValueOrDefault(id), onOrder, mine.Count > 0 || offered.Contains(id), item is { ReceivedQty: > 0 });
        });
    }

    /// <summary>КП заявки (все редакции, с учётом несохранённых) и их строки (удалённые в этой операции — без них).</summary>
    public async Task<(List<CrmQuote> Quotes, List<CrmQuoteLine> Lines)> QuotesAsync(Guid ticketId, CancellationToken ct)
    {
        await db.CrmQuotes.Where(q => q.ServiceTicketId == ticketId).LoadAsync(ct);
        await db.CrmQuoteLines.Where(l => l.Quote!.ServiceTicketId == ticketId).LoadAsync(ct);
        var quotes = db.CrmQuotes.Local.Where(q => q.ServiceTicketId == ticketId).OrderBy(q => q.CreatedAt).ThenBy(q => q.Id).ToList();
        var ids = quotes.Select(q => q.Id).ToHashSet();
        return (quotes, db.CrmQuoteLines.Local.Where(l => ids.Contains(l.QuoteId)).OrderBy(l => l.LineNo).ToList());
    }

    /// <summary>Действующее КП заявки: последняя не отменённая редакция (отказ клиента — тоже действующее, пока нет новой).</summary>
    public static CrmQuote? ActiveQuote(IEnumerable<CrmQuote> quotes) =>
        quotes.Where(q => q.Status != CrmQuoteStatus.Cancelled).OrderBy(q => q.CreatedAt).ThenBy(q => q.Id).LastOrDefault();

    /// <summary>
    /// КП устарело: запчасти заявки (карточкой склада, не отменённые) не совпадают со строками-запчастями КП — добавлена, отменена или
    /// изменилось количество. Нужна новая редакция КП.
    /// </summary>
    public static bool QuoteOutdated(IReadOnlyList<CrmServicePart> parts, IEnumerable<CrmQuoteLine> lines)
    {
        var quoted = lines.Where(l => l.ServiceKind == CrmQuoteServiceKind.Part).GroupBy(l => l.ServicePartId ?? Guid.Empty)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        return quoted.ContainsKey(Guid.Empty) || quoted.Count != parts.Count || parts.Any(p => quoted.GetValueOrDefault(p.Id) != p.Quantity);
    }

    /// <summary>Сколько оплатить до выдачи запчастей по принятому КП: итог × предоплата %, до сума.</summary>
    public static decimal PrepaymentOf(CrmQuote quote) => Math.Round(quote.Total * quote.PrepaymentPercent / 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>Факты заявки для статуса (ServiceFlow): выезды, диагноз, ремонт, запчасти и их резерв, заказы и поступления, КП и оплата.</summary>
    public async Task<ServiceFacts> FactsAsync(CrmServiceTicket t, CancellationToken ct)
    {
        await db.CrmServiceVisits.Where(v => v.TicketId == t.Id).LoadAsync(ct);
        var visits = db.CrmServiceVisits.Local.Where(v => v.TicketId == t.Id).ToList();
        var parts = await StockPartsAsync(t.Id, ct);
        var supply = await SupplyAsync(parts.Where(p => p.RequestItemId != null).Select(p => p.RequestItemId!.Value).ToList(), ct);
        var facts = parts.Select(p =>
        {
            var s = p.RequestItemId is { } id ? supply.GetValueOrDefault(id) : default;
            return new ServicePartFacts(p.Quantity, p.IssuedQty, s.Reserved, s.OnOrder, p.RequestItemId is not null, s.Priced, s.Arrived);
        }).ToList();
        var (quotes, lines) = await QuotesAsync(t.Id, ct);
        var quote = ActiveQuote(quotes);
        var state = quote?.Status switch
        {
            CrmQuoteStatus.Draft => ServiceQuoteState.Draft,
            CrmQuoteStatus.Sent => ServiceQuoteState.Sent,
            CrmQuoteStatus.Accepted => ServiceQuoteState.Accepted,
            CrmQuoteStatus.Rejected => ServiceQuoteState.Rejected,
            _ => ServiceQuoteState.None,
        };
        var outdated = quote is not null && QuoteOutdated(parts, lines.Where(l => l.QuoteId == quote.Id));
        var required = state == ServiceQuoteState.Accepted ? PrepaymentOf(quote!) : 0m;
        return new ServiceFacts(t.Status, t.EngineerId is not null, t.PlannedOn is not null, visits.Count(v => v.Status == CrmServiceVisitStatus.Done),
            visits.Count(v => v.Status == CrmServiceVisitStatus.Planned), t.DiagnosedAt is not null, t.Warranty, t.RepairedAt is not null, facts, state, required,
            await PaidAsync(t.Id, ct), outdated, t.RepairPrice is > 0);
    }

    /// <summary>Оплаты заявки (с учётом несохранённых изменений операции).</summary>
    public async Task<List<CrmServicePayment>> PaymentsAsync(Guid ticketId, CancellationToken ct)
    {
        await db.CrmServicePayments.Where(p => p.TicketId == ticketId).LoadAsync(ct);
        return db.CrmServicePayments.Local.Where(p => p.TicketId == ticketId).OrderBy(p => p.CreatedAt).ToList();
    }

    /// <summary>Оплачено по заявке: наличные у инженера и проведённые оплаты, за вычетом возвратов; отменённые не считаются.</summary>
    public async Task<decimal> PaidAsync(Guid ticketId, CancellationToken ct) =>
        (await PaymentsAsync(ticketId, ct)).Where(p => p.Status != CrmServicePaymentStatus.Cancelled).Sum(p => p.Amount);

    /// <summary>Касса сервиса (право service.cash) — уведомление: наличные у инженера, возврат денег клиенту.</summary>
    public async Task NotifyCashAsync(Guid? actorId, string title, string text, string link, CancellationToken ct)
    {
        foreach (var id in (await db.ActiveUsersWithAsync(Permissions.ServiceCash, ct, withoutAdmin: true)).Where(id => id != actorId))
        {
            notifier.Notify(id, UserNotificationKind.ProcurementStatus, title, text, link);
        }
    }

    /// <summary>Уведомление сотруднику (инженеру заявки), если действие сделал не он.</summary>
    public void NotifyUser(Guid? userId, Guid? actorId, string title, string text, string link)
    {
        if (userId is { } id && id != actorId)
        {
            notifier.Notify(id, UserNotificationKind.ProcurementStatus, title, text, link);
        }
    }

    /// <summary>
    /// Заказ у поставщика по позициям заявок снабжения (заказ поставщику, покупка): у платной сервисной заявки — только после того, как клиент
    /// согласовал КП (и оно не устарело) и внёс предоплату по нему; гарантийная — сразу. Позиции не по сервисным заявкам не проверяются.
    /// </summary>
    public async Task RequireOrderableAsync(IEnumerable<Guid> requestItemIds, CancellationToken ct)
    {
        var ids = requestItemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var ticketIds = await db.ProcurementRequestItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.Request!.ServiceTicketId != null)
            .Select(i => i.Request!.ServiceTicketId!.Value).Distinct().ToListAsync(ct);
        foreach (var ticketId in ticketIds)
        {
            var t = await db.CrmServiceTickets.FirstAsync(x => x.Id == ticketId, ct);
            if (t.Warranty != false || t.Status is CrmServiceStatus.Done or CrmServiceStatus.Cancelled)
            {
                continue;
            }

            var f = await FactsAsync(t, ct);
            if (ServiceFlow.Orderable(f))
            {
                continue;
            }

            throw new FieldConflictException(f.Quote != ServiceQuoteState.Accepted
                ? $"Сервисная заявка №{t.Number} платная: заказывать у поставщика можно после того, как клиент согласует КП и внесёт предоплату. Сейчас — «{ServiceFlow.Label(t.Status)}»."
                : f.QuoteOutdated
                    ? $"Сервисная заявка №{t.Number}: запчасти изменились после согласования КП — нужна новая редакция КП, согласованная клиентом."
                    : $"Сервисная заявка №{t.Number}: по КП нужна предоплата {ProcurementRules.Money(f.Required)} сум, оплачено {ProcurementRules.Money(f.Paid)} — заказ у поставщика после оплаты.");
        }
    }

    /// <summary>
    /// Платную заявку можно заказывать (КП согласовано, предоплата внесена), а часть запчастей ещё нужно закупить — снабжению уведомление со
    /// ссылкой на заявку снабжения.
    /// </summary>
    public async Task NotifyOrderableAsync(CrmServiceTicket t, ServiceFacts facts, Guid? actorId, CancellationToken ct)
    {
        if (t.Warranty != false || !ServiceFlow.Orderable(facts))
        {
            return;
        }

        var parts = await StockPartsAsync(t.Id, ct);
        var requestItems = parts.Where(p => p.RequestItemId is not null).Select(p => p.RequestItemId!.Value).ToList();
        await db.ProcurementRequestItems.Where(i => requestItems.Contains(i.Id)).LoadAsync(ct);
        var toBuy = db.ProcurementRequestItems.Local.Where(i => requestItems.Contains(i.Id) && i.ToPurchase > i.OrderedQty && i.Status != ProcurementItemStatus.Cancelled)
            .ToList();
        if (toBuy.Count == 0)
        {
            return;
        }

        var text = $"Клиент согласовал КП и внёс предоплату — можно заказывать: {string.Join(", ", toBuy.Select(i => $"{i.Name} — {ProcurementRules.Quantity(i.ToPurchase - i.OrderedQty)} {i.UnitCode}"))}";
        foreach (var id in (await ProcurementPeople.WithPermissionAsync(db, Permissions.ProcurementManage, ct)).Where(id => id != actorId))
        {
            notifier.Notify(id, UserNotificationKind.ProcurementRequest, $"Запчасти для сервиса: можно заказывать (заявка №{t.Number})", text,
                $"/requests/{toBuy[0].RequestId}");
        }
    }

    /// <summary>Пересчитать статус открытой заявки; смена — запись в историю. Заявка помечается изменённой (её версия защищает от гонок).</summary>
    public async Task<ServiceFacts> RefreshAsync(CrmServiceTicket t, Guid? actorId, CancellationToken ct)
    {
        var facts = await FactsAsync(t, ct);
        var next = ServiceFlow.Status(facts);
        if (next != t.Status)
        {
            Event(t.Id, CrmServiceEventKind.Status, actorId, $"Статус: {ServiceFlow.Label(t.Status)} → {ServiceFlow.Label(next)}", from: t.Status, to: next);
            t.Status = next;
        }

        t.UpdatedAt = clock.GetUtcNow();
        return facts with { Current = t.Status };
    }

    /// <summary>Запись истории заявки (сохраняется вместе с операцией).</summary>
    public void Event(Guid ticketId, CrmServiceEventKind kind, Guid? actorId, string text, string? refType = null, Guid? refId = null, CrmServiceStatus? from = null,
        CrmServiceStatus? to = null) =>
        db.CrmServiceEvents.Add(new CrmServiceEvent
        {
            TicketId = ticketId,
            Kind = kind,
            ActorId = actorId,
            Text = text.Length <= 1000 ? text : text[..999] + "…",
            RefType = refType,
            RefId = refId,
            FromStatus = from,
            ToStatus = to,
        });

    /// <summary>
    /// После операции снабжения по заявкам (заказ, отмена заказа, предложение поставщика, приёмка, покупка): у сервисных заявок, чьи заявки
    /// снабжения затронуты, — запись в историю и пересчёт статуса; о поступлении — уведомление инженеру заявки.
    /// </summary>
    public async Task AfterProcurementAsync(IEnumerable<Guid> requestIds, Guid? actorId, CrmServiceEventKind kind, string text, string refType, Guid refId,
        CancellationToken ct)
    {
        var ids = requestIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var links = await db.ProcurementRequests.AsNoTracking().Where(r => ids.Contains(r.Id) && r.ServiceTicketId != null)
            .Select(r => new { TicketId = r.ServiceTicketId!.Value, r.InitiatorId }).ToListAsync(ct);
        foreach (var ticketId in links.Select(l => l.TicketId).Distinct())
        {
            var t = await db.CrmServiceTickets.FirstAsync(x => x.Id == ticketId, ct);
            Event(t.Id, kind, actorId, text, refType, refId);
            var before = t.Status;
            if (t.Status is not (CrmServiceStatus.Done or CrmServiceStatus.Cancelled))
            {
                await RefreshAsync(t, actorId, ct);
            }

            // Платная заявка: цены поставщика на всё недостающее получены — инженеру можно собирать КП.
            if (kind == CrmServiceEventKind.Invoice && before == CrmServiceStatus.AwaitingInvoice && t.Status != CrmServiceStatus.AwaitingInvoice && t.Warranty == false
                && t.EngineerId is { } quoting && quoting != actorId)
            {
                notifier.Notify(quoting, UserNotificationKind.ProcurementStatus, $"Цены поставщика по заявке №{t.Number} получены — можно собрать КП", text,
                    $"/service/{t.Id}");
            }

            // Инициатору заявки снабжения о поступлении уже сообщает приёмка — инженеру заявки, если отправлял не он.
            if (kind == CrmServiceEventKind.Received && t.EngineerId is { } engineer && engineer != actorId
                && links.All(l => l.TicketId != ticketId || l.InitiatorId != engineer))
            {
                notifier.Notify(engineer, UserNotificationKind.ProcurementStatus, $"Поступили запчасти по сервисной заявке №{t.Number}", text, $"/service/{t.Id}");
            }
        }
    }
}

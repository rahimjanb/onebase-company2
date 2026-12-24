using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// КП в сделке: к сделке привязываются КП её клиента (при создании — из карточки сделки или поля «Сделка» в КП; у сохранённого — отдельным
/// действием, с записью в журнал КП). Карточка сделки показывает привязанные КП, а «История по сделке» — их события из журнала КП: создано,
/// выставлено, принято, отказ, возврат в черновик, отменено, исправлено, привязано и отвязано — за то время, пока КП было в этой сделке.
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Сколько КП клиента предлагать для привязки в карточке сделки.</summary>
    private const int DealQuoteCandidates = 30;

    public async Task<CrmDealQuotes> DealQuotesAsync(CrmContext ctx, Guid dealId, CancellationToken ct)
    {
        var deal = await db.CrmDeals.AsNoTracking().Where(d => d.Id == dealId).Select(d => new { d.Id, d.ClientId, ClientManagerId = d.Client!.ManagerId })
                       .FirstOrDefaultAsync(ct)
                   ?? throw new FieldNotFoundException("Сделка не найдена.");
        var today = Today;

        // КП в сделке сейчас и КП клиента, которые в неё привязывали или из неё уносили (журнал «было/стало» — jsonb: записи привязки
        // берутся по клиенту и разбираются здесь).
        var moved = (await db.CrmChanges.AsNoTracking()
                .Where(c => c.Entity == CrmChanges.Quote && c.Action == CrmChanges.Deal && c.ClientId == deal.ClientId)
                .Select(c => new { c.EntityId, c.Before, c.After })
                .ToListAsync(ct))
            .Where(c => ChangedDeal(c.Before) == dealId || ChangedDeal(c.After) == dealId)
            .Select(c => c.EntityId)
            .Distinct()
            .ToList();
        var quotes = await db.CrmQuotes.AsNoTracking().Where(q => q.DealId == dealId || moved.Contains(q.Id))
            .OrderByDescending(q => q.Date).ThenByDescending(q => q.CreatedAt)
            .Select(q => new
            {
                Row = new CrmDealQuoteRow(q.Id, q.Number, q.Date, q.ValidUntil, q.Status.ToString(), q.Total, q.SentAt, q.Status == CrmQuoteStatus.Sent && q.ValidUntil < today),
                q.DealId,
                q.CreatedAt,
                CreatedBy = q.CreatedBy == null ? null : new CrmRef(q.CreatedBy.Id, q.CreatedBy.FullName),
                CopiedFrom = q.CopiedFromId == null ? null : db.CrmQuotes.Where(s => s.Id == q.CopiedFromId).Select(s => s.Number).FirstOrDefault(),
            })
            .ToListAsync(ct);
        var ids = quotes.Select(q => q.Row.Id).ToList();
        var journal = (await db.CrmChanges.AsNoTracking()
                .Where(c => c.Entity == CrmChanges.Quote && ids.Contains(c.EntityId))
                .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
                .Select(c => new { c.EntityId, c.CreatedAt, c.Action, c.Reason, c.Before, c.After, Actor = c.Actor == null ? null : new CrmRef(c.Actor.Id, c.Actor.FullName) })
                .ToListAsync(ct))
            .ToLookup(c => c.EntityId);

        // В историю сделки идут события КП, пока оно было в этой сделке: перенесли в другую — здесь остаются события до переноса и сам перенос,
        // там — перенос и то, что было после. Где КП было до первой привязки — «было» первой записи (не переносили — нынешняя сделка).
        var events = new List<(CrmDealQuoteEvent Event, int Order)>();
        void Add(Guid quoteId, string number, DateTimeOffset at, string kind, string? reason, CrmRef? actor) =>
            events.Add((new CrmDealQuoteEvent(quoteId, number, at, kind, reason, actor), events.Count));
        foreach (var q in quotes.OrderBy(q => q.CreatedAt))
        {
            var changes = journal[q.Row.Id].ToList();
            var current = changes.FirstOrDefault(c => c.Action == CrmChanges.Deal) is { } first ? ChangedDeal(first.Before) : q.DealId;
            if (current == dealId)
            {
                Add(q.Row.Id, q.Row.Number, q.CreatedAt, "created", q.CopiedFrom, q.CreatedBy);
            }

            foreach (var c in changes)
            {
                if (c.Action == CrmChanges.Deal)
                {
                    var (from, to) = (ChangedDeal(c.Before), ChangedDeal(c.After));
                    if (to == dealId || from == dealId)
                    {
                        Add(q.Row.Id, q.Row.Number, c.CreatedAt, to == dealId ? "linked" : "unlinked", c.Reason, c.Actor);
                    }

                    current = to;
                    continue;
                }

                var kind = c.Action switch
                {
                    CrmChanges.Status => ChangedStatus(c.After) switch
                    {
                        nameof(CrmQuoteStatus.Sent) => "sent",
                        nameof(CrmQuoteStatus.Accepted) => "accepted",
                        nameof(CrmQuoteStatus.Rejected) => "rejected",
                        nameof(CrmQuoteStatus.Draft) => "draft",
                        _ => null,
                    },
                    CrmChanges.Cancel => "cancelled",
                    CrmChanges.Update => "updated",
                    _ => null,
                };
                if (kind is not null && current == dealId)
                {
                    Add(q.Row.Id, q.Row.Number, c.CreatedAt, kind, c.Reason, c.Actor);
                }
            }
        }

        var candidates = await db.CrmQuotes.AsNoTracking()
            .Where(q => q.ClientId == deal.ClientId && q.DealId != dealId && q.Status != CrmQuoteStatus.Cancelled)
            .OrderByDescending(q => q.Date).ThenByDescending(q => q.CreatedAt).Take(DealQuoteCandidates)
            .Select(q => new CrmDealQuoteRow(q.Id, q.Number, q.Date, q.ValidUntil, q.Status.ToString(), q.Total, q.SentAt, q.Status == CrmQuoteStatus.Sent && q.ValidUntil < today,
                q.Deal == null ? null : new CrmRef(q.Deal.Id, q.Deal.Title)))
            .ToListAsync(ct);
        return new CrmDealQuotes(
            quotes.Where(q => q.DealId == dealId).Select(q => q.Row).ToList(),
            events.OrderByDescending(e => e.Event.At).ThenByDescending(e => e.Order).Select(e => e.Event).ToList(),
            candidates,
            CanEdit(ctx, deal.ClientManagerId));
    }

    /// <summary>
    /// Привязать КП к сделке его клиента, перенести в другую сделку или отвязать (DealId = null). Можно в любом статусе КП — это не правка
    /// документа; право — как на КП клиента (его менеджер или руководитель). Что было и что стало — в журнале КП.
    /// </summary>
    public async Task LinkQuoteDealAsync(CrmContext ctx, Guid quoteId, CrmQuoteDealInput input, CancellationToken ct)
    {
        var quote = await db.CrmQuotes.Include(x => x.Client).Include(x => x.Deal).FirstOrDefaultAsync(x => x.Id == quoteId, ct)
                    ?? throw new FieldNotFoundException("КП не найдено.");
        RequireEdit(ctx, quote.Client!.ManagerId, "Клиента");
        if (input.DealId == quote.DealId)
        {
            return;
        }

        var before = quote.Deal;
        var after = input.DealId is { } dealId ? await ClientDealAsync(dealId, quote.ClientId, ct) : null;
        var reason = (before, after) switch
        {
            (null, { } a) => $"Привязано к сделке «{a.Title}»",
            ({ } b, null) => $"Отвязано от сделки «{b.Title}»",
            ({ } b, { } a) => $"Перенесено из сделки «{b.Title}» в сделку «{a.Title}»",
            _ => "Сделка не менялась",
        };
        quote.DealId = after?.Id;
        quote.UpdatedAt = clock.GetUtcNow();
        Change(ctx, CrmChanges.Quote, quote.Id, CrmChanges.Deal, quote.ClientId, reason, new { dealId = before?.Id, deal = before?.Title },
            new { dealId = after?.Id, deal = after?.Title });
        Audit(ctx, "crm.quote.deal", "crm.quote", quote.Id, new { quote.Number, From = before?.Id, To = after?.Id });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Сделка для КП: есть и того же клиента, иначе — понятная ошибка.</summary>
    private async Task<CrmDeal> ClientDealAsync(Guid dealId, Guid clientId, CancellationToken ct)
    {
        var deal = await db.CrmDeals.FirstOrDefaultAsync(d => d.Id == dealId, ct) ?? throw new FieldNotFoundException("Сделка не найдена.");
        return deal.ClientId == clientId ? deal : throw new FieldValidationException("Сделка другого клиента: КП привязывают к сделке клиента этого КП.");
    }

    private static string? ChangedStatus(string? json) => JsonField(json, "status");

    private static Guid? ChangedDeal(string? json) => Guid.TryParse(JsonField(json, "dealId"), out var id) ? id : null;

    private static string? JsonField(string? json, string name)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

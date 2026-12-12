using Microsoft.EntityFrameworkCore;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

public sealed partial class CrmService
{
    /// <summary>Расхождение до стольких сумов — округление, сверка сходится.</summary>
    private const decimal ReconcileTolerance = 1m;

    /// <summary>Организационно-правовые формы: в сравнении названий не учитываются («ООО Мясной двор» = «Мясной двор MChJ»).</summary>
    private static readonly HashSet<string> LegalForms =
        ["ооо", "оао", "зао", "ао", "пао", "чп", "ип", "сп", "хк", "мчж", "ук", "ooo", "mchj", "xk", "xf", "ok", "aj", "qk", "chp", "llc", "ltd", "jsc", "fx", "фх"];

    /// <summary>Название для сравнения: без регистра, кавычек и знаков, без организационно-правовой формы.</summary>
    public static string CompanyKey(string? name) =>
        string.Join(' ', TableImport.Norm(name).Split(' ').Where(w => !LegalForms.Contains(w)));

    /// <summary>
    /// Сверка журнала продаж с реализациями 1С за месяц, по клиентам: сумма отгрузок журнала (направление — если выбрано) и сумма проведённых
    /// реализаций минус возвраты 1С в сумах (item — только строки товаров, в названии или артикуле которых есть этот текст). Контрагент 1С
    /// сопоставляется с клиентом по ИНН, без него — по названию. Только руководитель продаж: суммы 1С — данные бухгалтерии.
    /// </summary>
    public async Task<CrmReconcileReport> ReconcileAsync(CrmContext ctx, DateOnly month, Guid? directionId, string? item, CancellationToken ct)
    {
        RequireManage(ctx);
        var from = new DateOnly(month.Year, month.Month, 1);
        var to = from.AddMonths(1);
        var journalQuery = db.CrmSales.AsNoTracking().Where(x => x.Date >= from && x.Date < to);
        if (directionId is { } direction)
        {
            journalQuery = journalQuery.Where(x => x.DirectionId == direction);
        }

        var journal = await journalQuery.GroupBy(x => x.ClientId).Select(g => new { g.Key, Count = g.Count(), Amount = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.Key, ct);

        var hasOneC = await db.OneCDocuments.AnyAsync(d => d.Type == OneCDocumentTypes.Sale && !d.IsDeleted, ct);
        var docs = await db.OneCDocuments.AsNoTracking()
            .Where(d => !d.IsDeleted && d.Posted && d.DocumentDate >= from && d.DocumentDate < to
                        && (d.Type == OneCDocumentTypes.Sale || d.Type == OneCDocumentTypes.SaleReturn) && d.CounterpartySourceId != null)
            .Select(d => new { d.Id, d.Type, Counterparty = d.CounterpartySourceId!, d.Amount, d.AmountAccounting })
            .ToListAsync(ct);

        // Сумма документа в сумах; с отбором по товару — доля выбранных строк в сумме документа.
        var amounts = docs.ToDictionary(d => d.Id, d => d.AmountAccounting);
        var filter = item?.Trim();
        if (!string.IsNullOrEmpty(filter))
        {
            var text = filter.ToLower();
            var items = await db.OneCItems.AsNoTracking()
                .Where(i => i.Name.ToLower().Contains(text) || (i.FullName != null && i.FullName.ToLower().Contains(text)) || (i.Article != null && i.Article.ToLower().Contains(text)))
                .Select(i => i.SourceEntityId).ToListAsync(ct);
            var docIds = docs.Select(d => d.Id).ToList();
            var lines = await db.OneCDocumentLines.AsNoTracking()
                .Where(l => docIds.Contains(l.DocumentId) && l.ItemSourceId != null && items.Contains(l.ItemSourceId))
                .GroupBy(l => l.DocumentId).Select(g => new { g.Key, Amount = g.Sum(l => l.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
            amounts = docs.ToDictionary(d => d.Id,
                d => lines.TryGetValue(d.Id, out var part) ? d.Amount != 0 ? Math.Round(part / d.Amount * d.AmountAccounting, 2) : part : 0);
            docs = docs.Where(d => amounts[d.Id] != 0).ToList();
        }

        var oneC = docs.GroupBy(d => d.Counterparty)
            .ToDictionary(g => g.Key, g => (Count: g.Count(), Amount: g.Sum(d => d.Type == OneCDocumentTypes.SaleReturn ? -amounts[d.Id] : amounts[d.Id])));
        var counterpartyIds = oneC.Keys.ToList();
        var counterparties = (await db.OneCCounterparties.AsNoTracking().Where(c => counterpartyIds.Contains(c.SourceEntityId))
                .Select(c => new { c.SourceEntityId, c.Name, c.FullName, c.Inn }).ToListAsync(ct))
            .GroupBy(c => c.SourceEntityId).ToDictionary(g => g.Key, g => g.First());

        var clients = await db.CrmClients.AsNoTracking().Select(c => new { c.Id, c.Name, c.LegalName, c.Inn }).ToListAsync(ct);
        var byInn = clients.Where(c => c.Inn != null).GroupBy(c => c.Inn!).ToDictionary(g => g.Key, g => g.First().Id);
        var byName = new Dictionary<string, Guid>();
        foreach (var c in clients)
        {
            foreach (var key in new[] { CompanyKey(c.LegalName), CompanyKey(c.Name) }.Where(k => k.Length > 0))
            {
                byName.TryAdd(key, c.Id);
            }
        }

        var names = clients.ToDictionary(c => c.Id, c => c.Name);
        Guid? Match(string counterparty)
        {
            if (!counterparties.TryGetValue(counterparty, out var cp))
            {
                return null;
            }

            var inn = cp.Inn is null ? "" : new string(cp.Inn.Where(char.IsDigit).ToArray());
            if (inn.Length > 0 && byInn.TryGetValue(inn, out var id))
            {
                return id;
            }

            foreach (var key in new[] { CompanyKey(cp.FullName), CompanyKey(cp.Name) }.Where(k => k.Length > 0))
            {
                if (byName.TryGetValue(key, out var named))
                {
                    return named;
                }
            }

            return null;
        }

        var matched = new Dictionary<Guid, (int Count, decimal Amount, string Counterparty, string? Inn)>();
        var rows = new List<CrmReconcileRow>();
        foreach (var (counterparty, sum) in oneC)
        {
            var cp = counterparties.GetValueOrDefault(counterparty);
            var name = cp?.Name ?? counterparty;
            if (Match(counterparty) is { } id)
            {
                var was = matched.TryGetValue(id, out var before) ? before : (Count: 0, Amount: 0m, Counterparty: name, Inn: cp?.Inn);
                matched[id] = (was.Count + sum.Count, was.Amount + sum.Amount, was.Counterparty, was.Inn ?? cp?.Inn);
            }
            else
            {
                rows.Add(Row(null, name, cp?.Inn, 0, 0, sum.Count, sum.Amount));
            }
        }

        foreach (var id in journal.Keys.Union(matched.Keys))
        {
            var j = journal.GetValueOrDefault(id);
            var m = matched.TryGetValue(id, out var found) ? found : ((int Count, decimal Amount, string? Counterparty, string? Inn)?)null;
            rows.Add(Row(new CrmRef(id, names.GetValueOrDefault(id, "")), m?.Counterparty, m?.Inn, j?.Count ?? 0, j?.Amount ?? 0, m?.Count ?? 0, m?.Amount ?? 0));
        }

        rows = rows.OrderByDescending(r => Math.Abs(r.Difference)).ThenBy(r => r.Client?.Name ?? r.Counterparty).ToList();
        return new CrmReconcileReport(from, string.IsNullOrEmpty(filter) ? null : filter, hasOneC, rows.Sum(r => r.Journal), rows.Sum(r => r.OneC), rows);
    }

    private static CrmReconcileRow Row(CrmRef? client, string? counterparty, string? inn, int sales, decimal journal, int documents, decimal oneC)
    {
        var status = (sales > 0 || journal != 0, documents > 0) switch
        {
            (true, false) => "journal",
            (false, true) => "oneC",
            _ => Math.Abs(journal - oneC) <= ReconcileTolerance ? "match" : "diff",
        };
        return new CrmReconcileRow(client, counterparty, inn, sales, journal, documents, oneC, journal - oneC, status);
    }
}

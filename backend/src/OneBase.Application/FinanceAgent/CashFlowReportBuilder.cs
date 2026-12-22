using OneBase.Domain.FinanceAgent;

namespace OneBase.Application.FinanceAgent;

/// <summary>Статья для отчёта.</summary>
public sealed record CashFlowReportItem(Guid Id, string Name, CashFlowSection Section, CashFlowItemKind Kind, int SortOrder, bool Active);

/// <summary>Факт: подтверждённые операции месяца по статье (пусто — без статьи) и направлению, сумма в сумах (положительная).</summary>
public sealed record CashFlowFactCell(int Month, Guid? ItemId, CashFlowDirection Direction, decimal AmountUzs, int Count);

/// <summary>Слой плана: обязательство (Committed) или прогноз (Forecast).</summary>
public enum CashFlowLayer
{
    Committed,
    Forecast,
}

/// <summary>
/// План: остаток обязательства или прогноз месяца по статье; без статьи — служебная строка Source (planned, sales, loans, loans_given, deals).
/// Сумма в сумах положительная, знак — направление.
/// </summary>
public sealed record CashFlowPlanCell(int Month, Guid? ItemId, string Source, CashFlowLayer Layer, CashFlowDirection Direction, decimal AmountUzs);

/// <summary>
/// Отчёт ДДС в виде свода финансового отдела: операционная деятельность (поступления и платежи отдельными блоками), инвестиционная,
/// финансовая, технические операции (перемещения между своими счетами — в чистый поток не входят), без статьи, календарь без статей; чистый
/// поток по месяцам. Знак: поступление +, платёж −. Строки статей — все действующие (как в своде), выключенные — только с суммами.
/// </summary>
public static class CashFlowReportBuilder
{
    private static readonly Dictionary<string, (string Title, int Order)> CalendarRows = new()
    {
        ["planned"] = ("Плановые платежи без статьи", 0),
        ["sales"] = ("Долги клиентов по отгрузкам", 1),
        ["loans"] = ("Кредиты и займы: платежи по графику", 2),
        ["loans_given"] = ("Выданные займы: возвраты по графику", 3),
        ["deals"] = ("Сделки CRM: графики оплат (прогноз)", 4),
    };

    public static (IReadOnlyList<CashFlowReportSection> Sections, IReadOnlyList<decimal> NetActual, IReadOnlyList<decimal> NetCommitted, IReadOnlyList<decimal> NetForecast)
        Build(int months, IReadOnlyList<CashFlowReportItem> items, IReadOnlyList<CashFlowFactCell> facts, IReadOnlyList<CashFlowPlanCell> plan)
    {
        decimal Sign(CashFlowDirection d, decimal amount) => d == CashFlowDirection.In ? amount : -amount;
        decimal[] Zero() => new decimal[months];

        var actual = new Dictionary<string, decimal[]>();
        var committed = new Dictionary<string, decimal[]>();
        var forecast = new Dictionary<string, decimal[]>();
        var counts = new Dictionary<string, int>();
        static string ItemKey(Guid id) => "item:" + id.ToString("N");
        static string NoItemKey(CashFlowDirection d) => d == CashFlowDirection.In ? "none:in" : "none:out";

        decimal[] Cell(Dictionary<string, decimal[]> map, string key) => map.TryGetValue(key, out var v) ? v : map[key] = Zero();

        foreach (var f in facts.Where(f => f.Month >= 0 && f.Month < months))
        {
            var key = f.ItemId is { } id ? ItemKey(id) : NoItemKey(f.Direction);
            Cell(actual, key)[f.Month] += Sign(f.Direction, f.AmountUzs);
            counts[key] = counts.GetValueOrDefault(key) + f.Count;
        }

        foreach (var p in plan.Where(p => p.Month >= 0 && p.Month < months))
        {
            var key = p.ItemId is { } id ? ItemKey(id) : "cal:" + p.Source + (p.Source == "planned" ? (p.Direction == CashFlowDirection.In ? ":in" : ":out") : "");
            Cell(p.Layer == CashFlowLayer.Committed ? committed : forecast, key)[p.Month] += Sign(p.Direction, p.AmountUzs);
        }

        CashFlowReportRow Row(string key, Guid? itemId, string title)
        {
            var a = Round(actual.GetValueOrDefault(key) ?? Zero());
            var c = Round(committed.GetValueOrDefault(key) ?? Zero());
            var f = Round(forecast.GetValueOrDefault(key) ?? Zero());
            var (group, sub) = itemId is null ? (null, null) : CashFlowText.SplitItem(title);
            return new CashFlowReportRow(key, itemId, title, group, sub, a, c, f, a.Sum(), c.Sum() + f.Sum(), counts.GetValueOrDefault(key));
        }

        bool HasData(string key) => actual.ContainsKey(key) || committed.ContainsKey(key) || forecast.ContainsKey(key);

        CashFlowReportBlock Block(string key, string title, IReadOnlyList<CashFlowReportRow> rows) =>
            new(key, title, rows, Sum(rows.Select(r => r.Actual), months), Sum(rows.Select(r => r.Committed), months), Sum(rows.Select(r => r.Forecast), months));

        List<CashFlowReportRow> ItemRows(IEnumerable<CashFlowReportItem> source) => source
            .Where(i => i.Active || HasData(ItemKey(i.Id)))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Name, StringComparer.CurrentCulture)
            .Select(i => Row(ItemKey(i.Id), i.Id, i.Name)).ToList();

        var sections = new List<CashFlowReportSection>();

        CashFlowReportSection Section(string code, string title, bool inNet, IReadOnlyList<CashFlowReportBlock> blocks) =>
            new(code, title, inNet, blocks, Sum(blocks.Select(b => b.Actual), months), Sum(blocks.Select(b => b.Committed), months),
                Sum(blocks.Select(b => b.Forecast), months));

        var operating = items.Where(i => i.Section == CashFlowSection.Operating).ToList();
        sections.Add(Section("operating", "Операционная деятельность", true,
        [
            Block("operating:in", "Поступления от операционной деятельности", ItemRows(operating.Where(i => i.Kind == CashFlowItemKind.Inflow))),
            Block("operating:out", "Платежи по операционной деятельности", ItemRows(operating.Where(i => i.Kind != CashFlowItemKind.Inflow))),
        ]));
        sections.Add(Section("investing", "Инвестиционная деятельность", true,
            [Block("investing", "Инвестиционная деятельность", ItemRows(items.Where(i => i.Section == CashFlowSection.Investing)))]));
        sections.Add(Section("financing", "Финансовая деятельность", true,
            [Block("financing", "Финансовая деятельность", ItemRows(items.Where(i => i.Section == CashFlowSection.Financing)))]));
        sections.Add(Section("technical", "Перемещения между своими счетами (в поток не входят)", false,
            [Block("technical", "Технические операции", ItemRows(items.Where(i => i.Section == CashFlowSection.Technical)))]));

        // Операции и обязательства статей, которых нет в списке (статья другого юрлица и т. п.), не теряются: «Без статьи».
        var known = items.Select(i => ItemKey(i.Id)).ToHashSet();
        foreach (var key in actual.Keys.Concat(committed.Keys).Concat(forecast.Keys).Where(k => k.StartsWith("item:") && !known.Contains(k)).ToList())
        {
            foreach (var map in new[] { actual, committed, forecast })
            {
                if (map.Remove(key, out var values))
                {
                    var target = values.Sum() >= 0 ? "none:in" : "none:out";
                    var cell = Cell(map, target);
                    for (var m = 0; m < months; m++)
                    {
                        cell[m] += values[m];
                    }
                }
            }

            if (counts.Remove(key, out var n))
            {
                counts["none:out"] = counts.GetValueOrDefault("none:out") + n;
            }
        }

        var unclassified = new List<CashFlowReportRow>();
        if (HasData("none:in"))
        {
            unclassified.Add(Row("none:in", null, "Без статьи: поступления"));
        }

        if (HasData("none:out"))
        {
            unclassified.Add(Row("none:out", null, "Без статьи: платежи"));
        }

        if (unclassified.Count > 0)
        {
            sections.Add(Section("unclassified", "Без статьи", true, [Block("unclassified", "Не разнесено по статьям", unclassified)]));
        }

        var calendar = new List<CashFlowReportRow>();
        foreach (var (source, (title, _)) in CalendarRows.OrderBy(r => r.Value.Order))
        {
            if (source == "planned")
            {
                if (HasData("cal:planned:in"))
                {
                    calendar.Add(Row("cal:planned:in", null, title + ": поступления"));
                }

                if (HasData("cal:planned:out"))
                {
                    calendar.Add(Row("cal:planned:out", null, title + ": выплаты"));
                }
            }
            else if (HasData("cal:" + source))
            {
                calendar.Add(Row("cal:" + source, null, title));
            }
        }

        if (calendar.Count > 0)
        {
            sections.Add(Section("calendar", "Платёжный календарь без статей", true, [Block("calendar", "Обязательства и прогноз без статей", calendar)]));
        }

        var net = sections.Where(s => s.InNet).ToList();
        return (sections, Sum(net.Select(s => s.Actual), months), Sum(net.Select(s => s.Committed), months), Sum(net.Select(s => s.Forecast), months));
    }

    private static decimal[] Round(decimal[] values) => values.Select(v => Math.Round(v, 2)).ToArray();

    private static decimal[] Sum(IEnumerable<IReadOnlyList<decimal>> rows, int months)
    {
        var total = new decimal[months];
        foreach (var row in rows)
        {
            for (var m = 0; m < months; m++)
            {
                total[m] += row[m];
            }
        }

        return total;
    }
}

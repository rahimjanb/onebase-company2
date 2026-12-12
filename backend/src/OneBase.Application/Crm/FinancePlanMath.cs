namespace OneBase.Application.Crm;

/// <summary>Расчёты плана без базы: график кредита, неделя календаря, итоговые строки бюджета.</summary>
public static class FinancePlanMath
{
    public const string Annuity = "annuity";
    public const string Equal = "equal";
    public const string Bullet = "bullet";
    public const string None = "none";

    /// <summary>Платёж графика: дата, основной долг, проценты.</summary>
    public sealed record Installment(DateOnly Date, decimal Principal, decimal Interest);

    /// <summary>Сколько ежемесячных платежей: даты «выдача + 1, 2, … месяцев» раньше погашения и сам платёж в дату погашения.</summary>
    public static int Months(DateOnly start, DateOnly end)
    {
        var months = Math.Max((end.Year - start.Year) * 12 + end.Month - start.Month, 0);
        while (months > 0 && start.AddMonths(months) >= end)
        {
            months--;
        }

        return months + 1;
    }

    /// <summary>
    /// График ежемесячных платежей: даты — выдача + 1, 2, … месяцев, последний — дата погашения. Проценты — остаток × ставка / 12. annuity — равные
    /// платежи (основной долг + проценты), equal — равный основной долг, bullet — весь долг последним платежом. Копейки округления — в последнем
    /// платеже, сумма основного долга равна сумме кредита.
    /// </summary>
    public static List<Installment> Schedule(decimal principal, decimal ratePercent, DateOnly start, DateOnly end, string method)
    {
        var n = Months(start, end);
        var r = ratePercent / 100m / 12m;
        var result = new List<Installment>(n);
        var remaining = principal;
        var annuity = method == Annuity && r > 0
            ? Math.Round(principal * r / (1 - (decimal)Math.Pow((double)(1 + r), -n)), 2)
            : 0m;
        for (var i = 1; i <= n; i++)
        {
            var date = i == n ? end : start.AddMonths(i);
            var interest = Math.Round(remaining * r, 2);
            var part = method switch
            {
                Bullet => i == n ? remaining : 0,
                Annuity when r > 0 => i == n ? remaining : Math.Min(remaining, Math.Max(annuity - interest, 0)),
                _ => i == n ? remaining : Math.Round(principal / n, 2),
            };
            remaining -= part;
            result.Add(new Installment(date, part, interest));
        }

        return result;
    }

    /// <summary>Понедельник недели даты.</summary>
    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>
    /// Итоговые строки бюджета (как в отчёте о финансовых результатах) из статей одного месяца; все статьи пусты — null. Пустая статья — ноль.
    /// </summary>
    public static Dictionary<string, decimal?> Totals(IReadOnlyDictionary<string, decimal?> values)
    {
        if (values.Values.All(v => v is null))
        {
            return new Dictionary<string, decimal?>
            {
                ["net_revenue"] = null, ["gross_profit"] = null, ["operating_profit"] = null, ["profit_before_tax"] = null, ["net_profit"] = null, ["net_after_cash"] = null,
            };
        }

        decimal V(string code) => values.GetValueOrDefault(code) ?? 0;
        var net = V("revenue") - V("reductions");
        var gross = net - V("cost_of_sales");
        var operating = gross - V("selling") - V("administrative") - V("other_operating") - V("future_deductible") + V("other_income");
        var beforeTax = operating + V("financial_income") - V("financial_expense") + V("extraordinary");
        var netProfit = beforeTax - V("income_tax") - V("other_taxes");
        return new Dictionary<string, decimal?>
        {
            ["net_revenue"] = net, ["gross_profit"] = gross, ["operating_profit"] = operating, ["profit_before_tax"] = beforeTax, ["net_profit"] = netProfit,
            ["net_after_cash"] = netProfit - V("cash_expenses"),
        };
    }
}

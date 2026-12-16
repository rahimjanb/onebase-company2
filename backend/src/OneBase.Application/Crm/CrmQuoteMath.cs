using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>Параметры цены КП: маржа, пошлина, шаг округления, НДС, курсы на дату КП, сертификат и логистика на позиции под заказ.</summary>
public sealed record QuoteCalcParams(
    decimal MarginPercent,
    decimal DutyPercent,
    decimal RoundTo,
    decimal VatPercent,
    decimal? EurRate,
    decimal? UsdRate,
    decimal OrderOverhead,
    string OverheadCurrency);

public sealed record QuoteCalcLine(CrmQuoteLineSource Source, decimal Quantity, decimal? UnitCost, string CostCurrency, decimal? MarginPercent, decimal? PriceOverride);

/// <summary>Строка после расчёта: себестоимость единицы (сум), цена и сумма (сум), фактическая маржа, %.</summary>
public sealed record QuoteCalcLineResult(decimal? LandedCost, decimal Price, decimal Amount, decimal? Margin);

/// <summary>Итоги КП: без НДС, НДС, с НДС, себестоимость позиций с закупкой, фактическая маржа по ним, %.</summary>
public sealed record QuoteCalcResult(IReadOnlyList<QuoteCalcLineResult> Lines, decimal Subtotal, decimal VatAmount, decimal Total, decimal CostTotal, decimal? Margin);

/// <summary>
/// Цена КП (со слов владельца, 17.12.2026). Все суммы — в сумах, целые.
/// <list type="bullet">
/// <item>Себестоимость единицы: закупка × курс валюты на дату КП.</item>
/// <item>Под заказ: сертификат и логистика делятся между позициями под заказ пропорционально их закупочной стоимости (закупка × количество);
/// пошлина — % от (закупка + доля).</item>
/// <item>Цена = себестоимость ÷ (1 − маржа): 40 % — это маржа в цене, не наценка. Маржа — КП целиком или своя у строки.</item>
/// <item>Цена округляется вверх до шага (1 000 сум), чтобы маржа не стала меньше заданной. Цена вручную — как есть (до сума).</item>
/// <item>Сумма строки = цена × количество; НДС — % от итога без НДС, сверху.</item>
/// </list>
/// </summary>
public static class CrmQuoteMath
{
    public static readonly string[] Currencies = ["UZS", "EUR", "USD"];

    public const decimal MaxMargin = 95m;

    public static QuoteCalcResult Calculate(QuoteCalcParams p, IReadOnlyList<QuoteCalcLine> lines)
    {
        if (p.MarginPercent is < 0 or > MaxMargin)
        {
            throw new FieldValidationException($"Маржа КП — от 0 до {MaxMargin} %.");
        }

        var unit = new decimal?[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].UnitCost is { } cost)
            {
                unit[i] = cost * RateOf(lines[i].CostCurrency, p, $"Строка {i + 1}");
            }
        }

        var orderBase = 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Source == CrmQuoteLineSource.Order && unit[i] is { } u)
            {
                orderBase += u * lines[i].Quantity;
            }
        }

        var overhead = p.OrderOverhead > 0 ? p.OrderOverhead * RateOf(p.OverheadCurrency, p, "Сертификат и логистика") : 0m;
        if (overhead > 0 && orderBase == 0)
        {
            throw new FieldValidationException("Сертификат и логистика делятся на позиции под заказ — добавьте позицию «под заказ» с закупкой или уберите сумму.");
        }

        var step = p.RoundTo > 0 ? p.RoundTo : 1m;
        var results = new QuoteCalcLineResult[lines.Count];
        decimal subtotal = 0, costTotal = 0, costedAmount = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            decimal? landed = unit[i];
            if (line.Source == CrmQuoteLineSource.Order && unit[i] is { } u)
            {
                var share = overhead > 0 ? u * overhead / orderBase : 0m;
                landed = (u + share) * (1 + p.DutyPercent / 100m);
            }

            var margin = line.MarginPercent ?? p.MarginPercent;
            if (margin is < 0 or > MaxMargin)
            {
                throw new FieldValidationException($"Строка {i + 1}: маржа — от 0 до {MaxMargin} %.");
            }

            decimal price;
            if (line.PriceOverride is { } manual)
            {
                price = Math.Round(manual, 0, MidpointRounding.AwayFromZero);
                if (price <= 0)
                {
                    throw new FieldValidationException($"Строка {i + 1}: цена должна быть больше нуля.");
                }
            }
            else if (landed is { } l)
            {
                price = Math.Ceiling(l / (1 - margin / 100m) / step) * step;
                if (price <= 0)
                {
                    throw new FieldValidationException($"Строка {i + 1}: закупка должна быть больше нуля.");
                }
            }
            else
            {
                throw new FieldValidationException($"Строка {i + 1}: укажите закупку или цену.");
            }

            var amount = Math.Round(price * line.Quantity, 0, MidpointRounding.AwayFromZero);
            subtotal += amount;
            decimal? actual = null;
            if (landed is { } lc)
            {
                costTotal += lc * line.Quantity;
                costedAmount += amount;
                actual = Math.Round((price - lc) / price * 100m, 1);
            }

            results[i] = new QuoteCalcLineResult(landed is { } r ? Math.Round(r, 2) : null, price, amount, actual);
        }

        var vat = Math.Round(subtotal * p.VatPercent / 100m, 0, MidpointRounding.AwayFromZero);
        decimal? total = costedAmount > 0 ? Math.Round((costedAmount - costTotal) / costedAmount * 100m, 1) : null;
        return new QuoteCalcResult(results, subtotal, vat, subtotal + vat, Math.Round(costTotal, 2), total);
    }

    private static decimal RateOf(string currency, QuoteCalcParams p, string what)
    {
        var rate = currency switch
        {
            "UZS" => 1m,
            "EUR" => p.EurRate,
            "USD" => p.UsdRate,
            _ => throw new FieldValidationException($"{what}: валюта — одна из: {string.Join(", ", Currencies)}."),
        };
        return rate is > 0 ? rate.Value : throw new FieldValidationException($"{what}: укажите курс {currency} к суму на дату КП.");
    }

    /// <summary>Номер КП: «ДД/ММ-N».</summary>
    public static string Number(DateOnly date, int n) => $"{date.Day:00}/{date.Month:00}-{n}";

    /// <summary>Срок действия по умолчанию: столько дней от даты или до конца месяца.</summary>
    public static DateOnly ValidUntil(DateOnly date, int? days) =>
        days is > 0 ? date.AddDays(days.Value) : new DateOnly(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));
}

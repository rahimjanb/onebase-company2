using OneBase.Application.Sales;
using OneBase.Application.Sales.Settlements;
using OneBase.Application.Sales.Stock;

namespace OneBase.Sales.Tests;

/// <summary>Списки и правила из сверки с «Полевым контролем» 05.12.2026: выведенные SKU, стартовый заказ новинке, программа «2% кешбэк».</summary>
public class AssortmentListsTests
{
    /// <summary>Выведенные SKU сравниваются как у эталона: без регистра, пробелов и нулей в начале («043» = «43»).</summary>
    [Fact]
    public void Retired_codes_compare_like_the_reference()
    {
        var set = RetiredProductSet.From(["043", "189-1", " T118 "]);
        Assert.True(set.Contains("043"));
        Assert.True(set.Contains("43"));
        Assert.True(set.Contains("189-1"));
        Assert.True(set.Contains("t118"));
        Assert.False(set.Contains("002"));
        Assert.False(set.Contains("189"));
        Assert.False(set.Contains(null));
        Assert.False(RetiredProductSet.Empty.Contains("043"));
        Assert.Equal("0", RetiredProductSet.Key("000"));
    }

    /// <summary>Новинка, которую регион не продавал: довести доступный остаток до 10 коробок (вверх до коробки); регион продаёт — по скорости.</summary>
    [Fact]
    public void New_sku_without_sales_in_region_is_topped_up_to_ten_boxes()
    {
        Assert.Equal(30m, StockMath.NewStartKg(0, 0, 3));
        Assert.Equal(15m, StockMath.NewStartKg(0, 16, 3)); // 30 − 16 = 14 кг → 5 коробок
        Assert.Equal(0m, StockMath.NewStartKg(0, 40, 3)); // запаса больше 10 коробок
        Assert.Null(StockMath.NewStartKg(0.5m, 0, 3));
        Assert.Null(StockMath.NewStartKg(0, 0, null));
    }

    /// <summary>Кешбэк 2% — только дилерам программы (Sales:CashbackDealers); программа не задана — всем, как было.</summary>
    [Fact]
    public void Cashback_goes_only_to_program_dealers()
    {
        var program = new HashSet<string> { "азизбек хоразм" };
        Assert.True(SettlementMath.InCashbackProgram("азизбек хоразм", program));
        Assert.False(SettlementMath.InCashbackProgram("бобур самарканд", program));
        Assert.True(SettlementMath.InCashbackProgram("бобур самарканд", new HashSet<string>()));

        var day = new DateOnly(2026, 11, 2);
        var paid = new FifoItem(day, 1_000_000, "отгрузка") { Remaining = 0, Closed = day.AddDays(10) };
        var book = new DealerBook("бобур самарканд", "Дилер Самарканд", "dealer", 30, true, null, null, null, [], [], []);
        Assert.Single(SettlementMath.CashbackOf(book, [paid], 2026, 11));
        Assert.Empty(SettlementMath.CashbackOf(book with { Cashback = false }, [paid], 2026, 11));
    }
}

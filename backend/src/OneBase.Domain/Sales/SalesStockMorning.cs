namespace OneBase.Domain.Sales;

/// <summary>
/// Утренний остаток товара на складе — своя история OneBase: Linko помнит остаток только «на сейчас». Строки дня — копия остатков Linko
/// (linko.ProductBalances, ненулевые) после первой успешной загрузки дня до Sales:StockMorningUntilHour по Ташкенту; товара нет в строках
/// записанного дня — остаток ноль. Pieces — в единицах учёта Linko (штуки), как LinkoProductBalance.Balance; TakenAt — момент загрузки остатков.
/// Аутсток опирается на эти утра, восстанавливая склад завода по дням (OutstockMath.Reconstruct с опорами).
/// </summary>
public class SalesStockMorning
{
    public DateOnly Date { get; set; }

    public long StockId { get; set; }

    public long ProductId { get; set; }

    public decimal Pieces { get; set; }

    public DateTimeOffset TakenAt { get; set; }
}

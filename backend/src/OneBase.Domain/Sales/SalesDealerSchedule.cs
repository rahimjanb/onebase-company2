namespace OneBase.Domain.Sales;

/// <summary>
/// Постоянный дилер в графике отгрузок завода («Доимий график» «Полевого контроля»): в какие дни 4-недельного цикла к нему идёт машина.
/// Цикл — 24 рабочих дня (Пн–Сб × 4 недели) от понедельника Sales:ShipmentCycleAnchor, воскресенье не рабочий; Slots — номера дней цикла
/// 0..23 (0 — Пн 1-й недели, 5 — Сб 1-й, 6 — Пн 2-й …). Counterparty — контрагент первички: регион дилера (название из справочника регионов),
/// прямой клиент завода (название строки первички) или склад Linko вне справочника регионов («AAA»); Name — подпись, как в файле графика.
/// Машина — мин и макс кг рейса (null — без ограничения) и её название из журнала логистики.
/// </summary>
public class SalesDealerSchedule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Name { get; set; }

    public required string Counterparty { get; set; }

    public List<int> Slots { get; set; } = [];

    public decimal? TruckMinKg { get; set; }

    public decimal? TruckMaxKg { get; set; }

    public string? Car { get; set; }

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

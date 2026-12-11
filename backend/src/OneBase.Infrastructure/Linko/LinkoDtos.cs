using System.Text.Json;

namespace OneBase.Infrastructure.Linko;

// Формат ответов Linko External API (snake_case, см. https://sfademo.linko.uz/docs/).

public sealed record LinkoPage<T>(List<T>? Results, List<LinkoItemError>? Errors);

public sealed record LinkoItemError(long? Id, string? ServiceId, JsonElement? Error);

public sealed record LinkoCount(long Count);

public sealed record LinkoRef(long Id, string? Name);

public sealed record LinkoLocation(double? Lat, double? Lon);

public sealed record LinkoMeasurement(long? Id, string? Name, bool? IsWeighted);

public sealed record LinkoUserDto(
    long Id,
    string? Username,
    string? FirstName,
    string? SecondName,
    bool? IsActive,
    LinkoRef? Job,
    LinkoRef? Position);

public sealed record LinkoMarketDto(
    long Id,
    string? Name,
    LinkoRef? MarketType,
    LinkoRef? ResponsibleAgent,
    LinkoRef? Branch,
    string? Address,
    LinkoLocation? Location,
    decimal? Tm);

public sealed record LinkoProductDto(
    long Id,
    string? Name,
    string? Code,
    LinkoRef? Type,
    LinkoMeasurement? Measurement,
    decimal? Tm);

public sealed record LinkoProductTypeDto(long Id, string? Name, LinkoRef? Parent, decimal? Tm);

public sealed record LinkoBorderDto(long Id, string? Name, long? ParentId, bool? IsDelete, decimal? Tm);

public sealed record LinkoMarketUserDto(long Id, long UserId, long MarketId, bool? IsDelete);

public sealed record LinkoOrderLineDto(
    long Id,
    LinkoRef? Product,
    decimal? Amount,
    decimal? ReturnAmount,
    decimal? Price,
    decimal? TotalPrice,
    decimal? TotalWeight,
    decimal? OriginPrice = null,
    decimal? TotalDiscount = null,
    decimal? DiscountPercent = null);

public sealed record LinkoPromotionProductDto(LinkoRef? Product, decimal? Amount, string? Type);

public sealed record LinkoPromotionDto(
    long Id,
    string? Name,
    string? Type,
    string? PromotionType,
    string? DiscountType,
    decimal? Discount,
    DateTime? BeginDate,
    DateTime? TillDate,
    bool? IsApplyAll,
    decimal? Tm,
    List<LinkoPromotionProductDto>? Products);

public sealed record LinkoOrderDto(
    long Id,
    DateTime CreatedDate,
    DateTime? DateDelivery,
    string? Status,
    LinkoRef? Market,
    LinkoRef? Branch,
    LinkoRef? Agent,
    decimal? TotalPrice,
    decimal? TotalWeight,
    decimal? DiscountPrice,
    bool? IsFullReturn,
    LinkoRef? Currency,
    List<LinkoOrderLineDto>? Products,
    decimal? Tm,
    DateTime? AcceptedTime = null,
    LinkoRef? Stock = null);

public sealed record LinkoReturnLineDto(
    long Id,
    decimal? Price,
    LinkoRef? Product,
    long? OrderProductId,
    decimal? Amount,
    decimal? TotalWeight,
    long? OrderId);

public sealed record LinkoReturnDto(
    long Id,
    DateTime CreatedDate,
    string? Status,
    LinkoRef? Market,
    LinkoRef? Agent,
    LinkoRef? Branch,
    decimal? TotalPrice,
    decimal? TotalWeight,
    List<LinkoReturnLineDto>? ReturnedProducts,
    decimal? Tm);

/// <summary>
/// Пользователь визита: в визите Linko есть его имя. По нему заводятся агенты, которых API пользователей не отдаёт (на 05.12.2026 —
/// 595 «Кибрай 1», 477, 496: тысячи визитов и заказов, а в users их нет).
/// </summary>
public sealed record LinkoVisitUserRef(long Id, string? Username, string? FirstName, string? SecondName);

public sealed record LinkoVisitDto(
    long Id,
    LinkoRef? Market,
    LinkoVisitUserRef? User,
    string? Status,
    bool? IsInPlan,
    DateTime Date);

// ---------- Склады, остатки, перемещения ----------

public sealed record LinkoStockDto(long Id, string? Name, string? Code, string? Address, decimal? Tm);

/// <summary>Остаток в штуках. Linko отдаёт balance строкой («0.000000000») — разбирается как число, не как «непустая строка».</summary>
public sealed record LinkoProductBalanceDto(LinkoRef? Product, LinkoRef? Stock, decimal? Balance, decimal? Tm);

public sealed record LinkoStockTransferLineDto(
    long Id,
    LinkoRef? Product,
    decimal? Amount,
    decimal? TotalWeight,
    decimal? TotalWeightNetto,
    decimal? Price,
    decimal? TotalPrice);

public sealed record LinkoStockTransferDto(
    long Id,
    decimal? Tm,
    string? Status,
    LinkoRef? FromStock,
    LinkoRef? ToStock,
    List<LinkoStockTransferLineDto>? Products,
    DateTime? CreatedDate,
    DateTime? DateDelivery,
    DateTime? GivenTime,
    DateTime? AcceptedTime,
    decimal? TotalWeight,
    decimal? TotalPrice,
    long? PriceListId,
    long? CurrencyId,
    string? InvoiceNumber);

// ---------- Платежи и справочники ----------

public sealed record LinkoPaymentDto(
    long Id,
    decimal? Amount,
    LinkoRef? Currency,
    LinkoRef? Market,
    string? PaymentType,
    string? Type,
    string? Status,
    LinkoRef? User,
    DateTime? CreatedDate,
    DateTime? AcceptedTime,
    long? OrderId,
    bool? IsDelete,
    decimal? Tm);

public sealed record LinkoPriceListDto(long Id, string? Name, long? CurrencyId, string? Code, decimal? Tm);

public sealed record LinkoPriceListItemDto(long Id, long? ProductId, long? PriceListId, decimal? Price, long? CurrencyId, decimal? Tm);

public sealed record LinkoProviderDto(long Id, string? Name, decimal? Tm);

public sealed record LinkoCurrencyDto(long Id, string? Name);

public sealed record LinkoContractDto(long Id, DateTime? Date, string? Number, string? Status, bool? IsDelete, decimal? Tm);

// ---------- API планов (staff_balance, performance_indicator) ----------
// Читаются только нужные поля: план, факт, уровень, оклад и начисленная премия (раздел «KPI», право finance.read); контакты сотрудников
// не загружаются.

public sealed record LinkoStaffLastDate(DateTime? LastDate);

public sealed record LinkoStaffUserRef(long Id);

public sealed record LinkoStaffIndicator(long Id, string? Name, string? PlanType);

public sealed record LinkoStaffBalanceDto(
    LinkoStaffUserRef? User,
    int? Level,
    decimal? PlanAmount,
    decimal? SalesAmount,
    decimal? ReturnAmount,
    decimal? FactAmount,
    decimal? PlanForecast,
    decimal? FactPercent,
    decimal? ForecastPercent,
    LinkoStaffIndicator? PerformanceIndicator,
    decimal? SalaryAmount = null,
    decimal? BonusAmount = null);

/// <summary>Страница API планов: count, next (ссылка с токеном — не логировать), results.</summary>
public sealed record LinkoStaffPage<T>(int Count, string? Next, List<T>? Results);

public sealed record LinkoIndicatorLevelDto(long Id, string? CalculationType, decimal? FromAmount, decimal? ToAmount, decimal? BonusAmount);

public sealed record LinkoPerformanceIndicatorDto(
    long Id,
    string? Name,
    string? PlanType,
    bool? ForSupervisor,
    bool? IsActive,
    List<LinkoIndicatorLevelDto>? Levels);

public sealed record LinkoKpiPlanDto(
    long Id,
    LinkoRef? User,
    int Year,
    int Month,
    decimal? Plan,
    LinkoRef? PerformanceIndicator);

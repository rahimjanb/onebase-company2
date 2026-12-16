namespace OneBase.Application.Crm;

/// <summary>Строка КП из формы. Source: Stock (в наличии), Order (под заказ), Manual (работа, услуга). Валюта закупки: UZS, EUR, USD.</summary>
public sealed record CrmQuoteLineInput(
    Guid? ItemId,
    string? Source,
    string? Article,
    string? Name,
    decimal? Quantity,
    string? Unit,
    decimal? UnitCost,
    string? CostCurrency,
    decimal? MarginPercent,
    decimal? PriceOverride);

/// <summary>КП из формы. Number пусто — следующий за день («ДД/ММ-N»). Reason — обязательна при правке выставленного КП.</summary>
public sealed record CrmQuoteInput(
    Guid? ClientId,
    Guid? EquipmentId,
    string? Number,
    DateOnly? Date,
    DateOnly? ValidUntil,
    string? BuyerName,
    string? BuyerCity,
    string? EquipmentText,
    decimal? VatPercent,
    decimal? MarginPercent,
    decimal? DutyPercent,
    decimal? RoundTo,
    decimal? EurRate,
    decimal? UsdRate,
    decimal? OrderOverhead,
    string? OverheadCurrency,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    string? Notes,
    IReadOnlyList<CrmQuoteLineInput>? Lines,
    string? Reason = null);

/// <summary>Смена статуса: Sent (выставлено), Accepted, Rejected, Draft (вернуть в черновик); Reason — для отказа и возврата.</summary>
public sealed record CrmQuoteStatusInput(string? Status, string? Reason);

/// <summary>Реквизиты поставщика для КП: шапка, блок «Поставщик», подпись, подвал; логотип — data URL; цвет — #RRGGBB.</summary>
public sealed record CrmQuoteSupplier(
    string? Name,
    string? Inn,
    string? LegalAddress,
    string? BankAccount,
    string? BankName,
    string? Mfo,
    string? OfficeAddress,
    string? Phone,
    string? Email,
    string? Website,
    string? SignerName,
    string? SignerTitle,
    string? Logo,
    string AccentColor);

/// <summary>Настройки КП: реквизиты и значения по умолчанию; курсы — ручные курсы «Финансы: план» (подставляются в новое КП).</summary>
public sealed record CrmQuoteSettingsView(
    CrmQuoteSupplier Supplier,
    decimal VatPercent,
    decimal MarginPercent,
    decimal DutyPercent,
    decimal RoundTo,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    int? ValidDays,
    decimal? EurRate,
    decimal? UsdRate,
    bool CanEdit);

public sealed record CrmQuoteSettingsInput(
    string? SupplierName,
    string? Inn,
    string? LegalAddress,
    string? BankAccount,
    string? BankName,
    string? Mfo,
    string? OfficeAddress,
    string? Phone,
    string? Email,
    string? Website,
    string? SignerName,
    string? SignerTitle,
    string? Logo,
    string? AccentColor,
    decimal? VatPercent,
    decimal? MarginPercent,
    decimal? DutyPercent,
    decimal? RoundTo,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    int? ValidDays);

public sealed record CrmQuoteLineView(
    Guid Id,
    int LineNo,
    string Source,
    Guid? ItemId,
    string? Sku,
    string? Article,
    string Name,
    decimal Quantity,
    string Unit,
    decimal? UnitCost,
    string CostCurrency,
    decimal? MarginPercent,
    decimal? PriceOverride,
    decimal? LandedCost,
    decimal Price,
    decimal Amount,
    decimal? Margin);

public sealed record CrmQuoteView(
    Guid Id,
    string Number,
    DateOnly Date,
    DateOnly ValidUntil,
    string Status,
    CrmRef Client,
    Guid? EquipmentId,
    string BuyerName,
    string? BuyerCity,
    string? EquipmentText,
    decimal VatPercent,
    decimal MarginPercent,
    decimal DutyPercent,
    decimal RoundTo,
    decimal? EurRate,
    decimal? UsdRate,
    decimal OrderOverhead,
    string OverheadCurrency,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    string? Notes,
    decimal Subtotal,
    decimal VatAmount,
    decimal Total,
    decimal CostTotal,
    decimal? Margin,
    CrmQuoteSupplier Supplier,
    CrmRef? Manager,
    CrmRef? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? CancelledAt,
    CrmRef? CancelledBy,
    string? CancelReason,
    CrmRef? CopiedFrom,
    bool CanEdit,
    IReadOnlyList<CrmQuoteLineView> Lines,
    IReadOnlyList<CrmChangeRow> Changes);

public sealed record CrmQuoteRow(
    Guid Id,
    string Number,
    DateOnly Date,
    DateOnly ValidUntil,
    string Status,
    CrmRef Client,
    string? EquipmentText,
    decimal Total,
    CrmRef? Manager,
    int Lines,
    bool Expired);

public sealed record CrmQuotePage(IReadOnlyList<CrmQuoteRow> Items, int Total, int Page, int PageSize);

public sealed record CrmQuoteSearch(string? Query, Guid? ClientId, string? Status, Guid? ManagerId, bool Mine, DateOnly? From, DateOnly? To, int Page, int PageSize);

/// <summary>Оборудование клиента для КП: id и строка «Производитель Модель, S/N …».</summary>
public sealed record CrmQuoteEquipment(Guid Id, string Text, DateOnly? WarrantyUntil);

/// <summary>Заготовка нового КП: следующий номер, срок действия, покупатель, оборудование клиента, параметры по умолчанию и курсы.</summary>
public sealed record CrmQuoteDraft(
    string Number,
    DateOnly Date,
    DateOnly ValidUntil,
    CrmRef? Client,
    string? BuyerName,
    string? BuyerCity,
    IReadOnlyList<CrmQuoteEquipment> Equipment,
    CrmQuoteSettingsView Settings);

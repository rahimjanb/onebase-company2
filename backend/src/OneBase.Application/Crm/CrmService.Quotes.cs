using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Коммерческие предложения (КП): номер «ДД/ММ-N», покупатель и его оборудование, строки «в наличии», «под заказ» и работы, цена по марже
/// (CrmQuoteMath), НДС сверху, итоги в сумах. Черновик правится свободно; выставленное — только с причиной (было/стало — в журнале
/// исправлений); удаления нет — отмена с причиной. При выставлении в КП сохраняется снимок реквизитов поставщика. PDF собирает веб-клиент
/// по данным КП (тот же вид, что у образца владельца).
/// </summary>
public sealed partial class CrmService
{
    private const int MaxQuoteLines = 200;
    private const int MaxLogoChars = 560_000;

    private static readonly Regex QuoteNumberTail = new(@"-(\d+)$", RegexOptions.Compiled);
    private static readonly Regex HexColor = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
    private static readonly Regex LogoData = new("^data:image/(png|jpeg);base64,[A-Za-z0-9+/=]+$", RegexOptions.Compiled);

    // ---------- Настройки КП ----------

    private async Task<CrmQuoteSettings> QuoteSettingsEntityAsync(CancellationToken ct) =>
        await db.CrmQuoteSettings.FirstOrDefaultAsync(s => s.Id == 1, ct) ?? new CrmQuoteSettings();

    private static CrmQuoteSupplier Supplier(CrmQuoteSettings s) => new(s.SupplierName, s.Inn, s.LegalAddress, s.BankAccount, s.BankName, s.Mfo,
        s.OfficeAddress, s.Phone, s.Email, s.Website, s.SignerName, s.SignerTitle, s.Logo, s.AccentColor);

    public async Task<CrmQuoteSettingsView> QuoteSettingsAsync(CrmContext ctx, CancellationToken ct)
    {
        var s = await QuoteSettingsEntityAsync(ct);
        var rates = await db.FinanceRates.AsNoTracking().Where(r => r.Currency == "EUR" || r.Currency == "USD").ToDictionaryAsync(r => r.Currency, r => r.Rate, ct);
        return new CrmQuoteSettingsView(Supplier(s), s.VatPercent, s.MarginPercent, s.DutyPercent, s.RoundTo, s.PaymentTerms, s.DeliveryTime, s.DeliveryTerms,
            s.ValidDays, rates.TryGetValue("EUR", out var eur) ? eur : null, rates.TryGetValue("USD", out var usd) ? usd : null, ctx.Manages, s.Warranty);
    }

    /// <summary>Реквизиты и значения по умолчанию — руководитель продаж.</summary>
    public async Task SaveQuoteSettingsAsync(CrmContext ctx, CrmQuoteSettingsInput input, CancellationToken ct)
    {
        RequireManage(ctx);
        var s = await db.CrmQuoteSettings.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (s is null)
        {
            s = new CrmQuoteSettings();
            db.CrmQuoteSettings.Add(s);
        }

        s.SupplierName = Text(input.SupplierName, 300, "Поставщик");
        s.Inn = Text(input.Inn, 32, "ИНН");
        s.LegalAddress = Text(input.LegalAddress, 500, "Юридический адрес");
        s.BankAccount = Text(input.BankAccount, 64, "Расчётный счёт");
        s.BankName = Text(input.BankName, 300, "Банк");
        s.Mfo = Text(input.Mfo, 16, "МФО");
        s.OfficeAddress = Text(input.OfficeAddress, 500, "Адрес офиса");
        s.Phone = Text(input.Phone, 64, "Телефон");
        s.Email = Text(input.Email, 200, "Почта");
        s.Website = Text(input.Website, 200, "Сайт");
        s.SignerName = Text(input.SignerName, 200, "Кто подписывает");
        s.SignerTitle = Text(input.SignerTitle, 200, "Должность");
        var logo = input.Logo?.Trim();
        if (string.IsNullOrEmpty(logo))
        {
            s.Logo = null;
        }
        else if (logo.Length > MaxLogoChars || !LogoData.IsMatch(logo))
        {
            throw new FieldValidationException("Логотип — картинка PNG или JPEG до 400 КБ.");
        }
        else
        {
            s.Logo = logo;
        }

        var color = input.AccentColor?.Trim();
        s.AccentColor = string.IsNullOrEmpty(color) ? CrmQuoteSettings.DefaultAccent
            : HexColor.IsMatch(color) ? color.ToLowerInvariant() : throw new FieldValidationException("Цвет — в виде #2c7c58.");
        s.VatPercent = Percent(input.VatPercent, CrmQuoteSettings.DefaultVat, 0, 50, "НДС");
        s.MarginPercent = Percent(input.MarginPercent, CrmQuoteSettings.DefaultMargin, 0, CrmQuoteMath.MaxMargin, "Маржа");
        s.DutyPercent = Percent(input.DutyPercent, CrmQuoteSettings.DefaultDuty, 0, 100, "Пошлина");
        s.RoundTo = RoundStep(input.RoundTo ?? CrmQuoteSettings.DefaultRoundTo);
        s.PaymentTerms = Text(input.PaymentTerms, 500, "Условия оплаты");
        s.DeliveryTime = Text(input.DeliveryTime, 500, "Срок поставки");
        s.DeliveryTerms = Text(input.DeliveryTerms, 500, "Условия поставки");
        s.Warranty = Text(input.Warranty, 500, "Гарантия");
        s.ValidDays = input.ValidDays is null or 0 ? null
            : input.ValidDays is > 0 and <= 365 ? input.ValidDays : throw new FieldValidationException("Срок действия — от 1 до 365 дней или до конца месяца.");
        s.UpdatedAt = clock.GetUtcNow();
        s.UpdatedById = ctx.UserId;
        Audit(ctx, "crm.quote.settings", "crm.quote", Guid.Empty, new { s.SupplierName, s.VatPercent, s.MarginPercent, s.DutyPercent, s.RoundTo });
        await db.SaveChangesAsync(ct);
    }

    private static decimal Percent(decimal? value, decimal fallback, decimal min, decimal max, string what)
    {
        var v = value ?? fallback;
        return v >= min && v <= max ? Math.Round(v, 2) : throw new FieldValidationException($"{what} — от {min} до {max} %.");
    }

    private static decimal RoundStep(decimal value) =>
        value is >= 0 and <= 1_000_000 ? Math.Round(value, 2) : throw new FieldValidationException("Округление цены — от 0 до 1 000 000 сум.");

    // ---------- Заготовка ----------

    /// <summary>
    /// Новое КП: следующий номер за сегодня, срок действия, покупатель (юр. название клиента, иначе название) и город, карточка и оборудование
    /// клиента, параметры по умолчанию. Тот, кто не видит себестоимость, не получает маржу по умолчанию.
    /// </summary>
    public async Task<CrmQuoteDraft> QuoteDraftAsync(CrmContext ctx, Guid? clientId, CancellationToken ct, bool seesCost = true, Guid? dealId = null)
    {
        var settings = await QuoteSettingsAsync(ctx, ct);
        if (!seesCost)
        {
            settings = settings with { MarginPercent = 0 };
        }

        var date = Today;
        var number = await NextQuoteNumberAsync(date, ct);
        CrmQuoteClient? card = null;
        if (clientId is { } id)
        {
            card = await QuoteClientAsync(id, ct);
        }

        var days = await db.CrmQuoteSettings.AsNoTracking().Where(s => s.Id == 1).Select(s => s.ValidDays).FirstOrDefaultAsync(ct);
        // Новое КП из карточки сделки: сделка того же клиента — сразу в КП.
        var deal = card is not null && dealId is { } d ? card.Deals?.FirstOrDefault(x => x.Id == d) : null;
        return new CrmQuoteDraft(number, date, CrmQuoteMath.ValidUntil(date, days), card is null ? null : new CrmRef(card.Id, card.Name),
            card is null ? null : card.LegalName ?? card.Name, card?.City, card?.Equipment ?? [], settings, card, seesCost,
            deal is null ? null : new CrmRef(deal.Id, deal.Title));
    }

    /// <summary>Карточка клиента в КП: название, юр. название, ИНН, город, статус, оборудование, дата последнего КП (кроме отменённых) и сделки — для привязки КП.</summary>
    public async Task<CrmQuoteClient> QuoteClientAsync(Guid clientId, CancellationToken ct)
    {
        var c = await db.CrmClients.AsNoTracking().Where(x => x.Id == clientId)
            .Select(x => new { x.Id, x.Name, x.LegalName, x.Inn, City = x.Region == null ? null : x.Region.Name, x.Status })
            .FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Клиент не найден.");
        var equipment = await QuoteEquipmentAsync(clientId, ct);
        var last = await db.CrmQuotes.AsNoTracking().Where(q => q.ClientId == clientId && q.Status != CrmQuoteStatus.Cancelled)
            .MaxAsync(q => (DateOnly?)q.Date, ct);
        var deals = (await db.CrmDeals.AsNoTracking().Where(d => d.ClientId == clientId).OrderByDescending(d => d.CreatedAt)
                .Select(d => new { d.Id, d.Title, d.Stage, d.Amount, d.Currency }).ToListAsync(ct))
            .Select(d => new CrmQuoteDeal(d.Id, d.Title, d.Stage.ToString(), d.Amount, d.Currency, d.Stage is CrmDealStage.Completed or CrmDealStage.Lost))
            .OrderBy(d => d.Closed).ToList();
        return new CrmQuoteClient(c.Id, c.Name, string.IsNullOrWhiteSpace(c.LegalName) ? null : c.LegalName.Trim(), c.Inn, c.City, c.Status.ToString(),
            equipment.Count, last, equipment, deals);
    }

    /// <summary>
    /// Оборудование клиента для шапки КП: «Производитель Модель, S/N серийный»; для выбора — «Модель · S/N»; в «Оборудование в КП» — тип из
    /// каталога моделей (если модель там есть) и модель.
    /// </summary>
    public Task<List<CrmQuoteEquipment>> QuoteEquipmentAsync(Guid clientId, CancellationToken ct) =>
        QuoteEquipmentAsync(db.CrmEquipment.Where(e => e.ClientId == clientId).OrderByDescending(e => e.InUse).ThenBy(e => e.Model), ct);

    private async Task<List<CrmQuoteEquipment>> QuoteEquipmentAsync(IQueryable<CrmEquipment> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking()
            .Select(e => new { e.Id, e.ManufacturerId, Manufacturer = e.Manufacturer == null ? null : e.Manufacturer.Name, e.Model, e.SerialNumber, e.WarrantyUntil, e.InUse })
            .ToListAsync(ct);
        var models = rows.Select(r => r.Model.ToLower()).Distinct().ToList();
        var types = await db.CrmCatalogModels.AsNoTracking().Where(m => m.Type != null && models.Contains(m.Model.ToLower()))
            .Select(m => new { m.ManufacturerId, Model = m.Model.ToLower(), m.Type }).ToListAsync(ct);
        return rows.Select(e =>
        {
            var name = EquipmentName(e.Manufacturer, e.Model);
            var type = (types.FirstOrDefault(t => t.Model == e.Model.ToLower() && t.ManufacturerId == e.ManufacturerId)
                        ?? types.FirstOrDefault(t => t.Model == e.Model.ToLower()))?.Type?.Trim();
            var label = string.IsNullOrWhiteSpace(e.SerialNumber) ? name : $"{name} · S/N {e.SerialNumber}";
            var print = string.IsNullOrEmpty(type) || name.StartsWith(type, StringComparison.OrdinalIgnoreCase) ? name : $"{type} {name}";
            return new CrmQuoteEquipment(e.Id, EquipmentLine(e.Manufacturer, e.Model, e.SerialNumber), e.WarrantyUntil, label, print,
                string.IsNullOrWhiteSpace(e.SerialNumber) ? null : e.SerialNumber, e.InUse);
        }).ToList();
    }

    /// <summary>Оборудование КП по порядку выбора (единицы, которых уже нет, пропускаются).</summary>
    private async Task<List<CrmQuoteEquipment>> QuoteUnitsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var found = (await QuoteEquipmentAsync(db.CrmEquipment.Where(e => ids.Contains(e.Id)), ct)).ToDictionary(e => e.Id);
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    /// <summary>
    /// История КП по единице оборудования (карточка клиента → «Оборудование у клиента»): КП для неё — в оборудовании КП или в строке, кроме
    /// отменённых; позиции, привязанные к единице, и для каких ещё единиц КП.
    /// </summary>
    public async Task<CrmEquipmentQuotes> EquipmentQuotesAsync(Guid equipmentId, CancellationToken ct)
    {
        var unit = (await QuoteEquipmentAsync(db.CrmEquipment.Where(e => e.Id == equipmentId), ct)).FirstOrDefault()
            ?? throw new FieldNotFoundException("Оборудование не найдено.");
        var client = await db.CrmEquipment.AsNoTracking().Where(e => e.Id == equipmentId).Select(e => new CrmRef(e.ClientId, e.Client!.Name)).FirstAsync(ct);
        var today = Today;
        var rows = await db.CrmQuotes.AsNoTracking()
            .Where(q => q.Status != CrmQuoteStatus.Cancelled && (q.Units.Any(u => u.EquipmentId == equipmentId) || q.Lines.Any(l => l.EquipmentId == equipmentId)))
            .OrderByDescending(q => q.Date).ThenByDescending(q => q.CreatedAt).Take(100)
            .Select(q => new
            {
                q.Id, q.Number, q.Date, q.Status, q.ValidUntil, q.Total, Lines = q.Lines.Count,
                Items = q.Lines.Where(l => l.EquipmentId == equipmentId).OrderBy(l => l.LineNo)
                    .Select(l => new { l.Article, l.Name, l.Quantity, l.Unit, l.Price, l.Amount }).ToList(),
                Others = q.Units.Where(u => u.EquipmentId != equipmentId).OrderBy(u => u.SortOrder)
                    .Select(u => new { Manufacturer = u.Equipment!.Manufacturer == null ? null : u.Equipment.Manufacturer.Name, u.Equipment.Model, u.Equipment.SerialNumber })
                    .ToList(),
            })
            .ToListAsync(ct);
        var quotes = rows.Select(q => new CrmEquipmentQuote(q.Id, q.Number, q.Date, q.Status.ToString(), q.Status == CrmQuoteStatus.Sent && q.ValidUntil < today,
            Plain(q.Total), Plain(q.Items.Sum(l => l.Amount)), q.Lines,
            q.Items.Select(l => new CrmEquipmentQuoteLine(l.Article, l.Name, Plain(l.Quantity), l.Unit, Plain(l.Price), Plain(l.Amount))).ToList(),
            q.Others.Select(o => string.IsNullOrWhiteSpace(o.SerialNumber) ? EquipmentName(o.Manufacturer, o.Model) : $"{EquipmentName(o.Manufacturer, o.Model)} · S/N {o.SerialNumber}")
                .ToList())).ToList();
        return new CrmEquipmentQuotes(unit, client, quotes);
    }

    private static string EquipmentName(string? manufacturer, string model) =>
        string.IsNullOrWhiteSpace(manufacturer) || model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase) ? model : $"{manufacturer} {model}";

    private static string EquipmentLine(string? manufacturer, string model, string? serial)
    {
        var name = EquipmentName(manufacturer, model);
        return string.IsNullOrWhiteSpace(serial) ? name : $"{name}, S/N {serial}";
    }

    private async Task<string> NextQuoteNumberAsync(DateOnly date, CancellationToken ct)
    {
        var numbers = await db.CrmQuotes.AsNoTracking().Where(q => q.Date == date).Select(q => q.Number).ToListAsync(ct);
        var max = numbers.Select(n => QuoteNumberTail.Match(n)).Where(m => m.Success).Select(m => int.TryParse(m.Groups[1].Value, out var v) ? v : 0)
            .DefaultIfEmpty(0).Max();
        return CrmQuoteMath.Number(date, Math.Max(max, numbers.Count) + 1);
    }

    // ---------- Список и карточка ----------

    public async Task<CrmQuotePage> SearchQuotesAsync(CrmContext ctx, CrmQuoteSearch search, CancellationToken ct)
    {
        var q = db.CrmQuotes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search.Query))
        {
            var text = search.Query.Trim().ToLower();
            q = q.Where(x => x.Number.ToLower().Contains(text) || x.BuyerName.ToLower().Contains(text) || x.Client!.Name.ToLower().Contains(text)
                || (x.EquipmentText != null && x.EquipmentText.ToLower().Contains(text))
                || (x.SupplierInvoice != null && x.SupplierInvoice.ToLower().Contains(text)) || (x.Deal != null && x.Deal.Title.ToLower().Contains(text))
                || x.Lines.Any(l => (l.Article != null && l.Article.ToLower().Contains(text))
                    || l.Name.ToLower().Contains(text)));
        }

        if (search.ClientId is { } client)
        {
            q = q.Where(x => x.ClientId == client);
        }

        if (search.EquipmentId is { } equipment)
        {
            q = q.Where(x => x.Units.Any(u => u.EquipmentId == equipment) || x.Lines.Any(l => l.EquipmentId == equipment));
        }

        if (Parse<CrmQuoteStatus>(search.Status, "Статус") is { } status)
        {
            q = q.Where(x => x.Status == status);
        }

        if (search.Mine)
        {
            q = q.Where(x => x.ManagerId == ctx.UserId);
        }
        else if (search.ManagerId is { } manager)
        {
            q = q.Where(x => x.ManagerId == manager);
        }

        if (search.From is { } from)
        {
            q = q.Where(x => x.Date >= from);
        }

        if (search.To is { } to)
        {
            q = q.Where(x => x.Date <= to);
        }

        var total = await q.CountAsync(ct);
        var size = Math.Clamp(search.PageSize, 1, 200);
        var page = Math.Max(1, search.Page);
        var today = Today;
        var items = await q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Skip((page - 1) * size).Take(size)
            .Select(x => new CrmQuoteRow(x.Id, x.Number, x.Date, x.ValidUntil, x.Status.ToString(), new CrmRef(x.ClientId, x.Client!.Name), x.EquipmentText, x.Total,
                x.Manager == null ? null : new CrmRef(x.Manager.Id, x.Manager.FullName), x.Lines.Count,
                x.Status == CrmQuoteStatus.Sent && x.ValidUntil < today, x.Deal == null ? null : new CrmRef(x.Deal.Id, x.Deal.Title)))
            .ToListAsync(ct);
        return new CrmQuotePage(items, total, page, size);
    }

    /// <summary>
    /// КП для формы и просмотра. Себестоимость, маржа и прибыль строк считаются заново по сохранённым закупкам и параметрам. Строки без своей
    /// маржи получают маржу КП; строка, у которой сохранённая цена не совпадает с расчётной (КП до ТЗ «Новое КП» или курс поменялся), приходит
    /// как «цена вручную» с прежней ценой — цены и итоги КП не меняются. Тому, кто не видит себестоимость (seesCost = false): без закупки,
    /// маржи, себестоимости, прибыли и суммы сертификата и логистики (и без снимков «было/стало» в журнале), с нижней границей цены строки —
    /// цена с маржой КП. Пошлина и курсы видны: это не себестоимость.
    /// </summary>
    public async Task<CrmQuoteView> GetQuoteAsync(CrmContext ctx, Guid id, CancellationToken ct, bool seesCost = true)
    {
        var quote = await db.CrmQuotes.AsNoTracking().Include(x => x.Client).Include(x => x.Manager).Include(x => x.CreatedBy).Include(x => x.CancelledBy)
            .Include(x => x.Lines).ThenInclude(l => l.Item).Include(x => x.Units).Include(x => x.Deal).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new FieldNotFoundException("КП не найдено.");
        var units = await QuoteUnitsAsync(quote.Units.OrderBy(u => u.SortOrder).Select(u => u.EquipmentId).ToList(), ct);
        var supplier = quote.Supplier is { } json ? JsonSerializer.Deserialize<CrmQuoteSupplier>(json, ChangeJson)! : Supplier(await QuoteSettingsEntityAsync(ct));
        CrmRef? copiedFrom = quote.CopiedFromId is { } from
            ? await db.CrmQuotes.AsNoTracking().Where(x => x.Id == from).Select(x => new CrmRef(x.Id, x.Number)).FirstOrDefaultAsync(ct)
            : null;
        CrmRef? ticket = quote.ServiceTicketId is { } ticketId
            ? await db.CrmServiceTickets.AsNoTracking().Where(x => x.Id == ticketId).Select(x => new { x.Id, x.Number }).FirstOrDefaultAsync(ct) is { } t ? new CrmRef(t.Id, $"№{t.Number}") : null
            : null;
        var ordered = quote.Lines.OrderBy(l => l.LineNo).ToList();
        var (calc, overrides) = Recalculate(quote, ordered);
        var lines = ordered.Select((l, i) =>
        {
            var r = calc?.Lines[i];
            var landed = r is null ? l.LandedCost : r.LandedCost;
            decimal? margin = r is null ? (l.LandedCost is { } c && l.Price > 0 ? Math.Round((l.Price - c) / l.Price * 100m, 1) : null) : r.Margin;
            var view = new CrmQuoteLineView(l.Id, l.LineNo, l.Source.ToString(), l.ItemId, l.Item?.Sku, l.Article, l.Name, Plain(l.Quantity), l.Unit, Plain(l.UnitCost),
                l.CostCurrency, Plain(l.MarginPercent ?? quote.MarginPercent), Plain(overrides[i]), Plain(landed), Plain(l.Price), Plain(l.Amount), margin,
                r?.Profit is { } profit ? Plain(profit) : null, null, l.EquipmentId);
            return seesCost ? view : view with
            {
                UnitCost = null, MarginPercent = null, LandedCost = null, Margin = null, Profit = null,
                PriceFloor = landed is { } floor ? CrmQuoteMath.PriceAt(floor, quote.MarginPercent, quote.RoundTo) : null,
            };
        }).ToList();
        var costed = quote.Lines.Where(l => l.LandedCost != null).Sum(l => l.Amount);
        decimal? quoteMargin = calc is not null ? calc.Margin : costed > 0 ? Math.Round((costed - quote.CostTotal) / costed * 100m, 1) : null;
        var changes = await ChangesAsync(CrmChanges.Quote, [id], ct);
        if (!seesCost)
        {
            changes = changes.Select(c => c with { Before = null, After = null }).ToList();
        }

        return new CrmQuoteView(quote.Id, quote.Number, quote.Date, quote.ValidUntil, quote.Status.ToString(), new CrmRef(quote.ClientId, quote.Client!.Name),
            quote.EquipmentId, quote.BuyerName, quote.BuyerCity, quote.EquipmentText, Plain(quote.VatPercent), seesCost ? Plain(quote.MarginPercent) : 0,
            Plain(quote.DutyPercent), Plain(quote.RoundTo), Plain(quote.EurRate), Plain(quote.UsdRate), seesCost ? Plain(quote.OrderOverhead) : 0, quote.OverheadCurrency,
            quote.PaymentTerms, quote.DeliveryTime, quote.DeliveryTerms, quote.Notes, Plain(quote.Subtotal), Plain(quote.VatAmount), Plain(quote.Total),
            seesCost ? Plain(calc?.CostTotal ?? quote.CostTotal) : 0, seesCost ? quoteMargin : null, supplier,
            quote.Manager is { } m ? new CrmRef(m.Id, m.FullName) : null, quote.CreatedBy is { } cb ? new CrmRef(cb.Id, cb.FullName) : null,
            quote.CreatedAt, quote.SentAt, quote.CancelledAt, quote.CancelledBy is { } x ? new CrmRef(x.Id, x.FullName) : null, quote.CancelReason, copiedFrom,
            CanEdit(ctx, quote.Client.ManagerId) && quote.Status != CrmQuoteStatus.Cancelled, lines, changes, quote.Warranty, quote.Remark, ticket, seesCost,
            seesCost && calc?.Profit is { } p ? Plain(p) : null, seesCost ? calc?.Markup : null, units, quote.SupplierInvoice,
            quote.Deal is { } deal ? new CrmRef(deal.Id, deal.Title) : null);
    }

    /// <summary>
    /// Пересчёт сохранённого КП для формы: маржа строки — своя или маржа КП; строка без цены вручную, у которой сохранённая цена не равна
    /// расчётной, становится «ценой вручную» с сохранённой ценой. Расчёт не сходится (нет курса и т. п.) — null и цены вручную как есть.
    /// </summary>
    private static (QuoteCalcResult? Calc, decimal?[] Overrides) Recalculate(CrmQuote quote, IReadOnlyList<CrmQuoteLine> lines)
    {
        var overrides = lines.Select(l => l.PriceOverride).ToArray();
        if (lines.Count == 0)
        {
            return (null, overrides);
        }

        var p = new QuoteCalcParams(quote.MarginPercent, quote.DutyPercent, quote.RoundTo, quote.VatPercent, quote.EurRate, quote.UsdRate, quote.OrderOverhead,
            quote.OverheadCurrency);
        QuoteCalcResult Run() => CrmQuoteMath.Calculate(p, lines.Select((l, i) => new QuoteCalcLine(l.Source, l.Quantity, l.UnitCost, l.CostCurrency,
            l.MarginPercent ?? quote.MarginPercent, overrides[i])).ToList());
        try
        {
            var calc = Run();
            var changed = false;
            for (var i = 0; i < lines.Count; i++)
            {
                if (overrides[i] is null && calc.Lines[i].Price != lines[i].Price)
                {
                    overrides[i] = lines[i].Price;
                    changed = true;
                }
            }

            return (changed ? Run() : calc, overrides);
        }
        catch (FieldValidationException)
        {
            return (null, lines.Select(l => l.PriceOverride).ToArray());
        }
    }

    // ---------- Создание и правка ----------

    public Task<Guid> CreateQuoteAsync(CrmContext ctx, CrmQuoteInput input, CancellationToken ct, bool seesCost = true) => stock.RetryAsync(async () =>
    {
        var client = await db.CrmClients.FirstOrDefaultAsync(c => c.Id == (input.ClientId ?? Guid.Empty), ct)
            ?? throw new FieldValidationException("Выберите клиента.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        var quote = new CrmQuote
        {
            Number = "", BuyerName = client.Name, ClientId = client.Id, ManagerId = client.ManagerId ?? ctx.UserId, CreatedById = ctx.UserId,
        };
        await ApplyQuoteAsync(quote, input, client.Name, ct, seesCost);
        quote.DealId = input.DealId is { } dealId ? (await ClientDealAsync(dealId, client.Id, ct)).Id : null;
        db.CrmQuotes.Add(quote);
        Audit(ctx, "crm.quote.create", "crm.quote", quote.Id, new { quote.Number, quote.Total, quote.DealId });
        await db.SaveChangesAsync(ct);
        return quote.Id;
    });

    /// <summary>
    /// Черновик правится свободно; выставленное, принятое и отказное КП — с причиной (было/стало — в журнале). Отменённое не правится. КП по
    /// сервисной заявке — только цены, маржа и условия (позиции — из заявки); правка попадает в историю заявки.
    /// </summary>
    public Task UpdateQuoteAsync(CrmContext ctx, Guid id, CrmQuoteInput input, CancellationToken ct, bool seesCost = true) => stock.RetryAsync(async () =>
    {
        var quote = await QuoteForEditAsync(ctx, id, ct);
        if (quote.Status == CrmQuoteStatus.Cancelled)
        {
            throw new FieldConflictException("КП отменено — сделайте копию.");
        }

        if (input.ClientId is { } clientId && clientId != quote.ClientId)
        {
            throw new FieldValidationException("Клиента в КП не меняют — сделайте новое КП.");
        }

        await RequireServiceQuoteStructureAsync(quote, input, ct);
        var form = input;
        if (quote.ServiceTicketId is not null)
        {
            // КП по сервисной заявке: оборудование и привязка строк — из заявки (строки те же, по порядку), форма их не меняет.
            var existing = quote.Lines.OrderBy(l => l.LineNo).ToList();
            form = input with
            {
                EquipmentIds = quote.Units.OrderBy(u => u.SortOrder).Select(u => u.EquipmentId).ToList(),
                Lines = (input.Lines ?? []).Select((l, i) => l with { EquipmentId = i < existing.Count ? existing[i].EquipmentId : null }).ToList(),
            };
        }

        var issued = quote.Status != CrmQuoteStatus.Draft;
        var reason = issued ? Reason(form.Reason, "исправления выставленного КП") : null;
        var names = issued ? await EquipmentNamesAsync(quote, form, ct) : null;
        var before = issued ? QuoteSnapshot(quote, names) : null;
        var costs = quote.ServiceTicketId is null ? null : quote.Lines.ToDictionary(l => l.Id, l => (l.UnitCost, l.CostCurrency));
        await ApplyQuoteAsync(quote, form, quote.Client!.Name, ct, seesCost);
        quote.UpdatedAt = clock.GetUtcNow();
        if (issued)
        {
            var after = QuoteSnapshot(quote, names);
            if (JsonSerializer.Serialize(before, ChangeJson) == JsonSerializer.Serialize(after, ChangeJson))
            {
                return true;
            }

            Change(ctx, CrmChanges.Quote, quote.Id, CrmChanges.Update, quote.ClientId, reason!, before, after);
        }

        if (costs is not null)
        {
            // Закупку строки-запчасти поменяли вручную — источник цены «вручную».
            foreach (var line in quote.Lines.Where(l => l.ServiceKind == CrmQuoteServiceKind.Part && costs.TryGetValue(l.Id, out var c) && c != (l.UnitCost, l.CostCurrency)))
            {
                line.CostSource = line.UnitCost is null ? null : CrmServiceCostSource.Manual;
            }

            await AfterServiceQuoteAsync(quote, ctx.UserId,
                $"КП № {quote.Number} исправлено в CRM{(reason is null ? "" : $" ({reason})")}: {OneBase.Application.Procurement.ProcurementRules.Money(quote.Total)} сум с НДС", false, ct);
        }

        Audit(ctx, "crm.quote.update", "crm.quote", quote.Id, new { quote.Number, quote.Total });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Статус: Sent — выставить клиенту (нужны реквизиты; снимок реквизитов сохраняется в КП), Accepted — принято, Rejected — отказ,
    /// Draft — вернуть в черновик (с причиной). Всё — в журнале исправлений; КП по сервисной заявке — и в истории заявки, статус заявки меняется.
    /// </summary>
    public Task SetQuoteStatusAsync(CrmContext ctx, Guid id, CrmQuoteStatusInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var quote = await QuoteForEditAsync(ctx, id, ct);
        if (await ApplyQuoteStatusAsync(ctx, quote, input, ct) is { } text)
        {
            await AfterServiceQuoteAsync(quote, ctx.UserId, text, quote.Status == CrmQuoteStatus.Accepted, ct);
            await db.SaveChangesAsync(ct);
        }

        return true;
    });

    /// <summary>Смена статуса КП без сохранения: проверки, снимок реквизитов, журнал. Возвращает текст для истории (null — статус тот же).</summary>
    private async Task<string?> ApplyQuoteStatusAsync(CrmContext ctx, CrmQuote quote, CrmQuoteStatusInput input, CancellationToken ct)
    {
        var target = Parse<CrmQuoteStatus>(input.Status, "Статус") ?? throw new FieldValidationException("Укажите статус.");
        if (target == quote.Status)
        {
            return null;
        }

        if (quote.Status == CrmQuoteStatus.Cancelled || target == CrmQuoteStatus.Cancelled)
        {
            throw new FieldConflictException(target == CrmQuoteStatus.Cancelled ? "Отмена КП — отдельной кнопкой, с причиной." : "КП отменено — сделайте копию.");
        }

        await RequireServiceQuoteStatusAsync(quote, target, ct);

        string reason;
        switch (target)
        {
            case CrmQuoteStatus.Sent:
                if (quote.Status == CrmQuoteStatus.Draft)
                {
                    var settings = await QuoteSettingsEntityAsync(ct);
                    if (string.IsNullOrWhiteSpace(settings.SupplierName))
                    {
                        throw new FieldConflictException("Заполните реквизиты поставщика: CRM → Настройки → КП.");
                    }

                    quote.Supplier = JsonSerializer.Serialize(Supplier(settings), ChangeJson);
                    quote.SentAt = clock.GetUtcNow();
                }

                reason = Text(input.Reason, 1000, "Причина") ?? "Выставлено клиенту";
                break;
            case CrmQuoteStatus.Accepted:
                RequireIssued(quote);
                reason = Text(input.Reason, 1000, "Причина") ?? "Клиент принял КП";
                break;
            case CrmQuoteStatus.Rejected:
                RequireIssued(quote);
                reason = Reason(input.Reason, "отказа");
                break;
            default:
                reason = Reason(input.Reason, "возврата в черновик");
                quote.Supplier = null;
                quote.SentAt = null;
                break;
        }

        var before = quote.Status.ToString();
        quote.Status = target;
        quote.UpdatedAt = clock.GetUtcNow();
        Change(ctx, CrmChanges.Quote, quote.Id, CrmChanges.Status, quote.ClientId, reason, new { status = before }, new { status = target.ToString() });
        Audit(ctx, "crm.quote.status", "crm.quote", quote.Id, new { quote.Number, Status = target.ToString() });
        var money = OneBase.Application.Procurement.ProcurementRules.Money(quote.Total);
        return target switch
        {
            CrmQuoteStatus.Sent => $"КП № {quote.Number} выставлено клиенту: {money} сум с НДС",
            CrmQuoteStatus.Accepted => $"Клиент согласовал КП № {quote.Number}: {money} сум с НДС"
                                       + (quote.ServiceTicketId is null ? ""
                                           : $", предоплата до выдачи запчастей — {OneBase.Application.Procurement.ProcurementRules.Money(ServiceTicketSync.PrepaymentOf(quote))} сум"),
            CrmQuoteStatus.Rejected => $"Клиент отказался от КП № {quote.Number}: {reason}",
            _ => $"КП № {quote.Number} возвращено в черновик: {reason}",
        };
    }

    private static void RequireIssued(CrmQuote quote)
    {
        if (quote.Status == CrmQuoteStatus.Draft)
        {
            throw new FieldConflictException("Сначала выставьте КП клиенту.");
        }
    }

    /// <summary>Отменить КП (причина обязательна). Удаления нет: отменённое остаётся в списке и в журнале. КП по сервисной заявке — и в её истории.</summary>
    public Task CancelQuoteAsync(CrmContext ctx, Guid id, CrmCancelInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var quote = await QuoteForEditAsync(ctx, id, ct);
        if (quote.Status == CrmQuoteStatus.Cancelled)
        {
            return true;
        }

        var reason = Reason(input.Reason, "отмены");
        var before = quote.Status.ToString();
        quote.Status = CrmQuoteStatus.Cancelled;
        quote.CancelledAt = clock.GetUtcNow();
        quote.CancelledById = ctx.UserId;
        quote.CancelReason = reason;
        Change(ctx, CrmChanges.Quote, quote.Id, CrmChanges.Cancel, quote.ClientId, reason, new { status = before }, null);
        Audit(ctx, "crm.quote.cancel", "crm.quote", quote.Id, new { quote.Number, reason });
        await AfterServiceQuoteAsync(quote, ctx.UserId, $"КП № {quote.Number} отменено: {reason}", false, ct);
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>Копия КП — новый черновик на сегодня (следующий номер, курсы — текущие ручные, если заданы), строки те же.</summary>
    public Task<Guid> CopyQuoteAsync(CrmContext ctx, Guid id, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var source = await db.CrmQuotes.AsNoTracking().Include(x => x.Client).Include(x => x.Lines).Include(x => x.Units).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new FieldNotFoundException("КП не найдено.");
        RequireEdit(ctx, source.Client!.ManagerId, "Клиента");
        // Оборудование и привязки строк — те же, кроме единиц, которых у клиента больше нет.
        var linked = source.Units.Select(u => u.EquipmentId).Concat(source.Lines.Where(l => l.EquipmentId != null).Select(l => l.EquipmentId!.Value)).Distinct().ToList();
        var own = (await db.CrmEquipment.AsNoTracking().Where(e => linked.Contains(e.Id) && e.ClientId == source.ClientId).Select(e => e.Id).ToListAsync(ct)).ToHashSet();
        Guid? Own(Guid? equipment) => equipment is { } e && own.Contains(e) ? e : null;
        var settings = await QuoteSettingsAsync(ctx, ct);
        var days = await db.CrmQuoteSettings.AsNoTracking().Where(s => s.Id == 1).Select(s => s.ValidDays).FirstOrDefaultAsync(ct);
        var date = Today;
        var input = new CrmQuoteInput(source.ClientId, Own(source.EquipmentId), null, date, CrmQuoteMath.ValidUntil(date, days), source.BuyerName, source.BuyerCity,
            source.EquipmentText, source.VatPercent, source.MarginPercent, source.DutyPercent, source.RoundTo, settings.EurRate ?? source.EurRate,
            settings.UsdRate ?? source.UsdRate, source.OrderOverhead, source.OverheadCurrency, source.PaymentTerms, source.DeliveryTime, source.DeliveryTerms,
            source.Notes, source.Lines.OrderBy(l => l.LineNo).Select(l => new CrmQuoteLineInput(l.ItemId, l.Source.ToString(), l.Article, l.Name, l.Quantity, l.Unit,
                l.UnitCost, l.CostCurrency, l.MarginPercent, l.PriceOverride, EquipmentId: Own(l.EquipmentId))).ToList(), null, source.Warranty, source.Remark,
            source.Units.OrderBy(u => u.SortOrder).Select(u => u.EquipmentId).Where(own.Contains).ToList(), source.SupplierInvoice);
        var quote = new CrmQuote
        {
            Number = "", BuyerName = source.BuyerName, ClientId = source.ClientId, ManagerId = source.Client.ManagerId ?? ctx.UserId, CreatedById = ctx.UserId,
            CopiedFromId = source.Id, DealId = source.DealId,
        };
        await ApplyQuoteAsync(quote, input, source.Client.Name, ct);
        db.CrmQuotes.Add(quote);
        Audit(ctx, "crm.quote.copy", "crm.quote", quote.Id, new { quote.Number, from = source.Number });
        await db.SaveChangesAsync(ct);
        return quote.Id;
    });

    private async Task<CrmQuote> QuoteForEditAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var quote = await db.CrmQuotes.Include(x => x.Client).Include(x => x.Lines).Include(x => x.Units).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new FieldNotFoundException("КП не найдено.");
        RequireEdit(ctx, quote.Client!.ManagerId, "Клиента");
        return quote;
    }

    /// <summary>
    /// Поля и строки из формы, расчёт цен и итогов. Номер — новый (пусто) или свой, уникальный в пределах даты. Тот, кто не видит
    /// себестоимость (seesCost = false), не меняет маржу, пошлину, округление и логистику КП, закупку и маржу сохранённых строк (берутся из
    /// строки по Id); позиции склада без закупки получают последнюю цену прихода; цена вручную — не ниже цены с маржой КП.
    /// </summary>
    private async Task ApplyQuoteAsync(CrmQuote quote, CrmQuoteInput input, string clientName, CancellationToken ct, bool seesCost = true)
    {
        var isNew = quote.Number == "";
        var date = input.Date ?? Today;
        if (date < new DateOnly(2000, 1, 1) || date > Today.AddDays(366))
        {
            throw new FieldValidationException("Дата КП — не раньше 2000 года и не дальше года вперёд.");
        }

        var number = Text(input.Number, 32, "Номер");
        if (number is null)
        {
            if (quote.Number == "" || quote.Date != date)
            {
                quote.Number = await NextQuoteNumberAsync(date, ct);
            }
        }
        else if (number != quote.Number || date != quote.Date)
        {
            if (await db.CrmQuotes.AnyAsync(q => q.Date == date && q.Number == number && q.Id != quote.Id, ct))
            {
                throw new FieldConflictException($"КП № {number} от этой даты уже есть.");
            }

            quote.Number = number;
        }

        quote.Date = date;
        quote.ValidUntil = input.ValidUntil ?? throw new FieldValidationException("Укажите, до какой даты действительно КП.");
        if (quote.ValidUntil < date)
        {
            throw new FieldValidationException("«Действительно до» — не раньше даты КП.");
        }

        await ApplyQuoteUnitsAsync(quote, input, isNew, ct);
        quote.BuyerName = Text(input.BuyerName, 300, "Покупатель") ?? clientName;
        quote.BuyerCity = Text(input.BuyerCity, 300, "Город");
        quote.EquipmentText = Text(input.EquipmentText, 500, "Оборудование");
        quote.VatPercent = Percent(input.VatPercent, CrmQuoteSettings.DefaultVat, 0, 50, "НДС");
        if (seesCost)
        {
            quote.MarginPercent = Percent(input.MarginPercent, CrmQuoteSettings.DefaultMargin, 0, CrmQuoteMath.MaxMargin, "Маржа");
            quote.DutyPercent = Percent(input.DutyPercent, CrmQuoteSettings.DefaultDuty, 0, 100, "Пошлина");
            quote.RoundTo = RoundStep(input.RoundTo ?? CrmQuoteSettings.DefaultRoundTo);
            quote.OrderOverhead = input.OrderOverhead is null or 0 ? 0
                : input.OrderOverhead > 0 ? Math.Round(input.OrderOverhead.Value, 2) : throw new FieldValidationException("Сертификат и логистика — не меньше нуля.");
            quote.OverheadCurrency = Currency(input.OverheadCurrency, "EUR", "Сертификат и логистика");
        }
        else if (isNew)
        {
            var defaults = await QuoteSettingsEntityAsync(ct);
            quote.MarginPercent = defaults.MarginPercent;
            quote.DutyPercent = defaults.DutyPercent;
            quote.RoundTo = defaults.RoundTo;
            quote.OrderOverhead = 0;
            quote.OverheadCurrency = "EUR";
        }

        quote.EurRate = Rate(input.EurRate, "Курс EUR");
        quote.UsdRate = Rate(input.UsdRate, "Курс USD");
        quote.PaymentTerms = Text(input.PaymentTerms, 500, "Условия оплаты");
        quote.DeliveryTime = Text(input.DeliveryTime, 500, "Срок поставки");
        quote.DeliveryTerms = Text(input.DeliveryTerms, 500, "Условия поставки");
        quote.Warranty = Text(input.Warranty, 500, "Гарантия");
        quote.Remark = Text(input.Remark, 2000, "Примечание");
        quote.Notes = Text(input.Notes, 2000, "Заметка");
        if (input.SupplierInvoice is not null)
        {
            quote.SupplierInvoice = Text(input.SupplierInvoice, 500, "Инвойс поставщика");
        }

        var lines = input.Lines ?? [];
        if (lines.Count == 0)
        {
            throw new FieldValidationException("Добавьте в КП хотя бы одну позицию.");
        }

        if (lines.Count > MaxQuoteLines)
        {
            throw new FieldValidationException($"В КП — не больше {MaxQuoteLines} позиций.");
        }

        var itemIds = lines.Where(l => l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await db.ProcurementItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var saved = quote.Lines.ToDictionary(l => l.Id);
        var stockCosts = seesCost ? new Dictionary<Guid, decimal?>() : await LastIncomingCostsAsync(itemIds, ct);
        var previous = new CrmQuoteLine?[lines.Count];
        var parsed = new List<CrmQuoteLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var what = $"Строка {i + 1}";
            var before = previous[i] = line.Id is { } lineId ? saved.GetValueOrDefault(lineId) : null;
            var item = line.ItemId is { } itemId ? items.GetValueOrDefault(itemId) ?? throw new FieldValidationException($"{what}: позиция склада не найдена.") : null;
            var source = Parse<CrmQuoteLineSource>(line.Source, $"{what}: откуда") ?? (item is null ? CrmQuoteLineSource.Order : CrmQuoteLineSource.Stock);
            var quantity = line.Quantity is > 0 ? Math.Round(line.Quantity.Value, 3) : throw new FieldValidationException($"{what}: количество должно быть больше нуля.");
            if (line.UnitCost is < 0)
            {
                throw new FieldValidationException($"{what}: закупка — не меньше нуля.");
            }

            // Не видит себестоимость: закупка и маржа сохранённой строки — прежние; новая позиция склада — последняя цена прихода, маржа — КП.
            var unitCost = line.UnitCost;
            var costCurrency = line.CostCurrency;
            var margin = line.MarginPercent;
            if (!seesCost)
            {
                margin = before?.MarginPercent;
                if (unitCost is null && before is not null && before.ItemId == item?.Id)
                {
                    (unitCost, costCurrency) = (before.UnitCost, before.CostCurrency);
                }
                else if (unitCost is null && source == CrmQuoteLineSource.Stock && item is not null)
                {
                    (unitCost, costCurrency) = (stockCosts.GetValueOrDefault(item.Id), "UZS");
                }
            }

            parsed.Add(new CrmQuoteLine
            {
                LineNo = i + 1,
                Source = source,
                ItemId = item?.Id,
                Article = Text(line.Article, 100, $"{what}: артикул") ?? item?.Sku,
                Name = Text(line.Name, 500, $"{what}: наименование") ?? item?.Name ?? throw new FieldValidationException($"{what}: укажите наименование."),
                Quantity = quantity,
                Unit = Text(line.Unit, 16, $"{what}: единица") ?? "шт.",
                UnitCost = unitCost is { } cost && cost > 0 ? Math.Round(cost, 4) : null,
                CostCurrency = Currency(costCurrency, source == CrmQuoteLineSource.Order ? "EUR" : "UZS", what),
                MarginPercent = margin is { } m ? Percent(m, m, CrmQuoteMath.MinLineMargin, CrmQuoteMath.MaxMargin, $"{what}: маржа") : null,
                PriceOverride = line.PriceOverride,
                EquipmentId = line.EquipmentId,
            });
        }

        var calc = CrmQuoteMath.Calculate(
            new QuoteCalcParams(quote.MarginPercent, quote.DutyPercent, quote.RoundTo, quote.VatPercent, quote.EurRate, quote.UsdRate, quote.OrderOverhead,
                quote.OverheadCurrency),
            parsed.Select(l => new QuoteCalcLine(l.Source, l.Quantity, l.UnitCost, l.CostCurrency, l.MarginPercent, l.PriceOverride)).ToList());
        for (var i = 0; i < parsed.Count; i++)
        {
            parsed[i].LandedCost = calc.Lines[i].LandedCost;
            parsed[i].Price = calc.Lines[i].Price;
            parsed[i].Amount = calc.Lines[i].Amount;
            parsed[i].PriceOverride = parsed[i].PriceOverride is null ? null : calc.Lines[i].Price;
            // Нижняя граница цены для того, кто не видит себестоимость: не ниже цены с маржой КП (проверяется новая или изменённая цена;
            // прежняя цена строки — в том числе старого КП, пришедшая «ценой вручную», — проходит как есть).
            if (!seesCost && parsed[i].PriceOverride is { } price && calc.Lines[i].LandedCost is { } landed
                && !(previous[i] is { } prev && (price == prev.PriceOverride || price == prev.Price)))
            {
                var floor = CrmQuoteMath.PriceAt(landed, quote.MarginPercent, quote.RoundTo);
                if (price < floor)
                {
                    throw new FieldValidationException(
                        $"Строка {i + 1}: цена — не ниже {OneBase.Application.Procurement.ProcurementRules.Money(floor)} сум (цена с маржой КП {Plain(quote.MarginPercent)} %).");
                }
            }
        }

        // Строки правятся на месте по номеру: без удаления и вставки той же строки в одной записи (уникальный номер строки в КП).
        var existing = quote.Lines.OrderBy(l => l.LineNo).ToList();
        for (var i = 0; i < parsed.Count; i++)
        {
            var target = i < existing.Count ? existing[i] : null;
            if (target is null)
            {
                quote.Lines.Add(parsed[i]);
                if (!isNew)
                {
                    // Новая строка сохранённого КП — явно «добавлена»: найденную по навигации строку с уже заданным Id EF считал бы
                    // существующей (UPDATE мимо — 409 «изменили одновременно»).
                    db.CrmQuoteLines.Add(parsed[i]);
                }

                continue;
            }

            var p = parsed[i];
            target.Source = p.Source;
            target.ItemId = p.ItemId;
            target.Article = p.Article;
            target.Name = p.Name;
            target.Quantity = p.Quantity;
            target.Unit = p.Unit;
            target.UnitCost = p.UnitCost;
            target.CostCurrency = p.CostCurrency;
            target.MarginPercent = p.MarginPercent;
            target.PriceOverride = p.PriceOverride;
            target.LandedCost = p.LandedCost;
            target.Price = p.Price;
            target.Amount = p.Amount;
            target.EquipmentId = p.EquipmentId;
        }

        foreach (var extra in existing.Skip(parsed.Count))
        {
            quote.Lines.Remove(extra);
            db.CrmQuoteLines.Remove(extra);
        }

        quote.Subtotal = calc.Subtotal;
        quote.VatAmount = calc.VatAmount;
        quote.Total = calc.Total;
        quote.CostTotal = calc.CostTotal;
    }

    private const int MaxQuoteUnits = 20;

    /// <summary>
    /// Оборудование КП: единицы из формы по порядку (прежняя форма — одна EquipmentId) и единицы, к которым привязаны строки. Новая единица —
    /// только этого клиента; уже привязанная к КП остаётся, даже если её потом перенесли к другому клиенту. EquipmentId КП — первая единица.
    /// </summary>
    private async Task ApplyQuoteUnitsAsync(CrmQuote quote, CrmQuoteInput input, bool isNew, CancellationToken ct)
    {
        var wanted = new List<Guid>();
        var asked = input.EquipmentIds ?? (input.EquipmentId is { } one ? [one] : []);
        foreach (var id in asked.Concat((input.Lines ?? []).Where(l => l.EquipmentId != null).Select(l => l.EquipmentId!.Value)))
        {
            if (!wanted.Contains(id))
            {
                wanted.Add(id);
            }
        }

        if (wanted.Count > MaxQuoteUnits)
        {
            throw new FieldValidationException($"В КП — не больше {MaxQuoteUnits} единиц оборудования.");
        }

        var current = isNew ? [] : await db.CrmQuoteUnits.Where(u => u.QuoteId == quote.Id).ToListAsync(ct);
        var fresh = wanted.Where(id => current.All(u => u.EquipmentId != id)).ToList();
        if (fresh.Count > 0 && await db.CrmEquipment.CountAsync(e => fresh.Contains(e.Id) && e.ClientId == quote.ClientId, ct) != fresh.Count)
        {
            throw new FieldValidationException("Оборудование — не этого клиента.");
        }

        foreach (var gone in current.Where(u => !wanted.Contains(u.EquipmentId)))
        {
            quote.Units.Remove(gone);
            db.CrmQuoteUnits.Remove(gone);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (current.FirstOrDefault(u => u.EquipmentId == wanted[i]) is { } unit)
            {
                unit.SortOrder = i;
            }
            else
            {
                quote.Units.Add(new CrmQuoteUnit { QuoteId = quote.Id, EquipmentId = wanted[i], SortOrder = i });
            }
        }

        quote.EquipmentId = wanted.Count > 0 ? wanted[0] : null;
    }

    /// <summary>Названия единиц оборудования КП и формы — для журнала «было/стало».</summary>
    private async Task<Dictionary<Guid, string>> EquipmentNamesAsync(CrmQuote quote, CrmQuoteInput input, CancellationToken ct)
    {
        var ids = quote.Units.Select(u => u.EquipmentId).Concat(quote.Lines.Where(l => l.EquipmentId != null).Select(l => l.EquipmentId!.Value))
            .Concat(input.EquipmentIds ?? []).Concat((input.Lines ?? []).Where(l => l.EquipmentId != null).Select(l => l.EquipmentId!.Value))
            .Append(input.EquipmentId ?? Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        return (await QuoteEquipmentAsync(db.CrmEquipment.Where(e => ids.Contains(e.Id)), ct)).ToDictionary(e => e.Id, e => e.Label ?? e.Text);
    }

    /// <summary>Последняя цена прихода товаров склада, сум за единицу учёта (как в окне продажи).</summary>
    private async Task<Dictionary<Guid, decimal?>> LastIncomingCostsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        if (itemIds.Count == 0)
        {
            return [];
        }

        var incoming = await db.ProcurementStockMovements.AsNoTracking().Where(m => itemIds.Contains(m.ItemId) && m.UnitCost != null && m.Quantity > 0)
            .OrderByDescending(m => m.CreatedAt).Take(2000).Select(m => new { m.ItemId, m.UnitCost }).ToListAsync(ct);
        return incoming.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.First().UnitCost);
    }

    private static decimal? Rate(decimal? value, string what) =>
        value is null or 0 ? null : value > 0 && value < 10_000_000 ? Math.Round(value.Value, 4) : throw new FieldValidationException($"{what} — больше нуля.");

    private static string Currency(string? value, string fallback, string what)
    {
        var currency = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToUpperInvariant();
        return CrmQuoteMath.Currencies.Contains(currency) ? currency : throw new FieldValidationException($"{what}: валюта — одна из: {string.Join(", ", CrmQuoteMath.Currencies)}.");
    }

    /// <summary>Снимок КП для журнала исправлений: оборудование КП и привязка строк — названиями единиц.</summary>
    private static object QuoteSnapshot(CrmQuote q, IReadOnlyDictionary<Guid, string>? names = null) => new
    {
        q.Number,
        q.Date,
        q.ValidUntil,
        Buyer = q.BuyerName,
        q.BuyerCity,
        Equipment = q.EquipmentText,
        Units = q.Units.OrderBy(u => u.SortOrder).Select(u => names?.GetValueOrDefault(u.EquipmentId) ?? u.EquipmentId.ToString()).ToList(),
        Margin = Plain(q.MarginPercent),
        Vat = Plain(q.VatPercent),
        Duty = Plain(q.DutyPercent),
        Eur = Plain(q.EurRate),
        Usd = Plain(q.UsdRate),
        Overhead = Plain(q.OrderOverhead),
        q.PaymentTerms,
        q.DeliveryTime,
        q.DeliveryTerms,
        q.Warranty,
        q.Remark,
        q.SupplierInvoice,
        Total = Plain(q.Total),
        Lines = q.Lines.OrderBy(l => l.LineNo).Select(l => new
        {
            l.Article, l.Name, Quantity = Plain(l.Quantity), l.Unit, Cost = Plain(l.UnitCost), l.CostCurrency, Margin = Plain(l.MarginPercent), Price = Plain(l.Price),
            Amount = Plain(l.Amount), For = l.EquipmentId is { } e ? names?.GetValueOrDefault(e) ?? e.ToString() : null,
        }).ToList(),
    };
}

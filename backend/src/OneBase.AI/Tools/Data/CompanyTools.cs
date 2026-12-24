using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.AI.Consultant;
using OneBase.AI.Knowledge;
using OneBase.AI.Security;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;

namespace OneBase.AI.Tools.Data;

/// <summary>
/// Инструменты разделов компании (CRM, ВЭД и партии, KPI менеджеров, сервис, товары, план финансов, вопросы и сводка): только чтение, теми же
/// методами CrmService, что страницы, с правами пользователя (руководитель видит всё, менеджер — что ему положено на странице).
/// </summary>
internal abstract class CompanyTool(IUserPermissions permissions) : DataTool
{
    protected async Task<(Guid UserId, IReadOnlySet<string> Granted)> UserAsync(ToolContext context, CancellationToken ct)
    {
        var userId = context.UserId ?? throw new ToolArgumentException("Данные отдаются только от имени пользователя.");
        var granted = await permissions.GetAsync(userId, ct);
        return granted.Count == 0 ? throw new ToolArgumentException("Пользователь отключён или не найден — данные недоступны.") : (userId, granted);
    }

    /// <summary>Ошибка проверки сервиса (неверный отбор) — понятной ошибкой для модели, а не сбоем инструмента.</summary>
    protected static async Task<T> Checked<T>(Func<Task<T>> run)
    {
        try
        {
            return await run();
        }
        catch (Exception ex) when (ex is FieldValidationException or FieldNotFoundException or FieldForbiddenException)
        {
            throw new ToolArgumentException(ex.Message);
        }
    }

    /// <summary>Месяц «YYYY-MM» (или любая дата месяца); без него — текущий.</summary>
    protected static DateOnly? Month(ToolArgs args)
    {
        if (args.Str("month") is not { } text)
        {
            return null;
        }

        return DateOnly.TryParseExact(text.Length == 7 ? text + "-01" : text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? new DateOnly(d.Year, d.Month, 1)
            : throw new ToolArgumentException("month — месяц в виде YYYY-MM, например 2026-11.");
    }

    protected static string Key(string text) => text.Trim().ToLowerInvariant().Replace('ё', 'е');
}

/// <summary>Воронка сделок: открытые по этапам, суммы по валютам и взвешенно, к закрытию в месяце, просроченные даты, крупнейшие сделки.</summary>
internal sealed class GetCrmPipelineTool(IAppDbContext db, CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    internal const int DefaultLimit = 20;

    public override string Name => "get_crm_pipeline";
    public override string Title => "CRM: воронка сделок";
    public override string Source => KnowledgeSources.CrmSales;
    public override string? RequiredPermission => Permissions.CrmUse;

    public override string Description =>
        "Воронка сделок CRM компании (оборудование и проекты): открытые сделки по этапам — число, суммы по валютам и с учётом вероятности; ожидаемые " +
        "к закрытию в этом месяце; сделки, у которых дата закрытия прошла; список сделок — клиент, этап, сумма и валюта, вероятность, менеджер, " +
        "ожидаемое закрытие, следующий шаг. Отбор по менеджеру, направлению, клиенту. Вопросы: «что в воронке», «какие сделки закроем в этом месяце», " +
        "«сделки Алишера». Выигранные и KPI за месяц — get_manager_kpi, долги клиентов — get_crm_debts.";

    public override JsonElement InputSchema { get; } = Schema(
        ("manager", new { type = "string", description = "Менеджер: часть имени. Без него — все сделки (менеджеру — тоже все: воронку видят все с CRM)." }),
        ("direction", new { type = "string", description = "Направление сделки: часть названия (Оборудование, Запчасти…)." }),
        ("client", new { type = "string", description = "Клиент: часть названия." }),
        ("limit", new { type = "integer", description = $"Сколько сделок в списке: по умолчанию {DefaultLimit}, до 100." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var limit = args.Int("limit", 1, 100) ?? DefaultLimit;
        await UserAsync(context, ct);
        var today = crm.Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var deals = (await db.CrmDeals.AsNoTracking().Select(d => new
            {
                d.Title, Client = d.Client!.Name, d.Stage, d.Probability, d.Amount, d.Currency, Manager = d.Manager!.FullName, Direction = d.Direction!.Name,
                d.ExpectedCloseDate, NextStep = db.CrmActivities.Where(a => a.DealId == d.Id && a.NextStep != null && a.NextStepDoneAt == null).OrderBy(a => a.NextStepDue)
                    .Select(a => new { a.NextStep, a.NextStepDue }).FirstOrDefault(),
            }).ToListAsync(ct))
            .Where(d => CrmStages.IsOpen(d.Stage)).ToList();
        if (args.Str("manager") is { } manager)
        {
            deals = deals.Where(d => d.Manager is not null && Key(d.Manager).Contains(Key(manager), StringComparison.Ordinal)).ToList();
        }

        if (args.Str("direction") is { } direction)
        {
            deals = deals.Where(d => d.Direction is not null && Key(d.Direction).Contains(Key(direction), StringComparison.Ordinal)).ToList();
        }

        if (args.Str("client") is { } client)
        {
            deals = deals.Where(d => Key(d.Client).Contains(Key(client), StringComparison.Ordinal)).ToList();
        }

        static object Sums<T>(IEnumerable<T> rows, Func<T, string> currency, Func<T, decimal> amount) =>
            rows.GroupBy(currency).Select(g => new { Currency = g.Key, Amount = Math.Round(g.Sum(amount), 0) }).ToList();
        var list = deals.OrderByDescending(d => d.Amount * d.Probability).ThenBy(d => d.ExpectedCloseDate).TakeTop(args, limit, "deals").ToList();
        return Data(new
        {
            Today = today,
            Open = deals.Count,
            Amount = Sums(deals, d => d.Currency, d => d.Amount),
            Weighted = Sums(deals, d => d.Currency, d => d.Amount * d.Probability / 100m),
            Stages = CrmStages.Open.Select(s => new { Stage = s.ToString(), Deals = deals.Count(d => d.Stage == s), Amount = Sums(deals.Where(d => d.Stage == s), d => d.Currency, d => d.Amount) }),
            CloseThisMonth = deals.Count(d => d.ExpectedCloseDate >= month && d.ExpectedCloseDate < month.AddMonths(1)),
            CloseDatePassed = deals.Count(d => d.ExpectedCloseDate < today),
            Deals = list.Select(d => new
            {
                d.Title, d.Client, Stage = d.Stage.ToString(), d.Probability, d.Amount, d.Currency, d.Manager, d.Direction, d.ExpectedCloseDate,
                CloseDatePassed = d.ExpectedCloseDate < today, NextStep = d.NextStep?.NextStep, NextStepDue = d.NextStep?.NextStepDue,
            }),
            Note = "Суммы — в валюте сделки, валюты не складываются. Weighted — сумма × вероятность. Этапы: Lead, Qualification, Proposal, Negotiation.",
        }, new DataSource("CRM · Сделки", null, "/crm/deals"));
    }
}

/// <summary>Долги клиентов по журналу продаж: всего, просрочено, авансы, по срокам, должники.</summary>
internal sealed class GetCrmDebtsTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    internal const int DefaultLimit = 20;

    public override string Name => "get_crm_debts";
    public override string Title => "CRM: долги клиентов";
    public override string Source => KnowledgeSources.CrmSales;
    public override string? RequiredPermission => Permissions.CrmUse;

    public override string Description =>
        "Дебиторка по журналу продаж CRM (расходники, запчасти, сырьё): долг всего, просрочено, авансы, разбивка по срокам просрочки (до 30, 31–60, " +
        "61–90, больше 90 дней), должники — долг, просрочено, самый старый неоплаченный срок, дней просрочки, отсрочка, продажи за 12 месяцев, последняя " +
        "оплата. Отбор по клиенту, менеджеру, только просроченные. Вопросы: «кто нам должен», «просроченная дебиторка», «долг клиента …». Долги по " +
        "бухгалтерии 1С — инструменты финансов.";

    public override JsonElement InputSchema { get; } = Schema(
        ("client", new { type = "string", description = "Клиент: часть названия или ИНН." }),
        ("mine", new { type = "boolean", description = "true — только клиенты текущего пользователя как менеджера." }),
        ("overdue_only", new { type = "boolean", description = "true — только с просрочкой." }),
        ("limit", new { type = "integer", description = $"Сколько должников: по умолчанию {DefaultLimit}, до 100." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var limit = args.Int("limit", 1, 100) ?? DefaultLimit;
        var (userId, granted) = await UserAsync(context, ct);
        var report = await Checked(() => crm.DebtsAsync(CrmService.Context(userId, granted),
            new CrmDebtSearch(args.Str("client"), Mine: args.Bool("mine") == true, OverdueOnly: args.Bool("overdue_only") == true), ct));
        var rows = report.Rows.Where(r => r.Debt > 0 || r.Overdue > 0).OrderByDescending(r => r.Overdue).ThenByDescending(r => r.Debt).TakeTop(args, limit, "debtors").ToList();
        return Data(new
        {
            report.Today,
            Debt = R(report.Debt),
            Overdue = R(report.Overdue),
            Advance = R(report.Advance),
            report.Aging,
            Debtors = report.Rows.Count(r => r.Debt > 0),
            Rows = rows.Select(r => new
            {
                Client = r.Client.Name, Manager = r.Manager?.Name, Debt = R(r.Debt), Overdue = R(r.Overdue), r.OldestDue, r.DaysOverdue, r.TermDays,
                Sales12m = R(r.Sales12m), r.LastReceipt,
            }),
            Note = "Суммы — сумы журнала продаж CRM; оплаты гасят продажи по порядку сроков.",
        }, new DataSource("CRM · Долги", null, "/crm/debts"));
    }
}

/// <summary>KPI менеджеров продаж за месяц и выполнение плана.</summary>
internal sealed class GetManagerKpiTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    public override string Name => "get_manager_kpi";
    public override string Title => "CRM: KPI менеджеров";
    public override string Source => KnowledgeSources.CrmSales;
    public override string? RequiredPermission => Permissions.CrmUse;

    public override string Description =>
        "KPI менеджеров продаж компании за месяц (страница «CRM → KPI»): новые, выигранные (число, суммы по валютам и в сумах) и проигранные сделки, " +
        "доля выигранных, открытые сделки и воронка с учётом вероятности; продажи журнала, поступления, долг и просрочка; записанные контакты и " +
        "просроченные шаги; план на месяц и выполнение в %. Руководителю — все менеджеры и итог, менеджеру — только он сам. Вопросы: «как идут " +
        "менеджеры», «кто выполнил план», «KPI за ноябрь».";

    public override JsonElement InputSchema { get; } = Schema(
        ("month", new { type = "string", description = "Месяц YYYY-MM, например 2026-11. Без него — текущий." }),
        ("manager", new { type = "string", description = "Менеджер: часть имени. Без него — все доступные." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var month = Month(args);
        var (userId, granted) = await UserAsync(context, ct);
        var kpi = await Checked(() => crm.ManagerKpiAsync(CrmService.Context(userId, granted), month, ct));
        var rows = kpi.Rows.AsEnumerable();
        if (args.Str("manager") is { } manager)
        {
            rows = rows.Where(r => r.Manager is not null && Key(r.Manager.Name).Contains(Key(manager), StringComparison.Ordinal));
        }

        return Data(new
        {
            kpi.Month,
            Managers = rows.Select(r => new
            {
                Manager = r.Manager?.Name ?? "Без менеджера", r.NewDeals, r.WonDeals, r.Won, WonSum = R(r.WonUzs), r.LostDeals, WinRatePct = r.WinRate, r.OpenDeals,
                PipelineSum = R(r.PipelineUzs), SalesSum = R(r.Sales), ReceiptsSum = R(r.Receipts), DebtSum = R(r.Debt), OverdueSum = R(r.Overdue), r.Activities,
                r.OverdueSteps, r.Target, WonPct = r.WonPercent, SalesPct = r.SalesPercent, ReceiptsPct = r.ReceiptsPercent, ActivitiesPct = r.ActivitiesPercent,
            }),
            Total = new { kpi.Total.NewDeals, kpi.Total.WonDeals, kpi.Total.Won, WonSum = R(kpi.Total.WonUzs), SalesSum = R(kpi.Total.Sales), ReceiptsSum = R(kpi.Total.Receipts) },
            kpi.MissingRates,
            Note = "…Sum — сумы. Выигранная сделка — в месяце выручки, иначе договора; суммы в сумах по курсу сделки или плана. Долг, открытые сделки и " +
                   "просроченные шаги — на сегодня. MissingRates — валюты без курса (сумма в сумах не посчитана).",
        }, new DataSource("CRM · KPI", kpi.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture), $"/crm/kpi?month={kpi.Month:yyyy-MM}"));
    }
}

/// <summary>ВЭД и партии: поставки (опаздывают, в пути, на таможне) и партии сырья (остаток, себестоимость, долги).</summary>
internal sealed class GetTradeTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    internal const int DefaultLimit = 20;

    public override string Name => "get_trade";
    public override string Title => "ВЭД и партии сырья";
    public override string Source => KnowledgeSources.CrmSales;
    public override string? RequiredPermission => Permissions.CrmUse;

    public override string Description =>
        "Импорт компании: поставки оборудования по сделкам (этап — заказано у завода, в пути, на таможне, растаможено, доставлено; следующая плановая " +
        "дата, опоздание в днях, инвойс, перевозчик, CMR, ГТД, затраты в сумах) и партии сырья (продукт, поставщик, цена за кг, в пути и на складе в кг, " +
        "продано, себестоимость кг, валовая прибыль, долг и просрочка покупателей). Вопросы: «где груз по сделке …», «какие поставки опаздывают», " +
        "«сколько сырья на складе», «кто должен за партию».";

    public override JsonElement InputSchema { get; } = Schema(
        ("part", new { type = "string", @enum = new[] { "all", "shipments", "lots" }, description = "Что отдать: all (по умолчанию) — поставки и партии, shipments — поставки, lots — партии." }),
        ("search", new { type = "string", description = "Поиск: сделка, клиент, инвойс, CMR, ГТД (поставки) или № партии, продукт, поставщик (партии)." }),
        ("late_only", new { type = "boolean", description = "true — только опаздывающие поставки." }),
        ("limit", new { type = "integer", description = $"Сколько строк каждого списка: по умолчанию {DefaultLimit}, до 100." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var limit = args.Int("limit", 1, 100) ?? DefaultLimit;
        var part = args.Str("part")?.ToLowerInvariant() ?? "all";
        if (part is not ("all" or "shipments" or "lots"))
        {
            throw new ToolArgumentException("part — all, shipments или lots.");
        }

        var (userId, granted) = await UserAsync(context, ct);
        var ctx = CrmService.Context(userId, granted);
        object? shipments = null, lots = null;
        if (part != "lots")
        {
            // Инвойс завода и затраты — только с правом «CRM: себестоимость, маржа и закупка», как в карточке поставки.
            var page = await Checked(() => crm.SearchShipmentsAsync(ctx, new ShipmentSearch(args.Str("search"), LateOnly: args.Bool("late_only") == true, PageSize: 200), ct,
                granted.Contains(Permissions.CrmCost)));
            shipments = new
            {
                page.Totals,
                Active = page.Total,
                Rows = page.Items.TakeTop(args, limit, "shipments").Select(s => new
                {
                    s.Title, Deal = s.Deal.Name, Client = s.Client.Name, s.Stage, s.Late, s.LateDays, s.NextDate, s.ShippedOn, s.ArrivedOn, s.ClearedOn,
                    s.DeliveredOn, s.InvoiceNumber, s.InvoiceAmount, s.InvoiceCurrency, s.Carrier, s.TrackingNumber, s.CustomsDeclaration,
                    CostsSum = R(s.CostsUzs), s.TransitDays,
                }),
            };
        }

        if (part != "shipments")
        {
            var page = await Checked(() => crm.SearchLotsAsync(ctx, new LotSearch(args.Str("search"), PageSize: 200), ct));
            lots = new
            {
                page.Totals,
                Rows = page.Items.TakeTop(args, limit, "lots").Select(l => new
                {
                    l.Number, l.Product, l.Supplier, l.Country, KgPrice = l.PricePerKg, l.Currency, l.Rate, l.ContractKg, l.InTransitKg, l.StockKg, l.SoldKg, l.AvailableKg,
                    CostPerKgSum = R(l.CostPerKg, 2), RevenueSum = R(l.Revenue), GrossSum = R(l.Gross), DebtSum = R(l.Debt), OverdueSum = R(l.Overdue), l.Closed,
                }),
            };
        }

        return Data(new
        {
            Shipments = shipments,
            Lots = lots,
            Note = "Поставки по умолчанию — в работе (без доставленных и отменённых). …Kg — кг, …Sum — сумы, KgPrice — цена кг в валюте партии (Currency), " +
                   "Rate — курс партии к суму. Totals — по всем поставкам и открытым партиям.",
        }, new DataSource("CRM · ВЭД", null, "/crm/shipments"), new DataSource("CRM · Партии сырья", null, "/crm/lots"));
    }
}

/// <summary>Сервисные заявки и плановое ТО.</summary>
internal sealed class GetServiceTicketsTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    internal const int DefaultLimit = 20;

    public override string Name => "get_service_tickets";
    public override string Title => "Сервис: заявки и ТО";
    public override string Source => KnowledgeSources.ServiceDesk;
    public override string? RequiredPermission => Permissions.ServiceUse;

    public override string Description =>
        "Сервис компании: заявки клиентов по оборудованию (пусконаладка, ТО, ремонт, гарантия) — открытые, срочные, просроченные, без инженера, " +
        "ждут запчасти; список с клиентом, оборудованием, видом, срочностью, инженером, сроком, часами и стоимостью; плановое ТО — просрочено и в " +
        "ближайшие 30 дней. Вопросы: «какие заявки висят», «что у инженера …», «кому пора делать ТО».";

    public override JsonElement InputSchema { get; } = Schema(
        ("status", new { type = "string", description = "open (по умолчанию) — открытые, closed — закрытые, all — все." }),
        ("overdue_only", new { type = "boolean", description = "true — только просроченные заявки." }),
        ("engineer", new { type = "string", description = "Инженер: часть имени." }),
        ("search", new { type = "string", description = "Поиск: № заявки, клиент, оборудование, текст." }),
        ("limit", new { type = "integer", description = $"Сколько заявок и строк ТО: по умолчанию {DefaultLimit}, до 100." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var limit = args.Int("limit", 1, 100) ?? DefaultLimit;
        var (userId, granted) = await UserAsync(context, ct);
        var page = await Checked(() => crm.SearchTicketsAsync(CrmService.ServiceContextOf(userId, granted),
            new ServiceSearch(args.Str("search"), args.Str("status") ?? "open", OverdueOnly: args.Bool("overdue_only") == true, PageSize: 200), ct));
        var items = page.Items.AsEnumerable();
        if (args.Str("engineer") is { } engineer)
        {
            items = items.Where(t => t.Engineer is not null && Key(t.Engineer.Name).Contains(Key(engineer), StringComparison.Ordinal));
        }

        var plan = await crm.ServicePlanAsync(new ServicePlanSearch(State: "due"), ct);
        return Data(new
        {
            page.Totals,
            Tickets = items.TakeTop(args, limit, "tickets").Select(t => new
            {
                t.Number, t.Title, Client = t.Client.Name, Equipment = t.Equipment?.Model, t.Equipment?.SerialNumber, t.Kind, t.Priority, t.Status, t.OpenedOn, t.DueDate, t.Overdue,
                Engineer = t.Engineer?.Name, t.Visits, t.Hours, TotalSum = R(t.Total),
            }),
            Maintenance = new
            {
                plan.Overdue,
                plan.Soon,
                Rows = plan.Rows.TakeTop(args, limit, "maintenance").Select(r => new
                {
                    Client = r.Client.Name, r.Model, r.Manufacturer, r.SerialNumber, r.NextService, r.DaysLeft, r.State, r.OpenTicketNumber,
                }),
            },
            Note = "Totals — по всем заявкам. Плановое ТО: overdue — срок прошёл, soon — в ближайшие 30 дней.",
        }, new DataSource("Сервис · Заявки", null, "/service"), new DataSource("Сервис · Плановое ТО", null, "/service/plan"));
    }
}

/// <summary>Товары по 1С: что заказать, ниже минимума, залежавшиеся.</summary>
internal sealed class GetGoodsStockTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    internal const int DefaultLimit = 30;

    public override string Name => "get_goods_stock";
    public override string Title => "Товары: остатки и заказ";
    public override string Source => KnowledgeSources.CrmGoods;
    public override string? RequiredPermission => Permissions.GoodsRead;

    public override string Description =>
        "Товары компании по 1С (страница «Товары»): остаток и сумма, продажи в месяц, на сколько месяцев хватит, когда закончится и когда заказать с " +
        "учётом срока поставки и минимума, ниже минимума, залежавшиеся (нет продаж и закупок 180 дней), поставщик и закупочная цена. Вопросы: «что пора " +
        "заказать», «каких запчастей мало», «что залежалось», «остаток клипс …».";

    public override JsonElement InputSchema { get; } = Schema(
        ("status", new { type = "string", @enum = new[] { "order", "soon", "belowmin", "stale", "ok", "none", "all" }, description = "order — пора заказать, soon — скоро, belowmin — ниже минимума, stale — залежались, ok, none — нет ни остатка, ни расхода, all (по умолчанию)." }),
        ("search", new { type = "string", description = "Поиск: название, код, артикул, группа." }),
        ("wear_only", new { type = "boolean", description = "true — только износные детали." }),
        ("limit", new { type = "integer", description = $"Сколько позиций: по умолчанию {DefaultLimit}, до 100." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var limit = args.Int("limit", 1, 100) ?? DefaultLimit;
        await UserAsync(context, ct);
        var page = await Checked(() => crm.SearchGoodsAsync(new GoodsSearch(args.Str("search"), Status: args.Str("status"), WearOnly: args.Bool("wear_only") == true,
            PageSize: Math.Max(limit, 5)), ct));
        return Data(new
        {
            page.Date,
            page.BalancesMonth,
            page.HasData,
            page.Totals,
            page.Total,
            Items = page.Items.Take(limit).Select(i => new
            {
                i.Name, i.Code, i.Article, i.Group, Direction = i.Direction?.Name, i.Qty, i.Unit, ValueSum = R(i.Value), PerMonth = R(i.PerMonth, 2),
                CoverMonths = R(i.CoverMonths, 1), i.MinQty, i.LeadTimeDays, i.RunOut, i.OrderBy, i.LastSale, i.Supplier, i.PurchasePrice, i.Currency, i.Status,
            }),
            Note = page.HasData ? "Остатки — по ОСВ 1С и проводкам после неё. Status: order — пора заказать, soon — скоро, stale — залежался, ok." : "Остатков 1С пока нет.",
        }, new DataSource("Товары", null, "/goods"));
    }
}

/// <summary>Платёжный календарь на недели вперёд и кредиты.</summary>
internal sealed class GetPaymentCalendarTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    public override string Name => "get_payment_calendar";
    public override string Title => "Финансы: платёжный календарь";
    public override string Source => KnowledgeSources.CompanyPlan;
    public override string? RequiredPermission => Permissions.FinanceRead;

    public override string Description =>
        "Платёжный календарь компании по неделям (страница «Финансы → Календарь»): деньги на счетах по 1С на начало, поступления (сроки оплат " +
        "продаж и сделок), выплаты (плановые платежи поставщикам, налоги, зарплата, аренда; кредиты) по статьям, остаток на конец каждой недели и " +
        "кассовый разрыв; просроченные поступления и выплаты; кредиты и займы — остаток долга, ближайший платёж, просрочка. Вопросы: «хватит ли денег " +
        "на месяц», «когда кассовый разрыв», «что платим на этой неделе», «сколько должны банку».";

    public override JsonElement InputSchema { get; } = Schema(
        ("weeks", new { type = "integer", description = "Сколько недель вперёд: по умолчанию 8, от 1 до 26." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var weeks = args.Int("weeks", 1, 26) ?? 8;
        await UserAsync(context, ct);
        var cal = await Checked(() => crm.CalendarAsync(null, weeks, ct));
        var loans = await crm.LoansAsync(ct);
        var gap = cal.Closing.Select((value, i) => (value, i)).Where(x => x.value < 0).Select(x => (DateOnly?)cal.WeekStarts[x.i]).FirstOrDefault();
        return Data(new
        {
            cal.From,
            OpeningSum = R(cal.Opening),
            cal.OpeningAsOf,
            Weeks = cal.WeekStarts.Select((w, i) => new { Week = w, InSum = R(cal.In[i]), OutSum = R(cal.Out[i]), ClosingSum = R(cal.Closing[i]) }),
            Rows = cal.Rows.Select(r => new { r.Flow, r.Category, TotalSum = R(r.Total) }),
            CashGapFrom = gap,
            OverdueInSum = R(cal.OverdueIn),
            OverdueOutSum = R(cal.OverdueOut),
            cal.MissingRates,
            Loans = new
            {
                loans.Remaining,
                loans.Next30Days,
                Items = loans.Items.Select(l => new { l.Kind, l.Lender, l.Currency, l.Remaining, l.NextDate, l.NextAmount, l.Overdue, l.EndDate }),
            },
            Note = "…Sum — сумы (валюта пересчитана по курсам плана). CashGapFrom — первая неделя, где остаток ниже нуля (null — разрыва нет). " +
                   "Кредиты — в своей валюте.",
        }, new DataSource("Финансы · Календарь", null, "/finance/calendar"), new DataSource("Финансы · Кредиты", null, "/finance/loans"));
    }
}

/// <summary>Вопросы руководства.</summary>
internal sealed class GetIssuesTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    internal const int DefaultLimit = 30;

    public override string Name => "get_issues";
    public override string Title => "Вопросы руководства";
    public override string Source => KnowledgeSources.ManageIssues;
    public override string? RequiredPermission => Permissions.IssuesUse;

    public override string Description =>
        "Трекер вопросов руководства («Управление → Вопросы»): что решить, срочность (Urgent — срочно, Important — важно, Later — можно позже), " +
        "сфера, ответственный, срок и просрочка, состояние (Open, InProgress, Decided, Dropped), решение, последняя заметка хода. Итоги: открытые, " +
        "срочные, просроченные, мои, решено в этом месяце. Вопросы: «какие вопросы горят», «что на Сардоре», «что решили по …».";

    public override JsonElement InputSchema { get; } = Schema(
        ("status", new { type = "string", description = "active (по умолчанию) — открытые и в работе; decided, dropped, closed, all." }),
        ("urgency", new { type = "string", description = "urgent, important или later." }),
        ("area", new { type = "string", description = "Сфера: Продажи, Сервис, Финансы…" }),
        ("owner", new { type = "string", description = "Ответственный: часть имени." }),
        ("overdue_only", new { type = "boolean", description = "true — только просроченные." }),
        ("search", new { type = "string", description = "Поиск: № вопроса, текст, решение." }),
        ("limit", new { type = "integer", description = $"Сколько вопросов: по умолчанию {DefaultLimit}, до 100." }));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var limit = args.Int("limit", 1, 100) ?? DefaultLimit;
        var (userId, granted) = await UserAsync(context, ct);
        var page = await Checked(() => crm.SearchIssuesAsync(CrmService.IssueContextOf(userId, granted),
            new IssueSearch(args.Str("search"), args.Str("status"), args.Str("urgency"), args.Str("area"), OverdueOnly: args.Bool("overdue_only") == true, PageSize: 500), ct));
        var items = page.Items.AsEnumerable();
        if (args.Str("owner") is { } owner)
        {
            items = items.Where(i => i.Owner is not null && Key(i.Owner.Name).Contains(Key(owner), StringComparison.Ordinal));
        }

        return Data(new
        {
            page.Totals,
            Issues = items.TakeTop(args, limit, "issues").Select(i => new
            {
                i.Number, i.Title, i.Details, i.Urgency, i.Status, i.Area, Owner = i.Owner?.Name, i.DueDate, i.Overdue, i.OverdueDays, i.Decision, i.ClosedOn,
                Author = i.Author?.Name, i.LastNote,
            }),
        }, new DataSource("Управление · Вопросы", null, "/manage"));
    }
}

/// <summary>Сводка по всем доступным разделам — то же, что утренняя сводка.</summary>
internal sealed class GetManagementSummaryTool(CrmService crm, IUserPermissions permissions) : CompanyTool(permissions)
{
    public override string Name => "get_management_summary";
    public override string Title => "Сводка руководителю";
    public override string Source => KnowledgeSources.ManageIssues;
    public override string? RequiredPermission => Permissions.IssuesUse;

    public override string Description =>
        "Сводка на сегодня по всем разделам, доступным пользователю (то же, что утренняя сводка в Telegram и «Управление → Сводка»): CRM — сделки, " +
        "просроченные шаги, долги, платежи по сделкам; ВЭД и партии; сервис; товары; финансы — деньги, календарь на 4 недели, кредиты; вопросы. " +
        "Строки с Bad = true — проблемы. Вопросы: «как дела в компании», «что горит сегодня», «сводка на утро». Подробности — инструменты разделов.";

    public override JsonElement InputSchema { get; } = Schema();

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var (userId, granted) = await UserAsync(context, ct);
        var summary = await crm.ManagementSummaryAsync(userId, granted, ct);
        return Data(new
        {
            summary.Date,
            Sections = summary.Sections.Select(s => new { s.Title, Items = s.Items.Select(i => new { i.Label, i.Value, i.Bad }) }),
        }, new DataSource("Управление · Сводка", null, "/manage/summary"));
    }
}

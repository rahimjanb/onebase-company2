using OneBase.Application.Sales;
using OneBase.Application.Sales.Metrics;
using OneBase.Domain.Sales;
using OneBase.Infrastructure.Linko;

namespace OneBase.Sales.Tests;

/// <summary>Правила вторички из «Как считается вторичка из Linko API» — на маленьких наборах с известным ответом.</summary>
public class SecondarySalesTests
{
    private static readonly SalesOptions Options = new(); // delivered и given, дата приёмки, без «Завода» и «К К Мерч»
    private static readonly DateOnly Sep1 = new(2026, 9, 1);
    private static readonly DateOnly Sep28 = new(2026, 9, 28);

    private static DateOnly D(string s) => DateOnly.Parse(s);

    private static RawOrderLine Order(long id, string status = "delivered", string created = "2026-09-10", string? accepted = "2026-09-11",
        string? delivery = null, string? branch = "Самарканд", decimal kg = 10, long market = 100, long agent = 1) =>
        new(id, status, D(created), delivery is null ? null : D(delivery), accepted is null ? null : D(accepted), 1, branch, agent, market, 500, 4, kg, kg * 1000);

    private static RawReturnLine Return(long id, decimal kg, string created = "2026-09-12", string status = "delivered", string? branch = "Самарканд") =>
        new(id, status, D(created), 1, branch, 1, 100, 500, 4, kg, kg * 1000);

    private static SecondarySalesResult Build(IEnumerable<RawOrderLine> orders, IEnumerable<RawReturnLine>? returns = null,
        IEnumerable<RawReturnHeader>? headers = null, DateOnly? from = null, DateOnly? to = null, int missing = 0) =>
        SecondarySales.Build(orders, returns ?? [], headers ?? [], from ?? Sep1, to ?? Sep28, Options, missing);

    [Fact]
    public void Order_created_in_previous_month_but_accepted_in_reporting_month_counts_in_reporting_month()
    {
        var order = Order(1, created: "2026-08-31", accepted: "2026-09-01");

        Assert.Single(Build([order]).Lines);
        Assert.Empty(Build([order], from: D("2026-08-01"), to: D("2026-08-31")).Lines);
    }

    [Fact]
    public void Planned_delivery_date_is_ignored_the_acceptance_date_decides()
    {
        // План доставки — воскресенье 06.09, а товар принят в понедельник 07.09.
        var line = Assert.Single(Build([Order(1, created: "2026-09-05", delivery: "2026-09-06", accepted: "2026-09-07")]).Lines);

        Assert.Equal(D("2026-09-07"), line.Date);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("not_delivered")]
    [InlineData("requested")]
    [InlineData("new")]
    public void Only_delivered_and_given_orders_are_sales(string status) =>
        Assert.Empty(Build([Order(1, status: status)]).Lines);

    [Fact]
    public void Given_order_with_acceptance_is_a_sale()
    {
        // «Отдан» — магазин товар принял, а статус в Linko не переставили: продажа по дате приёмки, как и «доставлен».
        var result = Build([Order(1, status: "given", accepted: "2026-09-29", kg: 7), Order(2, kg: 3)], to: D("2026-09-30"));

        Assert.Equal(10m, result.Lines.Sum(l => l.Kg));
        Assert.Equal(D("2026-09-29"), result.Lines.Single(l => l.OrderId == 1).Date);
        Assert.Single(SecondarySales.VisitOrders([Order(1, status: "given")], Sep1, Sep28, Options));
    }

    /// <summary>
    /// Идущий месяц (как «Полевой контроль»): «отдан» — у курьера, в факт не входит, а считается в качестве данных; в закрытом месяце — продажа.
    /// Приёмка позже загрузки заказов Linko — плановая (accepted_time заранее): ещё не продажа, считается в «принятых позже».
    /// </summary>
    [Fact]
    public void Open_month_leaves_out_given_orders_and_planned_acceptance()
    {
        RawOrderLine At(RawOrderLine o, int hour) => o with { AcceptedAt = o.AcceptedDate!.Value.ToDateTime(new TimeOnly(hour, 0)) };
        var orders = new[]
        {
            At(Order(1, kg: 10), 9),
            At(Order(2, status: "given", kg: 7), 10),
            At(Order(3, status: "given", kg: 5, branch: "Завод"), 10), // экспорт и опт — не вторичка, в «у курьера» не считается
            At(Order(4, kg: 4), 20), // приёмка 20:00, а копия Linko загружена в 18:00 — плановая
        };
        var loadedAt = new DateTime(2026, 9, 11, 18, 0, 0);

        var open = SecondarySales.Build(orders, [], [], Sep1, Sep28, Options, openMonth: true, acceptedNotAfter: loadedAt);
        Assert.Equal(10m, open.Lines.Sum(l => l.Kg));
        Assert.Equal((1, 7m, 1), (open.Quality.InTransit, open.Quality.InTransitKg, open.Quality.AcceptedInFuture));
        Assert.Empty(open.Excluded);

        var closed = SecondarySales.Build(orders, [], [], Sep1, Sep28, Options);
        Assert.Equal(21m, closed.Lines.Sum(l => l.Kg));
        Assert.Equal(5m, closed.Excluded.Sum(l => l.Kg));
        Assert.Equal((0, 0m), (closed.Quality.InTransit, closed.Quality.InTransitKg));
        Assert.Contains("given", Options.InTransitStatuses);
    }

    [Fact]
    public void Export_and_sales_base_keep_delivered_only()
    {
        Assert.Equal(["delivered"], Options.ExportSoldStatuses);
        Assert.Equal(["delivered"], Options.FieldSoldStatuses);
        Assert.Contains("given", Options.SoldStatuses);
    }

    [Theory]
    [InlineData("К К Мерч")]
    [InlineData(" к к мерч ")]
    public void Ignored_branch_is_dropped_from_the_secondary_completely(string branch)
    {
        var headers = new[] { new RawReturnHeader(9, "delivered", D("2026-09-12"), branch, HeaderKg: 4, Lines: 0, LinesKg: 0) };

        var result = Build([Order(1, status: "given", branch: branch, kg: 261), Order(2, kg: 10)], [Return(9, 3, branch: branch)], headers);

        Assert.Equal(10m, result.Lines.Sum(l => l.Kg)); // не вторичка…
        Assert.Empty(result.Excluded); // …и не «Экспорт и опт», как «Завод»
        Assert.Equal(0, result.Quality.ReturnsWithoutLines);
        Assert.Empty(SecondarySales.VisitOrders([Order(3, branch: branch)], Sep1, Sep28, Options));
    }

    [Theory]
    [InlineData("2026-10-05T18:59:00Z", "2026-10-05", "2026-10-04")] // 23:59 по Ташкенту 5 октября — сегодня 5-е, полный день ещё 4-е
    [InlineData("2026-10-05T19:00:00Z", "2026-10-06", "2026-10-05")] // 00:00 по Ташкенту 6 октября — 5-е уже полный день
    [InlineData("2026-11-01T03:00:00Z", "2026-11-01", "2026-10-31")]
    public void Report_day_is_today_in_Tashkent_or_the_last_full_day(string utcNow, string today, string lastFull)
    {
        var now = DateTimeOffset.Parse(utcNow);
        Assert.Equal(D(today), SecondarySales.ReportCutoff(now)); // Sales:IncludeToday — по умолчанию
        Assert.Equal(D(lastFull), SecondarySales.ReportCutoff(now, includeToday: false)); // как «Полевой контроль»
        Assert.Equal(D(lastFull), SecondarySales.LastFullDay(now)); // база скорости склада
    }

    [Theory]
    [InlineData("2026-10-31T10:00:00Z", "2026-09-30")] // последний день октября: октябрь ещё идёт
    [InlineData("2026-10-31T19:00:00Z", "2026-10-31")] // 00:00 1 ноября по Ташкенту — октябрь закрыт
    public void Closed_months_end_before_the_current_calendar_month(string utcNow, string expected) =>
        Assert.Equal(D(expected), SecondarySales.ClosedThrough(DateTimeOffset.Parse(utcNow)));

    [Theory]
    [InlineData("2026-10-05", "2026-10-01", "2026-10-05")] // идущий месяц — по отчётный день
    [InlineData("2026-10-05", "2026-09-01", "2026-09-30")] // закрытый месяц — целиком
    [InlineData("2026-10-05", "2026-11-01", "2026-10-31")] // данных за месяц ещё нет
    [InlineData(null, "2026-10-01", "2026-09-30")]
    public void Data_through_is_the_report_day_cut_to_the_month(string? lastData, string monthStart, string expected) =>
        Assert.Equal(D(expected), SecondarySales.DataThrough(D(monthStart), lastData is null ? null : D(lastData)));

    [Theory]
    [InlineData("2026-10-01", "2026-10-05", "2026-10-06", "2026-10-31")] // идущий месяц — после отчётного дня и до конца месяца
    [InlineData("2026-11-01", "2026-10-31", "2026-11-01", "2026-11-30")] // данных за месяц ещё нет — весь месяц
    public void Acceptance_after_the_report_day_is_counted_inside_the_month_only(string monthStart, string dataThrough, string from, string to) =>
        Assert.Equal((D(from), D(to)), SecondarySales.AcceptedAfterReport(D(monthStart), D(dataThrough)));

    [Fact]
    public void Closed_month_has_no_acceptance_after_the_report_day() =>
        Assert.Null(SecondarySales.AcceptedAfterReport(Sep1, D("2026-09-30"))); // «приняты сегодня / в будущем» на закрытом месяце не показываются

    [Theory]
    [InlineData("Завод", false)]
    [InlineData("ЗАВОД", false)]
    [InlineData("К К Мерч", false)]
    [InlineData("к к мерч", false)]
    [InlineData("Самарканд", true)]
    [InlineData(null, true)]
    public void Secondary_queries_skip_factory_and_ignored_branches(string? branch, bool secondary)
    {
        // Тот же отбор по филиалу, что у заказов без даты приёмки и «приняты сегодня / в будущем» в SQL.
        var inSecondary = SalesDataLoader.SecondaryBranch(Options.NotSecondaryBranchesLower()).Compile();

        Assert.Equal(secondary, inSecondary(new LinkoOrder { Status = "delivered", BranchName = branch }));
    }

    [Fact]
    public void Order_without_acceptance_time_is_not_a_sale_and_is_reported()
    {
        var result = Build([Order(1, accepted: null)], missing: 1);

        Assert.Empty(result.Lines);
        Assert.Equal(1, result.Quality.DeliveredWithoutAcceptance);
    }

    [Fact]
    public void Orders_accepted_after_the_report_day_are_cut()
    {
        var result = Build([Order(1, accepted: "2026-09-28"), Order(2, accepted: "2026-09-29")], to: Sep28);

        Assert.Equal(1, Assert.Single(result.Lines).OrderId);
    }

    [Theory]
    [InlineData("Завод")]
    [InlineData(" завод ")]
    public void Factory_branch_is_not_secondary_sales_and_is_kept_separately(string branch)
    {
        var result = Build([Order(1, branch: branch, kg: 5000), Order(2, kg: 10)], [Return(9, 3, branch: branch)]);

        Assert.Equal(10m, result.Lines.Sum(l => l.Kg));
        Assert.Equal(4997m, result.Excluded.Sum(l => l.Kg));
    }

    [Fact]
    public void Return_weight_comes_from_lines_even_when_the_header_weight_is_zero()
    {
        var headers = new[]
        {
            new RawReturnHeader(9, "delivered", D("2026-09-12"), "Жиззах", HeaderKg: 0, Lines: 2, LinesKg: 3.5m),
            new RawReturnHeader(10, "delivered", D("2026-09-13"), "Бухоро", HeaderKg: 4, Lines: 0, LinesKg: 0), // строк нет
        };

        var result = Build([Order(1, kg: 20)], [Return(9, 1.5m), Return(9, 2m)], headers);

        Assert.Equal(20m - 3.5m, result.Lines.Sum(l => l.Kg));
        Assert.Equal(-3500m, result.Lines.Where(l => l.OrderId == null).Sum(l => l.Revenue));
        Assert.Equal((1, 3.5m), (result.Quality.ZeroHeaderReturns, result.Quality.ZeroHeaderReturnsKg));
        Assert.Equal((1, 4m), (result.Quality.ReturnsWithoutLines, result.Quality.ReturnsWithoutLinesHeaderKg));
    }

    [Fact]
    public void Only_delivered_returns_of_the_period_are_subtracted()
    {
        var result = Build([Order(1, kg: 20)], [Return(9, 2, status: "not_delivered"), Return(10, 3, created: "2026-08-31"), Return(11, 1)]);

        Assert.Equal(19m, result.Lines.Sum(l => l.Kg));
    }

    [Fact]
    public void Outlet_that_returned_the_whole_purchase_is_not_in_akb()
    {
        var result = Build([Order(1, kg: 5, market: 100)], [Return(9, 5)]); // вернули всё, что купили

        Assert.Equal(0m, result.Lines.Sum(l => l.Kg));
        Assert.Equal(0, SalesMath.Akb(result.Lines));
    }

    [Fact]
    public void Revenue_in_another_currency_is_not_added_to_the_base_currency()
    {
        var usd = Order(7, branch: "Завод", kg: 100) with { Revenue = 21_231, Currency = "USD" };
        var sum = Order(8, branch: "Завод", kg: 50) with { Currency = "SUM" };

        var result = Build([usd, sum, Order(9, kg: 10)]);

        Assert.Equal(150m, result.Excluded.Sum(l => l.Kg)); // вес заказа в долларах учитывается
        Assert.Equal(50_000m, result.Excluded.Sum(l => l.Revenue)); // а доллары с сумами не складываются
        var dollars = Assert.Single(result.ExcludedOtherCurrency!);
        Assert.Equal(("USD", 21_231m, 1), (dollars.Currency, dollars.Amount, dollars.Orders));
        Assert.Empty(result.OtherCurrency!);
    }

    [Fact]
    public void Visit_orders_are_dated_by_creation_while_the_sale_is_dated_by_acceptance()
    {
        var order = Order(1, created: "2026-09-10", accepted: "2026-09-11");

        Assert.Equal(D("2026-09-11"), Assert.Single(Build([order]).Lines).Date);
        Assert.Equal(D("2026-09-10"), Assert.Single(SecondarySales.VisitOrders([order], Sep1, Sep28, Options)).Date);
        Assert.Empty(SecondarySales.VisitOrders([Order(2, branch: "Завод"), Order(3, status: "cancelled")], Sep1, Sep28, Options));
    }

    // ---------- Пагинация ----------

    private static Func<int, int, Task<IReadOnlyList<int>>> Server(int rows, int cap = 1000) =>
        (offset, limit) => Task.FromResult<IReadOnlyList<int>>(Enumerable.Range(offset, Math.Max(0, Math.Min(Math.Min(limit, cap), rows - offset))).ToList());

    private static async Task<List<int>> ReadAll(Func<int, int, Task<IReadOnlyList<int>>> server, int limit, int parallel = 4)
    {
        var got = new List<int>();
        var total = await LinkoPaging.ReadAllAsync(server, limit, parallel, page => { got.AddRange(page); return Task.CompletedTask; });
        Assert.Equal(got.Count, total);
        return got;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(1000)]
    [InlineData(2000)]
    [InlineData(4001)]
    [InlineData(9999)]
    public async Task Paging_reads_every_row_once_in_order(int rows)
    {
        var got = await ReadAll(Server(rows), limit: 1000);

        Assert.Equal(Enumerable.Range(0, rows), got);
    }

    [Theory]
    [InlineData(2302)]
    [InlineData(500)]
    [InlineData(501)]
    public async Task Paging_adapts_when_the_server_returns_less_than_the_requested_limit(int rows)
    {
        // Сервер отдаёт по 500 при limit=1000: без подстройки строки 500–999 каждой тысячи пропали бы.
        var got = await ReadAll(Server(rows, cap: 500), limit: 1000);

        Assert.Equal(Enumerable.Range(0, rows), got);
    }
}

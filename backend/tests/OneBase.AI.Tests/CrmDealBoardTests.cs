using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Подписи итогов этапа без базы: вероятность одна, разная или сделок нет.</summary>
public class CrmDealBoardRulesTests
{
    [Fact]
    public void Stage_probability_label_is_single_range_or_empty()
    {
        CrmDealStageTotal Total(int? min, int? max) => new("Qualification", min is null ? 0 : 2, [], [], min, max);
        Assert.Equal("40%", CrmDealsExport.ProbabilityLabel(Total(40, 40)));
        Assert.Equal("10–15%", CrmDealsExport.ProbabilityLabel(Total(10, 15)));
        Assert.Null(CrmDealsExport.ProbabilityLabel(Total(null, null)));
    }
}

/// <summary>
/// «CRM → Сделки» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): итоги этапов по всем сделкам с отборами страницы
/// (валюты не складываются, нулевые суммы не показываются, разброс вероятности), колонка доски «board:Этап» с окном 90 дней для закрытых,
/// постраничная подгрузка колонки без повторов.
/// </summary>
public class CrmDealBoardTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record People(User Head, User Anna, User Boris);

    private async Task<People> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        User Person(string login, string name) => new() { Login = $"{login}-{s}", FullName = $"{name} {s}" };
        var people = new People(Person("board-head", "Руководитель Продаж"), Person("board-anna", "Анна Менеджер"), Person("board-boris", "Борис Менеджер"));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        db.Users.AddRange(people.Head, people.Anna, people.Boris);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(Head(people), default);
        return people;
    }

    private static CrmContext Head(People p) => new(p.Head.Id, true);

    private static CrmContext Anna(People p) => new(p.Anna.Id, false);

    private static CrmClientInput Client(string name) => new(name, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    private static CrmDealInput Deal(Guid client, string title, decimal amount, string stage, string currency = "EUR", Guid? manager = null, int? probability = null) =>
        new(client, title, null, null, stage, probability, amount, currency, null, null, manager, null, null, null, null, null, null, null, null, null, null);

    [PostgresFact]
    public async Task Stage_totals_count_every_deal_of_the_stage_by_currency_without_zero_amounts()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Head(p), Client($"Колбасный цех {s}"), default);

        await crm.CreateDealAsync(Head(p), Deal(client, "Без суммы", 0, "Lead", manager: p.Anna.Id), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "Филе", 1_700_000_000, "Lead", "UZS"), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "Оборудование", 0, "Qualification", probability: 10), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "Оборудование 2", 0, "Qualification", probability: 15), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "RVF 760", 110_000, "Negotiation", manager: p.Anna.Id), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "TFS 300", 180_000, "Negotiation"), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "Запущена", 50_000, "Completed"), default);
        var old = await crm.CreateDealAsync(Head(p), Deal(client, "Давно завершена", 70_000, "Completed"), default);
        await db.CrmDeals.Where(d => d.Id == old).ExecuteUpdateAsync(u => u.SetProperty(d => d.ClosedOn, new DateOnly(2026, 5, 1)), default);

        var stages = await crm.DealStagesAsync(Head(p), new CrmDealSearch(ClientId: client), default);
        Assert.Equal(CrmStages.Order.Select(x => x.ToString()), stages.Select(x => x.Stage));
        var at = stages.ToDictionary(x => x.Stage);

        // Лид: две сделки, нулевая сумма в EUR не показывается — только UZS; вероятность этапа по умолчанию.
        Assert.Equal(2, at["Lead"].Deals);
        Assert.Equal([new CrmMoney("UZS", 1_700_000_000)], at["Lead"].Amount);
        Assert.Equal((10, 10), (at["Lead"].MinProbability, at["Lead"].MaxProbability));

        // Квалификация: сделки есть, сумм нет; вероятность сделок разная — разброс.
        Assert.Equal(2, at["Qualification"].Deals);
        Assert.Empty(at["Qualification"].Amount);
        Assert.Equal("10–15%", CrmDealsExport.ProbabilityLabel(at["Qualification"]));

        // Переговоры: сумма и сумма с учётом вероятности (60 %).
        Assert.Equal([new CrmMoney("EUR", 290_000)], at["Negotiation"].Amount);
        Assert.Equal([new CrmMoney("EUR", 174_000)], at["Negotiation"].Weighted);

        // Пустой этап — ноль и без вероятности; завершённые — только закрытые за 90 дней (как на доске).
        Assert.Equal((0, (int?)null), (at["Proposal"].Deals, at["Proposal"].MinProbability));
        Assert.Equal(1, at["Completed"].Deals);
        Assert.Equal(2, (await crm.DealStagesAsync(Head(p), new CrmDealSearch(Stage: "all", ClientId: client), default)).Single(x => x.Stage == "Completed").Deals);

        // Отборы страницы действуют и на итоги: «Только мои» у Анны — её две сделки.
        var mine = await crm.DealStagesAsync(Anna(p), new CrmDealSearch(ClientId: client, Mine: true), default);
        Assert.Equal(2, mine.Sum(x => x.Deals));
        Assert.Equal(1, (await crm.DealStagesAsync(Head(p), new CrmDealSearch(Search: "rvf 760", ClientId: client), default)).Sum(x => x.Deals));
    }

    [PostgresFact]
    public async Task Board_column_pages_one_stage_with_the_closed_window_and_stable_order()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Head(p), Client($"Птицефабрика {s}"), default);
        for (var i = 0; i < 7; i++)
        {
            await crm.CreateDealAsync(Head(p), Deal(client, $"Без суммы {i}", 0, "Lead"), default);
        }

        await crm.CreateDealAsync(Head(p), Deal(client, "Переговоры", 10, "Negotiation"), default);
        var lost = await crm.CreateDealAsync(Head(p), Deal(client, "Проиграна давно", 10, "Qualification"), default);
        var reason = (await crm.FormAsync(Head(p), default)).Dictionary.First(d => d.Kind == "lossReason").Id;
        await crm.MoveDealAsync(Head(p), lost, new CrmStageInput("Lost", reason), default);
        await db.CrmDeals.Where(d => d.Id == lost).ExecuteUpdateAsync(u => u.SetProperty(d => d.ClosedOn, new DateOnly(2026, 1, 15)), default);

        // Колонка «Лид» по сумме: у всех сумма 0 — порядок всё равно однозначный, две страницы без повторов и пропусков.
        var first = await crm.SearchDealsAsync(Head(p), new CrmDealSearch(Stage: "board:Lead", ClientId: client, Sort: "amount", Desc: true, PageSize: 5), default);
        var second = await crm.SearchDealsAsync(Head(p), new CrmDealSearch(Stage: "board:Lead", ClientId: client, Sort: "amount", Desc: true, Page: 2, PageSize: 5), default);
        Assert.Equal(7, first.Total);
        Assert.Equal(7, first.Items.Concat(second.Items).Select(d => d.Id).Distinct().Count());
        Assert.All(first.Items.Concat(second.Items), d => Assert.Equal("Lead", d.Stage));

        // Проигранная давно — не на доске, но в «всех».
        Assert.Equal(0, (await crm.SearchDealsAsync(Head(p), new CrmDealSearch(Stage: "board:Lost", ClientId: client), default)).Total);
        Assert.Equal(1, (await crm.SearchDealsAsync(Head(p), new CrmDealSearch(Stage: "Lost", ClientId: client), default)).Total);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SearchDealsAsync(Head(p), new CrmDealSearch(Stage: "board:Неизвестно"), default));
    }

    [PostgresFact]
    public async Task Deals_workbook_has_the_filtered_deals_and_stage_totals()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Head(p), Client($"Молокозавод {s}"), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "Сепаратор", 48_936, "Contract"), default);
        await crm.CreateDealAsync(Head(p), Deal(client, "Без суммы", 0, "Lead"), default);

        var report = await crm.DealsWorkbookAsync(Head(p), new CrmDealSearch(Stage: "board", ClientId: client), default);
        Assert.Equal(["Сделки", "По этапам"], report.Sheets.Select(x => x.Name));
        var rows = report.Sheets[0].Rows;
        Assert.Equal(2, rows.Count);
        // Сумма не указана — пустая ячейка, а не 0.
        var empty = rows.Single(r => r[0].GetString() == "Без суммы");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, empty[4].ValueKind);
        Assert.Equal(CrmStages.Order.Length, report.Sheets[1].Rows.Count);
    }
}

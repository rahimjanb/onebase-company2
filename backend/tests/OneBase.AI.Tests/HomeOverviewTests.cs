using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Security;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Правила главной «Обзор» без базы: порядок «Требует внимания», изменение к прошлому месяцу, строка утренней сводки.</summary>
public class HomeRulesTests
{
    private static HomeAlert Alert(string key, string level, int count, decimal? amount = null) => new(key, level, count, amount, "/x");

    [Fact]
    public void Attention_puts_critical_first_by_money_then_warnings_and_hides_zeros()
    {
        var ordered = HomeRules.Order(
        [
            Alert("goods.toOrder", HomeRules.Warning, 12),
            Alert("service.overdue", HomeRules.Critical, 3),
            Alert("crm.debts", HomeRules.Critical, 3, 412_300_000),
            Alert("finance.gap", HomeRules.Critical, 1, -900_000_000),
            Alert("issues.overdue", HomeRules.Critical, 0),
            Alert("service.unassigned", HomeRules.Critical, 5),
            Alert("crm.close", HomeRules.Warning, 2),
        ]);
        Assert.Equal(["finance.gap", "crm.debts", "service.unassigned", "service.overdue", "goods.toOrder", "crm.close"], ordered.Select(a => a.Key));
    }

    [Fact]
    public void Change_is_percent_to_previous_or_null_without_it()
    {
        Assert.Equal(20m, HomeRules.Change(120, 100));
        Assert.Equal(-40m, HomeRules.Change(600_000, 1_000_000));
        Assert.Equal(6.3m, HomeRules.Change(106.25m, 100));
        Assert.Null(HomeRules.Change(500, 0));
    }

    [Fact]
    public void Digest_line_names_the_problem_with_count_and_sum()
    {
        var debts = CrmService.AttentionItem(new HomeAlert("crm.debts", HomeRules.Critical, 3, 412_300_000, "/crm/debts?overdue=true", People: 3));
        Assert.Equal("Просроченные платежи клиентов", debts.Label);
        Assert.Equal("412 300 000 сум · 3 клиентов".Replace(" ", " "), debts.Value.Replace(" ", " "));
        Assert.True(debts.Bad);

        var gap = CrmService.AttentionItem(new HomeAlert("finance.gap", HomeRules.Critical, 1, -90_000_000, "/finance/calendar", From: new DateOnly(2026, 12, 28),
            To: new DateOnly(2027, 1, 3)));
        Assert.Equal("Кассовый разрыв 28.12–03.01", gap.Label);
        Assert.StartsWith("-90", gap.Value);

        Assert.False(CrmService.AttentionItem(new HomeAlert("goods.toOrder", HomeRules.Warning, 7, null, "/goods?status=order")).Bad);
    }
}

/// <summary>
/// Главная «Обзор» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): долг клиентов сейчас и на конец прошлого месяца, продажи
/// расходников к прошлому месяцу, воронка и закрытие месяца, «Требует внимания» по правам и в утренней сводке, платежи клиентов на 30 дней.
/// </summary>
public class HomeOverviewDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private static readonly IReadOnlySet<string> Manager = new HashSet<string> { Permissions.CrmUse, Permissions.CrmManage, Permissions.FinanceRead };

    [PostgresFact]
    public async Task Home_blocks_count_the_same_ledger_and_deals_as_the_sections()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var head = new User { Login = $"home-head-{s}", FullName = $"Руководитель {s}" };
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        db.Users.Add(head);
        await db.SaveChangesAsync();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var ctx = new CrmContext(head.Id, true);
        await crm.SeedDefaultsAsync(ctx, default);

        var before = await crm.HomeCrmAsync(default);
        var attentionBefore = await crm.HomeAttentionAsync(head.Id, Manager, default);

        // Ноябрь: отгрузка на 1 000 000 со сроком 20.11 (оплачено 200 000) — в декабре просрочено 800 000; декабрь: отгрузка 600 000 со сроком 16.12.
        var name = $"Мясокомбинат {s}";
        var client = await crm.CreateClientAsync(ctx, new CrmClientInput(name, null, null, null, null, null, null, head.Id, null, null, null, null, null, null, null, null, 15),
            default);
        await crm.CreateSaleAsync(ctx, new CrmSaleInput(client, null, new DateOnly(2026, 11, 5), "Оболочка 45", 1, null, null, 1_000_000, null, null, null, null), default);
        await crm.CreateReceiptAsync(ctx, new CrmReceiptInput(client, null, new DateOnly(2026, 11, 25), 200_000, "Bank", null, null), default);
        await crm.CreateSaleAsync(ctx, new CrmSaleInput(client, null, new DateOnly(2026, 12, 1), "Оболочка 45", 1, null, null, 600_000, null, null, null, null), default);

        // Сделки: открытая EUR с прошедшей датой закрытия, открытая UZS на этот месяц, договор в декабре.
        CrmDealInput Deal(string title, string stage, decimal amount, string currency, int? probability, DateOnly? close, DateOnly? contract = null) =>
            new(client, title, null, null, stage, probability, amount, currency, null, currency == "EUR" ? 14_000 : null, head.Id, close, contract, contract is null ? null : $"Д-{s}",
                null, null, null, null, null, null, null);
        await crm.CreateDealAsync(ctx, Deal("Термокамера", "Negotiation", 100_000, "EUR", 50, new DateOnly(2026, 12, 5)), default);
        await crm.CreateDealAsync(ctx, Deal("Клипсатор", "Proposal", 20_000_000, "UZS", 40, new DateOnly(2026, 12, 25)), default);
        await crm.CreateDealAsync(ctx, Deal("Шприц", "Contract", 30_000, "EUR", 100, null, new DateOnly(2026, 12, 3)), default);

        var home = await crm.HomeCrmAsync(default);
        Assert.Equal(1_400_000, home.Debt.Total - before.Debt.Total);
        Assert.Equal(800_000, home.Debt.Overdue - before.Debt.Overdue);
        Assert.Equal(800_000, home.Debt.Previous - before.Debt.Previous);
        Assert.Equal(1, home.Debt.OverdueClients - before.Debt.OverdueClients);
        Assert.Equal(HomeRules.Change(home.Debt.Total, home.Debt.Previous), home.Debt.Change);

        Assert.Equal(2, home.Funnel.Deals - before.Funnel.Deals);
        decimal At(IReadOnlyList<CrmMoney> list, string currency) => list.Where(m => m.Currency == currency).Sum(m => m.Amount);
        Assert.Equal(100_000, At(home.Funnel.Amount, "EUR") - At(before.Funnel.Amount, "EUR"));
        Assert.Equal(20_000_000, At(home.Funnel.Amount, "UZS") - At(before.Funnel.Amount, "UZS"));
        Assert.Equal(50_000, At(home.Funnel.Weighted, "EUR") - At(before.Funnel.Weighted, "EUR"));
        Assert.Equal(new DateOnly(2026, 12, 1), home.Closing.Month);
        Assert.Equal(2, home.Closing.Expected - before.Closing.Expected); // 05.12 (срок прошёл, но месяц тот же) и 25.12
        Assert.Equal(1, home.Closing.Won - before.Closing.Won);
        Assert.Equal(30_000, At(home.Closing.WonAmount, "EUR") - At(before.Closing.WonAmount, "EUR"));

        Assert.Equal(600_000, home.Consumables.Amount - before.Consumables.Amount);
        Assert.Equal(1, home.Consumables.Orders - before.Consumables.Orders);
        Assert.Equal(1_000_000, home.Consumables.Previous - before.Consumables.Previous);
        Assert.Equal(HomeRules.Change(home.Consumables.Amount, home.Consumables.Previous), home.Consumables.Change);

        // «Требует внимания»: просроченный долг (сумма, клиенты) — критично, сделка с прошедшей датой закрытия — «скоро».
        var attention = await crm.HomeAttentionAsync(head.Id, Manager, default);
        Assert.Empty(attention.Failed);
        Assert.Equal(3, attention.Sources); // финансы, CRM, ВЭД
        var debts = attention.Items.Single(i => i.Key == "crm.debts");
        Assert.Equal(HomeRules.Critical, debts.Level);
        Assert.Equal(800_000, debts.Amount - (attentionBefore.Items.SingleOrDefault(i => i.Key == "crm.debts")?.Amount ?? 0));
        Assert.Equal("/crm/debts?overdue=true", debts.Href);
        var close = attention.Items.Single(i => i.Key == "crm.close");
        Assert.Equal(HomeRules.Warning, close.Level);
        Assert.True(attention.Items.ToList().IndexOf(debts) < attention.Items.ToList().IndexOf(close));
        Assert.DoesNotContain(attention.Items, i => i.Count == 0 && i.Amount is null or 0);

        // Без прав на разделы — ни источников, ни пунктов; без CRM — пунктов CRM нет.
        var none = await crm.HomeAttentionAsync(head.Id, new HashSet<string>(), default);
        Assert.Equal(0, none.Sources);
        Assert.Empty(none.Items);
        var finance = await crm.HomeAttentionAsync(head.Id, new HashSet<string> { Permissions.FinanceRead }, default);
        Assert.DoesNotContain(finance.Items, i => i.Key.StartsWith("crm.", StringComparison.Ordinal));

        // Утренняя сводка начинается с того же списка.
        var summary = await crm.ManagementSummaryAsync(head.Id, Manager, default);
        Assert.Equal("attention", summary.Sections[0].Key);
        Assert.Contains(summary.Sections[0].Items, i => i.Label == "Просроченные платежи клиентов" && i.Bad);
        Assert.Contains("Требует внимания", CrmService.DigestText(summary));
        var report = await crm.HomeReportAsync(head.Id, Manager, default);
        Assert.Equal("Сводка по компании на 10.12.2026", report.Title);
        Assert.Equal(summary.Sections.Sum(x => x.Items.Count), report.RowCount);
        Assert.Equal("Требует внимания", report.Sheets[0].Rows[0][0].GetString());

        // Деньги: 1С не подключена — остаток не известен; платежи клиента — просроченная строка первой (20 дней), затем 16.12.
        var money = await crm.HomeMoneyAsync(true, default);
        Assert.False(money.Connected);
        Assert.Equal(4, money.Weeks.Count);
        Assert.Equal(new DateOnly(2026, 12, 7), money.Weeks[0].Start);
        var mine = money.Clients!.Where(d => d.Name == name).ToList();
        Assert.Equal(2, mine.Count);
        Assert.True(mine[0].Overdue);
        Assert.Equal(800_000, mine[0].Amount);
        Assert.Equal(20, mine[0].Days);
        Assert.False(mine[1].Overdue);
        Assert.Equal(new DateOnly(2026, 12, 16), mine[1].Date);
        Assert.True(money.Clients!.TakeWhile(d => d.Overdue).Count() == money.Clients!.Count(d => d.Overdue)); // просроченные — сверху
        Assert.Null((await crm.HomeMoneyAsync(false, default)).Clients);
    }
}

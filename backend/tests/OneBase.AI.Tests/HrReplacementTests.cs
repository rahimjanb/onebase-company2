using OneBase.Application.Hr;
using OneBase.Application.Sales.Metrics;

namespace OneBase.AI.Tests;

/// <summary>
/// «Агенты на замену» (HR → «Оргструктура») без базы: правило «три закрытых месяца подряд выполнение плана меньше 30%», окно месяцев,
/// подсказка региона оргструктуры по названию филиала Linko и текст для вакансии и задачи.
/// </summary>
public class HrReplacementTests
{
    private static AgentExecutionRow Row(long id, decimal? plan, decimal fact, bool vacancy = false) =>
        new(id, $"ТП {id}", null, "Андижон", null, null, null, null, vacancy, plan, fact, plan is > 0 ? fact / plan : null, 20, 5, 1_000_000);

    private static IReadOnlyDictionary<long, AgentExecutionRow> Month(params AgentExecutionRow[] rows) => rows.ToDictionary(r => r.AgentId);

    [Fact]
    public void Only_agents_below_30_percent_in_each_of_three_months_are_proposed()
    {
        var months = new[]
        {
            Month(Row(1, 1000, 200), Row(2, 1000, 200), Row(3, 1000, 100, vacancy: true), Row(4, 1000, 100), Row(6, 1000, 100), Row(7, 1000, 299)),
            Month(Row(1, 1000, 100), Row(2, 1000, 350), Row(3, 1000, 100, vacancy: true), Row(4, null, 50), Row(5, 1000, 100), Row(6, 1000, 300), Row(7, 1000, 100)),
            Month(Row(1, 1000, 290), Row(2, 1000, 100), Row(3, 1000, 100, vacancy: true), Row(4, 1000, 100), Row(5, 1000, 100), Row(6, 1000, 100), Row(7, 1000, 0)),
        };

        // 1 — 20%, 10%, 29%: на замену. 2 — 35% во втором месяце; 3 — вакансия; 4 — без плана во втором; 5 — нет в первом месяце;
        // 6 — ровно 30% во втором (не «меньше 30%»); 7 — 29,9%, 10%, 0%: на замену.
        Assert.Equal([1, 7], HrReplacementService.Failing(months));
        Assert.Empty(HrReplacementService.Failing([]));

        // Итог проверки: 6 ТП в последнем месяце (вакансия не считается); оцениваются 1, 2, 6, 7 — у 4 нет плана, 5 нет в первом месяце;
        // ниже 30% не каждый месяц — 2 (20%, 35%, 10%) и 6 (10%, 30%, 10%).
        Assert.Equal(new HrReplacementCheck(6, 4, 2, 2), HrReplacementService.CheckOf(months));
        Assert.Equal(new HrReplacementCheck(0, 0, 0, 0), HrReplacementService.CheckOf([]));
    }

    [Fact]
    public void Window_is_three_closed_months_by_local_date()
    {
        Assert.Equal([(2026, 9), (2026, 10), (2026, 11)], HrReplacementService.WindowOf(new DateOnly(2026, 12, 8)));
        Assert.Equal([(2025, 10), (2025, 11), (2025, 12)], HrReplacementService.WindowOf(new DateOnly(2026, 1, 1)));
        Assert.Equal([(2026, 1), (2026, 2), (2026, 3)], HrReplacementService.WindowOf(new DateOnly(2026, 4, 30)));
    }

    [Theory]
    [InlineData("Андижон", "Андижан")]
    [InlineData("Андижон (эски) 1", "Андижан")]
    [InlineData("Фаргона", "Фергана · Маргилан")]
    [InlineData("Ташкент", "Ташкент город")]
    [InlineData("Пскент", "Пискент · Бука · Нурафшон")]
    [InlineData("Бекобод", "Бекабад · Зафар · Ширин")]
    [InlineData("Хоразм", "Хорезм")]
    [InlineData("Жиззах", "Джизак")]
    [InlineData("Денов", "Денау")]
    [InlineData("Бухоро", "Бухара")]
    [InlineData("Сырдарья", "Сырдарья")]
    [InlineData("Навои", "Навои")]
    [InlineData("Шахрисабз", "Шахрисабз")]
    [InlineData("Завод", null)]
    [InlineData("К К Мерч", null)]
    public void Linko_branch_suggests_the_org_region_by_name(string linko, string? expected)
    {
        string[] org = ["Ташкент город", "Чирчик", "Кибрай", "Пискент · Бука · Нурафшон", "Бекабад · Зафар · Ширин", "Сырдарья", "Коканд",
            "Фергана · Маргилан", "Наманган", "Андижан", "Термез", "Денау", "Карши", "Шахрисабз", "Самарканд", "Джизак", "Нукус", "Хорезм", "Бухара", "Навои"];
        var match = HrReplacementService.MatchRegion(linko, org.Select(t => (Guid.NewGuid(), t)));
        Assert.Equal(expected, match?.Title);
    }

    [Fact]
    public void Vacancy_and_task_text_lists_execution_by_month()
    {
        var candidate = new HrReplacementCandidate(7, "Каримов Шерзод", null, "Андижон", "Абдуллаев", "PM 2", "Бунёд",
            [new(2026, 9, 1000, 220, 0.22m, 30, 10, 1), new(2026, 10, 1000, 180, 0.18m, 25, 8, 1), new(2026, 11, 1000, 250, 0.25m, 28, 9, 1)],
            0.2167m, "new", [], [], null, null);
        Assert.Equal(
            "Замена ТП Каримов Шерзод: план выполнен на 22% (сентябрь 2026), 18% (октябрь 2026), 25% (ноябрь 2026) — три месяца подряд меньше 30%. " +
            "Регион Андижон, СВР Абдуллаев, PM 2 (РМ Бунёд).",
            HrReplacementService.Description(candidate));
    }
}

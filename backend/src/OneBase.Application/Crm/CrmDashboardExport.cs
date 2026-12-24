using System.Text.Json;
using OneBase.Application.Abstractions;
using OneBase.Application.Reports;

namespace OneBase.Application.Crm;

/// <summary>
/// «Экспорт» на обзоре CRM: те же цифры, что на странице за выбранный год, — показатели, воронка по этапам, клиенты по статусам, причины
/// проигрыша, должники (все, а не только десять крупнейших) и выручка по месяцам. Суммы в разных валютах не складываются — у каждой валюты свой
/// столбец.
/// </summary>
public static class CrmDashboardExport
{
    private static readonly (string Stage, string Ru, string Uz)[] Stages =
    [
        ("Lead", "Лид", "Lid"),
        ("Qualification", "Квалификация", "Saralash"),
        ("Proposal", "КП отправлено", "Taklif yuborildi"),
        ("Negotiation", "Переговоры", "Muzokaralar"),
    ];

    private static readonly (string Status, string Ru, string Uz)[] Statuses =
    [
        ("Lead", "Потенциальный", "Potentsial"),
        ("Active", "Действующий", "Faol"),
        ("Sleeping", "Спящий", "Faol emas"),
        ("Lost", "Потерян", "Yo'qotilgan"),
    ];

    public static AiReportContent Build(CrmDashboard d, IReadOnlyList<CrmDebtRow> debtors)
    {
        var uz = UiLanguage.IsUzbek;
        string L(string ru, string latin) => uz ? UiLanguage.Uzbek(latin) : ru;
        string Stage(string code) => Stages.FirstOrDefault(s => s.Stage == code) is { Ru: not null } s ? L(s.Ru, s.Uz) : code;
        string Status(string code) => Statuses.FirstOrDefault(s => s.Status == code) is { Ru: not null } s ? L(s.Ru, s.Uz) : code;
        var sum = L("сум", "so'm");

        var kpi = new List<IReadOnlyList<JsonElement>>();
        void Kpi(string name, decimal value, string unit) => kpi.Add([Json(name), Json(value), Json(unit)]);
        void KpiMoney(string name, IReadOnlyList<CrmMoney> money)
        {
            if (money.Count == 0)
            {
                kpi.Add([Json(name), Json(null), Json("")]);
            }

            foreach (var m in money)
            {
                Kpi(name, m.Amount, m.Currency);
            }
        }

        var r = d.Receivables;
        Kpi(L("Долг клиентов", "Mijozlar qarzi"), r.Debt, sum);
        Kpi(L("Просрочено", "Muddati o'tgan"), r.Overdue, sum);
        Kpi(L("В срок", "Muddatida"), r.Debt - r.Overdue, sum);
        Kpi(L("Должников", "Qarzdorlar"), r.Debtors, L("клиентов", "mijoz"));
        Kpi(L("Должников с просрочкой", "Muddati o'tgan qarzdorlar"), r.OverdueDebtors, L("клиентов", "mijoz"));
        Kpi(L("Открытых сделок", "Ochiq bitimlar"), d.OpenDeals, L("сделок", "bitim"));
        KpiMoney(L("Воронка", "Voronka"), d.Pipeline);
        KpiMoney(L("С учётом вероятности", "Ehtimolni hisobga olgan holda"), d.Weighted);
        KpiMoney(L($"Выиграно за {d.Year}", $"{d.Year} yilda yutilgan"), d.Won);
        Kpi(L($"Выигранных сделок за {d.Year}", $"{d.Year} yilda yutilgan bitimlar"), d.WonDeals, L("сделок", "bitim"));
        KpiMoney(L("Комиссия по прямым договорам", "To'g'ridan-to'g'ri shartnomalar bo'yicha komissiya"), d.WonCommission);
        Kpi(L($"Проиграно сделок за {d.Year}", $"{d.Year} yilda yutqazilgan bitimlar"), d.LostDeals, L("сделок", "bitim"));
        Kpi(L("Клиентов в базе", "Bazadagi mijozlar"), d.Clients, L("клиентов", "mijoz"));
        Kpi(L("Мои шаги: просрочено", "Mening qadamlarim: muddati o'tgan"), d.OverdueSteps, L("шагов", "qadam"));
        Kpi(L("Мои шаги: на сегодня", "Mening qadamlarim: bugunga"), d.TodaySteps, L("шагов", "qadam"));
        var indicators = new AiReportSheet(L("Показатели", "Ko'rsatkichlar"),
            [
                new AiReportColumn(L("Показатель", "Ko'rsatkich"), ReportFormats.Text),
                new AiReportColumn(L("Значение", "Qiymat"), ReportFormats.Number, Sum: false),
                new AiReportColumn(L("Единица", "Birlik"), ReportFormats.Text),
            ],
            kpi);

        var stageCurrencies = Currencies(d.Stages.SelectMany(s => s.Amount.Concat(s.Weighted)));
        var funnel = new AiReportSheet(L("Воронка", "Voronka"),
            [
                new AiReportColumn(L("Этап", "Bosqich"), ReportFormats.Text),
                new AiReportColumn(L("Сделок", "Bitimlar"), ReportFormats.Integer),
                .. stageCurrencies.SelectMany(c => new[]
                {
                    new AiReportColumn(L($"Сумма, {c}", $"Summa, {c}"), ReportFormats.Money),
                    new AiReportColumn(L($"С учётом вероятности, {c}", $"Ehtimol bilan, {c}"), ReportFormats.Money),
                }),
            ],
            d.Stages.Select(s => (IReadOnlyList<JsonElement>)
            [
                Json(Stage(s.Stage)),
                Json(s.Deals),
                .. stageCurrencies.SelectMany(c => new[] { Json(Amount(s.Amount, c)), Json(Amount(s.Weighted, c)) }),
            ]).ToList(),
            Total: true,
            Note: L("Открытые сделки: сумма и сумма × вероятность этапа.", "Ochiq bitimlar: summa va summa × bosqich ehtimoli."));

        var clients = new AiReportSheet(L("Клиенты", "Mijozlar"),
            [
                new AiReportColumn(L("Статус", "Holat"), ReportFormats.Text),
                new AiReportColumn(L("Клиентов", "Mijozlar"), ReportFormats.Integer),
                new AiReportColumn(L("Доля", "Ulush"), ReportFormats.Percent),
            ],
            d.ClientsByStatus.Select(c => (IReadOnlyList<JsonElement>)
                [Json(Status(c.Name)), Json(c.Count), Json(d.Clients > 0 ? Math.Round(c.Count * 100m / d.Clients, 1) : 0m)]).ToList(),
            Total: true);

        var losses = new AiReportSheet(L("Причины проигрыша", "Yutqazish sabablari"),
            [
                new AiReportColumn(L("Причина", "Sabab"), ReportFormats.Text),
                new AiReportColumn(L("Сделок", "Bitimlar"), ReportFormats.Integer),
            ],
            d.LossReasons.Select(c => (IReadOnlyList<JsonElement>)[Json(c.Name.Length > 0 ? c.Name : L("Причина не выбрана", "Sabab tanlanmagan")), Json(c.Count)]).ToList(),
            Total: true,
            Note: L($"Сделки, проигранные в {d.Year} году.", $"{d.Year} yilda yutqazilgan bitimlar."));

        var debts = new AiReportSheet(L("Долги клиентов", "Mijozlar qarzlari"),
            [
                new AiReportColumn(L("Клиент", "Mijoz"), ReportFormats.Text),
                new AiReportColumn(L("Менеджер", "Menejer"), ReportFormats.Text),
                new AiReportColumn(L("Долг, сум", "Qarz, so'm"), ReportFormats.Money),
                new AiReportColumn(L("Просрочено, сум", "Muddati o'tgan, so'm"), ReportFormats.Money),
                new AiReportColumn(L("Доля просрочки", "Muddati o'tgan ulushi"), ReportFormats.Percent),
                new AiReportColumn(L("Дней просрочки", "Kechikish kunlari"), ReportFormats.Integer, Sum: false),
                new AiReportColumn(L("Последняя отгрузка", "Oxirgi jo'natma"), ReportFormats.Date),
            ],
            debtors.Select(x => (IReadOnlyList<JsonElement>)
            [
                Json(x.Client.Name),
                Json(x.Manager?.Name),
                Json(x.Debt),
                Json(x.Overdue),
                Json(x.Debt > 0 ? Math.Round(x.Overdue * 100m / x.Debt, 1) : 0m),
                Json(x.DaysOverdue),
                Json(x.LastSale?.ToString("yyyy-MM-dd")),
            ]).ToList(),
            Total: true,
            Note: L("Долг по журналу продаж на сегодня, по убыванию суммы.", "Bugungi savdo jurnali bo'yicha qarz, summa kamayishi tartibida."));

        var revenueCurrencies = Currencies(d.Revenue.SelectMany(m => m.Amount));
        var revenue = new AiReportSheet(L("Выручка по месяцам", "Oylar bo'yicha tushum"),
            [
                new AiReportColumn(L("Месяц", "Oy"), ReportFormats.Text),
                new AiReportColumn(L("Выиграно сделок", "Yutilgan bitimlar"), ReportFormats.Integer),
                .. revenueCurrencies.Select(c => new AiReportColumn(L($"Сумма, {c}", $"Summa, {c}"), ReportFormats.Money)),
            ],
            d.Revenue.Select(m => (IReadOnlyList<JsonElement>)
            [
                Json(m.Month.ToString("MM.yyyy")),
                Json(m.Deals),
                .. revenueCurrencies.Select(c => Json(Amount(m.Amount, c))),
            ]).ToList(),
            Total: true,
            Note: L($"Сделки, выигранные в {d.Year} году: месяц выручки, а если его нет — месяц договора.",
                $"{d.Year} yilda yutilgan bitimlar: tushum oyi, u bo'lmasa — shartnoma oyi."));

        return new AiReportContent(L($"Обзор CRM за {d.Year} год", $"CRM sharhi, {d.Year} yil"), [indicators, funnel, clients, losses, debts, revenue],
            [L("CRM → Обзор", "CRM → Sharh")]);
    }

    private static List<string> Currencies(IEnumerable<CrmMoney> money) =>
        money.Select(m => m.Currency).Distinct().OrderBy(c => Array.IndexOf(CrmService.Currencies, c) is var i && i < 0 ? int.MaxValue : i).ThenBy(c => c).ToList();

    private static decimal Amount(IReadOnlyList<CrmMoney> money, string currency) => money.Where(m => m.Currency == currency).Sum(m => m.Amount);

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);
}

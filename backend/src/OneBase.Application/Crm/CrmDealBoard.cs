using System.Text.Json;
using OneBase.Application.Abstractions;
using OneBase.Application.Reports;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Итог этапа воронки («CRM → Сделки», полоса этапов и заголовки колонок): сколько сделок, суммы по валютам (без нулевых), суммы с учётом
/// вероятности и разброс вероятности сделок этапа (null — сделок нет). Считается по всем сделкам этапа с отборами страницы.
/// </summary>
public sealed record CrmDealStageTotal(string Stage, int Deals, IReadOnlyList<CrmMoney> Amount, IReadOnlyList<CrmMoney> Weighted, int? MinProbability, int? MaxProbability);

/// <summary>
/// «Экспорт» на странице «Сделки»: сделки по отборам страницы (лист «Сделки») и итоги этапов (лист «По этапам»). Суммы в разных валютах не
/// складываются: у сделки — сумма и валюта отдельными столбцами, у этапов — свои столбцы для каждой валюты.
/// </summary>
public static class CrmDealsExport
{
    private static readonly (string Stage, string Ru, string Uz)[] Stages =
    [
        ("Lead", "Лид", "Lid"),
        ("Qualification", "Квалификация", "Saralash"),
        ("Proposal", "КП отправлено", "Taklif yuborildi"),
        ("Negotiation", "Переговоры", "Muzokaralar"),
        ("Contract", "Договор", "Shartnoma"),
        ("Prepayment", "Предоплата", "Oldindan to'lov"),
        ("Shipment", "Отгрузка", "Jo'natma"),
        ("Installation", "Монтаж и запуск", "O'rnatish va ishga tushirish"),
        ("Completed", "Завершена", "Yakunlangan"),
        ("Lost", "Проиграна", "Yutqazildi"),
    ];

    public static AiReportContent Build(IReadOnlyList<CrmDealRow> deals, IReadOnlyList<CrmDealStageTotal> stages, string? scope)
    {
        var uz = UiLanguage.IsUzbek;
        string L(string ru, string latin) => uz ? UiLanguage.Uzbek(latin) : ru;
        string Stage(string code) => Stages.FirstOrDefault(s => s.Stage == code) is { Ru: not null } s ? L(s.Ru, s.Uz) : code;

        var list = new AiReportSheet(L("Сделки", "Bitimlar"),
            [
                new AiReportColumn(L("Сделка", "Bitim"), ReportFormats.Text),
                new AiReportColumn(L("Клиент", "Mijoz"), ReportFormats.Text),
                new AiReportColumn(L("Этап", "Bosqich"), ReportFormats.Text),
                new AiReportColumn(L("Вероятность", "Ehtimollik"), ReportFormats.Percent, Sum: false),
                new AiReportColumn(L("Сумма", "Summa"), ReportFormats.Number, Sum: false),
                new AiReportColumn(L("Валюта", "Valyuta"), ReportFormats.Text),
                new AiReportColumn(L("Тип договора", "Shartnoma turi"), ReportFormats.Text),
                new AiReportColumn(L("Комиссия продавца", "Sotuvchi komissiyasi"), ReportFormats.Number, Sum: false),
                new AiReportColumn(L("Направление", "Yo'nalish"), ReportFormats.Text),
                new AiReportColumn(L("Производитель", "Ishlab chiqaruvchi"), ReportFormats.Text),
                new AiReportColumn(L("Менеджер", "Menejer"), ReportFormats.Text),
                new AiReportColumn(L("Ожидаемое закрытие", "Kutilayotgan yopilish"), ReportFormats.Date),
                new AiReportColumn(L("Дата договора", "Shartnoma sanasi"), ReportFormats.Date),
                new AiReportColumn(L("Месяц выручки", "Tushum oyi"), ReportFormats.Text),
                new AiReportColumn(L("Следующий шаг", "Keyingi qadam"), ReportFormats.Text),
                new AiReportColumn(L("Срок шага", "Qadam muddati"), ReportFormats.Date),
            ],
            deals.Select(d => (IReadOnlyList<JsonElement>)
            [
                Json(d.Title),
                Json(d.Client.Name),
                Json(Stage(d.Stage)),
                Json(d.Probability),
                // Сумма не указана — пустая ячейка, а не «0».
                Json(d.Amount != 0 ? d.Amount : null),
                Json(d.Currency),
                Json(d.Scheme == nameof(CrmDealScheme.Direct) ? L("Прямой", "To'g'ridan-to'g'ri") : L("Через нас", "Biz orqali")),
                Json(d.Commission),
                Json(d.Direction?.Name),
                Json(d.Manufacturer?.Name),
                Json(d.Manager?.Name),
                Json(d.ExpectedCloseDate?.ToString("yyyy-MM-dd")),
                Json(d.ContractDate?.ToString("yyyy-MM-dd")),
                Json(d.RevenueMonth?.ToString("MM.yyyy")),
                Json(d.NextStep),
                Json(d.NextStepDue?.ToString("yyyy-MM-dd")),
            ]).ToList(),
            Note: L("Сделки по отборам страницы «Сделки»; пустая сумма — сумма не указана.", "«Bitimlar» sahifasi filtrlari bo'yicha bitimlar; bo'sh summa — summa ko'rsatilmagan."));

        var currencies = stages.SelectMany(s => s.Amount.Concat(s.Weighted)).Select(m => m.Currency).Distinct()
            .OrderBy(c => Array.IndexOf(CrmService.Currencies, c) is var i && i < 0 ? int.MaxValue : i).ThenBy(c => c).ToList();
        var byStage = new AiReportSheet(L("По этапам", "Bosqichlar bo'yicha"),
            [
                new AiReportColumn(L("Этап", "Bosqich"), ReportFormats.Text),
                new AiReportColumn(L("Сделок", "Bitimlar"), ReportFormats.Integer),
                new AiReportColumn(L("Вероятность", "Ehtimollik"), ReportFormats.Text),
                .. currencies.SelectMany(c => new[]
                {
                    new AiReportColumn(L($"Сумма, {c}", $"Summa, {c}"), ReportFormats.Money),
                    new AiReportColumn(L($"С учётом вероятности, {c}", $"Ehtimol bilan, {c}"), ReportFormats.Money),
                }),
            ],
            stages.Select(s => (IReadOnlyList<JsonElement>)
            [
                Json(Stage(s.Stage)),
                Json(s.Deals),
                Json(ProbabilityLabel(s)),
                .. currencies.SelectMany(c => new[] { Json(Amount(s.Amount, c)), Json(Amount(s.Weighted, c)) }),
            ]).ToList(),
            Total: true,
            Note: scope is null or "" or "board"
                ? L("Воронка: завершённые и проигранные сделки — только закрытые за последние 90 дней.", "Voronka: yakunlangan va yutqazilgan bitimlar — faqat oxirgi 90 kunda yopilganlari.")
                : null);

        return new AiReportContent(L("Сделки CRM", "CRM bitimlari"), [list, byStage], [L("CRM → Сделки", "CRM → Bitimlar")]);
    }

    /// <summary>Вероятность этапа: одна — «40%», разные у сделок этапа — «10–15%», сделок нет — пусто.</summary>
    public static string? ProbabilityLabel(CrmDealStageTotal s) =>
        s.MinProbability is not { } min || s.MaxProbability is not { } max ? null : min == max ? $"{min}%" : $"{min}–{max}%";

    private static decimal Amount(IReadOnlyList<CrmMoney> money, string currency) => money.Where(m => m.Currency == currency).Sum(m => m.Amount);

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);
}

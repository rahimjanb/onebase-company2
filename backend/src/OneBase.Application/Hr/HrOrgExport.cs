using System.Text.Json;
using OneBase.Application.Abstractions;
using OneBase.Application.Reports;
using OneBase.Domain.Hr;

namespace OneBase.Application.Hr;

/// <summary>
/// «Экспорт → Excel» оргструктуры: дерево с отступами по уровню (директор → РОП → PM → регион), кто на ставке (у региона — СВР), территория,
/// ставок / занято / укомплектованность / вакансий — итоги узла с подчинёнными, как на экране. Итоговой строки нет: уровни уже содержат детей.
/// </summary>
public static class HrOrgExport
{
    public static AiReportContent Build(HrOrgTree tree, DateTimeOffset now)
    {
        var uz = UiLanguage.IsUzbek;
        string L(string ru, string latin) => uz ? UiLanguage.Uzbek(latin) : ru;

        var rows = new List<IReadOnlyList<JsonElement>>();
        void Walk(IEnumerable<HrOrgNodeView> nodes, int depth)
        {
            foreach (var n in nodes)
            {
                var title = n.Tag is { } tag && !n.Title.Replace(" ", "").Contains(tag.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) ? $"{tag} · {n.Title}" : n.Title;
                var person = n.PersonName
                    ?? (n.Kind == HrOrgKinds.Region ? L("СВР вакансия · общий", "SVR vakansiya · umumiy")
                        : n.Kind == HrOrgKinds.Group || n.Own.Positions > 1 ? null : L("ФИО не указано", "F.I.Sh. ko'rsatilmagan"));
                rows.Add([
                    Json(new string(' ', depth * 4) + title),
                    Json(person),
                    Json(n.Meta),
                    Json(n.Total.Positions),
                    Json(n.Total.Filled),
                    Json(n.Total.Positions > 0 ? Math.Round(100m * n.Total.Filled / n.Total.Positions, 1) : null),
                    Json(n.Total.Vacancies),
                ]);
                Walk(n.Children, depth + 1);
            }
        }

        Walk(tree.Root, 0);
        var sheet = new AiReportSheet(
            L("Оргструктура", "Tashkiliy tuzilma"),
            [
                new AiReportColumn(L("Подразделение / роль", "Bo'linma / lavozim"), ReportFormats.Text),
                new AiReportColumn(L("ФИО (у региона — СВР)", "F.I.Sh. (hududda — SVR)"), ReportFormats.Text),
                new AiReportColumn(L("Территория / обязанности", "Hudud / vazifalar"), ReportFormats.Text),
                new AiReportColumn(L("Ставок", "Shtat birligi"), ReportFormats.Integer, Sum: false),
                new AiReportColumn(L("Занято", "Band"), ReportFormats.Integer, Sum: false),
                new AiReportColumn(L("Укомплектованность", "Band bo'lish"), ReportFormats.Percent),
                new AiReportColumn(L("Вакансий", "Vakansiyalar"), ReportFormats.Integer, Sum: false),
            ],
            rows,
            Total: false,
            Note: L(
                "Итоги уровня — свои ставки узла и все подчинённые. Вакансии — открытые вакансии из HR (не «ставок − занято»). Укомплектованность = занято ÷ ставок.",
                "Daraja jamlari — tugunning o'z shtat birliklari va barcha bo'ysunuvchilar. Vakansiyalar — HR'dagi ochiq vakansiyalar («shtat − band» emas). Band bo'lish = band ÷ shtat."));
        return new AiReportContent(
            L($"Оргструктура — штатное расписание на {now:dd.MM.yyyy}", $"Tashkiliy tuzilma — {now:dd.MM.yyyy} holatiga shtat jadvali"),
            [sheet],
            [L("HR → «Оргструктура» OneBase", "OneBase HR → «Tashkiliy tuzilma»")]);
    }

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);
}

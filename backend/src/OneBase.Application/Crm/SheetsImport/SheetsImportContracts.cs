namespace OneBase.Application.Crm;

/// <summary>
/// Раздел предпросмотра или отчёта: что (клиенты, продажи клипс…), с какого листа, строк с данными в файле, сколько будет новых записей,
/// исправленных (строка уже переносилась, значения изменились), без изменений, найденных в OneBase (запись уже была — связана, не
/// задвоена) и пропущенных (ошибка или нет клиента — см. списки).
/// </summary>
public sealed record SheetsImportSection(string Code, string Title, string Sheet, int Rows, int New, int Changed, int Same, int Matched, int Skipped);

/// <summary>Строка списка: лист, номер строки (0 — лист целиком), текст.</summary>
public sealed record SheetsImportIssue(string Sheet, int Row, string Text);

/// <summary>Итоги для экрана: клиентов, продаж, ремонтов (записей сервиса), товаров склада, ошибок, возможных дублей, несопоставленных строк.</summary>
public sealed record SheetsImportTotals(int Clients, int Sales, int Repairs, int Products, int Errors, int Duplicates, int Unmatched);

/// <summary>Начальный остаток товара: название 1С, категория, остаток по листу «СТОК», вычтено продаж после даты остатков, к вводу.</summary>
public sealed record SheetsImportStockLine(string Name, string Category, string Unit, decimal Sheet, decimal SoldAfter, decimal Opening, decimal? UnitCost, string Action);

/// <summary>
/// Предпросмотр (Applied = false, в базе ничего не изменено) или отчёт о загрузке (Applied = true, RunId — запись загрузки). FileHash —
/// отпечаток файла: подтверждение принимается только для того же файла, что и предпросмотр.
/// </summary>
public sealed record SheetsImportResult(
    Guid? RunId,
    bool Applied,
    string Kind,
    string FileName,
    string FileHash,
    DateTimeOffset At,
    string? Actor,
    SheetsImportTotals Totals,
    IReadOnlyList<SheetsImportSection> Sections,
    IReadOnlyList<SheetsImportIssue> Errors,
    IReadOnlyList<SheetsImportIssue> Duplicates,
    IReadOnlyList<SheetsImportIssue> Unmatched,
    IReadOnlyList<SheetsImportIssue> Missing,
    IReadOnlyList<SheetsImportIssue> Warnings,
    IReadOnlyList<SheetsImportIssue> Notes,
    IReadOnlyList<SheetsImportStockLine> Stock);

/// <summary>Загрузка в списке: когда, кто, что за файл, итоги.</summary>
public sealed record SheetsImportRunRow(Guid Id, DateTimeOffset At, string Kind, string FileName, string? Actor, SheetsImportTotals Totals);

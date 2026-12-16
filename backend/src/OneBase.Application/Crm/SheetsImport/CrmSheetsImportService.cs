using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Перенос данных из Google-таблиц (выгрузка .xlsx): таблица CRM (клиенты, сделки, история, оборудование, сервис, заявки на запчасти,
/// продажи и оплаты клипс, запчастей и курицы, склад) или каталог запчастей завода. Сначала предпросмотр — что будет новым, исправленным,
/// без изменений, найденным в OneBase, и списки ошибок, возможных дублей и несопоставленных строк; в базе ничего не меняется. Запись — только
/// подтверждением того же файла (по отпечатку) и одной транзакцией; после неё — отчёт, он хранится. Повторная загрузка того же или
/// обновлённого файла не задваивает: строки узнаются по сопоставлениям «старый идентификатор → запись OneBase». Загружает руководитель
/// продаж (crm.manage).
/// </summary>
public sealed class CrmSheetsImportService(IAppDbContext db, IWorkbookReader reader, ProcurementStockLedger stock, IProcurementNumbers numbers, TimeProvider clock)
{
    public const long MaxBytes = 40 * 1024 * 1024;
    public const long LockKey = 0x4352_4D53_4801;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Листы таблицы CRM, которые переносятся.</summary>
    private static readonly string[] CrmSheets =
    [
        "Справочники", "Клиенты", "Каталог", "Оборудование у клиентов", "Сделки", "Сервис журнал", "История", "Запчасти потребности клиентов",
        "Клипсы продажи", "Клипсы оплаты", "Запчасти продажи", "Запчасти оплаты", "Курица продажи", "Курица оплаты", "СТОК", "Клипсы план закупок",
        "Запчасти план закупок",
    ];

    /// <summary>Листы, которые не переносятся, и почему.</summary>
    private static readonly Dictionary<string, string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Инструкция"] = "инструкция к таблице.",
        ["Сводка"] = "считается формулами из других листов; в OneBase — свои сводки (CRM → Сводка, Долги покупателей).",
        ["Карточка клиента"] = "собирается формулами из других листов; в OneBase это карточка клиента.",
        ["Клипсы заказы ТехноКлип"] = "заказы клипс у поставщика (инвойс, № заказа, реализация, количество) — в OneBase закупки ведутся в «Снабжении»; не перенесены, нужно ваше решение.",
        ["Клипсы остатки"] = "прежний отчёт об остатках клипс; остатки берутся из листа «СТОК» (ОСВ 1С).",
        ["Клипсы запчасти"] = "детали клипсаторов без остатков («в старом отчёте было 1 шт, требуется проверка») — не перенесены.",
        ["eq"] = "служебный список для выпадающих списков.",
        ["dd_parts"] = "служебный список для выпадающих списков.",
    };

    public Task<SheetsImportResult> PreviewAsync(CrmContext ctx, Stream content, string fileName, CancellationToken ct) => RunAsync(ctx, content, fileName, null, ct);

    /// <summary>Запись после предпросмотра: принимается только тот же файл (<paramref name="expectedHash"/> — отпечаток из предпросмотра).</summary>
    public Task<SheetsImportResult> ApplyAsync(CrmContext ctx, Stream content, string fileName, string expectedHash, CancellationToken ct) =>
        RunAsync(ctx, content, fileName, expectedHash, ct);

    private async Task<SheetsImportResult> RunAsync(CrmContext ctx, Stream content, string fileName, string? expectedHash, CancellationToken ct)
    {
        Require(ctx);
        var bytes = await ReadAllAsync(content, ct);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var apply = expectedHash is not null;
        if (apply && !string.Equals(expectedHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new FieldConflictException("Это не тот файл, который проверялся: загрузите его заново и проверьте предпросмотр перед записью.");
        }

        IReadOnlyList<string> names;
        ReportDocument doc;
        CrmSheetImportKind kind;
        try
        {
            names = reader.SheetNames(new MemoryStream(bytes, false), fileName);
            kind = names.Any(n => Same(n, SheetsImportSession.CatalogSheet)) ? CrmSheetImportKind.Parts
                : names.Any(n => Same(n, "Клиенты")) ? CrmSheetImportKind.Crm
                : throw new FieldValidationException(
                    "Не узнан файл: нужна выгрузка таблицы CRM (есть лист «Клиенты») или каталога запчастей (лист «Каталог запчастей»). В Google Таблицах — «Файл → Скачать → Microsoft Excel (.xlsx)».");
            doc = reader.Read(new MemoryStream(bytes, false), fileName, kind == CrmSheetImportKind.Parts ? [SheetsImportSession.CatalogSheet] : CrmSheets);
        }
        catch (NotSupportedException e)
        {
            throw new FieldValidationException(e.Message);
        }

        var now = clock.GetUtcNow();
        await using var tx = apply ? await db.LockedTransactionAsync([LockKey], ct) : null;
        var session = new SheetsImportSession(db, stock, ctx, kind, apply, now);
        await session.LoadLinksAsync(ct);
        await session.LoadDictionaryAsync(ct);
        if (kind == CrmSheetImportKind.Parts)
        {
            await session.ReadCatalogAsync(doc, ct);
        }
        else
        {
            await session.LoadUsersAsync(ct);
            await session.LoadClientsAsync(ct);
            await session.LoadMoneyAsync(ct);
            session.ReadDictionaries(doc);
            session.ReadClients(doc);
            await session.ReadModelsAsync(doc, ct);
            await session.ReadEquipmentAsync(doc, ct);
            await session.ReadDealsAsync(doc, ct);
            await session.ReadServiceAsync(doc, ct);
            await session.ReadHistoryAsync(doc, ct);
            await session.ReadRequestsAsync(doc, ct);
            session.ReadClipSales(doc);
            session.ReadClipReceipts(doc);
            session.ReadPartSales(doc);
            session.ReadPartReceipts(doc);
            await session.ReadChickenSalesAsync(doc, ct);
            session.ReadChickenReceipts(doc);
            await session.ReadStockAsync(doc, numbers, fileName, ct);
            await session.CollectMissingAsync(ct);
            session.ReportUnknownPeople();
            session.ReportAdvances();
            foreach (var name in names)
            {
                if (Skipped.TryGetValue(name.Trim(), out var why))
                {
                    session.Notes.Add(new SheetsImportIssue(name, 0, $"Лист не переносится: {why}"));
                }
                else if (!CrmSheets.Any(s => Same(s, name)))
                {
                    session.Warnings.Add(new SheetsImportIssue(name, 0, "Лист не знаком загрузке — не перенесён. Если в нём нужные данные — напишите, какие."));
                }
            }

            foreach (var missing in CrmSheets.Where(s => !names.Any(n => Same(n, s))))
            {
                session.Warnings.Add(new SheetsImportIssue(missing, 0, "Листа нет в файле — его данные не загружены."));
            }
        }

        var actor = await db.Users.AsNoTracking().Where(u => u.Id == ctx.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        var totals = new SheetsImportTotals(session.ClientsFound, session.SalesFound, session.RepairsFound, session.ProductsFound, session.Errors.Count,
            session.Duplicates.Count, session.Unmatched.Count);
        var result = new SheetsImportResult(apply ? session.RunId : null, apply, kind.ToString(), fileName, hash, now, actor, totals, session.Sections,
            session.Errors, session.Duplicates, session.Unmatched, session.Missing, session.Warnings, session.Notes, session.StockLines);
        if (!apply)
        {
            return result;
        }

        db.CrmSheetImportRuns.Add(new CrmSheetImportRun
        {
            Id = session.RunId, Kind = kind, FileName = Cut(fileName, 300), FileHash = hash, ActorId = ctx.UserId, CreatedAt = now,
            Totals = JsonSerializer.Serialize(totals, Json), Report = JsonSerializer.Serialize(result, Json),
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e)
        {
            throw new FieldConflictException($"Загрузка не записана, в OneBase ничего не изменилось: {e.InnerException?.Message ?? e.Message}");
        }

        await tx!.CommitAsync(ct);
        return result;
    }

    /// <summary>Загрузки (последние сверху).</summary>
    public async Task<IReadOnlyList<SheetsImportRunRow>> RunsAsync(CrmContext ctx, CancellationToken ct)
    {
        Require(ctx);
        var runs = await db.CrmSheetImportRuns.AsNoTracking().OrderByDescending(r => r.CreatedAt).Take(100)
            .Select(r => new { r.Id, r.CreatedAt, r.Kind, r.FileName, Actor = r.Actor == null ? null : r.Actor.FullName, r.Totals }).ToListAsync(ct);
        return runs.Select(r => new SheetsImportRunRow(r.Id, r.CreatedAt, r.Kind.ToString(), r.FileName, r.Actor,
            JsonSerializer.Deserialize<SheetsImportTotals>(r.Totals, Json) ?? new SheetsImportTotals(0, 0, 0, 0, 0, 0, 0))).ToList();
    }

    /// <summary>Отчёт загрузки.</summary>
    public async Task<SheetsImportResult> RunAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        Require(ctx);
        var report = await db.CrmSheetImportRuns.AsNoTracking().Where(r => r.Id == id).Select(r => r.Report).FirstOrDefaultAsync(ct)
                     ?? throw new FieldNotFoundException("Загрузка не найдена.");
        return JsonSerializer.Deserialize<SheetsImportResult>(report, Json) ?? throw new FieldNotFoundException("Отчёт загрузки не читается.");
    }

    /// <summary>Сопоставления «строка таблицы (старый идентификатор) → запись OneBase» — CSV для Excel (UTF-8, «;»).</summary>
    public async Task<byte[]> LinksCsvAsync(CrmContext ctx, CancellationToken ct)
    {
        Require(ctx);
        var links = await db.CrmSheetImportLinks.AsNoTracking().OrderBy(l => l.Kind).ThenBy(l => l.Sheet).ThenBy(l => l.Row).ToListAsync(ct);
        var sb = new StringBuilder();
        sb.AppendLine("Таблица;Лист;Строка;Старый идентификатор (ключ строки);Запись OneBase;Id в OneBase;Загрузка;Перенесено;Изменено");
        foreach (var l in links)
        {
            sb.AppendLine(string.Join(';', l.Kind == CrmSheetImportKind.Parts ? "Каталог запчастей" : "CRM", Csv(l.Sheet), l.Row.ToString(CultureInfo.InvariantCulture), Csv(l.Key),
                l.Entity, l.EntityId, l.RunId, l.CreatedAt.ToOffset(TimeSpan.FromHours(5)).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                l.UpdatedAt?.ToOffset(TimeSpan.FromHours(5)).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? ""));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Csv(string value) => value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    private static void Require(CrmContext ctx)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Загрузку из Google-таблиц проводит руководитель продаж (право «CRM: управление»).");
        }
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    private static async Task<byte[]> ReadAllAsync(Stream content, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                throw new FieldValidationException($"Файл больше {MaxBytes / 1024 / 1024} МБ.");
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            throw new FieldValidationException("Файл пустой.");
        }

        return buffer.ToArray();
    }
}

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Одна загрузка выгрузки (предпросмотр или запись): состояние базы и сопоставлений «строка → запись», разделы с подсчётом и списки для
/// отчёта. Предпросмотр и запись идут одним и тем же кодом; в предпросмотре новые записи создаются только в памяти и в базу не попадают,
/// существующие не меняются.
/// </summary>
internal sealed partial class SheetsImportSession
{
    private readonly IAppDbContext db;
    private readonly ProcurementStockLedger stock;
    private readonly CrmContext ctx;
    private readonly bool apply;
    private readonly CrmSheetImportKind kind;
    private readonly DateTimeOffset now;

    private readonly Dictionary<(string Sheet, string Key), CrmSheetImportLink> links = [];
    private readonly Dictionary<(string Sheet, string Entity, int Row), CrmSheetImportLink> linksByRow = [];
    private readonly HashSet<Guid> seen = [];
    private readonly HashSet<string> sheetsRead = new(StringComparer.Ordinal);
    private readonly List<Section> sections = [];

    public SheetsImportSession(IAppDbContext db, ProcurementStockLedger stock, CrmContext ctx, CrmSheetImportKind kind, bool apply, DateTimeOffset now)
    {
        this.db = db;
        this.stock = stock;
        this.ctx = ctx;
        this.kind = kind;
        this.apply = apply;
        this.now = now;
        Today = DateOnly.FromDateTime(now.UtcDateTime.AddHours(5));
    }

    /// <summary>Запись загрузки: у новых сопоставлений — RunId.</summary>
    public Guid RunId { get; } = Guid.CreateVersion7();

    public DateOnly Today { get; }

    public List<SheetsImportIssue> Errors { get; } = [];
    public List<SheetsImportIssue> Duplicates { get; } = [];
    public List<SheetsImportIssue> Unmatched { get; } = [];
    public List<SheetsImportIssue> Missing { get; } = [];
    public List<SheetsImportIssue> Warnings { get; } = [];
    public List<SheetsImportIssue> Notes { get; } = [];
    public List<SheetsImportStockLine> StockLines { get; } = [];

    /// <summary>Сколько клиентов, продаж, записей сервиса и товаров склада найдено в файле.</summary>
    public int ClientsFound { get; private set; }
    public int SalesFound { get; private set; }
    public int RepairsFound { get; private set; }
    public int ProductsFound { get; private set; }

    public IReadOnlyList<SheetsImportSection> Sections =>
        sections.Select(s => new SheetsImportSection(s.Code, s.Title, s.Sheet, s.Rows, s.New, s.Changed, s.Same, s.Matched, s.Skipped)).ToList();

    public async Task LoadLinksAsync(CancellationToken ct)
    {
        foreach (var link in await db.CrmSheetImportLinks.Where(l => l.Kind == kind).ToListAsync(ct))
        {
            links[(link.Sheet, link.Key)] = link;
            linksByRow.TryAdd((link.Sheet, link.Entity, link.Row), link);
        }
    }

    // ---------- Разделы ----------

    private sealed class Section(string code, string title, string sheet)
    {
        public string Code { get; } = code;
        public string Title { get; } = title;
        public string Sheet { get; } = sheet;
        public int Rows { get; set; }
        public int New { get; set; }
        public int Changed { get; set; }
        public int Same { get; set; }
        public int Matched { get; set; }
        public int Skipped { get; set; }
    }

    private Section Open(string code, string title, string sheet)
    {
        var section = new Section(code, title, sheet);
        sections.Add(section);
        sheetsRead.Add(sheet);
        return section;
    }

    // ---------- Строки и сопоставления ----------

    private enum Act
    {
        New,
        Changed,
        Same,
    }

    /// <summary>Строка листа к загрузке: номер, старый идентификатор (с номером повтора), отпечаток значений, разобранные данные.</summary>
    private sealed record Line<T>(int Row, string Key, string Hash, T Data);

    /// <summary>
    /// Ключи строк: одинаковые строки одного листа (две одинаковые отгрузки за день) — разные записи, «ключ», «ключ#2», «ключ#3» по порядку.
    /// </summary>
    private static List<Line<T>> Keyed<T>(IEnumerable<(int Row, string Key, string Hash, T Data)> rows)
    {
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<Line<T>>();
        foreach (var (row, key, hash, data) in rows)
        {
            var n = count[key] = count.GetValueOrDefault(key) + 1;
            result.Add(new Line<T>(row, n == 1 ? key : $"{key}#{n}", hash, data));
        }

        return result;
    }

    /// <summary>
    /// Что со строкой: сопоставление есть — без изменений или исправление (другой отпечаток); нет, но на том же месте листа стояла строка, которой
    /// в файле больше нет, — это она же, исправленная (связь переходит на новый ключ); иначе — новая.
    /// </summary>
    private (Act Act, CrmSheetImportLink? Link) Match<T>(string sheet, string entity, Line<T> line, HashSet<string> keys)
    {
        if (links.TryGetValue((sheet, line.Key), out var link) && link.Entity == entity)
        {
            seen.Add(link.Id);
            return (link.Hash == line.Hash ? Act.Same : Act.Changed, link);
        }

        if (linksByRow.TryGetValue((sheet, entity, line.Row), out var old) && !seen.Contains(old.Id) && !keys.Contains(old.Key))
        {
            seen.Add(old.Id);
            return (Act.Changed, old);
        }

        return (Act.New, null);
    }

    /// <summary>Новое сопоставление (только при записи).</summary>
    private void Link(string sheet, string key, int row, string entity, Guid id, string hash)
    {
        if (!apply)
        {
            return;
        }

        var link = new CrmSheetImportLink { Kind = kind, Sheet = sheet, Key = key, Row = row, Entity = entity, EntityId = id, Hash = hash, RunId = RunId, CreatedAt = now };
        db.CrmSheetImportLinks.Add(link);
        links[(sheet, key)] = link;
        seen.Add(link.Id);
    }

    /// <summary>Сопоставление после исправления или повторной загрузки: новый ключ, номер строки, отпечаток (только при записи).</summary>
    private void Relink<T>(CrmSheetImportLink link, Line<T> line)
    {
        if (!apply || (link.Key == line.Key && link.Hash == line.Hash && link.Row == line.Row))
        {
            return;
        }

        if (link.Key != line.Key)
        {
            links.Remove((link.Sheet, link.Key));
            link.Key = line.Key;
            links[(link.Sheet, link.Key)] = link;
        }

        link.Row = line.Row;
        if (link.Hash != line.Hash)
        {
            link.Hash = line.Hash;
            link.RunId = RunId;
        }

        link.UpdatedAt = now;
    }

    /// <summary>
    /// Строки, перенесённые раньше, которых в файле больше нет (удалены в таблице или на их месте другие): в отчёт, в OneBase они остаются.
    /// Свои «производные» оплаты (отметки «Оплачено», розница) отменяются — их основание в таблице исчезло.
    /// </summary>
    public async Task CollectMissingAsync(CancellationToken ct)
    {
        foreach (var link in links.Values.Where(l => !seen.Contains(l.Id) && sheetsRead.Contains(l.Sheet)).OrderBy(l => l.Sheet).ThenBy(l => l.Row))
        {
            if (link.Entity == Entities.Receipt && (link.Key.StartsWith(DerivedPaid, StringComparison.Ordinal) || link.Key.StartsWith(DerivedRetail, StringComparison.Ordinal)))
            {
                await CancelDerivedAsync(link, ct);
                continue;
            }

            Missing.Add(new SheetsImportIssue(link.Sheet, link.Row, $"{EntityTitle(link.Entity)} «{Short(link.Key)}»: строка перенесена раньше, в таблице её больше нет — запись в OneBase оставлена, проверьте."));
        }
    }

    private static string EntityTitle(string entity) => entity switch
    {
        Entities.Client => "Клиент",
        Entities.Contact => "Контакт",
        Entities.Equipment => "Машина",
        Entities.Deal => "Сделка",
        Entities.Activity => "Запись истории",
        Entities.Service => "Запись сервиса",
        Entities.Request => "Заявка на запчасти",
        Entities.Sale => "Продажа",
        Entities.Receipt => "Оплата",
        Entities.Item => "Товар",
        Entities.Stock => "Начальный остаток",
        Entities.Model => "Модель",
        _ => "Запись",
    };

    /// <summary>Ключ сопоставления для человека: части через «·», даты — ДД.ММ.ГГГГ, отпечатки (хеши) убраны.</summary>
    internal static string Short(string key)
    {
        var parts = key.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !HexPrint().IsMatch(p))
            .Select(p => DateOnly.TryParseExact(p, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? SheetGrid.Date(d) : p);
        var text = string.Join(" · ", parts);
        return text.Length > 120 ? text[..120] + "…" : text;
    }

    [GeneratedRegex("^[0-9a-f]{10,}$")]
    private static partial Regex HexPrint();

    /// <summary>Сущности сопоставлений.</summary>
    internal static class Entities
    {
        public const string Client = "client";
        public const string Contact = "contact";
        public const string Equipment = "equipment";
        public const string Deal = "deal";
        public const string Activity = "activity";
        public const string Service = "service";
        public const string Request = "request";
        public const string Sale = "sale";
        public const string Receipt = "receipt";
        public const string Item = "item";
        public const string Stock = "stock";
        public const string Model = "model";
    }

    // ---------- Журнал исправлений ----------

    private static readonly JsonSerializerOptions ChangeJson = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Исправление записи загрузкой: было и стало, причина — строка листа (только при записи).</summary>
    private void Change(string entity, Guid id, Guid? clientId, string sheet, int row, object before, object after, string action = CrmChanges.Update)
    {
        var a = JsonSerializer.Serialize(before, ChangeJson);
        var b = JsonSerializer.Serialize(after, ChangeJson);
        if (!apply || a == b)
        {
            return;
        }

        db.CrmChanges.Add(new CrmChange
        {
            Entity = entity,
            EntityId = id,
            Action = action,
            ClientId = clientId,
            ActorId = ctx.UserId,
            Reason = action == CrmChanges.Cancel
                ? $"Загрузка из таблицы: основания оплаты в листе «{sheet}» (строка {row}) больше нет"
                : $"Загрузка из таблицы: строка {row} листа «{sheet}» изменена",
            Before = a,
            After = b,
        });
    }

    // ---------- Значения ----------

    private static string? Text(string value, int max)
    {
        var text = value.Trim();
        return text.Length == 0 ? null : text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    private static DateOnly? Date(string value) => CrmImportService.ParseDate(value);

    private static decimal? Number(string value) => CrmImportService.ParseNumber(value);

    private static bool Yes(string value) => TableImport.Norm(value) is "да" or "true" or "1" or "yes" or "x" or "v";

    /// <summary>Заметки «Заголовок: значение» через «; » без пустых.</summary>
    private static string? Lines(params (string Title, string? Value)[] parts)
    {
        var items = parts.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{p.Title}: {p.Value!.Trim()}").ToList();
        return items.Count == 0 ? null : string.Join("\n", items);
    }

    private static string? Join(string separator, params string?[] parts)
    {
        var items = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return items.Count == 0 ? null : string.Join(separator, items);
    }

    private static string Fmt(decimal value) => SheetGrid.Money(value);

    private static string Fmt(DateOnly value) => SheetGrid.Date(value);

    private static string Invariant(decimal? value) => value?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";

    private static string Invariant(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    /// <summary>Отметка времени по дате (полдень по Ташкенту) — для «шаг выполнен».</summary>
    private static DateTimeOffset Noon(DateOnly date) => new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(5)).ToUniversalTime();
}

using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using OneBase.Application.Abstractions;

namespace OneBase.Infrastructure.DataManager;

/// <summary>
/// Потоковое чтение .xlsx (OpenXML SAX): общие строки и стили — один раз, листы — построчно, только названные. Книга целиком в память не
/// загружается: выгрузка каталога запчастей (40 тыс. строк) читается за секунды и без сотен мегабайт объектов ClosedXML.
/// </summary>
public sealed partial class WorkbookReader : IWorkbookReader
{
    public ReportDocument Read(Stream content, string fileName, IReadOnlyCollection<string> sheets, int maxColumns = 64)
    {
        CheckExtension(fileName);
        try
        {
            using var document = SpreadsheetDocument.Open(content, false);
            var book = document.WorkbookPart ?? throw new NotSupportedException("В файле нет листов.");
            var strings = SharedStrings(book);
            var dates = DateStyles(book);
            var wanted = sheets.Select(Key).ToList();
            var found = new Dictionary<string, ReportSheet>();
            foreach (var sheet in book.Workbook.Sheets?.Elements<Sheet>() ?? [])
            {
                var key = Key(sheet.Name?.Value);
                if (!wanted.Contains(key) || found.ContainsKey(key) || sheet.Id?.Value is not { } id || book.GetPartById(id) is not WorksheetPart part)
                {
                    continue;
                }

                found[key] = ReadSheet(sheet.Name!.Value!, part, strings, dates, maxColumns);
            }

            return new ReportDocument(wanted.Where(found.ContainsKey).Select(k => found[k]).ToList());
        }
        catch (Exception ex) when (ex is not NotSupportedException)
        {
            throw new NotSupportedException("Файл не удалось прочитать: возможно, он повреждён или защищён паролем.");
        }
    }

    public IReadOnlyList<string> SheetNames(Stream content, string fileName)
    {
        CheckExtension(fileName);
        try
        {
            using var document = SpreadsheetDocument.Open(content, false);
            return (document.WorkbookPart?.Workbook.Sheets?.Elements<Sheet>() ?? []).Select(s => s.Name?.Value ?? "").Where(n => n.Length > 0).ToList();
        }
        catch (Exception ex) when (ex is not NotSupportedException)
        {
            throw new NotSupportedException("Файл не удалось прочитать: возможно, он повреждён или защищён паролем.");
        }
    }

    private static void CheckExtension(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is not (".xlsx" or ".xlsm"))
        {
            throw new NotSupportedException(extension == ".xls"
                ? "Старый формат .xls не читается: сохраните файл как .xlsx."
                : "Нужен файл Excel (.xlsx): в Google Таблицах — «Файл → Скачать → Microsoft Excel (.xlsx)».");
        }
    }

    private static string Key(string? name) => (name ?? "").Trim().ToLowerInvariant();

    private static List<string> SharedStrings(WorkbookPart book)
    {
        var list = new List<string>();
        if (book.SharedStringTablePart is not { } part)
        {
            return list;
        }

        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
            {
                list.Add(((SharedStringItem)reader.LoadCurrentElement()!).InnerText);
            }
        }

        return list;
    }

    /// <summary>Номера стилей ячеек, которые показывают дату: встроенные форматы дат и свои форматы с днём или годом.</summary>
    private static HashSet<int> DateStyles(WorkbookPart book)
    {
        var result = new HashSet<int>();
        var stylesheet = book.WorkbookStylesPart?.Stylesheet;
        if (stylesheet?.CellFormats is not { } formats)
        {
            return result;
        }

        var custom = stylesheet.NumberingFormats?.Elements<NumberingFormat>()
            .Where(f => f.NumberFormatId?.Value is not null)
            .ToDictionary(f => (int)f.NumberFormatId!.Value, f => f.FormatCode?.Value ?? "") ?? [];
        var index = 0;
        foreach (var format in formats.Elements<CellFormat>())
        {
            var id = (int)(format.NumberFormatId?.Value ?? 0);
            if (id is >= 14 and <= 17 or 22 or >= 27 and <= 36 or >= 50 and <= 58 || custom.TryGetValue(id, out var code) && IsDateFormat(code))
            {
                result.Add(index);
            }

            index++;
        }

        return result;
    }

    /// <summary>Формат даты: после удаления текста в кавычках, цветов и условий в скобках в нём есть день или год.</summary>
    public static bool IsDateFormat(string code)
    {
        var bare = Quoted().Replace(code, "");
        bare = Brackets().Replace(bare, "").ToLowerInvariant();
        return bare.Contains('d') || bare.Contains('y');
    }

    private static ReportSheet ReadSheet(string name, WorksheetPart part, List<string> strings, HashSet<int> dates, int maxColumns)
    {
        var rows = new List<IReadOnlyList<string>>();
        var totalColumns = 0;
        var truncated = false;
        using var reader = OpenXmlReader.Create(part);
        string[]? current = null;
        var nextRow = 1;
        while (reader.Read())
        {
            if (reader.ElementType == typeof(Row))
            {
                if (reader.IsStartElement)
                {
                    var index = (int)(reader.Attributes.FirstOrDefault(a => a.LocalName == "r").Value is { } r && uint.TryParse(r, out var n) ? n : (uint)nextRow);
                    while (rows.Count < index - 1)
                    {
                        rows.Add([]);
                    }

                    current = new string[maxColumns];
                    nextRow = index + 1;
                }
                else if (current is not null)
                {
                    var last = Array.FindLastIndex(current, v => !string.IsNullOrEmpty(v));
                    rows.Add(current.Take(last + 1).Select(v => v ?? "").ToArray());
                    current = null;
                }
            }
            else if (reader.ElementType == typeof(Cell) && reader.IsStartElement && current is not null)
            {
                var cell = (Cell)reader.LoadCurrentElement()!;
                var column = Column(cell.CellReference?.Value);
                if (column < 0)
                {
                    continue;
                }

                totalColumns = Math.Max(totalColumns, column + 1);
                if (column >= maxColumns)
                {
                    truncated = true;
                    continue;
                }

                current[column] = Value(cell, strings, dates);
            }
        }

        while (rows.Count > 0 && rows[^1].Count == 0)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new ReportSheet(name, rows, rows.Count, totalColumns, truncated);
    }

    /// <summary>A → 0, Z → 25, AA → 26; без ссылки — -1.</summary>
    public static int Column(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return -1;
        }

        var n = 0;
        foreach (var c in reference)
        {
            if (c is >= 'A' and <= 'Z')
            {
                n = n * 26 + (c - 'A' + 1);
            }
            else
            {
                break;
            }
        }

        return n - 1;
    }

    private static string Value(Cell cell, List<string> strings, HashSet<int> dates)
    {
        var raw = cell.CellValue?.Text;
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(raw, out var i) && i >= 0 && i < strings.Count ? strings[i].Trim() : "";
        }

        if (type == CellValues.InlineString)
        {
            return (cell.InlineString?.InnerText ?? "").Trim();
        }

        if (type == CellValues.Boolean)
        {
            return raw == "1" ? "да" : "нет";
        }

        if (type == CellValues.String || type == CellValues.Error)
        {
            return (raw ?? "").Trim();
        }

        if (type == CellValues.Date)
        {
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : (raw ?? "");
        }

        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return raw.Trim();
        }

        if (cell.StyleIndex?.Value is { } style && dates.Contains((int)style) && number is > 0 and < 2_958_466)
        {
            return DateTime.FromOADate(Math.Floor(number)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return number.ToString("0.###########", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex Brackets();
}

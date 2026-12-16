using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// Лист выгрузки: строка заголовков (ищется по первому столбцу среди первых строк) и столбцы по началу заголовка — порядок столбцов в
/// таблице может меняться, названия — нет. Номера строк — как в таблице (строка 1 — первая).
/// </summary>
internal sealed class SheetGrid
{
    private readonly IReadOnlyList<IReadOnlyList<string>> rows;
    private readonly string[] titles;

    private SheetGrid(ReportSheet sheet, int header)
    {
        Name = sheet.Name;
        rows = sheet.Rows;
        HeaderRow = header;
        titles = (header >= 1 && header <= rows.Count ? rows[header - 1] : []).Select(TableImport.Norm).ToArray();
    }

    public string Name { get; }

    /// <summary>Номер строки заголовков (с 1).</summary>
    public int HeaderRow { get; }

    public int LastRow => rows.Count;

    /// <summary>Лист с таким названием; заголовки — первая из первых <paramref name="scan"/> строк, где есть столбец <paramref name="firstTitle"/>.</summary>
    public static SheetGrid? Find(ReportDocument doc, string name, string firstTitle, int scan = 10)
    {
        var sheet = doc.Sheets.FirstOrDefault(s => string.Equals(s.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (sheet is null)
        {
            return null;
        }

        var title = TableImport.Norm(firstTitle);
        for (var i = 0; i < Math.Min(scan, sheet.Rows.Count); i++)
        {
            if (sheet.Rows[i].Any(c => TableImport.Norm(c).StartsWith(title, StringComparison.Ordinal)))
            {
                return new SheetGrid(sheet, i + 1);
            }
        }

        return new SheetGrid(sheet, 0);
    }

    /// <summary>Первый столбец не левее <paramref name="from"/>, заголовок которого начинается с <paramref name="title"/>; нет — -1.</summary>
    public int Col(string title, int from = 0)
    {
        var key = TableImport.Norm(title);
        for (var i = Math.Max(0, from); i < titles.Length; i++)
        {
            if (titles[i].StartsWith(key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Заголовок столбца как в таблице.</summary>
    public string Title(int col) => col >= 0 && HeaderRow >= 1 && col < rows[HeaderRow - 1].Count ? rows[HeaderRow - 1][col].Trim() : "";

    /// <summary>Значение ячейки (строка с 1, столбец с 0) без крайних пробелов; нет ячейки или столбца — "".</summary>
    public string Cell(int row, int col) =>
        col < 0 || row < 1 || row > rows.Count || col >= rows[row - 1].Count ? "" : (rows[row - 1][col] ?? "").Trim();

    /// <summary>Номера строк после заголовков.</summary>
    public IEnumerable<int> DataRows() => Enumerable.Range(HeaderRow + 1, Math.Max(0, rows.Count - HeaderRow));

    /// <summary>Отпечаток значений строки (SHA-1 hex): порядок важен, пробелы по краям — нет.</summary>
    public static string Hash(params string?[] values)
    {
        var text = string.Join('\u001f', values.Select(v => (v ?? "").Trim()));
        return Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static string Money(decimal value) => value.ToString("#,0.##", CultureInfo.GetCultureInfo("ru-RU")).Replace(' ', ' ');

    public static string Qty(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}

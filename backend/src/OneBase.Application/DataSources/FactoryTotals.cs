using OneBase.Application.Abstractions;
using OneBase.Application.DataManager;

namespace OneBase.Application.DataSources;

/// <summary>Итог плана «Завод» категории за месяц из листа; SourceRef — ячейка плана («12-2026 tonnajda!J16»).</summary>
public sealed record FactoryTotalValue(int Year, int Month, long CategoryId, string Category, decimal PlanKg, string SourceRef);

/// <summary>
/// Итоги плана «Завод» по стране из листа Google Sheets — чистая функция. Лист может быть отчётом с несколькими блоками («Производство»,
/// «Вторичка» в «Дашбоард СЕО»): блок находится по подписи на каждом листе заново, читаются строки блока до первой пустой или итоговой.
/// </summary>
public static class FactoryTotalsExtraction
{
    /// <summary>Итог категории на месяц: больше — опечатка (лишние нули); как в «Настройках продаж».</summary>
    public const decimal MaxKg = 100_000_000m;

    /// <summary>
    /// План категорий месяца с листа. Пустой план или 0 — у категории плана нет (строка пропускается). Категория не найдена, не число,
    /// категория дважды, заголовок столбца не тот, что при настройке (headers: столбец → заголовок) — ошибка: поле не пишется целиком.
    /// </summary>
    public static IReadOnlyList<FactoryTotalValue> Values(ReportDocument document, string sheetName, int headerRow, FactoryTotalsMapping map,
        IReadOnlyDictionary<string, string>? headers, int year, int month, DataMatcher matcher)
    {
        var sheet = ReportExtraction.Sheet(document, sheetName);
        if (map.Multiplier <= 0)
        {
            throw new DataManagerException("Множитель единиц должен быть больше нуля (кг — 1, тонны — 1000).");
        }

        var header = string.IsNullOrWhiteSpace(map.Block) ? headerRow : BlockHeader(sheet, map);
        if (header < 1 || header > sheet.Rows.Count)
        {
            throw new DataManagerException($"«{sheet.Name}»: строка заголовка {header} вне листа (строк: {sheet.Rows.Count}).");
        }

        var categoryCol = ReportExtraction.Column(sheet, header, map.CategoryColumn);
        var valueCol = ReportExtraction.Column(sheet, header, map.ValueColumn);
        if (HeaderError(sheet, header, headers) is { } changed)
        {
            throw new DataManagerException(changed);
        }

        var values = new List<FactoryTotalValue>();
        var errors = new List<string>();
        var seen = new Dictionary<long, string>();
        for (var r = header + 1; r <= sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r - 1];
            var name = ReportExtraction.Cell(row, categoryCol);
            var category = matcher.Category(name);
            if (name.Length == 0 || category.Total || ReportExtraction.IsSummary(name))
            {
                break; // блок кончился: пустая строка или «Итог» — ниже другие строки отчёта («Ретейл+Бозор», следующий блок)
            }

            var cell = $"{sheet.Name}!{DataValues.ColumnLetter(valueCol)}{r}";
            if (category.Category is not { } found)
            {
                errors.Add($"{sheet.Name}!{DataValues.ColumnLetter(categoryCol)}{r}: {category.Error}");
                continue;
            }

            var raw = ReportExtraction.Cell(row, valueCol);
            var number = DataValues.ParseNumber(raw, out var ok);
            if (!ok)
            {
                errors.Add($"{cell}: «{raw}» — не число");
                continue;
            }

            if (seen.TryGetValue(found.TypeId, out var first))
            {
                errors.Add($"{cell}: категория «{found.Name}» уже есть в блоке ({first})");
                continue;
            }

            seen[found.TypeId] = cell;
            if (number is null or 0)
            {
                continue;
            }

            var kg = Math.Round(number.Value * map.Multiplier, 3);
            if (kg is < 0 or > MaxKg)
            {
                errors.Add($"{cell}: план «{found.Name}» {raw} — должен быть от 0 до {MaxKg:N0} кг");
                continue;
            }

            values.Add(new FactoryTotalValue(year, month, found.TypeId, found.Name, kg, cell));
        }

        return errors.Count == 0
            ? values
            : throw new DataManagerException($"не записано: строк с ошибками {errors.Count} — {string.Join("; ", errors.Take(5))}");
    }

    /// <summary>
    /// Строка заголовков блока: подпись блока — отдельная ячейка (в столбце категорий, если он задан буквой), заголовки — первая строка под ней
    /// с непустой ячейкой в том же столбце. Подписи нет или их несколько — ошибка: не читаем не тот блок.
    /// </summary>
    private static int BlockHeader(ReportSheet sheet, FactoryTotalsMapping map)
    {
        var wanted = DataValues.Normalize(map.Block);
        var only = DataValues.ColumnIndex(map.CategoryColumn);
        var hits = new List<(int Row, int Col)>();
        for (var r = 1; r <= sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r - 1];
            for (var c = 0; c < row.Count; c++)
            {
                if ((only is null || only == c) && DataValues.Normalize(row[c]) == wanted)
                {
                    hits.Add((r, c));
                }
            }
        }

        if (hits.Count == 0)
        {
            var where = only is { } o ? $" в столбце {DataValues.ColumnLetter(o)}" : string.Empty;
            throw new DataManagerException($"«{sheet.Name}»: блока «{map.Block}» нет — подпись блока должна стоять{where} отдельной ячейкой над заголовками");
        }

        if (hits.Count > 1)
        {
            throw new DataManagerException($"«{sheet.Name}»: подпись «{map.Block}» встречается {hits.Count} раза " +
                                           $"({string.Join(", ", hits.Take(5).Select(h => $"{DataValues.ColumnLetter(h.Col)}{h.Row}"))}) — какой блок читать, непонятно");
        }

        var (start, column) = hits[0];
        for (var r = start + 1; r <= sheet.Rows.Count; r++)
        {
            if (ReportExtraction.Cell(sheet.Rows[r - 1], column).Length > 0)
            {
                return r;
            }
        }

        throw new DataManagerException($"«{sheet.Name}»: под подписью «{map.Block}» нет строки заголовков");
    }

    /// <summary>Заголовки столбцов против снимка настройки (столбец → заголовок): столбец съехал или переименован — текст ошибки.</summary>
    private static string? HeaderError(ReportSheet sheet, int header, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is not { Count: > 0 })
        {
            return null;
        }

        var row = sheet.Rows[header - 1];
        var problems = new List<string>();
        foreach (var (column, saved) in headers)
        {
            var now = DataValues.ColumnIndex(column) is { } index
                ? ReportExtraction.Cell(row, index)
                : row.FirstOrDefault(h => DataValues.Normalize(h) == DataValues.Normalize(column))?.Trim() ?? string.Empty;
            if (DataValues.Normalize(now) != DataValues.Normalize(saved))
            {
                problems.Add($"в столбце {column} строки {header} теперь «{now}», а при настройке был «{saved}»");
            }
        }

        return problems.Count == 0
            ? null
            : $"«{sheet.Name}»: структура блока изменилась — {string.Join("; ", problems)}. Ничего не записано: поправьте таблицу или привязку";
    }
}

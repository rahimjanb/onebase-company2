namespace OneBase.Application.Abstractions;

/// <summary>
/// Потоковое чтение книги Excel (.xlsx): только названные листы, все строки, без загрузки книги целиком — для импорта выгрузки таблиц
/// Google (25 листов, каталог запчастей — 40 тыс. строк). Значения — как у <see cref="IReportReader"/>: числа в инвариантной записи,
/// даты ГГГГ-ММ-ДД, логические — «да» / «нет», остальное — текст ячейки (формулы — их вычисленное значение из файла).
/// </summary>
public interface IWorkbookReader
{
    /// <summary>
    /// Листы — в порядке <paramref name="sheets"/> (сравнение названий без регистра и крайних пробелов); листа нет в книге — его нет и в
    /// ответе. Rows[0] — строка 1 листа; столбцов не больше <paramref name="maxColumns"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">Не .xlsx, файл повреждён или защищён паролем — текст для пользователя.</exception>
    ReportDocument Read(Stream content, string fileName, IReadOnlyCollection<string> sheets, int maxColumns = 64);

    /// <summary>Названия всех листов книги по порядку.</summary>
    /// <exception cref="NotSupportedException">Не .xlsx, файл повреждён или защищён паролем.</exception>
    IReadOnlyList<string> SheetNames(Stream content, string fileName);
}

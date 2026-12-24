namespace OneBase.Application.Abstractions;

/// <summary>Слово PDF: текст, левый край и базовая линия, в пунктах от левого нижнего угла страницы (y растёт вверх).</summary>
public sealed record PdfTextWord(string Text, double X, double Y);

/// <summary>Страница PDF: номер (с 1) и слова.</summary>
public sealed record PdfTextPage(int Number, IReadOnlyList<PdfTextWord> Words);

/// <summary>
/// Слова PDF по страницам — для разбора документов с таблицей (инвойсы и предложения поставщиков). Читаются только байты файла: ничего
/// не исполняется и не открывается внешними программами.
/// </summary>
public interface IPdfWordReader
{
    /// <summary>
    /// Слова всех страниц. FieldValidationException (сообщение — для сотрудника): не PDF, защищён паролем, повреждён, больше maxPages
    /// страниц или в нём нет текста (скан, фото).
    /// </summary>
    IReadOnlyList<PdfTextPage> Read(byte[] pdf, int maxPages);
}

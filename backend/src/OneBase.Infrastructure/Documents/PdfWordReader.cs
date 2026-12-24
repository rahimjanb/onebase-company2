using System.Text;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace OneBase.Infrastructure.Documents;

/// <summary>
/// Слова PDF через PdfPig: текст, левый край и базовая линия первой буквы (по ней слова одной строки таблицы совпадают, даже если у букв
/// разные выносные элементы). Проверяется, что это PDF (сигнатура «%PDF-» в первом килобайте), а не что-то с расширением .pdf.
/// </summary>
public sealed class PdfWordReader : IPdfWordReader
{
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("%PDF-");

    public IReadOnlyList<PdfTextPage> Read(byte[] pdf, int maxPages)
    {
        if (pdf.AsSpan(0, Math.Min(pdf.Length, 1024)).IndexOf(Signature) < 0)
        {
            throw new FieldValidationException("Это не PDF. Загрузите инвойс поставщика в PDF.");
        }

        try
        {
            using var document = PdfDocument.Open(pdf);
            if (document.NumberOfPages > maxPages)
            {
                throw new FieldValidationException($"В PDF {document.NumberOfPages} страниц — распознаются инвойсы до {maxPages} страниц.");
            }

            var pages = new List<PdfTextPage>(document.NumberOfPages);
            foreach (var page in document.GetPages())
            {
                var words = page.GetWords()
                    .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                    .Select(w => new PdfTextWord(w.Text.Trim(), Math.Round(w.BoundingBox.Left, 1),
                        Math.Round(w.Letters.Count > 0 ? w.Letters[0].StartBaseLine.Y : w.BoundingBox.Bottom, 1)))
                    .ToList();
                pages.Add(new PdfTextPage(page.Number, words));
            }

            return pages.Any(p => p.Words.Count > 0)
                ? pages
                : throw new FieldValidationException("В PDF нет текста — похоже на скан или фото. Нужен PDF, который прислал поставщик (сохранённый из его программы).");
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new FieldValidationException("PDF защищён паролем — снимите защиту и загрузите снова.");
        }
        catch (Exception e) when (e is not FieldValidationException and not OutOfMemoryException and not OperationCanceledException)
        {
            throw new FieldValidationException("PDF не читается: файл повреждён или в необычном формате.");
        }
    }
}

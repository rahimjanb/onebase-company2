using ClosedXML.Excel;
using OneBase.Application.Crm;

namespace OneBase.Infrastructure.Reports;

/// <summary>
/// Накладная по продаже в Excel — по бланку «Накладной лист»: «№ … от …», реквизиты «Поставщик» / «Покупатель» (адрес, ИНН, Р/С, МФО),
/// таблица «№ · Наименование товаров (услуг) · Ед изм · Количество · Цена с НДС · Сумма с НДС · Стоимость поставки» со строкой номеров
/// колонок и «Итого», «Всего к оплате» (цифрами и прописью), подписи «Товар отпустил» / «Товар продал» и «Получил товар». Числа — числами
/// (их можно править и считать); пустые реквизиты — пустые клетки, их заполняют от руки. Печать — A4 альбомная в ширину страницы.
/// </summary>
public static class CrmWaybillWorkbook
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // Колонки бланка: № | наименование (2 клетки) | ед. | количество | цена | сумма (2 клетки) | стоимость поставки. Реквизиты сторон — поверх
    // тех же колонок: подписи A–B и F–G, значения C–E и H–I.
    private const int Columns = 9;
    private static readonly double[] Widths = [5, 40, 14, 8, 14, 16, 5, 13, 18];

    private const string Quantity = "#,##0.###";
    private const string Integer = "#,##0";
    private const string Money = "#,##0.00";
    private const string Font = "Times New Roman";

    public static byte[] Write(CrmWaybill waybill)
    {
        using var workbook = new XLWorkbook();
        workbook.Properties.Title = $"Накладная {waybill.Number} от {waybill.Date:dd.MM.yyyy}";
        workbook.Properties.Author = "OneBase";
        var ws = workbook.Worksheets.Add("Накладная");
        ws.Style.Font.FontName = Font;
        ws.Style.Font.FontSize = 11;
        for (var c = 0; c < Columns; c++)
        {
            ws.Column(c + 1).Width = Widths[c];
        }

        var row = 1;
        Centered(Put(ws.Range(row, 1, row, Columns), "Накладной лист"), bold: true).Style.Font.FontSize = 12;
        row++;
        Centered(Put(ws.Range(row, 1, row, Columns), $"№ {waybill.Number}  от {waybill.Date:dd.MM.yyyy}"), bold: true);
        row += 2;

        // Реквизиты: поставщик слева, покупатель справа.
        var parties = row;
        Party(ws, row++, "Поставщик:", waybill.Supplier.Name, "Покупатель:", waybill.Buyer.Name, header: true, height: 36);
        Party(ws, row++, "Адрес:", waybill.Supplier.Address, "Адрес:", waybill.Buyer.Address, height: 42, boldValue: false);
        Party(ws, row++, "ИНН", waybill.Supplier.Inn, "ИНН", waybill.Buyer.Inn);
        Party(ws, row++, "Р/С:", waybill.Supplier.BankAccount, "Р/С:", waybill.Buyer.BankAccount);
        Party(ws, row, "МФО:", waybill.Supplier.Mfo, "МФО:", waybill.Buyer.Mfo);
        Box(ws.Range(parties, 1, row, Columns));
        row += 2;

        // Таблица позиций: шапка, строка номеров колонок, позиции, «Итого».
        var top = row;
        Header(ws, row, "№", "Наименование товаров (услуг)", "Ед изм", "Количество", "Цена с НДС", "Сумма с НДС", "Стоимость поставки");
        ws.Range(row, 1, row, Columns).Style.Font.Bold = true;
        ws.Range(row, 1, row, Columns).Style.Alignment.WrapText = true;
        ws.Row(row).Height = 36;
        row++;
        Header(ws, row, "", "1", "2", "3", "4", "5", "6");
        row++;

        var wholeMoney = waybill.Lines.All(l => l.Amount == decimal.Truncate(l.Amount) && (l.Price ?? 0) == decimal.Truncate(l.Price ?? 0));
        foreach (var line in waybill.Lines)
        {
            ws.Cell(row, 1).Value = line.No;
            Put(ws.Range(row, 2, row, 3), line.Name).Style.Alignment.WrapText = true;
            ws.Cell(row, 4).Value = line.Unit;
            ws.Cell(row, 5).Value = line.Quantity;
            if (line.Price is { } price)
            {
                ws.Cell(row, 6).Value = price;
            }

            Put(ws.Range(row, 7, row, 8), "").FirstCell().Value = line.Amount;
            ws.Cell(row, 9).Value = line.Supply;
            if (line.Name.Length > 45)
            {
                ws.Row(row).Height = 15 * Math.Min(4, (int)Math.Ceiling(line.Name.Length / 45d));
            }

            row++;
        }

        Centered(Put(ws.Range(row, 1, row, 3), "Итого"), bold: true);
        if (waybill.Quantity is { } total)
        {
            ws.Cell(row, 5).Value = total;
        }

        Put(ws.Range(row, 7, row, 8), "").FirstCell().Value = waybill.Amount;
        ws.Cell(row, 9).Value = waybill.Supply;
        ws.Range(row, 1, row, Columns).Style.Font.Bold = true;

        var table = ws.Range(top, 1, row, Columns);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        table.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        var body = top + 2;
        if (row > body)
        {
            ws.Range(body, 1, row - 1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            ws.Range(body, 4, row - 1, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        }

        ws.Range(body, 5, row, Columns).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        ws.Range(body, 5, row, 5).Style.NumberFormat.Format = Quantity;
        ws.Range(body, 6, row, 8).Style.NumberFormat.Format = wholeMoney ? Integer : Money;
        ws.Range(body, 9, row, 9).Style.NumberFormat.Format = Money;
        row += 2;

        // Всего к оплате, подписи сторон.
        Centered(Put(ws.Range(row, 1, row, 2), "Всего к оплате:"), bold: true);
        var toPay = Put(ws.Range(row, 3, row, Columns), CrmWaybillMath.ToPay(waybill.Amount));
        toPay.Style.Font.Bold = true;
        toPay.Style.Alignment.WrapText = true;
        toPay.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(row).Height = 30;
        row++;

        Sign(ws, row, "Товар отпустил:", null, "Получил товар: ______________________________");
        ws.Range(row, 6, row, Columns).Style.Font.Bold = true;
        row++;
        Sign(ws, row, "Товар продал:", waybill.Seller, "ФИО  (подпись покупателя или уполномоченного представителя)");
        var hint = ws.Range(row, 6, row, Columns);
        hint.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        hint.Style.Alignment.WrapText = true;

        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.Margins.Left = ws.PageSetup.Margins.Right = 0.4;
        ws.PageSetup.Margins.Top = ws.PageSetup.Margins.Bottom = 0.5;
        ws.PageSetup.PrintAreas.Add(1, 1, row, Columns);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Строка реквизитов: подпись и значение поставщика (A–B, C–E), подпись и значение покупателя (F–G, H–I).</summary>
    private static void Party(IXLWorksheet ws, int row, string label, string? value, string buyerLabel, string? buyerValue, bool header = false, double? height = null,
        bool boldValue = true)
    {
        var labels = new[] { Put(ws.Range(row, 1, row, 2), label), Put(ws.Range(row, 6, row, 7), buyerLabel) };
        var values = new[] { Put(ws.Range(row, 3, row, 5), value ?? ""), Put(ws.Range(row, 8, row, 9), buyerValue ?? "") };
        foreach (var range in labels.Concat(values))
        {
            range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            range.Style.Alignment.WrapText = true;
        }

        foreach (var range in labels)
        {
            range.Style.Font.Bold = header;
            range.Style.Alignment.Horizontal = header ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Left;
        }

        foreach (var range in values)
        {
            range.Style.Font.Bold = boldValue;
            range.Style.NumberFormat.Format = "@";
        }

        if (height is { } h)
        {
            ws.Row(row).Height = h;
        }
    }

    /// <summary>Шапка таблицы по колонкам бланка: № (A), наименование (B–C), ед. (D), количество (E), цена (F), сумма (G–H), стоимость (I).</summary>
    private static void Header(IXLWorksheet ws, int row, string no, string name, string unit, string quantity, string price, string amount, string supply)
    {
        ws.Cell(row, 1).Value = no;
        Put(ws.Range(row, 2, row, 3), name);
        ws.Cell(row, 4).Value = unit;
        ws.Cell(row, 5).Value = quantity;
        ws.Cell(row, 6).Value = price;
        Put(ws.Range(row, 7, row, 8), amount);
        ws.Cell(row, 9).Value = supply;
        ws.Range(row, 1, row, Columns).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    /// <summary>Строка подписей: подпись слева (B), линия для подписи с именем (C–E), текст справа (F–I).</summary>
    private static void Sign(IXLWorksheet ws, int row, string label, string? name, string right)
    {
        ws.Cell(row, 2).Value = label;
        ws.Cell(row, 2).Style.Font.Bold = true;
        var line = Put(ws.Range(row, 3, row, 5), name ?? "");
        line.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        line.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        Put(ws.Range(row, 6, row, Columns), right);
        ws.Range(row, 1, row, Columns).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(row).Height = 36;
    }

    /// <summary>Рамка блока реквизитов: снаружи и между клетками.</summary>
    private static void Box(IXLRange range)
    {
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
    }

    private static IXLRange Centered(IXLRange range, bool bold = false)
    {
        range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        range.Style.Font.Bold = bold;
        return range;
    }

    /// <summary>Объединить клетки и записать текст в первую.</summary>
    private static IXLRange Put(IXLRange range, string text)
    {
        range.Merge();
        range.FirstCell().Value = text;
        return range;
    }
}

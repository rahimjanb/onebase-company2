using ClosedXML.Excel;
using OneBase.Application.Crm;

namespace OneBase.Infrastructure.Reports;

/// <summary>
/// «Товары» в Excel с оформлением: остатки (лист «Остатки» и «По категориям»), план закупок по поставщикам и бланк заказа одному поставщику.
/// Числа — числами (их можно считать и фильтровать), заголовок закреплён, у таблицы — автофильтр, состояние подсвечено цветом. Себестоимость
/// и маржа — только если их видит тот, кто выгружает.
/// </summary>
public static class GoodsWorkbook
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const string Quantity = "#,##0.###";
    private const string Integer = "#,##0";
    private const string Money = "#,##0.00";
    private const string Months = "0.0";
    private const string Percent = "0.0\"%\"";
    private const string Date = "dd.MM.yyyy";

    private static readonly XLColor HeaderFill = XLColor.FromHtml("#EEF2F7");
    private static readonly XLColor GroupFill = XLColor.FromHtml("#F5F7FA");
    private static readonly XLColor Red = XLColor.FromHtml("#FDE2E1");
    private static readonly XLColor Amber = XLColor.FromHtml("#FDF1D6");
    private static readonly XLColor Gray = XLColor.FromHtml("#ECEDEF");
    private static readonly XLColor Green = XLColor.FromHtml("#E3F4E8");
    private static readonly XLColor RedText = XLColor.FromHtml("#B42318");

    public static string StatusLabel(string status) => status switch
    {
        CrmGoodsMath.Order => "Заказать сейчас",
        CrmGoodsMath.Soon => "Скоро заказать",
        CrmGoodsMath.Stale => "Залежалось",
        CrmGoodsMath.Ok => "В норме",
        _ => "Без движения",
    };

    private static XLColor? StatusFill(string status) => status switch
    {
        CrmGoodsMath.Order => Red,
        CrmGoodsMath.Soon => Amber,
        CrmGoodsMath.Stale => Gray,
        CrmGoodsMath.Ok => Green,
        _ => null,
    };

    private sealed record Col(string Title, double Width, string? Format = null);

    // ---------- Остатки ----------

    public static byte[] WriteStock(GoodsPage page)
    {
        using var workbook = New($"Остатки товаров на {page.Date:dd.MM.yyyy}");
        var ws = workbook.Worksheets.Add("Остатки");
        var info = page.FileSales is { } fs
            ? $"Расход — за {page.Months} мес. по продажам из файла ({fs.From:dd.MM.yyyy} – {fs.To:dd.MM.yyyy})"
            : $"Расход — за {page.Months} мес. по продажам 1С";
        var row = Title(ws, $"Остатки товаров на {page.Date:dd.MM.yyyy}", info + (page.BalancesMonth is { } m ? $"; остатки 1С от {m:MM.yyyy}" : "")
                                                                                  + (page.FileStock is { } f ? $"; остатки из файла на {f.Date:dd.MM.yyyy}" : ""));
        var cols = new List<Col>
        {
            new("Товар", 42), new("Код", 12), new("Артикул", 16), new("Группа", 22), new("Поставщик", 22), new("Ед.", 7),
            new("Остаток по 1С", 12, Quantity), new("Не списано в 1С", 12, Quantity), new("Фактически", 12, Quantity), new("Заказано", 11, Quantity),
            new("Себестоимость, сум", 16, Money), new("Расход в мес.", 11, Quantity), new("Хватит, мес.", 10, Months), new("Минимум", 10, Quantity),
            new("Страховой запас", 12, Quantity), new("Заказать до", 12, Date), new("Состояние", 16), new("Лишний запас, ед.", 12, Quantity),
            new("Лишний запас, сум", 16, Money),
        };
        if (page.SeesMargin)
        {
            cols.AddRange([new("Цена продажи, сум", 15, Money), new("Себестоимость ед., сум", 15, Money), new("Маржа, %", 10, Percent), new("Маржа за период, сум", 16, Integer)]);
        }

        cols.AddRange([new("Последняя продажа", 12, Date), new("Последняя закупка", 12, Date)]);
        var header = row;
        Header(ws, header, cols);
        foreach (var r in page.Items)
        {
            row++;
            var values = new List<object?>
            {
                r.Name, r.Code, r.Article, r.Group, r.Supplier, r.Unit, r.Qty, Zero(r.Unrecorded), r.Qty - r.Unrecorded, Zero(r.OnOrder), r.Value, Zero(r.PerMonth),
                r.CoverMonths, r.MinQty, Zero(r.SafetyQty), r.OrderBy, StatusLabel(r.Status), Zero(r.Excess), Zero(r.ExcessValue),
            };
            if (page.SeesMargin)
            {
                values.AddRange([r.SalePrice, r.CostPrice, r.Margin, r.MarginSum]);
            }

            values.AddRange([r.LastSale, r.LastPurchase]);
            Fill(ws, row, cols, values);
            if (StatusFill(r.Status) is { } fill)
            {
                ws.Cell(row, 17).Style.Fill.BackgroundColor = fill;
            }

            if (r.Unrecorded > 0)
            {
                ws.Cell(row, 8).Style.Font.FontColor = RedText;
            }

            if (page.SeesMargin && r.Margin is < 0)
            {
                ws.Cell(row, 22).Style.Font.FontColor = RedText;
            }
        }

        Table(ws, header, row, cols.Count);
        row += 2;
        var t = page.Totals;
        Summary(ws, ref row, "Позиций", t.Items, Integer);
        Summary(ws, ref row, "Себестоимость остатка, сум", t.Value, Money);
        Summary(ws, ref row, "Не списано в 1С, сум", t.UnrecordedValue, Money);
        Summary(ws, ref row, "Фактический склад, сум", t.Value - t.UnrecordedValue, Money);
        Summary(ws, ref row, "Лишний запас, сум", t.OverstockValue, Money);
        Summary(ws, ref row, "Заказать сейчас, позиций", t.ToOrder, Integer);

        if (page.Categories is { Count: > 0 } categories)
        {
            var cs = workbook.Worksheets.Add("По категориям");
            var crow = Title(cs, "Склад по категориям", $"На {page.Date:dd.MM.yyyy}; группы номенклатуры 1С");
            var ccols = new List<Col> { new("Группа", 40), new("Позиций", 10, Integer), new("Себестоимость, сум", 18, Money), new("Доля, %", 10, Percent), new("Не списано в 1С, сум", 18, Money) };
            var chead = crow;
            Header(cs, chead, ccols);
            foreach (var c in categories)
            {
                crow++;
                Fill(cs, crow, ccols, [c.Name, c.Items, c.Value, c.Share, Zero(c.UnrecordedValue)]);
                if (c.UnrecordedValue > 0)
                {
                    cs.Cell(crow, 5).Style.Font.FontColor = RedText;
                }
            }

            Table(cs, chead, crow, ccols.Count);
            crow++;
            cs.Cell(crow, 1).Value = "Итого";
            cs.Cell(crow, 2).Value = categories.Sum(c => c.Items);
            cs.Cell(crow, 3).Value = categories.Sum(c => c.Value);
            cs.Cell(crow, 5).Value = categories.Sum(c => c.UnrecordedValue);
            cs.Range(crow, 1, crow, ccols.Count).Style.Font.Bold = true;
            cs.Cell(crow, 2).Style.NumberFormat.Format = Integer;
            cs.Cell(crow, 3).Style.NumberFormat.Format = Money;
            cs.Cell(crow, 5).Style.NumberFormat.Format = Money;
        }

        return Save(workbook);
    }

    // ---------- План закупок ----------

    private static readonly List<Col> PlanCols =
    [
        new("Товар", 42), new("Код", 12), new("Артикул", 16), new("Ед.", 7), new("Остаток", 11, Quantity), new("Не списано в 1С", 12, Quantity),
        new("Заказано", 11, Quantity), new("Расход в мес.", 11, Quantity), new("Срок поставки, дн.", 11, Integer), new("Страховой запас", 12, Quantity),
        new("Заказать", 11, Quantity), new("В коробке", 10, Quantity), new("Коробок", 9, Integer), new("Цена", 12, Money), new("Валюта", 8),
        new("Сумма", 15, Money), new("Заказать до", 12, Date), new("Состояние", 16),
    ];

    public static byte[] WritePlan(GoodsPlan plan)
    {
        using var workbook = New($"План закупок на {plan.Date:dd.MM.yyyy}");
        var ws = workbook.Worksheets.Add("План закупок");
        var row = Title(ws, $"План закупок на {plan.Date:dd.MM.yyyy}",
            $"Закупаем на {plan.Horizon} мес. после прихода; расход — за {plan.Months} мес.; страховой запас по умолчанию — {plan.SafetyMonths:0.#} мес.; позиций — {plan.Rows}");
        var header = row;
        Header(ws, header, PlanCols);
        foreach (var g in plan.Groups)
        {
            row++;
            ws.Cell(row, 1).Value = g.Supplier;
            var range = ws.Range(row, 1, row, PlanCols.Count);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = GroupFill;
            ws.Cell(row, 16).Value = string.Join("; ", g.Totals.Select(m => $"{m.Amount:#,##0.00} {m.Currency}"));
            ws.Cell(row, 16).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            foreach (var r in g.Rows)
            {
                row++;
                Fill(ws, row, PlanCols,
                [
                    r.Name, r.Code, r.Article, r.Unit, r.Qty, Zero(r.Unrecorded), Zero(r.OnOrder), Zero(r.PerMonth), r.LeadTimeDays, Zero(r.SafetyQty), r.Need, r.PackQty,
                    r.Boxes, r.Price, r.Currency, r.Amount, r.OrderBy, StatusLabel(r.Status),
                ]);
                ws.Cell(row, 11).Style.Font.Bold = true;
                if (StatusFill(r.Status) is { } fill)
                {
                    ws.Cell(row, 18).Style.Fill.BackgroundColor = fill;
                }
            }
        }

        Table(ws, header, row, PlanCols.Count, filter: false);
        row += 2;
        foreach (var m in plan.Totals)
        {
            Summary(ws, ref row, $"Итого, {m.Currency}", m.Amount, Money);
        }

        if (plan.NoPrice > 0)
        {
            Summary(ws, ref row, "Позиций без цены", plan.NoPrice, Integer);
        }

        return Save(workbook);
    }

    /// <summary>Бланк заказа одному поставщику: № · товар · артикул · код · ед. · количество · в коробке · коробок · цена · сумма; итоги по валютам.</summary>
    public static byte[] WriteOrder(GoodsPlan plan, GoodsPlanGroup group)
    {
        using var workbook = New($"Заказ поставщику: {group.Supplier}");
        var ws = workbook.Worksheets.Add("Заказ");
        var row = Title(ws, $"Заказ поставщику: {group.Supplier}", $"Дата: {plan.Date:dd.MM.yyyy}");
        var cols = new List<Col>
        {
            new("№", 5, Integer), new("Наименование", 44), new("Артикул", 16), new("Код", 12), new("Ед.", 7), new("Количество", 12, Quantity),
            new("В коробке", 10, Quantity), new("Коробок", 9, Integer), new("Цена", 12, Money), new("Валюта", 8), new("Сумма", 15, Money),
        };
        var header = row;
        Header(ws, header, cols);
        var n = 0;
        foreach (var r in group.Rows)
        {
            row++;
            Fill(ws, row, cols, [++n, r.Name, r.Article, r.Code, r.Unit, r.Need, r.PackQty, r.Boxes, r.Price, r.Currency, r.Amount]);
        }

        Table(ws, header, row, cols.Count, filter: false);
        row++;
        foreach (var m in group.Totals)
        {
            row++;
            ws.Cell(row, 9).Value = "Итого";
            ws.Cell(row, 10).Value = m.Currency;
            ws.Cell(row, 11).Value = m.Amount;
            ws.Cell(row, 11).Style.NumberFormat.Format = Money;
            ws.Range(row, 9, row, 11).Style.Font.Bold = true;
        }

        if (group.Rows.Sum(r => r.Boxes ?? 0) is var boxes and > 0)
        {
            row++;
            ws.Cell(row, 9).Value = "Коробок";
            ws.Cell(row, 11).Value = boxes;
            ws.Cell(row, 11).Style.NumberFormat.Format = Integer;
        }

        row += 3;
        ws.Cell(row, 2).Value = "Заказал: ____________________";
        ws.Cell(row, 6).Value = "Подтвердил поставщик: ____________________";
        ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        ws.PageSetup.FitToPages(1, 0);
        return Save(workbook);
    }

    // ---------- Общее ----------

    private static XLWorkbook New(string title)
    {
        var workbook = new XLWorkbook();
        workbook.Properties.Title = title;
        workbook.Properties.Author = "OneBase";
        return workbook;
    }

    private static int Title(IXLWorksheet ws, string title, string subtitle)
    {
        ws.Style.Font.FontName = "Calibri";
        ws.Style.Font.FontSize = 10;
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 13;
        ws.Cell(2, 1).Value = subtitle;
        ws.Cell(2, 1).Style.Font.FontColor = XLColor.FromHtml("#5B6472");
        return 4;
    }

    private static void Header(IXLWorksheet ws, int row, IReadOnlyList<Col> cols)
    {
        for (var c = 0; c < cols.Count; c++)
        {
            var cell = ws.Cell(row, c + 1);
            cell.Value = cols[c].Title;
            ws.Column(c + 1).Width = cols[c].Width;
        }

        var range = ws.Range(row, 1, row, cols.Count);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = HeaderFill;
        range.Style.Alignment.WrapText = true;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        range.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        ws.Row(row).Height = 30;
        ws.SheetView.FreezeRows(row);
    }

    private static void Fill(IXLWorksheet ws, int row, IReadOnlyList<Col> cols, IReadOnlyList<object?> values)
    {
        for (var c = 0; c < cols.Count && c < values.Count; c++)
        {
            var cell = ws.Cell(row, c + 1);
            switch (values[c])
            {
                case null:
                    break;
                case string s:
                    cell.Value = s;
                    break;
                case decimal d:
                    cell.Value = d;
                    break;
                case int i:
                    cell.Value = i;
                    break;
                case DateOnly date:
                    cell.Value = date.ToDateTime(TimeOnly.MinValue);
                    break;
                default:
                    cell.Value = values[c]!.ToString();
                    break;
            }

            if (cols[c].Format is { } format)
            {
                cell.Style.NumberFormat.Format = format;
            }
        }
    }

    private static void Table(IXLWorksheet ws, int header, int last, int columns, bool filter = true)
    {
        if (last > header)
        {
            ws.Range(header + 1, 1, last, columns).Style.Border.BottomBorder = XLBorderStyleValues.Hair;
            if (filter)
            {
                ws.Range(header, 1, last, columns).SetAutoFilter();
            }
        }

        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.SetRowsToRepeatAtTop(header, header);
    }

    private static void Summary(IXLWorksheet ws, ref int row, string label, decimal value, string format)
    {
        ws.Cell(row, 1).Value = label;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 2).Value = value;
        ws.Cell(row, 2).Style.NumberFormat.Format = format;
        row++;
    }

    private static decimal? Zero(decimal value) => value == 0 ? null : value;

    private static byte[] Save(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}

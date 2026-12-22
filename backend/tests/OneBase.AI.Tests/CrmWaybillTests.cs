using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Reports;

namespace OneBase.AI.Tests;

/// <summary>Накладная по продаже: сумма без НДС, сумма прописью, бланк Excel «Накладной лист».</summary>
public class CrmWaybillTests
{
    [Theory]
    [InlineData(0, "Ноль сумов")]
    [InlineData(1, "Один сум")]
    [InlineData(2, "Два сума")]
    [InlineData(11, "Одиннадцать сумов")]
    [InlineData(21_000, "Двадцать одна тысяча сумов")]
    [InlineData(1_234_500, "Один миллион двести тридцать четыре тысячи пятьсот сумов")]
    [InlineData(93_766_400, "Девяносто три миллиона семьсот шестьдесят шесть тысяч четыреста сумов")]
    [InlineData(2_000_000_000, "Два миллиарда сумов")]
    public void Sum_in_words_matches_the_quote(decimal value, string words) => Assert.Equal(words, CrmWaybillMath.SumInWords(value));

    [Fact]
    public void Supply_cost_is_the_amount_without_vat_to_the_tiyin()
    {
        Assert.Equal(1_000_000m, CrmWaybillMath.WithoutVat(1_120_000m, 12m));
        Assert.Equal(892.86m, CrmWaybillMath.WithoutVat(1_000m, 12m));
        Assert.Equal(1_000m, CrmWaybillMath.WithoutVat(1_000m, 0m));
        Assert.Equal("1 234 500 сум (Один миллион двести тридцать четыре тысячи пятьсот сумов)", CrmWaybillMath.ToPay(1_234_500m));
        Assert.Equal("1 500,50 сум (Одна тысяча пятьсот сумов 50 тийин)", CrmWaybillMath.ToPay(1_500.5m));
    }

    private static CrmWaybill Sample(params CrmWaybillLine[] lines) => new(
        "SL-2026-00012", new DateOnly(2026, 12, 21),
        new CrmWaybillParty("ООО «Тестовый поставщик»", "г. Ташкент, ул. Примерная, 1", "301234567", "20208000900000000001", "00999"),
        new CrmWaybillParty("ООО «Тестовый мясокомбинат»", null, "309876543", null, null),
        lines, 12m, "Анна Тестова");

    [Fact]
    public void The_workbook_follows_the_waybill_form()
    {
        var waybill = Sample(
            new CrmWaybillLine(1, "Клипса 15-7", "шт", 10_000, 56, 560_000, CrmWaybillMath.WithoutVat(560_000, 12)),
            new CrmWaybillLine(2, "Петля 25 мм", "шт", 2_000, 280, 560_000, CrmWaybillMath.WithoutVat(560_000, 12)));
        using var book = new XLWorkbook(new MemoryStream(CrmWaybillWorkbook.Write(waybill)));
        var ws = book.Worksheet("Накладная");
        var cells = ws.CellsUsed().ToDictionary(c => c.Address.ToString()!, c => c.GetString());
        string At(string text) => Assert.Single(cells, c => c.Value == text).Key;

        Assert.Equal("Накладной лист", ws.Cell("A1").GetString());
        Assert.Equal("№ SL-2026-00012  от 21.12.2026", ws.Cell("A2").GetString());

        // Реквизиты: поставщик — C, покупатель — H; пустое у покупателя — пустые клетки.
        var supplierRow = ws.Cell(At("Поставщик:")).Address.RowNumber;
        Assert.Equal("ООО «Тестовый поставщик»", ws.Cell(supplierRow, 3).GetString());
        Assert.Equal("ООО «Тестовый мясокомбинат»", ws.Cell(supplierRow, 8).GetString());
        Assert.Equal(("301234567", "309876543"), (ws.Cell(supplierRow + 2, 3).GetString(), ws.Cell(supplierRow + 2, 8).GetString()));
        Assert.Equal(("20208000900000000001", ""), (ws.Cell(supplierRow + 3, 3).GetString(), ws.Cell(supplierRow + 3, 8).GetString()));
        Assert.Equal(("00999", ""), (ws.Cell(supplierRow + 4, 3).GetString(), ws.Cell(supplierRow + 4, 8).GetString()));

        // Таблица: шапка, строка номеров колонок, позиции числами, «Итого».
        var head = ws.Cell(At("Наименование товаров (услуг)")).Address.RowNumber;
        Assert.Equal(["№", "Наименование товаров (услуг)", "Ед изм", "Количество", "Цена с НДС", "Сумма с НДС", "Стоимость поставки"],
            new[] { 1, 2, 4, 5, 6, 7, 9 }.Select(c => ws.Cell(head, c).GetString()));
        Assert.Equal(["1", "2", "3", "4", "5", "6"], new[] { 2, 4, 5, 6, 7, 9 }.Select(c => ws.Cell(head + 1, c).GetString()));
        var first = head + 2;
        Assert.Equal((1d, "Клипса 15-7", "шт", 10_000d, 56d, 560_000d, 500_000d),
            (ws.Cell(first, 1).GetDouble(), ws.Cell(first, 2).GetString(), ws.Cell(first, 4).GetString(), ws.Cell(first, 5).GetDouble(),
                ws.Cell(first, 6).GetDouble(), ws.Cell(first, 7).GetDouble(), ws.Cell(first, 9).GetDouble()));
        var total = first + 2;
        Assert.Equal(("Итого", 12_000d, 1_120_000d, 1_000_000d),
            (ws.Cell(total, 1).GetString(), ws.Cell(total, 5).GetDouble(), ws.Cell(total, 7).GetDouble(), ws.Cell(total, 9).GetDouble()));

        // Всего к оплате прописью; кто продал — на линии «Товар продал».
        var pay = ws.Cell(At("Всего к оплате:")).Address.RowNumber;
        Assert.Equal("1 120 000 сум (Один миллион сто двадцать тысяч сумов)", ws.Cell(pay, 3).GetString());
        Assert.Equal("Анна Тестова", ws.Cell(ws.Cell(At("Товар продал:")).Address.RowNumber, 3).GetString());
        Assert.Contains("Товар отпустил:", cells.Values);
        Assert.Contains("ФИО  (подпись покупателя или уполномоченного представителя)", cells.Values);
        Assert.Equal(XLPageOrientation.Landscape, ws.PageSetup.PageOrientation);
    }

    [Fact]
    public void Mixed_units_leave_the_total_quantity_empty()
    {
        var waybill = Sample(
            new CrmWaybillLine(1, "Клипса 15-7", "шт", 10_000, 56, 560_000, 500_000),
            new CrmWaybillLine(2, "Доставка", "усл", 1, null, 112_000, 100_000));
        Assert.Null(waybill.Quantity);
        Assert.Equal((672_000m, 600_000m), (waybill.Amount, waybill.Supply));
        using var book = new XLWorkbook(new MemoryStream(CrmWaybillWorkbook.Write(waybill)));
        var ws = book.Worksheet(1);
        var total = ws.CellsUsed().Single(c => c.GetString() == "Итого").Address.RowNumber;
        Assert.True(ws.Cell(total, 5).IsEmpty());
        Assert.True(ws.Cell(total - 1, 6).IsEmpty());
    }
}

/// <summary>
/// Накладная по проведённой продаже на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): реквизиты поставщика — из настроек КП,
/// покупателя — из карточки клиента и контрагента 1С с тем же ИНН (счёт в сумах), позиции по порядку, стоимость поставки без НДС, кто продал;
/// отменённая продажа накладной не даёт.
/// </summary>
public class CrmWaybillDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 21);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];

    private async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    [PostgresFact]
    public async Task The_waybill_takes_supplier_from_quote_settings_and_buyer_bank_details_from_1c()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var inn = $"30{Random.Shared.Next(1_000_000, 9_999_999)}";
        Guid itemId;
        var anna = new User { Login = $"wb-anna-{s}", FullName = $"Анна {s}" };
        var keeper = new User { Login = $"wb-keeper-{s}", FullName = $"Кладовщик {s}" };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
            db.Users.AddRange(anna, keeper);
            var settings = await db.CrmQuoteSettings.FirstOrDefaultAsync(x => x.Id == 1);
            if (settings is null)
            {
                settings = new CrmQuoteSettings();
                db.CrmQuoteSettings.Add(settings);
            }

            settings.SupplierName = "ООО «Тестовый поставщик»";
            settings.LegalAddress = "г. Ташкент, ул. Примерная, 1";
            settings.Inn = "301234567";
            settings.BankAccount = "20208000900000000001";
            settings.Mfo = "00999";
            settings.VatPercent = 12m;

            // Контрагент 1С с тем же ИНН: счёт в долларах первым, в сумах — вторым (в накладную — сумовой).
            db.OneCCounterparties.Add(new OneCCounterparty
            {
                SourceEntityType = OneCEntityTypes.Counterparty, SourceEntityId = $"cp-{s}", Name = $"Мясокомбинат {s}", Inn = inn, Address = "г. Самарканд",
                BankAccounts = """[{"account":"20208840000000000002","mfo":"00111","bank":"Банк","currency":"USD"},{"account":"20208000000000000003","mfo":"00222","bank":"Банк","currency":"UZS"}]""",
            });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(new CrmContext(anna.Id, true), default);

            var requests = scope.ServiceProvider.GetRequiredService<ProcurementRequestService>();
            var stock = scope.ServiceProvider.GetRequiredService<ProcurementStockService>();
            var ctx = await requests.ContextAsync(keeper.Id, Keeper.ToHashSet(), default);
            var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
            itemId = await stock.CreateItemAsync(ctx, new ProcurementCatalogInput($"WB-{s}", $"Клипса 15-7 {s}", category, "шт", null, null, 0), default);
            await stock.ReceiptAsync(ctx, new ProcurementStockOperationInput([new(itemId, 50_000, 40)], "Начальный остаток", "ОСВ"), default);
        }

        var annaCtx = new CrmContext(anna.Id, false);
        var client = await Crm(c => c.CreateClientAsync(annaCtx,
            new CrmClientInput($"Мясокомбинат {s}", $"ООО «Мясокомбинат {s}»", inn, null, null, null, null, null, null, null, null, null, null, null, null, null), default));
        var posted = await Crm(c => c.CreateSaleDocumentAsync(annaCtx, new CrmSaleDocumentInput(client, Today, null, null, null, null, null,
        [
            new CrmSaleLineInput(itemId, null, 10_000, null, 56, null),
            new CrmSaleLineInput(null, "Доставка", 1, "усл", null, 112_000),
        ]), default));

        var waybill = await Crm(c => c.WaybillAsync(posted.Id, default));
        Assert.Equal((posted.Number, Today, 12m), (waybill.Number, waybill.Date, waybill.VatPercent));
        Assert.Equal(new CrmWaybillParty("ООО «Тестовый поставщик»", "г. Ташкент, ул. Примерная, 1", "301234567", "20208000900000000001", "00999"), waybill.Supplier);
        Assert.Equal(new CrmWaybillParty($"ООО «Мясокомбинат {s}»", "г. Самарканд", inn, "20208000000000000003", "00222"), waybill.Buyer);
        Assert.Equal(2, waybill.Lines.Count);
        Assert.Equal((1, "шт", 10_000m, (decimal?)56m, 560_000m, 500_000m),
            (waybill.Lines[0].No, waybill.Lines[0].Unit, waybill.Lines[0].Quantity, waybill.Lines[0].Price, waybill.Lines[0].Amount, waybill.Lines[0].Supply));
        Assert.Contains("Клипса 15-7", waybill.Lines[0].Name);
        Assert.Equal(new CrmWaybillLine(2, "Доставка", "усл", 1, null, 112_000, 100_000), waybill.Lines[1]);
        Assert.Equal((672_000m, 600_000m, (decimal?)null), (waybill.Amount, waybill.Supply, waybill.Quantity));
        Assert.Equal($"Анна {s}", waybill.Seller);

        // Отменённая продажа накладной не даёт; чужой id — «не найдена».
        await Crm(async c =>
        {
            await c.CancelSaleDocumentAsync(annaCtx, posted.Id, new CrmCancelInput("Ошибка в количестве"), default);
            return 0;
        });
        var cancelled = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.WaybillAsync(posted.Id, default)));
        Assert.Contains("отменена", cancelled.Message);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => Crm(c => c.WaybillAsync(Guid.NewGuid(), default)));
    }
}

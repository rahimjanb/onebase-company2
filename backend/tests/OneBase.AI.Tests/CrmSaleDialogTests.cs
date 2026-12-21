using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Окно «Новая отгрузка» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): карточка клиента (долг, просрочка, отсрочка,
/// менеджер — тем же расчётом, что «Долги»), цена товара по умолчанию — последняя цена этого клиента, свежие остатки по товарам, сохранение
/// отгрузки целиком — правка на месте без склада или исправление продажи со сторно.
/// </summary>
public class CrmSaleDialogDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];

    private sealed record People(User Head, User Anna, User Boris, User Keeper, Guid Category, string Tag);

    private async Task<People> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
        User Person(string login, string name) => new() { Login = $"{login}-{s}", FullName = $"{name} {s}" };
        var people = new People(Person("sd-head", "Руководитель"), Person("sd-anna", "Анна"), Person("sd-boris", "Борис"), Person("sd-keeper", "Кладовщик"),
            Guid.Empty, s);
        db.Users.AddRange(people.Head, people.Anna, people.Boris, people.Keeper);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(Head(people), default);
        var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
        return people with { Category = category };
    }

    private static CrmContext Head(People p) => new(p.Head.Id, true);

    private static CrmContext Anna(People p) => new(p.Anna.Id, false);

    private static CrmContext Boris(People p) => new(p.Boris.Id, false);

    private static CrmClientInput Client(string name, int? term = null) =>
        new(name, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, term);

    private async Task<Guid> ItemAsync(People p, string name, decimal qty)
    {
        using var scope = fixture.Services.CreateScope();
        var requests = scope.ServiceProvider.GetRequiredService<ProcurementRequestService>();
        var stock = scope.ServiceProvider.GetRequiredService<ProcurementStockService>();
        var ctx = await requests.ContextAsync(p.Keeper.Id, Keeper.ToHashSet(), default);
        var sku = $"SD-{Guid.NewGuid():N}"[..12];
        var id = await stock.CreateItemAsync(ctx, new ProcurementCatalogInput(sku, name, p.Category, "шт", null, null, 0), default);
        if (qty > 0)
        {
            await stock.ReceiptAsync(ctx, new ProcurementStockOperationInput([new(id, qty, 700)], "Начальный остаток", "ОСВ"), default);
        }

        return id;
    }

    private async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    private async Task<decimal> OnHandAsync(Guid itemId)
    {
        using var scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().ProcurementStockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId).SumAsync(b => b.OnHand);
    }

    private static CrmSaleDocumentInput Sale(Guid client, DateOnly date, params CrmSaleLineInput[] lines) =>
        new(client, date, null, null, null, null, null, lines);

    [PostgresFact]
    public async Task The_client_card_shows_debt_overdue_days_term_and_manager_as_debts_do()
    {
        var p = await SeedAsync();
        var client = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Мясокомбинат {p.Tag}", 14), default));

        // Отгрузка 40 дней назад со сроком 14 дней — просрочена на 26 дней; сегодняшняя — ещё в срок. Оплата 30 000 гасит самую раннюю.
        await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(client, Today.AddDays(-40), new CrmSaleLineInput(null, "Клипса", 100, null, 1_000, null)), default));
        await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(client, Today, new CrmSaleLineInput(null, "Петля", 10, null, 5_000, null)), default));
        await Crm(c => c.CreateReceiptAsync(Anna(p), new CrmReceiptInput(client, null, Today, 30_000, "Bank", "п/п 1", null), default));

        var card = (await Crm(c => c.SaleFormAsync(client, default))).Client!;
        Assert.Equal((client, $"Мясокомбинат {p.Tag}"), (card.Id, card.Name));
        Assert.Equal((120_000m, 70_000m, 26, 14, true), (card.Debt, card.Overdue, card.DaysOverdue, card.TermDays, card.OwnTerm));
        Assert.Equal(p.Anna.Id, card.Manager!.Id);

        // Те же цифры, что в «Долгах».
        var debts = await Crm(c => c.DebtsAsync(Anna(p), new CrmDebtSearch(Search: p.Tag), default));
        var row = Assert.Single(debts.Rows);
        Assert.Equal((row.Debt, row.Overdue, row.DaysOverdue, row.TermDays), (card.Debt, card.Overdue, card.DaysOverdue, card.TermDays));

        // Новый клиент без своей отсрочки и без отгрузок: долга нет, отсрочка обычная; без клиента карточки нет.
        var fresh = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Новый цех {p.Tag}"), default));
        var empty = (await Crm(c => c.SaleFormAsync(fresh, default))).Client!;
        Assert.Equal((0m, 0m, 0, CrmService.DefaultTermDays, false), (empty.Debt, empty.Overdue, empty.DaysOverdue, empty.TermDays, empty.OwnTerm));
        Assert.Null((await Crm(c => c.SaleFormAsync(null, default))).Client);
    }

    [PostgresFact]
    public async Task The_default_price_is_the_clients_last_price_and_stock_is_refreshed_by_item()
    {
        var p = await SeedAsync();
        var clips = await ItemAsync(p, $"Клипса 15-7 {p.Tag}", 500);
        var loops = await ItemAsync(p, $"Петля 25 {p.Tag}", 40);
        var first = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Первый {p.Tag}"), default));
        var second = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Второй {p.Tag}"), default));
        await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(first, Today.AddDays(-5), new CrmSaleLineInput(clips, null, 10, null, 580, null)), default));
        await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(second, Today, new CrmSaleLineInput(clips, null, 20, null, 600, null)), default));

        // Клиент брал товар — его последняя цена; не брал или клиент не выбран — последняя по всем; товара не продавали — цены нет.
        var forFirst = await Crm(c => c.StockItemsAsync(p.Tag, 30, default, first));
        Assert.Equal(580m, forFirst.Single(i => i.Id == clips).LastPrice);
        Assert.Null(forFirst.Single(i => i.Id == loops).LastPrice);
        var forNobody = await Crm(c => c.StockItemsAsync(p.Tag, 30, default));
        Assert.Equal(600m, forNobody.Single(i => i.Id == clips).LastPrice);
        var fresh = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Третий {p.Tag}"), default));
        Assert.Equal(600m, (await Crm(c => c.StockItemsAsync(p.Tag, 30, default, fresh))).Single(i => i.Id == clips).LastPrice);

        // Свежие остатки по товарам окна: только эти товары, с учётом проданного.
        var refreshed = await Crm(c => c.StockItemsAsync(null, 30, default, null, [clips, loops]));
        Assert.Equal(new[] { (clips, 470m), (loops, 40m) }, refreshed.Select(i => (i.Id, i.Available)).OrderBy(x => x.Available == 40m));
    }

    [PostgresFact]
    public async Task Saving_the_shipment_edits_it_in_place_or_corrects_the_sale_with_stock()
    {
        var p = await SeedAsync();
        var clips = await ItemAsync(p, $"Клипса 18-9 {p.Tag}", 100);
        var loops = await ItemAsync(p, $"Петля 30 {p.Tag}", 50);
        var client = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Колбасный цех {p.Tag}", 30), default));
        var posted = await Crm(c => c.CreateSaleDocumentAsync(Anna(p),
            Sale(client, Today, new CrmSaleLineInput(clips, null, 30, null, 1_000, null), new CrmSaleLineInput(null, "Доставка", 1, "усл", 50_000, null)), default));
        Assert.Equal(70m, await OnHandAsync(clips));

        // Те же товары и количества: цена, накладная, срок оплаты и позиция без склада — на месте, номер и склад прежние, в журнале — было и стало.
        var edit = Sale(client, Today, new CrmSaleLineInput(clips, null, 30, null, 900, null), new CrmSaleLineInput(null, "Доставка до цеха", 1, "усл", 60_000, null))
            with { DueDate = Today.AddDays(45), DocumentNumber = "РТ-004512", Reason = "Скидка и доставка дороже" };
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.UpdateSaleDocumentAsync(Anna(p), posted.Id, edit with { Reason = null }, default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.UpdateSaleDocumentAsync(Boris(p), posted.Id, edit, default)));
        var same = await Crm(c => c.UpdateSaleDocumentAsync(Anna(p), posted.Id, edit, default));
        Assert.Equal((posted.Id, posted.Number, posted.FirstLineId), (same.Id, same.Number, same.FirstLineId));
        Assert.Equal(70m, await OnHandAsync(clips));
        var view = await Crm(c => c.GetSaleDocumentAsync(Anna(p), posted.Id, default));
        Assert.Equal(("Posted", 87_000m), (view.Status, view.Amount));
        Assert.Equal(("Доставка до цеха", 60_000m), (view.Lines[1].Article, view.Lines[1].Amount));
        Assert.All(view.Lines, l => Assert.Equal((Today.AddDays(45), "РТ-004512"), (l.DueDate, l.DocumentNumber)));
        Assert.All(view.Lines, l => Assert.Null(l.Manager)); // продавец не выбран — менеджер клиента
        var change = Assert.Single(view.Changes);
        Assert.Equal(("update", "Скидка и доставка дороже"), (change.Action, change.Reason));
        Assert.Equal((80_000m, 87_000m), (JsonDocument.Parse(change.Before!).RootElement.GetProperty("amount").GetDecimal(),
            JsonDocument.Parse(change.After!).RootElement.GetProperty("amount").GetDecimal()));
        Assert.Equal(87_000m, (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Debt);

        // Ничего не изменилось — в журнал ничего не пишется.
        await Crm(c => c.UpdateSaleDocumentAsync(Anna(p), posted.Id, edit with { Reason = "Повтор" }, default));
        Assert.Single((await Crm(c => c.GetSaleDocumentAsync(Anna(p), posted.Id, default))).Changes);

        // Добавили позицию со склада — исправление продажи: прежняя отменена со сторно, новая списала все позиции одной записью.
        var more = edit with { Lines = [.. edit.Lines!, new CrmSaleLineInput(loops, null, 5, null, 320, null)], Reason = "Добавили петли", ClientKey = Guid.NewGuid() };
        var corrected = await Crm(c => c.UpdateSaleDocumentAsync(Anna(p), posted.Id, more, default));
        Assert.NotEqual(posted.Id, corrected.Id);
        Assert.Equal((70m, 45m), (await OnHandAsync(clips), await OnHandAsync(loops)));
        var old = await Crm(c => c.GetSaleDocumentAsync(Anna(p), posted.Id, default));
        Assert.Equal(("Cancelled", corrected.Id), (old.Status, old.ReplacedBy!.Id));
        view = await Crm(c => c.GetSaleDocumentAsync(Anna(p), corrected.Id, default));
        Assert.Equal((3, 88_600m), (view.Lines.Count, view.Amount));
        Assert.Equal(corrected, await Crm(c => c.UpdateSaleDocumentAsync(Anna(p), posted.Id, more, default))); // повтор формы — та же продажа

        // Количество товара изменилось — тоже исправление; больше, чем на складе, — ничего не записано.
        var tooMuch = more with { Lines = [more.Lines![0] with { Quantity = 200 }, .. more.Lines!.Skip(1)], Reason = "Ошибка", ClientKey = Guid.NewGuid() };
        await Assert.ThrowsAnyAsync<Exception>(() => Crm(c => c.UpdateSaleDocumentAsync(Anna(p), corrected.Id, tooMuch, default)));
        Assert.Equal((70m, 45m), (await OnHandAsync(clips), await OnHandAsync(loops)));
        Assert.Equal("Posted", (await Crm(c => c.GetSaleDocumentAsync(Anna(p), corrected.Id, default))).Status);

        // Отменённую продажу из окна не сохранить.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.UpdateSaleDocumentAsync(Anna(p), posted.Id, edit with { ClientKey = Guid.NewGuid() }, default)));
    }
}

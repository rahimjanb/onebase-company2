using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.Procurement;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Продажа со склада на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): продажа одной операцией (строки журнала и
/// списание со склада), нехватка товара — не записывается ничего, ключ повтора — без двойного проведения, одновременные продажи — без
/// минуса, отмена с причиной возвращает товар сторно и убирает долг, исправление — отмена и новая продажа с «было → стало», оплаты —
/// отмена вместо удаления.
/// </summary>
public class CrmSaleStockDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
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
        var people = new People(Person("ss-head", "Руководитель"), Person("ss-anna", "Анна"), Person("ss-boris", "Борис"), Person("ss-keeper", "Кладовщик"),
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

    private static CrmClientInput Client(string name) =>
        new(name, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    /// <summary>Товар склада с приходом qty на склад по умолчанию (кладовщик).</summary>
    private async Task<Guid> ItemAsync(People p, string name, decimal qty)
    {
        using var scope = fixture.Services.CreateScope();
        var requests = scope.ServiceProvider.GetRequiredService<ProcurementRequestService>();
        var stock = scope.ServiceProvider.GetRequiredService<ProcurementStockService>();
        var ctx = await requests.ContextAsync(p.Keeper.Id, Keeper.ToHashSet(), default);
        var sku = $"CL-{Guid.NewGuid():N}"[..12];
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

    private static CrmSaleDocumentInput Sale(Guid client, params CrmSaleLineInput[] lines) =>
        new(client, Today, null, null, null, null, null, lines);

    [PostgresFact]
    public async Task A_sale_writes_the_journal_and_takes_goods_from_stock_in_one_operation_and_cancel_returns_them()
    {
        var p = await SeedAsync();
        var clips = await ItemAsync(p, $"Клипса 15-8 {p.Tag}", 100);
        var client = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Колбасный цех {p.Tag}"), default));

        // Позиция со склада (30 шт по 1 000) и позиция без склада (доставка): строки журнала, списание 30, долг 80 000.
        var posted = await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(client, new(clips, null, 30, null, 1_000, null), new(null, "Доставка", 1, "усл", 50_000, null)),
            default));
        Assert.StartsWith("SL-", posted.Number);
        Assert.Equal(70m, await OnHandAsync(clips));
        var card = await Crm(c => c.GetClientAsync(Anna(p), client, default));
        Assert.Equal(2, card.Sales.Sales.Count);
        Assert.Equal(80_000m, card.Sales.Debt);
        var view = await Crm(c => c.GetSaleDocumentAsync(Anna(p), posted.Id, default));
        Assert.Equal(("Posted", 80_000m, true), (view.Status, view.Amount, view.CanEdit));
        Assert.StartsWith("SHP-", view.StockNumber);
        Assert.Equal(clips, view.Lines[0].Item!.Id);
        Assert.Equal(("шт", "усл"), (view.Lines[0].Unit, view.Lines[1].Unit));

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var move = await db.ProcurementStockMovements.AsNoTracking().SingleAsync(m => m.ItemId == clips && m.Kind == ProcurementMovementKind.Sale);
            Assert.Equal((-30m, 100m, 70m), (move.Quantity, move.BalanceBefore, move.BalanceAfter));
            Assert.Equal(posted.Number, (await db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == move.DocumentId)).Reference);
        }

        // Отмена — только своим менеджером и с причиной; товар возвращается, строки уходят из журнала и долга, продажа остаётся с отметкой.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => Run(c.CancelSaleDocumentAsync(Boris(p), posted.Id, new CrmCancelInput("ошибка"), default))));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => Run(c.CancelSaleDocumentAsync(Anna(p), posted.Id, new CrmCancelInput(" "), default))));
        await Crm(c => Run(c.CancelSaleDocumentAsync(Anna(p), posted.Id, new CrmCancelInput("Клиент отказался"), default)));
        await Crm(c => Run(c.CancelSaleDocumentAsync(Anna(p), posted.Id, new CrmCancelInput("Повторное нажатие"), default)));
        Assert.Equal(100m, await OnHandAsync(clips));
        card = await Crm(c => c.GetClientAsync(Anna(p), client, default));
        Assert.Empty(card.Sales.Sales);
        Assert.Equal(0m, card.Sales.Debt);
        view = await Crm(c => c.GetSaleDocumentAsync(Anna(p), posted.Id, default));
        Assert.Equal(("Cancelled", "Клиент отказался", p.Anna.Id, false), (view.Status, view.CancelReason, view.CancelledBy!.Id, view.CanEdit));
        Assert.StartsWith("STN-", view.ReversalNumber);
        Assert.Equal(2, view.Lines.Count);
        var change = Assert.Single(view.Changes);
        Assert.Equal(("cancel", "Клиент отказался", p.Anna.Id), (change.Action, change.Reason, change.Actor!.Id));
        Assert.Equal(80_000m, JsonDocument.Parse(change.Before!).RootElement.GetProperty("amount").GetDecimal());
        Assert.Null(change.After);

        // Отменённую не исправить; удалить клиента с отменённой продажей нельзя — она в его истории.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CorrectSaleDocumentAsync(Anna(p), posted.Id,
            Sale(client, new CrmSaleLineInput(clips, null, 1, null, 1_000, null)) with { Reason = "ещё раз" }, default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => Run(c.DeleteClientAsync(Head(p), client, default))));
    }

    [PostgresFact]
    public async Task Not_enough_stock_writes_nothing_and_the_same_form_key_posts_once()
    {
        var p = await SeedAsync();
        var clips = await ItemAsync(p, $"Клипса 18-11 {p.Tag}", 10);
        var client = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Мясокомбинат {p.Tag}"), default));

        // 11 при остатке 10 — понятная ошибка, ни продажи, ни строк, ни движений; остаток не изменился.
        var error = await Assert.ThrowsAsync<FieldConflictException>(() =>
            Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(client, new(null, "Доставка", 1, null, 10_000, null), new(clips, null, 11, null, 1_000, null)), default)));
        Assert.Contains("на складе 10", error.Message);
        Assert.Equal(10m, await OnHandAsync(clips));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.False(await db.CrmSaleDocuments.AnyAsync(d => d.ClientId == client));
            Assert.False(await db.CrmSales.IgnoreQueryFilters().AnyAsync(x => x.ClientId == client));
            Assert.False(await db.ProcurementStockMovements.AnyAsync(m => m.ItemId == clips && m.Kind == ProcurementMovementKind.Sale));
        }

        // Двойное нажатие: тот же ключ формы — та же продажа, списано один раз.
        var key = Guid.NewGuid();
        var input = Sale(client, new CrmSaleLineInput(clips, null, 4, null, 1_000, null)) with { ClientKey = key };
        var first = await Crm(c => c.CreateSaleDocumentAsync(Anna(p), input, default));
        var second = await Crm(c => c.CreateSaleDocumentAsync(Anna(p), input, default));
        Assert.Equal(first, second);
        Assert.Equal(6m, await OnHandAsync(clips));

        // То же для оплаты: ключ формы — одна оплата.
        var receiptKey = Guid.NewGuid();
        var receipt = new CrmReceiptInput(client, null, Today, 4_000, "Cash", null, null, receiptKey);
        Assert.Equal(await Crm(c => c.CreateReceiptAsync(Anna(p), receipt, default)), await Crm(c => c.CreateReceiptAsync(Anna(p), receipt, default)));
        Assert.Single((await Crm(c => c.SearchReceiptsAsync(Anna(p), new CrmReceiptSearch(ClientId: client), default))).Items);
    }

    [PostgresFact]
    public async Task Simultaneous_sales_never_take_more_than_is_in_stock()
    {
        var p = await SeedAsync();
        var clips = await ItemAsync(p, $"Петля 200 {p.Tag}", 100);
        var client = await Crm(c => c.CreateClientAsync(Head(p), Client($"Цех {p.Tag}"), default));

        // Пять продаж по 30 одновременно при остатке 100: больше трёх не пройдёт, остальные — «не хватает» или «изменили одновременно»;
        // сколько прошло — столько и списано, минуса нет.
        var tasks = Enumerable.Range(0, 5).Select(_ => Task.Run(async () =>
        {
            try
            {
                await Crm(c => c.CreateSaleDocumentAsync(Head(p), Sale(client, new CrmSaleLineInput(clips, null, 30, null, 500, null)), default));
                return true;
            }
            catch (Exception e) when (e is FieldConflictException or DbUpdateException)
            {
                return false;
            }
        })).ToList();
        var done = (await Task.WhenAll(tasks)).Count(x => x);
        Assert.InRange(done, 1, 3);
        Assert.Equal(100m - 30 * done, await OnHandAsync(clips));
        Assert.Equal(done, (await Crm(c => c.GetClientAsync(Head(p), client, default))).Sales.Sales.Count);

        // Последовательно — ровно до остатка: остаток 10 — ещё 30 не продать.
        for (var i = done; i < 3; i++)
        {
            await Crm(c => c.CreateSaleDocumentAsync(Head(p), Sale(client, new CrmSaleLineInput(clips, null, 30, null, 500, null)), default));
        }

        await Assert.ThrowsAsync<FieldConflictException>(() =>
            Crm(c => c.CreateSaleDocumentAsync(Head(p), Sale(client, new CrmSaleLineInput(clips, null, 30, null, 500, null)), default)));
        Assert.Equal(10m, await OnHandAsync(clips));
    }

    [PostgresFact]
    public async Task A_correction_cancels_and_reposts_with_before_and_after_and_edits_without_stock_stay_in_place()
    {
        var p = await SeedAsync();
        var clips = await ItemAsync(p, $"Клипса 15-9 {p.Tag}", 100);
        var client = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Колбасы {p.Tag}"), default));
        var posted = await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(client, new CrmSaleLineInput(clips, null, 30, null, 1_000, null)), default));

        // Исправление количества: без причины — нельзя; с причиной — старая отменена (товар вернулся), новая списала 50.
        var corrected = Sale(client, new CrmSaleLineInput(clips, null, 50, null, 1_000, null));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CorrectSaleDocumentAsync(Anna(p), posted.Id, corrected, default)));
        var fixedSale = await Crm(c => c.CorrectSaleDocumentAsync(Anna(p), posted.Id, corrected with { Reason = "Отгрузили 50, а не 30" }, default));
        Assert.Equal(50m, await OnHandAsync(clips));
        var old = await Crm(c => c.GetSaleDocumentAsync(Anna(p), posted.Id, default));
        Assert.Equal(("Cancelled", fixedSale.Id), (old.Status, old.ReplacedBy!.Id));
        var change = Assert.Single(old.Changes);
        Assert.Equal(("correct", "Отгрузили 50, а не 30"), (change.Action, change.Reason));
        Assert.Equal((30_000m, 50_000m), (JsonDocument.Parse(change.Before!).RootElement.GetProperty("amount").GetDecimal(),
            JsonDocument.Parse(change.After!).RootElement.GetProperty("amount").GetDecimal()));
        Assert.Equal(posted.Id, (await Crm(c => c.GetSaleDocumentAsync(Anna(p), fixedSale.Id, default))).Replaces!.Id);
        Assert.Equal(50_000m, (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Debt);

        // Строка журнала: цена без смены количества — правка на месте (та же строка, склад не тронут); количество — исправление продажи.
        var line = fixedSale.FirstLineId;
        var edit = new CrmSaleInput(client, null, Today, null, 50, null, 900, null, null, null, null, null, clips, null, "Скидка 10 %");
        Assert.Equal(line, await Crm(c => c.UpdateSaleAsync(Anna(p), line, edit, default)));
        Assert.Equal(50m, await OnHandAsync(clips));
        Assert.Equal(45_000m, (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Debt);
        var newLine = await Crm(c => c.UpdateSaleAsync(Anna(p), line, edit with { Quantity = 40, Reason = "Вернули 10" }, default));
        Assert.NotEqual(line, newLine);
        Assert.Equal(60m, await OnHandAsync(clips));
        var journal = (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales;
        Assert.Equal((newLine, 40m, 36_000m), (journal.Sales.Single().Id, journal.Sales.Single().Quantity, journal.Debt));

        // Отмена отгрузки из журнала — отменяет её продажу и возвращает товар.
        await Crm(c => Run(c.CancelSaleAsync(Anna(p), newLine, new CrmCancelInput("Возврат всей партии"), default)));
        Assert.Equal(100m, await OnHandAsync(clips));
        Assert.Empty((await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Sales);
    }

    [PostgresFact]
    public async Task A_cancelled_receipt_stays_in_history_and_leaves_the_debt()
    {
        var p = await SeedAsync();
        var client = await Crm(c => c.CreateClientAsync(Anna(p), Client($"Оплаты {p.Tag}"), default));
        await Crm(c => c.CreateSaleDocumentAsync(Anna(p), Sale(client, new CrmSaleLineInput(null, "Клипса 15-8", 100, null, 1_000, null)), default));
        var receipt = await Crm(c => c.CreateReceiptAsync(Anna(p), new CrmReceiptInput(client, null, Today, 60_000, "Bank", "П/П 15", null), default));
        Assert.Equal(40_000m, (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Debt);

        // Исправление суммы — с причиной, было и стало; без изменений — ничего не пишется.
        var fixedInput = new CrmReceiptInput(client, null, Today, 70_000, "Bank", "П/П 15", null, null, "По выписке 70 000");
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => Run(c.UpdateReceiptAsync(Anna(p), receipt, fixedInput with { Reason = null }, default))));
        await Crm(c => Run(c.UpdateReceiptAsync(Anna(p), receipt, fixedInput, default)));
        await Crm(c => Run(c.UpdateReceiptAsync(Anna(p), receipt, fixedInput with { Reason = "ещё раз" }, default)));
        Assert.Equal(30_000m, (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Debt);

        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => Run(c.CancelReceiptAsync(Boris(p), receipt, new CrmCancelInput("ошибка"), default))));
        await Crm(c => Run(c.CancelReceiptAsync(Anna(p), receipt, new CrmCancelInput("Платёж вернул банк"), default)));
        Assert.Equal(100_000m, (await Crm(c => c.GetClientAsync(Anna(p), client, default))).Sales.Debt);
        Assert.Empty((await Crm(c => c.SearchReceiptsAsync(Anna(p), new CrmReceiptSearch(ClientId: client), default))).Items);

        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var kept = await db.CrmReceipts.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == receipt);
        Assert.Equal(("Платёж вернул банк", p.Anna.Id), (kept.CancelReason, kept.CancelledById));
        var changes = await db.CrmChanges.AsNoTracking().Where(c => c.EntityId == receipt).OrderBy(c => c.CreatedAt).ToListAsync();
        Assert.Equal(["update", "cancel"], changes.Select(c => c.Action));
        Assert.Equal((60_000m, 70_000m), (JsonDocument.Parse(changes[0].Before!).RootElement.GetProperty("amount").GetDecimal(),
            JsonDocument.Parse(changes[0].After!).RootElement.GetProperty("amount").GetDecimal()));
    }

    private static async Task<bool> Run(Task task)
    {
        await task;
        return true;
    }
}

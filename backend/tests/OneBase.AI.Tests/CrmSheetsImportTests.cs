using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Перенос Google-таблиц (выгрузка .xlsx) на настоящем PostgreSQL: предпросмотр ничего не пишет, запись — только того же файла, повторная
/// загрузка не задваивает, исправления в таблице — исправления в OneBase с журналом, снятая отметка «Оплачено» отменяет оплату по ней.
/// </summary>
public class CrmSheetsImportDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    /// <summary>Книга в памяти вместо файла: те же листы, что дал бы разбор .xlsx.</summary>
    internal sealed class Book(params ReportSheet[] sheets) : IWorkbookReader
    {
        public ReportDocument Read(Stream content, string fileName, IReadOnlyCollection<string> names, int maxColumns = 64) =>
            new(names.Select(n => sheets.FirstOrDefault(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase))).OfType<ReportSheet>().ToList());

        public IReadOnlyList<string> SheetNames(Stream content, string fileName) => sheets.Select(s => s.Name).ToList();
    }

    internal static ReportSheet Sheet(string name, params string[][] rows) => new(name, rows, rows.Length, rows.Max(r => r.Length), false);

    private Task<SheetsImportResult> Run(Book book, string version, CrmContext ctx, bool apply, string? hash = null) => Run(fixture, book, version, ctx, apply, hash);

    internal static async Task<SheetsImportResult> Run(DataManagerDb fixture, Book book, string version, CrmContext ctx, bool apply, string? hash = null)
    {
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = new CrmSheetsImportService(sp.GetRequiredService<OneBaseDbContext>(), book, sp.GetRequiredService<ProcurementStockLedger>(),
            sp.GetRequiredService<IProcurementNumbers>(), fixture.Clock);
        using var file = new MemoryStream(Encoding.UTF8.GetBytes(version));
        if (!apply)
        {
            return await service.PreviewAsync(ctx, file, "crm.xlsx", default);
        }

        var expected = hash ?? (await service.PreviewAsync(ctx, new MemoryStream(Encoding.UTF8.GetBytes(version)), "crm.xlsx", default)).FileHash;
        return await service.ApplyAsync(ctx, file, "crm.xlsx", expected, default);
    }

    private static Book CrmBook(string head, string comment, string paid, bool withCall) => new(
        Sheet("Клиенты",
            ["Клиент", "ИНН", "Статус", "Ответственный", "Комментарий", "Основной контакт: имя", "Основной контакт: телефон"],
            ["Мясной двор", "123456789", "Клиент", head, comment, "Иван", "+998 90 111 22 33"],
            ["Колбасный цех", "", "Лид", "", "", "", ""],
            ["мясной  двор", "", "", "", "", "", ""]),
        Sheet("Клипсы продажи",
            ["Дата", "Клиент", "Артикул", "Кол-во", "Цена продажи", "Выручка", "Дата оплаты", "Оплачено?", "Остаток к оплате", "Комментарий", "Оплачено по банку"],
            ["2026-11-01", "Мясной двор", "18-07/5", "10000", "350", "3500000", "2026-11-15", paid, "", "", "0"],
            ["2026-11-20", "Мясной двор", "18-07/5", "5000", "350", "1750000", "2026-12-20", "нет", "", "", ""],
            ["2026-11-21", "Неизвестная фирма", "18-07/5", "100", "350", "35000", "", "нет", "", "", ""],
            ["2026-11-22", "Колбасный цех", "образец", "5", "0", "0", "", "", "", "образец", ""]),
        Sheet("Клипсы оплаты",
            ["Дата оплаты", "Клиент", "Сумма", "Способ оплаты", "Комментарий"],
            ["2026-11-25", "Колбасный цех", "500000", "Наличные", "аванс"],
            ["2026-11-26", "Мясной двор", "1000000", "Наличные", ""]),
        Sheet("История",
            ["Дата", "Клиент", "Направление", "Тип события", "Что произошло", "Следующий шаг", "Срок следующего шага", "Выполнено", "Менеджер", "Источник записи"],
            withCall ? ["2026-11-02", "Мясной двор", "Клипсы", "Звонок", "Обсудили поставку", "Отправить счёт", "2026-11-05", "да", "", ""] : ["", "", "", "", "", "", "", "", "", ""],
            ["", "Мясной двор", "", "Заметка", "Запись без даты", "", "", "", "", ""],
            ["2026-11-03", "", "", "Звонок", "Звонок Ивану", "", "", "", "", ""]),
        Sheet("СТОК",
            ["Остатки по ОСВ 1С на 12.12.2026"],
            ["Категория", "Группа 1С", "Номенклатура", "Остаток", "Сумма остатка"],
            ["Клипсы", "Клипсы", "Клипса 18-07/5 тест", "100000", "20000000"],
            ["Не списано в 1С", "", "Петля старая", "10", "100"]),
        Sheet("Инструкция", ["Как пользоваться таблицей"]));

    [PostgresFact]
    public async Task Preview_writes_nothing_apply_writes_once_and_sheet_edits_become_logged_changes()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 17, 7, 0, 0, TimeSpan.Zero);
        var head = new User { Login = "sheets-head", FullName = "Руководитель Продаж" };
        var anna = new User { Login = "sheets-anna", FullName = "Анна Менеджер" };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.AddRange(head, anna);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(new CrmContext(head.Id, true), default);
            await DbSeeder.SeedProcurementAsync(db, default);
        }

        var ctx = new CrmContext(head.Id, true);
        var v1 = CrmBook(head.FullName, "Первый клиент", "да", withCall: true);

        // Только руководитель продаж (crm.manage).
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Run(v1, "v1", new CrmContext(anna.Id, false), apply: false));

        // Предпросмотр: всё посчитано, в базе ничего.
        var preview = await Run(v1, "v1", ctx, apply: false);
        Assert.False(preview.Applied);
        Assert.Null(preview.RunId);
        Assert.Equal((2, 2, 0, 1), (preview.Totals.Clients, preview.Totals.Sales, preview.Totals.Repairs, preview.Totals.Products));
        Assert.Contains(preview.Duplicates, d => d.Sheet == "Клиенты" && d.Row == 4);
        Assert.Contains(preview.Unmatched, u => u.Sheet == "Клипсы продажи" && u.Row == 4 && u.Text.Contains("Неизвестная фирма"));
        Assert.Contains(preview.Unmatched, u => u.Sheet == "История" && u.Row == 4 && u.Text.Contains("не указан клиент"));
        Assert.Equal(preview.Unmatched.Count, preview.Totals.Unmatched);
        Assert.Contains(preview.Notes, n => n.Sheet == "Клипсы продажи" && n.Row == 5);
        Assert.Contains(preview.Notes, n => n.Sheet == "Инструкция");
        Assert.Contains(preview.Warnings, w => w.Sheet == "Сделки" && w.Text.Contains("Листа нет в файле"));
        Assert.Equal((3, 2, 1), preview.Sections.Single(s => s.Code == "clients") is var c ? (c.Rows, c.New, c.Skipped) : default);
        Assert.Equal(2, preview.Sections.Single(s => s.Code == "clip-sales").New);
        Assert.Single(preview.Stock);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.False(await db.CrmClients.AnyAsync(c => c.Name == "Мясной двор"));
            Assert.False(await db.CrmSheetImportRuns.AnyAsync(r => r.Kind == CrmSheetImportKind.Crm));
            Assert.False(await db.CrmSheetImportLinks.AnyAsync(l => l.Kind == CrmSheetImportKind.Crm));
            Assert.False(await db.ProcurementItems.AnyAsync(i => i.Name == "Клипса 18-07/5 тест"));
        }

        // Запись — только того файла, что проверялся.
        await Assert.ThrowsAsync<FieldConflictException>(() => Run(v1, "v1", ctx, apply: true, hash: new string('0', 64)));

        // Запись.
        var done = await Run(v1, "v1", ctx, apply: true);
        Assert.True(done.Applied);
        Assert.NotNull(done.RunId);
        Assert.Equal(preview.Totals, done.Totals);
        Guid dvorId;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var dvor = await db.CrmClients.Include(c => c.Contacts).SingleAsync(c => c.Name == "Мясной двор");
            dvorId = dvor.Id;
            Assert.Equal(("123456789", CrmClientStatus.Active, (Guid?)head.Id), (dvor.Inn, dvor.Status, dvor.ManagerId));
            Assert.Contains("Первый клиент", dvor.Notes);
            Assert.Contains("Запись без даты", dvor.Notes);
            Assert.Equal(("Иван", "+998 90 111 22 33"), dvor.Contacts.Select(c => (c.Name, c.Phone)).Single());
            Assert.Equal(2, await db.CrmClients.CountAsync());

            var sales = await db.CrmSales.Where(x => x.ClientId == dvor.Id).OrderBy(x => x.Date).ToListAsync();
            Assert.Equal([3_500_000m, 1_750_000m], sales.Select(x => x.Amount));
            Assert.Equal([new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 20)], sales.Select(x => x.DueDate));

            var receipts = await db.CrmReceipts.Where(x => x.ClientId == dvor.Id).OrderBy(x => x.Date).ToListAsync();
            Assert.Equal([(new DateOnly(2026, 11, 1), 3_500_000m, CrmReceiptMethod.Bank), (new DateOnly(2026, 11, 26), 1_000_000m, CrmReceiptMethod.Cash)],
                receipts.Select(x => (x.Date, x.Amount, x.Method)));
            Assert.Contains("Оплачено? — да", receipts[0].Notes);
            Assert.All(receipts, x => Assert.Null(x.CancelledAt));
            Assert.Equal(500_000m, await db.CrmReceipts.Where(x => x.Client!.Name == "Колбасный цех").SumAsync(x => x.Amount));

            var call = await db.CrmActivities.SingleAsync(x => x.ClientId == dvor.Id);
            Assert.Equal((new DateOnly(2026, 11, 2), CrmActivityKind.Call), (call.Date, call.Kind));
            Assert.Contains("Обсудили поставку", call.Summary);

            var item = await db.ProcurementItems.SingleAsync(i => i.Name == "Клипса 18-07/5 тест");
            Assert.False(string.IsNullOrWhiteSpace(item.Sku));
            Assert.Equal(100_000m, await db.ProcurementStockBalances.Where(b => b.ItemId == item.Id).SumAsync(b => b.OnHand));
            Assert.False(await db.ProcurementItems.AnyAsync(i => i.Name == "Петля старая"));

            var run = await db.CrmSheetImportRuns.SingleAsync(r => r.Kind == CrmSheetImportKind.Crm);
            Assert.Equal((done.RunId!.Value, CrmSheetImportKind.Crm, head.Id), (run.Id, run.Kind, run.ActorId!.Value));
            Assert.True(await db.CrmSheetImportLinks.CountAsync(l => l.RunId == run.Id) >= 8);
        }

        // Тот же файл ещё раз: ничего нового и ничего не изменено.
        var again = await Run(v1, "v1", ctx, apply: true);
        Assert.All(again.Sections, s => Assert.Equal((s.Code, 0, 0), (s.Code, s.New, s.Changed)));
        Assert.Equal(done.Totals, again.Totals);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.Equal(2, await db.CrmClients.CountAsync());
            Assert.Equal(2, await db.CrmSales.CountAsync());
            Assert.Equal(3, await db.CrmReceipts.CountAsync());
            Assert.Equal(1, await db.CrmActivities.CountAsync());
            Assert.Equal(100_000m, await db.ProcurementStockBalances.Where(b => b.Item!.Name == "Клипса 18-07/5 тест").SumAsync(b => b.OnHand));
            Assert.Equal(2, await db.CrmSheetImportRuns.CountAsync(r => r.Kind == CrmSheetImportKind.Crm));
        }

        // В таблице поправили комментарий клиента, сняли «Оплачено» и удалили запись истории.
        var v2 = CrmBook(head.FullName, "Постоянный клиент", "нет", withCall: false);
        var check = await Run(v2, "v2", ctx, apply: false);
        Assert.Equal(1, check.Sections.Single(s => s.Code == "clients").Changed);
        Assert.Contains(check.Missing, m => m.Sheet == "История" && m.Row == 2 && m.Text.StartsWith("Запись истории «02.11.2026 · мясной двор»: строка перенесена раньше"));
        var edited = await Run(v2, "v2", ctx, apply: true);
        Assert.Equal(1, edited.Sections.Single(s => s.Code == "clients").Changed);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var dvor = await db.CrmClients.SingleAsync(c => c.Id == dvorId);
            Assert.Contains("Постоянный клиент", dvor.Notes);
            Assert.DoesNotContain("Первый клиент", dvor.Notes);
            Assert.Contains("Запись без даты", dvor.Notes);
            var changes = await db.CrmChanges.Where(x => x.EntityId == dvorId).ToListAsync();
            Assert.Contains(changes, x => x.Action == CrmChanges.Update && x.Before!.Contains("Первый клиент") && x.After!.Contains("Постоянный клиент"));

            // Отменённые оплаты в обычных запросах не видны — отмена, а не удаление.
            Assert.False(await db.CrmReceipts.AnyAsync(x => x.ClientId == dvorId && x.Amount == 3_500_000m));
            var derived = await db.CrmReceipts.IgnoreQueryFilters().SingleAsync(x => x.ClientId == dvorId && x.Amount == 3_500_000m);
            Assert.NotNull(derived.CancelledAt);
            Assert.Equal(head.Id, derived.CancelledById);
            Assert.StartsWith("Загрузка из таблицы", derived.CancelReason);
            Assert.Contains(await db.CrmChanges.Where(x => x.EntityId == derived.Id).Select(x => x.Action).ToListAsync(), a => a == CrmChanges.Cancel);

            // Долг по клипсам: продажи 5,25 млн минус оплата 1 млн (отменённая не считается).
            var paid = await db.CrmReceipts.Where(x => x.ClientId == dvorId && x.CancelledAt == null).SumAsync(x => x.Amount);
            var sold = await db.CrmSales.Where(x => x.ClientId == dvorId).SumAsync(x => x.Amount);
            Assert.Equal(4_250_000m, sold - paid);

            // Удалённая из таблицы запись истории в OneBase остаётся — только в отчёте.
            Assert.Equal(1, await db.CrmActivities.CountAsync(x => x.ClientId == dvorId));
        }

        // Вернули отметку — оплата по ней заводится снова, долг как в таблице.
        await Run(v1, "v1", ctx, apply: true);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var paid = await db.CrmReceipts.Where(x => x.ClientId == dvorId && x.CancelledAt == null).SumAsync(x => x.Amount);
            Assert.Equal(4_500_000m, paid);
        }
    }

    [PostgresFact]
    public async Task Parts_catalog_is_loaded_by_maker_model_and_article_and_loading_it_again_adds_nothing()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 17, 7, 0, 0, TimeSpan.Zero);
        var head = new User { Login = "catalog-head", FullName = "Руководитель Каталога" };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.Add(head);
            await db.SaveChangesAsync();
        }

        var ctx = new CrmContext(head.Id, true);
        string[] title = ["Производитель", "Модель", "Узел", "Поз.", "Артикул завода", "Наименование", "Наименование по-русски", "Кол-во на машину", "Тип детали", "Источник", "Комментарий"];
        var book = new Book(Sheet("Каталог запчастей",
            title,
            ["Завод Тест", "M-100", "Узел А", "1", "AB-1", "Knife", "Нож", "2", "", "", ""],
            ["Завод Тест", "M-100", "Узел А", "2", "AB-2", "Spring", "Пружина", "1", "", "", ""],
            ["Завод Тест", "M-200", "Узел Б", "1", "ab 1", "Knife", "", "1", "", "", ""],
            ["Завод Тест", "M-100", "Узел А", "1", "AB-1", "Knife", "Нож", "2", "", "", ""],
            ["Завод Тест", "", "Узел А", "3", "AB-3", "Bolt", "Болт", "4", "", "", ""]));

        var preview = await Run(book, "cat", ctx, apply: false);
        Assert.Equal("Parts", preview.Kind);
        Assert.Equal(2, preview.Totals.Products);
        Assert.Equal((2, 2, 4), (preview.Sections.Single(s => s.Code == "catalog-models").New, preview.Sections.Single(s => s.Code == "catalog-parts").New,
            preview.Sections.Single(s => s.Code == "catalog-usages").New));
        Assert.Contains(preview.Errors, e => e.Row == 6 && e.Text.Contains("не указана модель"));
        Assert.Contains(preview.Notes, n => n.Row == 5 && n.Text.Contains("повторяется"));
        using (var scope = fixture.Services.CreateScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().CrmCatalogParts.AnyAsync());
        }

        await Run(book, "cat", ctx, apply: true);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var knife = await db.CrmCatalogParts.SingleAsync(p => p.ArticleKey == "AB1");
            Assert.Equal(("AB-1", "Knife", "Нож"), (knife.Article, knife.Name, knife.NameRu));
            var usages = await db.CrmCatalogUsages.Where(u => u.PartId == knife.Id).OrderBy(u => u.Seq).ToListAsync();
            Assert.Equal(3, usages.Count);
            Assert.Equal([1, 2], usages.Where(u => u.Node == "Узел А").Select(u => u.Seq));
            Assert.Equal(2, await db.CrmCatalogModels.CountAsync());
        }

        var again = await Run(book, "cat", ctx, apply: true);
        Assert.All(again.Sections, s => Assert.Equal((s.Code, 0, 0), (s.Code, s.New, s.Changed)));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.Equal(2, await db.CrmCatalogParts.CountAsync());
            Assert.Equal(4, await db.CrmCatalogUsages.CountAsync());
        }
    }

    [PostgresFact]
    public async Task A_file_without_known_sheets_is_refused_before_anything_is_read()
    {
        var ctx = new CrmContext(fixture.AdminId, true);
        var error = await Assert.ThrowsAsync<FieldValidationException>(() => Run(new Book(Sheet("Лист1", ["a"])), "x", ctx, apply: false));
        Assert.Contains("Не узнан файл", error.Message);
    }
}

/// <summary>
/// Загрузка поверх данных, уже заведённых в OneBase. Своя база: строка этого «файла» иначе встала бы на место строки другого файла из
/// <see cref="CrmSheetsImportDbTests"/> и считалась бы его исправлением (так загрузка узнаёт переименованную в таблице строку).
/// </summary>
public class CrmSheetsImportOverExistingDataTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    /// <summary>
    /// Клиент, заведённый в OneBase до переноса (без связи с таблицей), получает контакт из таблицы новой строкой, а не правкой несуществующей
    /// (было: «affected 0 row(s)», и вся загрузка откатывалась). Так же выезд, пропавший у перенесённой заявки сервиса, добавляется заново.
    /// </summary>
    [PostgresFact]
    public async Task A_client_already_in_OneBase_gets_contacts_from_the_sheet_and_a_lost_service_visit_is_added_again()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 17, 7, 0, 0, TimeSpan.Zero);
        var head = new User { Login = "existing-head", FullName = "Руководитель Сервиса" };
        var existing = new CrmClient { Name = "Сырный дом", CreatedById = head.Id };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.Add(head);
            db.CrmClients.Add(existing);
            await db.SaveChangesAsync();
        }

        var ctx = new CrmContext(head.Id, true);
        CrmSheetsImportDbTests.Book Version(string work) => new(
            CrmSheetsImportDbTests.Sheet("Клиенты",
                ["Клиент", "Статус", "Основной контакт: должность", "Основной контакт: имя", "Основной контакт: телефон"],
                ["Сырный  дом", "Клиент", "Технолог", "Ольга", "+998 90 222 33 44"]),
            CrmSheetsImportDbTests.Sheet("Сервис журнал",
                ["№ записи", "Дата", "Клиент", "Оборудование", "Тип работ", "Инженер", "Что сделано", "Статус работ"],
                ["С-1", "2026-12-10", "Сырный дом", "", "Ремонт", "", work, "Выполнено"]));

        var first = await CrmSheetsImportDbTests.Run(fixture, Version("Заменён нож"), "existing-v1", ctx, apply: true);
        Assert.Equal((0, 1), (first.Sections.Single(s => s.Code == "clients").New, first.Sections.Single(s => s.Code == "clients").Matched));
        Assert.Equal(1, first.Sections.Single(s => s.Code == "contacts").New);
        Assert.Equal(1, first.Sections.Single(s => s.Code == "service").New);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.Equal(1, await db.CrmClients.CountAsync(c => c.Name == "Сырный дом"));
            var contact = await db.CrmContacts.SingleAsync(c => c.ClientId == existing.Id);
            Assert.Equal(("Ольга", "Технолог", true), (contact.Name, contact.Position, contact.IsPrimary));
            var ticket = await db.CrmServiceTickets.Include(t => t.Visits).SingleAsync(t => t.ClientId == existing.Id);
            db.CrmServiceVisits.Remove(Assert.Single(ticket.Visits));
            await db.SaveChangesAsync();
        }

        var second = await CrmSheetsImportDbTests.Run(fixture, Version("Заменён нож и пружина"), "existing-v2", ctx, apply: true);
        Assert.Equal(1, second.Sections.Single(s => s.Code == "service").Changed);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var ticket = await db.CrmServiceTickets.Include(t => t.Visits).SingleAsync(t => t.ClientId == existing.Id);
            Assert.Equal("Заменён нож и пружина", Assert.Single(ticket.Visits).Summary);
            Assert.Equal(1, await db.CrmContacts.CountAsync(c => c.ClientId == existing.Id));
        }
    }
}

/// <summary>Потоковое чтение .xlsx: только названные листы в заказанном порядке, значения — как у остальных загрузок.</summary>
public class WorkbookReaderTests
{
    private static MemoryStream Book()
    {
        using var book = new ClosedXML.Excel.XLWorkbook();
        var clients = book.AddWorksheet("Клиенты");
        clients.Cell("A1").Value = "Клиент";
        clients.Cell("B1").Value = "Дата";
        clients.Cell("C1").Value = "Сумма";
        clients.Cell("D1").Value = "Да?";
        clients.Cell("A2").Value = "  Мясной двор  ";
        clients.Cell("B2").Value = new DateTime(2026, 11, 15);
        clients.Cell("C2").Value = 1234.5;
        clients.Cell("D2").Value = true;
        clients.Cell("A4").Value = "через пустую строку";
        clients.Cell("F4").Value = "за пределом";
        book.AddWorksheet("Инструкция").Cell("A1").Value = "текст";
        book.AddWorksheet("СТОК").Cell("A1").Value = "Остатки";
        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void Named_sheets_are_read_in_the_asked_order_with_dates_numbers_and_flags_as_text()
    {
        var reader = new OneBase.Infrastructure.DataManager.WorkbookReader();
        Assert.Equal(["Клиенты", "Инструкция", "СТОК"], reader.SheetNames(Book(), "crm.xlsx"));

        var doc = reader.Read(Book(), "crm.xlsx", ["сток", " клиенты ", "Нет такого"], maxColumns: 4);
        Assert.Equal(["СТОК", "Клиенты"], doc.Sheets.Select(s => s.Name));
        var sheet = doc.Sheets[1];
        Assert.Equal(["Мясной двор", "2026-11-15", "1234.5", "да"], sheet.Rows[1]);
        Assert.Empty(sheet.Rows[2]);
        Assert.Equal(["через пустую строку"], sheet.Rows[3]);
        Assert.True(sheet.Truncated);
        Assert.Equal(6, sheet.TotalColumns);
    }

    [Fact]
    public void Old_and_broken_files_are_refused_with_a_reason()
    {
        var reader = new OneBase.Infrastructure.DataManager.WorkbookReader();
        Assert.Contains(".xls", Assert.Throws<NotSupportedException>(() => reader.SheetNames(Book(), "crm.xls")).Message);
        Assert.Contains("Excel", Assert.Throws<NotSupportedException>(() => reader.Read(Book(), "crm.csv", ["Клиенты"])).Message);
        Assert.Contains("повреждён", Assert.Throws<NotSupportedException>(() => reader.SheetNames(new MemoryStream([1, 2, 3]), "crm.xlsx")).Message);
    }
}

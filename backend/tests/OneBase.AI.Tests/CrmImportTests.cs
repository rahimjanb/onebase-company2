using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Разбор значений таблицы при загрузке CRM: даты, месяцы, числа, проценты, валюта, статусы, этапы, виды контакта, гарантия, справочники.</summary>
public class CrmImportRulesTests
{
    [Fact]
    public void Dates_months_numbers_and_percents_are_read_the_way_people_write_them()
    {
        Assert.Equal(new DateOnly(2025, 3, 14), CrmImportService.ParseDate("2025-03-14"));
        Assert.Equal(new DateOnly(2025, 3, 14), CrmImportService.ParseDate("14.03.2025"));
        Assert.Equal(new DateOnly(2025, 3, 4), CrmImportService.ParseDate("4/3/2025"));
        Assert.Equal(new DateOnly(2024, 4, 30), CrmImportService.ParseDate("45412"));
        Assert.Null(CrmImportService.ParseDate("вчера"));
        Assert.Null(CrmImportService.ParseDate("2019"));

        Assert.Equal(new DateOnly(2027, 3, 1), CrmImportService.ParseMonth("Март 2027"));
        Assert.Equal(new DateOnly(2025, 5, 1), CrmImportService.ParseMonth("май 25"));
        Assert.Equal(new DateOnly(2025, 3, 1), CrmImportService.ParseMonth("2025-03"));
        Assert.Equal(new DateOnly(2025, 11, 1), CrmImportService.ParseMonth("11.2025"));
        Assert.Equal(new DateOnly(2025, 3, 1), CrmImportService.ParseMonth("2025-03-14"));

        Assert.Equal(120000m, CrmImportService.ParseNumber("120 000 €"));
        Assert.Equal(1500.5m, CrmImportService.ParseNumber("1 500,50"));
        Assert.Equal(1200.5m, CrmImportService.ParseNumber("1,200.50"));
        Assert.Equal(1200.5m, CrmImportService.ParseNumber("1.200,50"));
        Assert.Equal(1200000m, CrmImportService.ParseNumber("1,200,000"));
        Assert.Equal(-5m, CrmImportService.ParseNumber("-5"));
        Assert.Equal(1250.5m, CrmImportService.ParseNumber("1 250,50 сум."));
        Assert.Equal(12500m, CrmImportService.ParseNumber("12,5 тыс."));
        Assert.Equal(3000000m, CrmImportService.ParseNumber("3 млн сум"));
        Assert.Null(CrmImportService.ParseNumber("нет"));

        Assert.Equal(23m, CrmImportService.ParsePercent("0,23"));
        Assert.Equal(23m, CrmImportService.ParsePercent("23%"));
        Assert.Equal(60m, CrmImportService.ParsePercent("60"));
        Assert.Equal(1m, CrmImportService.ParsePercent("1"));

        Assert.Equal("EUR", CrmImportService.ParseCurrency("Сумма, €"));
        Assert.Equal("USD", CrmImportService.ParseCurrency("$ 1000"));
        Assert.Equal("UZS", CrmImportService.ParseCurrency("5 000 000 сум"));
        Assert.Null(CrmImportService.ParseCurrency("1000"));
        Assert.Null(CrmImportService.ParseCurrency("Сумма"));
    }

    [Fact]
    public void Statuses_stages_and_contact_kinds_are_recognised_by_their_words()
    {
        Assert.Equal(CrmClientStatus.Active, CrmImportService.ParseStatus("Активный"));
        Assert.Equal(CrmClientStatus.Sleeping, CrmImportService.ParseStatus("неактивный"));
        Assert.Equal(CrmClientStatus.Lost, CrmImportService.ParseStatus("не работаем"));
        Assert.Equal(CrmClientStatus.Lead, CrmImportService.ParseStatus("потенциальный"));
        Assert.Equal(CrmClientStatus.Lead, CrmImportService.ParseStatus("Новый клиент"));
        Assert.Equal(CrmClientStatus.Lost, CrmImportService.ParseStatus("Бывший клиент"));
        Assert.Equal(CrmClientStatus.Active, CrmImportService.ParseStatus("Постоянный клиент"));
        Assert.Null(CrmImportService.ParseStatus("???"));

        Assert.Equal(CrmDealStage.Proposal, CrmImportService.ParseStage("КП отправлено"));
        Assert.Equal(CrmDealStage.Contract, CrmImportService.ParseStage("Договор подписан"));
        Assert.Equal(CrmDealStage.Contract, CrmImportService.ParseStage("Договор согласован"));
        Assert.Equal(CrmDealStage.Negotiation, CrmImportService.ParseStage("Согласование договора"));
        Assert.Equal(CrmDealStage.Negotiation, CrmImportService.ParseStage("Подготовка договора"));
        Assert.Equal(CrmDealStage.Proposal, CrmImportService.ParseStage("Подготовка КП"));
        Assert.Equal(CrmDealStage.Prepayment, CrmImportService.ParseStage("Ждём предоплату"));
        Assert.Equal(CrmDealStage.Shipment, CrmImportService.ParseStage("в пути"));
        Assert.Equal(CrmDealStage.Lost, CrmImportService.ParseStage("Проиграна"));
        Assert.Equal(CrmDealStage.Negotiation, CrmImportService.ParseStage("Negotiation"));
        Assert.Null(CrmImportService.ParseStage("думают"));

        Assert.Equal(CrmActivityKind.Message, CrmImportService.ParseKind("Телеграм"));
        Assert.Equal(CrmActivityKind.Call, CrmImportService.ParseKind("звонок"));
        Assert.Equal(CrmActivityKind.Visit, CrmImportService.ParseKind("выезд на завод"));
        Assert.Equal(CrmActivityKind.Note, CrmImportService.ParseKind(""));

        Assert.False(CrmImportService.ParseInUse("списан"));
        Assert.True(CrmImportService.ParseInUse(""));
    }

    [Fact]
    public void Warranty_is_a_date_or_a_term_from_installation_and_dictionary_names_ignore_abbreviations()
    {
        var installed = new DateOnly(2021, 5, 10);
        Assert.Equal(new DateOnly(2023, 5, 10), CrmImportService.ParseWarranty("24 мес", installed));
        Assert.Equal(new DateOnly(2023, 5, 10), CrmImportService.ParseWarranty("2 года", installed));
        Assert.Equal(new DateOnly(2022, 5, 10), CrmImportService.ParseWarranty("12", installed));
        Assert.Equal(new DateOnly(2024, 1, 1), CrmImportService.ParseWarranty("01.01.2024", null));
        Assert.Null(CrmImportService.ParseWarranty("24 мес", null));
        Assert.Equal(new DateOnly(2022, 5, 10), CrmImportService.ParseWarranty("1 год гарантии", installed));
        Assert.Null(CrmImportService.ParseWarranty("2027", installed));
        Assert.Null(CrmImportService.ParseWarranty("12.2026", installed));

        Assert.Equal(CrmImportService.DictionaryKey("Ташкентская обл."), CrmImportService.DictionaryKey("ташкентская область"));
        Assert.Equal(CrmImportService.DictionaryKey("г. Ташкент"), CrmImportService.DictionaryKey("город Ташкент"));
        Assert.Equal(CrmImportService.DictionaryKey("Юнусабадский р-н"), CrmImportService.DictionaryKey("Юнусабадский район"));
    }

    [Theory]
    [InlineData("Наличные", CrmReceiptMethod.Cash)]
    [InlineData("касса", CrmReceiptMethod.Cash)]
    [InlineData("Перечисление", CrmReceiptMethod.Bank)]
    [InlineData("безнал", CrmReceiptMethod.Bank)]
    [InlineData("Click", CrmReceiptMethod.Card)]
    [InlineData("пластик", CrmReceiptMethod.Card)]
    [InlineData("Взаимозачёт", CrmReceiptMethod.Offset)]
    [InlineData("возврат товара", CrmReceiptMethod.Return)]
    [InlineData("", CrmReceiptMethod.Bank)]
    public void Payment_method_is_recognised_from_words(string text, CrmReceiptMethod method) => Assert.Equal(method, CrmImportService.ParseMethod(text));

    [Theory]
    [InlineData("Новый", CrmRequestStatus.New)]
    [InlineData("КП отправлено", CrmRequestStatus.Quoted)]
    [InlineData("заказано у завода", CrmRequestStatus.Ordered)]
    [InlineData("Отгружено", CrmRequestStatus.Done)]
    [InlineData("отказ — дорого", CrmRequestStatus.Declined)]
    [InlineData("не актуально", CrmRequestStatus.Declined)]
    [InlineData("что-то", null)]
    public void Request_status_is_recognised_from_words(string text, CrmRequestStatus? status) => Assert.Equal(status, CrmImportService.ParseRequestStatus(text));

    [Fact]
    public void Sales_sheet_name_gives_the_direction()
    {
        Assert.Equal("Клипсы и петли", CrmImportService.SheetDirection("Продажи клипс 2026"));
        Assert.Equal("Клипсы и петли", CrmImportService.SheetDirection("Петли"));
        Assert.Equal("Запчасти", CrmImportService.SheetDirection("Отгрузки запчастей"));
        Assert.Equal("Курица", CrmImportService.SheetDirection("Tovuq savdo"));
        Assert.Null(CrmImportService.SheetDirection("Продажи"));
    }
}

/// <summary>Загрузка CRM из файла на настоящем PostgreSQL: проверка без сохранения, загрузка, повторная загрузка без дублей.</summary>
public class CrmImportDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed class Sheets(params ReportSheet[] sheets) : IReportReader
    {
        public IReadOnlyCollection<string> Extensions => [".xlsx"];

        public ReportDocument Read(Stream content, string fileName) => new(sheets);
    }

    private static ReportSheet Sheet(string name, params string[][] rows) => new(name, rows, rows.Length, rows.Max(r => r.Length), false);

    [PostgresFact]
    public async Task File_is_checked_then_loaded_and_loading_it_again_adds_nothing()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var inn = $"{Random.Shared.Next(100_000_000, 999_999_999)}";
        var head = new User { Login = $"imp-head-{s}", FullName = $"Руководитель {s}" };
        var anna = new User { Login = $"imp-anna-{s}", FullName = $"Анна Импорт {s}", FirstName = "Анна", LastName = $"Импорт{s}" };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.AddRange(head, anna);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(new CrmContext(head.Id, true), default);
        }

        string A = $"Мясокомбинат А {s}", B = $"Птицефабрика Б {s}", C = $"Новый клиент В {s}";
        var reader = new Sheets(
            Sheet("Клиенты",
                ["Список клиентов"],
                ["№", "Название", "ИНН", "Статус", "Направление", "Сегмент", "Область", "Менеджер", "Телефон", "Контактное лицо", "Должность", "Чьи клипсы", "Объём в месяц"],
                ["1", A, inn, "Активный", "Оборудование, Клипсы и петли", $"Цех полуфабрикатов {s}", "Ташкентская область", anna.FullName, "+998 90 000",
                    "Иван Петров", "Технолог", "ТехноКлип", "200 тыс"],
                ["2", B, "", "потенциальный", "", "", "", $"Неизвестный {s}", "", "Без Телефона", "", "", ""],
                ["", "", "", "", "", "", "", "", "", "", "", "", ""]),
            Sheet("Оборудование у клиентов",
                ["Клиент", "Производитель", "Модель", "Серийный номер", "Год", "Дата монтажа", "Гарантия"],
                [A, $"REX {s}", "RVF 760", $"SN-{s}", "2021", "2021-05-10", "24 мес"],
                [C, $"REX {s}", "RVF 327", "", "2019", "", ""],
                [A, $"REX {s}", "", "", "", "", ""]),
            Sheet("Сделки",
                ["Клиент", "Сделка", "Этап", "Сумма, $", "Комиссия", "Менеджер", "Месяц выручки", "Причина отказа"],
                [A, $"Линия {s}", "Договор подписан", "120 000", "0,23", $"Импорт{s}", "Март 2027", ""],
                [B, $"Шприц {s}", "Проиграна", "45000", "", "", "", "Цена"],
                [A, $"КП {s}", "КП отправлено", "1 500,50", "", "", "", ""]),
            Sheet("История",
                ["Дата", "Клиент", "Тип", "Комментарий", "Следующий шаг", "Срок"],
                ["2026-11-01", A, "Звонок", "Обсудили цену", "Отправить КП", "2026-11-05"],
                ["2026-12-01", A, "Встреча", "Показали линию", "Подписать договор", ""],
                ["вчера", A, "", "текст", "", ""]),
            Sheet("Прочее", ["что-то"]));

        async Task<CrmImportResult> Load(bool dryRun)
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            return await new CrmImportService(db, reader, fixture.Clock).ImportAsync(new CrmContext(head.Id, true), Stream.Null, "crm.xlsx", default, dryRun);
        }

        // Только руководитель продаж.
        using (var scope = fixture.Services.CreateScope())
        {
            var import = new CrmImportService(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>(), reader, fixture.Clock);
            await Assert.ThrowsAsync<FieldForbiddenException>(() => import.ImportAsync(new CrmContext(anna.Id, false), Stream.Null, "crm.xlsx", default));
        }

        // Проверка: всё посчитано, ничего не сохранено.
        var check = await Load(true);
        Assert.True(check.DryRun);
        Assert.Equal(["clients", "equipment", "deals", "activities"], check.Parts.Select(p => p.Kind));
        Assert.Equal([(2, 0, 0), (2, 0, 0), (3, 0, 0), (2, 0, 0)], check.Parts.Select(p => (p.Created, p.Updated, p.Skipped)));
        Assert.Equal([0, 1, 0, 1], check.Parts.Select(p => p.Errors.Count));
        Assert.Contains("Примечание ← «Объём в месяц»", check.Parts[0].Columns);
        Assert.Contains(check.Parts[0].Warnings, w => w.Contains("Без Телефона"));
        Assert.Equal(1, check.NewClients);
        Assert.Equal([$"Неизвестный {s}"], check.UnknownManagers);
        Assert.Contains($"Сегмент: Цех полуфабрикатов {s}", check.NewDictionary);
        Assert.Contains($"Производитель: REX {s}", check.NewDictionary);
        Assert.DoesNotContain(check.NewDictionary, d => d.StartsWith("Регион:") || d.StartsWith("Направление:") || d.StartsWith("Причина отказа:"));
        Assert.Equal(["Прочее"], check.IgnoredSheets);
        using (var scope = fixture.Services.CreateScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().CrmClients.AnyAsync(c => c.Name == A));
        }

        // Загрузка.
        var done = await Load(false);
        Assert.False(done.DryRun);
        Assert.Equal([(2, 0, 0), (2, 0, 0), (3, 0, 0), (2, 0, 0)], done.Parts.Select(p => (p.Created, p.Updated, p.Skipped)));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var a = await db.CrmClients.Include(c => c.Contacts).Include(c => c.Directions).ThenInclude(d => d.Direction).Include(c => c.Region)
                .SingleAsync(c => c.Name == A);
            Assert.Equal((inn, CrmClientStatus.Active, anna.Id, "ТехноКлип"), (a.Inn, a.Status, a.ManagerId, a.ClipSupplier));
            Assert.Equal("Ташкентская обл.", a.Region!.Name);
            Assert.Equal(["Клипсы и петли", "Оборудование"], a.Directions.Select(d => d.Direction!.Name).Order());
            Assert.Contains("Объём в месяц: 200 тыс", a.Notes);
            Assert.Equal(("Иван Петров", "Технолог", "+998 90 000", true), a.Contacts.Select(c => (c.Name, c.Position, c.Phone, c.IsPrimary)).Single());

            var b = await db.CrmClients.Include(c => c.Contacts).SingleAsync(c => c.Name == B);
            Assert.Equal((CrmClientStatus.Lead, (Guid?)null), (b.Status, b.ManagerId));
            Assert.Empty(b.Contacts);
            Assert.Contains("Контакт: Без Телефона", b.Notes);
            Assert.Equal(CrmClientStatus.Active, (await db.CrmClients.SingleAsync(c => c.Name == C)).Status);

            var unit = await db.CrmEquipment.SingleAsync(e => e.SerialNumber == $"SN-{s}");
            Assert.Equal((2021, new DateOnly(2021, 5, 10), new DateOnly(2023, 5, 10)), (unit.Year, unit.InstalledOn, unit.WarrantyUntil));

            var deals = await db.CrmDeals.Include(d => d.LossReason).Where(d => d.Client!.Name == A || d.Client!.Name == B).ToListAsync();
            var line = deals.Single(d => d.Title == $"Линия {s}");
            Assert.Equal((CrmDealStage.Contract, 90, 120000m, "USD", 23m, new DateOnly(2027, 3, 1), anna.Id),
                (line.Stage, line.Probability, line.Amount, line.Currency, line.CommissionPercent, line.RevenueMonth, line.ManagerId));
            // Комиссия в таблице — значит, прямой договор с заводом; без комиссии — через нас.
            Assert.Equal(CrmDealScheme.Direct, line.Scheme);
            Assert.Equal(CrmDealScheme.ThroughUs, deals.Single(d => d.Title == $"КП {s}").Scheme);
            var lost = deals.Single(d => d.Title == $"Шприц {s}");
            Assert.Equal((CrmDealStage.Lost, "Цена", new DateOnly(2026, 12, 10)), (lost.Stage, lost.LossReason!.Name, lost.ClosedOn));
            Assert.Equal((CrmDealStage.Proposal, 1500.5m), deals.Where(d => d.Title == $"КП {s}").Select(d => (d.Stage, d.Amount)).Single());

            var history = await db.CrmActivities.Where(x => x.Client!.Name == A).OrderBy(x => x.Date).ToListAsync();
            Assert.Equal([CrmActivityKind.Call, CrmActivityKind.Meeting], history.Select(x => x.Kind));
            Assert.NotNull(history[0].NextStepDoneAt);
            Assert.Equal(((DateTimeOffset?)null, new DateOnly(2026, 12, 8)), (history[1].NextStepDoneAt, history[1].NextStepDue));
            Assert.All(history, x => Assert.Equal(head.Id, x.AuthorId));
        }

        // Повторная загрузка того же файла: ничего нового, клиенты не дополняются — всё уже заполнено.
        var again = await Load(false);
        Assert.Equal([(0, 0, 2), (0, 0, 2), (0, 0, 3), (0, 0, 2)], again.Parts.Select(p => (p.Created, p.Updated, p.Skipped)));
        Assert.Equal(0, again.NewClients);
        Assert.Empty(again.NewDictionary);
    }

    [PostgresFact]
    public async Task Sheets_without_telling_names_are_recognised_by_their_columns_and_equal_rows_are_separate_records()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var head = new User { Login = $"imp2-head-{s}", FullName = $"Руководитель 2 {s}" };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.Add(head);
            await db.SaveChangesAsync();
        }

        var d = $"Колбасный цех Г {s}";
        string[][] clients = [["Клиент", "ИНН", "Статус", "Телефон"], [d, "", "Новый клиент", "+998 91 000"]];
        var reader = new Sheets(
            // «Статус» подошёл бы и этапу сделки — но своих столбцов у клиентов больше. Лист обрезан читалкой — предупреждение.
            new ReportSheet("Лист1", clients, 30000, 4, true),
            // «Оборудование» — и модель аппарата, но этап и сумма — сделки. Две одинаковые строки — два заказа.
            Sheet("Лист2",
                ["Клиент", "Производитель", "Оборудование", "Этап", "Сумма"],
                [d, $"ULMA {s}", "Термоформер", "Договор подписан", "10 000"],
                [d, $"ULMA {s}", "Термоформер", "Договор подписан", "10 000"]),
            // Два одинаковых аппарата без серийного номера — две единицы.
            Sheet("Лист3",
                ["Клиент", "Производитель", "Модель", "Год"],
                [d, $"ULMA {s}", "Клипсатор", "2020"],
                [d, $"ULMA {s}", "Клипсатор", "2020"]));

        async Task<CrmImportResult> Load()
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            return await new CrmImportService(db, reader, fixture.Clock).ImportAsync(new CrmContext(head.Id, true), Stream.Null, "crm.csv", default);
        }

        var done = await Load();
        Assert.Equal(["clients", "equipment", "deals"], done.Parts.Select(p => p.Kind));
        Assert.Equal([(1, 0, 0), (2, 0, 0), (2, 0, 0)], done.Parts.Select(p => (p.Created, p.Updated, p.Skipped)));
        Assert.StartsWith("Лист прочитан не полностью: в файле строк — 30000", done.Parts[0].Warnings[0]);
        Assert.Equal(2, done.Parts[2].Warnings.Count(w => w.Contains("дата договора 10.12.2026")));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var deals = await db.CrmDeals.Where(x => x.Client!.Name == d).ToListAsync();
            Assert.Equal(2, deals.Count);
            Assert.All(deals, x => Assert.Equal((CrmDealStage.Contract, (DateOnly?)new DateOnly(2026, 12, 10), 10000m), (x.Stage, x.ContractDate, x.Amount)));
            Assert.Equal(2, await db.CrmEquipment.CountAsync(x => x.Client!.Name == d));
        }

        // Повторная загрузка: обе сделки и оба аппарата уже есть.
        var again = await Load();
        Assert.Equal([(0, 0, 1), (0, 0, 2), (0, 0, 2)], again.Parts.Select(p => (p.Created, p.Updated, p.Skipped)));
    }

    [PostgresFact]
    public async Task Sales_with_debt_payments_and_requests_are_loaded_once_and_the_debt_is_right()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var head = new User { Login = $"imp-sales-{s}", FullName = $"Руководитель {s}" };
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.Add(head);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(new CrmContext(head.Id, true), default);
        }

        var x = $"Колбасный цех {s}";
        var reader = new Sheets(
            Sheet("Продажи клипс",
                ["Клиент", "Дата", "Артикул", "Штук", "Цена", "Выручка, сум", "Долг, сум"],
                [x, "2026-11-01", "Клипса 15-8", "10 000", "120", "1 200 000", "200 000"],
                [x, "01.12.2026", "Петля 200", "500", "", "50 000", ""],
                [x, "2026-12-02", "Клипса 18-11", "", "100", "", ""],
                [$"Другой {s}", "31.11.2026", "Клипса 15-8", "1", "1", "", ""]),
            Sheet("Оплаты",
                ["Дата", "Клиент", "Сумма", "Способ", "Документ"],
                ["2026-12-05", x, "100 000", "наличные", "ПКО-1"]),
            Sheet("Запросы клиентов",
                ["Клиент", "Производитель", "Тип", "Запрос", "Цена", "Статус", "Комментарий"],
                [x, $"REX {s}", "Клипсы", "15-8, 50 000 шт", "95 сум", "КП отправлено", "ждёт ответа"],
                [x, "", "Петли", "петли 200 мм", "", "отказ", ""]));

        async Task<CrmImportResult> Load()
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            return await new CrmImportService(db, reader, fixture.Clock).ImportAsync(new CrmContext(head.Id, true), Stream.Null, "sales.xlsx", default);
        }

        var done = await Load();
        Assert.Equal(["sales", "receipts", "requests"], done.Parts.Select(p => p.Kind));
        Assert.Equal([(2, 0, 2), (1, 0, 0), (2, 0, 0)], done.Parts.Select(p => (p.Created, p.Skipped, p.Errors.Count)));
        Assert.Equal(1, done.NewClients);

        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var id = await db.CrmClients.Where(c => c.Name == x).Select(c => c.Id).SingleAsync();
            var card = await crm.GetClientAsync(new CrmContext(head.Id, true), id, default);

            // Отгрузки на 1 250 000, оплачено 1 000 000 (сумма − долг из таблицы) + 100 000 наличными: долг 150 000, из них просрочено 100 000.
            Assert.Equal("Active", card.Status);
            Assert.Equal(["Клипсы и петли"], card.Directions.Select(d => d.Name));
            Assert.Equal((150_000m, 100_000m), (card.Sales.Debt, card.Sales.Overdue));
            var clips = card.Sales.Sales.Single(r => r.Article == "Клипса 15-8");
            Assert.Equal((10_000m, 120m, new DateOnly(2026, 12, 1)), (clips.Quantity, clips.Price, clips.DueDate));
            Assert.Equal(["Cash", "Bank"], card.Sales.Receipts.Select(r => r.Method));
            var requests = card.Sales.Requests.OrderBy(r => r.Text).ToList();
            Assert.Equal(("Quoted", 95m, "UZS", null), (requests[0].Status, requests[0].Price, requests[0].Currency, requests[0].ClosedOn));
            Assert.Equal(("Declined", null, "UZS", new DateOnly(2026, 12, 10)), (requests[1].Status, requests[1].Price, requests[1].Currency, requests[1].ClosedOn));
        }

        // Повторная загрузка ничего не добавляет — ни отгрузок, ни оплат из столбца «Долг».
        var again = await Load();
        Assert.Equal([(0, 2), (0, 1), (0, 2)], again.Parts.Select(p => (p.Created, p.Skipped)));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.Equal(2, await db.CrmReceipts.CountAsync(r => r.Client!.Name == x));
        }
    }
}

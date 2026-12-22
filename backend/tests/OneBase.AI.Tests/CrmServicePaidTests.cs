using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Платный путь по фактам — без базы: устаревшее КП возвращает к сборке, заказ — после согласования и предоплаты.</summary>
public class ServicePaidRulesTests
{
    private static ServicePartFacts Part(decimal qty, decimal reserved = 0, decimal onOrder = 0, bool priced = true) =>
        new(qty, 0, reserved, onOrder, true, priced, false);

    private static ServiceFacts Paid(params ServicePartFacts[] parts) =>
        new(CrmServiceStatus.Diagnosed, true, false, 1, 0, true, false, false, parts);

    [Fact]
    public void An_outdated_quote_sends_the_ticket_back_to_a_new_quote()
    {
        var accepted = Paid(Part(2, reserved: 2)) with { Quote = ServiceQuoteState.Accepted };
        Assert.Equal(CrmServiceStatus.ReadyToIssue, ServiceFlow.Status(accepted));
        Assert.Equal(CrmServiceStatus.Diagnosed, ServiceFlow.Status(accepted with { QuoteOutdated = true }));
        Assert.Equal(CrmServiceStatus.QuoteSent, ServiceFlow.Status(accepted with { Quote = ServiceQuoteState.Sent }));
        Assert.Equal(CrmServiceStatus.Diagnosed, ServiceFlow.Status(accepted with { Quote = ServiceQuoteState.Sent, QuoteOutdated = true }));
        Assert.Equal(CrmServiceStatus.Diagnosed, ServiceFlow.Status(accepted with { Quote = ServiceQuoteState.Rejected }));
    }

    [Fact]
    public void Missing_parts_of_a_paid_ticket_are_ordered_only_after_agreement_and_prepayment()
    {
        var missing = Paid(Part(3, reserved: 1)) with { Quote = ServiceQuoteState.Accepted };
        Assert.True(ServiceFlow.Orderable(missing));
        Assert.Equal(CrmServiceStatus.QuoteAccepted, ServiceFlow.Status(missing));
        Assert.False(ServiceFlow.Orderable(missing with { Required = 500 }));
        Assert.Equal(CrmServiceStatus.AwaitingPayment, ServiceFlow.Status(missing with { Required = 500 }));
        Assert.True(ServiceFlow.Orderable(missing with { Required = 500, Paid = 500 }));
        Assert.Equal(CrmServiceStatus.Paid, ServiceFlow.Status(missing with { Required = 500, Paid = 500 }));
        Assert.Equal(CrmServiceStatus.WaitingParts, ServiceFlow.Status(Paid(Part(3, reserved: 1, onOrder: 2)) with { Quote = ServiceQuoteState.Accepted }));
        Assert.False(ServiceFlow.Orderable(missing with { QuoteOutdated = true }));
        Assert.False(ServiceFlow.Orderable(missing with { Quote = ServiceQuoteState.Sent }));
        Assert.True(ServiceFlow.Orderable(missing with { Warranty = true, Quote = ServiceQuoteState.None }));
    }
}

/// <summary>
/// Платный ремонт на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): стоимость выезда, диагностики и работ отдельно от
/// запчастей; КП из заявки — всё на складе (А), ничего нет — инвойс поставщика (Б), смешанный случай с источником цены по строке (В); статусы
/// через КП; заказ у поставщика только после согласования КП и предоплаты; устаревшее КП и новая редакция с причиной; КП в CRM правится
/// только в ценах.
/// </summary>
public class CrmServicePaidDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];
    private static readonly string[] Supply = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementManage];

    /// <summary>Маржа 40 %, пошлина 10 % на «под заказ», НДС 12 % сверху, цена вверх до 1 000 сум — как в настройках КП.</summary>
    private static readonly ServiceQuoteInput Pricing = new(MarginPercent: 40, DutyPercent: 10, VatPercent: 12);

    private sealed record World(string S, Guid Client, Guid Machine, Guid Category, User Head, User Engineer, User KeeperUser, User SupplyUser)
    {
        public ServiceContext HeadCtx => new(Head.Id, true, true);
        public ServiceContext Eng => new(Engineer.Id, false, true);
        public CrmContext Sales => new(Head.Id, true);
    }

    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
        await ServiceSupplyRoute.OldAsync(db); // прежний путь запчастей сервиса (без процесса); путь через процесс — ServicePartsProcessDbTests
        var department = new Department { Code = $"svp-{s}", Name = $"Сервис {s}" };
        User Person(string login, string name, params string[] permissions)
        {
            var user = new User { Login = $"{login}-{s}", FullName = $"{name} {s}", Department = department };
            var role = new Role { Name = $"{name} {s}" };
            foreach (var permission in permissions)
            {
                role.Permissions.Add(new RolePermission { Code = permission });
            }

            user.Roles.Add(new UserRole { Role = role });
            return user;
        }

        var head = Person("sp-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage, Permissions.CrmManage);
        var engineer = Person("sp-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var keeper = Person("sp-kpr", "Кладовщик", Keeper);
        var supply = Person("sp-sup", "Снабженец", Supply);
        db.Users.AddRange(head, engineer, keeper, supply);
        var client = new CrmClient { Name = $"Колбасный цех {s}" };
        var machine = new CrmEquipment { Client = client, Model = $"Шприц {s}", SerialNumber = $"SN-{s}" };
        db.CrmClients.Add(client);
        db.CrmEquipment.Add(machine);
        await db.SaveChangesAsync();
        var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
        await Crm(c => c.SaveQuoteSettingsAsync(new CrmContext(head.Id, true), new CrmQuoteSettingsInput($"ООО «Сервис» {s}", "123456789", null, null, null, null, null, null,
            null, null, null, null, null, null, 12, 40, 10, 1000, null, null, null, null), default));
        return new World(s, client.Id, machine.Id, category, head, engineer, keeper, supply);
    }

    private async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    private Task Crm(Func<CrmService, Task> act) => Crm(async c =>
    {
        await act(c);
        return true;
    });

    private async Task<T> As<T>(User user, string[] permissions, Func<IServiceProvider, ProcurementContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var ctx = await sp.GetRequiredService<ProcurementRequestService>().ContextAsync(user.Id, permissions.ToHashSet(), default);
        return await act(sp, ctx);
    }

    private async Task<T> DbAsync<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private Task<Guid> StockItemAsync(World w, string name, decimal qty, decimal cost) => As(w.KeeperUser, Keeper, async (sp, c) =>
    {
        var stock = sp.GetRequiredService<ProcurementStockService>();
        var id = await stock.CreateItemAsync(c, new ProcurementCatalogInput($"SP-{Guid.NewGuid():N}"[..12], $"{name} {w.S}", w.Category, "шт", null, null, 0), default);
        if (qty > 0)
        {
            await stock.ReceiptAsync(c, new ProcurementStockOperationInput([new(id, qty, cost)], "Начальный остаток", "ОСВ"), default);
        }

        return id;
    });

    /// <summary>Платная заявка: выезд с оплатой выезда и диагностики, диагноз со стоимостью работ.</summary>
    private async Task<Guid> PaidAsync(World w, decimal repair)
    {
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Repair", "Normal", null, "Течёт гидравлика", null, null,
            Today.AddDays(-2), null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 3, 0, 120_000, "Осмотр и диагностика", VisitFee: 150_000,
            DiagnosticsFee: 100_000), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ уплотнений насоса", "Замена уплотнений и ремня", false, repair), default));
        return id;
    }

    private Task<ServiceCard> CardAsync(World w, Guid id) => Crm(c => c.GetTicketAsync(w.HeadCtx, id, default));

    private Task<CrmQuoteView> QuoteAsync(World w, Guid id) => Crm(async c => (await c.ServiceQuoteAsync(w.HeadCtx, id, default))!);

    private Task<Guid> SupplierAsync(World w) => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementSupplierService>().CreateAsync(c,
        new ProcurementSupplierInput($"ООО Гидравлика {w.S}-{Guid.NewGuid():N}"[..30], null, null, null, null, null, null, null, null, null, 3, null, [w.Category]), default));

    [PostgresFact]
    public async Task Variant_A_everything_in_stock_goes_to_a_quote_at_stock_cost_and_waits_for_payment()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение насоса", 5, 700);
        var id = await PaidAsync(w, 300_000);
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 2, null, null, seal), default));
        Assert.Equal("Diagnosed", (await CardAsync(w, id)).Ticket.Status);

        // КП: выезд, диагностика и работы — отдельными строками по своей цене; уплотнение — «в наличии» по себестоимости склада и марже:
        // 700 ÷ 0,6 = 1 167 → 2 000 сум.
        var quoteId = await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        var quote = await QuoteAsync(w, id);
        Assert.Equal(quoteId, quote.Id);
        Assert.Equal(["Manual", "Manual", "Manual", "Stock"], quote.Lines.Select(l => l.Source));
        Assert.Equal([150_000m, 100_000m, 300_000m, 4_000m], quote.Lines.Select(l => l.Amount));
        Assert.StartsWith("Выезд инженера", quote.Lines[0].Name);
        Assert.StartsWith("Диагностика", quote.Lines[1].Name);
        Assert.Equal("Работы по ремонту: Замена уплотнений и ремня", quote.Lines[2].Name);
        Assert.Equal((554_000m, 66_480m, 620_480m), (quote.Subtotal, quote.VatAmount, quote.Total));
        Assert.Equal(("100% предоплата", "Запчасти в наличии на складе", "Draft"), (quote.PaymentTerms, quote.DeliveryTime, quote.Status));
        var card = await CardAsync(w, id);
        var row = card.PartLines.Single();
        Assert.Equal(("Stock", 4_000m, 700m, 700m), (row.PriceSource, row.Amount, row.UnitCost, row.QuoteCost));
        Assert.Equal((620_480m, true, false), (card.Quotes!.Single().Prepayment, card.Quotes!.Single().Active, card.Quotes!.Single().Outdated));
        Assert.Equal("Diagnosed", card.Ticket.Status);

        // Выставлено — «ожидает согласования КП»; принято — 100 % предоплата не внесена: «ожидает оплаты»; выдачи по гарантии нет.
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Sent", null), default));
        Assert.Equal("QuoteSent", (await CardAsync(w, id)).Ticket.Status);
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Accepted", null), default));
        card = await CardAsync(w, id);
        Assert.Equal("AwaitingPayment", card.Ticket.Status);
        Assert.Contains(card.Events!, e => e.Kind == "Quote" && e.Text.Contains("согласовал"));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 1)]), default)));

        // Новая редакция принятого КП — только с причиной: прежнее отменяется, собирается черновик (копия ссылается на прежнее).
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default)));
        var second = await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { Reason = "Клиент просит скидку на работы", PrepaymentPercent = 50 }, default));
        card = await CardAsync(w, id);
        Assert.Equal(["Cancelled", "Draft"], card.Quotes!.Select(q => q.Status));
        Assert.Equal((second, 50m, 310_240m), (card.Quotes![1].Id, card.Quotes![1].PrepaymentPercent, card.Quotes![1].Prepayment));
        Assert.Equal("Diagnosed", card.Ticket.Status);
        quote = await QuoteAsync(w, id);
        Assert.Equal("Предоплата 50%, остаток — после выполнения работ", quote.PaymentTerms);
        Assert.Equal(quoteId, quote.CopiedFrom!.Id);

        // Стоимость выезда отдельно от ремонта и запчастей — и в заявке: работы, выезды, запчасти; расходы компании на выезд — отдельно.
        Assert.Equal((300_000m, 250_000m, 4_000m, 120_000m), (card.Ticket.Labor, card.Ticket.Fees, card.Ticket.Parts, card.Ticket.Expenses));
    }

    [PostgresFact]
    public async Task Variants_B_and_C_take_supplier_prices_and_orders_wait_for_the_agreed_quote()
    {
        var w = await SeedAsync();
        var belt = await StockItemAsync(w, "Ремень", 1, 500);
        var id = await PaidAsync(w, 200_000);
        var mixed = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 3, null, null, belt), default));
        var absent = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, "Клапан гидравлический", 1, null, null, null, $"KV-{w.S}"), default));

        // Цены поставщика на недостающее ещё нет — КП не собрать.
        var noPrice = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default)));
        Assert.Contains("снабжение", noPrice.Message);

        // В снабжение: имеющееся — в резерв, недостающее — за ценой для КП; «ожидает инвойс».
        var request = (await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default)))!.Value;
        Assert.Equal("AwaitingInvoice", (await CardAsync(w, id)).Ticket.Status);
        var items = await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().Where(i => i.RequestId == request).OrderBy(i => i.LineNo).ToListAsync());
        Assert.Contains("цена поставщика для КП", items[0].PurchaseReason);
        Assert.True(await DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == w.SupplyUser.Id && n.Title.Contains("нужна цена"))));

        // До согласования КП заказывать у поставщика нельзя.
        var supplier = await SupplierAsync(w);
        var early = await Assert.ThrowsAsync<FieldConflictException>(() => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, null, w.SupplyUser.Id, Today.AddDays(14), null, 0, 12, true, 0, null, [new ProcurementOrderLineInput(items[0].Id, 2, 600)]),
            default)));
        Assert.Contains("согласует КП", early.Message);

        // Предложение поставщика (инвойс): цены на всё недостающее есть — «диагностика завершена», инженеру — можно собирать КП.
        await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateOfferAsync(c, request,
            new ProcurementOfferInput(supplier, Today.AddDays(30), 14, 0, 12, true, null, null, null, null,
                [new ProcurementOfferLineInput(items[0].Id, 600), new ProcurementOfferLineInput(items[1].Id, 1_000)]), default));
        Assert.Equal("Diagnosed", (await CardAsync(w, id)).Ticket.Status);
        Assert.True(await DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == w.Engineer.Id && n.Title.Contains("можно собрать КП"))));

        // КП: ремень — 1 «в наличии» по складу (500 → 1 000) и 2 «под заказ» по инвойсу (600 + 10 % пошлины → 2 000); клапан — под заказ
        // (1 000 + 10 % → 2 000). Без предоплаты.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { PrepaymentPercent = 0 }, default));
        var quote = await QuoteAsync(w, id);
        var parts = quote.Lines.Where(l => l.ItemId != null).ToList();
        Assert.Equal([("Stock", 1m, 1_000m), ("Order", 2m, 2_000m), ("Order", 1m, 2_000m)], parts.Select(l => (l.Source, l.Quantity, l.Price)));
        Assert.Equal((457_000m, 54_840m, 511_840m), (quote.Subtotal, quote.VatAmount, quote.Total));
        Assert.Equal(("Оплата после выполнения работ", "Недостающие запчасти — до 14 дн. с момента оплаты"), (quote.PaymentTerms, quote.DeliveryTime));
        var card = await CardAsync(w, id);
        var rows = card.PartLines.ToDictionary(p => p.Id);
        Assert.Equal(("Stock,Invoice", 600m, 5_000m), (rows[mixed].PriceSource, rows[mixed].InvoiceCost, rows[mixed].Amount));
        Assert.Equal(("Invoice", 1_000m), (rows[absent].PriceSource, rows[absent].InvoiceCost));

        // КП в CRM: цены и условия править можно (с причиной, в истории заявки), позиции и количество — нет.
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Sent", null), default));
        var form = Form(quote, quote.Lines.Select(l => l.LineNo == 1 ? Line(l) with { PriceOverride = 140_000 } : Line(l)).ToList());
        await Crm(c => c.UpdateQuoteAsync(w.Sales, quote.Id, form, default));
        // Строки КП по заявке — для оборудования заявки; форма без привязки строк её не снимает.
        Assert.NotNull(quote.EquipmentId);
        Assert.All((await QuoteAsync(w, id)).Lines, l => Assert.Equal(quote.EquipmentId, l.EquipmentId));
        Assert.Contains((await CardAsync(w, id)).Events!, e => e.Kind == "Quote" && e.Text.Contains("исправлено в CRM"));
        var more = Form(quote, quote.Lines.Select(l => l.Source == "Order" && l.Quantity == 2 ? Line(l) with { Quantity = 1 } : Line(l)).ToList());
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.UpdateQuoteAsync(w.Sales, quote.Id, more, default)));

        // Согласовано, предоплаты нет — снабжению уведомление, заказ проходит; заявка — «КП согласовано» до заказа.
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Accepted", null), default));
        Assert.Equal("QuoteAccepted", (await CardAsync(w, id)).Ticket.Status);
        Assert.True(await DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == w.SupplyUser.Id && n.Title.Contains("можно заказывать"))));
        var order = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, null, w.SupplyUser.Id, Today.AddDays(14), null, 0, 12, true, 0, null, [new ProcurementOrderLineInput(items[0].Id, 2, 600)]),
            default));
        Assert.NotEqual(Guid.Empty, order);

        // Ещё одна запчасть после согласования — КП устарело: заявка снова «диагностика завершена», выставить старое КП нельзя.
        await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, "Фильтр", 1, null, null, null, $"FL-{w.S}"), default));
        card = await CardAsync(w, id);
        Assert.Equal(("Diagnosed", true), (card.Ticket.Status, card.Quotes!.Single(q => q.Active).Outdated));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Sent", null), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, null, w.SupplyUser.Id, Today.AddDays(14), null, 0, 12, true, 0, null, [new ProcurementOrderLineInput(items[1].Id, 1, 1_000)]),
            default)));

        // Гарантийным случай с выставленным КП не сделать; заявку с КП не удалить.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ", null, true), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.DeleteTicketAsync(w.HeadCtx, id, default)));
    }

    [PostgresFact]
    public async Task A_manual_cost_prices_a_missing_part_and_a_rejected_quote_leads_to_a_new_one()
    {
        var w = await SeedAsync();
        var id = await PaidAsync(w, 0);
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, "Датчик давления", 1, null, null, null, $"DP-{w.S}"), default));

        // Нет на складе, в снабжение не передано — закупка вручную (источник «вручную»).
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { Costs = [new ServiceQuoteCost(part, 3_000)] }, default));
        var quote = await QuoteAsync(w, id);
        Assert.Equal(("Order", 3_000m, 6_000m), (quote.Lines.Last().Source, quote.Lines.Last().UnitCost!.Value, quote.Lines.Last().Price));
        var manual = (await CardAsync(w, id)).PartLines.Single();
        Assert.Equal(("Manual", 3_000m, "UZS", (decimal?)null), (manual.PriceSource, manual.QuoteCost, manual.QuoteCurrency, manual.UnitCost));

        // Отказ клиента — с причиной; новое КП собирается без причины (прежнее остаётся отказом).
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Sent", null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Rejected", null), default)));
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Rejected", "Дорого"), default));
        Assert.Equal("Diagnosed", (await CardAsync(w, id)).Ticket.Status);
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { MarginPercent = 30, Costs = [new ServiceQuoteCost(part, 3_000)] }, default));
        var card = await CardAsync(w, id);
        Assert.Equal(["Rejected", "Draft"], card.Quotes!.Select(q => q.Status));

        // Отмена КП в CRM — в истории заявки; гарантийную заявку в КП не собрать.
        await Crm(c => c.CancelQuoteAsync(w.Sales, card.Quotes![1].Id, new CrmCancelInput("Ошибка в КП"), default));
        Assert.Contains((await CardAsync(w, id)).Events!, e => e.Kind == "Quote" && e.Text.Contains("отменено"));
        var warranty = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Warranty", "Normal", null, "Гарантия", null, null,
            Today, null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, warranty, new ServiceVisitInput(Today, null, 1, 0, 0, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, warranty, new ServiceDiagnosisInput("Брак", null, true), default));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.BuildServiceQuoteAsync(w.Eng, warranty, Pricing, default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.SetDiagnosisAsync(w.Eng, warranty, new ServiceDiagnosisInput("Брак", null, true, 50_000), default)));
    }

    private static CrmQuoteLineInput Line(CrmQuoteLineView l) =>
        new(l.ItemId, l.Source, l.Article, l.Name, l.Quantity, l.Unit, l.UnitCost, l.CostCurrency, l.MarginPercent, l.PriceOverride);

    private static CrmQuoteInput Form(CrmQuoteView q, IReadOnlyList<CrmQuoteLineInput> lines) =>
        new(q.Client.Id, q.EquipmentId, q.Number, q.Date, q.ValidUntil, q.BuyerName, q.BuyerCity, q.EquipmentText, q.VatPercent, q.MarginPercent, q.DutyPercent, q.RoundTo,
            q.EurRate, q.UsdRate, q.OrderOverhead, q.OverheadCurrency, q.PaymentTerms, q.DeliveryTime, q.DeliveryTerms, q.Notes, lines, "Скидка на выезд");
}

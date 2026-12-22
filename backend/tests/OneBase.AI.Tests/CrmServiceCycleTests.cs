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
/// Этап 9 — пятнадцать сценариев ТЗ (раздел 9) сквозь весь цикл на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается). Каждый
/// сценарий идёт через те же операции, что и экраны заявки, снабжения, склада и кассы, и проверяет статусы по шагам. После сценария —
/// сквозная проверка <see cref="AssertConsistentAsync"/> (остатки, нет двойного списания и двойного учёта оплаты, история клиента, всё ведёт к
/// заявке) и сравнение отчётов до и после (<see cref="AssertReportsAsync"/>: отчёт сервиса и обзор продаж CRM).
/// </summary>
public class CrmServiceCycleDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2027, 11, 30);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];
    private static readonly string[] Supply = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementManage];
    private static readonly string[] Director = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementSettings];

    /// <summary>Маржа 40 %, пошлина 10 % на «под заказ», НДС 12 %, цена вверх до 1 000 сум — как в настройках КП.</summary>
    private static readonly ServiceQuoteInput Pricing = new(MarginPercent: 40, DutyPercent: 10, VatPercent: 12);

    private sealed class World
    {
        public required string S { get; init; }
        public required Guid Client { get; init; }
        public required Guid Machine { get; init; }
        public required Guid Category { get; init; }
        public required User Head { get; init; }
        public required User Engineer { get; init; }
        public required User Engineer2 { get; init; }
        public required User KeeperUser { get; init; }
        public required User SupplyUser { get; init; }
        public required User Cashier { get; init; }
        public required User DirectorUser { get; init; }

        /// <summary>Клиенты сценария: сквозная проверка — по всем их заявкам.</summary>
        public List<Guid> Clients { get; } = [];

        /// <summary>Документы склада не по заявкам — начальные остатки.</summary>
        public HashSet<Guid> Opening { get; } = [];

        public ServiceContext HeadCtx => new(Head.Id, true, true);
        public ServiceContext Eng => new(Engineer.Id, false, true);
        public ServiceContext Cash => new(Cashier.Id, false, false, true);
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
        var department = new Department { Code = $"svc9-{s}", Name = $"Сервис {s}" };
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

        var head = Person("cy-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage, Permissions.CrmManage);
        var engineer = Person("cy-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var engineer2 = Person("cy-eng2", "Второй инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var keeper = Person("cy-kpr", "Кладовщик", Keeper);
        var supply = Person("cy-sup", "Снабженец", Supply);
        var cashier = Person("cy-cash", "Бухгалтер", Permissions.ServiceUse, Permissions.ServiceCash);
        var directorRole = await db.Roles.FirstOrDefaultAsync(r => r.Name == SystemRoles.Director) ?? new Role { Name = SystemRoles.Director };
        var director = new User { Login = $"cy-dir-{s}", FullName = $"Директор {s}", Department = department };
        director.Roles.Add(new UserRole { Role = directorRole });
        db.Users.AddRange(head, engineer, engineer2, keeper, supply, cashier, director);
        var client = new CrmClient { Name = $"Мясокомбинат {s}" };
        var machine = new CrmEquipment { Client = client, Model = $"Клипсатор {s}", SerialNumber = $"SN-{s}", WarrantyUntil = new DateOnly(2027, 6, 1) };
        db.CrmClients.Add(client);
        db.CrmEquipment.Add(machine);
        await db.SaveChangesAsync();
        var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
        await Crm(c => c.SaveQuoteSettingsAsync(new CrmContext(head.Id, true), new CrmQuoteSettingsInput($"ООО «Сервис» {s}", "123456789", null, null, null, null, null, null,
            null, null, null, null, null, null, 12, 40, 10, 1000, null, null, null, null), default));
        var world = new World
        {
            S = s, Client = client.Id, Machine = machine.Id, Category = category, Head = head, Engineer = engineer, Engineer2 = engineer2, KeeperUser = keeper,
            SupplyUser = supply, Cashier = cashier, DirectorUser = director,
        };
        world.Clients.Add(client.Id);
        return world;
    }

    /// <summary>Ещё один клиент сценария со своим оборудованием.</summary>
    private async Task<(Guid Client, Guid Machine)> OtherClientAsync(World w)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var client = new CrmClient { Name = $"Колбасный цех {w.S}" };
        var machine = new CrmEquipment { Client = client, Model = $"Куттер {w.S}", SerialNumber = $"SN2-{w.S}" };
        db.CrmClients.Add(client);
        db.CrmEquipment.Add(machine);
        await db.SaveChangesAsync();
        w.Clients.Add(client.Id);
        return (client.Id, machine.Id);
    }

    // ---------- Вызовы ----------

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

    private Task Orders(World w, Func<ProcurementOrderService, ProcurementContext, Task> act) => As(w.SupplyUser, Supply, async (sp, c) =>
    {
        await act(sp.GetRequiredService<ProcurementOrderService>(), c);
        return true;
    });

    private async Task<T> DbAsync<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    // ---------- Склад и снабжение ----------

    /// <summary>Карточка склада и начальный остаток qty по цене cost (документ — в начальные остатки сценария).</summary>
    private async Task<Guid> StockItemAsync(World w, string name, decimal qty, decimal cost)
    {
        var (item, doc) = await As(w.KeeperUser, Keeper, async (sp, c) =>
        {
            var stock = sp.GetRequiredService<ProcurementStockService>();
            var id = await stock.CreateItemAsync(c, new ProcurementCatalogInput($"SC-{Guid.NewGuid():N}"[..12], $"{name} {w.S}", w.Category, "шт", null, null, 0), default);
            var receipt = await stock.ReceiptAsync(c, new ProcurementStockOperationInput([new(id, qty, cost)], "Начальный остаток", "ОСВ"), default);
            return (id, receipt);
        });
        w.Opening.Add(doc);
        return item;
    }

    private Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid item) => DbAsync(async db =>
    {
        var rows = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.ItemId == item).ToListAsync();
        return (rows.Sum(b => b.OnHand), rows.Sum(b => b.Reserved));
    });

    private Task<CrmServicePart> PartAsync(Guid part) => DbAsync(db => db.CrmServiceParts.AsNoTracking().SingleAsync(p => p.Id == part));

    private async Task<Guid> RequestItemAsync(Guid part) => (await PartAsync(part)).RequestItemId!.Value;

    private Task<Guid> SupplierAsync(World w) => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementSupplierService>().CreateAsync(c,
        new ProcurementSupplierInput($"ООО Запчасти {w.S}-{Guid.NewGuid():N}"[..30], null, null, null, null, null, null, null, null, null, 14, null, [w.Category]), default));

    /// <summary>Инвойс поставщика к заявке снабжения: предложение с ценами (сум, с НДС), поставка 14 дней, номер и сумма инвойса.</summary>
    private async Task<Guid> InvoiceAsync(World w, Guid request, Guid supplier, string number, params (Guid RequestItem, decimal Price)[] lines)
    {
        var ids = lines.Select(l => l.RequestItem).ToList();
        var quantities = await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.ToPurchase));
        var amount = lines.Sum(l => l.Price * quantities[l.RequestItem]);
        return await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateOfferAsync(c, request,
            new ProcurementOfferInput(supplier, Today.AddDays(30), 14, 0, 12, true, null, null, null, null,
                lines.Select(l => new ProcurementOfferLineInput(l.RequestItem, l.Price)).ToList(), number, Today, null, amount), default));
    }

    /// <summary>
    /// Заказ поставщику по инвойсу: оформлен; по общему правилу снабжения позиция без цены-ориентира (себестоимости) или дороже неё — к
    /// директору, он утверждает; отмечен заказанным.
    /// </summary>
    private async Task<Guid> OrderAsync(World w, Guid supplier, Guid offer, params (Guid RequestItem, decimal Quantity, decimal Price)[] lines)
    {
        var order = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, offer, w.SupplyUser.Id, Today.AddDays(14), null, 0, 12, true, 0, null,
                lines.Select(l => new ProcurementOrderLineInput(l.RequestItem, l.Quantity, l.Price)).ToList(), Submit: true), default));
        if (await DbAsync(db => db.ProcurementPurchaseOrders.Where(o => o.Id == order).Select(o => o.Status).SingleAsync()) == ProcurementOrderStatus.AwaitingApproval)
        {
            await As(w.DirectorUser, Director, async (sp, c) =>
            {
                await sp.GetRequiredService<ProcurementOrderService>().ApproveAsync(c, order, null, default);
                return true;
            });
        }

        await Orders(w, (o, c) => o.MarkOrderedAsync(c, order, Today, default));
        return order;
    }

    /// <summary>Приёмка по заказу — проведена: по позиции заявки снабжения, сколько пришло.</summary>
    private async Task<Guid> ReceiveAsync(World w, Guid order, string reference, Guid? key, params (Guid RequestItem, decimal Quantity)[] lines)
    {
        var detail = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().GetAsync(c, order, default));
        return await As(w.KeeperUser, Keeper, (sp, c) => sp.GetRequiredService<ProcurementReceiptService>().CreateAsync(c,
            new ProcurementReceiptInput(order, reference, null,
                lines.Select(l => new ProcurementReceiptLineInput(detail.Items.Single(i => i.RequestItemId == l.RequestItem).Id, l.Quantity)).ToList(), Post: true,
                ClientKey: key), default));
    }

    // ---------- Заявка ----------

    private static ServiceTicketInput TicketInput(World w, string kind, string title, Guid? client = null, Guid? machine = null) =>
        new(client ?? w.Client, machine ?? w.Machine, null, kind, "Normal", null, title, "Со слов клиента", "Технолог", Today.AddDays(-2), null, null, w.Engineer.Id, null, null,
            "+998 90 123 45 67", "Ташкент, Чиланзар");

    /// <summary>Гарантийная заявка: выезд (расходы компании на дорогу), диагноз «гарантия».</summary>
    private async Task<Guid> WarrantyTicketAsync(World w, string title, decimal expenses = 80_000)
    {
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, TicketInput(w, "Warranty", title), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 2, 0, expenses, "Осмотр и диагностика"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Заводской брак узла", "Заменить узел", true), default));
        return id;
    }

    /// <summary>
    /// Платная заявка: выезд 150 000 и диагностика 100 000 (без НДС; расходы компании на дорогу 120 000), диагноз со стоимостью работ. С НДС
    /// 12 %: выезд 168 000, диагностика 112 000.
    /// </summary>
    private async Task<Guid> PaidTicketAsync(World w, decimal? repair, string title = "Течёт гидравлика", Guid? client = null, Guid? machine = null)
    {
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, TicketInput(w, "Repair", title, client, machine), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 3, 0, 120_000, "Осмотр и диагностика", VisitFee: 150_000,
            DiagnosticsFee: 100_000), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ узла", "Замена узла", false, repair), default));
        return id;
    }

    private Task<Guid> StockPartAsync(World w, Guid ticket, Guid item, decimal qty) =>
        Crm(c => c.AddPartAsync(w.Eng, ticket, new ServicePartInput(null, null, qty, null, null, item), default));

    private Task<Guid> ArticlePartAsync(World w, Guid ticket, string article, string name, decimal qty) =>
        Crm(c => c.AddPartAsync(w.Eng, ticket, new ServicePartInput(null, $"{name} {w.S}", qty, null, null, null, $"{article}-{w.S}"), default));

    private async Task<Guid> SupplyAsync(World w, Guid ticket, Guid? key = null) =>
        (await Crm(c => c.SupplyPartsAsync(w.Eng, ticket, new ServiceSupplyInput(key), default)))!.Value;

    private Task<Guid> IssueAsync(World w, Guid ticket, Guid part, decimal qty, Guid? key = null, string? receiver = null) =>
        Crm(c => c.IssuePartsAsync(w.Eng, ticket, new ServiceIssueInput([new(part, qty)], receiver, null, key), default));

    private Task QuoteStatusAsync(World w, Guid ticket, string status) =>
        Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, ticket, new CrmQuoteStatusInput(status, status == "Rejected" ? "Дорого" : null), default));

    private Task<CrmQuoteView> QuoteAsync(World w, Guid ticket) => Crm(async c => (await c.ServiceQuoteAsync(w.HeadCtx, ticket, default))!);

    private Task<ServiceCard> CardAsync(World w, Guid ticket) => Crm(c => c.GetTicketAsync(w.HeadCtx, ticket, default));

    private async Task<string> StatusAsync(World w, Guid ticket) => (await CardAsync(w, ticket)).Ticket.Status;

    private Task<Guid> PayAsync(World w, Guid ticket, string method, decimal amount, string? document = null, Guid? key = null) =>
        Crm(c => c.RecordPaymentAsync(method == "Bank" ? w.Cash : w.Eng, ticket, new ServicePaymentInput(method, amount, DocumentNumber: document, ClientKey: key), default));

    private Task<List<CrmSaleDocument>> SalesAsync(Guid ticket) => DbAsync(db => db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Include(d => d.Lines)
        .Where(d => d.ServiceTicketId == ticket).OrderBy(d => d.CreatedAt).ThenBy(d => d.Number).ToListAsync());

    private Task<List<CrmReceipt>> ReceiptsAsync(Guid client) =>
        DbAsync(db => db.CrmReceipts.AsNoTracking().Where(r => r.ClientId == client).OrderBy(r => r.CreatedAt).ToListAsync());

    private Task<CrmClientSales> LedgerAsync(World w, Guid? client = null) => Crm(async c => (await c.GetClientAsync(w.Sales, client ?? w.Client, default)).Sales);

    private Task<bool> NotifiedAsync(User user, string title) => DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == user.Id && n.Title.Contains(title)));

    private static decimal Posted(IEnumerable<CrmSaleDocument> sales, bool parts) => sales.Where(s => s.Status == CrmSaleDocumentStatus.Posted)
        .SelectMany(s => s.Lines).Where(l => (l.ItemId != null) == parts).Sum(l => l.Amount);

    // ---------- Отчёты ----------

    private sealed record Totals(ServiceMoneyReport Service, decimal Sales, decimal Received);

    private async Task<Totals> TotalsAsync()
    {
        var service = (await Crm(c => c.ServiceReportAsync(From, To, default))).Money!;
        var overview = await Crm(c => c.SalesOverviewAsync(From, To, default));
        return new Totals(service, overview.Sales, overview.Received);
    }

    /// <summary>
    /// Изменение отчётов за сценарий: в отчёте сервиса — выручка по запчастям и услугам, расходы на гарантию (запчасти по себестоимости, выезды),
    /// поступило по заявкам, наличные у инженеров; в обзоре продаж CRM — те же продажи и деньги (выручка и поступления).
    /// </summary>
    private async Task AssertReportsAsync(Totals before, decimal parts, decimal services, decimal warrantyParts, decimal warrantyVisits, decimal received,
        decimal atEngineers = 0)
    {
        var after = await TotalsAsync();
        Assert.Equal((parts, services, warrantyParts, warrantyVisits, received, atEngineers),
            (after.Service.PartsRevenue - before.Service.PartsRevenue, after.Service.ServicesRevenue - before.Service.ServicesRevenue,
                after.Service.WarrantyParts - before.Service.WarrantyParts, after.Service.WarrantyVisits - before.Service.WarrantyVisits,
                after.Service.Received - before.Service.Received, after.Service.AtEngineers - before.Service.AtEngineers));
        Assert.Equal((parts + services, received), (after.Sales - before.Sales, after.Received - before.Received));
    }

    // ---------- Сквозная проверка ----------

    /// <summary>
    /// Инварианты ТЗ (раздел 9) по всем заявкам клиентов сценария:
    /// <list type="bullet">
    /// <item>остатки корректны — остаток равен сумме движений, резерв — сумме активных резервов, 0 ≤ резерв ≤ остаток, в каждой строке движения
    /// «после = до + количество»;</item>
    /// <item>нет двойного списания — по каждой запчасти со склада списано ровно выданное минус возвращённое, из резерва выдано ровно выданное,
    /// платная продана ровно на то же количество, гарантийная не продаётся;</item>
    /// <item>нет двойного учёта оплаты — каждая проведённая оплата заявки — ровно одна действующая оплата клиента на ту же сумму, у наличных
    /// у инженера и отменённых — ни одной, других оплат у клиента нет; в карточке заявки оплачено и продано — по ним;</item>
    /// <item>история клиента — в карточке клиента все продажи и оплаты, долг минус аванс = продажи минус оплаты, в списке заявок клиента — все
    /// заявки с их статусом, у оборудования — последний сервис;</item>
    /// <item>всё ведёт к заявке — документы склада (кроме начальных остатков) по заявке или по заказу её заявки снабжения; продажи, оплаты,
    /// заявки снабжения и заказы ссылаются на заявку и видны в её карточке; каждый документ склада, продажа и оплата — в истории заявки.</item>
    /// </list>
    /// </summary>
    private async Task AssertConsistentAsync(World w)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var tickets = await db.CrmServiceTickets.AsNoTracking().Where(t => w.Clients.Contains(t.ClientId)).ToListAsync();
        var ticketIds = tickets.Select(t => t.Id).ToList();
        var parts = await db.CrmServiceParts.AsNoTracking().Where(p => ticketIds.Contains(p.TicketId)).ToListAsync();
        var items = parts.Where(p => p.ItemId != null).Select(p => p.ItemId!.Value).Distinct().ToList();

        // Остатки.
        var balances = await db.ProcurementStockBalances.AsNoTracking().Where(b => items.Contains(b.ItemId)).ToListAsync();
        var moves = await db.ProcurementStockMovements.AsNoTracking().Include(m => m.Document).Where(m => items.Contains(m.ItemId)).ToListAsync();
        var reserves = await db.ProcurementStockReservations.AsNoTracking().Where(r => items.Contains(r.ItemId)).ToListAsync();
        foreach (var b in balances)
        {
            Assert.Equal(moves.Where(m => m.WarehouseId == b.WarehouseId && m.ItemId == b.ItemId).Sum(m => m.Quantity), b.OnHand);
            Assert.Equal(reserves.Where(r => r.WarehouseId == b.WarehouseId && r.ItemId == b.ItemId && r.Status == ProcurementReservationStatus.Active)
                .Sum(r => r.Quantity - r.Issued), b.Reserved);
            Assert.InRange(b.Reserved, 0, b.OnHand);
        }

        Assert.All(moves, m => Assert.Equal(m.BalanceBefore + m.Quantity, m.BalanceAfter));
        Assert.All(moves.Select(m => (m.WarehouseId, m.ItemId)).Distinct(), k => Assert.Contains(balances, b => b.WarehouseId == k.WarehouseId && b.ItemId == k.ItemId));

        // Нет двойного списания: выдано по заявке = списано со склада = продано (платная).
        var saleDocs = await db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Include(d => d.Lines).Where(d => w.Clients.Contains(d.ClientId)).ToListAsync();
        var postedLines = saleDocs.Where(d => d.Status == CrmSaleDocumentStatus.Posted).SelectMany(d => d.Lines).ToList();
        var serviceKinds = new[] { ProcurementMovementKind.WarrantyIssue, ProcurementMovementKind.Sale, ProcurementMovementKind.ServiceReturn };
        foreach (var p in parts.Where(p => p.ItemId != null))
        {
            var ticket = tickets.Single(t => t.Id == p.TicketId);
            var net = p.IssuedQty - p.ReturnedQty;
            Assert.InRange(p.IssuedQty, 0, p.Quantity);
            Assert.InRange(p.ReturnedQty, 0, p.IssuedQty);
            var mine = p.RequestItemId is { } ri ? moves.Where(m => m.RequestItemId == ri && serviceKinds.Contains(m.Kind)).ToList() : [];
            Assert.Equal(net, -mine.Sum(m => m.Quantity));
            Assert.All(mine, m => Assert.Equal(p.TicketId, m.Document!.ServiceTicketId));
            var allowed = ticket.Warranty == true ? ProcurementMovementKind.WarrantyIssue : ProcurementMovementKind.Sale;
            Assert.All(mine, m => Assert.True(m.Kind == allowed || m.Kind == ProcurementMovementKind.ServiceReturn, $"{m.Kind} по заявке №{ticket.Number}"));
            Assert.Equal(p.IssuedQty, reserves.Where(r => r.RequestItemId == p.RequestItemId).Sum(r => r.Issued));
            Assert.Equal(ticket.Warranty == true ? 0 : net, postedLines.Where(l => l.ServicePartId == p.Id).Sum(l => l.Quantity));
        }

        Assert.DoesNotContain(saleDocs, d => tickets.Any(t => t.Id == d.ServiceTicketId && t.Warranty == true));

        // Нет двойного учёта оплаты.
        var payments = await db.CrmServicePayments.AsNoTracking().Where(p => ticketIds.Contains(p.TicketId)).ToListAsync();
        var receipts = await db.CrmReceipts.AsNoTracking().IgnoreQueryFilters().Where(r => w.Clients.Contains(r.ClientId)).ToListAsync();
        foreach (var p in payments)
        {
            var receipt = receipts.SingleOrDefault(r => r.Id == p.ReceiptId);
            switch (p.Status)
            {
                case CrmServicePaymentStatus.Posted:
                    Assert.NotNull(receipt);
                    Assert.Equal((p.Amount, p.ClientId, (DateTimeOffset?)null, p.Date), (receipt.Amount, receipt.ClientId, receipt.CancelledAt, receipt.Date));
                    if (p.RefundOfId is { } of)
                    {
                        Assert.Equal(payments.Single(x => x.Id == of).ReceiptId, receipt.RefundOfId);
                    }

                    break;
                case CrmServicePaymentStatus.AtEngineer:
                    Assert.Null(p.ReceiptId);
                    break;
                default:
                    Assert.True(receipt is null || receipt.CancelledAt != null, "У отменённой оплаты осталась действующая оплата клиента");
                    break;
            }
        }

        var active = receipts.Where(r => r.CancelledAt == null).ToList();
        Assert.Equal(payments.Where(p => p.Status == CrmServicePaymentStatus.Posted).Select(p => p.ReceiptId!.Value).Order(), active.Select(r => r.Id).Order());

        // Всё ведёт к заявке.
        var requests = await db.ProcurementRequests.AsNoTracking().Where(r => r.ServiceTicketId != null && ticketIds.Contains(r.ServiceTicketId.Value)).ToListAsync();
        var requestIds = requests.Select(r => r.Id).ToList();
        var requestItems = await db.ProcurementRequestItems.AsNoTracking().Where(i => requestIds.Contains(i.RequestId)).ToListAsync();
        Assert.All(parts.Where(p => p.RequestItemId != null), p =>
            Assert.Equal(p.TicketId, requests.Single(r => r.Id == requestItems.Single(i => i.Id == p.RequestItemId).RequestId).ServiceTicketId));
        var orderLines = await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => requestIds.Contains(i.RequestItem!.RequestId))
            .Select(i => new { i.OrderId, i.RequestItem!.RequestId }).ToListAsync();
        foreach (var doc in moves.Select(m => m.Document!).DistinctBy(d => d.Id).Where(d => !w.Opening.Contains(d.Id)))
        {
            Assert.True(doc.ServiceTicketId is { } t ? ticketIds.Contains(t) : doc.OrderId is { } o && orderLines.Any(l => l.OrderId == o),
                $"Документ склада {doc.Number} не ведёт к сервисной заявке");
        }

        foreach (var sale in saleDocs)
        {
            Assert.Contains(sale.ServiceTicketId!.Value, ticketIds);
            Assert.All(sale.Lines.Where(l => l.ServicePartId != null), l => Assert.Equal(sale.ServiceTicketId, parts.Single(p => p.Id == l.ServicePartId).TicketId));
            Assert.All(sale.Lines, l => Assert.Equal(l.ItemId != null, l.ServicePartId != null));
        }

        var stockDocs = await db.ProcurementStockDocuments.AsNoTracking().Where(d => d.ServiceTicketId != null && ticketIds.Contains(d.ServiceTicketId.Value)).ToListAsync();
        Assert.All(saleDocs.Where(s => s.StockDocumentId != null), s => Assert.Equal(s.ServiceTicketId, stockDocs.Single(d => d.Id == s.StockDocumentId).ServiceTicketId));
        foreach (var t in tickets)
        {
            var card = await crm.GetTicketAsync(w.HeadCtx, t.Id, default);
            var refs = card.Events!.Where(e => e.RefId != null).Select(e => e.RefId!.Value).ToHashSet();
            var myDocs = stockDocs.Where(d => d.ServiceTicketId == t.Id).ToList();
            var mySales = saleDocs.Where(s => s.ServiceTicketId == t.Id).ToList();
            var myPayments = payments.Where(p => p.TicketId == t.Id).ToList();
            Assert.Equal(myDocs.Select(d => d.Id).Order(), card.Documents!.Select(d => d.Id).Order());
            Assert.Equal(requests.Where(r => r.ServiceTicketId == t.Id).Select(r => r.Id).Order(), card.Supply!.Select(r => r.Id).Order());
            var myOrders = orderLines.Where(l => requests.Any(r => r.Id == l.RequestId && r.ServiceTicketId == t.Id)).Select(l => l.OrderId).Distinct();
            Assert.All(myOrders, o => Assert.Contains(card.Purchases!, p => p.Kind == "Order" && p.Id == o));
            Assert.All(myDocs, d => Assert.True(refs.Contains(d.Id) || mySales.Any(s => s.StockDocumentId == d.Id && refs.Contains(s.Id)),
                $"Документ склада {d.Number} не в истории заявки №{t.Number}"));
            Assert.All(mySales, s => Assert.True(refs.Contains(s.Id) || s.ReplacesId != null, $"Продажа {s.Number} не в истории заявки №{t.Number}"));
            Assert.All(myPayments, p => Assert.Contains(p.Id, refs));
            if (t.Warranty == true)
            {
                Assert.Null(card.Money);
                Assert.Empty(myPayments);
                continue;
            }

            if (card.Money is not { } money)
            {
                Assert.Empty(myPayments);
                Assert.Empty(mySales);
                continue;
            }

            Assert.Equal(myPayments.Select(p => p.Id).Order(), money.Payments.Select(p => p.Id).Order());
            Assert.Equal(mySales.Select(s => s.Id).Order(), money.Sales.Select(s => s.Id).Order());
            var paid = myPayments.Where(p => p.Status != CrmServicePaymentStatus.Cancelled).Sum(p => p.Amount);
            var sold = mySales.Where(s => s.Status == CrmSaleDocumentStatus.Posted).SelectMany(s => s.Lines).Sum(l => l.Amount);
            Assert.Equal((paid, sold, sold - paid), (money.Paid, money.Sold, money.Balance));
        }

        // История клиента.
        foreach (var client in w.Clients)
        {
            var card = await crm.GetClientAsync(w.Sales, client, default);
            var posted = saleDocs.Where(d => d.ClientId == client && d.Status == CrmSaleDocumentStatus.Posted).ToList();
            Assert.Equal(posted.Select(d => d.Id).Order(), card.Sales.Sales.Select(s => s.SaleDocumentId!.Value).Distinct().Order());
            Assert.Equal(active.Where(r => r.ClientId == client).Select(r => r.Id).Order(), card.Sales.Receipts.Select(r => r.Id).Order());
            var sold = posted.SelectMany(d => d.Lines).Sum(l => l.Amount);
            var paid = active.Where(r => r.ClientId == client).Sum(r => r.Amount);
            Assert.Equal(sold - paid, card.Sales.Debt - card.Sales.Advance);
            var list = await crm.SearchTicketsAsync(w.HeadCtx, new ServiceSearch(ClientId: client, PageSize: 100), default);
            Assert.Equal(tickets.Where(t => t.ClientId == client).Select(t => (t.Id, t.Status.ToString())).Order(), list.Items.Select(r => (r.Id, r.Status)).Order());
            foreach (var e in card.Equipment)
            {
                var done = tickets.Where(t => t.EquipmentId == e.Id && t.Status == CrmServiceStatus.Done).Select(t => t.ClosedOn).Max();
                if (done is not null)
                {
                    Assert.Equal(done, e.LastServiceOn);
                }
            }
        }
    }

    /// <summary>
    /// Проверка самой сквозной проверки: подложенные нарушения — оплата клиента помимо заявки (двойной учёт денег), остаток без движения,
    /// выдача по заявке без списания со склада — она находит; убрали нарушение — снова сходится.
    /// </summary>
    [PostgresFact]
    public async Task S00_The_cross_check_catches_broken_invariants()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение", 3, 6_000);
        var id = await PaidTicketAsync(w, null);
        var part = await StockPartAsync(w, id, seal, 1);
        await SupplyAsync(w, id);
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        await PayAsync(w, id, "Bank", (await QuoteAsync(w, id)).Total, "п/п 1");
        await IssueAsync(w, id, part, 1);
        await AssertConsistentAsync(w);

        // Оплата клиента в журнале помимо заявки.
        var extra = await Crm(c => c.CreateReceiptAsync(w.Sales, new CrmReceiptInput(w.Client, null, Today, 1_000, "Bank", "п/п 2", null), default));
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => AssertConsistentAsync(w));
        await Crm(c => c.CancelReceiptAsync(w.Sales, extra, new CrmCancelInput("Ошибка"), default));
        await AssertConsistentAsync(w);

        // Остаток без движения.
        async Task Shift(decimal delta) => await DbAsync(async db =>
        {
            var balance = await db.ProcurementStockBalances.FirstAsync(b => b.ItemId == seal);
            balance.OnHand += delta;
            return await db.SaveChangesAsync();
        });
        await Shift(1);
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => AssertConsistentAsync(w));
        await Shift(-1);

        // Выдача отмечена в заявке, а со склада списано меньше.
        async Task Issued(decimal qty) => await DbAsync(async db =>
        {
            var row = await db.CrmServiceParts.FirstAsync(p => p.Id == part);
            row.IssuedQty = qty;
            return await db.SaveChangesAsync();
        });
        await Issued(0);
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => AssertConsistentAsync(w));
        await Issued(1);
        await AssertConsistentAsync(w);
    }

    // =====================================================================================================================================
    // Гарантия
    // =====================================================================================================================================

    /// <summary>1. Гарантийный ремонт без запчастей: статусы от обращения до выполнения; ни продаж, ни оплат, ни склада; расходы — выезд.</summary>
    [PostgresFact]
    public async Task S01_Warranty_repair_without_parts()
    {
        var w = await SeedAsync();
        var before = await TotalsAsync();

        // Обращение без инженера — «новая»; назначили инженера — «назначен инженер»; дата выезда — «запланирован выезд».
        var input = TicketInput(w, "Warranty", "Не включается клипсатор") with { EngineerId = null };
        var id = await Crm(c => c.CreateTicketAsync(w.HeadCtx, input, default));
        Assert.Equal("New", await StatusAsync(w, id));
        await Crm(c => c.UpdateTicketAsync(w.HeadCtx, id, input with { EngineerId = w.Engineer.Id }, default));
        Assert.Equal("Assigned", await StatusAsync(w, id));
        await Crm(c => c.UpdateTicketAsync(w.HeadCtx, id, input with { EngineerId = w.Engineer.Id, PlannedOn = Today }, default));
        Assert.Equal("Planned", await StatusAsync(w, id));

        // Выезд для клиента бесплатный (с ценой выезда гарантию не записать); расходы компании на дорогу — 50 000; запчасти не нужны.
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today, null, 2, 0, 50_000, "Осмотр: отошёл контакт питания"), default));
        Assert.Equal("InProgress", await StatusAsync(w, id));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Отошёл контакт питания", "Обжать контакт", true), default));
        var card = await CardAsync(w, id);
        Assert.Equal(("Diagnosed", true, false), (card.Ticket.Status, card.Details!.Warranty, card.Ticket.Billable));
        Assert.Null(card.Money);
        Assert.Empty(card.CloseProblems!);
        await Assert.ThrowsAsync<FieldConflictException>(() => PayAsync(w, id, "Bank", 1_000, "п/п 1"));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today, null, 1, 0, 0, null, VisitFee: 50_000), default)));

        // Ремонт на месте: результат — «ремонт завершён», подтверждение — «выполнена».
        await Crm(c => c.MarkRepairedAsync(w.Eng, id, new ServiceResultInput("Контакт обжат, клипсатор работает"), default));
        Assert.Equal("Repaired", await StatusAsync(w, id));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput(null), default));
        card = await CardAsync(w, id);
        Assert.Equal(("Done", Today, "Контакт обжат, клипсатор работает"), (card.Ticket.Status, card.Ticket.ClosedOn!.Value, card.Resolution));
        Assert.Equal((0m, 50_000m), (card.Costs!.WarrantyParts, card.Costs.Expenses));
        Assert.Empty(card.Documents!);
        Assert.Empty(await SalesAsync(id));
        var kinds = card.Events!.Select(e => e.Kind).ToHashSet();
        Assert.Superset(new HashSet<string> { "Created", "Updated", "Visit", "Diagnosis", "Repaired", "Closed" }, kinds);

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 0, services: 0, warrantyParts: 0, warrantyVisits: 50_000, received: 0);
    }

    /// <summary>2. Гарантийный ремонт с запчастями со склада: резерв, гарантийная выдача WR- по себестоимости, в продажи не входит.</summary>
    [PostgresFact]
    public async Task S02_Warranty_repair_with_parts_from_stock()
    {
        var w = await SeedAsync();
        var knife = await StockItemAsync(w, "Нож клипсатора", 5, 6_000);
        var before = await TotalsAsync();
        var id = await WarrantyTicketAsync(w, "Не режет клипсатор");

        // Список запчастей: цена для клиента 0, себестоимость — склад; на складе 5, свободно 5.
        var part = await StockPartAsync(w, id, knife, 2);
        var row = (await CardAsync(w, id)).PartLines.Single();
        Assert.Equal((0m, 0m, 6_000m, 5m, 5m, "new"), (row.Price!.Value, row.Amount, row.UnitCost!.Value, row.OnHand, row.Available, row.Stage));

        // Передать на склад: всё есть — резерв (остаток не меняется, свободное уменьшается), заявка снабжения сразу утверждена; «готово к выдаче».
        var request = await SupplyAsync(w, id);
        Assert.Equal((5m, 2m), await BalanceAsync(knife));
        var r = await DbAsync(db => db.ProcurementRequests.AsNoTracking().SingleAsync(x => x.Id == request));
        Assert.Equal((ProcurementRequestKind.Service, ProcurementRequestStatus.Approved, (Guid?)id), (r.Kind, r.Status, r.ServiceTicketId));
        row = (await CardAsync(w, id)).PartLines.Single();
        Assert.Equal(("ReadyToIssue", "reserved", 5m, 3m, 2m), (await StatusAsync(w, id), row.Stage, row.OnHand, row.Available, row.Reserved));

        // Гарантийная выдача инженеру: WR- со ссылкой на заявку, получатель, себестоимость; списано из резерва.
        var doc = await IssueAsync(w, id, part, 2);
        Assert.Equal((3m, 0m), await BalanceAsync(knife));
        var issued = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == doc));
        var move = await DbAsync(db => db.ProcurementStockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == doc));
        Assert.Equal((ProcurementStockDocumentKind.WarrantyIssue, (Guid?)id, $"Инженер {w.S}", (Guid?)w.Engineer.Id), (issued.Kind, issued.ServiceTicketId, issued.Receiver, issued.ActorId));
        Assert.Equal((ProcurementMovementKind.WarrantyIssue, -2m, (decimal?)6_000m), (move.Kind, move.Quantity, move.UnitCost));
        var card = await CardAsync(w, id);
        Assert.Equal(("PartsIssued", "issued", 12_000m), (card.Ticket.Status, card.PartLines.Single().Stage, card.Costs!.WarrantyParts));

        // Ремонт и выполнение; клиент ничего не платит, продаж нет.
        await Crm(c => c.MarkRepairedAsync(w.Eng, id, new ServiceResultInput("Нож заменён"), default));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput(null), default));
        Assert.Equal("Done", await StatusAsync(w, id));
        Assert.Empty(await SalesAsync(id));
        Assert.Equal((0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 0, services: 0, warrantyParts: 12_000, warrantyVisits: 80_000, received: 0);
    }

    /// <summary>
    /// 3. Гарантийный ремонт с заказом запчастей: заявка снабжения без согласования, инвойс, заказ сразу (без КП), оплата поставщику и
    /// растаможка, приход с затратами в себестоимости, резерв под заявку и уведомление инженеру, выдача по полной себестоимости.
    /// </summary>
    [PostgresFact]
    public async Task S03_Warranty_repair_with_ordered_parts()
    {
        var w = await SeedAsync();
        var before = await TotalsAsync();
        var id = await WarrantyTicketAsync(w, "Не крутит шнек");
        var part = await ArticlePartAsync(w, id, "SH", "Шнек подающий", 2);
        var item = (await PartAsync(part)).ItemId!.Value;

        // Нет на складе — всё к закупке, заявка снабжения сразу у снабжения: «ожидает инвойс».
        var request = await SupplyAsync(w, id);
        var ri = await RequestItemAsync(part);
        var requestItem = await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().SingleAsync(i => i.Id == ri));
        Assert.Equal((0m, 2m), (requestItem.FromStock, requestItem.ToPurchase));
        Assert.Equal(ProcurementRequestStatus.Approved, await DbAsync(db => db.ProcurementRequests.Where(x => x.Id == request).Select(x => x.Status).SingleAsync()));
        Assert.Equal(("AwaitingInvoice", "purchase"), (await StatusAsync(w, id), (await CardAsync(w, id)).PartLines.Single().Stage));

        // Инвойс поставщика, заказ без КП и оплаты клиента — «ожидает поступления запчастей».
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-301", (ri, 30_000));
        var order = await OrderAsync(w, supplier, offer, (ri, 2, 30_000));
        var card = await CardAsync(w, id);
        Assert.Equal(("WaitingParts", "ordered", 2m), (card.Ticket.Status, card.PartLines.Single().Stage, card.PartLines.Single().OnOrder));

        // Цены-ориентира у новой запчасти нет — заказ утверждал директор (общее правило снабжения).
        var approval = await DbAsync(db => db.ProcurementOrderApprovals.AsNoTracking().SingleAsync(a => a.OrderId == order));
        Assert.Equal((ProcurementApprovalDecision.Approved, w.DirectorUser.Id), (approval.Decision, approval.DeciderId));

        // Оплата поставщику по инвойсу, растаможка: пошлина 6 000 — в себестоимость.
        await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Payment", null, 60_000, null, PaidOn: Today), default));
        await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Duty", null, 6_000, "UZS", PaidOn: Today), default));
        await Orders(w, (o, c) => o.SetDeliveryAsync(c, order, new ProcurementDeliveryInput(Today, Today, "26001/10122026/0000301"), default));
        var purchase = (await CardAsync(w, id)).Purchases!.Single();
        Assert.Equal(("Order", "INV-301", 6_000m, $"Растаможено {Today:dd.MM.yyyy}"), (purchase.Kind, purchase.InvoiceNumber, purchase.CostsUzs, purchase.Delivery));
        Assert.Equal([new ServiceMoney("UZS", 60_000)], purchase.Paid);
        Assert.Equal(2, await DbAsync(db => db.FinancePlannedPayments.CountAsync(p => p.PurchaseOrderId == order)));

        // Приход: себестоимость 30 000 + 6 000 ÷ 2 = 33 000; поступившее — в резерв заявки; инженеру — уведомление; «готово к выдаче».
        var receipt = await ReceiveAsync(w, order, "НАКЛ-301", null, (ri, 2));
        Assert.Equal((2m, 2m), await BalanceAsync(item));
        Assert.Equal(33_000m, await DbAsync(db => db.ProcurementStockMovements.Where(m => m.DocumentId == receipt).Select(m => m.UnitCost!.Value).SingleAsync()));
        Assert.True(await NotifiedAsync(w.Engineer, "Поступило на склад"));
        card = await CardAsync(w, id);
        Assert.Equal(("ReadyToIssue", "Принято на склад"), (card.Ticket.Status, card.Purchases!.Single().Delivery));
        Assert.Contains(card.Events!, e => e.Kind == "Received");

        // Гарантийная выдача по себестоимости с затратами; выполнена.
        await IssueAsync(w, id, part, 2);
        Assert.Equal((0m, 0m), await BalanceAsync(item));
        Assert.Equal(("PartsIssued", 66_000m), (await StatusAsync(w, id), (await CardAsync(w, id)).Costs!.WarrantyParts));
        await Crm(c => c.MarkRepairedAsync(w.Eng, id, new ServiceResultInput("Шнек заменён"), default));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput(null), default));
        Assert.Equal("Done", await StatusAsync(w, id));
        Assert.Equal(ProcurementRequestStatus.Fulfilled, await DbAsync(db => db.ProcurementRequests.Where(x => x.Id == request).Select(x => x.Status).SingleAsync()));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 0, services: 0, warrantyParts: 66_000, warrantyVisits: 80_000, received: 0);
    }

    /// <summary>
    /// 4. Гарантийный ремонт с повторным выездом: выезд в той же заявке, другой инженер, дата; пока он запланирован — «ожидает повторного
    /// выезда» и выполнить нельзя; проведён — результат ремонта и выполнение; расходы обоих выездов — на гарантию.
    /// </summary>
    [PostgresFact]
    public async Task S04_Warranty_repair_with_a_revisit()
    {
        var w = await SeedAsync();
        var belt = await StockItemAsync(w, "Ремень привода", 3, 6_000);
        var before = await TotalsAsync();
        var id = await WarrantyTicketAsync(w, "Проскальзывает ремень");
        var part = await StockPartAsync(w, id, belt, 1);
        await SupplyAsync(w, id);

        // Повторный выезд в рамках той же заявки: назначен второй инженер, дата.
        var revisit = await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today, w.Engineer2.Id, null, null, null, "Заменить ремень", "Planned"), default));
        Assert.Equal("ReadyToIssue", await StatusAsync(w, id));
        var blocked = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Готово"), default)));
        Assert.Contains("запланированный выезд", blocked.Message);

        // Ремень выдан второму инженеру — «ожидает повторного выезда»; выполнить всё ещё нельзя.
        await IssueAsync(w, id, part, 1, receiver: w.Engineer2.FullName);
        Assert.Equal("AwaitingRevisit", await StatusAsync(w, id));
        Assert.Equal(w.Engineer2.FullName, await DbAsync(db => db.ProcurementStockDocuments.Where(d => d.ServiceTicketId == id).Select(d => d.Receiver).SingleAsync()));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Готово"), default)));

        // Повторный выезд состоялся: часы, расходы, что сделано — «запчасти выданы»; результат ремонта; выполнена.
        await Crm(c => c.UpdateVisitAsync(w.Eng, revisit, new ServiceVisitInput(Today, w.Engineer2.Id, 1.5m, 0, 60_000, "Ремень заменён, натяжение отрегулировано", "Done"), default));
        var card = await CardAsync(w, id);
        Assert.Equal("PartsIssued", card.Ticket.Status);
        Assert.Equal([("Done", w.Engineer.FullName), ("Done", w.Engineer2.FullName)], card.Visits.OrderBy(v => v.Date).Select(v => (v.Status, v.Engineer!.Name)));
        await Crm(c => c.MarkRepairedAsync(w.Eng, id, new ServiceResultInput("Ремень заменён на повторном выезде"), default));
        Assert.Equal("Repaired", await StatusAsync(w, id));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput(null), default));
        card = await CardAsync(w, id);
        Assert.Equal(("Done", 6_000m, 140_000m, 2), (card.Ticket.Status, card.Costs!.WarrantyParts, card.Costs.Expenses, card.Ticket.Visits));
        // В истории: первый выезд, запланирован повторный, повторный проведён.
        Assert.Equal(3, card.Events!.Count(e => e.Kind == "Visit"));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 0, services: 0, warrantyParts: 6_000, warrantyVisits: 140_000, received: 0);
    }

    // =====================================================================================================================================
    // Платный ремонт: КП по складу, по инвойсу, смешанное
    // =====================================================================================================================================

    /// <summary>
    /// 5. Негарантийный ремонт, всё на складе (вариант А): КП по себестоимости склада с наценкой, выезд, диагностика и работы — отдельными
    /// строками; условия оплаты и срок; выдача — продажа; выполнение продаёт услуги; продано ровно на итог КП.
    /// </summary>
    [PostgresFact]
    public async Task S05_Paid_repair_with_all_parts_in_stock()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение насоса", 5, 6_000);
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 300_000);
        var part = await StockPartAsync(w, id, seal, 2);
        await SupplyAsync(w, id);
        Assert.Equal(("Diagnosed", (5m, 2m)), (await StatusAsync(w, id), await BalanceAsync(seal)));

        // КП: 6 000 ÷ 0,6 = 10 000 за уплотнение; 570 000 + НДС 68 400 = 638 400; 100 % предоплата; всё в наличии.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        var quote = await QuoteAsync(w, id);
        Assert.Equal([("Manual", 150_000m), ("Manual", 100_000m), ("Manual", 300_000m), ("Stock", 20_000m)], quote.Lines.Select(l => (l.Source, l.Amount)));
        Assert.Equal((2m, 10_000m, 6_000m), (quote.Lines[3].Quantity, quote.Lines[3].Price, quote.Lines[3].UnitCost!.Value));
        Assert.Equal((570_000m, 68_400m, 638_400m), (quote.Subtotal, quote.VatAmount, quote.Total));
        Assert.Equal(("100% предоплата", "Запчасти в наличии на складе"), (quote.PaymentTerms, quote.DeliveryTime));
        var row = (await CardAsync(w, id)).PartLines.Single();
        Assert.Equal(("Stock", 20_000m, 6_000m), (row.PriceSource, row.Amount, row.UnitCost!.Value));

        // Выставлено — «ожидает согласования КП»; согласовано — «ожидает оплаты»; до оплаты не выдать.
        await QuoteStatusAsync(w, id, "Sent");
        Assert.Equal("QuoteSent", await StatusAsync(w, id));
        await QuoteStatusAsync(w, id, "Accepted");
        Assert.Equal("AwaitingPayment", await StatusAsync(w, id));
        await Assert.ThrowsAsync<FieldConflictException>(() => IssueAsync(w, id, part, 2));

        // Оплата по счёту — «готово к выдаче»; выдача — продажа SL- и списание SHP- из резерва — «запчасти выданы».
        await Crm(c => c.SetQuoteInvoiceAsync(w.Eng, id, new ServiceInvoiceInput("СЧ-501"), default));
        await PayAsync(w, id, "Bank", 638_400, "п/п 501");
        Assert.Equal("ReadyToIssue", await StatusAsync(w, id));
        var shipment = await IssueAsync(w, id, part, 2);
        Assert.Equal((3m, 0m), await BalanceAsync(seal));
        Assert.Equal(ProcurementStockDocumentKind.Sale, await DbAsync(db => db.ProcurementStockDocuments.Where(d => d.Id == shipment).Select(d => d.Kind).SingleAsync()));
        Assert.Equal("PartsIssued", await StatusAsync(w, id));

        // Выполнена: услуги — продажей; продано ровно на итог КП, расчёты закрыты.
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Уплотнения заменены"), default));
        var sales = await SalesAsync(id);
        Assert.Equal((22_400m, 616_000m), (Posted(sales, true), Posted(sales, false)));
        var card = await CardAsync(w, id);
        Assert.Equal(("Done", 638_400m, 0m), (card.Ticket.Status, card.Money!.Sold, card.Money.Balance));
        Assert.Equal((0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 22_400, services: 616_000, warrantyParts: 0, warrantyVisits: 0, received: 638_400);
    }

    /// <summary>
    /// 6. Негарантийный ремонт, всех запчастей нет (вариант Б): без инвойса КП не собрать; инвойс поставщика — цены «под заказ» с пошлиной и
    /// наценкой; заказ — только после согласования и оплаты; приход, выдача, выполнение.
    /// </summary>
    [PostgresFact]
    public async Task S06_Paid_repair_with_all_parts_missing()
    {
        var w = await SeedAsync();
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 200_000);
        var valve = await ArticlePartAsync(w, id, "KV", "Клапан гидравлический", 2);
        var sensor = await ArticlePartAsync(w, id, "DP", "Датчик давления", 1);

        // Цен поставщика ещё нет — КП не собрать; в снабжение — за инвойсом: «ожидает инвойс», снабжению — «нужна цена».
        var noPrice = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default)));
        Assert.Contains("снабжение", noPrice.Message);
        var request = await SupplyAsync(w, id);
        Assert.Equal("AwaitingInvoice", await StatusAsync(w, id));
        Assert.True(await NotifiedAsync(w.SupplyUser, "нужна цена"));
        var (valveRi, sensorRi) = (await RequestItemAsync(valve), await RequestItemAsync(sensor));

        // Инвойс: клапан 30 000, датчик 9 000 — инженеру «можно собрать КП»; «диагностика завершена».
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-601", (valveRi, 30_000), (sensorRi, 9_000));
        Assert.Equal("Diagnosed", await StatusAsync(w, id));
        Assert.True(await NotifiedAsync(w.Engineer, "можно собрать КП"));

        // КП «под заказ»: (30 000 + 10 %) ÷ 0,6 = 55 000; (9 000 + 10 %) ÷ 0,6 = 16 500 → 17 000; 577 000 + НДС 69 240 = 646 240.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        var quote = await QuoteAsync(w, id);
        Assert.Equal([("Order", 2m, 55_000m), ("Order", 1m, 17_000m)], quote.Lines.Where(l => l.ItemId != null).Select(l => (l.Source, l.Quantity, l.Price)));
        Assert.Equal((577_000m, 69_240m, 646_240m), (quote.Subtotal, quote.VatAmount, quote.Total));
        Assert.Equal("Недостающие запчасти — до 14 дн. с момента оплаты", quote.DeliveryTime);
        var rows = (await CardAsync(w, id)).PartLines.ToDictionary(p => p.Id);
        Assert.Equal(("Invoice", 30_000m, "Invoice", 9_000m), (rows[valve].PriceSource, rows[valve].InvoiceCost!.Value, rows[sensor].PriceSource, rows[sensor].InvoiceCost!.Value));

        // Согласовано — «ожидает оплаты»; заказ до оплаты — нельзя; оплачено — «оплачено», снабжению — «можно заказывать».
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        Assert.Equal("AwaitingPayment", await StatusAsync(w, id));
        await Assert.ThrowsAsync<FieldConflictException>(() => OrderAsync(w, supplier, offer, (valveRi, 2, 30_000), (sensorRi, 1, 9_000)));
        await PayAsync(w, id, "Bank", 646_240, "п/п 601");
        Assert.Equal("Paid", await StatusAsync(w, id));
        Assert.True(await NotifiedAsync(w.SupplyUser, "можно заказывать"));

        // Заказ — «ожидает поступления»; приход — «готово к выдаче»; выдача; выполнена.
        var order = await OrderAsync(w, supplier, offer, (valveRi, 2, 30_000), (sensorRi, 1, 9_000));
        Assert.Equal("WaitingParts", await StatusAsync(w, id));
        await ReceiveAsync(w, order, "НАКЛ-601", null, (valveRi, 2), (sensorRi, 1));
        Assert.Equal("ReadyToIssue", await StatusAsync(w, id));
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(valve, 2), new(sensor, 1)]), default));
        Assert.Equal("PartsIssued", await StatusAsync(w, id));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Клапан и датчик заменены"), default));
        var sales = await SalesAsync(id);
        Assert.Equal((142_240m, 504_000m), (Posted(sales, true), Posted(sales, false)));
        Assert.Equal(("Done", 0m), (await StatusAsync(w, id), (await CardAsync(w, id)).Money!.Balance));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 142_240, services: 504_000, warrantyParts: 0, warrantyVisits: 0, received: 646_240);
    }

    /// <summary>
    /// 7. Негарантийный ремонт, часть на складе, часть нет (вариант В): склад — по себестоимости, недостающее — по инвойсу, одно КП с
    /// источником цены по строке; предоплата 50 % наличными; имеющееся выдаётся сразу, остальное — после прихода; выполнена с долгом,
    /// остаток оплачен потом.
    /// </summary>
    [PostgresFact]
    public async Task S07_Paid_repair_with_parts_partly_in_stock()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение", 2, 6_000);
        var belt = await StockItemAsync(w, "Ремень", 1, 12_000);
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 100_000);
        var x = await StockPartAsync(w, id, seal, 2);
        var y = await StockPartAsync(w, id, belt, 3);
        var z = await ArticlePartAsync(w, id, "PM", "Помпа", 1);

        // Имеющееся — в резерв (уплотнения 2, ремень 1), недостающее — в снабжение за инвойсом.
        var request = await SupplyAsync(w, id);
        Assert.Equal(((2m, 2m), (1m, 1m)), (await BalanceAsync(seal), await BalanceAsync(belt)));
        Assert.Equal("AwaitingInvoice", await StatusAsync(w, id));
        var (yRi, zRi) = (await RequestItemAsync(y), await RequestItemAsync(z));
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-701", (yRi, 9_000), (zRi, 30_000));

        // Одно КП: уплотнения и 1 ремень — «в наличии» по складу, 2 ремня и помпа — «под заказ» по инвойсу; 479 000 + НДС 57 480 = 536 480.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { PrepaymentPercent = 50 }, default));
        var quote = await QuoteAsync(w, id);
        Assert.Equal([("Stock", 2m, 10_000m), ("Stock", 1m, 20_000m), ("Order", 2m, 17_000m), ("Order", 1m, 55_000m)],
            quote.Lines.Where(l => l.ItemId != null).Select(l => (l.Source, l.Quantity, l.Price)));
        Assert.Equal((479_000m, 57_480m, 536_480m), (quote.Subtotal, quote.VatAmount, quote.Total));
        var rows = (await CardAsync(w, id)).PartLines.ToDictionary(p => p.Id);
        Assert.Equal(("Stock", "Stock,Invoice", "Invoice"), (rows[x].PriceSource, rows[y].PriceSource, rows[z].PriceSource));

        // Согласовано, предоплата 50 % (268 240) наличными инженеру — «оплачено»; заказ — «ожидает поступления».
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        Assert.Equal(268_240m, (await CardAsync(w, id)).Money!.Required);
        var cash = await PayAsync(w, id, "Cash", 268_240);
        Assert.Equal("Paid", await StatusAsync(w, id));
        var order = await OrderAsync(w, supplier, offer, (yRi, 2, 9_000), (zRi, 1, 30_000));
        Assert.Equal("WaitingParts", await StatusAsync(w, id));

        // Имеющееся на складе выдаётся сразу, заявка ждёт остальное.
        await IssueAsync(w, id, x, 2);
        Assert.Equal(((0m, 0m), "WaitingParts"), (await BalanceAsync(seal), await StatusAsync(w, id)));
        await ReceiveAsync(w, order, "НАКЛ-701", null, (yRi, 2), (zRi, 1));
        Assert.Equal(((3m, 3m), "ReadyToIssue"), (await BalanceAsync(belt), await StatusAsync(w, id)));
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(y, 3), new(z, 1)]), default));
        Assert.Equal(((0m, 0m), "PartsIssued"), (await BalanceAsync(belt), await StatusAsync(w, id)));

        // Выполнена с долгом (оплачено 50 %); касса принимает наличные инженера, остаток — по счёту.
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Заменены уплотнения, ремень и помпа"), default));
        var card = await CardAsync(w, id);
        Assert.Equal(("Done", 536_480m, 268_240m), (card.Ticket.Status, card.Money!.Sold, card.Money.Balance));
        Assert.Equal(536_480m, (await LedgerAsync(w)).Debt); // наличные ещё у инженера — в журнале оплат клиента их нет
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-701"), default));
        await PayAsync(w, id, "Bank", 268_240, "п/п 702");
        Assert.Equal((0m, 0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance, (await CardAsync(w, id)).Money!.Balance));
        var sales = await SalesAsync(id);
        Assert.Equal((144_480m, 392_000m), (Posted(sales, true), Posted(sales, false)));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 144_480, services: 392_000, warrantyParts: 0, warrantyVisits: 0, received: 536_480);
    }

    // =====================================================================================================================================
    // Оплаты
    // =====================================================================================================================================

    /// <summary>
    /// 8. КП оплачено наличными до поступления запчастей: оплата учтена, склад не тронут (ни движений, ни фиктивного остатка), выдать нечего,
    /// «ожидает поступления»; касса приходует наличные — одна оплата клиента; после прихода — выдача и списание; доходом наличные второй
    /// раз не становятся.
    /// </summary>
    [PostgresFact]
    public async Task S08_Quote_paid_in_cash_before_the_parts_arrive()
    {
        var w = await SeedAsync();
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 100_000);
        var knife = await ArticlePartAsync(w, id, "NK", "Нож куттера", 1);
        var item = (await PartAsync(knife)).ItemId!.Value;
        var request = await SupplyAsync(w, id);
        var ri = await RequestItemAsync(knife);
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-801", (ri, 30_000));

        // КП 405 000 + НДС 48 600 = 453 600, 100 % предоплата; согласовано.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        Assert.Equal(453_600m, (await QuoteAsync(w, id)).Total);
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");

        // Клиент отдал наличные инженеру: для заявки оплачено — «оплачено»; в журнале оплат клиента — ещё нет; кассе — уведомление.
        var cash = await PayAsync(w, id, "Cash", 453_600);
        var card = await CardAsync(w, id);
        Assert.Equal(("Paid", 453_600m, 453_600m, 0m), (card.Ticket.Status, card.Money!.Paid, card.Money.AtEngineer, card.Money.Posted));
        Assert.Empty(await ReceiptsAsync(w.Client));
        Assert.True(await NotifiedAsync(w.Cashier, "Наличные у инженера"));

        // Запчасти нет: склад не тронут, выдать нечего, ни продажи, ни списания.
        Assert.Equal((0m, 0m), await BalanceAsync(item));
        var early = await Assert.ThrowsAsync<FieldConflictException>(() => IssueAsync(w, id, knife, 1));
        Assert.Contains("резерва на складе нет", early.Message);
        Assert.Equal(0, await DbAsync(db => db.ProcurementStockMovements.CountAsync(m => m.ItemId == item)));
        Assert.Empty(await SalesAsync(id));
        Assert.Equal("purchase", (await CardAsync(w, id)).PartLines.Single().Stage);

        // Заказ — «ожидает поступления запчастей»; касса приходует наличные (ПКО) — одна оплата клиента, пока — аванс.
        var order = await OrderAsync(w, supplier, offer, (ri, 1, 30_000));
        Assert.Equal("WaitingParts", await StatusAsync(w, id));
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-801"), default));
        Assert.Equal([(453_600m, CrmReceiptMethod.Cash, "ПКО-801")], (await ReceiptsAsync(w.Client)).Select(r => (r.Amount, r.Method, r.DocumentNumber)));
        Assert.Equal((0m, 453_600m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));
        Assert.Equal("WaitingParts", await StatusAsync(w, id));

        // Поступило фактически 1 — «готово к выдаче»; выдача клиенту — продажа и списание по заявке; оплата второй раз не появляется.
        await ReceiveAsync(w, order, "НАКЛ-801", null, (ri, 1));
        Assert.Equal(("ReadyToIssue", (1m, 1m)), (await StatusAsync(w, id), await BalanceAsync(item)));
        var shipment = await IssueAsync(w, id, knife, 1);
        Assert.Equal(((0m, 0m), "PartsIssued"), (await BalanceAsync(item), await StatusAsync(w, id)));
        var doc = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == shipment));
        Assert.Equal((ProcurementStockDocumentKind.Sale, (Guid?)id, (Guid?)w.Engineer.Id), (doc.Kind, doc.ServiceTicketId, doc.ActorId));
        Assert.Single(await ReceiptsAsync(w.Client));

        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Нож заменён"), default));
        var sales = await SalesAsync(id);
        Assert.Equal((61_600m, 392_000m), (Posted(sales, true), Posted(sales, false)));
        Assert.Equal((0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));
        Assert.Single(await ReceiptsAsync(w.Client));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 61_600, services: 392_000, warrantyParts: 0, warrantyVisits: 0, received: 453_600);
    }

    /// <summary>
    /// 9. КП оплачено безналично: счёт на оплату по КП; поступление по выписке — сразу оплата клиента с номером п/п и счёта; имеющееся —
    /// выдаётся, недостающее — заказывается; после прихода — выдача.
    /// </summary>
    [PostgresFact]
    public async Task S09_Quote_paid_by_bank_transfer()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение", 2, 6_000);
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 100_000);
        var x = await StockPartAsync(w, id, seal, 1);
        var z = await ArticlePartAsync(w, id, "PM", "Помпа", 1);
        var request = await SupplyAsync(w, id);
        var zRi = await RequestItemAsync(z);
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-901", (zRi, 30_000));

        // КП 415 000 + НДС 49 800 = 464 800; счёт на оплату — в КП и в истории.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        await QuoteStatusAsync(w, id, "Sent");
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.SetQuoteInvoiceAsync(w.Eng, id, new ServiceInvoiceInput("СЧ-901", Today.AddDays(-1)), default)));
        await Crm(c => c.SetQuoteInvoiceAsync(w.Eng, id, new ServiceInvoiceInput("СЧ-901", Today), default));
        await QuoteStatusAsync(w, id, "Accepted");
        var card = await CardAsync(w, id);
        Assert.Equal((464_800m, "СЧ-901", (DateOnly?)Today), (card.Money!.QuoteTotal!.Value, card.Money.InvoiceNumber, card.Money.InvoicedOn));

        // Безнал записывает только касса и только с номером платёжного документа.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Bank", 464_800, DocumentNumber: "п/п 9"), default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 464_800), default)));

        // Поступление по выписке: оплата проведена сразу, в журнале — оплата клиента с номером п/п и счётом; «оплачено».
        var bank = await Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 464_800, Today, "п/п 901"), default));
        var receipt = (await ReceiptsAsync(w.Client)).Single();
        Assert.Equal((464_800m, CrmReceiptMethod.Bank, "п/п 901", Today), (receipt.Amount, receipt.Method, receipt.DocumentNumber, receipt.Date));
        Assert.Contains("счёт № СЧ-901", receipt.Notes);
        var payment = (await CardAsync(w, id)).Money!.Payments.Single();
        Assert.Equal((bank, "Bank", "Posted", "СЧ-901", "п/п 901", w.Cashier.FullName), (payment.Id, payment.Method, payment.Status, payment.InvoiceNumber, payment.DocumentNumber,
            payment.PostedBy));
        Assert.Equal("Paid", await StatusAsync(w, id));

        // Имеющееся — выдаётся сразу; недостающее — заказ, приход, выдача.
        await IssueAsync(w, id, x, 1);
        var order = await OrderAsync(w, supplier, offer, (zRi, 1, 30_000));
        Assert.Equal("WaitingParts", await StatusAsync(w, id));
        await ReceiveAsync(w, order, "НАКЛ-901", null, (zRi, 1));
        await IssueAsync(w, id, z, 1);
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Помпа и уплотнение заменены"), default));
        var sales = await SalesAsync(id);
        Assert.Equal((72_800m, 392_000m), (Posted(sales, true), Posted(sales, false)));
        Assert.Equal(("Done", 0m), (await StatusAsync(w, id), (await CardAsync(w, id)).Money!.Balance));
        Assert.Single(await ReceiptsAsync(w.Client));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 72_800, services: 392_000, warrantyParts: 0, warrantyVisits: 0, received: 464_800);
    }

    /// <summary>
    /// 10. Частичная оплата: предоплата 50 %; первой частью её не набрать — выдачи нет; добрали — выдача; выполнена с долгом; остаток —
    /// несколькими оплатами (наличные инженера, касса, банк) до нуля.
    /// </summary>
    [PostgresFact]
    public async Task S10_Partial_payments()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение насоса", 2, 6_000);
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 300_000);
        var part = await StockPartAsync(w, id, seal, 2);
        await SupplyAsync(w, id);

        // КП 638 400, предоплата 50 % — 319 200.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { PrepaymentPercent = 50 }, default));
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        Assert.Equal((638_400m, 319_200m), ((await CardAsync(w, id)).Money!.QuoteTotal!.Value, (await CardAsync(w, id)).Money!.Required));

        // Первая часть — 100 000 наличными инженеру: предоплата не набрана — «ожидает оплаты», выдачи нет.
        var cash = await PayAsync(w, id, "Cash", 100_000);
        Assert.Equal("AwaitingPayment", await StatusAsync(w, id));
        var early = await Assert.ThrowsAsync<FieldConflictException>(() => IssueAsync(w, id, part, 2));
        Assert.Contains("выдача после оплаты", early.Message);

        // Вторая часть — 219 200 по счёту: набрано 319 200 — «готово к выдаче»; выдача.
        await PayAsync(w, id, "Bank", 219_200, "п/п 1001");
        Assert.Equal("ReadyToIssue", await StatusAsync(w, id));
        await IssueAsync(w, id, part, 2);

        // Выполнена с долгом: продано 638 400, оплачено 319 200; в дебиторке — без наличных инженера (они ещё не в кассе).
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Уплотнения заменены"), default));
        var card = await CardAsync(w, id);
        Assert.Equal(("Done", 638_400m, 319_200m, 319_200m), (card.Ticket.Status, card.Money!.Sold, card.Money.Paid, card.Money.Balance));
        Assert.Equal(419_200m, (await LedgerAsync(w)).Debt);

        // Остаток: касса принимает наличные инженера, затем 200 000 по счёту и 119 200 наличными в кассу (сразу с ПКО) — долга нет.
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-1001"), default));
        Assert.Equal(319_200m, (await LedgerAsync(w)).Debt);
        await PayAsync(w, id, "Bank", 200_000, "п/п 1002");
        Assert.Equal(119_200m, (await LedgerAsync(w)).Debt);
        await Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Cash", 119_200, DocumentNumber: "ПКО-1003", Posted: true), default));
        card = await CardAsync(w, id);
        Assert.Equal(("Done", 638_400m, 0m), (card.Ticket.Status, card.Money!.Paid, card.Money.Balance));
        Assert.Equal(["Posted", "Posted", "Posted", "Posted"], card.Money.Payments.Select(p => p.Status));
        Assert.Equal((0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));
        Assert.Equal([100_000m, 119_200m, 200_000m, 219_200m], (await ReceiptsAsync(w.Client)).Select(r => r.Amount).Order());

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 22_400, services: 616_000, warrantyParts: 0, warrantyVisits: 0, received: 638_400);
    }

    // =====================================================================================================================================
    // Поступление и выдача
    // =====================================================================================================================================

    /// <summary>
    /// 11. Поступление запчастей от поставщика: частями; затраты по заказу — в себестоимость каждой поступившей единицы; поступившее —
    /// в резерв заявки (свободный остаток не растёт), инженеру — уведомление; запись о наличных оказалась ошибочной — поступившее ждёт оплату
    /// («запчасти поступили»), после оплаты — «готово к выдаче».
    /// </summary>
    [PostgresFact]
    public async Task S11_Parts_arrive_from_the_supplier()
    {
        var w = await SeedAsync();
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, null);
        var part = await ArticlePartAsync(w, id, "TN", "ТЭН", 3);
        var item = (await PartAsync(part)).ItemId!.Value;
        var request = await SupplyAsync(w, id);
        var ri = await RequestItemAsync(part);
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-1101", (ri, 30_000));

        // КП: выезд, диагностика и 3 ТЭНа по 55 000 — 415 000 + НДС 49 800 = 464 800; предоплата 50 % — 232 400 наличными инженеру.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { PrepaymentPercent = 50 }, default));
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        var cash = await PayAsync(w, id, "Cash", 232_400);
        Assert.Equal("Paid", await StatusAsync(w, id));

        // Заказ 3 × 30 000, оплата поставщику и пошлина 9 000 в себестоимость — по 3 000 на единицу.
        var order = await OrderAsync(w, supplier, offer, (ri, 3, 30_000));
        await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Payment", null, 90_000, null, PaidOn: Today), default));
        await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Duty", null, 9_000, "UZS", PaidOn: Today), default));
        Assert.Equal("WaitingParts", await StatusAsync(w, id));

        // Запись о наличных ошибочная (клиент денег не передал) — отменена: «ожидает оплаты».
        await Crm(c => c.CancelPaymentAsync(w.HeadCtx, cash, new ServicePaymentCancelInput("Клиент деньги не передал — запись ошибочная"), default));
        Assert.Equal("AwaitingPayment", await StatusAsync(w, id));

        // Первая поставка — 2 из 3: в резерв заявки, себестоимость 33 000; инженеру уведомление; ждём остальное.
        var first = await ReceiveAsync(w, order, "НАКЛ-1101", null, (ri, 2));
        Assert.Equal((2m, 2m), await BalanceAsync(item));
        Assert.Equal(33_000m, await DbAsync(db => db.ProcurementStockMovements.Where(m => m.DocumentId == first).Select(m => m.UnitCost!.Value).SingleAsync()));
        Assert.True(await NotifiedAsync(w.Engineer, "Поступило на склад"));
        var card = await CardAsync(w, id);
        Assert.Equal(("AwaitingPayment", 2m, 1m), (card.Ticket.Status, card.PartLines.Single().Reserved, card.PartLines.Single().OnOrder));
        Assert.Equal(2m, card.Purchases!.Single(p => p.Kind == "Order").Lines.Single().Received);

        // Вторая поставка — последняя единица: всё пришло, оплата не набрана — «запчасти поступили».
        var second = await ReceiveAsync(w, order, "НАКЛ-1102", null, (ri, 1));
        Assert.Equal((3m, 3m), await BalanceAsync(item));
        Assert.Equal(33_000m, await DbAsync(db => db.ProcurementStockMovements.Where(m => m.DocumentId == second).Select(m => m.UnitCost!.Value).SingleAsync()));
        card = await CardAsync(w, id);
        Assert.Equal(("PartsArrived", "reserved", "Принято на склад"), (card.Ticket.Status, card.PartLines.Single().Stage, card.Purchases!.Single(p => p.Kind == "Order").Delivery));
        Assert.Equal(2, card.Events!.Count(e => e.Kind == "Received"));
        await Assert.ThrowsAsync<FieldConflictException>(() => IssueAsync(w, id, part, 3));

        // Оплата по счёту — «готово к выдаче»; выдача, выполнена с долгом за вторую половину.
        await PayAsync(w, id, "Bank", 232_400, "п/п 1101");
        Assert.Equal("ReadyToIssue", await StatusAsync(w, id));
        await IssueAsync(w, id, part, 3);
        Assert.Equal((33_000m, (0m, 0m)), ((await PartAsync(part)).UnitCost!.Value, await BalanceAsync(item)));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("ТЭНы заменены"), default));
        Assert.Equal((464_800m, 232_400m), ((await CardAsync(w, id)).Money!.Sold, (await CardAsync(w, id)).Money!.Balance));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 184_800, services: 280_000, warrantyParts: 0, warrantyVisits: 0, received: 232_400);
    }

    /// <summary>
    /// 12. Выдача и списание после поступления: резерв заявки не отдать другому клиенту и не списать со склада; выдача частями — каждая
    /// продажей и списанием с ответственным, датой и ссылкой на заявку; больше нужного — нельзя.
    /// </summary>
    [PostgresFact]
    public async Task S12_Issue_and_write_off_after_arrival()
    {
        var w = await SeedAsync();
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, null);
        var part = await ArticlePartAsync(w, id, "NZ", "Нож зачистной", 2);
        var item = (await PartAsync(part)).ItemId!.Value;
        var request = await SupplyAsync(w, id);
        var ri = await RequestItemAsync(part);
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-1201", (ri, 30_000));

        // КП 360 000 + НДС 43 200 = 403 200, оплата после выполнения: согласовано — заказ сразу; приход — «готово к выдаче».
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { PrepaymentPercent = 0 }, default));
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        Assert.Equal("QuoteAccepted", await StatusAsync(w, id));
        var order = await OrderAsync(w, supplier, offer, (ri, 2, 30_000));
        await ReceiveAsync(w, order, "НАКЛ-1201", null, (ri, 2));
        Assert.Equal(("ReadyToIssue", (2m, 2m)), (await StatusAsync(w, id), await BalanceAsync(item)));

        // Резерв уменьшает свободное, не остаток: другому клиенту тот же артикул (та же карточка) — только к закупке; кладовщик не спишет.
        var (other, otherMachine) = await OtherClientAsync(w);
        var foreign = await PaidTicketAsync(w, null, "Нужен такой же нож", other, otherMachine);
        var foreignPart = await ArticlePartAsync(w, foreign, "NZ", "Нож", 1);
        Assert.Equal(item, (await PartAsync(foreignPart)).ItemId);
        await SupplyAsync(w, foreign);
        var foreignItem = await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().SingleAsync(i => i.RequestId == db.ProcurementRequests
            .Where(r => r.ServiceTicketId == foreign).Select(r => r.Id).Single()));
        Assert.Equal((0m, 1m), (foreignItem.FromStock, foreignItem.ToPurchase));
        var option = (await Crm(c => c.ServicePartOptionsAsync($"NZ-{w.S}", foreign, 20, default))).Single(o => o.ItemId == item);
        Assert.Equal((2m, 0m), (option.OnHand, option.Available));
        await Assert.ThrowsAsync<FieldConflictException>(() => As(w.KeeperUser, Keeper, (sp, c) => sp.GetRequiredService<ProcurementStockService>().WriteOffAsync(c,
            new ProcurementStockOperationInput([new(item, 1)], "Брак"), default)));
        Assert.Equal((2m, 2m), await BalanceAsync(item));

        // Выдача частями: первая — продажа и списание SHP- по заявке, кто выдал, кому, когда; из резерва; «готово к выдаче» — ещё одна.
        var firstDoc = await IssueAsync(w, id, part, 1);
        var doc = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == firstDoc));
        var move = await DbAsync(db => db.ProcurementStockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == firstDoc));
        var sale = (await SalesAsync(id)).Single();
        Assert.Equal((ProcurementStockDocumentKind.Sale, (Guid?)id, (Guid?)w.Engineer.Id, $"Инженер {w.S}", sale.Number),
            (doc.Kind, doc.ServiceTicketId, doc.ActorId, doc.Receiver, doc.Reference));
        Assert.Equal((ProcurementMovementKind.Sale, -1m, 2m, 1m, (Guid?)ri), (move.Kind, move.Quantity, move.BalanceBefore, move.BalanceAfter, move.RequestItemId));
        Assert.Equal(((Guid?)firstDoc, Today, 61_600m, (Guid?)part, (Guid?)item), (sale.StockDocumentId, sale.Date, sale.Lines.Single().Amount, sale.Lines.Single().ServicePartId,
            sale.Lines.Single().ItemId));
        Assert.Equal((1m, 1m), await BalanceAsync(item));
        Assert.Equal("ReadyToIssue", await StatusAsync(w, id));

        // Больше нужного — нельзя; вторая — остаток; резерв выдан полностью.
        await Assert.ThrowsAsync<FieldConflictException>(() => IssueAsync(w, id, part, 2));
        await IssueAsync(w, id, part, 1);
        Assert.Equal(((0m, 0m), "PartsIssued"), (await BalanceAsync(item), await StatusAsync(w, id)));
        var reservation = await DbAsync(db => db.ProcurementStockReservations.AsNoTracking().SingleAsync(r => r.RequestItemId == ri));
        Assert.Equal((2m, ProcurementReservationStatus.Issued), (reservation.Issued, reservation.Status));
        var card = await CardAsync(w, id);
        Assert.Equal(2, card.Documents!.Count);
        Assert.Equal(2, card.Events!.Count(e => e.Kind == "Issued" && e.Text.Contains("получил")));

        // Выполнена с долгом (оплата после выполнения): в дебиторке клиента — 403 200, в его истории — обе продажи запчастей и услуги.
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Ножи заменены"), default));
        var ledger = await LedgerAsync(w);
        Assert.Equal((403_200m, (DateOnly?)Today, 3), (ledger.Debt, ledger.LastSale, ledger.Sales.Select(s => s.SaleDocumentId).Distinct().Count()));
        Assert.Equal("AwaitingInvoice", await StatusAsync(w, foreign));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 123_200, services: 280_000, warrantyParts: 0, warrantyVisits: 0, received: 0);
    }

    // =====================================================================================================================================
    // Повтор операций, отмена, возврат
    // =====================================================================================================================================

    /// <summary>
    /// 13. Повторная выдача или повторное проведение одной операции: повтор формы с тем же ключом и одновременные запросы — передача в
    /// снабжение, приход по заказу, оплата поставщику, оплата клиента, проведение кассой, выдача, возврат, выполнение, возврат денег — каждое
    /// проводится один раз.
    /// </summary>
    [PostgresFact]
    public async Task S13_Repeated_and_simultaneous_operations_run_once()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение", 4, 6_000);
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, null);
        var part = await StockPartAsync(w, id, seal, 2);

        // Передача в снабжение: два одновременных нажатия одной формы — одна заявка снабжения, резерв один раз.
        var key = Guid.NewGuid();
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(key), default)))));
        Assert.Null(await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(key), default)));
        Assert.Equal(1, await DbAsync(db => db.ProcurementRequests.CountAsync(r => r.ServiceTicketId == id)));
        Assert.Equal((4m, 2m), await BalanceAsync(seal));

        // КП 270 000 + НДС 32 400 = 302 400, 100 % предоплата.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");

        // Оплата наличными: две одновременные отправки и повтор формы — одна запись.
        key = Guid.NewGuid();
        var ids = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => PayAsync(w, id, "Cash", 302_400, key: key))));
        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(ids[0], await PayAsync(w, id, "Cash", 302_400, key: key));
        Assert.Equal(1, await DbAsync(db => db.CrmServicePayments.CountAsync(p => p.TicketId == id)));

        // Касса проводит одну оплату двумя одновременными нажатиями и ещё раз — одна оплата клиента с первым номером ПКО.
        var posts = await Task.WhenAll(Enumerable.Range(0, 2).Select(n => Task.Run(async () =>
            await Record.ExceptionAsync(() => Crm(c => c.PostPaymentAsync(w.Cash, ids[0], new ServicePaymentPostInput($"ПКО-130{n}"), default))))));
        Assert.All(posts, e => Assert.True(e is null or FieldConflictException, e?.ToString()));
        await Crm(c => c.PostPaymentAsync(w.Cash, ids[0], new ServicePaymentPostInput("ПКО-1399"), default));
        var receipts = await ReceiptsAsync(w.Client);
        Assert.Equal(302_400m, receipts.Single().Amount);
        Assert.NotEqual("ПКО-1399", receipts.Single().DocumentNumber);

        // Выдача: повтор формы с тем же ключом — тот же документ; две одновременные выдачи остатка — одна проходит.
        key = Guid.NewGuid();
        var doc = await IssueAsync(w, id, part, 1, key);
        Assert.Equal(doc, await IssueAsync(w, id, part, 1, key));
        var issues = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () => await Record.ExceptionAsync(() => IssueAsync(w, id, part, 1)))));
        Assert.Single(issues, e => e is null);
        Assert.Single(issues, e => e is FieldConflictException);
        Assert.Equal((2m, 0m), await BalanceAsync(seal));
        Assert.Equal((2m, 2), ((await PartAsync(part)).IssuedQty, (await SalesAsync(id)).Count));

        // Возврат одной штуки: повтор формы — тот же документ, на склад одна.
        key = Guid.NewGuid();
        var back = await Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 1)], "client", "Лишнее", key), default));
        Assert.Equal(back, await Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 1)], "client", "Лишнее", key), default)));
        Assert.Equal(((3m, 0m), 1m), (await BalanceAsync(seal), (await PartAsync(part)).ReturnedQty));

        // Выполнение двумя одновременными нажатиями — одна продажа услуг; повторное «выполнена» ничего не меняет.
        var closes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
            await Record.ExceptionAsync(() => Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Готово"), default))))));
        Assert.All(closes, e => Assert.True(e is null or FieldConflictException, e?.ToString()));
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput(null), default));
        var sales = await SalesAsync(id);
        Assert.Single(sales, s => s.Status == CrmSaleDocumentStatus.Posted && s.Lines.All(l => l.ItemId == null));
        Assert.Equal((11_200m, 280_000m), (Posted(sales, true), Posted(sales, false)));
        Assert.Single((await CardAsync(w, id)).Events!, e => e.Kind == "Closed");

        // Аванс 11 200 за возвращённое — возврат денег: повтор формы — один возврат.
        key = Guid.NewGuid();
        var refund = await Crm(c => c.RefundPaymentAsync(w.Cash, ids[0], new ServiceRefundInput(11_200, "Cash", null, "РКО-1301", "Вернули уплотнение", key), default));
        Assert.Equal(refund, await Crm(c => c.RefundPaymentAsync(w.Cash, ids[0], new ServiceRefundInput(11_200, "Cash", null, "РКО-1301", "Вернули уплотнение", key), default)));
        Assert.Equal([302_400m, -11_200m], (await ReceiptsAsync(w.Client)).Select(r => r.Amount));

        // Гарантийная заявка с заказом: приход по заказу — два одновременных нажатия одной формы — один приход; оплата поставщику — одна.
        var warranty = await WarrantyTicketAsync(w, "Нужен датчик", 0);
        var sensor = await ArticlePartAsync(w, warranty, "DT", "Датчик температуры", 1);
        var request = await SupplyAsync(w, warranty);
        var ri = await RequestItemAsync(sensor);
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-1301", (ri, 9_000));
        var order = await OrderAsync(w, supplier, offer, (ri, 1, 9_000));
        key = Guid.NewGuid();
        var pay = new ProcurementOrderMoneyInput("Payment", null, 9_000, null, PaidOn: Today, ClientKey: key);
        var money = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => As(w.SupplyUser, Supply, (sp, c) =>
            sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order, pay, default)))));
        Assert.Equal(money[0], money[1]);
        Assert.Equal(1, await DbAsync(db => db.FinancePlannedPayments.CountAsync(p => p.PurchaseOrderId == order)));
        key = Guid.NewGuid();
        var receiptsDocs = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => ReceiveAsync(w, order, "НАКЛ-1301", key, (ri, 1)))));
        Assert.Equal(receiptsDocs[0], receiptsDocs[1]);
        var item = (await PartAsync(sensor)).ItemId!.Value;
        Assert.Equal(((1m, 1m), "ReadyToIssue"), (await BalanceAsync(item), await StatusAsync(w, warranty)));

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 11_200, services: 280_000, warrantyParts: 0, warrantyVisits: 0, received: 291_200);
    }

    /// <summary>
    /// 14. Отмена заявки после оплаты: без решения по деньгам — нельзя; резерв возвращается в свободное, невыданное снимается с закупки
    /// (уже заказанное придёт свободным остатком); выезд и диагностику можно выставить; остаток денег — вернуть (касса) или оставить авансом.
    /// </summary>
    [PostgresFact]
    public async Task S14_Cancelling_a_ticket_after_payment()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение", 2, 6_000);
        var before = await TotalsAsync();
        var id = await PaidTicketAsync(w, 100_000);
        await StockPartAsync(w, id, seal, 2);
        var pump = await ArticlePartAsync(w, id, "PM", "Помпа", 1);
        var request = await SupplyAsync(w, id);
        var ri = await RequestItemAsync(pump);
        var item = (await PartAsync(pump)).ItemId!.Value;
        var supplier = await SupplierAsync(w);
        var offer = await InvoiceAsync(w, request, supplier, "INV-1401", (ri, 30_000));

        // КП 425 000 + НДС 51 000 = 476 000; оплачено 300 000 по счёту и 176 000 наличными инженеру; помпа заказана.
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        await QuoteStatusAsync(w, id, "Sent");
        await QuoteStatusAsync(w, id, "Accepted");
        Assert.Equal(476_000m, (await QuoteAsync(w, id)).Total);
        var bank = await PayAsync(w, id, "Bank", 300_000, "п/п 1401");
        Assert.Equal("AwaitingPayment", await StatusAsync(w, id));
        var cash = await PayAsync(w, id, "Cash", 176_000);
        var order = await OrderAsync(w, supplier, offer, (ri, 1, 30_000));
        Assert.Equal(("WaitingParts", (2m, 2m)), (await StatusAsync(w, id), await BalanceAsync(seal)));

        // Без решения «аванс или вернуть» — нельзя.
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Клиент купил новый насос"), default)));

        // Отмена: выезд и диагностика выставлены (280 000 с НДС), остаток 196 000 — вернуть; резерв снят, закупка снята, снабжению — уведомление.
        await Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Клиент купил новый насос", "Refund", true), default));
        var card = await CardAsync(w, id);
        Assert.Equal(("Cancelled", "Refund", 280_000m, 196_000m), (card.Ticket.Status, card.Money!.CancelMoney, card.Money.Sold, card.Money.ToRefund));
        Assert.All(card.PartLines, p => Assert.Equal((true, "cancelled"), (p.Cancelled, p.Stage)));
        Assert.Equal((2m, 0m), await BalanceAsync(seal));
        Assert.All(await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().Where(i => i.RequestId == request).ToListAsync()),
            i => Assert.Equal(ProcurementItemStatus.Cancelled, i.Status));
        Assert.True(await NotifiedAsync(w.SupplyUser, "Сервис снял заказанные запчасти"));
        Assert.True(await NotifiedAsync(w.Cashier, "Вернуть клиенту 196"));
        Assert.Contains((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).Refunds, r => r.TicketId == id && r.Amount == 196_000);

        // Заказанная помпа пришла уже после отмены — свободным остатком; заявка остаётся отменённой.
        await ReceiveAsync(w, order, "НАКЛ-1401", null, (ri, 1));
        Assert.Equal(((1m, 0m), "Cancelled"), (await BalanceAsync(item), await StatusAsync(w, id)));

        // Вернуть можно только проведённые деньги: пока наличные у инженера, свободно 20 000; касса приходует их и возвращает 196 000.
        var tooEarly = await Assert.ThrowsAsync<FieldConflictException>(() =>
            Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(196_000, "Bank", null, "п/п 1402", "Отмена заявки"), default)));
        Assert.Contains("Свободных денег", tooEarly.Message);
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-1401"), default));
        await Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(196_000, "Bank", null, "п/п 1402", "Отмена заявки"), default));
        Assert.Equal(0m, (await CardAsync(w, id)).Money!.ToRefund);
        Assert.DoesNotContain((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).Refunds, r => r.TicketId == id);
        Assert.Equal((0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));

        // Вторая заявка: оплачено и отменено без выставления — деньги остаются авансом клиента, кассе возвращать нечего.
        var second = await PaidTicketAsync(w, null, "Посмотреть шприц");
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, second, Pricing, default));
        await QuoteStatusAsync(w, second, "Sent");
        await QuoteStatusAsync(w, second, "Accepted");
        await PayAsync(w, second, "Bank", 280_000, "п/п 1403");
        Assert.Equal("Paid", await StatusAsync(w, second));
        await Crm(c => c.CancelTicketAsync(w.Eng, second, new ServiceCancelInput("Клиент передумал", "Advance"), default));
        card = await CardAsync(w, second);
        Assert.Equal(("Cancelled", "Advance", 0m, 0m), (card.Ticket.Status, card.Money!.CancelMoney, card.Money.Sold, card.Money.ToRefund));
        Assert.Contains(card.Events!, e => e.Kind == "Cancelled" && e.Text.Contains("остаются авансом"));
        Assert.Equal((0m, 280_000m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));
        Assert.DoesNotContain((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).Refunds, r => r.TicketId == second);

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 0, services: 280_000, warrantyParts: 0, warrantyVisits: 0, received: 560_000);
    }

    /// <summary>
    /// 15. Возврат запчастей: гарантия — от инженера на склад (RT- по себестоимости выдачи, расход на гарантию уменьшается); платная — от
    /// клиента: склад и исправление продажи (прежняя отменена, новая — на оставшееся), излишек денег — аванс, касса возвращает; больше
    /// выданного и без причины — нельзя.
    /// </summary>
    [PostgresFact]
    public async Task S15_Returning_parts()
    {
        var w = await SeedAsync();
        var knife = await StockItemAsync(w, "Нож клипсатора", 3, 6_000);
        var seal = await StockItemAsync(w, "Уплотнение", 2, 6_000);
        var before = await TotalsAsync();

        // Гарантия: выдано 3, одно не понадобилось — возврат от инженера с причиной; больше выданного и без причины — нельзя.
        var warranty = await WarrantyTicketAsync(w, "Не режет клипсатор");
        var wPart = await StockPartAsync(w, warranty, knife, 3);
        await SupplyAsync(w, warranty);
        await IssueAsync(w, warranty, wPart, 3);
        Assert.Equal((0m, 0m), await BalanceAsync(knife));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            Crm(c => c.ReturnPartsAsync(w.Eng, warranty, new ServiceReturnInput([new(wPart, 1)], "engineer", null), default)));
        var rt = await Crm(c => c.ReturnPartsAsync(w.Eng, warranty, new ServiceReturnInput([new(wPart, 1)], "engineer", "Не понадобился"), default));
        await Assert.ThrowsAsync<FieldConflictException>(() =>
            Crm(c => c.ReturnPartsAsync(w.Eng, warranty, new ServiceReturnInput([new(wPart, 3)], "engineer", "Ошибка"), default)));
        var rtDoc = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == rt));
        var rtMove = await DbAsync(db => db.ProcurementStockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == rt));
        Assert.Equal((ProcurementStockDocumentKind.ServiceReturn, (Guid?)warranty, "от инженера"), (rtDoc.Kind, rtDoc.ServiceTicketId, rtDoc.Receiver));
        Assert.Equal((ProcurementMovementKind.ServiceReturn, 1m, (decimal?)6_000m), (rtMove.Kind, rtMove.Quantity, rtMove.UnitCost));
        Assert.Equal((1m, 0m), await BalanceAsync(knife));
        var card = await CardAsync(w, warranty);
        Assert.Equal((1m, 12_000m), (card.PartLines.Single().ReturnedQty, card.Costs!.WarrantyParts));
        await Crm(c => c.MarkRepairedAsync(w.Eng, warranty, new ServiceResultInput("Заменены два ножа"), default));
        await Crm(c => c.CompleteTicketAsync(w.Eng, warranty, new ServiceCloseInput(null), default));

        // Платная: КП 370 000 + НДС 44 400 = 414 400 оплачено; выдано 2 уплотнения (22 400).
        var paid = await PaidTicketAsync(w, 100_000);
        var pPart = await StockPartAsync(w, paid, seal, 2);
        await SupplyAsync(w, paid);
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, paid, Pricing, default));
        await QuoteStatusAsync(w, paid, "Sent");
        await QuoteStatusAsync(w, paid, "Accepted");
        var bank = await PayAsync(w, paid, "Bank", 414_400, "п/п 1501");
        await IssueAsync(w, paid, pPart, 2);
        var sold = (await SalesAsync(paid)).Single();

        // Клиент вернул одно: на склад; продажа отменена и проведена заново на одну штуку (та же отгрузка и дата).
        await Crm(c => c.ReturnPartsAsync(w.Eng, paid, new ServiceReturnInput([new(pPart, 1)], "client", "Не подошло по размеру"), default));
        Assert.Equal((1m, 0m), await BalanceAsync(seal));
        var sales = await SalesAsync(paid);
        Assert.Equal([CrmSaleDocumentStatus.Cancelled, CrmSaleDocumentStatus.Posted], sales.Select(s => s.Status));
        Assert.Equal(((Guid?)sold.Id, sold.StockDocumentId, sold.Date, 1m, 11_200m), (sales[1].ReplacesId, sales[1].StockDocumentId, sales[1].Date,
            sales[1].Lines.Single().Quantity, sales[1].Lines.Single().Amount));
        Assert.Contains((await CardAsync(w, paid)).Events!, e => e.Kind == "Returned" && e.Text.Contains("исправлена"));

        // Выполнена: продано 403 200, оплачено 414 400 — аванс 11 200; касса возвращает его — расчёты закрыты.
        await Crm(c => c.CompleteTicketAsync(w.Eng, paid, new ServiceCloseInput("Заменено одно уплотнение"), default));
        Assert.Equal((403_200m, -11_200m), ((await CardAsync(w, paid)).Money!.Sold, (await CardAsync(w, paid)).Money!.Balance));
        Assert.Equal((0m, 11_200m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));
        await Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(11_200, "Bank", null, "п/п 1502", "Вернули уплотнение"), default));
        Assert.Equal((0m, 0m), ((await LedgerAsync(w)).Debt, (await LedgerAsync(w)).Advance));
        Assert.Equal(0m, (await CardAsync(w, paid)).Money!.Balance);

        await AssertConsistentAsync(w);
        await AssertReportsAsync(before, parts: 11_200, services: 392_000, warrantyParts: 12_000, warrantyVisits: 80_000, received: 403_200);
    }
}

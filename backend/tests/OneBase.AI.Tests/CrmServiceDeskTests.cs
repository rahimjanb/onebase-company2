using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Плановое ТО без базы: дата следующего ТО, состояние, платность по виду работ.</summary>
public class CrmServiceDeskRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void Next_service_is_the_last_service_or_installation_plus_the_interval()
    {
        Assert.Equal(new DateOnly(2026, 9, 1), CrmService.NextService(6, new DateOnly(2026, 3, 1), new DateOnly(2024, 1, 1), Today));
        Assert.Equal(new DateOnly(2027, 6, 1), CrmService.NextService(12, null, new DateOnly(2026, 6, 1), Today));
        Assert.Equal(Today, CrmService.NextService(12, null, null, Today)); // не обслуживалось и неизвестно, когда поставлено — ТО сейчас
        Assert.Null(CrmService.NextService(null, new DateOnly(2026, 3, 1), null, Today));
    }

    [Theory]
    [InlineData(-1, false, "overdue")]
    [InlineData(0, false, "soon")]
    [InlineData(30, false, "soon")]
    [InlineData(31, false, "ok")]
    [InlineData(-100, true, "planned")]
    public void Plan_state_follows_the_next_service_date(int days, bool openTicket, string state)
    {
        Assert.Equal(state, CrmService.PlanState(Today.AddDays(days), openTicket, Today));
    }

    [Fact]
    public void Warranty_and_commissioning_are_free_by_default()
    {
        Assert.False(CrmService.DefaultBillable(CrmServiceKind.Warranty));
        Assert.False(CrmService.DefaultBillable(CrmServiceKind.Commissioning));
        Assert.True(CrmService.DefaultBillable(CrmServiceKind.Repair));
        Assert.True(CrmService.DefaultBillable(CrmServiceKind.Maintenance));
        Assert.Equal("nointerval", CrmService.PlanState(null, false, Today));
    }
}

/// <summary>Сервис на базе: заявка от обращения до выполнения, выезды и запчасти, права, плановое ТО, загрузка инженеров.</summary>
public class CrmServiceDeskDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private sealed record World(string S, Guid Client, Guid Other, Guid Clipper, Guid Cutter, Guid Smoker, Guid Filler, Guid OtherEquipment, string Item,
        ServiceContext Head, ServiceContext Engineer, ServiceContext Engineer2, ServiceContext Seller);

    /// <summary>
    /// Клиент с оборудованием: клипсатор (ТО раз в 6 мес., последнее 01.03 — просрочено), куттер (раз в 12 мес., последнее 05.01.2026 — через
    /// 26 дней), коптильня (без интервала), шприц (раз в 12 мес., установлен 01.06.2026); оборудование другого клиента (раз в 12 мес., последнее
    /// 01.06.2025 — просрочено); два инженера, продавец, руководитель сервиса; позиция 1С «Нож».
    /// </summary>
    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();

        User Person(string login, string name, params string[] permissions)
        {
            var user = new User { Login = $"{login}-{s}", FullName = $"{name} {s}" };
            if (permissions.Length > 0)
            {
                var role = new Role { Name = $"{name} {s}" };
                foreach (var permission in permissions)
                {
                    role.Permissions.Add(new RolePermission { Code = permission });
                }

                user.Roles.Add(new UserRole { Role = role });
            }

            return user;
        }

        var head = Person("svc-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage);
        var engineer = Person("svc-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var engineer2 = Person("svc-eng2", "Инженер второй", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var seller = Person("svc-seller", "Продавец", Permissions.ServiceUse);
        db.Users.AddRange(head, engineer, engineer2, seller);
        var client = new CrmClient { Name = $"Мясокомбинат {s}", Phone = "+998 90 000 00 00" };
        var other = new CrmClient { Name = $"Другой клиент {s}" };
        client.Contacts.Add(new CrmContact { Name = "Технолог", Phone = "+998 91 111 11 11", IsPrimary = true });
        db.CrmClients.AddRange(client, other);
        CrmEquipment Equipment(CrmClient owner, string model, int? interval, DateOnly? last, DateOnly? installed = null) =>
            new() { Client = owner, Model = $"{model} {s}", SerialNumber = $"SN-{model}-{s}", ServiceIntervalMonths = interval, LastServiceOn = last, InstalledOn = installed };
        var (clipper, cutter, smoker, filler, foreign) = (Equipment(client, "Клипсатор", 6, new DateOnly(2026, 3, 1)), Equipment(client, "Куттер", 12, new DateOnly(2026, 1, 5)),
            Equipment(client, "Коптильня", null, null), Equipment(client, "Шприц", 12, null, new DateOnly(2026, 6, 1)), Equipment(other, "Чужой", 12, new DateOnly(2025, 6, 1)));
        db.CrmEquipment.AddRange(clipper, cutter, smoker, filler, foreign);
        var item = $"knife-{s}";
        db.OneCItems.Add(new OneCItem { SourceEntityType = OneCEntityTypes.Item, SourceEntityId = item, Name = $"Нож клипсатора {s}", Code = $"N{s}", Unit = "шт" });
        await db.SaveChangesAsync();
        return new World(s, client.Id, other.Id, clipper.Id, cutter.Id, smoker.Id, filler.Id, foreign.Id, item,
            new ServiceContext(head.Id, true, true), new ServiceContext(engineer.Id, false, true), new ServiceContext(engineer2.Id, false, true), new ServiceContext(seller.Id, false, false));
    }

    private static ServiceTicketInput Ticket(World w, Guid? equipment = null, string kind = "Repair", string? priority = null, string title = "Не режет клипсатор",
        DateOnly? opened = null, DateOnly? due = null, DateOnly? planned = null, Guid? engineer = null, string? status = null, string? resolution = null, bool? billable = null) =>
        new(w.Client, equipment, null, kind, priority, status, title, "Обрыв клипсы каждые 10 батонов", "Технолог, +998 91 111 11 11", opened, due, planned, engineer, billable, resolution);

    [PostgresFact]
    public async Task A_ticket_goes_from_request_through_visits_and_parts_to_done_and_moves_the_last_service()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();

        // Продавец принимает обращение: оборудование чужого клиента и инженер без права сервиса — ошибки.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateTicketAsync(w.Seller, Ticket(w, w.OtherEquipment), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateTicketAsync(w.Seller, Ticket(w, w.Clipper, engineer: w.Seller.UserId), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateTicketAsync(w.Seller, Ticket(w, w.Clipper, opened: Today.AddDays(-5), due: Today.AddDays(-6)), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateTicketAsync(w.Seller, Ticket(w, w.Clipper, opened: Today.AddDays(1)), default));
        var id = await crm.CreateTicketAsync(w.Seller, Ticket(w, w.Clipper, priority: "Urgent", opened: Today.AddDays(-5), due: Today.AddDays(-1), engineer: w.Engineer.UserId), default);
        var second = await crm.CreateTicketAsync(w.Seller, Ticket(w, w.Cutter, kind: "Warranty", title: "Шумит подшипник", planned: Today.AddDays(3)), default);

        var page = await crm.SearchTicketsAsync(w.Head, new ServiceSearch(w.S), default);
        Assert.Equal(2, page.Total);
        var row = page.Items[0]; // авария выше
        Assert.Equal((id, "Urgent", "Assigned", true, true), (row.Id, row.Priority, row.Status, row.Overdue, row.Billable)); // инженер назначен — статус по событию
        var warranty = page.Items[1];
        Assert.Equal(("Planned", false, row.Number + 1), (warranty.Status, warranty.Billable, warranty.Number)); // дата выезда — «запланирована»; гарантия бесплатно
        Assert.Equal(new ServiceTotals(2, 1, 1, 0, 1, 0, 0), page.Totals);
        Assert.Equal([second], (await crm.SearchTicketsAsync(w.Head, new ServiceSearch(w.S, Engineer: "none"), default)).Items.Select(r => r.Id));
        Assert.Equal([id], (await crm.SearchTicketsAsync(w.Engineer, new ServiceSearch(w.S, Engineer: "mine"), default)).Items.Select(r => r.Id));
        Assert.Equal([id], (await crm.SearchTicketsAsync(w.Head, new ServiceSearch($"№{row.Number}"), default)).Items.Select(r => r.Id));
        Assert.Equal([id], (await crm.SearchTicketsAsync(w.Head, new ServiceSearch(w.S, OverdueOnly: true), default)).Items.Select(r => r.Id));

        // Чужую заявку второй инженер не меняет и не берёт; заявку без инженера — может взять на себя.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.AddVisitAsync(w.Engineer2, id, new ServiceVisitInput(Today, null, 2, 0, 0, null), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.UpdateTicketAsync(w.Engineer, id, Ticket(w, w.Clipper, priority: "Urgent", opened: Today.AddDays(-5), engineer: w.Engineer2.UserId), default));
        await crm.UpdateTicketAsync(w.Engineer2, second, Ticket(w, w.Cutter, kind: "Warranty", title: "Шумит подшипник", planned: Today.AddDays(3), engineer: w.Engineer2.UserId), default);

        // Выезд: в будущем нельзя; первый выезд переводит заявку в работу.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddVisitAsync(w.Engineer, id, new ServiceVisitInput(Today.AddDays(1), null, 2, 0, 0, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddVisitAsync(w.Engineer, id, new ServiceVisitInput(Today.AddDays(-6), null, 2, 0, 0, null), default));
        await crm.AddVisitAsync(w.Engineer, id, new ServiceVisitInput(Today.AddDays(-2), null, 3, 300_000, 50_000, "Диагностика: износ ножа"), default);
        await crm.AddVisitAsync(w.Engineer, id, new ServiceVisitInput(Today, null, 1.5m, 150_000, 0, "Замена ножа"), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddPartAsync(w.Engineer, id, new ServicePartInput(null, null, 1, 10, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddPartAsync(w.Engineer, id, new ServicePartInput("нет-такой", null, 1, 10, null), default));
        await crm.AddPartAsync(w.Engineer, id, new ServicePartInput(w.Item, null, 2, 120_000, null), default);
        var grease = await crm.AddPartAsync(w.Engineer, id, new ServicePartInput(null, "Смазка", 1, null, 30_000), default);
        await crm.UpdatePartAsync(w.Engineer, grease, new ServicePartInput(null, "Смазка пищевая", 1, null, 35_000), default);

        var card = await crm.GetTicketAsync(w.Engineer, id, default);
        Assert.True(card.CanEdit);
        Assert.False((await crm.GetTicketAsync(w.Engineer2, id, default)).CanEdit);
        Assert.Equal(("InProgress", 2, 4.5m, 450_000m, 275_000m, 725_000m, 50_000m),
            (card.Ticket.Status, card.Ticket.Visits, card.Ticket.Hours, card.Ticket.Labor, card.Ticket.Parts, card.Ticket.Total, card.Ticket.Expenses));
        Assert.Equal(($"Нож клипсатора {w.S}", $"N{w.S}", 240_000m), (card.PartLines[0].Name, card.PartLines[0].Code, card.PartLines[0].Amount));
        Assert.Equal(("Технолог", "+998 91 111 11 11", "+998 90 000 00 00"), (card.Client.ContactName, card.Client.ContactPhone, card.Client.Phone));
        Assert.Equal($"Клипсатор {w.S}", card.Ticket.Equipment!.Model);

        // Выполнена: нужно описать работу; «последний сервис» клипсатора — дата закрытия; закрытую заявку не дополнить.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetTicketStatusAsync(w.Engineer, id, new ServiceStatusInput("Done", null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetTicketStatusAsync(w.Engineer, id, new ServiceStatusInput("Done", "Заменён нож", Today.AddDays(1)), default));
        await crm.SetTicketStatusAsync(w.Engineer, id, new ServiceStatusInput("Done", "Заменён нож, отрегулирован прижим", Today.AddDays(-1)), default);
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.AddVisitAsync(w.Engineer, id, new ServiceVisitInput(Today, null, 1, 0, 0, null), default));
        using (var check = fixture.Services.CreateScope())
        {
            var db = check.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.Equal(Today.AddDays(-1), (await db.CrmEquipment.SingleAsync(e => e.Id == w.Clipper)).LastServiceOn);
        }

        page = await crm.SearchTicketsAsync(w.Head, new ServiceSearch(w.S, Status: "closed"), default);
        Assert.Equal([id], page.Items.Select(r => r.Id));
        Assert.Equal(Today.AddDays(-1), page.Items[0].ClosedOn);
        Assert.Equal((1, 0, 1, 4.5m), (page.Totals.Open, page.Totals.Urgent, page.Totals.DoneThisMonth, page.Totals.HoursThisMonth));

        // Возврат в работу снимает дату закрытия; удалить заявку с выездами может только руководитель сервиса.
        await crm.SetTicketStatusAsync(w.Engineer, id, new ServiceStatusInput("InProgress", null, null), default);
        Assert.Null((await crm.GetTicketAsync(w.Head, id, default)).Ticket.ClosedOn);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteTicketAsync(w.Seller, id, default));
        await crm.DeleteTicketAsync(w.Head, id, default);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.GetTicketAsync(w.Head, id, default));
        Assert.Equal(1, (await crm.SearchTicketsAsync(w.Head, new ServiceSearch(w.S), default)).Total);
    }

    [PostgresFact]
    public async Task The_maintenance_plan_shows_what_is_due_and_creates_one_ticket_per_machine()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();

        var plan = await crm.ServicePlanAsync(new ServicePlanSearch(w.S), default);
        var rows = plan.Rows.ToDictionary(r => r.EquipmentId);
        Assert.Equal(5, plan.Rows.Count); // и оборудование другого клиента: поиск — по коду теста
        Assert.Equal(("overdue", new DateOnly(2026, 9, 1), -100), (rows[w.Clipper].State, rows[w.Clipper].NextService, rows[w.Clipper].DaysLeft));
        Assert.Equal(("soon", 26), (rows[w.Cutter].State, rows[w.Cutter].DaysLeft));
        Assert.Equal(("nointerval", null), (rows[w.Smoker].State, rows[w.Smoker].NextService));
        Assert.Equal(("ok", new DateOnly(2027, 6, 1)), (rows[w.Filler].State, rows[w.Filler].NextService));
        // Раньше всех — просроченные: чужое (01.06.2026) и клипсатор (01.09.2026).
        Assert.Equal([w.OtherEquipment, w.Clipper], plan.Rows.Take(2).Select(r => r.EquipmentId));
        Assert.Equal((2, 1, 0, 1), (plan.Overdue, plan.Soon, plan.Planned, plan.NoInterval));
        Assert.Equal([w.OtherEquipment, w.Clipper], (await crm.ServicePlanAsync(new ServicePlanSearch(w.S, "overdue"), default)).Rows.Select(r => r.EquipmentId));
        Assert.Equal(3, (await crm.ServicePlanAsync(new ServicePlanSearch(w.S, "due"), default)).Rows.Count);

        // Интервал задаёт руководитель сервиса: от 1 до 60 месяцев.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SetServiceIntervalAsync(w.Engineer, w.Smoker, new ServiceIntervalInput(6), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetServiceIntervalAsync(w.Head, w.Smoker, new ServiceIntervalInput(0), default));
        await crm.SetServiceIntervalAsync(w.Head, w.Smoker, new ServiceIntervalInput(6), default);

        // Заявка на ТО из плана: срок — сегодня (ТО просрочено), оборудование — «запланировано»; вторая заявка — конфликт.
        var id = await crm.CreatePlanTicketAsync(w.Seller, w.Clipper, new ServicePlanTicketInput(w.Engineer.UserId, Today.AddDays(2)), default);
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.CreatePlanTicketAsync(w.Seller, w.Clipper, new ServicePlanTicketInput(null, null), default));
        var card = await crm.GetTicketAsync(w.Head, id, default);
        Assert.Equal(("Maintenance", "Planned", Today, Today.AddDays(2), true), (card.Ticket.Kind, card.Ticket.Status, card.Ticket.DueDate, card.Ticket.PlannedOn, card.Ticket.Billable));
        plan = await crm.ServicePlanAsync(new ServicePlanSearch(w.S), default);
        rows = plan.Rows.ToDictionary(r => r.EquipmentId);
        Assert.Equal(("planned", id, card.Ticket.Number), (rows[w.Clipper].State, rows[w.Clipper].OpenTicketId, rows[w.Clipper].OpenTicketNumber));
        Assert.Equal(("soon", Today), (rows[w.Smoker].State, rows[w.Smoker].NextService)); // интервал задан, не обслуживалась и дата установки неизвестна — ТО сегодня
    }

    [PostgresFact]
    public async Task The_report_sums_visits_by_engineer_and_kind_for_the_period()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var repair = await crm.CreateTicketAsync(w.Seller, Ticket(w, w.Clipper, opened: new DateOnly(2026, 12, 1), engineer: w.Engineer.UserId), default);
        var maintenance = await crm.CreateTicketAsync(w.Seller, Ticket(w, w.Cutter, kind: "Maintenance", title: "ТО", opened: new DateOnly(2026, 11, 20), engineer: w.Engineer2.UserId,
            due: new DateOnly(2026, 12, 5)), default);
        await crm.AddVisitAsync(w.Engineer, repair, new ServiceVisitInput(new DateOnly(2026, 12, 2), null, 4, 400_000, 20_000, null), default);
        await crm.AddVisitAsync(w.Engineer2, maintenance, new ServiceVisitInput(new DateOnly(2026, 11, 25), null, 8, 0, 100_000, null), default); // ноябрь — не в отчёте
        await crm.AddVisitAsync(w.Engineer2, maintenance, new ServiceVisitInput(new DateOnly(2026, 12, 3), null, 2, 200_000, 0, null), default);
        await crm.AddPartAsync(w.Engineer, repair, new ServicePartInput(null, "Нож", 1, 90_000, null), default);
        await crm.SetTicketStatusAsync(w.Engineer, repair, new ServiceStatusInput("Done", "Заменён нож", new DateOnly(2026, 12, 4)), default);

        var report = await crm.ServiceReportAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), default);
        var engineers = report.Engineers.Where(e => e.Engineer.Name.EndsWith(w.S)).ToDictionary(e => e.Engineer.Id);
        Assert.Equal((1, 4m, 400_000m, 20_000m, 1, 0, 0), Tuple(engineers[w.Engineer.UserId]));
        Assert.Equal((1, 2m, 200_000m, 0m, 0, 1, 1), Tuple(engineers[w.Engineer2.UserId])); // ТО просрочено (срок 05.12)
        Assert.True(report.Kinds.Single(k => k.Kind == "Repair").Parts >= 90_000);
        Assert.True(report.AvgCloseDays >= 0);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.ServiceReportAsync(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1), default));

        static (int, decimal, decimal, decimal, int, int, int) Tuple(ServiceEngineerRow r) => (r.Visits, r.Hours, r.Labor, r.Expenses, r.Done, r.Open, r.Overdue);
    }
}

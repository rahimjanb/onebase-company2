using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Правила CRM без базы: вероятность по этапу, открытые и выигранные этапы, состояние гарантии.</summary>
public class CrmRulesTests
{
    [Fact]
    public void Stages_have_default_probability_and_are_either_open_won_or_lost()
    {
        Assert.Equal([10, 20, 40, 60, 90, 100, 100, 100, 100, 0], CrmStages.Order.Select(CrmStages.Probability));
        Assert.All(CrmStages.Order, s => Assert.True(CrmStages.IsOpen(s) ^ CrmStages.IsWon(s) ^ (s == CrmDealStage.Lost)));
        Assert.Equal(Enum.GetValues<CrmDealStage>().Order(), CrmStages.Order.Order());
    }

    [Fact]
    public void Warranty_state_is_none_expired_expiring_within_sixty_days_or_active()
    {
        var today = new DateOnly(2026, 12, 10);
        Assert.Equal("none", CrmService.WarrantyState(null, today));
        Assert.Equal("expired", CrmService.WarrantyState(today.AddDays(-1), today));
        Assert.Equal("expiring", CrmService.WarrantyState(today, today));
        Assert.Equal("expiring", CrmService.WarrantyState(today.AddDays(60), today));
        Assert.Equal("active", CrmService.WarrantyState(today.AddDays(61), today));
    }

    [Fact]
    public void Crm_section_gives_use_but_not_manage_and_every_permission_has_a_label()
    {
        var section = UserSections.Find(UserSections.Crm)!;
        // Себестоимость и маржа в КП (crm.cost) — вместе с CRM, как было до права; убирается галочкой в правах пользователя.
        Assert.Equal([Permissions.CrmUse, Permissions.CrmCost], section.Grant);
        var effective = UserSections.Effective([Permissions.FilesRead], [UserSections.Crm]);
        Assert.Contains(Permissions.CrmUse, effective);
        Assert.Contains(Permissions.CrmCost, effective);
        Assert.DoesNotContain(Permissions.CrmManage, effective);
        Assert.DoesNotContain(Permissions.CrmCost, UserSections.Effective([Permissions.FilesRead], [UserSections.Crm], []));
        Assert.DoesNotContain(Permissions.CrmCost, UserSections.Effective([Permissions.CrmUse, Permissions.CrmCost], []));
        Assert.True(SystemRoles.PermissionLabels.ContainsKey(Permissions.CrmUse));
        Assert.True(SystemRoles.PermissionLabels.ContainsKey(Permissions.CrmManage));
        Assert.Contains(SystemRoles.All, r => r.Name == SystemRoles.SalesHead && r.Permissions.Contains(Permissions.CrmManage));
    }
}

/// <summary>
/// CRM на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): клиенты и права менеджеров, сделки и этапы, график платежей,
/// история и следующие шаги, оборудование и гарантия, справочники, сводка.
/// </summary>
public class CrmDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    /// <summary>«Сегодня» тестов — 10.12.2026 по Ташкенту.</summary>
    private static readonly DateOnly Today = new(2026, 12, 10);

    private sealed record People(User Head, User Anna, User Boris);

    private async Task<People> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        User Person(string login, string name) => new() { Login = $"{login}-{s}", FullName = $"{name} {s}" };
        var people = new People(Person("crm-head", "Руководитель Продаж"), Person("crm-anna", "Анна Менеджер"), Person("crm-boris", "Борис Менеджер"));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        db.Users.AddRange(people.Head, people.Anna, people.Boris);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(Head(people), default);
        return people;
    }

    private static CrmContext Head(People p) => new(p.Head.Id, true);

    private static CrmContext Anna(People p) => new(p.Anna.Id, false);

    private static CrmContext Boris(People p) => new(p.Boris.Id, false);

    private static async Task<Guid> Dict(CrmService crm, CrmContext ctx, string kind, string name) =>
        (await crm.FormAsync(ctx, default)).Dictionary.Single(d => d.Kind == kind && d.Name == name).Id;

    private static CrmClientInput Client(string name, Guid? manager = null, string? inn = null, IReadOnlyList<Guid>? directions = null, string? phone = null) =>
        new(name, null, inn, null, null, null, null, manager, phone, null, null, null, null, null, null, directions);

    private static CrmDealInput Deal(Guid client, string title, decimal amount, string currency = "EUR", string? stage = null, Guid? manager = null,
        decimal? commission = null, DateOnly? revenueMonth = null, Guid? lossReason = null, string? lossComment = null, int? probability = null,
        string? scheme = null) =>
        new(client, title, null, null, stage, probability, amount, currency, commission, null, manager, null, null, null, null, null, null, revenueMonth, lossReason,
            lossComment, null, scheme);

    [PostgresFact]
    public async Task Clients_are_unique_managers_edit_their_own_and_the_head_edits_all()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var equipmentDir = await Dict(crm, Head(p), "direction", "Оборудование");

        // Менеджер создаёт клиента — он и становится менеджером; ИНН — только цифры; название и ИНН уникальны.
        var id = await crm.CreateClientAsync(Anna(p), Client($"Мясокомбинат {s}", inn: $"{Random.Shared.Next(100_000, 999_999)} {Random.Shared.Next(100, 999)}", directions: [equipmentDir], phone: "+998 90 111"), default);
        var card = await crm.GetClientAsync(Anna(p), id, default);
        Assert.Equal((p.Anna.Id, "Lead", true), (card.Manager!.Id, card.Status, card.CanEdit));
        Assert.Equal(["Оборудование"], card.Directions.Select(d => d.Name));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateClientAsync(Boris(p), Client($"мясокомбинат {s}"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateClientAsync(Boris(p), Client($"Другой {s}", inn: card.Inn), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateClientAsync(Boris(p), Client($"Третий {s}", inn: "12-34"), default));

        // Чужого клиента менеджер видит, но не меняет и не назначает другим; руководитель — меняет и переназначает.
        Assert.False((await crm.GetClientAsync(Boris(p), id, default)).CanEdit);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.UpdateClientAsync(Boris(p), id, Client($"Мясокомбинат {s}", p.Anna.Id), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateClientAsync(Boris(p), Client($"Для Анны {s}", p.Anna.Id), default));
        await crm.UpdateClientAsync(Head(p), id, Client($"Мясокомбинат {s}", p.Boris.Id, directions: [equipmentDir]), default);
        Assert.Equal(p.Boris.Id, (await crm.GetClientAsync(Head(p), id, default)).Manager!.Id);
        var partsDir = await Dict(crm, Head(p), "direction", "Запчасти");
        await crm.UpdateClientAsync(Boris(p), id, Client($"Мясокомбинат {s}", p.Boris.Id, directions: [equipmentDir, partsDir]), default);
        Assert.Equal(["Оборудование", "Запчасти"], (await crm.GetClientAsync(Boris(p), id, default)).Directions.Select(d => d.Name));

        // Клиент без менеджера — любой может взять на себя.
        var free = await crm.CreateClientAsync(Head(p), Client($"Ничей {s}"), default);
        await crm.UpdateClientAsync(Head(p), free, Client($"Ничей {s}") with { ManagerId = null }, default);
        await crm.UpdateClientAsync(Anna(p), free, Client($"Ничей {s}", p.Anna.Id), default);
        Assert.Equal(p.Anna.Id, (await crm.GetClientAsync(Anna(p), free, default)).Manager!.Id);

        // Контакты: первый — основной, нужен телефон или email; поиск — и по телефону контакта.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddContactAsync(Boris(p), id, new CrmContactInput("Без связи", null, null, null, null), default));
        await crm.AddContactAsync(Boris(p), id, new CrmContactInput("Главный технолог", "Технолог", $"+998 97 {s}", null, null), default);
        var second = await crm.AddContactAsync(Boris(p), id, new CrmContactInput("Директор", null, null, "dir@example.com", null, true), default);
        Assert.Equal(second, (await crm.GetClientAsync(Boris(p), id, default)).Contacts.Single(c => c.IsPrimary).Id);
        Assert.Contains((await crm.SearchClientsAsync(Anna(p), new CrmClientSearch(Search: $"МЯСОКОМБИНАТ {s.ToUpperInvariant()}"), default)).Items, r => r.Id == id);
        Assert.Contains((await crm.SearchClientsAsync(Anna(p), new CrmClientSearch(Search: $"97 {s}"), default)).Items, r => r.Id == id);
        Assert.DoesNotContain((await crm.SearchClientsAsync(Anna(p), new CrmClientSearch(Mine: true), default)).Items, r => r.Id == id);
        Assert.Contains((await crm.SearchClientsAsync(Boris(p), new CrmClientSearch(Mine: true, DirectionId: equipmentDir), default)).Items, r => r.Id == id);

        // Архив скрывает из списка; удалить клиента со сделками нельзя — только руководитель и только без сделок.
        await crm.CreateDealAsync(Boris(p), Deal(id, "Линия", 1000), default);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteClientAsync(Boris(p), id, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.DeleteClientAsync(Head(p), id, default));
        await crm.ArchiveClientAsync(Boris(p), id, true, default);
        Assert.DoesNotContain((await crm.SearchClientsAsync(Boris(p), new CrmClientSearch(Search: s), default)).Items, r => r.Id == id);
        Assert.Contains((await crm.SearchClientsAsync(Boris(p), new CrmClientSearch(Search: s, Archived: true), default)).Items, r => r.Id == id);
        await crm.DeleteClientAsync(Head(p), free, default);

        using var check = fixture.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "crm.client.delete" && a.EntityId == free.ToString() && a.ActorId == p.Head.Id.ToString()));
    }

    [PostgresFact]
    public async Task Deal_stages_set_probability_dates_loss_reason_and_make_the_client_active()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Anna(p), Client($"Колбасный цех {s}"), default);
        var id = await crm.CreateDealAsync(Anna(p), Deal(client, "Шприц-наполнитель", 120_000, commission: 23), default);
        var deal = await crm.GetDealAsync(Anna(p), id, default);
        Assert.Equal(("Lead", 10, p.Anna.Id, 27_600m), (deal.Stage, deal.Probability, deal.Manager!.Id, deal.Commission!.Value));

        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateDealAsync(Anna(p), Deal(client, "Рубли", 1, "RUB"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateDealAsync(Anna(p), Deal(client, "Минус", -1), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.MoveDealAsync(Boris(p), id, new CrmStageInput("Proposal"), default));

        await crm.MoveDealAsync(Anna(p), id, new CrmStageInput("Proposal"), default);
        Assert.Equal(40, (await crm.GetDealAsync(Anna(p), id, default)).Probability);

        // Проиграна — только с причиной; при возврате в работу причина очищается.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.MoveDealAsync(Anna(p), id, new CrmStageInput("Lost"), default));
        var price = await Dict(crm, Head(p), "lossReason", "Цена");
        await crm.MoveDealAsync(Anna(p), id, new CrmStageInput("Lost", price, "Дороже на 15 %"), default);
        deal = await crm.GetDealAsync(Anna(p), id, default);
        Assert.Equal(("Lost", 0, "Цена", Today), (deal.Stage, deal.Probability, deal.LossReason!.Name, deal.ClosedOn!.Value));
        await crm.MoveDealAsync(Anna(p), id, new CrmStageInput("Negotiation"), default);
        deal = await crm.GetDealAsync(Anna(p), id, default);
        Assert.Equal(("Negotiation", 60), (deal.Stage, deal.Probability));
        Assert.Null(deal.LossReason);
        Assert.Null(deal.ClosedOn);

        // Договор: дата договора — сегодня, клиент — действующий; отгрузка ставит свою дату; правка без смены этапа не трогает вероятность.
        await crm.MoveDealAsync(Anna(p), id, new CrmStageInput("Contract"), default);
        Assert.Equal("Active", (await crm.GetClientAsync(Anna(p), client, default)).Status);
        await crm.MoveDealAsync(Anna(p), id, new CrmStageInput("Shipment"), default);
        deal = await crm.GetDealAsync(Anna(p), id, default);
        Assert.Equal((Today, Today, 100), (deal.ContractDate!.Value, deal.ShipmentDate!.Value, deal.Probability));
        await crm.UpdateDealAsync(Anna(p), id, Deal(client, "Шприц-наполнитель", 125_000, stage: "Shipment", manager: p.Anna.Id, commission: 23, probability: 95,
            revenueMonth: new DateOnly(2026, 11, 17)) with { ContractDate = deal.ContractDate, ShipmentDate = deal.ShipmentDate }, default);
        deal = await crm.GetDealAsync(Anna(p), id, default);
        Assert.Equal((95, new DateOnly(2026, 11, 1), 125_000m), (deal.Probability, deal.RevenueMonth!.Value, deal.Amount));

        // График платежей: оплаченная сумма по умолчанию — сумма платежа; просрочен неоплаченный с прошедшим сроком.
        await crm.AddPaymentAsync(Anna(p), id, new CrmPaymentInput(Today.AddDays(-20), 50_000, Today.AddDays(-21), null, "Предоплата"), default);
        await crm.AddPaymentAsync(Anna(p), id, new CrmPaymentInput(Today.AddDays(-1), 50_000, null, null, null), default);
        await crm.AddPaymentAsync(Anna(p), id, new CrmPaymentInput(Today.AddDays(40), 25_000, null, null, null), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddPaymentAsync(Anna(p), id, new CrmPaymentInput(Today, 0, null, null, null), default));
        deal = await crm.GetDealAsync(Anna(p), id, default);
        Assert.Equal((125_000m, 50_000m), (deal.Scheduled, deal.Paid));
        Assert.Equal([false, true, false], deal.Payments.Select(x => x.Overdue));

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteDealAsync(Anna(p), id, default));
        Assert.Single((await crm.SearchDealsAsync(Boris(p), new CrmDealSearch(Stage: "won", ClientId: client), default)).Items);
        Assert.Empty((await crm.SearchDealsAsync(Boris(p), new CrmDealSearch(Stage: "open", ClientId: client), default)).Items);
    }

    [PostgresFact]
    public async Task Direct_contract_keeps_the_seller_commission_and_through_us_has_none()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Anna(p), Client($"Мясокомбинат {s}"), default);

        // Прямой договор: клиент платит заводу, завод — нам комиссию продавца.
        var direct = await crm.CreateDealAsync(Anna(p), Deal(client, "Куттер напрямую", 48_936, commission: 7.5m, scheme: "Direct"), default);
        var card = await crm.GetDealAsync(Anna(p), direct, default);
        Assert.Equal(("Direct", 7.5m, 3_670.2m), (card.Scheme, card.CommissionPercent!.Value, card.Commission!.Value));

        // Через нас комиссии продавца нет: процент не сохраняется, даже если пришёл.
        await crm.UpdateDealAsync(Anna(p), direct, Deal(client, "Куттер через нас", 48_936, manager: p.Anna.Id, commission: 7.5m, scheme: "ThroughUs"), default);
        card = await crm.GetDealAsync(Anna(p), direct, default);
        Assert.Equal(("ThroughUs", (decimal?)null, (decimal?)null), (card.Scheme, card.CommissionPercent, card.Commission));

        // Тип не передан: новая сделка — через нас; с комиссией (прежние клиенты API) — прямой; правка без типа его не меняет.
        var plain = await crm.CreateDealAsync(Anna(p), Deal(client, "Клипсатор", 10_000), default);
        Assert.Equal("ThroughUs", (await crm.GetDealAsync(Anna(p), plain, default)).Scheme);
        var legacy = await crm.CreateDealAsync(Anna(p), Deal(client, "Шприц", 20_000, commission: 5), default);
        card = await crm.GetDealAsync(Anna(p), legacy, default);
        Assert.Equal(("Direct", 1_000m), (card.Scheme, card.Commission!.Value));
        await crm.UpdateDealAsync(Anna(p), legacy, Deal(client, "Шприц", 20_000, manager: p.Anna.Id), default);
        card = await crm.GetDealAsync(Anna(p), legacy, default);
        Assert.Equal(("Direct", (decimal?)null), (card.Scheme, card.CommissionPercent));

        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateDealAsync(Anna(p), Deal(client, "Агент", 1, scheme: "Agent"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateDealAsync(Anna(p), Deal(client, "Много", 1, commission: 101, scheme: "Direct"), default));
        // Через нас неверный процент не мешает: он не сохраняется.
        await crm.CreateDealAsync(Anna(p), Deal(client, "Через нас", 1, commission: 101, scheme: "ThroughUs"), default);

        var rows = (await crm.SearchDealsAsync(Anna(p), new CrmDealSearch(ClientId: client), default)).Items;
        Assert.Equal(("Direct", "ThroughUs"), (rows.Single(r => r.Id == legacy).Scheme, rows.Single(r => r.Id == direct).Scheme));
        Assert.Null(rows.Single(r => r.Id == direct).Commission);
    }

    [PostgresFact]
    public async Task New_record_closes_the_previous_step_of_the_same_deal_and_overdue_steps_are_found()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Anna(p), Client($"Птицефабрика {s}"), default);
        var dealA = await crm.CreateDealAsync(Anna(p), Deal(client, "Клипсатор", 40_000), default);
        var dealB = await crm.CreateDealAsync(Anna(p), Deal(client, "Клипсы", 3_000_000, "UZS"), default);

        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.AddActivityAsync(Anna(p), new CrmActivityInput(client, dealA, "Call", Today, "Звонок", "Отправить КП", null), default));
        var first = await crm.AddActivityAsync(Anna(p), new CrmActivityInput(client, dealA, "Call", Today.AddDays(-5), "Обсудили линию", "Отправить КП", Today.AddDays(-2)), default);
        var other = await crm.AddActivityAsync(Anna(p), new CrmActivityInput(client, dealB, "Visit", Today.AddDays(-3), "Образцы клипс", "Узнать итог теста", Today), default);

        var overdue = await crm.SearchActivitiesAsync(Anna(p), new CrmActivitySearch("overdue"), default);
        Assert.Equal(first, Assert.Single(overdue.Items, a => a.Client.Id == client).Id);
        Assert.Contains((await crm.SearchActivitiesAsync(Anna(p), new CrmActivitySearch("today"), default)).Items, a => a.Id == other);
        Assert.True((await crm.SearchClientsAsync(Anna(p), new CrmClientSearch(Search: s), default)).Items.Single().Overdue);

        // Новая запись по сделке A закрывает шаг сделки A, шаг сделки B остаётся.
        var next = await crm.AddActivityAsync(Anna(p), new CrmActivityInput(client, dealA, "Email", Today, "КП отправлено", "Созвониться по КП", Today.AddDays(3)), default);
        var steps = (await crm.SearchActivitiesAsync(Anna(p), new CrmActivitySearch("steps", ClientId: client), default)).Items;
        Assert.Equal([other, next], steps.Select(a => a.Id));
        Assert.Equal("Созвониться по КП", (await crm.SearchDealsAsync(Anna(p), new CrmDealSearch(ClientId: client, Search: "Клипсатор"), default)).Items.Single().NextStep);

        // Чужую запись не правят; шаг закрывает и менеджер клиента; запись нельзя привязать к сделке другого клиента.
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.UpdateActivityAsync(Boris(p), next, new CrmActivityInput(client, dealA, "Email", Today, "Правка", null, null), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SetStepDoneAsync(Boris(p), other, true, default));
        await crm.SetStepDoneAsync(Anna(p), other, true, default);
        Assert.Empty((await crm.SearchActivitiesAsync(Anna(p), new CrmActivitySearch("today", ClientId: client), default)).Items);
        var stranger = await crm.CreateClientAsync(Boris(p), Client($"Чужой {s}"), default);
        var strangerDeal = await crm.CreateDealAsync(Boris(p), Deal(stranger, "Чужая", 1), default);
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.AddActivityAsync(Anna(p), new CrmActivityInput(client, strangerDeal, "Call", Today, "Ошибка", null, null), default));

        // Записать контакт у чужого клиента может любой сотрудник CRM.
        await crm.AddActivityAsync(Anna(p), new CrmActivityInput(stranger, null, "Note", Today, "Видела их на выставке", null, null), default);
        Assert.Single((await crm.GetClientAsync(Boris(p), stranger, default)).Activities);
    }

    [PostgresFact]
    public async Task Equipment_warranty_serial_numbers_and_deal_links_are_checked()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var maker = await crm.CreateDictionaryAsync(Head(p), new CrmDictionaryInput("manufacturer", $"Завод {s}"), default);
        var client = await crm.CreateClientAsync(Anna(p), Client($"Цех {s}"), default);
        var deal = await crm.CreateDealAsync(Anna(p), Deal(client, "Пила", 9_000), default);
        var saw = await crm.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, maker, "Пила ленточная", $"SN-{s}", 2024, Today.AddYears(-1), Today.AddDays(30), null, deal), default);
        await crm.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, maker, "Куттер", null, null, null, Today.AddDays(-1), null, null), default);

        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, maker, "Дубль", $"SN-{s}", null, null, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, maker, "Год", null, 1900, null, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, maker, "Гарантия", null, null, Today, Today.AddDays(-1), null, null), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.AddEquipmentAsync(Boris(p), new CrmEquipmentInput(client, maker, "Чужое", null, null, null, null, null, null), default));

        var expiring = await crm.SearchEquipmentAsync(Anna(p), new CrmEquipmentSearch(Search: s, Warranty: "expiring"), default);
        Assert.Equal(saw, Assert.Single(expiring.Items).Id);
        Assert.Equal("Куттер", Assert.Single((await crm.SearchEquipmentAsync(Anna(p), new CrmEquipmentSearch(Search: s, Warranty: "expired"), default)).Items).Model);
        Assert.Equal(saw, Assert.Single((await crm.GetDealAsync(Anna(p), deal, default)).Equipment).Id);
        Assert.Equal(2, (await crm.GetClientAsync(Anna(p), client, default)).Equipment.Count);

        // Списанное оборудование не входит в «в работе».
        await crm.UpdateEquipmentAsync(Anna(p), saw, new CrmEquipmentInput(client, maker, "Пила ленточная", $"SN-{s}", 2024, null, null, null, deal, false), default);
        Assert.Single((await crm.SearchEquipmentAsync(Anna(p), new CrmEquipmentSearch(Search: s), default)).Items);
        Assert.Equal(2, (await crm.SearchEquipmentAsync(Anna(p), new CrmEquipmentSearch(Search: s, InUse: null), default)).Total);
    }

    [PostgresFact]
    public async Task Dictionaries_are_kept_by_the_head_and_used_values_are_disabled_not_deleted()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        Assert.Equal(0, (await crm.SeedDefaultsAsync(Head(p), default)).Added);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateDictionaryAsync(Anna(p), new CrmDictionaryInput("segment", $"Сегмент {s}"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateDictionaryAsync(Head(p), new CrmDictionaryInput("planet", "Марс"), default));
        var segment = await crm.CreateDictionaryAsync(Head(p), new CrmDictionaryInput("segment", $"Сегмент {s}"), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateDictionaryAsync(Head(p), new CrmDictionaryInput("segment", $"сегмент {s}"), default));

        var client = await crm.CreateClientAsync(Anna(p), Client($"Клиент {s}") with { SegmentId = segment }, default);
        Assert.Equal(1, (await crm.FormAsync(Anna(p), default)).Dictionary.Single(d => d.Id == segment).Used);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.DeleteDictionaryAsync(Head(p), segment, default));

        // Отключённое значение не выбирается заново, но остаётся у клиента, где уже выбрано.
        await crm.UpdateDictionaryAsync(Head(p), segment, new CrmDictionaryInput(null, $"Сегмент {s}", 5, false), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateClientAsync(Anna(p), Client($"Новый {s}") with { SegmentId = segment }, default));
        await crm.UpdateClientAsync(Anna(p), client, Client($"Клиент {s}", p.Anna.Id) with { SegmentId = segment, Notes = "Правка" }, default);
        Assert.Equal(segment, (await crm.GetClientAsync(Anna(p), client, default)).Segment!.Id);

        var unused = await crm.CreateDictionaryAsync(Head(p), new CrmDictionaryInput("source", $"Источник {s}"), default);
        await crm.DeleteDictionaryAsync(Head(p), unused, default);
        Assert.DoesNotContain((await crm.FormAsync(Head(p), default)).Dictionary, d => d.Id == unused);
    }

    [PostgresFact]
    public async Task Dashboard_sums_pipeline_by_currency_won_by_revenue_month_and_shows_steps_warranty_and_payments()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        // Сводка — по всей базе класса: перед ней — только данные этого теста.
        await db.CrmDealPayments.ExecuteDeleteAsync();
        await db.CrmActivities.ExecuteDeleteAsync();
        await db.CrmEquipment.ExecuteDeleteAsync();
        await db.CrmDeals.ExecuteDeleteAsync();
        await db.CrmClients.ExecuteDeleteAsync();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Anna(p), Client($"Комбинат {s}"), default);
        var other = await crm.CreateClientAsync(Boris(p), Client($"Завод {s}"), default);

        await crm.CreateDealAsync(Anna(p), Deal(client, "Открытая EUR", 100_000, stage: "Negotiation"), default);
        await crm.CreateDealAsync(Boris(p), Deal(other, "Открытая UZS", 50_000_000, "UZS", stage: "Lead"), default);
        var won = await crm.CreateDealAsync(Anna(p), Deal(client, "Выиграна", 200_000, stage: "Contract", commission: 10, revenueMonth: new DateOnly(2026, 3, 1)), default);
        await crm.CreateDealAsync(Anna(p), Deal(client, "Прошлый год", 70_000, stage: "Completed", revenueMonth: new DateOnly(2025, 6, 1)), default);
        await crm.CreateDealAsync(Boris(p), Deal(other, "Проиграна", 10_000, stage: "Lost", lossComment: "Ушли к конкуренту"), default);
        await crm.AddPaymentAsync(Anna(p), won, new CrmPaymentInput(Today.AddDays(-3), 20_000, null, null, null), default);
        await crm.AddActivityAsync(Anna(p), new CrmActivityInput(client, null, "Call", Today.AddDays(-2), "Звонок", "Перезвонить", Today.AddDays(-1)), default);
        await crm.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, null, "Массажёр", null, null, null, Today.AddDays(10), null, null), default);

        var d = await crm.DashboardAsync(Anna(p), 2026, default);
        Assert.Equal((2, 2), (d.Clients, d.OpenDeals));
        Assert.Equal([new CrmMoney("EUR", 100_000), new CrmMoney("UZS", 50_000_000)], d.Pipeline);
        Assert.Equal([new CrmMoney("EUR", 60_000), new CrmMoney("UZS", 5_000_000)], d.Weighted);
        Assert.Equal((1, 1), (d.WonDeals, d.LostDeals));
        Assert.Equal([new CrmMoney("EUR", 200_000)], d.Won);
        Assert.Equal([new CrmMoney("EUR", 20_000)], d.WonCommission);
        Assert.Equal(new DateOnly(2026, 3, 1), Assert.Single(d.Revenue).Month);
        Assert.Equal(("", 1), (Assert.Single(d.LossReasons).Name, d.LossReasons[0].Count));
        Assert.Equal((1, 0), (d.OverdueSteps, d.TodaySteps));
        Assert.Single(d.MySteps);
        Assert.Single(d.WarrantyEnding);
        var due = Assert.Single(d.PaymentsDue);
        Assert.True(due.Overdue);
        Assert.Equal(1, d.ClientsByStatus.Single(c => c.Name == "Active").Count);
        var anna = d.Managers.Single(m => m.Manager?.Id == p.Anna.Id);
        Assert.Equal((1, 1, 1, 1, 1), (anna.Clients, anna.OpenDeals, anna.WonDeals, anna.Activities30, anna.OverdueSteps));
        Assert.Equal(["Lead", "Qualification", "Proposal", "Negotiation"], d.Stages.Select(x => x.Stage));
        Assert.Equal(1, (await crm.DashboardAsync(Anna(p), 2025, default)).WonDeals);
        // Годы переключателя — из данных: 2025 (выручка прошлогодней сделки) и текущий, по возрастанию.
        Assert.Contains(2025, d.Years);
        Assert.Contains(Today.Year, d.Years);
        Assert.Equal(d.Years.Order(), d.Years);

        // «Экспорт»: те же цифры в Excel, у каждой валюты свои столбцы.
        var (report, year) = await crm.DashboardWorkbookAsync(Anna(p), 2026, default);
        Assert.Equal(2026, year);
        Assert.Equal(["Показатели", "Воронка", "Клиенты", "Причины проигрыша", "Долги клиентов", "Выручка по месяцам"], report.Sheets.Select(x => x.Name));
        var funnel = report.Sheets[1];
        Assert.Equal(["Этап", "Сделок", "Сумма, EUR", "С учётом вероятности, EUR", "Сумма, UZS", "С учётом вероятности, UZS"], funnel.Columns.Select(c => c.Header));
        var negotiation = funnel.Rows.Single(r => r[0].GetString() == "Переговоры");
        Assert.Equal((1, 100_000m, 60_000m, 0m), (negotiation[1].GetInt32(), negotiation[2].GetDecimal(), negotiation[3].GetDecimal(), negotiation[4].GetDecimal()));
        var revenue = report.Sheets[5];
        Assert.Equal(("03.2026", 200_000m), (Assert.Single(revenue.Rows)[0].GetString(), revenue.Rows[0][2].GetDecimal()));
    }

    [Fact]
    public void Dashboard_years_are_the_years_with_deals_plus_the_current_and_the_chosen_one()
    {
        DateOnly? Day(int y) => new DateOnly(y, 5, 1);
        Assert.Equal([2024, 2026], CrmService.DashboardYears([Day(2024), null, Day(2024)], 2026, 2026));
        Assert.Equal([2019, 2026], CrmService.DashboardYears([], 2026, 2019));
        // Будущие даты (договор на следующий год) не добавляют год; лет не больше шести последних.
        Assert.Equal([2021, 2022, 2023, 2024, 2025, 2026], CrmService.DashboardYears([Day(2027), .. Enumerable.Range(2015, 12).Select(y => (DateOnly?)Day(y))], 2026, 2026));
    }
}

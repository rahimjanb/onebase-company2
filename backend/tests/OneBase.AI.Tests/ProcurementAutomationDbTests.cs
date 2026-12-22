using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Process;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Workflow;

namespace OneBase.AI.Tests;

/// <summary>
/// Этап 7: уведомления и правила автоматизации закупок исполняются обработчиком (раз в минуту): сроки платежей по засеянным уведомлениям,
/// правило по событию процесса с условием и действиями, однократность (повторный проход ничего не повторяет), новое правило не догоняет
/// старые события, правило не срабатывает на собственные события (нет цикла). Канал — уведомления OneBase.
/// </summary>
public partial class ProcurementPaymentDbTests
{
    private async Task<int> AutomateAsync()
    {
        using var scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ProcurementAutomation>().TickAsync(Ct);
    }

    private Task<List<OneBase.Domain.Work.UserNotification>> NoticesAsync(Guid user, Guid requestId) =>
        Db(db => db.UserNotifications.AsNoTracking().Where(n => n.RecipientId == user && n.Link == $"/requests/{requestId}").OrderBy(n => n.CreatedAt).ToListAsync());

    private Task<Guid> RuleAsync(string name, string trigger, WorkflowCondition? condition, params WorkflowAction[] actions) => Db(async db =>
    {
        var rule = new WorkflowRule
        {
            Module = ProcurementWorkflowCatalog.Module, Name = name, Trigger = trigger,
            Condition = condition is null ? null : JsonSerializer.Serialize(condition, WorkflowGraph.Json),
            Actions = JsonSerializer.Serialize(actions.ToList(), WorkflowGraph.Json),
        };
        db.WorkflowRules.Add(rule);
        await db.SaveChangesAsync();
        return rule.Id;
    });

    private static WorkflowAction Action(string code, object parameters) =>
        new(code, JsonSerializer.SerializeToElement(parameters, WorkflowGraph.Json).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()));

    /// <summary>
    /// Сценарий 11 (сроки): засеянные уведомления «Скоро платёж» (за 3 дня — финансам) и «Просрочка оплаты» (финансам и директору). Каждый
    /// платёж — одно уведомление на дату: повторный проход ничего не шлёт; перенос даты — новое уведомление; оплаченный — не напоминает.
    /// </summary>
    [PostgresFact]
    public async Task Payment_deadlines_notify_finance_once_per_date()
    {
        var org = await SeedAsync();
        var client = await ClientAsync(org, "Молочный завод");
        var partsType = await TypeAsync(ProcurementSetupDefaults.Parts);
        var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, partsType, client, false), Ct));
        var offer = Active(await ViewAsync(org, id));
        await OfferAsync(org, id);
        await CompleteAsync(org.Supply, Supply, id, offer.Id);
        await Pay(org.Initiator, Employee, (s, c) => s.SetSaleAsync(c, id, new ProcurementSaleInput(1_000_000, "UZS"), Ct));
        await CheckAsync(org, id);
        var row = Assert.Single(await RowsAsync(id));

        // Платёж через 2 дня: «скоро платёж» — финансисту (слот «финансы»), один раз.
        await Db(db => db.FinancePlannedPayments.Where(p => p.Id == row.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Date, FieldClock.Today.AddDays(2))));
        await AutomateAsync();
        var soon = Assert.Single(await NoticesAsync(org.Finance.Id, id));
        Assert.Equal("Через 3 дня платёж по закупке", soon.Title);
        Assert.Contains($"Оплата клиента {OneBase.Application.Procurement.ProcurementRules.Money(1_000_000)} UZS", soon.Body);
        Assert.Empty(await NoticesAsync(org.Director.Id, id));
        await AutomateAsync();
        Assert.Single(await NoticesAsync(org.Finance.Id, id));
        var log = await Db(db => db.WorkflowAutomationLogs.AsNoTracking().Where(l => l.Key.StartsWith($"pay:{row.Id}")).ToListAsync());
        Assert.Equal(ProcurementAutomation.NotificationKind, Assert.Single(log).RuleKind);
        var journal = (await ViewAsync(org, id)).Process!.Events.Select(e => e.Text).ToList();
        Assert.Contains(journal, t => t.StartsWith("Правило «Скоро платёж»: Уведомление «Через 3 дня платёж по закупке»"));

        // Просрочен: финансисту и директору (соисполнитель) — по одному; повтор — ничего.
        await Db(db => db.FinancePlannedPayments.Where(p => p.Id == row.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Date, FieldClock.Today.AddDays(-1))));
        await AutomateAsync();
        await AutomateAsync();
        Assert.Equal(["Через 3 дня платёж по закупке", "Просрочен платёж по закупке"], (await NoticesAsync(org.Finance.Id, id)).Select(n => n.Title));
        var overdue = Assert.Single(await NoticesAsync(org.Director.Id, id));
        Assert.Contains("просрочен на 1 дн.", overdue.Body);

        // Оплачено (отметка финансов) — новых напоминаний нет, даже с новой датой.
        await Pay(org.Finance, Accountant, (s, c) => s.MarkAsync(c, id, row.Id, new ProcurementPaymentMarkInput(true, null), Ct));
        await Db(db => db.FinancePlannedPayments.Where(p => p.Id == row.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Date, FieldClock.Today.AddDays(-3))));
        await AutomateAsync();
        Assert.Equal(2, (await NoticesAsync(org.Finance.Id, id)).Count);
    }

    /// <summary>
    /// Сценарий 12 (правила): «склад проверен» + условие «заявка для клиента» → уведомить автора и поставить задачу снабжению. Срабатывает один
    /// раз; правило, созданное позже события, его не догоняет; условие не выполнено — ничего; правило «склад проверен → проверить склад» не
    /// зацикливается (его собственное событие правил не запускает).
    /// </summary>
    [PostgresFact]
    public async Task Automation_rule_runs_once_with_condition_and_without_loops()
    {
        var org = await SeedAsync();
        var parts = await TypeAsync(ProcurementSetupDefaults.Parts);
        var earlyClient = await ClientAsync(org, "Ранний клиент");
        var early = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, parts, earlyClient, false), Ct));
        await Task.Delay(50);

        var notify = Action("notify", new
        {
            recipients = new[] { new WorkflowAssignee(WorkflowAssigneeKinds.Initiator) },
            title = "Склад проверен по вашей заявке",
            body = "Снабжение запросит КП на недостающее.",
        });
        var task = Action("create_task", new { title = "Проверить КП", assignees = new[] { new WorkflowAssignee(WorkflowAssigneeKinds.User, UserId: org.Supply.Id) }, dueDays = 2 });
        var ruleId = await RuleAsync($"Клиентская заявка {org.S}", "stock.checked", WorkflowCondition.Compare("request.has_client", "is_true"), notify, task);
        var loop = await RuleAsync($"Повторная проверка {org.S}", "stock.checked", null, new WorkflowAction("check_stock"));

        var meat = await ClientAsync(org, "Мясокомбинат");
        var withClient = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, parts, meat, false), Ct));
        var internalRequest = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, parts), Ct));
        Assert.True(await AutomateAsync() >= 4);

        // Заявка для клиента: уведомление автору, задача снабженцу, записи в журнале процесса.
        var notice = Assert.Single(await NoticesAsync(org.Initiator.Id, withClient));
        Assert.Equal("Склад проверен по вашей заявке", notice.Title);
        Assert.Contains("Снабжение запросит КП", notice.Body);
        Assert.True(await Db(db => db.WorkTasks.AnyAsync(t => t.AssigneeId == org.Supply.Id && t.Title.StartsWith("Проверить КП"))));
        var journal = (await ViewAsync(org, withClient)).Process!.Events.Select(e => e.Text).ToList();
        Assert.Contains(journal, t => t.StartsWith($"Правило «Клиентская заявка {org.S}»: Создана задача «Проверить КП»"));
        Assert.Single(journal, t => t.StartsWith($"Правило «Повторная проверка {org.S}»: Склад"));

        // Без клиента — условие не выполнено: ничего, но отметка есть (не проверяется повторно).
        Assert.Empty(await NoticesAsync(org.Initiator.Id, internalRequest));
        var instance = (await ViewAsync(org, internalRequest)).Process!.Id;
        var skipped = await Db(db => db.WorkflowAutomationLogs.AsNoTracking().SingleAsync(l => l.RuleId == ruleId && l.InstanceId == instance));
        Assert.Contains("условие не выполнено", skipped.Text);

        // Заявка до создания правил — правила её не догоняют.
        var earlyInstance = (await ViewAsync(org, early)).Process!.Id;
        Assert.False(await Db(db => db.WorkflowAutomationLogs.AnyAsync(l => l.InstanceId == earlyInstance && (l.RuleId == ruleId || l.RuleId == loop))));

        // Повторный проход: ничего нового — ни уведомлений, ни повторной проверки склада правилом.
        await AutomateAsync();
        Assert.Single(await NoticesAsync(org.Initiator.Id, withClient));
        journal = (await ViewAsync(org, withClient)).Process!.Events.Select(e => e.Text).ToList();
        Assert.Single(journal, t => t.StartsWith($"Правило «Повторная проверка {org.S}»: Склад"));
        Assert.Equal(2, await Db(db => db.WorkflowAutomationLogs.CountAsync(l => (l.RuleId == ruleId || l.RuleId == loop) && l.Key.StartsWith("ev:")
                                                                              && db.WorkflowInstances.Any(i => i.Id == l.InstanceId && i.SubjectId == withClient))));

        // Выключенное правило не срабатывает.
        await Db(db => db.WorkflowRules.Where(r => r.Id == ruleId || r.Id == loop).ExecuteUpdateAsync(x => x.SetProperty(r => r.IsActive, false)));
        var lateClient = await ClientAsync(org, "Поздний клиент");
        var later = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, parts, lateClient, false), Ct));
        await AutomateAsync();
        Assert.Empty(await NoticesAsync(org.Initiator.Id, later));
    }
}

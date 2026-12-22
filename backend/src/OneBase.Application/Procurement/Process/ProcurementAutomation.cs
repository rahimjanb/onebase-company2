using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Process;

/// <summary>
/// Событие процесса закупки для правил: код каталога, заявка, ключ однократности, когда случилось, подробности для текста, записано ли
/// правилом; Days — сдвиг события сроков (за сколько дней до платежа, на сколько просрочено), у прочих — null.
/// </summary>
public sealed record ProcurementOccurrence(string Event, Guid RequestId, string Key, DateTimeOffset At, string Details, bool ByRule = false, int? Days = null);

/// <summary>
/// Уведомления и правила автоматизации закупок (этап 7): раз в минуту (обработчик процессов) — события журнала процессов (новая заявка,
/// назначен ответственный, согласование, склад проверен, процесс завершён или отменён), сроки (задержка этапа, скоро платёж, просрочка
/// оплаты, нужна оплата) и факты (заказ создан, отгружен, приёмка, проблема при приёмке, платёж оплачен) по заявкам с процессом.
/// Каждое правило срабатывает по событию заявки один раз: отметка в workflow.AutomationLog (уникально правило + экземпляр + ключ) пишется
/// в той же записи, что уведомления и действия. Мгновенные события старше правила (или старше двух суток) не догоняются — новое правило
/// не рассылает историю. Канал — уведомления OneBase (колокольчик и push на устройство). Правила не утверждают и не платят: действия —
/// из каталога (уведомить, задача, ответственный, склад, график), оплата отмечается только финансами.
/// </summary>
public sealed class ProcurementAutomation(IAppDbContext db, WorkflowEngine engine) : IWorkflowTick
{
    public const string NotificationKind = "notification";
    public const string RuleKind = "rule";

    /// <summary>Сколько назад смотреть мгновенные события и факты.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromDays(2);

    /// <summary>«Скоро платёж» без сдвига в правиле — за 3 дня.</summary>
    private const int DueSoonDays = 3;

    /// <summary>Сколько срабатываний за один проход (остальное — в следующую минуту).</summary>
    private const int MaxRuns = 200;

    /// <summary>События журнала процесса → события каталога.</summary>
    private static readonly Dictionary<string, string> Journal = new()
    {
        ["process.started"] = "request.created",
        ["step.assigned"] = "step.assigned",
        ["approval.waiting"] = "approval.waiting",
        ["approval.approved"] = "approval.approved",
        ["approval.rejected"] = "approval.rejected",
        ["approval.returned"] = "approval.returned",
        ["action.check_stock"] = "stock.checked",
        ["process.completed"] = "process.completed",
        ["process.cancelled"] = "process.cancelled",
    };

    /// <summary>События, которые наступают по сроку или состоянию (не догоняются по времени создания правила).</summary>
    private static readonly HashSet<string> States = ["step.overdue", "payment.due_soon", "payment.overdue", "payment.required"];

    public string Name => "уведомления и правила закупок";

    private sealed record Notice(WorkflowNotificationRule Rule, List<WorkflowAssignee> Recipients);

    private sealed record Automation(WorkflowRule Rule, WorkflowCondition? Condition, List<WorkflowAction> Actions);

    public async Task<int> TickAsync(CancellationToken ct)
    {
        var module = ProcurementWorkflowCatalog.Module;
        var notices = (await db.WorkflowNotificationRules.AsNoTracking().Where(n => n.Module == module && n.IsActive).OrderBy(n => n.CreatedAt).ToListAsync(ct))
            .Select(n => new Notice(n, Parse<List<WorkflowAssignee>>(n.Recipients) ?? [])).ToList();
        var rules = (await db.WorkflowRules.AsNoTracking().Where(r => r.Module == module && r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.CreatedAt)
                .ToListAsync(ct))
            .Select(r => new Automation(r, r.Condition is null ? null : Parse<WorkflowCondition>(r.Condition), Parse<List<WorkflowAction>>(r.Actions) ?? [])).ToList();
        if (notices.Count + rules.Count == 0)
        {
            return 0;
        }

        var events = notices.Select(n => n.Rule.Event).Concat(rules.Select(r => r.Rule.Trigger)).ToHashSet();
        var offsets = notices.Where(n => n.Rule.OffsetDays is not null).Select(n => (n.Rule.Event, n.Rule.OffsetDays!.Value))
            .Concat(rules.Select(r => (r.Rule.Trigger, 0))).ToList();
        var now = DateTimeOffset.UtcNow;
        var occurrences = await OccurrencesAsync(events, offsets, now, ct);
        if (occurrences.Count == 0)
        {
            return 0;
        }

        var instances = await engine.InstancesAsync(ProcurementWorkflowCatalog.Subject, occurrences.Select(o => o.RequestId).Distinct().ToList(), ct);
        var ruleIds = notices.Select(n => n.Rule.Id).Concat(rules.Select(r => r.Rule.Id)).ToList();
        var instanceIds = instances.Values.Select(i => i.InstanceId).Distinct().ToList();
        var done = (await db.WorkflowAutomationLogs.AsNoTracking().Where(l => ruleIds.Contains(l.RuleId) && instanceIds.Contains(l.InstanceId))
                .Select(l => new { l.RuleId, l.InstanceId, l.Key }).ToListAsync(ct))
            .Select(l => (l.RuleId, l.InstanceId, l.Key)).ToHashSet();

        var runs = 0;
        foreach (var o in occurrences.OrderBy(o => o.At))
        {
            if (!instances.TryGetValue(o.RequestId, out var instance))
            {
                continue;
            }

            foreach (var n in notices.Where(n => n.Rule.Event == o.Event && Fits(n.Rule.DefinitionId, n.Rule.CreatedAt, instance.DefinitionId, o)
                                                 && Offset(n.Rule.Event, n.Rule.OffsetDays) == o.Days))
            {
                if (runs >= MaxRuns || !done.Add((n.Rule.Id, instance.InstanceId, o.Key)))
                {
                    continue;
                }

                runs += await RunAsync(n.Rule.Id, NotificationKind, instance.InstanceId, o, async () =>
                {
                    var users = await engine.NotifyByRuleAsync(instance.InstanceId, n.Rule.Name, n.Recipients, n.Rule.Title, n.Rule.Body, o.Details, ct);
                    return users.Count > 0 ? $"уведомлено: {users.Count}" : "получателей нет";
                }, ct);
            }

            // Правила автоматизации не срабатывают на события, которые записало правило: цепочки правил по кругу невозможны.
            foreach (var r in rules.Where(r => r.Rule.Trigger == o.Event && !o.ByRule && Fits(r.Rule.DefinitionId, r.Rule.CreatedAt, instance.DefinitionId, o)
                                               && o.Days == Offset(r.Rule.Trigger, null)))
            {
                if (runs >= MaxRuns || !done.Add((r.Rule.Id, instance.InstanceId, o.Key)))
                {
                    continue;
                }

                runs += await RunAsync(r.Rule.Id, RuleKind, instance.InstanceId, o, async () =>
                {
                    var result = await engine.AutomateAsync(instance.InstanceId, r.Rule.Name, r.Condition, r.Actions, ct);
                    return result.Matched ? string.Join("; ", result.Done) : "условие не выполнено";
                }, ct);
            }
        }

        return runs;
    }

    /// <summary>
    /// Срабатывание: работа и отметка — одной записью. Одновременный проход другого обработчика (уникальная отметка) или изменение процесса —
    /// откат, повтор в следующую минуту; ошибка правила (нет получателей, действие не подходит) — отметка с текстом ошибки, без повторов.
    /// </summary>
    private async Task<int> RunAsync(Guid ruleId, string kind, Guid instanceId, ProcurementOccurrence o, Func<Task<string>> work, CancellationToken ct)
    {
        string text;
        try
        {
            text = await work();
        }
        catch (Exception e) when (e is FieldValidationException or FieldConflictException or FieldNotFoundException or FieldForbiddenException or JsonException)
        {
            db.ChangeTracker.Clear();
            text = "ошибка: " + e.Message;
        }

        db.WorkflowAutomationLogs.Add(new WorkflowAutomationLog
        {
            InstanceId = instanceId, RuleId = ruleId, RuleKind = kind, Key = o.Key, Text = Trim($"{o.Event}: {text}", 1000), At = DateTimeOffset.UtcNow,
        });
        try
        {
            await db.SaveChangesAsync(ct);
            return 1;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    /// <summary>Правило подходит: процесс типа (или все), мгновенное событие — не раньше создания правила.</summary>
    private static bool Fits(Guid? definitionId, DateTimeOffset createdAt, Guid instanceDefinition, ProcurementOccurrence o) =>
        (definitionId is null || definitionId == instanceDefinition) && (States.Contains(o.Event) || o.At >= createdAt);

    /// <summary>Сдвиг правила для событий сроков: «скоро платёж» по умолчанию — 3 дня, задержка и просрочка — 0; прочие — без сдвига.</summary>
    private static int? Offset(string @event, int? days) => @event switch
    {
        "payment.due_soon" => days ?? DueSoonDays,
        "payment.overdue" or "step.overdue" => days ?? 0,
        _ => null,
    };

    // ---------- События ----------

    /// <summary>События заявок с процессом по нужным кодам: журнал процессов, сроки этапов и платежей, заказы, приёмки, оплаты.</summary>
    public async Task<List<ProcurementOccurrence>> OccurrencesAsync(IReadOnlySet<string> events, IReadOnlyList<(string Event, int Days)> offsets,
        DateTimeOffset now, CancellationToken ct)
    {
        var result = new List<ProcurementOccurrence>();
        var since = now - Window;
        var subject = ProcurementWorkflowCatalog.Subject;
        var today = FieldClock.LocalDate(now);

        var kinds = Journal.Where(j => events.Contains(j.Value)).Select(j => j.Key).ToList();
        if (kinds.Count > 0)
        {
            var journal = await (from e in db.WorkflowEvents.AsNoTracking()
                                 join i in db.WorkflowInstances.AsNoTracking() on e.InstanceId equals i.Id
                                 where i.Subject == subject && e.At >= since && kinds.Contains(e.Kind)
                                 orderby e.Id
                                 select new { e.Id, e.Kind, e.At, e.Text, e.Data, i.SubjectId })
                .Take(5000).ToListAsync(ct);
            result.AddRange(journal.Select(e => new ProcurementOccurrence(Journal[e.Kind], e.SubjectId, $"ev:{e.Id}", e.At, e.Text, e.Data?.Contains("\"rule\"") == true)));
        }

        if (events.Contains("step.overdue"))
        {
            var steps = await (from s in db.WorkflowSteps.AsNoTracking()
                               join i in db.WorkflowInstances.AsNoTracking() on s.InstanceId equals i.Id
                               where i.Subject == subject && i.Status == WorkflowInstanceStatus.Running && s.Status == WorkflowStepStatus.Active && s.DueAt != null
                                     && s.DueAt < now
                               select new { s.Id, s.Name, DueAt = s.DueAt!.Value, i.SubjectId })
                .ToListAsync(ct);
            foreach (var days in Days(offsets, "step.overdue"))
            {
                result.AddRange(steps.Where(s => s.DueAt.AddDays(days) <= now).Select(s => new ProcurementOccurrence("step.overdue", s.SubjectId, $"step:{s.Id}:d{days}",
                    s.DueAt.AddDays(days), $"Этап «{s.Name}» просрочен: срок был {FieldClock.LocalDate(s.DueAt):dd.MM.yyyy}" + (days > 0 ? $" (больше {days} дн.)" : ""),
                    Days: days)));
            }
        }

        if (events.Contains("payment.required"))
        {
            var waiting = await (from s in db.WorkflowSteps.AsNoTracking()
                                 join i in db.WorkflowInstances.AsNoTracking() on s.InstanceId equals i.Id
                                 where i.Subject == subject && i.Status == WorkflowInstanceStatus.Running && s.Status == WorkflowStepStatus.Active
                                       && s.Kind == WorkflowNodeKinds.Payment
                                 select new { s.Id, s.Name, s.EnteredAt, i.SubjectId })
                .ToListAsync(ct);
            result.AddRange(waiting.Select(s => new ProcurementOccurrence("payment.required", s.SubjectId, $"pay-step:{s.Id}", s.EnteredAt, $"Этап «{s.Name}» ждёт оплаты")));
        }

        if (events.Overlaps(["payment.due_soon", "payment.overdue", "payment.paid"]))
        {
            var payments = await PaymentsAsync(today, since, ct);
            foreach (var days in Days(offsets, "payment.due_soon"))
            {
                result.AddRange(payments.Where(p => !p.Paid && p.Date >= today && p.Date <= today.AddDays(days)).Select(p =>
                    new ProcurementOccurrence("payment.due_soon", p.RequestId, $"pay:{p.Id}:{p.Date:yyyyMMdd}:d{days}", now, PaymentText(p), Days: days)));
            }

            foreach (var days in Days(offsets, "payment.overdue"))
            {
                result.AddRange(payments.Where(p => !p.Paid && p.Date.AddDays(days) < today).Select(p =>
                    new ProcurementOccurrence("payment.overdue", p.RequestId, $"pay:{p.Id}:{p.Date:yyyyMMdd}:d{days}", now,
                        $"{PaymentText(p)} — просрочен на {today.DayNumber - p.Date.DayNumber} дн.", Days: days)));
            }

            if (events.Contains("payment.paid"))
            {
                result.AddRange(payments.Where(p => p.Paid && p.Changed >= since).Select(p =>
                    new ProcurementOccurrence("payment.paid", p.RequestId, $"paid:{p.Id}", p.Changed, $"Оплачено: {PaymentText(p)}")));
            }
        }

        if (events.Overlaps(["order.created", "order.shipped"]))
        {
            var sinceDay = FieldClock.LocalDate(since);
            var orders = await db.ProcurementPurchaseOrders.AsNoTracking()
                .Where(o => o.Status != ProcurementOrderStatus.Draft && o.Status != ProcurementOrderStatus.Cancelled
                            && ((o.OrderedAt != null && o.OrderedAt >= since) || (o.ShippedOn != null && o.ShippedOn >= sinceDay)))
                .Select(o => new
                {
                    o.Id, o.Number, o.OrderedAt, o.ShippedOn, Supplier = o.Supplier!.Name, o.Total,
                    Requests = o.Items.Where(i => i.RequestItem!.Request!.TypeId != null).Select(i => i.RequestItem!.RequestId).Distinct().ToList(),
                })
                .ToListAsync(ct);
            foreach (var o in orders)
            {
                foreach (var request in o.Requests)
                {
                    if (events.Contains("order.created") && o.OrderedAt is { } ordered && ordered >= since)
                    {
                        result.Add(new ProcurementOccurrence("order.created", request, $"order:{o.Id}", ordered,
                            $"Заказ {o.Number} поставщику «{o.Supplier}» на {ProcurementRules.Money(o.Total)} сум"));
                    }

                    if (events.Contains("order.shipped") && o.ShippedOn is { } shipped && shipped >= sinceDay)
                    {
                        result.Add(new ProcurementOccurrence("order.shipped", request, $"shipped:{o.Id}", FieldClock.DayStartUtc(shipped),
                            $"Поставщик «{o.Supplier}» отгрузил заказ {o.Number} {shipped:dd.MM.yyyy}"));
                    }
                }
            }
        }

        if (events.Overlaps(["receipt.posted", "receipt.discrepancy"]))
        {
            var receipts = await db.ProcurementStockDocuments.AsNoTracking()
                .Where(d => d.Kind == ProcurementStockDocumentKind.Receipt && d.Status == ProcurementStockDocumentStatus.Posted && d.OrderId != null
                            && d.PostedAt != null && d.PostedAt >= since)
                .Select(d => new
                {
                    d.Id, d.Number, PostedAt = d.PostedAt!.Value, Order = d.Order!.Number,
                    Defective = d.ReceiptLines.Sum(l => l.Defective), Shortage = d.ReceiptLines.Sum(l => l.Shortage),
                    Requests = d.ReceiptLines.Where(l => l.OrderItem!.RequestItem!.Request!.TypeId != null).Select(l => l.OrderItem!.RequestItem!.RequestId).Distinct()
                        .ToList(),
                })
                .ToListAsync(ct);
            foreach (var d in receipts)
            {
                foreach (var request in d.Requests)
                {
                    if (events.Contains("receipt.posted"))
                    {
                        result.Add(new ProcurementOccurrence("receipt.posted", request, $"receipt:{d.Id}", d.PostedAt, $"Приёмка {d.Number} по заказу {d.Order} проведена"));
                    }

                    if (events.Contains("receipt.discrepancy") && d.Defective + d.Shortage > 0)
                    {
                        result.Add(new ProcurementOccurrence("receipt.discrepancy", request, $"receipt:{d.Id}", d.PostedAt,
                            $"Приёмка {d.Number} по заказу {d.Order}: " + string.Join(", ", new[]
                            {
                                d.Defective > 0 ? $"брак {ProcurementRules.Quantity(d.Defective)}" : null,
                                d.Shortage > 0 ? $"недостача {ProcurementRules.Quantity(d.Shortage)}" : null,
                            }.Where(x => x is not null))));
                    }
                }
            }
        }

        return result;
    }

    private static IEnumerable<int> Days(IReadOnlyList<(string Event, int Days)> offsets, string @event)
    {
        var list = offsets.Where(o => o.Event == @event).Select(o => o.Days).ToList();
        // Правило автоматизации без сдвига и уведомление без сдвига — по умолчанию события (3 дня для «скоро платёж», 0 — для просрочек).
        list.Add(Offset(@event, null)!.Value);
        return list.Distinct();
    }

    private sealed record Payment(Guid Id, Guid RequestId, string Party, DateOnly Date, decimal Amount, string Currency, string? Counterparty, bool Paid,
        DateTimeOffset Changed);

    private static string PaymentText(Payment p) =>
        $"{(p.Party == "client" ? "Оплата клиента" : "Оплата поставщику")} {ProcurementRules.Money(p.Amount)} {p.Currency} к {p.Date:dd.MM.yyyy}"
        + (p.Counterparty is { Length: > 0 } c ? $" — {c}" : "");

    /// <summary>
    /// Платежи заявок с процессом: клиента (по заявке) и поставщику (по заказам позиций заявок, без затрат заказа); неоплаченные — все,
    /// оплаченные — изменённые за окно. Платёж заказа на несколько заявок — заявке, по условиям которой создан, иначе первой.
    /// </summary>
    private async Task<List<Payment>> PaymentsAsync(DateOnly today, DateTimeOffset since, CancellationToken ct)
    {
        var subject = ProcurementWorkflowCatalog.Subject;
        var withProcess = db.WorkflowInstances.Where(i => i.Subject == subject).Select(i => i.SubjectId);
        var client = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.ProcurementRequestId != null && p.PurchaseOrderId == null && p.Flow == FinanceFlow.In && withProcess.Contains(p.ProcurementRequestId.Value)
                        && ((p.PaidOn == null && p.MatchedAmount < p.Amount) || (p.UpdatedAt ?? p.CreatedAt) >= since))
            .Select(p => new { p.Id, Request = p.ProcurementRequestId!.Value, p.Date, p.Amount, p.Currency, p.Counterparty, p.PaidOn, p.MatchedAmount, p.UpdatedAt, p.CreatedAt })
            .ToListAsync(ct);
        var supplier = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.PurchaseOrderId != null && p.CostKind == null && ((p.PaidOn == null && p.MatchedAmount < p.Amount) || (p.UpdatedAt ?? p.CreatedAt) >= since)
                        && db.ProcurementPurchaseOrderItems.Any(i => i.OrderId == p.PurchaseOrderId && withProcess.Contains(i.RequestItem!.RequestId)))
            .Select(p => new
            {
                p.Id, p.ProcurementRequestId, p.Date, p.Amount, p.Currency, p.Counterparty, p.PaidOn, p.MatchedAmount, p.UpdatedAt, p.CreatedAt,
                Requests = db.ProcurementPurchaseOrderItems.Where(i => i.OrderId == p.PurchaseOrderId && withProcess.Contains(i.RequestItem!.RequestId))
                    .Select(i => i.RequestItem!.RequestId).Distinct().ToList(),
            })
            .ToListAsync(ct);
        static bool Paid(DateOnly? paidOn, decimal matched, decimal amount) => paidOn is not null || matched >= amount;
        return
        [
            .. client.Select(p => new Payment(p.Id, p.Request, "client", p.Date, p.Amount, p.Currency, p.Counterparty, Paid(p.PaidOn, p.MatchedAmount, p.Amount),
                p.UpdatedAt ?? p.CreatedAt)),
            .. supplier.Where(p => p.Requests.Count > 0).Select(p => new Payment(p.Id,
                p.ProcurementRequestId is { } own && p.Requests.Contains(own) ? own : p.Requests.Order().First(), "supplier", p.Date, p.Amount, p.Currency,
                p.Counterparty, Paid(p.PaidOn, p.MatchedAmount, p.Amount), p.UpdatedAt ?? p.CreatedAt)),
        ];
    }

    private static T? Parse<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, WorkflowGraph.Json);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}

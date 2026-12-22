using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;
using OneBase.Domain.Work;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Process;

/// <summary>
/// Заявка на закупку как предмет процесса (procurement.request). Поля условий — из заявки, склада, заказов поставщику, платёжного календаря
/// и закреплённых условий; слоты — финансист, директор, руководитель снабжения из настроек снабжения (не выбран — по роли, как в прежнем
/// маршруте); действия — склад (проверка, резерв, снятие), запрос поставщику, предоплата клиента, разрешение заказа. Ход процесса
/// переносится в статус заявки, чтобы заказы, склад, отчёты и списки работали как с прежними заявками: до согласования — «Отправлена» (на
/// согласовании — шаг по согласующему), после — «Утверждена» (к закупке), возврат — «Требуется доработка», отказ и отмена — с резервом.
/// </summary>
public sealed class ProcurementProcessSubject(IAppDbContext db, ProcurementRequestService requests, UserNotifier notifier, ProcurementPaymentSchedule schedule,
    IProcurementServicePayment servicePayment) : IWorkflowSubject
{
    /// <summary>Данные процесса заявки: итог проверки склада, предоплата клиента пропущена, заказ разрешён правилом.</summary>
    public const string StockKey = "stock";
    public const string SkipPrepaymentKey = "skipClientPrepayment";
    public const string OrderAllowedKey = "orderAllowed";

    private static readonly ProcurementRequestStatus[] ApprovedStatuses =
        [ProcurementRequestStatus.Approved, ProcurementRequestStatus.PartiallyFulfilled, ProcurementRequestStatus.Fulfilled];

    /// <summary>Виды документов процесса, которые закрывает вложение другого вида или сама запись (КП — предложение, заказ — заказ).</summary>
    private static readonly Dictionary<string, string[]> DocumentAliases = new()
    {
        ["payment_order"] = ["payment"],
        ["receipt_act"] = ["act"],
        ["foreign_invoice"] = ["invoice"],
    };

    public string Subject => ProcurementWorkflowCatalog.Subject;
    public string Module => ProcurementWorkflowCatalog.Module;
    public WorkflowCatalog Catalog => ProcurementWorkflowCatalog.Catalog;
    public UserNotificationKind ActionKind => UserNotificationKind.ProcurementRequest;
    public UserNotificationKind StatusKind => UserNotificationKind.ProcurementStatus;

    public string Link(Guid subjectId) => $"/requests/{subjectId}";

    /// <summary>Заявка процесса (в том числе новая, ещё не сохранённая — заявка снабжения из сервиса запускает процесс в той же записи).</summary>
    public async Task LoadAsync(WorkflowRun run, CancellationToken ct) =>
        run.State = db.ChangeTracker.Entries<ProcurementRequest>().FirstOrDefault(e => e.Entity.Id == run.Instance.SubjectId && e.State == EntityState.Added)?.Entity
                    ?? await db.ProcurementRequests.Include(r => r.Items).Include(r => r.Department).FirstOrDefaultAsync(r => r.Id == run.Instance.SubjectId, ct)
                    ?? throw new FieldNotFoundException("Заявка не найдена.");

    private static ProcurementRequest Request(WorkflowRun run) => (ProcurementRequest)run.State!;

    private static List<ProcurementRequestItem> Active(ProcurementRequest r) => r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).ToList();

    public async Task<Dictionary<Guid, string>> TitlesAsync(IReadOnlyCollection<Guid> subjectIds, CancellationToken ct) =>
        await db.ProcurementRequests.AsNoTracking().Where(r => subjectIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => $"заявка {r.Number} «{r.Title}»", ct);

    // ---------- Поля ----------

    public Task<decimal?> AmountAsync(WorkflowRun run, CancellationToken ct) => Task.FromResult<decimal?>(Request(run).PurchaseTotal);

    public Task<Guid?> InitiatorAsync(WorkflowRun run, CancellationToken ct) => Task.FromResult<Guid?>(Request(run).InitiatorId);

    public async Task<object?> FieldAsync(WorkflowRun run, string field, CancellationToken ct)
    {
        var r = Request(run);
        switch (field)
        {
            case "request.amount": return r.PurchaseTotal;
            case "request.type": return r.TypeId;
            case "request.kind": return r.Kind.ToString();
            case "request.warranty": return r.Warranty;
            case "request.priority": return r.Priority.ToString();
            case "request.department": return r.DepartmentId;
            case "request.has_client": return r.ClientId is not null;
            case "request.client": return r.ClientId;
            case "request.supplier": return await SupplierAsync(r, ct);
            case "request.desired_date": return r.DesiredDate;
            case "request.initiator": return r.InitiatorId;
            case "stock.available": return (await StockAsync(run, ct)).Available;
            case "stock.partial": return (await StockAsync(run, ct)).Partial;
            case "client.prepayment_required": return Prepayment(run).Required;
            case "client.prepayment_percent": return Prepayment(run).Percent;
            case "client.manager":
                return r.ClientId is { } clientId ? await db.CrmClients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.ManagerId).FirstOrDefaultAsync(ct) : null;
            case "supplier.manager":
                return await SupplierAsync(r, ct) is { } supplierId
                    ? await db.ProcurementSuppliers.AsNoTracking().Where(s => s.Id == supplierId).Select(s => s.ManagerId).FirstOrDefaultAsync(ct)
                    : null;
            case "order.responsible":
                return (await OrdersAsync(r, ct)).Select(o => (Guid?)o.ResponsibleId).FirstOrDefault();
            case "order.shipped": return await HappenedAsync(run, "order.shipped", ct);
            case "order.received": return await HappenedAsync(run, "receipt.posted", ct);
            case "payment.supplier_paid":
                var rows = await SupplierPaymentsAsync(r, ct);
                return rows.Count > 0 && rows.All(Paid);
            case "payment.client_paid":
                return (await ClientPaymentAsync(run, "all", ct)).Satisfied && (Prepayment(run).Required || (await ClientPaymentsAsync(r, ct)) is { Count: > 0 } c && c.All(Paid));
            case "payment.overdue":
                var today = WorkflowCalendar.Today(run.Now);
                return (await PaymentsAsync(r, ct)).Any(p => !Paid(p) && p.Date < today);
            case "client.overdue_debt":
                return r.ClientId is { } client ? await ProcurementFinance.ClientOverdueAsync(db, client, WorkflowCalendar.Today(run.Now), ct) : 0m;
            default:
                return null;
        }
    }

    private async Task<Guid?> SupplierAsync(ProcurementRequest r, CancellationToken ct) =>
        r.SupplierId ?? (await OrdersAsync(r, ct)).Select(o => (Guid?)o.SupplierId).FirstOrDefault();

    private (bool Required, decimal Percent) Prepayment(WorkflowRun run)
    {
        var r = Request(run);
        var snapshot = ProcurementTermsSnapshot.Parse(r.TermsSnapshot) ?? new ProcurementTermsSnapshot(null, null, null, r.Warranty, run.Now);
        return snapshot.ClientPrepayment(r.ClientId is not null, run.Flag(SkipPrepaymentKey));
    }

    /// <summary>Склад: итог последней проверки процесса, а без неё — по текущим остаткам.</summary>
    private async Task<(bool Available, bool Partial)> StockAsync(WorkflowRun run, CancellationToken ct)
    {
        if (run.Data[StockKey] is JsonObject saved)
        {
            return (saved["available"]?.GetValue<bool>() ?? false, saved["partial"]?.GetValue<bool>() ?? false);
        }

        return Stock(await requests.StockCoverAsync(Request(run), ct));
    }

    private static (bool Available, bool Partial) Stock(List<ProcurementStockCover> cover)
    {
        var available = cover.Count > 0 && cover.All(c => c.Covered);
        return (available, !available && cover.Any(c => c.Partly));
    }

    /// <summary>Заказы поставщику по позициям заявки (кроме отменённых).</summary>
    private async Task<List<ProcurementPurchaseOrder>> OrdersAsync(ProcurementRequest r, CancellationToken ct)
    {
        var items = r.Items.Select(i => i.Id).ToList();
        return await db.ProcurementPurchaseOrders.AsNoTracking()
            .Where(o => o.Status != ProcurementOrderStatus.Cancelled && o.Items.Any(i => items.Contains(i.RequestItemId)))
            .OrderBy(o => o.CreatedAt).ToListAsync(ct);
    }

    /// <summary>Оплаты поставщику по заказам заявки (строки платёжного календаря заказа без затрат — таможни, фрахта …).</summary>
    private async Task<List<OneBase.Domain.Crm.FinancePlannedPayment>> SupplierPaymentsAsync(ProcurementRequest r, CancellationToken ct)
    {
        var orders = (await OrdersAsync(r, ct)).Select(o => o.Id).ToList();
        return await RowsAsync(p => p.PurchaseOrderId != null && orders.Contains(p.PurchaseOrderId.Value) && p.CostKind == null, ct);
    }

    /// <summary>Оплаты клиента по заявке (поступления графика клиента), в том числе созданные этой же операцией.</summary>
    private Task<List<OneBase.Domain.Crm.FinancePlannedPayment>> ClientPaymentsAsync(ProcurementRequest r, CancellationToken ct) =>
        RowsAsync(p => p.ProcurementRequestId == r.Id && p.PurchaseOrderId == null && p.Flow == OneBase.Domain.Crm.FinanceFlow.In, ct);

    /// <summary>Все платежи заявки: поставщику по заказам и клиента по заявке.</summary>
    private async Task<List<OneBase.Domain.Crm.FinancePlannedPayment>> PaymentsAsync(ProcurementRequest r, CancellationToken ct) =>
        [.. await SupplierPaymentsAsync(r, ct), .. (await ClientPaymentsAsync(r, ct))];

    private async Task<List<OneBase.Domain.Crm.FinancePlannedPayment>> RowsAsync(
        System.Linq.Expressions.Expression<Func<OneBase.Domain.Crm.FinancePlannedPayment, bool>> where, CancellationToken ct)
    {
        var saved = await db.FinancePlannedPayments.AsNoTracking().Where(where).ToListAsync(ct);
        var test = where.Compile();
        var ids = saved.Select(p => p.Id).ToHashSet();
        return [.. saved, .. db.FinancePlannedPayments.Local.Where(p => test(p) && !ids.Contains(p.Id))];
    }

    /// <summary>Оплачено: стоит дата оплаты или сумма полностью закрыта подтверждёнными операциями (сверка ведёт финансы, здесь только чтение).</summary>
    private static bool Paid(OneBase.Domain.Crm.FinancePlannedPayment p) => ProcurementFinance.Paid(p);

    // ---------- Кто согласует и исполняет ----------

    public async Task<IReadOnlyList<Guid>> DepartmentHeadsAsync(WorkflowRun run, CancellationToken ct)
    {
        var department = Request(run).DepartmentId;
        return await db.WorkDepartmentHeads.AsNoTracking().Where(h => h.DepartmentId == department && h.User!.IsActive).Select(h => h.UserId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> SlotAsync(WorkflowRun run, string slot, CancellationToken ct)
    {
        var settings = await db.ProcurementSettings.AsNoTracking().Select(s => new { s.DirectorApproverId, s.SupplyApproverId }).FirstOrDefaultAsync(ct);
        async Task<Guid?> ActiveAsync(Guid? id) => id is { } u && await db.Users.AnyAsync(x => x.Id == u && x.IsActive, ct) ? u : null;
        return slot switch
        {
            "director" => await ActiveAsync(settings?.DirectorApproverId) is { } d ? [d] : await ProcurementPeople.DirectorsAsync(db, ct),
            "finance" => await ProcurementPeople.FinanceAsync(db, ct),
            "supply_head" => await ActiveAsync(settings?.SupplyApproverId) is { } s ? [s] : await ProcurementPeople.SupplyHeadsAsync(db, ct),
            _ => [],
        };
    }

    public async Task<IReadOnlyList<Guid>> AssignersAsync(CancellationToken ct) => await db.ActiveUsersWithAsync(Permissions.ProcurementAssign, ct, withoutAdmin: true);

    /// <summary>Задача исполнителя без отдела — в отделе «Снабжение» (код supply), а если его нет — в отделе заявки.</summary>
    public async Task<Guid?> TaskDepartmentAsync(WorkflowRun run, CancellationToken ct) =>
        await db.Departments.AsNoTracking().Where(d => d.Code == ProcurementPeople.SupplyDepartment).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct)
        ?? Request(run).DepartmentId;

    /// <summary>
    /// Правила согласования: подходят активные правила, у которых совпали заданные условия (тип, отдел, поставщик, сумма к закупке от/до
    /// включительно); подходящие складываются по приоритету (меньше — раньше): уровни по порядку, одинаковый согласующий — один раз.
    /// </summary>
    public async Task<WorkflowApprovalPlan?> ApprovalPlanAsync(WorkflowRun run, CancellationToken ct)
    {
        var r = Request(run);
        var supplier = await SupplierAsync(r, ct);
        var amount = r.PurchaseTotal;
        var rules = await db.ProcurementApprovalRules.AsNoTracking()
            .Where(x => x.IsActive && (x.TypeId == null || x.TypeId == r.TypeId) && (x.DepartmentId == null || x.DepartmentId == r.DepartmentId)
                        && (x.SupplierId == null || x.SupplierId == supplier) && (x.MinAmount == null || amount >= x.MinAmount)
                        && (x.MaxAmount == null || amount <= x.MaxAmount))
            .OrderBy(x => x.Priority).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        if (rules.Count == 0)
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var levels = new List<WorkflowApprovalLevel>();
        foreach (var rule in rules)
        {
            foreach (var level in Levels(rule.Levels))
            {
                var approvers = level.Approvers.Where(a => seen.Add(Key(a))).ToList();
                if (approvers.Count > 0)
                {
                    levels.Add(level with { Approvers = approvers });
                }
            }
        }

        return new WorkflowApprovalPlan(string.Join(" + ", rules.Select(x => x.Name)), levels);

        static string Key(WorkflowAssignee a) => $"{a.Kind}|{a.UserId}|{a.RoleId}|{a.Permission}|{a.Field}|{a.Slot}";
    }

    private static List<WorkflowApprovalLevel> Levels(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<WorkflowApprovalLevel>>(json, WorkflowGraph.Json) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    // ---------- Действия ----------

    public async Task<string?> ActAsync(WorkflowRun run, WorkflowStep step, WorkflowAction action, CancellationToken ct)
    {
        var r = Request(run);
        switch (action.Code)
        {
            case "check_stock":
            {
                var cover = await requests.StockCoverAsync(r, ct);
                var (available, partial) = Stock(cover);
                run.Data[StockKey] = new JsonObject { ["available"] = available, ["partial"] = partial };
                return available ? "Склад: всё есть"
                    : partial ? "Склад: есть часть — " + string.Join(", ", cover.Where(c => c.Partly && !c.Covered).Select(c => c.Name))
                    : "Склад: нужного нет";
            }

            case "reserve_stock":
            {
                var text = await requests.ReserveAvailableAsync(r, ct);
                r.UsesStock = Active(r).Any(i => i.FromStock > 0 || i.ReceivedQty > 0);
                var (available, partial) = Stock(await requests.StockCoverAsync(r, ct));
                run.Data[StockKey] = new JsonObject { ["available"] = available, ["partial"] = partial };
                if (text is not null)
                {
                    requests.LogProcess(r, run.Actor.UserId, "reserved", null, null, $"Зарезервировано на складе (процесс): {text}");
                }

                return text is null ? "Резерв: на складе свободного нет" : $"Зарезервировано: {text}";
            }

            case "release_reserve":
                await requests.ReleaseReserveAsync(r, ct);
                foreach (var item in Active(r))
                {
                    item.FromStock = Math.Min(item.Quantity, item.IssuedQty);
                }

                ProcurementRequestService.RefreshByProcess(r);
                return "Резерв снят";
            case "request_supplier":
            {
                var lines = Active(r).Where(i => i.ToPurchase > 0).OrderBy(i => i.LineNo)
                    .Select(i => $"{i.Name} — {ProcurementRules.Quantity(i.ToPurchase)} {i.UnitCode}").ToList();
                var list = lines.Count > 0 ? string.Join(", ", lines) : "всё есть на складе";
                if (action.Params?.TryGetValue("assignees", out var value) == true && run.Resolve is { } resolve
                    && System.Text.Json.JsonSerializer.Deserialize<List<WorkflowAssignee>>(value, WorkflowGraph.Json) is { Count: > 0 } who)
                {
                    foreach (var user in (await resolve(who, ct)).Where(u => u != run.Actor.UserId))
                    {
                        notifier.Notify(user, ActionKind, $"Запросите КП поставщиков: заявка {r.Number}", list, Link(r.Id), run.Now);
                    }
                }

                return $"Запрос поставщику: {list}";
            }

            case "create_payment_schedule":
            {
                var party = action.Params?.TryGetValue("party", out var value) == true && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
                if (!ProcurementPaymentSchedule.IsParty(party))
                {
                    throw new FieldConflictException("Действие «Создать график платежей»: выберите, чей график — клиента или поставщика.");
                }

                var result = await schedule.PlanAsync(r, party, run.Now, run.Actor.UserId, null, ct, run.Flag(SkipPrepaymentKey));
                return result.Text(party!);
            }

            case "skip_client_prepayment":
                run.SetFlag(SkipPrepaymentKey, true);
                return "Предоплата клиента по заявке не требуется";
            case "allow_order":
                run.SetFlag(OrderAllowedKey, true);
                return "Оформление заказа поставщику разрешено";
            default:
                throw new FieldConflictException($"Действие «{action.Code}» не поддерживается для заявок на закупку — проверьте схему процесса.");
        }
    }

    // ---------- События, оплаты, документы ----------

    public async Task<bool> HappenedAsync(WorkflowRun run, string @event, CancellationToken ct)
    {
        var r = Request(run);
        switch (@event)
        {
            case "request.created":
                return true;
            case "stock.checked":
                return run.Data[StockKey] is not null;
            case "order.created":
                return (await OrdersAsync(r, ct)).Count > 0;
            case "order.shipped":
            {
                var orders = await OrdersAsync(r, ct);
                return orders.Count > 0 && orders.All(o => o.ShippedOn is not null || o.Status is ProcurementOrderStatus.PartiallyDelivered
                    or ProcurementOrderStatus.Delivered or ProcurementOrderStatus.Completed);
            }

            case "receipt.posted":
            {
                // Принято всё, что закупалось (нечего закупать — ждать нечего).
                var purchase = Active(r).Where(i => i.ToPurchase > 0).ToList();
                return purchase.All(i => i.ReceivedQty >= i.ToPurchase);
            }

            case "payment.paid":
                return (await PaymentsAsync(r, ct)).Any(Paid);
            case "payment.overdue":
            {
                var today = WorkflowCalendar.Today(run.Now);
                return (await PaymentsAsync(r, ct)).Any(p => !Paid(p) && p.Date < today);
            }

            case "payment.due_soon":
            {
                var today = WorkflowCalendar.Today(run.Now);
                return (await PaymentsAsync(r, ct)).Any(p => !Paid(p) && p.Date >= today && p.Date <= today.AddDays(3));
            }

            case "payment.required":
                return (await PaymentsAsync(r, ct)).Any(p => !Paid(p));
            case "approval.approved":
                return run.Flag(WorkflowData.Approved);
            case "approval.rejected":
                return run.Flag(WorkflowData.Rejected);
            case "approval.returned":
                return run.Flag(WorkflowData.Returned);
            default:
                return false;
        }
    }

    /// <summary>
    /// Этап оплаты: график по условиям создаётся (досоздаётся) при входе и при каждой проверке; дальше — ждать по настройке этапа.
    /// Клиент: предоплата не нужна (не для клиента, гарантия, правила, пропущена правилом) — сразу дальше; запчасти сервисной заявки —
    /// по оплате КП сервиса; иначе «первого платежа» — хоть одна строка графика клиента оплачена, «всех» — получена вся предоплата (процент
    /// от суммы продажи). Поставщик: «первого» — оплачена хоть одна строка по заказам заявки, «всех» — оплачены все выставленные строки.
    /// Оплачено — только дата оплаты от финансов или сверка с выпиской (MatchedAmount), отметок закупок нет.
    /// </summary>
    public async Task<WorkflowPaymentState> PaymentAsync(WorkflowRun run, WorkflowStep step, WorkflowPayment payment, bool entering, CancellationToken ct)
    {
        var r = Request(run);
        var plan = await schedule.PlanAsync(r, payment.Party, run.Now, run.Actor.UserId, WorkflowCalendar.Today(step.EnteredAt), ct, run.Flag(SkipPrepaymentKey));
        var planText = entering || plan.Created > 0 ? plan.Text(payment.Party) + ". " : "";
        if (payment.Party == ProcurementPaymentSchedule.Client)
        {
            var state = await ClientPaymentAsync(run, payment.Await, ct);
            return state with { Text = planText + state.Text };
        }

        var rows = await SupplierPaymentsAsync(r, ct);
        var paid = rows.Count(Paid);
        var satisfied = payment.Await switch
        {
            "first" => paid > 0,
            "all" => rows.Count > 0 && paid == rows.Count,
            _ => true,
        };
        return new WorkflowPaymentState(satisfied, planText + (rows.Count == 0 ? "строк оплаты поставщику ещё нет" : $"оплачено поставщику {paid} из {rows.Count} платежей"));
    }

    /// <summary>Оплата клиента по настройке ожидания (none, first, all) — см. PaymentAsync.</summary>
    private async Task<WorkflowPaymentState> ClientPaymentAsync(WorkflowRun run, string awaitMode, CancellationToken ct)
    {
        var r = Request(run);
        if (r.ServiceTicketId is { } ticket)
        {
            if (awaitMode == "none")
            {
                return new WorkflowPaymentState(true, "оплата клиента — по КП сервисной заявки");
            }

            var (ok, text) = await servicePayment.PrepaidAsync(ticket, ct);
            return new WorkflowPaymentState(ok, text);
        }

        var (required, percent) = Prepayment(run);
        if (!required)
        {
            return new WorkflowPaymentState(true, r.ClientId is null ? "закупка не для клиента — оплаты клиента нет" : "предоплата клиента не требуется");
        }

        if (awaitMode == "none")
        {
            return new WorkflowPaymentState(true, $"предоплата клиента {percent:0.##} % — без ожидания");
        }

        var rows = await ClientPaymentsAsync(r, ct);
        if (awaitMode == "first")
        {
            return new WorkflowPaymentState(rows.Any(p => ProcurementFinance.PaidAmount(p) > 0), rows.Count == 0
                ? "строк оплаты клиента ещё нет"
                : $"клиент оплатил {rows.Count(Paid)} из {rows.Count} платежей");
        }

        if (r.ClientAmount is not { } total || total <= 0)
        {
            return new WorkflowPaymentState(false, $"ждём предоплату клиента {percent:0.##} % — укажите сумму продажи клиенту");
        }

        var snapshot = ProcurementTermsSnapshot.Parse(r.TermsSnapshot);
        var currency = r.ClientCurrency ?? snapshot?.Client?.Currency ?? "UZS";
        var need = Math.Round(total * percent / 100m, 2, MidpointRounding.AwayFromZero);
        var got = rows.Where(p => p.Currency == currency).Sum(ProcurementFinance.PaidAmount);
        return new WorkflowPaymentState(got >= need,
            $"предоплата клиента {percent:0.##} %: получено {ProcurementRules.Money(got)} из {ProcurementRules.Money(need)} {currency}");
    }

    public async Task<IReadOnlyList<string>> MissingDocumentsAsync(WorkflowRun run, IReadOnlyList<string> types, CancellationToken ct)
    {
        if (types.Count == 0)
        {
            return [];
        }

        var r = Request(run);
        var offers = await db.ProcurementOffers.AsNoTracking().Where(o => o.RequestId == r.Id).Select(o => new { o.Id, o.Status }).ToListAsync(ct);
        var orders = (await OrdersAsync(r, ct)).Select(o => o.Id).ToList();
        var offerIds = offers.Select(o => o.Id).ToList();
        var kinds = (await db.ProcurementDocuments.AsNoTracking()
                .Where(d => d.Kind != null && ((d.OwnerType == ProcurementRules.RequestDoc && d.OwnerId == r.Id)
                                               || (d.OwnerType == "offer" && offerIds.Contains(d.OwnerId))
                                               || (d.OwnerType == "order" && orders.Contains(d.OwnerId))))
                .Select(d => d.Kind!).Distinct().ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var type in types)
        {
            var present = kinds.Contains(type)
                          || (DocumentAliases.TryGetValue(type, out var aliases) && aliases.Any(kinds.Contains))
                          || (type == "offer" && offers.Any(o => o.Status != ProcurementOfferStatus.Rejected))
                          || (type == "supplier_order" && orders.Count > 0)
                          || (type == "client_issue" && Active(r).Any(i => i.IssuedQty > 0));
            if (!present)
            {
                missing.Add(type);
            }
        }

        if (missing.Count == 0)
        {
            return [];
        }

        var names = await db.ProcurementDocumentTypes.AsNoTracking().Where(d => missing.Contains(d.Code)).ToDictionaryAsync(d => d.Code, d => d.Name, ct);
        return missing.Select(m => names.GetValueOrDefault(m) ?? m).ToList();
    }

    // ---------- Ход процесса → заявка ----------

    /// <summary>
    /// Статус заявки по ходу процесса: отменён — «Отклонена» (последнее решение — отказ) или «Отменена», невыданное отменяется и резерв
    /// снимается; завершён — «Выполнена», если всё выдано, иначе «Утверждена»; идёт — согласование (по согласующему уровня), доработка,
    /// утверждена (согласование пройдено или заказ разрешён правилом) или «Отправлена». Смена статуса — в историю заявки.
    /// </summary>
    public async Task SyncAsync(WorkflowRun run, CancellationToken ct)
    {
        var r = Request(run);
        var from = r.Status;
        var to = Target(run, r);
        if (run.Instance.Status == WorkflowInstanceStatus.Cancelled && from is not (ProcurementRequestStatus.Rejected or ProcurementRequestStatus.Cancelled))
        {
            await requests.CloseByProcessAsync(r, to == ProcurementRequestStatus.Rejected, ct);
        }

        if (to == from)
        {
            return;
        }

        if (to == ProcurementRequestStatus.Approved && !ApprovedStatuses.Contains(from))
        {
            ProcurementRequestService.MarkApproved(r, run.LastApproverId, run.Now);
        }

        if (to is ProcurementRequestStatus.HeadApproval or ProcurementRequestStatus.FinanceApproval or ProcurementRequestStatus.SupplyApproval
            or ProcurementRequestStatus.DirectorApproval)
        {
            r.ForwardedAt = run.Now;
        }

        r.Status = to;
        r.UpdatedAt = run.Now;
        ProcurementRequestService.RefreshByProcess(r);
        var where = run.Current is { } step ? $" — этап «{step.Name}»" : "";
        requests.LogProcess(r, run.Actor.UserId, "process", from, to, $"Процесс: {ProcurementRules.Label(from)} → {ProcurementRules.Label(to)}{where}");
    }

    private static ProcurementRequestStatus Target(WorkflowRun run, ProcurementRequest r)
    {
        // Заявку закрыли вне процесса (сервис снял все позиции) — процесс её не открывает снова.
        if (run.Instance.Status != WorkflowInstanceStatus.Completed && r.Status is ProcurementRequestStatus.Cancelled or ProcurementRequestStatus.Rejected
            && !run.Flag(WorkflowData.Rejected))
        {
            return r.Status;
        }

        switch (run.Instance.Status)
        {
            case WorkflowInstanceStatus.Cancelled:
                return run.Flag(WorkflowData.Rejected) ? ProcurementRequestStatus.Rejected : ProcurementRequestStatus.Cancelled;
            case WorkflowInstanceStatus.Completed:
                var active = Active(r);
                return active.Count > 0 && active.All(i => i.IssuedQty >= i.Quantity) ? ProcurementRequestStatus.Fulfilled
                    : ApprovedStatuses.Contains(r.Status) ? r.Status
                    : ProcurementRequestStatus.Approved;
        }

        if (run.Current is { Kind: WorkflowNodeKinds.Approval } approval)
        {
            var level = WorkflowApprovalData.Of(approval).Level(approval.Level);
            var approvers = level?.Approvers ?? [];
            return approvers.Any(a => a is { Kind: WorkflowAssigneeKinds.Slot, Slot: "director" }) ? ProcurementRequestStatus.DirectorApproval
                : approvers.Any(a => a is { Kind: WorkflowAssigneeKinds.Slot, Slot: "finance" }) ? ProcurementRequestStatus.FinanceApproval
                : approvers.Any(a => a is { Kind: WorkflowAssigneeKinds.Slot, Slot: "supply_head" }) ? ProcurementRequestStatus.SupplyApproval
                : approvers.Any(a => a.Kind == WorkflowAssigneeKinds.DepartmentHead) ? ProcurementRequestStatus.HeadApproval
                : ProcurementRequestStatus.Submitted;
        }

        if (run.Flag(WorkflowData.Returned) && !run.Flag(WorkflowData.Approved))
        {
            return ProcurementRequestStatus.RevisionRequired;
        }

        if (run.Flag(WorkflowData.Approved) || run.Flag(OrderAllowedKey))
        {
            return ApprovedStatuses.Contains(r.Status) ? r.Status : ProcurementRequestStatus.Approved;
        }

        return ProcurementRequestStatus.Submitted;
    }
}

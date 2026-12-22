using OneBase.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Procurement.Setup;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement;

/// <summary>Списки заявок по типам закупки: фильтры по процессу и колонки процесса (текущий этап, ответственные, поставка).</summary>
public sealed partial class ProcurementRequestService
{
    /// <summary>Шапка раздела: настроены ли типы закупки и сколько у сотрудника активных этапов на идущих процессах закупок.</summary>
    internal static async Task<(bool Process, int Steps)> ProcessNavAsync(IAppDbContext db, Guid me, CancellationToken ct)
    {
        var process = await db.ProcurementTypes.AnyAsync(t => t.IsActive && t.ArchivedAt == null, ct);
        if (!process)
        {
            return (false, 0);
        }

        var module = ProcurementWorkflowCatalog.Module;
        var steps = await (from a in db.WorkflowAssignments
                           join s in db.WorkflowSteps on a.StepId equals s.Id
                           join i in db.WorkflowInstances on a.InstanceId equals i.Id
                           where a.UserId == me && a.Status == WorkflowAssignmentStatus.Active && s.Status == WorkflowStepStatus.Active
                                 && i.Module == module && i.Status == WorkflowInstanceStatus.Running
                           select s.Id).Distinct().CountAsync(ct);
        return (true, steps);
    }

    private sealed record RowStep(string? Status, string? Name, string? Kind, DateTimeOffset? DueAt, List<string> Responsible, DateOnly? Delivery, string? Payment = null);

    /// <summary>Фильтры по типу, клиенту, поставщику, сумме и текущему этапу процесса (название, ответственный, просрочка).</summary>
    private IQueryable<ProcurementRequest> ProcessFiltered(IQueryable<ProcurementRequest> q, ProcurementProcessFilter f)
    {
        if (f.TypeId is { } type)
        {
            q = q.Where(r => r.TypeId == type);
        }

        if (f.ClientId is { } client)
        {
            q = q.Where(r => r.ClientId == client);
        }

        if (f.SupplierId is { } supplier)
        {
            q = q.Where(r => r.SupplierId == supplier);
        }

        if (f.MinTotal is { } min)
        {
            q = q.Where(r => r.EstimatedTotal >= min);
        }

        if (f.MaxTotal is { } max)
        {
            q = q.Where(r => r.EstimatedTotal <= max);
        }

        var name = f.Step?.Trim();
        if (string.IsNullOrEmpty(name) && !f.Overdue && f.ResponsibleId is null)
        {
            return q;
        }

        var steps = db.WorkflowSteps.Where(st => st.Status == WorkflowStepStatus.Active);
        if (!string.IsNullOrEmpty(name))
        {
            steps = steps.Where(st => st.Name == name);
        }

        if (f.Overdue)
        {
            var now = DateTimeOffset.UtcNow;
            steps = steps.Where(st => st.DueAt != null && st.DueAt < now);
        }

        if (f.ResponsibleId is { } user)
        {
            steps = steps.Where(st => db.WorkflowAssignments.Any(a => a.StepId == st.Id && a.UserId == user && a.Status == WorkflowAssignmentStatus.Active));
        }

        const string subject = ProcurementWorkflowCatalog.Subject;
        return q.Where(r => db.WorkflowInstances.Any(i => i.Subject == subject && i.SubjectId == r.Id && i.Status == WorkflowInstanceStatus.Running
                                                          && steps.Any(st => st.InstanceId == i.Id)));
    }

    /// <summary>Текущий этап процессов заявок страницы, его ответственные и плановая поставка по заказам; оплата — если её видно.</summary>
    private async Task<Dictionary<Guid, RowStep>> RowProcessAsync(List<Guid> ids, bool payment, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        const string subject = ProcurementWorkflowCatalog.Subject;
        var instances = await db.WorkflowInstances.AsNoTracking().Where(i => i.Subject == subject && ids.Contains(i.SubjectId))
            .Select(i => new
            {
                i.Id, i.SubjectId, i.Status,
                Step = db.WorkflowSteps.Where(st => st.InstanceId == i.Id && st.Status == WorkflowStepStatus.Active).OrderByDescending(st => st.Seq)
                    .Select(st => new { st.Id, st.Name, st.Kind, st.DueAt }).FirstOrDefault(),
            })
            .ToListAsync(ct);
        var stepIds = instances.Where(i => i.Step is not null).Select(i => i.Step!.Id).ToList();
        var people = (await db.WorkflowAssignments.AsNoTracking()
                .Where(a => stepIds.Contains(a.StepId) && a.Status == WorkflowAssignmentStatus.Active)
                .OrderBy(a => a.AssignedAt)
                .Select(a => new { a.StepId, FullName = db.Users.Where(u => u.Id == a.UserId).Select(u => u.FullName).FirstOrDefault() ?? "—" })
                .ToListAsync(ct))
            .GroupBy(a => a.StepId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.FullName).Distinct().ToList());
        var delivery = (await db.ProcurementPurchaseOrders.AsNoTracking()
                .Where(o => o.Status != ProcurementOrderStatus.Cancelled && o.ExpectedDate != null && o.Items.Any(i => ids.Contains(i.RequestItem!.RequestId)))
                .Select(o => new { o.ExpectedDate, Requests = o.Items.Select(i => i.RequestItem!.RequestId).Distinct().ToList() })
                .ToListAsync(ct))
            .SelectMany(o => o.Requests.Where(ids.Contains).Select(r => (Request: r, Date: o.ExpectedDate!.Value)))
            .GroupBy(x => x.Request)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Date));
        var payments = payment ? await PaymentStateAsync(ids, ct) : [];
        var result = new Dictionary<Guid, RowStep>();
        foreach (var id in ids)
        {
            var instance = instances.FirstOrDefault(i => i.SubjectId == id);
            var step = instance?.Step;
            result[id] = new RowStep(instance?.Status.ToString(), step?.Name, step?.Kind, step?.DueAt,
                step is not null ? people.GetValueOrDefault(step.Id) ?? [] : [], delivery.TryGetValue(id, out var d) ? d : null, payments.GetValueOrDefault(id));
        }

        return result;
    }

    /// <summary>
    /// Оплата по заявкам страницы: платежи клиента по заявке и оплаты поставщику по заказам её позиций (без затрат заказа). Оплачено — дата
    /// оплаты от финансов или полная сверка с выпиской. paid — всё оплачено, overdue — есть просроченный неоплаченный, due — ждёт оплаты.
    /// </summary>
    private async Task<Dictionary<Guid, string>> PaymentStateAsync(List<Guid> ids, CancellationToken ct)
    {
        var today = OneBase.Application.Field.FieldClock.Today;
        var client = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.ProcurementRequestId != null && ids.Contains(p.ProcurementRequestId.Value) && p.PurchaseOrderId == null
                        && p.Flow == OneBase.Domain.Crm.FinanceFlow.In)
            .Select(p => new { Request = p.ProcurementRequestId!.Value, Paid = p.PaidOn != null || p.MatchedAmount >= p.Amount, p.Date }).ToListAsync(ct);
        var supplier = await (from p in db.FinancePlannedPayments
                              where p.PurchaseOrderId != null && p.CostKind == null
                              from i in db.ProcurementPurchaseOrderItems
                              where i.OrderId == p.PurchaseOrderId && ids.Contains(i.RequestItem!.RequestId)
                              select new { Request = i.RequestItem!.RequestId, p.Id, Paid = p.PaidOn != null || p.MatchedAmount >= p.Amount, p.Date })
            .Distinct().ToListAsync(ct);
        return client.Select(x => (x.Request, x.Paid, x.Date)).Concat(supplier.Select(x => (x.Request, x.Paid, x.Date)))
            .GroupBy(x => x.Request)
            .ToDictionary(g => g.Key, g => g.All(x => x.Paid) ? "paid" : g.Any(x => !x.Paid && x.Date < today) ? "overdue" : "due");
    }

    private static ProcurementRowProcess RowProcess(Guid typeId, string typeName, string? client, string? supplier, decimal quantity, RowStep? step) =>
        new(typeId, typeName, client, supplier, quantity, step?.Name, step?.Kind, step?.DueAt, step?.DueAt is { } due && due < DateTimeOffset.UtcNow,
            step?.Responsible ?? [], step?.Delivery, step?.Status, step?.Payment);

    /// <summary>Тип, клиент, оборудование, поставщик и закреплённые условия заявки по типу — для карточки.</summary>
    private async Task<ProcurementRequestTyped> TypedAsync(ProcurementRequest r, Guid typeId, CancellationToken ct)
    {
        var type = await db.ProcurementTypes.AsNoTracking().Where(t => t.Id == typeId).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? "—";
        var client = r.ClientId is { } c ? await db.CrmClients.AsNoTracking().Where(x => x.Id == c).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var equipment = r.EquipmentId is { } e
            ? await db.CrmEquipment.AsNoTracking().Where(x => x.Id == e)
                .Select(x => (x.Manufacturer != null ? x.Manufacturer.Name + " " : "") + x.Model + (x.SerialNumber != null ? " · " + x.SerialNumber : ""))
                .FirstOrDefaultAsync(ct)
            : null;
        var supplier = r.SupplierId is { } s ? await db.ProcurementSuppliers.AsNoTracking().Where(x => x.Id == s).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        return new ProcurementRequestTyped(typeId, type, r.ClientId, client, r.EquipmentId, equipment, r.SupplierId, supplier, r.Warranty,
            Process.ProcurementTermsSnapshot.Parse(r.TermsSnapshot));
    }
}

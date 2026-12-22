using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.AI.Consultant;
using OneBase.AI.Security;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Procurement.Process;
using OneBase.Application.Security;
using OneBase.Domain.Workflow;

namespace OneBase.AI.Tools.Data;

/// <summary>
/// 13. Заявки по процессам (типы закупки): с номером — ход процесса одной заявки (этап, срок, исполнители, чего не хватает, решения, условия
/// оплаты); без номера — идущие заявки с текущим этапом, просроченные первыми (узкие места). Только чтение — теми же сервисами и правами,
/// что карточка заявки: согласовать, оплатить, выполнить или пропустить этап AI не может.
/// </summary>
internal sealed class GetProcurementProcessTool(ProcurementRequestService requests, IUserPermissions permissions, ProcurementProcessService process, IAppDbContext db)
    : ProcurementTool(requests, permissions)
{
    public override string Name => "get_procurement_process";
    public override string Title => "Снабжение: заявки по процессам — этапы, задержки, чего не хватает";
    public override string? RequiredPermission => Permissions.ProcurementRequest;
    public override IReadOnlyList<string>? AlternativePermissions => [.. AnyProcurement, Permissions.ProcurementFinance];

    public override string Description =>
        "Заявки по типам закупки (настраиваемые процессы). С номером заявки (request) — её процесс: тип, статус, текущий этап, срок и " +
        "просрочка, исполнители, чего не хватает (документы, обязательные поля), пройденные этапы с итогом, решения согласующих, последние " +
        "записи журнала, закреплённые условия оплаты. Без номера — идущие заявки по процессам с текущим этапом, сроком, ответственными и " +
        "числом дней на этапе; просроченные первыми (узкие места). Фильтры: тип закупки, только просроченные этапы. Только чтение.";

    public override string? UsageHint =>
        "Где застряла заявка, какой этап просрочен, чего не хватает для движения процесса — get_procurement_process (с номером — одна заявка).";

    public override JsonElement InputSchema { get; } = Schema(
        ("request", new { type = "string", description = "Номер заявки, например PR-2026-00012. Без номера — список идущих заявок по процессам." }),
        ("type", new { type = "string", description = "Тип закупки: название (например «Запчасти»)." }),
        ("overdue_only", new { type = "boolean", description = "Только заявки с просроченным текущим этапом." }),
        LimitArg(15));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var ctx = await ContextAsync(context, ct);
        if (args.Str("request") is { } number)
        {
            var id = await db.ProcurementRequests.AsNoTracking().Where(r => r.Number == number.Trim().ToUpperInvariant()).Select(r => (Guid?)r.Id)
                         .FirstOrDefaultAsync(ct)
                     ?? throw new FieldNotFoundException($"Заявка {number} не найдена.");
            ProcurementProcessView view;
            try
            {
                view = await process.GetAsync(ctx, id, ct); // права и видимость — как у карточки (чужую не отдаст)
            }
            catch (FieldForbiddenException)
            {
                // Как get_purchase_requests: чужая заявка для пользователя «не найдена», а не «есть, но закрыта».
                throw new FieldNotFoundException($"Заявка {number} не найдена среди заявок, которые видит пользователь.");
            }

            return Data(One(view), new DataSource("OneBase → Заявки → процесс", view.Number, $"/requests/{id}"));
        }

        Guid? typeId = null;
        if (args.Str("type") is { } typeQuery)
        {
            var types = await db.ProcurementTypes.AsNoTracking().Select(t => new { t.Id, t.Name, t.Code }).ToListAsync(ct);
            typeId = (types.FirstOrDefault(t => string.Equals(t.Code, typeQuery, StringComparison.OrdinalIgnoreCase))
                      ?? WorkFieldText.Find(types, typeQuery, t => t.Name, "type", "Типы закупки"))!.Id;
        }

        var overdue = args.Bool("overdue_only") == true;
        var limit = Limit(args, 15);
        var page = await Requests.SearchAsync(ctx, new ProcurementRequestSearch("all", "open", null, null, null, null, null, null, "created", true, 1, 200,
            new ProcurementProcessFilter(TypeId: typeId, Overdue: overdue)), ct);
        var now = DateTimeOffset.UtcNow;
        var rows = page.Items.Where(r => r.Process is { ProcessStatus: not null })
            .OrderByDescending(r => r.Process!.StepOverdue).ThenBy(r => r.Process!.StepDueAt ?? DateTimeOffset.MaxValue).ToList();
        args.Count("requests", rows.Count, Math.Min(rows.Count, limit));
        return Data(new
        {
            Total = rows.Count,
            Overdue = rows.Count(r => r.Process!.StepOverdue),
            Requests = rows.Take(limit).Select(r => new
            {
                r.Number,
                r.Title,
                Type = r.Process!.TypeName,
                Status = Label(r.Status),
                Client = r.Process.ClientName,
                Supplier = r.Process.SupplierName,
                Step = r.Process.StepName,
                StepDue = Day(r.Process.StepDueAt),
                r.Process.StepOverdue,
                OverdueDays = r.Process.StepDueAt is { } due && due < now ? (int)(now - due).TotalDays : 0,
                Responsible = r.Process.Responsible,
                PlannedDelivery = Day(r.Process.PlannedDelivery),
                Payment = r.Process.Payment switch { "paid" => "оплачено", "overdue" => "просрочка оплаты", "due" => "ожидает оплаты", _ => null },
                PurchaseTotal = R(r.PurchaseTotal),
                Link = $"/requests/{r.Id}",
            }),
        }, new DataSource("OneBase → Заявки по процессам", overdue ? "только просроченные этапы" : null, "/requests/all"));
    }

    private static object One(ProcurementProcessView v)
    {
        var p = v.Process;
        var current = p?.Steps.FirstOrDefault(s => s.Status == WorkflowStepStatus.Active);
        return new
        {
            v.Number,
            v.Title,
            Status = v.StatusLabel,
            Type = v.TypeName,
            NotStarted = p is null,
            MissingFields = v.MissingFields,
            Process = p is null ? null : new
            {
                p.DefinitionName,
                Version = p.VersionNumber,
                Status = p.Status switch
                {
                    WorkflowInstanceStatus.Running => "идёт",
                    WorkflowInstanceStatus.Completed => "завершён",
                    WorkflowInstanceStatus.Cancelled => "отменён",
                    _ => "остановлен ошибкой",
                },
                p.Error,
                Started = Day(p.StartedAt),
                Finished = Day(p.FinishedAt),
                Current = current is null ? null : new
                {
                    current.Name,
                    current.Kind,
                    Entered = Day(current.EnteredAt),
                    DaysOnStep = (int)(DateTimeOffset.UtcNow - current.EnteredAt).TotalDays,
                    Due = Day(current.DueAt),
                    current.Overdue,
                    WaitUntil = Day(current.WaitUntil),
                    Level = current.Levels > 1 ? $"{current.Level + 1} из {current.Levels}" : null,
                    Assignees = current.Assignees.Where(a => a.Status == WorkflowAssignmentStatus.Active).Select(a => a.Name),
                    MissingDocuments = p.Can.MissingDocuments,
                },
                Passed = p.Steps.Where(s => s.Status != WorkflowStepStatus.Active).OrderBy(s => s.Seq).Select(s => new
                {
                    s.Name,
                    Status = s.Status.ToString(),
                    s.Outcome,
                    Finished = Day(s.FinishedAt),
                    By = s.FinishedByName,
                }),
                Decisions = p.Decisions.Select(d => new { d.StepName, d.UserName, Decision = d.Decision.ToString(), d.Comment, At = Day(d.At) }),
                Journal = p.Events.OrderByDescending(e => e.Id).Take(15).Select(e => new { At = Day(e.At), e.Text }),
                p.Responsible,
            },
        };
    }
}

/// <summary>
/// 14. Платежи по закупкам: с номером заявки — её платежи (условия сторон, продажа клиенту, строки графика клиента и поставщику, статус и чем
/// подтверждена оплата: выписка или отметка финансов); без номера — финансы закупок за период (закупка, себестоимость, продажа, валовая
/// прибыль, предоплаты, оплачено, долг, просрочено, ожидается, просроченные и ближайшие платежи). Только чтение: оплату отмечают финансы.
/// </summary>
internal sealed class GetProcurementPaymentsTool(ProcurementRequestService requests, IUserPermissions permissions, ProcurementPaymentService payments, IAppDbContext db)
    : ProcurementTool(requests, permissions)
{
    public override string Name => "get_procurement_payments";
    public override string Title => "Снабжение: платежи, предоплаты и просрочки по закупкам";
    public override string? RequiredPermission => Permissions.ProcurementFinance;
    public override IReadOnlyList<string>? AlternativePermissions => [Permissions.FinancePlan, Permissions.ProcurementManage];

    public override string Description =>
        "Платежи заявок по типам закупки (в сумах и валюте). С номером заявки (request) — условия оплаты поставщику и клиенту, продажа " +
        "клиенту, нужна ли предоплата клиента, строки графика (дата, сумма, статус: оплачено, просрочено, ожидается; чем подтверждено: выписка " +
        "банка или отметка финансов), итоги по валютам. Без номера — финансы закупок за период по дате заявки (по умолчанию с начала года): " +
        "закупка, себестоимость, продажа, разница, валовая прибыль, предоплаты клиентов и поставщикам, оплачено, не оплачено, просрочено, " +
        "ожидается, заявки с наибольшей просрочкой, просроченные и ближайшие (14 дней) платежи. Оплата считается выполненной только по " +
        "выписке или отметке финансов. Только чтение.";

    public override string? UsageHint =>
        "Просроченные платежи поставщикам и клиентов по закупкам, предоплаты, маржа закупок для клиентов — get_procurement_payments.";

    public override JsonElement InputSchema { get; } = Schema(
        ("request", new { type = "string", description = "Номер заявки, например PR-2026-00012. Без номера — финансы закупок за период." }),
        FromArg,
        ToArg,
        ("overdue_only", new { type = "boolean", description = "Только заявки с просроченными платежами (без номера)." }),
        LimitArg(10));

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var ctx = await ContextAsync(context, ct);
        if (args.Str("request") is { } number)
        {
            var id = await db.ProcurementRequests.AsNoTracking().Where(r => r.Number == number.Trim().ToUpperInvariant()).Select(r => (Guid?)r.Id)
                         .FirstOrDefaultAsync(ct)
                     ?? throw new FieldNotFoundException($"Заявка {number} не найдена.");
            var v = await payments.GetAsync(ctx, id, ct);
            return Data(new
            {
                Request = number.Trim().ToUpperInvariant(),
                Sale = v.ClientAmount is { } sale ? new { Amount = R(sale, 2), Currency = v.ClientCurrency ?? v.ClientTerms?.Currency ?? "UZS" } : null,
                SupplierTerms = v.SupplierTerms is { } s ? new { s.Name, s.Summary, s.Individual } : null,
                ClientTerms = v.ClientTerms is { } c ? new { c.Name, c.Summary, c.Individual } : null,
                ClientPrepayment = v.PrepaymentRequired ? $"нужна: {v.PrepaymentPercent} %" : "не требуется",
                v.ServiceNote,
                PendingSchedule = v.Pending,
                Rows = v.Rows.Select(Row),
                Totals = v.Totals.Select(t => new { Party = Party(t.Party), t.Currency, Planned = R(t.Planned, 2), Paid = R(t.Paid, 2), Overdue = R(t.Overdue, 2), Expected = R(t.Expected, 2) }),
            }, new DataSource("OneBase → Заявки → платежи", number, $"/requests/{id}"));
        }

        var to = WorkFieldText.Date(args, "to");
        var from = WorkFieldText.Date(args, "from");
        var f = await payments.FinanceAsync(ctx, new ProcurementFinanceFilter(from, to, null, null, null, args.Bool("overdue_only") == true), ct);
        var limit = Limit(args, 10);
        args.Count("requests", f.Rows.Count, Math.Min(limit, f.Rows.Count));
        return Data(new
        {
            Period = Range(f.From, f.To),
            Totals = new
            {
                Requests = f.Totals.Requests,
                Purchase = R(f.Totals.Purchase),
                Cost = R(f.Totals.Cost),
                Sale = R(f.Totals.Sale),
                Difference = R(f.Totals.Difference),
                GrossProfit = R(f.Totals.GrossProfit),
                ClientPrepaid = R(f.Totals.ClientPrepaid),
                SupplierPrepaid = R(f.Totals.SupplierPrepaid),
                Paid = R(f.Totals.Paid),
                Unpaid = R(f.Totals.Unpaid),
                Overdue = R(f.Totals.Overdue),
                Expected = R(f.Totals.Expected),
                ToSuppliers = new { Paid = R(f.Totals.OutPaid), Unpaid = R(f.Totals.OutUnpaid), Overdue = R(f.Totals.OutOverdue) },
                FromClients = new { Paid = R(f.Totals.InPaid), Unpaid = R(f.Totals.InUnpaid), Overdue = R(f.Totals.InOverdue) },
                WithoutRate = f.Totals.WithoutRate,
            },
            MostOverdue = f.Rows.Where(r => r.InOverdue + r.OutOverdue > 0).OrderByDescending(r => r.InOverdue + r.OutOverdue).Take(limit).Select(r => new
            {
                r.Number, r.Title, Type = r.TypeName, Client = r.ClientName, SupplierOverdue = R(r.OutOverdue), ClientOverdue = R(r.InOverdue), Link = $"/requests/{r.RequestId}",
            }),
            Overdue = f.Overdue.Take(limit).Select(Row),
            Upcoming = f.Upcoming.Take(limit).Select(Row),
        }, new DataSource("OneBase → Финансы закупок", Range(f.From, f.To), "/requests/finance"));
    }

    private static string Party(string party) => party == "client" ? "клиент" : "поставщику";

    private static object Row(ProcurementPaymentRow r) => new
    {
        Party = Party(r.Party),
        Date = Day(r.Date),
        Amount = R(r.Amount, 2),
        r.Currency,
        AmountUzs = R(r.AmountUzs),
        Status = r.Status switch { "paid" => "оплачено", "overdue" => "просрочено", _ => "ожидается" },
        PaidOn = Day(r.PaidOn),
        Confirmation = r.Confirmation switch { "bank" => "выписка банка", "mark" => "отметка финансов", "partial" => "сверено частично", _ => null },
        r.OrderNumber,
        r.Counterparty,
        r.Note,
    };
}

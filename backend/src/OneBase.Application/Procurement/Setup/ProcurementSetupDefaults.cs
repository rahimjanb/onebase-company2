using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Setup;

/// <summary>
/// Начальные настройки настраиваемых закупок — создаются один раз (пустые таблицы) и дальше правятся в настройках: виды документов,
/// шаблоны условий оплаты, правило согласования «Все закупки — директор», типы «Оборудование», «Запчасти», «Клипсы» с процессами из ТЗ и
/// «Обычная закупка», «Комплектующие» с процессом «как сейчас» (руководитель → финансист → директор сверх лимита), уведомления о сроках оплаты.
/// </summary>
public static class ProcurementSetupDefaults
{
    public static readonly IReadOnlyList<(string Code, string Name)> DocumentTypes =
    [
        ("request", "Заявка"),
        ("offer", "Коммерческое предложение"),
        ("invoice", "Счёт"),
        ("contract", "Договор"),
        ("supplier_order", "Заказ поставщику"),
        ("foreign_invoice", "Invoice"),
        ("payment_order", "Платёжное поручение"),
        ("receipt_act", "Акт приёмки"),
        ("claim", "Претензия"),
        ("client_issue", "Выдача клиенту"),
    ];

    public const string DocumentFormats = "pdf, jpg, png, xlsx, docx";

    public const string Equipment = "equipment";
    public const string Parts = "parts";
    public const string Clips = "clips";
    public const string Regular = "regular";
    public const string Components = "components";

    private static readonly WorkflowAssignee Supply = new(WorkflowAssigneeKinds.Permission, Permission: Security.Permissions.ProcurementManage);
    private static readonly WorkflowAssignee Keeper = new(WorkflowAssigneeKinds.Permission, Permission: Security.Permissions.ProcurementWarehouse);
    private static readonly WorkflowAssignee Initiator = new(WorkflowAssigneeKinds.Initiator);
    private static readonly WorkflowAssignee Head = new(WorkflowAssigneeKinds.DepartmentHead);
    private static readonly WorkflowAssignee Director = new(WorkflowAssigneeKinds.Slot, Slot: "director");
    private static readonly WorkflowAssignee Finance = new(WorkflowAssigneeKinds.Slot, Slot: "finance");

    /// <summary>Создаёт недостающее; что уже есть (хоть одна запись в таблице) — не трогает.</summary>
    public static async Task SeedAsync(IAppDbContext db, decimal directorLimit, CancellationToken ct)
    {
        var docCodes = (await db.ProcurementDocumentTypes.Select(d => d.Code).ToListAsync(ct)).ToHashSet();
        for (var i = 0; i < DocumentTypes.Count; i++)
        {
            var (code, name) = DocumentTypes[i];
            if (!docCodes.Contains(code))
            {
                db.ProcurementDocumentTypes.Add(new ProcurementDocumentType { Code = code, Name = name, Formats = DocumentFormats, SortOrder = (i + 1) * 10, System = true });
            }
        }

        var terms = new Dictionary<string, Guid>();
        if (!await db.ProcurementPaymentTerms.AnyAsync(ct))
        {
            foreach (var (key, term) in PaymentTerms())
            {
                db.ProcurementPaymentTerms.Add(term);
                terms[key] = term.Id;
            }
        }

        if (!await db.ProcurementApprovalRules.AnyAsync(ct))
        {
            db.ProcurementApprovalRules.Add(new ProcurementApprovalRule
            {
                Name = "Все закупки — директор",
                Priority = 1000,
                Levels = JsonSerializer.Serialize(new List<WorkflowApprovalLevel> { new([Director]) }, WorkflowGraph.Json),
            });
        }

        if (!await db.ProcurementTypes.AnyAsync(ct))
        {
            var versions = new WorkflowDefinitionService(db);
            var order = 10;
            foreach (var (code, name, kind, description, graph) in Types(directorLimit))
            {
                var typeId = Guid.CreateVersion7();
                var def = versions.Create(ProcurementWorkflowCatalog.Module, ProcurementSetupService.DefinitionCode(typeId), name, description, graph, null,
                    "Процесс по умолчанию");
                db.ProcurementTypes.Add(new ProcurementType
                {
                    Id = typeId,
                    Code = code,
                    Name = name,
                    Description = description,
                    BaseKind = kind,
                    SortOrder = order,
                    DefinitionId = def.Id,
                    SupplierTermId = code switch
                    {
                        Equipment => Term(terms, "supplier_individual"),
                        Parts => Term(terms, "supplier_prepay"),
                        Clips => Term(terms, "supplier_clips"),
                        _ => null,
                    },
                    ClientTermId = code switch
                    {
                        Equipment => Term(terms, "client_individual"),
                        Parts => Term(terms, "client_prepay"),
                        Clips => Term(terms, "client_deferral"),
                        _ => null,
                    },
                    WarrantyAllowed = code == Parts,
                    StockRules = JsonSerializer.Serialize(code switch
                    {
                        Equipment => new ProcurementStockRules(CheckStock: false, Reserve: false, SerialNumbers: true),
                        _ => new ProcurementStockRules(),
                    }, WorkflowGraph.Json),
                });
                order += 10;
            }

            // Запчасти сервисных заявок — процессом «Запчасти» (склад, предоплата клиента по КП, согласование, заказ, оплата поставщику).
            var parts = db.ProcurementTypes.Local.First(t => t.Code == Parts).Id;
            if (await db.ProcurementSettings.FirstOrDefaultAsync(ct) is { } settings)
            {
                settings.ServiceTypeId ??= parts;
            }
            else
            {
                db.ProcurementSettings.Add(new ProcurementSettings { DirectorLimit = directorLimit, ServiceTypeId = parts });
            }
        }

        if (!await db.WorkflowNotificationRules.AnyAsync(n => n.Module == ProcurementWorkflowCatalog.Module, ct))
        {
            db.WorkflowNotificationRules.Add(new WorkflowNotificationRule
            {
                Module = ProcurementWorkflowCatalog.Module,
                Name = "Скоро платёж",
                Event = "payment.due_soon",
                OffsetDays = 3,
                Recipients = JsonSerializer.Serialize(new List<WorkflowAssignee> { Finance }, WorkflowGraph.Json),
                Title = "Через 3 дня платёж по закупке",
            });
            db.WorkflowNotificationRules.Add(new WorkflowNotificationRule
            {
                Module = ProcurementWorkflowCatalog.Module,
                Name = "Просрочка оплаты",
                Event = "payment.overdue",
                OffsetDays = 0,
                Recipients = JsonSerializer.Serialize(new List<WorkflowAssignee> { Finance, Director with { Role = WorkflowAssigneeRoles.Co } }, WorkflowGraph.Json),
                Title = "Просрочен платёж по закупке",
            });
        }

        await db.SaveChangesAsync(ct);
    }

    private static Guid? Term(Dictionary<string, Guid> terms, string key) => terms.TryGetValue(key, out var id) ? id : null;

    private static IEnumerable<(string Key, ProcurementPaymentTerm Term)> PaymentTerms()
    {
        yield return ("supplier_prepay", Template("Поставщику: 100 % предоплата", ProcurementTermParty.Supplier,
            Part(100, ProcurementPaymentBase.OrderDate, 0)));
        yield return ("supplier_clips", Template("Поставщику: 50 % через 20 дней и 50 % через 30 дней после отгрузки", ProcurementTermParty.Supplier,
            Part(50, ProcurementPaymentBase.SupplierShipment, 20), Part(50, ProcurementPaymentBase.SupplierShipment, 30)));
        yield return ("supplier_individual", new ProcurementPaymentTerm
        {
            Name = "Поставщику: индивидуальные условия",
            Party = ProcurementTermParty.Supplier,
            Individual = true,
            Note = "Части оплаты задаются в каждой сделке.",
        });
        yield return ("client_prepay", Template("Клиент: 100 % предоплата", ProcurementTermParty.Client,
            Part(100, ProcurementPaymentBase.Approval, 0)));
        yield return ("client_deferral", Template("Клиент: без предоплаты, по отсрочке", ProcurementTermParty.Client,
            Part(100, ProcurementPaymentBase.ClientShipment, 0, "Срок — по отсрочке клиента из CRM.")));
        yield return ("client_individual", new ProcurementPaymentTerm
        {
            Name = "Клиент: индивидуальные условия",
            Party = ProcurementTermParty.Client,
            Individual = true,
            Note = "Части оплаты задаются в каждой сделке.",
        });
    }

    private static ProcurementPaymentTerm Template(string name, ProcurementTermParty party, params ProcurementPaymentTermPart[] parts)
    {
        var term = new ProcurementPaymentTerm { Name = name, Party = party, DayKind = ProcurementDayKind.Calendar };
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i].TermId = term.Id;
            parts[i].SortOrder = i;
            term.Parts.Add(parts[i]);
        }

        return term;
    }

    private static ProcurementPaymentTermPart Part(decimal percent, ProcurementPaymentBase basis, int days, string? note = null) =>
        new() { Percent = percent, Base = basis, OffsetDays = days, Note = note };

    /// <summary>Типы по умолчанию и их процессы. Схемы проходят проверку WorkflowGraphCheck (тест).</summary>
    public static IReadOnlyList<(string Code, string Name, ProcurementRequestKind Kind, string Description, WorkflowGraph Graph)> Types(decimal directorLimit) =>
    [
        (Equipment, "Оборудование", ProcurementRequestKind.Equipment,
            "Индивидуальные условия поставщика и клиента, согласование директора, заказ, платежи по условиям сделки, поставка и приёмка.", EquipmentGraph()),
        (Parts, "Запчасти", ProcurementRequestKind.Parts,
            "Склад: есть — резерв и выдача; нет — запрос поставщику, предоплата клиента (кроме гарантии), согласование, заказ со 100 % предоплатой.",
            PartsGraph()),
        (Clips, "Клипсы", ProcurementRequestKind.Regular,
            "Со склада — клиенту без предоплаты, по отсрочке; при нехватке — согласование, заказ, оплата поставщику 50 % / 50 % после отгрузки.",
            ClipsGraph()),
        (Regular, "Обычная закупка", ProcurementRequestKind.Regular,
            "Как сейчас: резерв со склада, руководитель отдела → финансист → директор, если сумма больше лимита директора.", CurrentGraph(directorLimit)),
        (Components, "Комплектующие", ProcurementRequestKind.Components,
            "Как сейчас: резерв со склада, руководитель отдела → финансист → директор, если сумма больше лимита директора.", CurrentGraph(directorLimit)),
    ];

    /// <summary>
    /// «Как сейчас»: склад (проверка и резерв имеющегося, как прежняя отправка) → руководитель отдела → всё есть на складе — выдача, иначе
    /// финансист → директор сверх лимита → закупка; отказ — отмена (резерв снимается), доработка — автору.
    /// </summary>
    public static WorkflowGraph CurrentGraph(decimal directorLimit)
    {
        var g = new Builder();
        g.Add(new WorkflowNode { Key = "start", Kind = WorkflowNodeKinds.Start, Name = "Заявка создана" }, 0, 0);
        g.Add(StockCheck(), 0, 1);
        g.Add(Approval("head", "Руководитель отдела", Head), 0, 2);
        g.Add(InStock(), 0, 3);
        g.Add(Approval("finance", "Финансист", Finance), 0, 4);
        g.Add(new WorkflowNode
        {
            Key = "limit",
            Kind = WorkflowNodeKinds.Condition,
            Name = "Сумма больше лимита директора?",
            Condition = WorkflowCondition.Compare("request.amount", "gt", directorLimit),
        }, 0, 5);
        g.Add(Approval("director", "Директор", Director), 1, 6);
        g.Add(Task("purchase", "Закупка", "Снабжение закупает по согласованной заявке.", Supply), 0, 7);
        g.Add(Task("issue", "Выдача со склада", "Выдать зарезервированное по заявке.", Keeper), -1, 4);
        g.Add(new WorkflowNode { Key = "end", Kind = WorkflowNodeKinds.End, Name = "Закупка завершена" }, 0, 8);
        g.Add(Task("rework", "Доработка заявки", "Автор исправляет заявку и отправляет снова.", Initiator), -1, 2);
        g.Add(new WorkflowNode { Key = "cancel", Kind = WorkflowNodeKinds.Cancel, Name = "Отклонена" }, 2, 4);
        g.Link("start", "stock");
        g.Link("stock", "head");
        g.Link("head", "in_stock", WorkflowEdgeKinds.Approved);
        g.Link("head", "cancel", WorkflowEdgeKinds.Rejected);
        g.Link("head", "rework", WorkflowEdgeKinds.Returned);
        g.Link("in_stock", "issue", WorkflowEdgeKinds.Yes);
        g.Link("in_stock", "finance", WorkflowEdgeKinds.No);
        g.Link("finance", "limit", WorkflowEdgeKinds.Approved);
        g.Link("finance", "cancel", WorkflowEdgeKinds.Rejected);
        g.Link("finance", "rework", WorkflowEdgeKinds.Returned);
        g.Link("limit", "director", WorkflowEdgeKinds.Yes);
        g.Link("limit", "purchase", WorkflowEdgeKinds.No);
        g.Link("director", "purchase", WorkflowEdgeKinds.Approved);
        g.Link("director", "cancel", WorkflowEdgeKinds.Rejected);
        g.Link("director", "rework", WorkflowEdgeKinds.Returned);
        g.Link("rework", "head");
        g.Link("purchase", "end");
        g.Link("issue", "end");
        return g.Build();
    }

    /// <summary>
    /// Оборудование: условия сделки → согласование директора → (для клиента — график платежей клиента) → заказ поставщику → платежи
    /// поставщику по условиям сделки → отгрузка поставщиком → приёмка → завершение.
    /// </summary>
    public static WorkflowGraph EquipmentGraph()
    {
        var g = new Builder();
        g.Add(new WorkflowNode { Key = "start", Kind = WorkflowNodeKinds.Start, Name = "Заявка создана" }, 0, 0);
        g.Add(Task("terms", "Условия сделки", "Индивидуальные условия оплаты поставщику и клиенту, КП и договор.", Supply) with
        {
            Documents = [new("offer", Required: false), new("contract", Required: false)],
        }, 0, 1);
        g.Add(Approval("approve", "Согласование директора"), 0, 2);
        g.Add(new WorkflowNode
        {
            Key = "has_client",
            Kind = WorkflowNodeKinds.Condition,
            Name = "Закупка для клиента?",
            Condition = WorkflowCondition.Compare("request.has_client", "is_true"),
        }, 0, 3);
        g.Add(Payment("client_pay", "График платежей клиента", "client", "none"), 1, 4);
        g.Add(Task("order", "Заказ поставщику", "Оформить заказ поставщику по согласованным условиям.", Supply) with
        {
            Documents = [new("supplier_order", Required: false)],
        }, 0, 5);
        g.Add(Payment("supplier_pay", "Платежи поставщику по условиям сделки", "supplier", "none"), 0, 6);
        g.Add(Wait("shipped", "Отгрузка поставщиком", "order.shipped"), 0, 7);
        g.Add(Wait("received", "Приёмка на склад", "receipt.posted"), 0, 8);
        g.Add(new WorkflowNode { Key = "end", Kind = WorkflowNodeKinds.End, Name = "Закупка завершена" }, 0, 9);
        g.Add(new WorkflowNode { Key = "cancel", Kind = WorkflowNodeKinds.Cancel, Name = "Отклонена" }, 1, 2);
        g.Link("start", "terms");
        g.Link("terms", "approve");
        g.Link("approve", "has_client", WorkflowEdgeKinds.Approved);
        g.Link("approve", "cancel", WorkflowEdgeKinds.Rejected);
        g.Link("approve", "terms", WorkflowEdgeKinds.Returned);
        g.Link("has_client", "client_pay", WorkflowEdgeKinds.Yes);
        g.Link("has_client", "order", WorkflowEdgeKinds.No);
        g.Link("client_pay", "order");
        g.Link("order", "supplier_pay");
        g.Link("supplier_pay", "shipped");
        g.Link("shipped", "received");
        g.Link("received", "end");
        return g.Build();
    }

    /// <summary>
    /// Запчасти: проверка склада и резерв. Всё есть — выдача. Нет — запрос и КП поставщика → гарантия или закупка не для клиента — без
    /// предоплаты, иначе ждать предоплату клиента → согласование → заказ → 100 % предоплата поставщику → отгрузка → приёмка → выдача.
    /// </summary>
    public static WorkflowGraph PartsGraph()
    {
        var g = new Builder();
        g.Add(new WorkflowNode { Key = "start", Kind = WorkflowNodeKinds.Start, Name = "Заявка создана" }, 0, 0);
        g.Add(StockCheck(), 0, 1);
        g.Add(InStock(), 0, 2);
        g.Add(Task("offer", "Запрос и КП поставщика", "Запросить КП на то, чего нет на складе.", Supply) with
        {
            Documents = [new("offer")],
            OnEnter = [new("request_supplier")],
        }, 1, 3);
        g.Add(new WorkflowNode
        {
            Key = "no_prepay",
            Kind = WorkflowNodeKinds.Condition,
            Name = "Без предоплаты клиента?",
            Description = "Гарантийный случай или закупка не для клиента.",
            Condition = WorkflowCondition.AnyOf(
                WorkflowCondition.Compare("request.warranty", "is_true"),
                WorkflowCondition.Compare("request.has_client", "is_false")),
        }, 1, 4);
        g.Add(Payment("client_prepay", "Предоплата клиента", "client", "all"), 2, 5);
        g.Add(Approval("approve", "Согласование директора"), 1, 6);
        g.Add(Task("order", "Заказ поставщику", "Оформить заказ поставщику на недостающее.", Supply) with
        {
            Documents = [new("supplier_order", Required: false)],
        }, 1, 7);
        g.Add(Payment("supplier_prepay", "Предоплата поставщику 100 %", "supplier", "all"), 1, 8);
        g.Add(Wait("shipped", "Отгрузка поставщиком", "order.shipped"), 1, 9);
        g.Add(Wait("received", "Приёмка на склад", "receipt.posted"), 1, 10);
        g.Add(Task("issue", "Выдача со склада", "Выдать товар по заявке (клиенту — с документом выдачи).", Keeper) with
        {
            Documents = [new("client_issue", Required: false)],
        }, 0, 11);
        g.Add(new WorkflowNode { Key = "end", Kind = WorkflowNodeKinds.End, Name = "Закупка завершена" }, 0, 12);
        g.Add(Release(), 2, 7);
        g.Add(new WorkflowNode { Key = "cancel", Kind = WorkflowNodeKinds.Cancel, Name = "Отклонена" }, 2, 8);
        g.Link("start", "stock");
        g.Link("stock", "in_stock");
        g.Link("in_stock", "issue", WorkflowEdgeKinds.Yes);
        g.Link("in_stock", "offer", WorkflowEdgeKinds.No);
        g.Link("offer", "no_prepay");
        g.Link("no_prepay", "approve", WorkflowEdgeKinds.Yes);
        g.Link("no_prepay", "client_prepay", WorkflowEdgeKinds.No);
        g.Link("client_prepay", "approve");
        g.Link("approve", "order", WorkflowEdgeKinds.Approved);
        g.Link("approve", "release", WorkflowEdgeKinds.Rejected);
        g.Link("approve", "offer", WorkflowEdgeKinds.Returned);
        g.Link("order", "supplier_prepay");
        g.Link("supplier_prepay", "shipped");
        g.Link("shipped", "received");
        g.Link("received", "issue");
        g.Link("issue", "end");
        g.Link("release", "cancel");
        return g.Build();
    }

    /// <summary>
    /// Клипсы: проверка склада и резерв. Всё есть — отгрузка со склада (клиенту без предоплаты, по отсрочке). Нет — согласование директора →
    /// заказ поставщику на недостающее → отгрузка поставщиком → график оплаты поставщику 50 % / 50 % → приёмка → отгрузка со склада. Заказ
    /// оформляется после согласования: заказ поставщику по заявке — только по утверждённой.
    /// </summary>
    public static WorkflowGraph ClipsGraph()
    {
        var g = new Builder();
        g.Add(new WorkflowNode { Key = "start", Kind = WorkflowNodeKinds.Start, Name = "Заявка создана" }, 0, 0);
        g.Add(StockCheck(), 0, 1);
        g.Add(InStock(), 0, 2);
        g.Add(Approval("approve", "Согласование директора"), 1, 3);
        g.Add(Task("order", "Заказ поставщику", "Оформить заказ поставщику на недостающее.", Supply) with
        {
            Documents = [new("supplier_order", Required: false)],
        }, 1, 4);
        g.Add(Wait("shipped", "Отгрузка поставщиком", "order.shipped"), 1, 5);
        g.Add(Payment("supplier_pay", "График оплаты поставщику", "supplier", "none"), 1, 6);
        g.Add(Wait("received", "Приёмка на склад", "receipt.posted"), 1, 7);
        g.Add(Task("issue", "Отгрузка со склада", "Клиенту — без предоплаты, по отсрочке клиента.", Keeper) with
        {
            Documents = [new("client_issue", Required: false)],
        }, 0, 8);
        g.Add(new WorkflowNode { Key = "end", Kind = WorkflowNodeKinds.End, Name = "Закупка завершена" }, 0, 9);
        g.Add(Release(), 2, 4);
        g.Add(new WorkflowNode { Key = "cancel", Kind = WorkflowNodeKinds.Cancel, Name = "Отклонена" }, 2, 5);
        g.Link("start", "stock");
        g.Link("stock", "in_stock");
        g.Link("in_stock", "issue", WorkflowEdgeKinds.Yes);
        g.Link("in_stock", "approve", WorkflowEdgeKinds.No);
        g.Link("approve", "order", WorkflowEdgeKinds.Approved);
        g.Link("approve", "release", WorkflowEdgeKinds.Rejected);
        g.Link("order", "shipped");
        g.Link("shipped", "supplier_pay");
        g.Link("supplier_pay", "received");
        g.Link("received", "issue");
        g.Link("issue", "end");
        g.Link("release", "cancel");
        return g.Build();
    }

    /// <summary>Новый процесс: заявка → согласование по правилам → закупка → завершение (отказ — отмена).</summary>
    public static WorkflowGraph StarterGraph()
    {
        var g = new Builder();
        g.Add(new WorkflowNode { Key = "start", Kind = WorkflowNodeKinds.Start, Name = "Заявка создана" }, 0, 0);
        g.Add(Approval("approve", "Согласование"), 0, 1);
        g.Add(Task("purchase", "Закупка", "Снабжение закупает по согласованной заявке.", Supply), 0, 2);
        g.Add(new WorkflowNode { Key = "end", Kind = WorkflowNodeKinds.End, Name = "Закупка завершена" }, 0, 3);
        g.Add(new WorkflowNode { Key = "cancel", Kind = WorkflowNodeKinds.Cancel, Name = "Отклонена" }, 1, 2);
        g.Link("start", "approve");
        g.Link("approve", "purchase", WorkflowEdgeKinds.Approved);
        g.Link("approve", "cancel", WorkflowEdgeKinds.Rejected);
        g.Link("purchase", "end");
        return g.Build();
    }

    private static WorkflowNode StockCheck() => new()
    {
        Key = "stock",
        Kind = WorkflowNodeKinds.Action,
        Name = "Проверка склада и резерв",
        Description = "Проверить остатки по позициям и зарезервировать имеющееся.",
        Actions = [new("check_stock"), new("reserve_stock")],
    };

    private static WorkflowNode InStock() => new()
    {
        Key = "in_stock",
        Kind = WorkflowNodeKinds.Condition,
        Name = "Всё есть на складе?",
        Condition = WorkflowCondition.Compare("stock.available", "is_true"),
    };

    private static WorkflowNode Release() => new()
    {
        Key = "release",
        Kind = WorkflowNodeKinds.Action,
        Name = "Снять резерв",
        Actions = [new("release_reserve")],
    };

    private static WorkflowNode Task(string key, string name, string description, WorkflowAssignee who) => new()
    {
        Key = key,
        Kind = WorkflowNodeKinds.Task,
        Name = name,
        Description = description,
        Assignees = [who],
        DueDays = 3,
        Confirm = true,
    };

    /// <summary>Согласование: без уровней — по правилам согласования, с уровнями — эти уровни по очереди.</summary>
    private static WorkflowNode Approval(string key, string name, params WorkflowAssignee[] levels) => new()
    {
        Key = key,
        Kind = WorkflowNodeKinds.Approval,
        Name = name,
        DueDays = 2,
        Approval = levels.Length == 0 ? new WorkflowApproval() : new WorkflowApproval("levels", [.. levels.Select(a => new WorkflowApprovalLevel([a]))]),
    };

    private static WorkflowNode Payment(string key, string name, string party, string awaitMode) => new()
    {
        Key = key,
        Kind = WorkflowNodeKinds.Payment,
        Name = name,
        Payment = new WorkflowPayment(party, awaitMode),
    };

    private static WorkflowNode Wait(string key, string name, string @event) => new()
    {
        Key = key,
        Kind = WorkflowNodeKinds.Wait,
        Name = name,
        Wait = new WorkflowWait(Event: @event),
    };

    /// <summary>Сборка схемы: узлы по сетке (колонка, строка), связи с ключами по порядку.</summary>
    private sealed class Builder
    {
        private readonly List<WorkflowNode> _nodes = [];
        private readonly List<WorkflowEdge> _edges = [];

        // Шаг сетки под карточку этапа в конструкторе (220 × ~110) и подписи выходов между этапами.
        public void Add(WorkflowNode node, int column, int row) => _nodes.Add(node with { X = column * 300, Y = row * 160 });

        public void Link(string from, string to, string kind = WorkflowEdgeKinds.Next) => _edges.Add(new WorkflowEdge($"e{_edges.Count + 1}", from, to, kind));

        public WorkflowGraph Build() => new(_nodes, _edges);
    }
}

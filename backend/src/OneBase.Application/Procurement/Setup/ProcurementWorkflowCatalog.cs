using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement.Setup;

/// <summary>
/// Каталог закупок для движка процессов (предмет procurement.request): поля для условий и динамических исполнителей, события для ожиданий,
/// правил и уведомлений, действия, слоты (места из настроек снабжения). Значения полей и выполнение действий — на этапах движка.
/// </summary>
public static class ProcurementWorkflowCatalog
{
    public const string Module = "procurement";
    public const string Subject = "procurement.request";

    private static readonly IReadOnlyList<WorkflowOption> Kinds =
    [
        new(nameof(ProcurementRequestKind.Regular), "Обычная закупка"),
        new(nameof(ProcurementRequestKind.Equipment), "Оборудование"),
        new(nameof(ProcurementRequestKind.Components), "Комплектующие"),
        new(nameof(ProcurementRequestKind.Parts), "Запчасти"),
        new(nameof(ProcurementRequestKind.Raw), "Закупка сырья"),
        new(nameof(ProcurementRequestKind.Service), "Запчасти по сервисной заявке"),
    ];

    private static readonly IReadOnlyList<WorkflowOption> Priorities =
    [
        new(nameof(ProcurementPriority.Low), "Низкий"),
        new(nameof(ProcurementPriority.Normal), "Обычный"),
        new(nameof(ProcurementPriority.High), "Высокий"),
        new(nameof(ProcurementPriority.Urgent), "Срочный"),
    ];

    public static readonly IReadOnlyList<WorkflowField> Fields =
    [
        new("request.amount", "Сумма закупки", WorkflowFieldTypes.Money),
        new("request.type", "Тип закупки", WorkflowFieldTypes.Ref, Ref: "type"),
        new("request.kind", "Вид заявки", WorkflowFieldTypes.Enum, Kinds),
        new("request.warranty", "Гарантийный случай", WorkflowFieldTypes.Bool),
        new("request.priority", "Приоритет", WorkflowFieldTypes.Enum, Priorities),
        new("request.department", "Отдел заявки", WorkflowFieldTypes.Ref, Ref: "department"),
        new("request.has_client", "Закупка для клиента", WorkflowFieldTypes.Bool),
        new("request.client", "Клиент", WorkflowFieldTypes.Ref, Ref: "client"),
        new("request.supplier", "Поставщик", WorkflowFieldTypes.Ref, Ref: "supplier"),
        new("request.desired_date", "Желаемая дата", WorkflowFieldTypes.Date),
        new("request.initiator", "Автор заявки", WorkflowFieldTypes.User),
        new("stock.available", "Всё есть на складе", WorkflowFieldTypes.Bool),
        new("stock.partial", "На складе есть часть", WorkflowFieldTypes.Bool),
        new("client.prepayment_required", "Клиенту нужна предоплата", WorkflowFieldTypes.Bool),
        new("client.prepayment_percent", "Предоплата клиента, %", WorkflowFieldTypes.Number),
        new("client.overdue_debt", "Просроченный долг клиента", WorkflowFieldTypes.Money),
        new("client.manager", "Менеджер клиента", WorkflowFieldTypes.User),
        new("supplier.manager", "Менеджер поставщика", WorkflowFieldTypes.User),
        new("order.responsible", "Ответственный за заказ", WorkflowFieldTypes.User),
        new("order.shipped", "Поставщик отгрузил", WorkflowFieldTypes.Bool),
        new("order.received", "Товар принят на склад", WorkflowFieldTypes.Bool),
        new("payment.supplier_paid", "Поставщику оплачено полностью", WorkflowFieldTypes.Bool),
        new("payment.client_paid", "Клиент оплатил", WorkflowFieldTypes.Bool),
        new("payment.overdue", "Есть просроченные платежи", WorkflowFieldTypes.Bool),
    ];

    public static readonly IReadOnlyList<WorkflowCatalogItem> Events =
    [
        new("request.created", "Новая заявка"),
        new("step.assigned", "Назначен ответственный"),
        new("approval.waiting", "Ожидает согласования"),
        new("approval.approved", "Согласовано"),
        new("approval.rejected", "Отказ в согласовании"),
        new("approval.returned", "Возврат на доработку"),
        new("step.overdue", "Задержка этапа"),
        new("stock.checked", "Склад проверен"),
        new("payment.required", "Нужна оплата"),
        new("payment.due_soon", "Приближается срок платежа"),
        new("payment.overdue", "Просрочка оплаты"),
        new("payment.paid", "Платёж оплачен"),
        new("order.created", "Заказ поставщику создан"),
        new("order.shipped", "Поставщик отгрузил"),
        new("receipt.posted", "Поступление товара"),
        new("receipt.discrepancy", "Проблема при приёмке"),
        new("process.completed", "Закупка завершена"),
        new("process.cancelled", "Закупка отменена"),
    ];

    private static readonly WorkflowParam Assignees = new("assignees", "Кому", "assignees", true);

    public static readonly IReadOnlyList<WorkflowActionSpec> Actions =
    [
        new("check_stock", "Проверить остатки", "Проверить склад по позициям заявки: что есть, чего нет.", []),
        new("reserve_stock", "Зарезервировать товар", "Зарезервировать имеющееся на складе под заявку.", []),
        new("release_reserve", "Снять резерв", "Освободить резерв заявки.", []),
        new("create_task", "Создать задачу", "Задача сотрудникам с названием и сроком.",
            [new("title", "Название", "text", true), Assignees, new("dueDays", "Срок, дней", "int")]),
        new("request_supplier", "Запрос поставщику", "Задача снабжению: запросить КП у поставщиков на то, чего нет на складе.",
            [new("assignees", "Кому", "assignees")]),
        new("create_payment_schedule", "Создать график платежей", "Строки платёжного календаря по условиям оплаты.",
            [new("party", "Чей график", "party", true)]),
        new("skip_client_prepayment", "Пропустить предоплату клиента", "Предоплата клиента по этой заявке не требуется.", []),
        new("allow_order", "Разрешить заказ поставщику", "Снабжение может оформлять заказ поставщику.", []),
        new("assign", "Назначить ответственного", "Назначить ответственных по заявке.", [Assignees]),
        new("notify", "Уведомить", "Уведомление в OneBase и на устройство.",
            [new("recipients", "Кому", "assignees", true), new("title", "Заголовок", "text", true), new("body", "Текст", "text")]),
        new("escalate", "Уведомить руководителя", "Уведомить исполнителей этапа и руководителя их отдела.", []),
    ];

    public static readonly IReadOnlyList<WorkflowCatalogItem> Slots =
    [
        new("director", "Директор", "Директор из настроек снабжения, а пока не выбран — сотрудники с ролью «Директор»."),
        new("finance", "Финансист", "Финансист из настроек снабжения, а пока не выбран — сотрудник с ролью «Финансы»."),
        new("supply_head", "Руководитель снабжения", "Из настроек снабжения, а пока не выбран — руководители отдела «Снабжение»."),
    ];

    public static readonly WorkflowCatalog Catalog = new(Module, Fields, Events, Actions, Slots);
}

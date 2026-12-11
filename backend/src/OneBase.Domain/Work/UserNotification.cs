using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Work;

public enum UserNotificationKind
{
    /// <summary>Поставлена задача отдела.</summary>
    TaskAssigned,

    /// <summary>Задачу отдела изменили (срок, исполнитель) или вернули.</summary>
    TaskChanged,

    /// <summary>Исполнитель выполнил или отменил задачу отдела — автору.</summary>
    TaskDone,

    /// <summary>Агент или супервайзер выполнил полевую задачу, поставленную из OneBase, — автору.</summary>
    FieldTaskDone,

    /// <summary>Исполнитель отложил полевую задачу, поставленную из OneBase, — автору.</summary>
    FieldTaskPostponed,

    /// <summary>Начался месяц, а плана на него (РОП, «Завод», первички) нет, хотя в прошлом месяце был, — тем, кто загружает планы.</summary>
    MonthPlanMissing,

    /// <summary>Обмен с Linko не работает (данные устарели) или восстановился — тем, кто управляет интеграциями.</summary>
    DataSyncProblem,

    /// <summary>Траты на AI дошли до порога предупреждения или исчерпали дневной / месячный бюджет — тем, кто управляет AI.</summary>
    AiBudget,

    /// <summary>Исполнитель отправил задачу на проверку — постановщику.</summary>
    TaskReview,

    /// <summary>Задачу вернули на доработку — исполнителю.</summary>
    TaskReturned,

    /// <summary>Результат принят, задача выполнена — исполнителю.</summary>
    TaskAccepted,

    /// <summary>Перенесён срок задачи — исполнителю.</summary>
    TaskDeadlineChanged,

    /// <summary>Срок задачи — завтра (одно напоминание на срок) — исполнителю.</summary>
    TaskDueSoon,

    /// <summary>Задача просрочена (одно уведомление на срок) — исполнителю и постановщику.</summary>
    TaskOverdue,

    /// <summary>Новый комментарий к задаче — исполнителю и постановщику, кроме автора комментария.</summary>
    TaskComment,

    /// <summary>AI-диспетчер предложил задачи — руководителям отделов (ждут подтверждения).</summary>
    TaskSuggestion,

    /// <summary>Пользователя упомянули через @ в комментарии к задаче, которую он видит.</summary>
    TaskMention,

    /// <summary>Пользователя добавили в событие календаря (встречу, срок отчёта, событие) или событие перенесли.</summary>
    CalendarInvite,

    /// <summary>Заявка на закупку ждёт действия: отправлена (руководителю отдела и снабжению), передана на согласование (директору).</summary>
    ProcurementRequest,

    /// <summary>Статус своей заявки на закупку изменили: передана директору, возвращена на доработку, отменена — инициатору.</summary>
    ProcurementStatus,

    /// <summary>Новая заявка на сотрудника — тем, кто ведёт подбор (HR).</summary>
    HiringRequest,

    /// <summary>По своей заявке на сотрудника приняли решение: одобрена (открыта вакансия) или отклонена — автору.</summary>
    HiringRequestStatus,

    /// <summary>Подбор ждёт человека: исключение (кандидат просит человека, ошибка HH или Telegram, конфликт расписания…) или собеседование подтверждено.</summary>
    RecruitmentAlert,

    /// <summary>ИИ-агент отдела ждёт сотрудника: черновик ответа на проверку, ответ остановлен ограничением, собеседник просит человека.</summary>
    AgentAlert,
}

/// <summary>
/// Уведомление пользователя OneBase (колокольчик в шапке и push на телефон).
/// </summary>
public class UserNotification : Entity
{
    public Guid RecipientId { get; set; }
    public User? Recipient { get; set; }

    public UserNotificationKind Kind { get; set; }
    public required string Title { get; set; }
    public string? Body { get; set; }

    /// <summary>Путь внутри OneBase, куда ведёт уведомление (например, /tasks/sales).</summary>
    public string? Link { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}

namespace OneBase.Domain.Hr;

/// <summary>Вид узла оргструктуры: директор, руководитель направления, PM, регион, роль (должность), группа ролей.</summary>
public static class HrOrgKinds
{
    public const string Director = "director";
    public const string Head = "head";
    public const string Pm = "pm";
    public const string Region = "region";
    public const string Role = "role";
    public const string Group = "group";

    public static readonly IReadOnlyList<string> All = [Director, Head, Pm, Region, Role, Group];
}

/// <summary>Цвет роли на схеме: управление (accent), поддержка (success), сети и операции (warning), экспорт (violet).</summary>
public static class HrOrgTones
{
    public const string Accent = "accent";
    public const string Success = "success";
    public const string Warning = "warning";
    public const string Violet = "violet";

    public static readonly IReadOnlyList<string> All = [Accent, Success, Warning, Violet];
}

/// <summary>
/// Узел оргструктуры HR — штатное расписание OneBase (в Verifix полевых ТП и СВР нет, поэтому расписание ведёт HR здесь).
/// Positions / Filled / Vacancies — только СВОИ ставки узла (ставка самого руководителя или ставки региона), без подчинённых: итоги узла
/// считает сервер как свои + сумма детей, поэтому суммы всегда сходятся. Vacancies — открытые вакансии из HR как есть (не «ставок − занято»).
/// PersonName — кто занимает: у региона это СВР (нет — «СВР вакансия · общий»), у остальных — сотрудник (нет — «ФИО не указано»).
/// </summary>
public class HrOrgNode
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Руководитель (родительский узел); null — управляющая команда.</summary>
    public Guid? ParentId { get; set; }

    /// <summary><see cref="HrOrgKinds"/>.</summary>
    public required string Kind { get; set; }

    /// <summary>Роль или название: «Коммерческий директор», «PM 1», «Ташкент город», «КАМ — сети».</summary>
    public required string Title { get; set; }

    /// <summary>Короткая метка на карточке: «PM1».</summary>
    public string? Tag { get; set; }

    public string? PersonName { get; set; }

    /// <summary>Территория или обязанности одной строкой: «Ташкент · Ташобласть · Сырдарья», «Скрипт, оплаты, сверка».</summary>
    public string? Meta { get; set; }

    /// <summary><see cref="HrOrgTones"/>; null — по виду узла.</summary>
    public string? Tone { get; set; }

    public int Positions { get; set; }
    public int Filled { get; set; }
    public int Vacancies { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Отдел OneBase, которым руководит директор (для директоров управляющей команды).</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>Сотрудник HR (Verifix), если человек назначен из списка сотрудников.</summary>
    public Guid? EmployeeId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
}

/// <summary>Решение по агенту на замену: оставить (с причиной) или поставить задачу СВР / PM. Подбор на замену — заявка на сотрудника (HiringRequest, вид «замена»).</summary>
public static class HrReplacementActions
{
    public const string Kept = "kept";
    public const string Task = "task";

    public static readonly IReadOnlyList<string> All = [Kept, Task];
}

/// <summary>
/// Решение по ТП, которого «Оргструктура» предлагает заменить (3 закрытых месяца подряд выполнение плана ниже 30%). Year / Month — последний
/// закрытый месяц проверки, на которой принято решение: «оставить» действует до следующего закрытого месяца, потом агент снова в списке,
/// если всё ещё не выполняет план. Задача — ссылка (удалили задачу — ссылка снимается, запись остаётся).
/// </summary>
public class HrReplacementDecision
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>ТП — сотрудник Linko.</summary>
    public long LinkoUserId { get; set; }

    /// <summary>ФИО на момент решения (Linko может переименовать).</summary>
    public required string AgentName { get; set; }

    /// <summary><see cref="HrReplacementActions"/>.</summary>
    public required string Action { get; set; }

    public string? Reason { get; set; }
    public Guid? TaskId { get; set; }

    public int Year { get; set; }
    public int Month { get; set; }
    public Guid CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

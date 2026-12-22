using System.Globalization;
using System.Text.RegularExpressions;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement.Setup;

/// <summary>
/// Проверки настроек закупок (чистые функции, проверяются тестами): возвращают текст ошибки для пользователя или null. Ссылки на записи
/// базы (тип, шаблон оплаты, отдел, поставщик) проверяет сервис.
/// </summary>
public static partial class ProcurementSetupRules
{
    public const int NameMax = 200;
    public const int TextMax = 2000;
    public const int MaxParts = 12;
    public const int MaxLevels = 10;

    [GeneratedRegex("^[a-z0-9_-]{2,40}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyPattern();

    /// <summary>Обязательные поля новой заявки, которые может требовать тип.</summary>
    public static readonly IReadOnlyList<SetupOption> RequiredFields =
    [
        new("client", "Клиент"),
        new("equipment", "Оборудование клиента"),
        new("desired_date", "Желаемая дата"),
        new("reason", "Обоснование"),
        new("supplier", "Поставщик"),
        new("estimated_price", "Ориентировочная цена позиций"),
        new("attachment", "Файл или фото"),
    ];

    /// <summary>Базовые виды типа: от них зависит, как заявка ведёт себя в старых отчётах. «Сырьё» и «Сервис» — особые, их тип не выбирает.</summary>
    public static readonly IReadOnlyList<SetupOption> BaseKinds =
    [
        new(nameof(ProcurementRequestKind.Regular), "Обычная закупка"),
        new(nameof(ProcurementRequestKind.Equipment), "Оборудование"),
        new(nameof(ProcurementRequestKind.Components), "Комплектующие"),
        new(nameof(ProcurementRequestKind.Parts), "Запчасти"),
    ];

    public static readonly IReadOnlyList<SetupOption> PaymentBases =
    [
        new(nameof(ProcurementPaymentBase.OrderDate), "Дата заказа"),
        new(nameof(ProcurementPaymentBase.Approval), "Согласование"),
        new(nameof(ProcurementPaymentBase.SupplierShipment), "Отгрузка поставщиком"),
        new(nameof(ProcurementPaymentBase.Receipt), "Поступление на склад"),
        new(nameof(ProcurementPaymentBase.ClientShipment), "Отгрузка клиенту"),
        new(nameof(ProcurementPaymentBase.InvoiceDate), "Дата счёта"),
        new(nameof(ProcurementPaymentBase.Manual), "Дата вручную"),
    ];

    /// <summary>События, для которых в уведомлении есть сдвиг в днях.</summary>
    public static readonly IReadOnlySet<string> OffsetEvents = new HashSet<string> { "payment.due_soon", "payment.overdue", "step.overdue" };

    public static bool ValidCode(string? code) => code is not null && CodePattern().IsMatch(code);

    public static string? Name(string? name, string what) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length is < 2 or > NameMax ? $"{what} — от 2 до {NameMax} символов." : null;

    public static string? TypeError(ProcurementTypeInput input)
    {
        if (!ValidCode(input.Code))
        {
            return "Код типа — латиница в нижнем регистре, цифры, «_» и «-», от 2 до 40 символов.";
        }

        if (Name(input.Name, "Название типа") is { } name)
        {
            return name;
        }

        if ((input.Description?.Length ?? 0) > TextMax)
        {
            return $"Описание — до {TextMax} символов.";
        }

        if (BaseKinds.All(k => k.Value != input.BaseKind))
        {
            return "Выберите базовый вид: обычная закупка, оборудование, комплектующие или запчасти.";
        }

        if (input.SortOrder is < 0 or > 10000)
        {
            return "Порядок — от 0 до 10000.";
        }

        var fields = input.RequiredFields ?? [];
        if (fields.Distinct().Count() != fields.Count || fields.Any(f => RequiredFields.All(o => o.Value != f)))
        {
            return "Обязательные поля — из списка, без повторов.";
        }

        if (input.WarrantyClientTermId is not null && !input.WarrantyAllowed)
        {
            return "Условия для гарантии выбираются, только если тип допускает гарантийные заявки.";
        }

        return null;
    }

    public static string? TermError(ProcurementTermInput input)
    {
        if (Name(input.Name, "Название условий") is { } name)
        {
            return name;
        }

        if (!Enum.TryParse<ProcurementTermParty>(input.Party, out var party) || !Enum.IsDefined(party))
        {
            return "Выберите, чьи это условия: поставщика или клиента.";
        }

        if (!Enum.TryParse<ProcurementDayKind>(input.DayKind, out var days) || !Enum.IsDefined(days))
        {
            return "Выберите дни: календарные или рабочие.";
        }

        if (input.Currency is not null && !CurrencyPattern().IsMatch(input.Currency))
        {
            return "Валюта — трёхбуквенный код (UZS, USD, EUR …) или пусто.";
        }

        if ((input.Note?.Length ?? 0) > TextMax)
        {
            return $"Примечание — до {TextMax} символов.";
        }

        var parts = input.Parts ?? [];
        if (parts.Count > MaxParts)
        {
            return $"Не больше {MaxParts} частей оплаты.";
        }

        if (parts.Count == 0)
        {
            return input.Individual ? null : "Добавьте хотя бы одну часть оплаты — или отметьте условия как индивидуальные (части задаются в сделке).";
        }

        foreach (var p in parts)
        {
            if ((p.Percent is null) == (p.Amount is null))
            {
                return "В каждой части — процент или сумма (что-то одно).";
            }

            if (p.Percent is { } percent && (percent <= 0 || percent > 100 || decimal.Round(percent, 2) != percent))
            {
                return "Процент части — больше 0 и не больше 100, до двух знаков после запятой.";
            }

            if (p.Amount is { } amount && (amount <= 0 || decimal.Round(amount, 2) != amount))
            {
                return "Сумма части — больше 0, до двух знаков после запятой.";
            }

            if (p.Amount is not null && !input.Individual)
            {
                return "Сумма вместо процента — только в индивидуальных условиях: в шаблоне части задаются процентами.";
            }

            if (!Enum.TryParse<ProcurementPaymentBase>(p.Base, out var b) || !Enum.IsDefined(b))
            {
                return "Выберите, от какого события считать срок части.";
            }

            if (b == ProcurementPaymentBase.SupplierShipment && party == ProcurementTermParty.Client)
            {
                return "Для клиента срок не считается от отгрузки поставщиком — выберите отгрузку клиенту или другое событие.";
            }

            if (b == ProcurementPaymentBase.ClientShipment && party == ProcurementTermParty.Supplier)
            {
                return "Для поставщика срок не считается от отгрузки клиенту — выберите отгрузку поставщиком или другое событие.";
            }

            if (p.OffsetDays is < -365 or > 365)
            {
                return "Сдвиг части — от −365 до 365 дней.";
            }

            if ((p.Note?.Length ?? 0) > 500)
            {
                return "Примечание части — до 500 символов.";
            }
        }

        if (parts.All(p => p.Percent is not null) && parts.Sum(p => p.Percent!.Value) != 100m)
        {
            return $"Сумма процентов — {parts.Sum(p => p.Percent!.Value).ToString("0.##", CultureInfo.InvariantCulture)} %, а должна быть 100 %.";
        }

        if (parts.Any(p => p.Amount is not null) && parts.Where(p => p.Percent is not null).Sum(p => p.Percent!.Value) > 100m)
        {
            return "Проценты частей в сумме больше 100 %.";
        }

        return null;
    }

    /// <summary>Коротко для списка: «50 % через 20 дн. после отгрузки поставщиком; 50 % через 30 дн. …».</summary>
    public static string TermSummary(ProcurementTermInput term)
    {
        if (term.Parts is not { Count: > 0 } parts)
        {
            return term.Individual ? "Индивидуально в каждой сделке" : "—";
        }

        var unit = term.DayKind == nameof(ProcurementDayKind.Business) ? "раб. дн." : "дн.";
        return string.Join("; ", parts.Select(p =>
        {
            var value = p.Percent is { } percent
                ? percent.ToString("0.##", CultureInfo.InvariantCulture) + " %"
                : p.Amount!.Value.ToString("#,0.##", CultureInfo.InvariantCulture).Replace(',', ' ') + (term.Currency is null ? "" : " " + term.Currency);
            var basis = PaymentBases.FirstOrDefault(b => b.Value == p.Base)?.Title.ToLowerInvariant() ?? p.Base;
            var when = p.OffsetDays switch
            {
                0 => $"при событии «{basis}»",
                > 0 => $"через {p.OffsetDays} {unit} после события «{basis}»",
                _ => $"за {-p.OffsetDays} {unit} до события «{basis}»",
            };
            return $"{value} {when}";
        }));
    }

    public static string? ApprovalRuleError(ProcurementApprovalRuleInput input, WorkflowCheckContext ctx)
    {
        if (Name(input.Name, "Название правила") is { } name)
        {
            return name;
        }

        if (input.Priority is < 0 or > 10000)
        {
            return "Приоритет — от 0 до 10000 (меньше — проверяется раньше).";
        }

        if (input.MinAmount is < 0 || input.MaxAmount is < 0 || input.MinAmount > input.MaxAmount)
        {
            return "Сумма «от» и «до» — не меньше нуля, «от» не больше «до».";
        }

        if (input.Levels is not { Count: > 0 } levels || levels.Count > MaxLevels)
        {
            return $"Нужен хотя бы один уровень согласования (не больше {MaxLevels}).";
        }

        var problems = new List<string>();
        for (var i = 0; i < levels.Count; i++)
        {
            var level = i + 1;
            if (levels[i].Mode is not ("any" or "all"))
            {
                problems.Add($"Уровень {level}: «любой из» или «все».");
            }

            WorkflowGraphCheck.CheckAssignees(levels[i].Approvers, ctx, msg => problems.Add($"Уровень {level}: {msg}"), required: true);
        }

        return problems.Count > 0 ? problems[0] : null;
    }

    public static string? ClientTermsError(ProcurementClientTermsInput input)
    {
        if (input.PrepaymentPercent is { } percent && (percent <= 0 || percent > 100))
        {
            return "Процент предоплаты — больше 0 и не больше 100.";
        }

        if (input.PrepaymentPercent is not null && input.RequirePrepayment == false)
        {
            return "Процент предоплаты указывается, только если предоплата нужна.";
        }

        if (input.MinOrderAmount is < 0 || input.DebtLimit is < 0)
        {
            return "Минимальная сумма и предел долга — не меньше нуля.";
        }

        return (input.Note?.Length ?? 0) > 1000 ? "Примечание — до 1000 символов." : null;
    }

    public static string? SupplierTermsError(ProcurementSupplierTermsInput input)
    {
        if (input.Currency is not null && !CurrencyPattern().IsMatch(input.Currency))
        {
            return "Валюта — трёхбуквенный код (UZS, USD, EUR …) или пусто.";
        }

        if (input.MinOrderAmount is < 0)
        {
            return "Минимальная сумма заказа — не меньше нуля.";
        }

        if ((input.DeliveryTerms?.Length ?? 0) > 500)
        {
            return "Условия доставки — до 500 символов.";
        }

        return (input.Agreements?.Length ?? 0) > TextMax ? $"Договорённости — до {TextMax} символов." : null;
    }

    public static string? DocumentTypeError(ProcurementDocumentTypeInput input)
    {
        if (!ValidCode(input.Code))
        {
            return "Код вида документа — латиница в нижнем регистре, цифры, «_» и «-», от 2 до 40 символов.";
        }

        if (Name(input.Name, "Название вида документа") is { } name)
        {
            return name;
        }

        if ((input.Formats?.Length ?? 0) > 200)
        {
            return "Форматы — до 200 символов (например: pdf, jpg, xlsx).";
        }

        return input.SortOrder is < 0 or > 10000 ? "Порядок — от 0 до 10000." : null;
    }

    public static string? RuleError(WorkflowRuleInput input, WorkflowCheckContext ctx)
    {
        if (Name(input.Name, "Название правила") is { } name)
        {
            return name;
        }

        if (ctx.Catalog.Events.All(e => e.Code != input.Trigger))
        {
            return "Выберите событие, при котором срабатывает правило.";
        }

        if (input.SortOrder is < 0 or > 10000)
        {
            return "Порядок — от 0 до 10000.";
        }

        if (input.Condition is not null && WorkflowConditions.Check(input.Condition, ctx.Catalog.Fields) is { Count: > 0 } errors)
        {
            return "Условие: " + errors[0];
        }

        if (input.Actions is not { Count: > 0 })
        {
            return "Выберите хотя бы одно действие.";
        }

        var problems = new List<string>();
        WorkflowGraphCheck.CheckActions(input.Actions, ctx, problems.Add);
        return problems.Count > 0 ? "Действия: " + problems[0] : null;
    }

    public static string? NotificationRuleError(WorkflowNotificationRuleInput input, WorkflowCheckContext ctx)
    {
        if (Name(input.Name, "Название уведомления") is { } name)
        {
            return name;
        }

        if (ctx.Catalog.Events.All(e => e.Code != input.Event))
        {
            return "Выберите событие уведомления.";
        }

        if (input.OffsetDays is not null && !OffsetEvents.Contains(input.Event))
        {
            return "Сдвиг в днях — только для сроков: приближается платёж, просрочка оплаты, задержка этапа.";
        }

        if (input.OffsetDays is < 0 or > 365)
        {
            return "Сдвиг — от 0 до 365 дней.";
        }

        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 200 || (input.Body?.Length ?? 0) > TextMax)
        {
            return $"Заголовок — до 200 символов, текст — до {TextMax}.";
        }

        var problems = new List<string>();
        WorkflowGraphCheck.CheckAssignees(input.Recipients, ctx, problems.Add, required: true);
        return problems.Count > 0 ? "Получатели: " + problems[0] : null;
    }
}

using System.Globalization;
using System.Text.Json;

namespace OneBase.Application.Workflow;

/// <summary>
/// Условие — дерево: группа «все» (All) или «любое» (Any), либо сравнение поля каталога (Field, Op, Value). Никакого кода, SQL или выражений:
/// только поля и операторы каталога (WorkflowConditions). Пример: {"all":[{"field":"request.amount","op":"gt","value":5000000},
/// {"field":"request.warranty","op":"is_false"}]}.
/// </summary>
public sealed record WorkflowCondition
{
    public List<WorkflowCondition>? All { get; init; }
    public List<WorkflowCondition>? Any { get; init; }
    public string? Field { get; init; }
    public string? Op { get; init; }
    public JsonElement? Value { get; init; }

    public static WorkflowCondition Compare(string field, string op, object? value = null) =>
        new() { Field = field, Op = op, Value = value is null ? null : JsonSerializer.SerializeToElement(value, WorkflowGraph.Json) };

    public static WorkflowCondition AllOf(params WorkflowCondition[] items) => new() { All = [.. items] };

    public static WorkflowCondition AnyOf(params WorkflowCondition[] items) => new() { Any = [.. items] };
}

/// <summary>Типы полей каталога.</summary>
public static class WorkflowFieldTypes
{
    public const string Number = "number";
    public const string Money = "money";
    public const string Bool = "bool";
    public const string Enum = "enum";

    /// <summary>Ссылка на справочник (тип закупки, отдел, поставщик, клиент) — значение Guid.</summary>
    public const string Ref = "ref";

    public const string Date = "date";
    public const string Text = "text";

    /// <summary>Сотрудник — значение Guid; такие поля годятся для динамического назначения исполнителя.</summary>
    public const string User = "user";
}

public sealed record WorkflowOption(string Value, string Title);

/// <summary>Поле каталога модуля: код (request.amount), подпись, тип, варианты (для enum), справочник (для ref: type, department, supplier, client).</summary>
public sealed record WorkflowField(string Code, string Title, string Type, IReadOnlyList<WorkflowOption>? Options = null, string? Ref = null);

/// <summary>Операторы условий и их проверка и вычисление (чистые функции).</summary>
public static class WorkflowConditions
{
    public const int MaxDepth = 5;
    public const int MaxItems = 50;

    public sealed record Operator(string Code, string Title, string Value);

    /// <summary>Value: none — без значения, one — одно значение, many — список, days — число дней.</summary>
    public static readonly IReadOnlyList<Operator> Operators =
    [
        new("eq", "равно", "one"),
        new("ne", "не равно", "one"),
        new("gt", "больше", "one"),
        new("gte", "не меньше", "one"),
        new("lt", "меньше", "one"),
        new("lte", "не больше", "one"),
        new("in", "одно из", "many"),
        new("not_in", "ни одно из", "many"),
        new("contains", "содержит", "one"),
        new("is_true", "да", "none"),
        new("is_false", "нет", "none"),
        new("empty", "пусто", "none"),
        new("not_empty", "заполнено", "none"),
        new("before", "раньше даты", "one"),
        new("after", "позже даты", "one"),
        new("within_days", "в ближайшие N дней", "days"),
        new("overdue", "дата прошла", "none"),
    ];

    public static IReadOnlyList<string> OperatorsFor(string type) => type switch
    {
        WorkflowFieldTypes.Number or WorkflowFieldTypes.Money => ["eq", "ne", "gt", "gte", "lt", "lte", "empty", "not_empty"],
        WorkflowFieldTypes.Bool => ["is_true", "is_false"],
        WorkflowFieldTypes.Enum or WorkflowFieldTypes.Ref or WorkflowFieldTypes.User => ["eq", "ne", "in", "not_in", "empty", "not_empty"],
        WorkflowFieldTypes.Text => ["eq", "ne", "contains", "empty", "not_empty"],
        WorkflowFieldTypes.Date => ["before", "after", "within_days", "overdue", "empty", "not_empty"],
        _ => [],
    };

    /// <summary>Ошибки условия (пусто — условие верное): неизвестные поля и операторы, значения не того типа, слишком глубокое дерево.</summary>
    public static List<string> Check(WorkflowCondition? condition, IReadOnlyList<WorkflowField> fields)
    {
        var errors = new List<string>();
        if (condition is null)
        {
            errors.Add("Условие не задано.");
            return errors;
        }

        var count = 0;
        Walk(condition, 1);
        return errors;

        void Walk(WorkflowCondition c, int depth)
        {
            if (++count > MaxItems)
            {
                if (count == MaxItems + 1)
                {
                    errors.Add($"В условии больше {MaxItems} частей.");
                }

                return;
            }

            if (depth > MaxDepth)
            {
                errors.Add($"Условие вложено глубже {MaxDepth} уровней.");
                return;
            }

            var shapes = (c.All is not null ? 1 : 0) + (c.Any is not null ? 1 : 0) + (c.Field is not null ? 1 : 0);
            if (shapes != 1)
            {
                errors.Add("Часть условия должна быть либо группой «все» / «любое», либо сравнением поля.");
                return;
            }

            if (c.All is not null || c.Any is not null)
            {
                var items = c.All ?? c.Any!;
                if (items.Count == 0)
                {
                    errors.Add("Пустая группа условий.");
                }

                foreach (var item in items)
                {
                    Walk(item, depth + 1);
                }

                return;
            }

            var field = fields.FirstOrDefault(f => f.Code == c.Field);
            if (field is null)
            {
                errors.Add($"Неизвестное поле «{c.Field}».");
                return;
            }

            var op = Operators.FirstOrDefault(o => o.Code == c.Op);
            if (op is null || !OperatorsFor(field.Type).Contains(op.Code))
            {
                errors.Add($"Для поля «{field.Title}» нельзя использовать оператор «{c.Op}».");
                return;
            }

            if (ValueError(field, op, c.Value) is { } error)
            {
                errors.Add($"«{field.Title}»: {error}");
            }
        }
    }

    private static string? ValueError(WorkflowField field, Operator op, JsonElement? value)
    {
        switch (op.Value)
        {
            case "none":
                return null;
            case "days":
                return value is { ValueKind: JsonValueKind.Number } d && d.TryGetInt32(out var days) && days is >= 0 and <= 3650
                    ? null
                    : "нужно число дней от 0 до 3650.";
            case "many":
                if (value is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() == 0)
                {
                    return "нужен список значений.";
                }

                foreach (var item in list.EnumerateArray())
                {
                    if (ScalarError(field, item) is { } e)
                    {
                        return e;
                    }
                }

                return null;
            default:
                if (value is not { } one || one.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    return "нужно значение.";
                }

                if (op.Code == "contains")
                {
                    return one.ValueKind == JsonValueKind.String && one.GetString()!.Length > 0 ? null : "нужен текст.";
                }

                return ScalarError(field, one);
        }
    }

    private static string? ScalarError(WorkflowField field, JsonElement value) => field.Type switch
    {
        WorkflowFieldTypes.Number or WorkflowFieldTypes.Money => value.ValueKind == JsonValueKind.Number ? null : "нужно число.",
        WorkflowFieldTypes.Enum => value.ValueKind == JsonValueKind.String && (field.Options ?? []).Any(o => o.Value == value.GetString())
            ? null
            : "значение не из списка.",
        WorkflowFieldTypes.Ref or WorkflowFieldTypes.User => value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out _)
            ? null
            : "нужна ссылка (идентификатор).",
        WorkflowFieldTypes.Date => value.ValueKind == JsonValueKind.String && DateOnly.TryParse(value.GetString(), CultureInfo.InvariantCulture, out _)
            ? null
            : "нужна дата (ГГГГ-ММ-ДД).",
        WorkflowFieldTypes.Text => value.ValueKind == JsonValueKind.String ? null : "нужен текст.",
        _ => "неизвестный тип поля.",
    };

    /// <summary>
    /// Вычисляет проверенное условие. resolve — значение поля предмета: decimal, bool, string, Guid, DateOnly или null (пусто). Поле, которое
    /// предмет не знает, — пусто. today — сегодняшняя дата по времени компании.
    /// </summary>
    public static bool Evaluate(WorkflowCondition condition, Func<string, object?> resolve, DateOnly today)
    {
        if (condition.All is { } all)
        {
            return all.All(c => Evaluate(c, resolve, today));
        }

        if (condition.Any is { } any)
        {
            return any.Any(c => Evaluate(c, resolve, today));
        }

        var actual = resolve(condition.Field!);
        var value = condition.Value;
        return condition.Op switch
        {
            "is_true" => actual is true,
            "is_false" => actual is not true,
            "empty" => IsEmpty(actual),
            "not_empty" => !IsEmpty(actual),
            "eq" => !IsEmpty(actual) && value is { } v && Same(actual!, v),
            "ne" => IsEmpty(actual) || value is not { } v2 || !Same(actual!, v2),
            "in" => !IsEmpty(actual) && value is { ValueKind: JsonValueKind.Array } l && l.EnumerateArray().Any(x => Same(actual!, x)),
            "not_in" => IsEmpty(actual) || value is not { ValueKind: JsonValueKind.Array } l2 || !l2.EnumerateArray().Any(x => Same(actual!, x)),
            "gt" => Number(actual) is { } a1 && value is { } g1 && a1 > g1.GetDecimal(),
            "gte" => Number(actual) is { } a2 && value is { } g2 && a2 >= g2.GetDecimal(),
            "lt" => Number(actual) is { } a3 && value is { } g3 && a3 < g3.GetDecimal(),
            "lte" => Number(actual) is { } a4 && value is { } g4 && a4 <= g4.GetDecimal(),
            "contains" => actual is string s && value is { } t && s.Contains(t.GetString() ?? "", StringComparison.OrdinalIgnoreCase),
            "before" => actual is DateOnly d1 && value is { } b && d1 < DateOnly.Parse(b.GetString()!, CultureInfo.InvariantCulture),
            "after" => actual is DateOnly d2 && value is { } f && d2 > DateOnly.Parse(f.GetString()!, CultureInfo.InvariantCulture),
            "within_days" => actual is DateOnly d3 && value is { } n && d3 >= today && d3 <= today.AddDays(n.GetInt32()),
            "overdue" => actual is DateOnly d4 && d4 < today,
            _ => false,
        };
    }

    private static bool IsEmpty(object? value) => value is null || value is string { Length: 0 } || (value is Guid g && g == Guid.Empty);

    private static decimal? Number(object? value) => value switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double x => (decimal)x,
        _ => null,
    };

    private static bool Same(object actual, JsonElement expected) => actual switch
    {
        decimal or int or long or double => expected.ValueKind == JsonValueKind.Number && Number(actual) == expected.GetDecimal(),
        bool b => expected.ValueKind is JsonValueKind.True or JsonValueKind.False && expected.GetBoolean() == b,
        Guid g => expected.ValueKind == JsonValueKind.String && Guid.TryParse(expected.GetString(), out var e) && e == g,
        DateOnly d => expected.ValueKind == JsonValueKind.String && DateOnly.TryParse(expected.GetString(), CultureInfo.InvariantCulture, out var e2) && e2 == d,
        string s => expected.ValueKind == JsonValueKind.String && string.Equals(s, expected.GetString(), StringComparison.OrdinalIgnoreCase),
        _ => false,
    };
}

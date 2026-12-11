namespace OneBase.Application.Field;

// Общие исключения API (400/403/404/409, атрибут [FieldErrors]) и страница списка. Пространство имён историческое: так их используют
// HR, снабжение, производство, подбор и задачи; модуля Sales Base в company2 нет.

/// <summary>Нет доступа к действию (403).</summary>
public sealed class FieldForbiddenException(string message) : Exception(message);

/// <summary>Объекта нет — или он вне области пользователя (404: о чужих данных не сообщаем).</summary>
public sealed class FieldNotFoundException(string message = "Не найдено.") : Exception(message);

/// <summary>Неверные данные запроса (400).</summary>
public sealed class FieldValidationException(string message) : Exception(message);

/// <summary>Конфликт состояния, например уже идёт другой визит (409).</summary>
public sealed class FieldConflictException(string message, object? details = null) : Exception(message)
{
    public object? Details { get; } = details;
}

/// <summary>Страница списка: элементы, всего, номер и размер страницы.</summary>
public sealed record PageResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OneBase.Application.Field;

namespace OneBase.Api.Controllers;

/// <summary>Общие исключения API → ответы с { error } (и details для конфликта).</summary>
public sealed class FieldErrorsAttribute : ExceptionFilterAttribute
{
    private const string Concurrent = "Это уже изменили одновременно с вами (например, повторное нажатие) — обновите страницу.";

    public override void OnException(ExceptionContext context)
    {
        IActionResult? result = context.Exception switch
        {
            FieldForbiddenException e => new ObjectResult(new { error = e.Message }) { StatusCode = StatusCodes.Status403Forbidden },
            FieldNotFoundException e => new NotFoundObjectResult(new { error = e.Message }),
            FieldValidationException e => new BadRequestObjectResult(new { error = e.Message }),
            FieldConflictException e => new ConflictObjectResult(new { error = e.Message, details = e.Details }),
            // Два одновременных запроса (двойное нажатие, две вкладки): уникальный индекс или изменённая строка — 409, а не 500.
            DbUpdateConcurrencyException => new ConflictObjectResult(new { error = Concurrent }),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } => new ConflictObjectResult(new { error = Concurrent }),
            _ => null,
        };

        if (result is not null)
        {
            context.Result = result;
            context.ExceptionHandled = true;
        }
    }
}

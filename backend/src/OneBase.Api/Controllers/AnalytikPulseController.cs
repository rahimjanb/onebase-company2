using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.AI.Analytik.Pulse;
using OneBase.Api.Auth;
using OneBase.Application.Abstractions;
using OneBase.Application.Analytik.Query;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Audit;

namespace OneBase.Api.Controllers;

public sealed record PulseSendInput(Guid ChatId);

/// <summary>
/// «Аналитик → Пульс компании»: события дня по всем отделам (карусель сайдбара и страница). Раздел — analytik.use; каждое событие —
/// по своему праву (как разделы отчётов), цифры продаж и финансов всей компании — только при доступе ко всей организации. Пересобрать,
/// отправить в Telegram — analytik.manage.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.AnalytikUse)]
[AnalytikErrors]
[Route("api/analytik/pulse")]
public sealed class AnalytikPulseController(AnalytikAccess access, PulseService pulse, IAuditLogger audit) : ControllerBase
{
    private Task<AnalytikPrincipal> PrincipalAsync(CancellationToken ct) => access.ResolveAsync(User.GetUserId(), ct);

    /// <summary>Пульс дня (date — день пульса; без него — последний).</summary>
    [HttpGet]
    public async Task<ActionResult<PulseView>> Get([FromQuery] DateOnly? date, CancellationToken ct) =>
        await pulse.ViewAsync(date, null, await PrincipalAsync(ct), ct) is { } view
            ? view
            : NotFound(new { error = date is null ? "Пульс ещё не собирался: первый соберётся утром после загрузки вчерашних продаж." : "Пульса за этот день нет." });

    /// <summary>Лента карусели: до 5 событий последнего пульса. Пульса ещё нет — 204.</summary>
    [HttpGet("feed")]
    public async Task<ActionResult<PulseFeed>> Feed(CancellationToken ct) =>
        await pulse.FeedAsync(await PrincipalAsync(ct), ct) is { } feed ? feed : NoContent();

    /// <summary>Пересобрать пульс сейчас (вызов модели): не чаще раза в 10 минут и не больше 6 раз в день.</summary>
    [HttpPost("rebuild")]
    [HasPermission(Permissions.AnalytikManage)]
    public async Task<IActionResult> Rebuild(CancellationToken ct)
    {
        try
        {
            var row = await pulse.RebuildAsync(User.GetUserId(), ct);
            await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "analytik.pulse.rebuild", data: new { id = row.Id }, cancellationToken: ct);
            return Ok(new { id = row.Id });
        }
        catch (PulseRateLimitException e)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = e.Message });
        }
    }

    /// <summary>Чаты получателей автоотчётов для «Отправить в Telegram».</summary>
    [HttpGet("telegram/chats")]
    [HasPermission(Permissions.AnalytikManage)]
    public async Task<IReadOnlyList<PulseChat>> Chats(CancellationToken ct) => await pulse.ChatsAsync(ct);

    /// <summary>Отправить пульс (то, что видит отправитель) в чат — через очередь исходящих Telegram.</summary>
    [HttpPost("{id:guid}/telegram")]
    [HasPermission(Permissions.AnalytikManage)]
    public async Task<IActionResult> Send(Guid id, [FromBody] PulseSendInput input, CancellationToken ct)
    {
        try
        {
            var status = await pulse.SendAsync(id, input.ChatId, await PrincipalAsync(ct), ct);
            await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "analytik.pulse.telegram", data: new { id, chat = input.ChatId, status },
                cancellationToken: ct);
            return Ok(new { status });
        }
        catch (FieldValidationException e)
        {
            return BadRequest(new { error = e.Message });
        }
    }

    /// <summary>Пульс файлом PDF (то, что видит читатель). Имя файла — в пути (так его берут iOS и браузеры без Content-Disposition).</summary>
    [HttpGet("{id:guid}/pdf/{*fileName}")]
    public async Task<IActionResult> Pdf(Guid id, CancellationToken ct)
    {
        if (await pulse.ViewAsync(null, id, await PrincipalAsync(ct), ct) is not { } view)
        {
            return NotFound(new { error = "Пульс не найден." });
        }

        return File(pulse.Pdf(view), "application/pdf", $"Пульс компании — {view.Label}.pdf");
    }
}

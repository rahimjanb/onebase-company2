using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OneBase.Api.Auth;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Security;
using OneBase.Infrastructure.FinanceAgent;

namespace OneBase.Api.Controllers;

/// <summary>
/// «AI-финансист»: своя привязка Telegram и документы — finagent.use; бот, группы, юрлица, доступ, журнал — ещё и finagent.manage.
/// Токен бота в ответы не попадает (только последние символы).
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.FinAgentUse)]
[FieldErrors]
[Route("api/finance-agent")]
public sealed class FinanceAgentController(FinanceAgentAdminService agent) : ControllerBase
{
    private Guid UserId => User.GetUserId();

    private bool CanManage => User.FindAll(OneBaseClaims.Permission).Any(c => c.Value == Permissions.FinAgentManage);

    // ---------- Сотрудник ----------

    [HttpGet("me")]
    public Task<FinAgentMeView> Me(CancellationToken ct) => agent.MeAsync(UserId, ct);

    [HttpPost("me/link-code")]
    public Task<FinAgentLinkCodeView> LinkCode(CancellationToken ct) => agent.CreateLinkCodeAsync(UserId, ct);

    [HttpDelete("links/{id:guid}")]
    public async Task<IActionResult> Unlink(Guid id, CancellationToken ct)
    {
        await agent.UnlinkAsync(UserId, CanManage, id, ct);
        return NoContent();
    }

    [HttpGet("documents")]
    public Task<FinAgentDocumentPage> Documents(
        [FromQuery] Guid? legalEntityId,
        [FromQuery] string? status,
        [FromQuery] string? search,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        CancellationToken ct = default) =>
        agent.DocumentsAsync(UserId, legalEntityId, status, search, skip, take, ct);

    [HttpGet("documents/{id:guid}/file")]
    public async Task<IActionResult> DocumentFile(Guid id, CancellationToken ct)
    {
        var (name, type, content) = await agent.DownloadAsync(UserId, id, ct);
        // Оригинал — только скачиванием (attachment): браузер не открывает его как страницу OneBase.
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(content, type, name);
    }

    // ---------- Управление ----------

    [HttpGet("overview")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<FinAgentOverview> Overview(CancellationToken ct) => agent.OverviewAsync(ct);

    [HttpPut("bot/token")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<FinAgentBotView> SetToken(FinAgentTokenInput input, CancellationToken ct) => agent.SetTokenAsync(UserId, input, ct);

    [HttpDelete("bot/token")]
    [HasPermission(Permissions.FinAgentManage)]
    public async Task<IActionResult> RemoveToken(CancellationToken ct)
    {
        await agent.RemoveTokenAsync(UserId, ct);
        return NoContent();
    }

    [HttpPut("bot/mode")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<FinAgentBotView> SetMode(FinAgentModeInput input, CancellationToken ct) => agent.SetModeAsync(UserId, input, ct);

    [HttpPut("bot/limits")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<FinAgentBotView> SetLimits(FinAgentLimitsInput input, CancellationToken ct) => agent.SetLimitsAsync(UserId, input, ct);

    [HttpGet("groups")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<List<FinAgentGroupView>> Groups(CancellationToken ct) => agent.GroupsAsync(ct);

    [HttpPut("groups/{id:guid}")]
    [HasPermission(Permissions.FinAgentManage)]
    public async Task<IActionResult> SaveGroup(Guid id, FinAgentGroupInput input, CancellationToken ct)
    {
        await agent.SaveGroupAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpGet("legal-entities")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<List<FinLegalEntityView>> LegalEntities(CancellationToken ct) => agent.LegalEntitiesAsync(ct);

    [HttpPost("legal-entities")]
    [HasPermission(Permissions.FinAgentManage)]
    public async Task<object> CreateLegalEntity(FinLegalEntityInput input, CancellationToken ct) =>
        new { id = await agent.SaveLegalEntityAsync(UserId, null, input, ct) };

    [HttpPut("legal-entities/{id:guid}")]
    [HasPermission(Permissions.FinAgentManage)]
    public async Task<IActionResult> UpdateLegalEntity(Guid id, FinLegalEntityInput input, CancellationToken ct)
    {
        await agent.SaveLegalEntityAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpPut("legal-entities/{id:guid}/access")]
    [HasPermission(Permissions.FinAgentManage)]
    public async Task<IActionResult> SetAccess(Guid id, FinLegalEntityAccessInput input, CancellationToken ct)
    {
        await agent.SetAccessAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpGet("users")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<List<FinAgentLinkedUserView>> LinkedUsers(CancellationToken ct) => agent.LinkedUsersAsync(ct);

    [HttpGet("user-options")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<List<FinAgentUserOption>> UserOptions(CancellationToken ct) => agent.UserOptionsAsync(ct);

    [HttpGet("updates")]
    [HasPermission(Permissions.FinAgentManage)]
    public Task<List<FinAgentUpdateView>> Updates([FromQuery] string? status, [FromQuery] int take = 100, CancellationToken ct = default) =>
        agent.UpdatesAsync(status, take, ct);

    [HttpPost("updates/retry")]
    [HasPermission(Permissions.FinAgentManage)]
    public async Task<object> RetryUpdates(CancellationToken ct) => new { count = await agent.RetryFailedAsync(UserId, ct) };
}

/// <summary>
/// Webhook бота «AI-финансиста»: Telegram присылает обновления с секретом в заголовке X-Telegram-Bot-Api-Secret-Token. Без верного секрета
/// (или если бот не в режиме webhook) — 404, как будто адреса нет. Обновление записывается в базу и сразу получает 200; обработка — в фоне.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/finance-agent/telegram")]
public sealed class FinanceAgentWebhookController(FinanceAgentBotStore bots, FinanceAgentInbox inbox, ILogger<FinanceAgentWebhookController> logger) : ControllerBase
{
    public const int MaxBodyBytes = 1_000_000;

    [HttpPost("webhook")]
    [RequestSizeLimit(MaxBodyBytes)]
    [EnableRateLimiting("telegram-webhook")]
    public async Task<IActionResult> Webhook(CancellationToken ct)
    {
        var bot = await bots.GetAsync(ct);
        if (!FinanceAgentBotStore.WebhookSecretMatches(bot, Request.Headers[FinanceAgentBotStore.SecretHeader].ToString()))
        {
            return NotFound();
        }

        using var reader = new StreamReader(Request.Body);
        var json = await reader.ReadToEndAsync(ct);
        if (!await inbox.StoreAsync(json, ct))
        {
            logger.LogDebug("AI-финансист: webhook — повтор или не обновление Telegram");
        }

        return Ok();
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Security;
using OneBase.Infrastructure.FinanceAgent;

namespace OneBase.Api.Controllers;

/// <summary>
/// ДДС «AI-финансиста»: лента операций, загрузка выписок, правила, обязательства и сверка, отчёт. Доступ к операциям — по уровню доступа к
/// юрлицу (видеть, вносить, подтверждать); справочники — право «Финансы: план»; проверки — в сервисе.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.FinAgentUse)]
[FieldErrors]
[Route("api/finance-agent/cash-flow")]
public sealed class CashFlowController(CashFlowService cash) : ControllerBase
{
    private const long UploadLimit = CashFlowService.ImportMaxBytes + 1024 * 1024;

    private Guid UserId => User.GetUserId();

    [HttpGet("options")]
    public Task<CashFlowOptions> Options(CancellationToken ct) => cash.OptionsAsync(UserId, ct);

    [HttpGet("report")]
    public Task<CashFlowReport> Report([FromQuery] Guid? legalEntityId, [FromQuery] DateOnly? from, [FromQuery] int months = 12, CancellationToken ct = default) =>
        cash.ReportAsync(UserId, legalEntityId, from, months, ct);

    // ---------- Статьи, счета, пороги ----------

    [HttpGet("items")]
    public Task<List<CashFlowItemView>> Items(CancellationToken ct) => cash.ItemsAsync(UserId, ct);

    [HttpPost("items")]
    public async Task<object> CreateItem(CashFlowItemInput input, CancellationToken ct) => new { id = await cash.SaveItemAsync(UserId, null, input, ct) };

    [HttpPut("items/{id:guid}")]
    public async Task<IActionResult> UpdateItem(Guid id, CashFlowItemInput input, CancellationToken ct)
    {
        await cash.SaveItemAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpDelete("items/{id:guid}")]
    public async Task<IActionResult> DeleteItem(Guid id, CancellationToken ct)
    {
        await cash.DeleteItemAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpPost("items/import")]
    [RequestSizeLimit(UploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimit)]
    public async Task<CashFlowItemsImportResult> ImportItems(IFormFile? file, [FromForm] Guid? legalEntityId, CancellationToken ct)
    {
        await using var stream = Upload(file);
        return await cash.ImportItemsAsync(UserId, stream, file!.FileName, legalEntityId, ct);
    }

    [HttpGet("accounts")]
    public Task<List<FinanceAccountView>> Accounts(CancellationToken ct) => cash.AccountsAsync(UserId, ct);

    [HttpPost("accounts")]
    public async Task<object> CreateAccount(FinanceAccountInput input, CancellationToken ct) => new { id = await cash.SaveAccountAsync(UserId, null, input, ct) };

    [HttpPut("accounts/{id:guid}")]
    public async Task<IActionResult> UpdateAccount(Guid id, FinanceAccountInput input, CancellationToken ct)
    {
        await cash.SaveAccountAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpDelete("accounts/{id:guid}")]
    public async Task<IActionResult> DeleteAccount(Guid id, CancellationToken ct)
    {
        await cash.DeleteAccountAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpPut("settings")]
    public Task<CashFlowSettingsView> SaveSettings(CashFlowSettingsView input, CancellationToken ct) => cash.SaveSettingsAsync(UserId, input, ct);

    // ---------- Операции ----------

    [HttpGet("operations")]
    public Task<CashFlowOperationPage> Operations([FromQuery] CashFlowOperationSearch search, CancellationToken ct) => cash.OperationsAsync(UserId, search, ct);

    [HttpGet("operations/{id:guid}")]
    public Task<CashFlowOperationCard> Operation(Guid id, CancellationToken ct) => cash.OperationAsync(UserId, id, ct);

    [HttpPost("operations")]
    public async Task<object> CreateOperation(CashFlowOperationInput input, CancellationToken ct) => new { id = await cash.CreateOperationAsync(UserId, input, ct) };

    [HttpPut("operations/{id:guid}")]
    public async Task<IActionResult> UpdateOperation(Guid id, CashFlowOperationInput input, CancellationToken ct)
    {
        await cash.UpdateOperationAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpPost("operations/{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, CashFlowStatusInput input, CancellationToken ct)
    {
        await cash.SetStatusAsync(UserId, id, input.Status, input.Version, ct);
        return NoContent();
    }

    [HttpPost("operations/{id:guid}/classify")]
    public async Task<IActionResult> Classify(Guid id, CashFlowClassifyRequest input, CancellationToken ct)
    {
        await cash.ClassifyAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpDelete("operations/{id:guid}")]
    public async Task<IActionResult> DeleteOperation(Guid id, [FromQuery] int version, CancellationToken ct)
    {
        await cash.DeleteOperationAsync(UserId, id, version, ct);
        return NoContent();
    }

    [HttpPost("operations/apply-rules")]
    public Task<CashFlowApplyResult> ApplyRules([FromQuery] Guid? legalEntityId, CancellationToken ct) => cash.ApplyRulesAsync(UserId, legalEntityId, ct);

    // ---------- Загрузка выписок ----------

    [HttpPost("imports/preview")]
    [RequestSizeLimit(UploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimit)]
    public async Task<CashFlowImportPreview> Preview(IFormFile? file, [FromForm] CashFlowImportOptions options, CancellationToken ct)
    {
        await using var stream = Upload(file);
        return await cash.PreviewImportAsync(UserId, stream, file!.FileName, options, ct);
    }

    [HttpPost("imports")]
    [RequestSizeLimit(UploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimit)]
    public async Task<CashFlowImportResult> Import(IFormFile? file, [FromForm] CashFlowImportOptions options, CancellationToken ct)
    {
        await using var stream = Upload(file);
        return await cash.ImportAsync(UserId, stream, file!.FileName, options, ct);
    }

    [HttpGet("imports")]
    public Task<List<CashFlowImportView>> Imports([FromQuery] Guid? legalEntityId, CancellationToken ct) => cash.ImportsAsync(UserId, legalEntityId, ct);

    [HttpGet("imports/{id:guid}/file")]
    public async Task<IActionResult> ImportFile(Guid id, CancellationToken ct)
    {
        var (name, type, content) = await cash.ImportFileAsync(UserId, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(content, type, name);
    }

    [HttpPost("imports/{id:guid}/confirm")]
    public async Task<object> ConfirmImport(Guid id, CancellationToken ct) => new { count = await cash.ConfirmImportAsync(UserId, id, ct) };

    // ---------- Правила ----------

    [HttpGet("rules")]
    public Task<List<ClassificationRuleView>> Rules(CancellationToken ct) => cash.RulesAsync(UserId, ct);

    [HttpPost("rules")]
    public async Task<object> CreateRule(ClassificationRuleInput input, CancellationToken ct) => new { id = await cash.SaveRuleAsync(UserId, null, input, ct) };

    [HttpPut("rules/{id:guid}")]
    public async Task<IActionResult> UpdateRule(Guid id, ClassificationRuleInput input, CancellationToken ct)
    {
        await cash.SaveRuleAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpPut("rules/{id:guid}/enabled")]
    public async Task<IActionResult> SetRuleEnabled(Guid id, CashFlowRuleEnabledInput input, CancellationToken ct)
    {
        await cash.SetRuleEnabledAsync(UserId, id, input.Enabled, input.Version, ct);
        return NoContent();
    }

    [HttpGet("rules/{id:guid}/history")]
    public Task<List<ClassificationRuleChangeView>> RuleHistory(Guid id, CancellationToken ct) => cash.RuleHistoryAsync(UserId, id, ct);

    [HttpGet("rules/candidates")]
    public Task<List<ClassificationRuleCandidateView>> RuleCandidates([FromQuery] Guid? legalEntityId, CancellationToken ct) =>
        cash.RuleCandidatesAsync(UserId, legalEntityId, ct);

    // ---------- Обязательства и сверка ----------

    [HttpGet("obligations")]
    public Task<ObligationPage> Obligations([FromQuery] ObligationSearch search, CancellationToken ct) => cash.ObligationsAsync(UserId, search, ct);

    [HttpGet("obligations/{id:guid}")]
    public Task<ObligationCard> Obligation(Guid id, CancellationToken ct) => cash.ObligationAsync(UserId, id, ct);

    [HttpPost("obligations")]
    public async Task<object> CreateObligation(ObligationInput input, CancellationToken ct) => new { id = await cash.CreateObligationAsync(UserId, input, ct) };

    [HttpPut("obligations/{id:guid}/details")]
    public async Task<IActionResult> ObligationDetails(Guid id, ObligationDetailsInput input, CancellationToken ct)
    {
        await cash.SetObligationDetailsAsync(UserId, id, input, ct);
        return NoContent();
    }

    [HttpPost("matches")]
    public async Task<object> Match(PaymentMatchInput input, CancellationToken ct) => new { id = await cash.MatchAsync(UserId, input, ct) };

    [HttpDelete("matches/{id:guid}")]
    public async Task<IActionResult> Unmatch(Guid id, CancellationToken ct)
    {
        await cash.UnmatchAsync(UserId, id, ct);
        return NoContent();
    }

    private static Stream Upload(IFormFile? file) =>
        file is { Length: > 0 } ? file.OpenReadStream() : throw new FieldValidationException("Выберите файл Excel или CSV.");
}

using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Process;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Workflow;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Настройки → Закупки»: типы закупок и их процессы (черновик, проверка, публикация, версии, откат), условия оплаты, правила согласования,
/// условия клиентов и поставщиков, виды документов, календарь, правила автоматизации, уведомления, журнал с восстановлением. Права решает
/// сервис по правам из токена (procurement.workflow, procurement.terms, procurement.settings) — никогда по параметрам запроса.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/procurement/setup")]
public sealed class ProcurementSetupController(ProcurementSetupService setup) : ControllerBase
{
    private ProcurementSetupContext Ctx => ProcurementSetupService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value));

    [HttpGet("catalog")]
    public Task<ProcurementSetupCatalog> Catalog(CancellationToken ct) => setup.CatalogAsync(Ctx, ct);

    [HttpGet("lookup/clients")]
    public Task<List<ProcurementLookup>> ClientLookup([FromQuery] string? q, CancellationToken ct) => setup.ClientLookupAsync(Ctx, q, ct);

    [HttpGet("lookup/suppliers")]
    public Task<List<ProcurementLookup>> SupplierLookup([FromQuery] string? q, CancellationToken ct) => setup.SupplierLookupAsync(Ctx, q, ct);

    [HttpPost("names")]
    public Task<ProcurementSetupNames> Names(ProcurementSetupNamesInput input, CancellationToken ct) => setup.NamesAsync(Ctx, input, ct);

    // ---------- Типы ----------

    [HttpGet("types")]
    public Task<List<ProcurementTypeRow>> Types([FromQuery] bool archived, CancellationToken ct) => setup.TypesAsync(Ctx, archived, ct);

    [HttpGet("service-type")]
    public Task<ProcurementServiceTypeView> ServiceType(CancellationToken ct) => setup.ServiceTypeAsync(Ctx, ct);

    [HttpPut("service-type")]
    public async Task<IActionResult> SetServiceType(ProcurementServiceTypeInput input, CancellationToken ct)
    {
        await setup.SetServiceTypeAsync(Ctx, input, ct);
        return NoContent();
    }

    [HttpGet("types/{id:guid}")]
    public Task<ProcurementTypeRow> Type(Guid id, CancellationToken ct) => setup.TypeAsync(Ctx, id, ct);

    [HttpPost("types")]
    public async Task<IActionResult> CreateType(ProcurementTypeInput input, CancellationToken ct) => Ok(new { id = await setup.CreateTypeAsync(Ctx, input, ct) });

    [HttpPut("types/{id:guid}")]
    public async Task<IActionResult> UpdateType(Guid id, ProcurementTypeInput input, CancellationToken ct)
    {
        await setup.UpdateTypeAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("types/{id:guid}/copy")]
    public async Task<IActionResult> CopyType(Guid id, ProcurementTypeCopyInput input, CancellationToken ct) =>
        Ok(new { id = await setup.CopyTypeAsync(Ctx, id, input, ct) });

    [HttpPost("types/{id:guid}/archive")]
    public async Task<IActionResult> ArchiveType(Guid id, ProcurementArchiveInput input, CancellationToken ct)
    {
        await setup.ArchiveTypeAsync(Ctx, id, input.Archived, ct);
        return NoContent();
    }

    [HttpDelete("types/{id:guid}")]
    public async Task<IActionResult> DeleteType(Guid id, CancellationToken ct)
    {
        await setup.DeleteTypeAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Процесс типа ----------

    [HttpGet("types/{id:guid}/workflow")]
    public Task<WorkflowDefinitionView> Workflow(Guid id, CancellationToken ct) => setup.WorkflowAsync(Ctx, id, ct);

    [HttpGet("types/{id:guid}/workflow/versions/{versionId:guid}")]
    public Task<JsonElement> WorkflowVersion(Guid id, Guid versionId, CancellationToken ct) => setup.WorkflowVersionAsync(Ctx, id, versionId, ct);

    [HttpPut("types/{id:guid}/workflow/draft")]
    public Task<WorkflowDraftResult> SaveDraft(Guid id, WorkflowDraftInput input, CancellationToken ct) => setup.SaveDraftAsync(Ctx, id, input, ct);

    [HttpDelete("types/{id:guid}/workflow/draft")]
    public async Task<IActionResult> DiscardDraft(Guid id, [FromQuery] uint? version, CancellationToken ct)
    {
        await setup.DiscardDraftAsync(Ctx, id, version, ct);
        return NoContent();
    }

    [HttpPost("types/{id:guid}/workflow/publish")]
    public Task<WorkflowPublishResult> Publish(Guid id, WorkflowPublishInput input, CancellationToken ct) => setup.PublishAsync(Ctx, id, input, ct);

    public sealed record RollbackInput(string? Comment);

    [HttpPost("types/{id:guid}/workflow/versions/{versionId:guid}/rollback")]
    public Task<WorkflowPublishResult> Rollback(Guid id, Guid versionId, RollbackInput input, CancellationToken ct) =>
        setup.RollbackAsync(Ctx, id, versionId, input.Comment, ct);

    public sealed record ValidateInput(JsonElement Graph);

    /// <summary>Проверить схему без сохранения.</summary>
    [HttpPost("workflow/validate")]
    public Task<List<WorkflowProblem>> Validate(ValidateInput input, CancellationToken ct) => setup.ValidateAsync(Ctx, input.Graph, ct);

    // ---------- Условия оплаты ----------

    [HttpGet("terms")]
    public Task<List<ProcurementTermRow>> Terms([FromQuery] bool archived, CancellationToken ct) => setup.TermsAsync(Ctx, archived, ct);

    [HttpPost("terms")]
    public async Task<IActionResult> CreateTerm(ProcurementTermInput input, CancellationToken ct) => Ok(new { id = await setup.CreateTermAsync(Ctx, input, ct) });

    [HttpPut("terms/{id:guid}")]
    public async Task<IActionResult> UpdateTerm(Guid id, ProcurementTermInput input, CancellationToken ct)
    {
        await setup.UpdateTermAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("terms/{id:guid}/archive")]
    public async Task<IActionResult> ArchiveTerm(Guid id, ProcurementArchiveInput input, CancellationToken ct)
    {
        await setup.ArchiveTermAsync(Ctx, id, input.Archived, ct);
        return NoContent();
    }

    [HttpDelete("terms/{id:guid}")]
    public async Task<IActionResult> DeleteTerm(Guid id, CancellationToken ct)
    {
        await setup.DeleteTermAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Согласование ----------

    [HttpGet("approval-rules")]
    public Task<List<ProcurementApprovalRuleRow>> ApprovalRules(CancellationToken ct) => setup.ApprovalRulesAsync(Ctx, ct);

    [HttpPost("approval-rules")]
    public async Task<IActionResult> CreateApprovalRule(ProcurementApprovalRuleInput input, CancellationToken ct) =>
        Ok(new { id = await setup.CreateApprovalRuleAsync(Ctx, input, ct) });

    [HttpPut("approval-rules/{id:guid}")]
    public async Task<IActionResult> UpdateApprovalRule(Guid id, ProcurementApprovalRuleInput input, CancellationToken ct)
    {
        await setup.UpdateApprovalRuleAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("approval-rules/{id:guid}")]
    public async Task<IActionResult> DeleteApprovalRule(Guid id, CancellationToken ct)
    {
        await setup.DeleteApprovalRuleAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Клиенты и поставщики ----------

    [HttpGet("clients")]
    public Task<List<ProcurementClientTermsView>> ClientTermsList(CancellationToken ct) => setup.ClientTermsListAsync(Ctx, ct);

    [HttpGet("clients/{clientId:guid}")]
    public Task<ProcurementClientTermsView> ClientTerms(Guid clientId, CancellationToken ct) => setup.ClientTermsAsync(Ctx, clientId, ct);

    [HttpPut("clients/{clientId:guid}")]
    public async Task<IActionResult> SaveClientTerms(Guid clientId, ProcurementClientTermsInput input, CancellationToken ct)
    {
        await setup.SaveClientTermsAsync(Ctx, clientId, input, ct);
        return NoContent();
    }

    [HttpDelete("clients/{clientId:guid}")]
    public async Task<IActionResult> DeleteClientTerms(Guid clientId, [FromQuery] uint? version, CancellationToken ct)
    {
        await setup.DeleteClientTermsAsync(Ctx, clientId, version, ct);
        return NoContent();
    }

    [HttpGet("suppliers/{supplierId:guid}")]
    public Task<ProcurementSupplierTermsView> SupplierTerms(Guid supplierId, CancellationToken ct) => setup.SupplierTermsAsync(Ctx, supplierId, ct);

    [HttpPut("suppliers/{supplierId:guid}")]
    public async Task<IActionResult> SaveSupplierTerms(Guid supplierId, ProcurementSupplierTermsInput input, CancellationToken ct)
    {
        await setup.SaveSupplierTermsAsync(Ctx, supplierId, input, ct);
        return NoContent();
    }

    // ---------- Автоматизация и уведомления ----------

    [HttpGet("rules")]
    public Task<List<WorkflowRuleRow>> Rules(CancellationToken ct) => setup.RulesAsync(Ctx, ct);

    [HttpPost("rules")]
    public async Task<IActionResult> CreateRule(WorkflowRuleInput input, CancellationToken ct) => Ok(new { id = await setup.CreateRuleAsync(Ctx, input, ct) });

    [HttpPut("rules/{id:guid}")]
    public async Task<IActionResult> UpdateRule(Guid id, WorkflowRuleInput input, CancellationToken ct)
    {
        await setup.UpdateRuleAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("rules/{id:guid}")]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken ct)
    {
        await setup.DeleteRuleAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpGet("notifications")]
    public Task<List<WorkflowNotificationRuleRow>> Notifications(CancellationToken ct) => setup.NotificationsAsync(Ctx, ct);

    [HttpPost("notifications")]
    public async Task<IActionResult> CreateNotification(WorkflowNotificationRuleInput input, CancellationToken ct) =>
        Ok(new { id = await setup.CreateNotificationAsync(Ctx, input, ct) });

    [HttpPut("notifications/{id:guid}")]
    public async Task<IActionResult> UpdateNotification(Guid id, WorkflowNotificationRuleInput input, CancellationToken ct)
    {
        await setup.UpdateNotificationAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("notifications/{id:guid}")]
    public async Task<IActionResult> DeleteNotification(Guid id, CancellationToken ct)
    {
        await setup.DeleteNotificationAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Документы и календарь ----------

    [HttpGet("document-types")]
    public Task<List<ProcurementDocumentTypeRow>> DocumentTypes(CancellationToken ct) => setup.DocumentTypesAsync(Ctx, ct);

    [HttpPost("document-types")]
    public async Task<IActionResult> CreateDocumentType(ProcurementDocumentTypeInput input, CancellationToken ct) =>
        Ok(new { id = await setup.CreateDocumentTypeAsync(Ctx, input, ct) });

    [HttpPut("document-types/{id:guid}")]
    public async Task<IActionResult> UpdateDocumentType(Guid id, ProcurementDocumentTypeInput input, CancellationToken ct)
    {
        await setup.UpdateDocumentTypeAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpGet("holidays")]
    public Task<List<WorkflowHolidayRow>> Holidays([FromQuery] int? year, CancellationToken ct) => setup.HolidaysAsync(Ctx, year, ct);

    [HttpPut("holidays/{date}")]
    public async Task<IActionResult> SaveHoliday(DateOnly date, WorkflowHolidayInput input, CancellationToken ct)
    {
        await setup.SaveHolidayAsync(Ctx, date, input, ct);
        return NoContent();
    }

    [HttpDelete("holidays/{date}")]
    public async Task<IActionResult> DeleteHoliday(DateOnly date, CancellationToken ct)
    {
        await setup.DeleteHolidayAsync(Ctx, date, ct);
        return NoContent();
    }

    // ---------- Журнал ----------

    [HttpGet("journal")]
    public Task<PageResult<WorkflowSettingChangeRow>> Journal([FromQuery] string? entity, [FromQuery] Guid? entityId, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50, CancellationToken ct = default) => setup.JournalAsync(Ctx, entity, entityId, page, pageSize, ct);

    [HttpPost("journal/{id:long}/restore")]
    public async Task<IActionResult> Restore(long id, CancellationToken ct)
    {
        await setup.RestoreAsync(Ctx, id, ct);
        return NoContent();
    }
}

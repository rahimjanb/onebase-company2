using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.Hr;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Recruitment;

namespace OneBase.Api.Controllers;

/// <summary>
/// HR → «Заявки на замену»: предложения OneBase (ТП, три закрытых месяца подряд ниже 30% плана) и заявки на замену от руководителей. HR
/// подтверждает, заполняет вакансию, открывает её, ставит +1 вакансию в штатное расписание и запускает поиск HH — или отклоняет с причиной.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/replacements")]
public sealed class HrReplacementsController(
    RecruitmentService recruitment,
    HrReplacementService replacements,
    HrOrgService org,
    HhSearchStore hhStore,
    HhSearchRunner hhRunner) : ControllerBase
{
    private IReadOnlySet<string> Perms => User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet();

    private Task<RecruitmentContext> ContextAsync(CancellationToken ct) => recruitment.ContextAsync(User.GetUserId(), Perms, ct);

    public sealed record ReplacementsView(HrReplacements Proposals, IReadOnlyList<HiringRequestView> Requests, bool CanManage, bool CanEditOrg);

    /// <summary>Одобрение: вакансия (поля HR), открыть сразу, +1 вакансия в узле оргструктуры заявки, запустить поиск HH, комментарий автору.</summary>
    public sealed record ApproveInput(VacancyInput Vacancy, bool Open, bool AddOrgVacancy, bool StartSearch, string? Comment);

    /// <summary>Итог одобрения: заявка; SearchStarted / SearchError — поиск HH (не запустился — вакансия всё равно открыта); OrgUpdated — +1 вакансия.</summary>
    public sealed record ApproveResult(HiringRequestView Request, bool SearchStarted, string? SearchError, bool OrgUpdated, string? OrgError);

    [HttpGet]
    public async Task<ReplacementsView> List(CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        if (!ctx.SeesRequests && !Perms.Contains(OneBase.Application.Security.Permissions.HrRead))
        {
            throw new FieldForbiddenException("Заявки на замену видят HR и руководители отделов.");
        }

        var proposals = await replacements.ListAsync(await replacements.ContextAsync(User.GetUserId(), Perms, ct), ct);
        var requests = ctx.SeesRequests ? await recruitment.RequestsAsync(ctx, null, ct, HiringRequestKind.Replacement) : [];
        return new ReplacementsView(proposals, requests, ctx.CanManage, Perms.Contains(OneBase.Application.Security.Permissions.HrRead));
    }

    [HttpPost("requests/{id:guid}/approve")]
    public async Task<ApproveResult> Approve(Guid id, ApproveInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        var request = await recruitment.ApproveWithVacancyAsync(ctx, id, new ApproveWithVacancyInput(input.Vacancy, input.Open, input.Comment), ct);

        var orgUpdated = false;
        string? orgError = null;
        if (input.AddOrgVacancy && request.OrgNodeId is { } nodeId)
        {
            try
            {
                var access = await org.ContextAsync(User.GetUserId(), Perms, ct);
                var node = HrOrgService.Find((await org.TreeAsync(access, ct)).Root, nodeId) ?? throw new FieldNotFoundException("Узел оргструктуры не найден.");
                await org.UpdateAsync(access, node.Id, new HrOrgNodeInput(node.ParentId, node.Kind, node.Title, node.Tag, node.PersonName, node.Meta, node.Tone,
                    node.Own.Positions, node.Own.Filled, node.Own.Vacancies + 1, null, node.DepartmentId, node.EmployeeId), ct);
                await recruitment.MarkOrgVacancyAddedAsync(request.Id, ct);
                orgUpdated = true;
            }
            catch (Exception e) when (e is FieldForbiddenException or FieldValidationException or FieldNotFoundException)
            {
                orgError = e.Message;
            }
        }

        var (searchStarted, searchError) = input.StartSearch && request.VacancyId is { } vacancyId
            ? await StartSearchAsync(hhStore, hhRunner, ctx, vacancyId, ct)
            : (false, null);
        return new ApproveResult(request, searchStarted, searchError, orgUpdated, orgError);
    }

    /// <summary>Поиск HeadHunter AI Search по вакансии: включить и запустить. Не запустился — вакансия всё равно открыта, причина — в ответе.</summary>
    internal static async Task<(bool Started, string? Error)> StartSearchAsync(HhSearchStore store, HhSearchRunner runner, RecruitmentContext ctx, Guid vacancyId,
        CancellationToken ct)
    {
        try
        {
            await store.SaveVacancySearchAsync(ctx, vacancyId, new HhVacancySearchInput(Enabled: true), ct);
            await runner.StartAsync(ctx.UserId, vacancyId, ct);
            return (true, null);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return (false, e.Message);
        }
    }

    [HttpPost("requests/{id:guid}/reject")]
    public async Task<HiringRequestView> Reject(Guid id, DecisionInput input, CancellationToken ct) =>
        await recruitment.RejectRequestAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("requests/{id:guid}/cancel")]
    public async Task<HiringRequestView> Cancel(Guid id, CancellationToken ct) =>
        await recruitment.CancelRequestAsync(await ContextAsync(ct), id, ct);
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.Hr;
using OneBase.Application.Recruitment;
using OneBase.Infrastructure.Recruitment;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Заявки на сотрудника» → «Вакансии оргструктуры»: все вакансии штатного расписания с тем, сколько уже в заявках. Руководитель отдела подаёт
/// заявку по ставке своей ветки; HR с правом «Подбор: управление» сразу открывает вакансию (заявка по ставке + одобрение) и запускает поиск HH.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/org/vacancies")]
public sealed class HrOrgVacanciesController(
    HrOrgVacancyService vacancies,
    RecruitmentService recruitment,
    HhSearchStore hhStore,
    HhSearchRunner hhRunner) : ControllerBase
{
    private IReadOnlySet<string> Perms => User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet();

    /// <summary>Открыть вакансию по ставке: поля вакансии, открыть сразу (иначе черновик), запустить поиск HH, комментарий (в причину заявки).</summary>
    public sealed record OpenInput(VacancyInput Vacancy, bool Open, bool StartSearch, string? Comment);

    /// <summary>Итог: заявка по ставке (одобрена, вакансия связана); SearchStarted / SearchError — поиск HH.</summary>
    public sealed record OpenResult(HiringRequestView Request, bool SearchStarted, string? SearchError);

    [HttpGet]
    public async Task<HrOrgVacancies> List(CancellationToken ct) => await vacancies.ListAsync(User.GetUserId(), Perms, ct);

    /// <summary>Заявка по ставке: руководитель отдела ветки (или HR) просит людей на свободные ставки узла; HR решает в списке заявок.</summary>
    [HttpPost("{nodeId:guid}/request")]
    public async Task<HiringRequestView> Request(Guid nodeId, HrOrgVacancyRequestInput input, CancellationToken ct) =>
        await vacancies.RequestAsync(User.GetUserId(), Perms, nodeId, input, ct);

    /// <summary>
    /// HR открывает вакансию по ставке: проверка полей, заявка по ставке (не больше свободных), одобрение с вакансией в «Подборе», поиск HH.
    /// Поля вакансии проверяются до заявки — ошибка в них не оставляет висящую заявку.
    /// </summary>
    [HttpPost("{nodeId:guid}/open")]
    public async Task<OpenResult> Open(Guid nodeId, OpenInput input, CancellationToken ct)
    {
        var ctx = await recruitment.ContextAsync(User.GetUserId(), Perms, ct);
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Открыть вакансию может HR с правом «Подбор: управление». Руководитель отдела подаёт заявку.");
        }

        await recruitment.CheckVacancyAsync(input.Vacancy, ct);
        var request = await vacancies.RequestAsync(User.GetUserId(), Perms, nodeId, new HrOrgVacancyRequestInput(input.Vacancy.Title, input.Vacancy.Headcount,
            input.Comment, input.Vacancy.Requirements, input.Vacancy.SalaryFrom, input.Vacancy.SalaryTo, null), ct);
        var approved = await recruitment.ApproveWithVacancyAsync(ctx, request.Id, new ApproveWithVacancyInput(input.Vacancy, input.Open, null), ct);
        var (started, error) = input.StartSearch && approved.VacancyId is { } vacancyId
            ? await HrReplacementsController.StartSearchAsync(hhStore, hhRunner, ctx, vacancyId, ct)
            : (false, null);
        return new OpenResult(approved, started, error);
    }
}

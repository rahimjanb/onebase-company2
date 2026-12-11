using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Infrastructure.Recruitment;

namespace OneBase.Api.Controllers;

/// <summary>
/// HH.uz (страница — «Настройки → Интеграции → HR → HH.uz»): настройки приложения, вход работодателя (OAuth: адрес входа и завершение по code и
/// state), вакансии HH и связь с вакансиями OneBase, синхронизация откликов, действия по отклику. Подключение, загрузку откликов, «Проверить доступ
/// HH» и Quota Guard настраивает и администратор интеграций (<see cref="ConnectionContextAsync"/>); связь вакансий и действия по откликам — только HR.
/// Ошибки HH — 400 с понятным текстом.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/recruitment/hh")]
public sealed class RecruitmentHhController(RecruitmentService recruitment, HhService hh) : ControllerBase
{
    private Task<RecruitmentContext> ContextAsync(CancellationToken ct) =>
        recruitment.ContextAsync(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet(), ct);

    /// <summary>Подключение HH — интеграция: администратору интеграций те же права на него, что HR с правом «Подбор персонала: управление».</summary>
    private async Task<RecruitmentContext> ConnectionContextAsync(CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        return HhIntegrationController.CanConfigure(User) ? ctx with { CanManage = true } : ctx;
    }

    public sealed record CompleteInput(string Code, string State);
    public sealed record LinkInput(Guid VacancyId, string? HhVacancyId);
    public sealed record ActionInput(string ActionId, string? Message);

    [HttpGet]
    public async Task<HhStatus> Status(CancellationToken ct) => await hh.StatusAsync(await ConnectionContextAsync(ct), ct);

    [HttpPut("settings")]
    public async Task<HhStatus> Save(HhSettingsInput input, CancellationToken ct) => await hh.SaveSettingsAsync(await ConnectionContextAsync(ct), input, ct);

    [HttpPost("connect")]
    public Task<IActionResult> Connect(CancellationToken ct) => Run(async () => Ok(new { url = await hh.StartConnectAsync(await ConnectionContextAsync(ct), ct) }));

    /// <summary>Завершение входа: HH вернул пользователя на redirect_uri (страница OneBase) с code и state.</summary>
    [HttpPost("complete")]
    public Task<IActionResult> Complete(CompleteInput input, CancellationToken ct) =>
        Run(async () => Ok(await hh.CompleteConnectAsync(await ConnectionContextAsync(ct), input.Code, input.State, ct)));

    [HttpPost("disconnect")]
    public async Task<HhStatus> Disconnect(CancellationToken ct) => await hh.DisconnectAsync(await ConnectionContextAsync(ct), ct);

    [HttpGet("vacancies")]
    public Task<IActionResult> Vacancies(CancellationToken ct) => Run(async () => Ok(await hh.VacanciesAsync(await ContextAsync(ct), ct)));

    /// <summary>Импорт вакансий HH: включён ли и в какой отдел (администратор интеграций или HR).</summary>
    [HttpPut("import")]
    public async Task<HhStatus> Import(HhImportInput input, CancellationToken ct) => await hh.SaveImportAsync(await ConnectionContextAsync(ct), input, ct);

    /// <summary>
    /// «Обновить из HH» (список вакансий, HR): все вакансии компании на HH — опубликованные и архив доступных менеджеров — в общий список без дублей.
    /// Уже идёт — 409.
    /// </summary>
    [HttpPost("vacancies/import")]
    public Task<IActionResult> ImportAll(CancellationToken ct) => Run(async () => Ok(await hh.ImportAllAsync(await ContextAsync(ct), ct)));

    /// <summary>«Закрыть и на HH»: перенести вакансию в архив HH. confirmed — только если HH ответил «готово».</summary>
    [HttpPost("vacancies/{vacancyId:guid}/close")]
    public Task<IActionResult> CloseOnHh(Guid vacancyId, CancellationToken ct) => Run(async () => Ok(await hh.CloseOnHhAsync(await ContextAsync(ct), vacancyId, ct)));

    /// <summary>Журнал синхронизации вакансий с HH: всех (страница HH.uz) или одной (карточка вакансии).</summary>
    [HttpGet("sync-log")]
    public async Task<IReadOnlyList<VacancyHhEventView>> SyncLog(Guid? vacancyId, int take = 50, CancellationToken ct = default) =>
        await hh.SyncLogAsync(await ConnectionContextAsync(ct), vacancyId, take, ct);

    [HttpPost("link")]
    public async Task<IActionResult> Link(LinkInput input, CancellationToken ct)
    {
        await hh.LinkAsync(await ContextAsync(ct), input.VacancyId, input.HhVacancyId, ct);
        return NoContent();
    }

    [HttpPost("sync")]
    public async Task<IActionResult> Sync(CancellationToken ct)
    {
        var ctx = await ConnectionContextAsync(ct);
        if (!ctx.CanManage)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Синхронизацию HH запускает HR или администратор интеграций." });
        }

        return await Run(async () => Ok(await hh.SyncAsync(ctx.UserId, ct)));
    }

    /// <summary>
    /// «Проверить доступ HH»: доступ к поиску по базе и просмотру найденных резюме, остаток пакета запросов API, дневной лимит менеджера —
    /// только бесплатные справочные методы HH.
    /// </summary>
    [HttpPost("access")]
    public Task<IActionResult> Access(CancellationToken ct) => Run(async () => Ok(await hh.AccessAsync(await ConnectionContextAsync(ct), ct)));

    /// <summary>Quota Guard: каталог операций HH (что бесплатно, что заблокировано и почему), счётчики за 30 дней, предохранитель, журнал запросов.</summary>
    [HttpGet("guard")]
    public async Task<HhGuardView> Guard(CancellationToken ct) => await hh.GuardAsync(await ConnectionContextAsync(ct), ct);

    /// <summary>«Проверить снова» — снять предохранитель расхода.</summary>
    [HttpPost("guard/reset")]
    public async Task<HhGuardView> ResetGuard(CancellationToken ct) => await hh.ResetGuardAsync(await ConnectionContextAsync(ct), ct);

    [HttpGet("candidates/{candidateId:guid}/negotiations")]
    public async Task<IReadOnlyList<HhNegotiationView>> Negotiations(Guid candidateId, CancellationToken ct) => await hh.NegotiationsAsync(await ContextAsync(ct), candidateId, ct);

    [HttpPost("negotiations/{id:guid}/action")]
    public Task<IActionResult> Action(Guid id, ActionInput input, CancellationToken ct) =>
        Run(async () => Ok(await hh.ActionAsync(await ContextAsync(ct), id, input.ActionId, input.Message, ct)));

    private static async Task<IActionResult> Run(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (HhApiException ex)
        {
            return new BadRequestObjectResult(new { error = ex.Message, hh = ex.Type });
        }
        catch (HhBlockedException ex)
        {
            return new BadRequestObjectResult(new { error = ex.Message, hh = "blocked", operation = ex.Operation });
        }
    }
}

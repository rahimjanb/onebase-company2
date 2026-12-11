using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Work;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>Итог запуска по одной вакансии (в истории запуска).</summary>
public sealed record HhRunVacancy(Guid VacancyId, string Code, string Title, string Status, int Found, int New, int Updated, int Full, string? Error);

public sealed record HhSearchRunView(Guid Id, string Trigger, Guid? ActorId, Guid? VacancyId, string Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    bool StopRequested, int Vacancies, int VacanciesDone, int Requests, int Found, int New, int Updated, int Analyzed, int FullResumes, int Errors, string? Message,
    IReadOnlyList<HhRunVacancy> Details);

/// <summary>Сигнал фоновому поиску: HR нажал «Запустить поиск сейчас» — не ждать следующей проверки расписания.</summary>
public static class HhSearchSignal
{
    private static readonly SemaphoreSlim Gate = new(0, 1);

    public static void Wake()
    {
        try
        {
            Gate.Release();
        }
        catch (SemaphoreFullException)
        {
            // уже разбужен
        }
    }

    public static Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => Gate.WaitAsync(timeout, ct);
}

/// <summary>
/// Поиск кандидатов по базе резюме HH (этап 4 «HeadHunter AI Search»). Запуск — по расписанию (каждые IntervalMinutes, если включено) или
/// кнопкой HR; по всем открытым вакансиям или по одной. Одновременно — не больше одного (уникальный индекс). Прогресс сохраняется после каждой
/// вакансии: после перезапуска сервера запуск продолжается с непройденных. По вакансии: запрос (правленый HR или по названию и городу),
/// выдача — новые и обновлённые с прошлого прохода (date_from), приём без дублей, полные резюме — только в пределах суточного числа
/// «автоматически». Временная ошибка HH (5xx, обрыв) — до двух повторов; HH попросил подождать, исчерпан суточный предел OneBase, нет услуги —
/// запуск останавливается с понятной причиной (Quota Guard), отклики при этом продолжают загружаться. Итог — в истории, уведомления HR,
/// ошибки — в центр исключений; в конце — срок хранения найденных.
/// </summary>
public sealed class HhSearchRunner(
    OneBaseDbContext db,
    HhService hh,
    HhSearchStore store,
    HhMatchAnalysis analysis,
    HhMatchEvaluator evaluator,
    IEnumerable<IHhQueryWriter> writers,
    RecruitmentExceptions exceptions,
    UserNotifier notifier,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<HhSearchRunner> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Паузы перед повторами при временной ошибке HH (5xx, обрыв соединения).</summary>
    internal static TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    /// <summary>Запуск без признаков жизни дольше этого — прерван (перезапуск сервера): продолжается с непройденных вакансий.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(10);

    // ---------- Запуск, остановка, история ----------

    /// <summary>
    /// Начать запуск: actorId — HR («Запустить поиск сейчас»), null — по расписанию; vacancyId — одна вакансия (иначе все открытые). Уже идёт
    /// другой — конфликт (защита от параллельных задач на уровне базы).
    /// </summary>
    public async Task<HhSearchRunView> StartAsync(Guid? actorId, Guid? vacancyId, CancellationToken ct)
    {
        var connection = await db.HhConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == 1, ct);
        if (connection is not { ProtectedAccessToken: not null, EmployerId: not null })
        {
            throw new FieldValidationException("HH.uz не подключён — подключите его в «Настройки → Интеграции → HR → HH.uz».");
        }

        if (vacancyId is { } id && !await db.Vacancies.AnyAsync(v => v.Id == id && v.Status == VacancyStatus.Open, ct))
        {
            throw new FieldValidationException("Искать кандидатов можно только по открытой вакансии.");
        }

        var run = new HhSearchRun
        {
            Trigger = actorId is null ? "auto" : "manual", ActorId = actorId, VacancyId = vacancyId, Status = HhSearchRunStatus.Running, StartedAt = clock.GetUtcNow(),
        };
        db.HhSearchRuns.Add(run);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(run).State = EntityState.Detached;
            throw new FieldConflictException("Поиск уже идёт — дождитесь окончания или остановите его.");
        }

        if (actorId is { } actor)
        {
            await audit.LogAsync(ActorType.User, actor.ToString(), "recruitment.hh_search.run", nameof(HhSearchRun), run.Id.ToString(), new { vacancyId }, ct);
            HhSearchSignal.Wake();
        }

        return View(run);
    }

    /// <summary>«Остановить»: запуск закончит текущую вакансию и остановится (прогресс сохранён).</summary>
    public async Task<HhSearchRunView> StopAsync(Guid runId, Guid actorId, CancellationToken ct)
    {
        // Ещё не начат (фоновый поиск его не взял — например, в копии для проверки он не работает) или фоновый поиск не подаёт признаков жизни
        // дольше StaleAfter — закрыть сразу; иначе — флаг: запуск закончит текущую вакансию и остановится.
        var now = clock.GetUtcNow();
        var stale = now - StaleAfter;
        var updated = await db.HhSearchRuns
            .Where(r => r.Id == runId && r.Status == HhSearchRunStatus.Running && (r.HeartbeatAt == null ? r.StartedAt < now : r.HeartbeatAt < stale))
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.StopRequested, true).SetProperty(r => r.Status, HhSearchRunStatus.Stopped)
                .SetProperty(r => r.FinishedAt, now).SetProperty(r => r.Message, "Остановлено HR до начала поиска."), ct);
        updated += await db.HhSearchRuns.Where(r => r.Id == runId && r.Status == HhSearchRunStatus.Running)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.StopRequested, true), ct);
        var run = await db.HhSearchRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct) ?? throw new FieldNotFoundException("Запуск не найден.");
        if (updated > 0)
        {
            await audit.LogAsync(ActorType.User, actorId.ToString(), "recruitment.hh_search.stop", nameof(HhSearchRun), runId.ToString(), null, ct);
            HhSearchSignal.Wake();
        }

        return View(run);
    }

    public async Task<IReadOnlyList<HhSearchRunView>> RunsAsync(int take, CancellationToken ct) =>
        (await db.HhSearchRuns.AsNoTracking().OrderByDescending(r => r.StartedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct)).Select(View).ToList();

    public async Task<HhSearchRunView> RunAsync(Guid runId, CancellationToken ct) =>
        View(await db.HhSearchRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct) ?? throw new FieldNotFoundException("Запуск не найден."));

    /// <summary>Пора ли поиску по расписанию: включён, HH подключён и включён, с прошлого запуска прошло не меньше интервала.</summary>
    public async Task<bool> DueAsync(CancellationToken ct)
    {
        var settings = await store.SettingsAsync(ct);
        if (!settings.Enabled)
        {
            return false;
        }

        var connected = await db.HhConnections.AsNoTracking().AnyAsync(c => c.Id == 1 && c.Enabled && c.ProtectedAccessToken != null && c.EmployerId != null, ct);
        return connected && (settings.LastRunAt is not { } last || last.AddMinutes(settings.IntervalMinutes) <= clock.GetUtcNow());
    }

    /// <summary>
    /// Один шаг фонового поиска: идёт (или прерван перезапуском) запуск — выполнить / продолжить его; иначе по расписанию пора — начать и
    /// выполнить. Возвращает, было ли что выполнять.
    /// </summary>
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        var running = await db.HhSearchRuns.AsNoTracking().Where(r => r.Status == HhSearchRunStatus.Running).OrderBy(r => r.StartedAt)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        if (running is { } id)
        {
            await ExecuteAsync(id, ct);
            return true;
        }

        if (!await DueAsync(ct))
        {
            return false;
        }

        HhSearchRunView run;
        try
        {
            run = await StartAsync(null, null, ct);
        }
        catch (FieldConflictException)
        {
            return false;
        }

        await ExecuteAsync(run.Id, ct);
        return true;
    }

    // ---------- Выполнение ----------

    /// <summary>Выполнить (или продолжить после перезапуска) запуск: вакансии, уже пройденные этим запуском, пропускаются.</summary>
    public async Task ExecuteAsync(Guid runId, CancellationToken ct)
    {
        var run = await db.HhSearchRuns.FirstOrDefaultAsync(r => r.Id == runId && r.Status == HhSearchRunStatus.Running, ct);
        if (run is null)
        {
            return;
        }

        var settings = await store.SettingsAsync(ct);
        var details = Details(run.DetailsJson);
        using var scope = HhCallScope.Begin(run.ActorId is not null, run.ActorId);

        var connection = await db.HhConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == 1, ct);
        if (connection is not { Enabled: true, ProtectedAccessToken: not null, EmployerId: not null })
        {
            await FinishAsync(run, settings, details, HhSearchRunStatus.Skipped, "HH.uz не подключён или выключен — поиск не выполнялся.", ct);
            return;
        }

        // Доступ к поиску по базе: последняя проверка старше суток — проверить снова (бесплатные справочные методы).
        var access = HhService.CachedAccess(settings);
        if (access is null || access.CheckedAt < clock.GetUtcNow().AddDays(-1))
        {
            try
            {
                access = await hh.RefreshAccessAsync(run.ActorId, ct);
                settings = await store.SettingsAsync(ct);
            }
            catch (Exception ex) when (ex is HhApiException or HhBlockedException or HttpRequestException or FieldValidationException)
            {
                logger.LogWarning("HH: проверка доступа перед поиском не выполнена — {Error}", ex.Message);
            }
        }

        if (access?.CanSearch == false)
        {
            const string message = "Нет доступа к поиску по базе резюме HH: услуга «Доступ к базе резюме» не куплена или закончилась. Проверьте в "
                                   + "«Настройки → Интеграции → HR → HH.uz» кнопкой «Проверить доступ HH».";
            await exceptions.RaiseAsync("hh", message, dedupKey: "hh:search:access", ct: ct);
            await FinishAsync(run, settings, details, HhSearchRunStatus.Skipped, message, ct);
            return;
        }

        var vacancies = await db.Vacancies.AsNoTracking().Where(v => v.Status == VacancyStatus.Open && (run.VacancyId == null || v.Id == run.VacancyId))
            .ToListAsync(ct);
        var ids = vacancies.Select(v => v.Id).ToList();
        var configs = await db.HhVacancySearches.Where(s => ids.Contains(s.VacancyId)).ToDictionaryAsync(s => s.VacancyId, ct);
        var queue = vacancies.Where(v => run.VacancyId == v.Id || (configs.GetValueOrDefault(v.Id)?.Enabled ?? true))
            .OrderByDescending(v => configs.GetValueOrDefault(v.Id)?.Priority ?? false)
            .ThenBy(v => configs.GetValueOrDefault(v.Id)?.LastRunAt ?? DateTimeOffset.MinValue)
            .ToList();
        run.Vacancies = queue.Count;
        run.HeartbeatAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var done = details.Select(d => d.VacancyId).ToHashSet();
        string? stopReason = null;
        var stoppedByHr = false;
        foreach (var vacancy in queue.Where(v => !done.Contains(v.Id)))
        {
            if (await db.HhSearchRuns.AsNoTracking().Where(r => r.Id == run.Id).Select(r => r.StopRequested).FirstAsync(ct))
            {
                stoppedByHr = true;
                break;
            }

            var config = configs.GetValueOrDefault(vacancy.Id);
            if (config is null)
            {
                config = new HhVacancySearch { VacancyId = vacancy.Id };
                db.HhVacancySearches.Add(config);
                configs[vacancy.Id] = config;
            }

            var (result, stop) = await VacancyAsync(run, vacancy, config, settings, access, ct);
            details.Add(result);
            run.VacanciesDone++;
            run.Found += result.Found;
            run.New += result.New;
            run.Updated += result.Updated;
            run.FullResumes += result.Full;
            run.Errors += result.Status == nameof(HhVacancySearchStatus.Failed) || stop is not null ? 1 : 0;
            run.DetailsJson = JsonSerializer.Serialize(details, Json);
            run.HeartbeatAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            if (stop is not null)
            {
                stopReason = stop;
                break;
            }
        }

        var status = stoppedByHr ? HhSearchRunStatus.Stopped
            : stopReason is not null || (details.Count > 0 && details.All(d => d.Status == nameof(HhVacancySearchStatus.Failed))) ? HhSearchRunStatus.Failed
            : HhSearchRunStatus.Done;
        var summary = $"Вакансий {run.VacanciesDone} из {run.Vacancies}: найдено {run.Found}, новых людей {run.New}, обновлено {run.Updated}"
                      + (run.FullResumes > 0 ? $", полных резюме {run.FullResumes}" : string.Empty)
                      + (run.Errors > 0 ? $", ошибок {run.Errors}" : string.Empty) + "."
                      + (stoppedByHr ? " Остановлено HR." : stopReason is not null ? $" Остановлено: {stopReason}" : string.Empty);
        if (stopReason is not null)
        {
            await exceptions.RaiseAsync("hh", $"Поиск по базе резюме HH остановлен: {stopReason}", dedupKey: "hh:search", ct: ct);
        }

        await FinishAsync(run, settings, details, status, summary, ct);
        await NotifyAsync(run, settings, details, configs, ct);
        try
        {
            var purged = await store.PurgeAsync(ct);
            if (purged > 0)
            {
                logger.LogInformation("HH: удалено найденных по сроку хранения — {Count}", purged);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "HH: срок хранения найденных не применён");
        }
    }

    /// <summary>Поиск по одной вакансии. Возвращает итог и причину остановки всего запуска (нет услуги, лимит, пауза HH) или null.</summary>
    private async Task<(HhRunVacancy Result, string? Stop)> VacancyAsync(HhSearchRun run, Vacancy vacancy, HhVacancySearch config, HhSearchSettings settings,
        HhAccessView? access, CancellationToken ct)
    {
        HhRunVacancy Result(string status, int found = 0, int fresh = 0, int updated = 0, int full = 0, string? error = null) =>
            new(vacancy.Id, vacancy.Code, vacancy.Title, status, found, fresh, updated, full, error);

        var query = await QueryAsync(vacancy, config, ct);
        config.LastRunAt = run.StartedAt;
        if (query is null)
        {
            (config.Status, config.LastError) = (HhVacancySearchStatus.Skipped, "Нет запроса поиска: у вакансии нет названия — задайте запрос вручную.");
            return (Result(nameof(HhVacancySearchStatus.Skipped), error: config.LastError), null);
        }

        // Новые и обновлённые с прошлого прохода (с запасом в час), но не старше срока свежести (07.12: по умолчанию 60 дней) и только те, кто ищет
        // работу (статусы из настроек) — «не ищет работу» и давно не обновлявшие резюме HH не отдаёт вовсе.
        var freshFrom = clock.GetUtcNow().AddDays(-settings.MaxResumeAgeDays);
        var since = config.SearchedUntil?.AddHours(-1) is { } last && last > freshFrom ? last : freshFrom;
        var statuses = HhResumeFreshness.Parse(settings.JobSearchStatuses);
        var permit = await store.PermitAsync(HhOperations.ResumeSearch, run.ActorId is not null, null, ct);
        HhPage<HhResumeData> page;
        try
        {
            page = await RetryAsync(() => hh.SearchResumesAsync(query with { DateFrom = since, JobSearchStatuses = statuses }, 0, settings.ResultsPerVacancy, permit,
                run.ActorId, ct), ct);
            run.Requests++;
        }
        catch (HhBlockedException ex)
        {
            (config.Status, config.LastError) = (HhVacancySearchStatus.Skipped, Cut(ex.Message, 1000));
            return (Result(nameof(HhVacancySearchStatus.Skipped), error: ex.Message), ex.Message);
        }
        catch (HhApiException ex)
        {
            run.Requests++;
            (config.Status, config.LastError) = (HhVacancySearchStatus.Failed, Cut(ex.Message, 1000));
            return (Result(nameof(HhVacancySearchStatus.Failed), error: ex.Message), HhOperations.IsBillingError(ex.Type, ex.Value) ? ex.Message : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var message = "HH не ответил (сеть) — попробуем в следующий раз.";
            (config.Status, config.LastError) = (HhVacancySearchStatus.Failed, message);
            return (Result(nameof(HhVacancySearchStatus.Failed), error: message), null);
        }

        int fresh = 0, updated = 0, full = 0;
        var forFull = new List<(Guid Row, string Url)>();
        for (var i = 0; i < page.Items.Count; i++)
        {
            var item = page.Items[i];
            // HH вернул всё же устаревшее или «не ищет работу» — не заводим (дата не указана — заводим: проверка будет при открытии контактов).
            if (store.Freshness(settings, item.UpdatedAt, item.JobSearchStatus).State is HhResumeFreshness.Stale or HhResumeFreshness.NotLooking)
            {
                continue;
            }

            var r = await store.UpsertFoundAsync(item, vacancy.Id, run.Id, i + 1, ct);
            fresh += r.NewProspect ? 1 : 0;
            updated += r.ResumeChanged ? 1 : 0;
            if (!item.Full && (r.NewMatch || r.ResumeChanged) && item.ApiUrl is { } url)
            {
                forFull.Add((r.ResumeRowId, url));
            }
        }

        // Полные резюме автоматически — только в пределах суточного числа «автоматически» и если доступ к просмотру найденных есть.
        if (settings.AutoFullResumesPerDay > 0 && access?.CanViewFound != false && forFull.Count > 0)
        {
            var view = await store.PermitAsync(HhOperations.ResumeViewFound, false, null, ct);
            foreach (var (row, url) in forFull)
            {
                try
                {
                    var resume = await RetryAsync(() => hh.FoundResumeAsync(url, view, run.ActorId, ct), ct);
                    run.Requests++;
                    await store.RecordFullAsync(row, resume, null, ct);
                    full++;
                }
                catch (HhBlockedException)
                {
                    break; // суточное число исчерпано или операция приостановлена — дальше не пробуем
                }
                catch (HhApiException ex)
                {
                    run.Requests++;
                    if (HhOperations.IsBillingError(ex.Type, ex.Value))
                    {
                        break;
                    }
                }
            }
        }

        // Отраслевой анализ по правилам — сразу и бесплатно (без AI): новые и изменившиеся соответствия получают процент, группу и допуск.
        await evaluator.EvaluateVacancyAsync(vacancy.Id, ct);

        // AI-оценка ждущих соответствий вакансии — в очередь (с разрешением на данные HH, в пределах чисел на запуск и в сутки).
        var queued = await analysis.QueueVacancyAsync(vacancy.Id, ct);
        run.Analyzed += queued;
        (config.Status, config.LastError, config.LastSuccessAt, config.SearchedUntil) = (HhVacancySearchStatus.Done, null, clock.GetUtcNow(), run.StartedAt);
        (config.LastFound, config.LastNew, config.LastUpdated, config.LastAnalyzed) = (page.Items.Count, fresh, updated, queued);
        return (Result(nameof(HhVacancySearchStatus.Done), page.Items.Count, fresh, updated, full), null);
    }

    /// <summary>
    /// Запрос вакансии: правленый HR — как есть; составленный по этой же версии описания — как есть; иначе — AI по описанию вакансии (данные HH в
    /// модель не уходят; один платный вызов на версию описания), не вышло (AI не настроен или ответ не годится) — по названию и городу.
    /// </summary>
    private async Task<HhResumeQuery?> QueryAsync(Vacancy vacancy, HhVacancySearch config, CancellationToken ct)
    {
        var hash = HhSearchRules.VacancyHash(vacancy);
        var saved = HhSearchRules.Query(config.QueryJson) is { } q && (config.QueryOrigin == "hr" || config.QuerySourceHash == hash) ? q : null;
        // Профиль компетенций от AI — тем же вызовом, что и запрос поиска (один платный вызов на версию описания вакансии).
        var needProfile = writers.Any() && await evaluator.NeedsAiProfileAsync(vacancy, config, ct);
        if (saved is not null && !needProfile)
        {
            return saved;
        }

        var area = saved is null ? await hh.AreaIdAsync(vacancy.City, ct) : null;
        HhResumeQuery? query = null;
        var origin = "rules";
        if (writers.FirstOrDefault() is { } writer)
        {
            try
            {
                var department = await db.Departments.AsNoTracking().Where(d => d.Id == vacancy.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
                var draft = await writer.WriteAsync(HhMatchRules.Brief(vacancy, department), ct);
                if (draft.Profile is { } profile)
                {
                    await evaluator.SaveAiProfileAsync(vacancy, profile, ct);
                }
                else if (needProfile)
                {
                    await evaluator.MarkAiProfileTriedAsync(vacancy, ct);
                }

                if (saved is not null)
                {
                    return saved;
                }

                if (HhMatchRules.AiQuery(draft, area) is { } ai)
                {
                    (query, origin) = (HhSearchRules.ValidQuery(ai), "ai");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogInformation("HH: AI-запрос поиска для {Vacancy} не составлен — по названию ({Error})", vacancy.Code, ex.Message);
                if (needProfile)
                {
                    await evaluator.MarkAiProfileTriedAsync(vacancy, ct); // без повторных платных вызовов каждый час; повтор — кнопкой HR
                }
            }
        }

        if (saved is not null)
        {
            return saved; // AI-профиль не составился — запрос остаётся прежним
        }

        query ??= HhSearchRules.RulesQuery(vacancy.Title, area);
        if (query is not null)
        {
            (config.QueryJson, config.QueryOrigin, config.QuerySourceHash, config.QueryBuiltAt) = (HhSearchRules.QueryJson(query), origin, hash, clock.GetUtcNow());
        }

        return query;
    }

    /// <summary>Временная ошибка HH (5xx, обрыв, таймаут) — до двух повторов с паузой; остальное — сразу наверх.</summary>
    private static async Task<T> RetryAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await call();
            }
            catch (Exception ex) when (attempt < RetryDelays.Length && Transient(ex, ct))
            {
                await Task.Delay(RetryDelays[attempt], ct);
            }
        }
    }

    private static bool Transient(Exception ex, CancellationToken ct) => ex switch
    {
        HhApiException api => api.Status >= 500,
        HttpRequestException => true,
        TaskCanceledException => !ct.IsCancellationRequested,
        _ => false,
    };

    private async Task FinishAsync(HhSearchRun run, HhSearchSettings settings, List<HhRunVacancy> details, HhSearchRunStatus status, string message, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        (run.Status, run.FinishedAt, run.Message, run.DetailsJson) = (status, now, Cut(message, 1000), JsonSerializer.Serialize(details, Json));
        settings.LastRunAt = run.StartedAt;
        if (status == HhSearchRunStatus.Done)
        {
            settings.LastSuccessAt = now;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("HH: поиск по базе резюме ({Trigger}) — {Status}: {Message}", run.Trigger, status, message);
    }

    /// <summary>
    /// Уведомления HR (колокольчик и push): найдены новые люди — сводкой по вакансиям; по приоритетной вакансии — отдельно; ещё одно резюме уже
    /// найденного человека — строкой в сводке (карточка та же). Уведомления ведут в раздел «HeadHunter AI Search» с фильтром.
    /// </summary>
    private async Task NotifyAsync(HhSearchRun run, HhSearchSettings settings, List<HhRunVacancy> details, Dictionary<Guid, HhVacancySearch> configs, CancellationToken ct)
    {
        var withNew = details.Where(d => d.New > 0).ToList();
        if (!settings.NotifyNew || withNew.Count == 0)
        {
            return;
        }

        var users = await ((IAppDbContext)db).ActiveUsersWithAsync(Permissions.HrRecruitmentManage, ct);
        var body = string.Join("\n", withNew.Select(d => $"{d.Title} — {d.New}"));
        var link = withNew.Count == 1 ? $"/hr/recruitment/hh-search?vacancy={withNew[0].VacancyId}" : "/hr/recruitment/hh-search?status=new";
        foreach (var user in users)
        {
            notifier.Notify(user, UserNotificationKind.RecruitmentAlert, $"HH: найдено новых кандидатов — {run.New}", body, link, clock.GetUtcNow());
            foreach (var d in withNew.Where(d => configs.GetValueOrDefault(d.VacancyId)?.Priority == true))
            {
                notifier.Notify(user, UserNotificationKind.RecruitmentAlert, $"HH: новые кандидаты по приоритетной вакансии «{d.Title}»",
                    $"{d.Title} — новых {d.New}", $"/hr/recruitment/hh-search?vacancy={d.VacancyId}", clock.GetUtcNow());
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static List<HhRunVacancy> Details(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<HhRunVacancy>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static HhSearchRunView View(HhSearchRun r) => new(r.Id, r.Trigger, r.ActorId, r.VacancyId, r.Status.ToString(), r.StartedAt, r.FinishedAt, r.StopRequested,
        r.Vacancies, r.VacanciesDone, r.Requests, r.Found, r.New, r.Updated, r.Analyzed, r.FullResumes, r.Errors, r.Message, Details(r.DetailsJson));

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

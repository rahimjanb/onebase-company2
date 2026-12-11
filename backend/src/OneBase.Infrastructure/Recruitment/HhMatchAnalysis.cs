using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Recruitment.Jobs;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Work;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>
/// AI-оценка соответствий «HeadHunter AI Search» (этап 5): постановка в очередь после прохода поиска (ждущие оценки по месту в выдаче, не больше
/// «AI-анализов на вакансию за запуск» и остатка суточного числа), кнопкой HR («Проанализировать», «Оценить для другой вакансии»). Резюме,
/// полученные через API HH, уходят в AI только с разрешением (флаг «Передавать AI резюме, полученные через API HH» — соглашение HH, п. 4.6):
/// без него оценки помечаются «пропущено» с причиной, AI не вызывается.
/// </summary>
public sealed class HhMatchAnalysis(OneBaseDbContext db, RecruitmentJobQueue jobs, HhSearchStore store, IAuditLogger audit, TimeProvider clock)
{
    public const string NoConsent =
        "AI-анализ выключен: нет разрешения передавать AI резюме, полученные через API HH (HH.uz → «Передавать AI резюме, полученные через API HH»).";

    public const string DailyLimit = "Суточное число AI-анализов исчерпано — оценим при следующем поиске или кнопкой завтра.";

    public Task<bool> AllowedAsync(CancellationToken ct) => db.HhConnections.AsNoTracking().Where(c => c.Id == 1).Select(c => c.AiOnHhData).FirstOrDefaultAsync(ct);

    /// <summary>AI-анализов за последние сутки: выполненные (кроме пересчёта по весам) и стоящие в очереди.</summary>
    public async Task<int> UsedTodayAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddDays(-1);
        var done = await db.HhMatchScores.CountAsync(s => s.CreatedAt >= since && s.Model != null && s.Model != HhSearchStore.WeightsModel
                                                          && s.Model != HhMatchEvaluator.EngineModel, ct);
        var queued = await db.RecruitmentJobs.CountAsync(j => j.Queue == RecruitmentQueues.HhMatch
                                                              && (j.Status == RecruitmentJobStatus.Pending || j.Status == RecruitmentJobStatus.Running), ct);
        return done + queued;
    }

    /// <summary>
    /// После прохода поиска по вакансии: ждущие оценки — в очередь (по месту в выдаче). Пропущенные раньше из-за отсутствия разрешения —
    /// тоже, если разрешение уже дали. Возвращает, сколько поставлено.
    /// </summary>
    public async Task<int> QueueVacancyAsync(Guid vacancyId, CancellationToken ct)
    {
        var pending = db.HhMatches.Where(m => m.VacancyId == vacancyId && m.AnalysisStatus == HhAnalysisStatus.Pending);
        if (!await AllowedAsync(ct))
        {
            await pending.ExecuteUpdateAsync(u => u.SetProperty(m => m.AnalysisStatus, HhAnalysisStatus.Skipped).SetProperty(m => m.AnalysisNote, NoConsent), ct);
            return 0;
        }

        var waiting = db.HhMatches.Where(m => m.VacancyId == vacancyId
                                              && (m.AnalysisStatus == HhAnalysisStatus.Pending || (m.AnalysisStatus == HhAnalysisStatus.Skipped && m.AnalysisNote == NoConsent)));
        var settings = await store.SettingsAsync(ct);
        var left = Math.Min(settings.AiPerVacancyRun, settings.AiPerDay - await UsedTodayAsync(ct));
        var ids = left <= 0 ? [] : await waiting.OrderBy(m => m.SearchRank ?? int.MaxValue).ThenBy(m => m.FirstFoundAt).Select(m => m.Id).Take(left).ToListAsync(ct);
        var queued = 0;
        foreach (var id in ids)
        {
            queued += await jobs.EnqueueAsync(RecruitmentQueues.HhMatch, $"hhmatch:{id}", id, ct: ct) ? 1 : 0;
        }

        await db.HhMatches.Where(m => ids.Contains(m.Id))
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.AnalysisStatus, HhAnalysisStatus.Pending).SetProperty(m => m.AnalysisNote, "В очереди на AI-анализ."), ct);
        if (left <= 0 || settings.AiPerDay - await UsedTodayAsync(ct) <= 0)
        {
            await pending.Where(m => !ids.Contains(m.Id)).ExecuteUpdateAsync(u => u.SetProperty(m => m.AnalysisNote, DailyLimit), ct);
        }

        return queued;
    }

    /// <summary>«Проанализировать» / «Пересчитать» (кнопка HR): вне числа на запуск, в пределах суточного числа и с разрешением.</summary>
    public async Task QueueMatchAsync(Guid matchId, Guid actorId, CancellationToken ct)
    {
        var match = await db.HhMatches.FirstOrDefaultAsync(m => m.Id == matchId, ct) ?? throw new FieldNotFoundException("Соответствие не найдено.");
        if (!await AllowedAsync(ct))
        {
            throw new FieldValidationException(NoConsent);
        }

        var settings = await store.SettingsAsync(ct);
        if (await UsedTodayAsync(ct) >= settings.AiPerDay)
        {
            throw new FieldValidationException($"{DailyLimit} Сейчас — {settings.AiPerDay} в сутки (меняется в настройках поиска HH).");
        }

        // Повторная оценка того же резюме по тем же весам — сознательный выбор HR: отпечаток сбрасывается, чтобы задание не пропустило её.
        (match.AnalysisStatus, match.AnalysisNote, match.AnalyzedHash) = (HhAnalysisStatus.Pending, "В очереди на AI-анализ.", null);
        await db.SaveChangesAsync(ct);
        await jobs.EnqueueAsync(RecruitmentQueues.HhMatch, $"hhmatch:{matchId}", matchId, ct: ct);
        store.Event(match.ProspectId, "analysis_requested", actorId, match.VacancyId, match.Id, "HR запросил AI-оценку.");
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, actorId.ToString(), "recruitment.hh_search.analyze", nameof(HhMatch), matchId.ToString(), null, ct);
    }

    /// <summary>
    /// «Оценить для другой вакансии»: соответствие человека выбранной открытой вакансии (резюме — последнее найденное) и AI-оценка. Уже есть —
    /// то же соответствие (оценка — если её ещё нет).
    /// </summary>
    public async Task<Guid> AddVacancyAsync(Guid prospectId, Guid vacancyId, Guid actorId, CancellationToken ct)
    {
        if (!await db.Vacancies.AnyAsync(v => v.Id == vacancyId && v.Status == VacancyStatus.Open, ct))
        {
            throw new FieldValidationException("Оценить можно только для открытой вакансии.");
        }

        var resume = await db.HhProspectResumes.AsNoTracking().Where(r => r.ProspectId == prospectId).OrderByDescending(r => r.LastSeenAt).FirstOrDefaultAsync(ct)
                     ?? throw new FieldNotFoundException("Найденный кандидат не найден.");
        var match = await db.HhMatches.FirstOrDefaultAsync(m => m.ProspectId == prospectId && m.VacancyId == vacancyId, ct);
        if (match is null)
        {
            var now = clock.GetUtcNow();
            match = new HhMatch { ProspectId = prospectId, ResumeRowId = resume.Id, VacancyId = vacancyId, FirstFoundAt = now, LastSeenAt = now };
            db.HhMatches.Add(match);
            store.Event(prospectId, "vacancy_added", actorId, vacancyId, match.Id, "HR добавил вакансию для оценки.");
            await db.SaveChangesAsync(ct);
        }

        if (match.AnalysisStatus != HhAnalysisStatus.Done)
        {
            await QueueMatchAsync(match.Id, actorId, ct);
        }

        return match.Id;
    }
}

/// <summary>
/// Очередь hr.hh.analyze: AI-оценка одного соответствия. Разрешения на передачу резюме HH нет — «пропущено» без вызова AI; оценка того же резюме
/// по тем же весам уже есть — ничего; иначе — модель, итог на сервере (<see cref="HhMatchRules.Score"/>), новая версия в истории; процент от
/// порога уведомлений — HR (один раз на соответствие). Ошибка после последней попытки — «AI-анализ не выполнен» с причиной.
/// </summary>
public sealed class HhMatchAnalysisJob(
    OneBaseDbContext db,
    HhSearchStore store,
    HhMatchEvaluator evaluator,
    IEnumerable<IHhMatchAnalyzer> analyzers,
    UserNotifier notifier,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<HhMatchAnalysisJob> logger) : IRecruitmentJobHandler
{
    public string Queue => RecruitmentQueues.HhMatch;

    public async Task RunAsync(RecruitmentJob job, CancellationToken ct)
    {
        var match = await db.HhMatches.FirstOrDefaultAsync(m => m.Id == job.RelatedId, ct);
        if (match is null)
        {
            return; // данные человека удалены
        }

        if (!await db.HhConnections.AsNoTracking().Where(c => c.Id == 1).Select(c => c.AiOnHhData).FirstOrDefaultAsync(ct))
        {
            (match.AnalysisStatus, match.AnalysisNote) = (HhAnalysisStatus.Skipped, HhMatchAnalysis.NoConsent);
            await db.SaveChangesAsync(ct);
            return;
        }

        var resume = await db.HhProspectResumes.AsNoTracking().FirstAsync(r => r.Id == match.ResumeRowId, ct);
        var data = HhSearchRules.FromDataJson(resume.DataJson) ?? throw new RecruitmentJobFailure("Резюме не читается — найдите кандидата заново.");
        var vacancy = await db.Vacancies.AsNoTracking().Include(v => v.Department).FirstAsync(v => v.Id == match.VacancyId, ct);
        var weights = HhSearchRules.Weights((await store.VacancySearchAsync(vacancy.Id, ct)).WeightsJson);
        var hash = HhSearchRules.AnalysisHash(resume.DataHash, weights);
        if (match.AnalysisStatus == HhAnalysisStatus.Done && match.AnalyzedHash == hash)
        {
            return;
        }

        var analyzer = analyzers.FirstOrDefault() ?? throw new RecruitmentJobFailure("AI не подключён — соответствие не оценено.");
        var (text, hidden) = HhMatchRules.ResumeText(data);
        var brief = HhMatchRules.Brief(vacancy, vacancy.Department?.Name);
        var draft = await analyzer.AnalyzeAsync(new HhMatchRequest(brief, weights, text, data.Full, data.Jobs.Count), ct);
        var score = HhMatchRules.Score(draft, weights, text, hidden, data, brief, clock.GetUtcNow());
        await store.RecordScoreAsync(match, score, draft.Summary, draft.Model, hash, weights, ct);
        // Итог — по отраслевому анализу (AI-разбор + профиль вакансии и кандидата); он же записывается в эту версию истории.
        await evaluator.ApplyAsync(match, ct);
        await audit.LogAsync(ActorType.System, "recruitment", "recruitment.hh_search.analyzed", nameof(HhMatch), match.Id.ToString(),
            new { aiScore = score.Score, match.Score, match.MatchGroup, match.Eligibility, score.Completeness, score.Unconfirmed, full = data.Full, draft.Model,
                draft.InputTokens, draft.OutputTokens, hidden }, ct);
        await NotifyAsync(match, vacancy, score with { Score = match.Score ?? score.Score }, draft.Summary, ct);
    }

    public async Task OnFailedAsync(RecruitmentJob job, string error, CancellationToken ct)
    {
        await db.HhMatches.Where(m => m.Id == job.RelatedId).ExecuteUpdateAsync(u => u.SetProperty(m => m.AnalysisStatus, HhAnalysisStatus.Failed)
            .SetProperty(m => m.AnalysisNote, Cut($"AI-анализ не выполнен: {error}", 1000)), ct);
        logger.LogWarning("HH: AI-оценка соответствия {Match} не выполнена — {Error}", job.RelatedId, error);
    }

    /// <summary>«Кандидат 90%+» (порог — в настройках): HR с правом «Подбор: управление», один раз на соответствие; ссылка — карточка кандидата.</summary>
    private async Task NotifyAsync(HhMatch match, Vacancy vacancy, HhScore score, string? summary, CancellationToken ct)
    {
        var settings = await store.SettingsAsync(ct);
        // Не уведомлять о кандидатах с низким соответствием или нерелевантной отраслью, даже если процент AI высокий.
        if (score.Score < settings.NotifyMinScore || match.Eligibility is ContactUnlockEligibility.NotEligible
            || await db.HhProspectEvents.AnyAsync(e => e.MatchId == match.Id && e.Kind == "notified", ct))
        {
            return;
        }

        var priority = (await store.VacancySearchAsync(vacancy.Id, ct)).Priority;
        var prospect = await db.HhProspects.AsNoTracking().FirstAsync(p => p.Id == match.ProspectId, ct);
        var title = $"HH: {(priority ? "приоритетная вакансия — " : string.Empty)}кандидат {score.Score}% — {vacancy.Title}";
        var facts = string.Join(", ", new[]
        {
            prospect.Title, prospect.Area, prospect.ExperienceMonths is { } m ? $"стаж {m / 12} г. {m % 12} мес." : null,
            score.Details.Full ? null : "предварительно — по краткому резюме",
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var body = string.IsNullOrWhiteSpace(summary) ? facts : $"{facts}. {summary}";
        var link = $"/hr/recruitment/hh-search/{match.ProspectId}?vacancy={vacancy.Id}";
        foreach (var user in await ((IAppDbContext)db).ActiveUsersWithAsync(Permissions.HrRecruitmentManage, ct))
        {
            notifier.Notify(user, UserNotificationKind.RecruitmentAlert, title, body, link, clock.GetUtcNow());
        }

        store.Event(match.ProspectId, "notified", null, vacancy.Id, match.Id, $"HR уведомлён: соответствие {score.Score}%.");
        await db.SaveChangesAsync(ct);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Recruitment.Screening;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>Ручная проверка HR: approve — допустить к открытию контакта (только из «нужна проверка HR»), reject — не подходит, reset — снять решение.</summary>
public sealed record HhEligibilityInput(string Decision, string? Note);

public sealed record HhFeedbackGroup(string Group, string Label, int Total, int Shortlisted, int Rejected, int Added, int Interview, int Offer, int Hired);

public sealed record HhFeedbackCount(string Code, string Label, int Count);

/// <summary>Обратная связь HR по оценкам: решения по группам, причины отказов, допуск, исходы подбора и подсказки (правила сами не меняются).</summary>
public sealed record HhFeedbackView(Guid? VacancyId, IReadOnlyList<HhFeedbackGroup> Groups, IReadOnlyList<HhFeedbackCount> Reasons,
    IReadOnlyList<HhFeedbackCount> Eligibility, IReadOnlyList<MatchReason> Suggestions);

/// <summary>
/// Отраслевой анализ «HeadHunter AI Search» в базе: профиль компетенций вакансии (по правилам — сразу, AI — при поиске, правка HR — навсегда),
/// оценка каждого соответствия по <see cref="AdvancedMatching"/> (без вызова AI: бесплатно и сразу после поиска, загрузки полного резюме, AI-разбора,
/// открытия контактов, смены профиля или порогов), история версий и причина допуска, ручная проверка HR, обратная связь. Пересчёт — только если
/// изменились входные данные (отпечаток EvaluatedHash), так что повторный поиск не плодит версий.
/// </summary>
public sealed class HhMatchEvaluator(OneBaseDbContext db, HhSearchStore store, IAuditLogger audit, TimeProvider clock, ILogger<HhMatchEvaluator> logger)
{
    /// <summary>Модель в истории оценок для пересчёта правилами (без AI).</summary>
    public const string EngineModel = "engine";

    private sealed record VacancyCtx(Vacancy Vacancy, HhVacancyBrief Brief, VacancyCompetencyProfile Profile, MatchThresholds Thresholds, string ProfileHash);

    private readonly Dictionary<Guid, VacancyCtx> _vacancies = [];
    private CompanyProfile? _company;

    private async Task<CompanyProfile> CompanyAsync(CancellationToken ct) =>
        _company ??= CompetencyProfiles.CompanyFromJson((await store.SettingsAsync(ct)).CompanyProfileJson);

    /// <summary>Отпечаток источника профиля: текст вакансии и профиль компании.</summary>
    public static string ProfileSourceHash(Vacancy v, CompanyProfile company) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{HhSearchRules.VacancyHash(v)}|{CompetencyProfiles.Json(company)}")));

    /// <summary>Строка поиска по вакансии (создаётся, если её ещё нет).</summary>
    private async Task<HhVacancySearch> ConfigRowAsync(Guid vacancyId, CancellationToken ct)
    {
        // Сначала — среди отслеживаемых: поиск мог добавить строку и ещё не сохранить её (запрос к базе её не увидит).
        var row = db.HhVacancySearches.Local.FirstOrDefault(x => x.VacancyId == vacancyId)
                  ?? await db.HhVacancySearches.FirstOrDefaultAsync(x => x.VacancyId == vacancyId, ct);
        if (row is null)
        {
            row = new HhVacancySearch { VacancyId = vacancyId };
            db.HhVacancySearches.Add(row);
        }

        return row;
    }

    /// <summary>
    /// Профиль вакансии: правленый HR — как есть; составленный по этой же версии описания (правила или AI) — как есть; иначе — по правилам (AI-профиль
    /// пересоставит поиск или кнопка «Составить профиль AI»).
    /// </summary>
    public async Task<VacancyCompetencyProfile> ProfileAsync(Vacancy vacancy, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var row = await ConfigRowAsync(vacancy.Id, ct);
        var hash = ProfileSourceHash(vacancy, company);
        // Профиль по правилам, составленный прежней версией правил, — составить заново (бесплатно); AI и HR — как есть.
        var byRules = row.ProfileOrigin is CompetencyProfiles.FromRules or CompetencyProfiles.FromAuto;
        if (CompetencyProfiles.VacancyFromJson(row.ProfileJson) is { } saved
            && (row.ProfileOrigin == CompetencyProfiles.FromHr || (row.ProfileSourceHash == hash && (!byRules || saved.RulesVersion == AdvancedMatching.EngineVersion))))
        {
            return saved;
        }

        var department = await db.Departments.AsNoTracking().Where(d => d.Id == vacancy.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var profile = CompetencyProfiles.Vacancy(HhMatchRules.Brief(vacancy, department), company);
        // «AI пробовали» для этой версии описания — пометка сохраняется (без повторного платного вызова).
        var origin = row.ProfileOrigin == CompetencyProfiles.FromAuto && row.ProfileSourceHash == hash ? CompetencyProfiles.FromAuto : CompetencyProfiles.FromRules;
        (row.ProfileJson, row.ProfileOrigin, row.ProfileSourceHash, row.ProfileBuiltAt) = (CompetencyProfiles.Json(profile), origin, hash, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return profile;
    }

    /// <summary>Сохранить профиль, составленный AI по описанию вакансии (если HR его не правил).</summary>
    public async Task SaveAiProfileAsync(Vacancy vacancy, HhVacancyProfileDraft draft, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var row = await ConfigRowAsync(vacancy.Id, ct);
        if (row.ProfileOrigin == CompetencyProfiles.FromHr)
        {
            return;
        }

        var department = await db.Departments.AsNoTracking().Where(d => d.Id == vacancy.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var profile = CompetencyProfiles.WithAi(CompetencyProfiles.Vacancy(HhMatchRules.Brief(vacancy, department), company), draft);
        (row.ProfileJson, row.ProfileOrigin, row.ProfileSourceHash, row.ProfileBuiltAt) =
            (CompetencyProfiles.Json(profile), CompetencyProfiles.FromAi, ProfileSourceHash(vacancy, company), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        _vacancies.Remove(vacancy.Id);
    }

    /// <summary>
    /// Нужно ли составить AI-профиль: не правлен HR и для текущей версии описания AI ещё не пробовали (составлен AI или «AI пробовали» —
    /// не нужно: платный вызов — один раз на версию описания, повтор — кнопкой HR).
    /// </summary>
    public async Task<bool> NeedsAiProfileAsync(Vacancy vacancy, HhVacancySearch config, CancellationToken ct) =>
        config.ProfileOrigin != CompetencyProfiles.FromHr
        && (config.ProfileOrigin is not (CompetencyProfiles.FromAi or CompetencyProfiles.FromAuto)
            || config.ProfileSourceHash != ProfileSourceHash(vacancy, await CompanyAsync(ct)));

    /// <summary>AI для профиля этой версии описания пробовали, а профиля нет (ответ без профиля или ошибка) — профиль по правилам, без повторов.</summary>
    public async Task MarkAiProfileTriedAsync(Vacancy vacancy, CancellationToken ct)
    {
        var row = await ConfigRowAsync(vacancy.Id, ct);
        if (row.ProfileOrigin is CompetencyProfiles.FromHr or CompetencyProfiles.FromAi && row.ProfileSourceHash == ProfileSourceHash(vacancy, await CompanyAsync(ct)))
        {
            return;
        }

        await ProfileAsync(vacancy, ct); // профиль по правилам для текущей версии описания
        (row.ProfileOrigin, row.ProfileSourceHash) = (CompetencyProfiles.FromAuto, ProfileSourceHash(vacancy, await CompanyAsync(ct)));
        await db.SaveChangesAsync(ct);
    }

    private async Task<VacancyCtx?> VacancyAsync(Guid vacancyId, CancellationToken ct)
    {
        if (_vacancies.TryGetValue(vacancyId, out var cached))
        {
            return cached;
        }

        var vacancy = await db.Vacancies.AsNoTracking().Include(v => v.Department).FirstOrDefaultAsync(v => v.Id == vacancyId, ct);
        if (vacancy is null)
        {
            return null;
        }

        var profile = await ProfileAsync(vacancy, ct);
        var row = await ConfigRowAsync(vacancyId, ct);
        var thresholds = AdvancedMatching.Thresholds(row.ThresholdsJson);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CompetencyProfiles.Json(profile) + AdvancedMatching.ThresholdsJson(thresholds))));
        return _vacancies[vacancyId] = new VacancyCtx(vacancy, HhMatchRules.Brief(vacancy, vacancy.Department?.Name), profile, thresholds, hash);
    }

    /// <summary>
    /// Оценить соответствие. Последняя версия истории ещё без итога (только что записана AI-оценка или пересчёт по весам) — итог записывается в неё
    /// же; иначе новая версия — только если изменились процент, группа или допуск. Входные данные не изменились — ничего не делает (false).
    /// </summary>
    public async Task<bool> ApplyAsync(HhMatch match, CancellationToken ct)
    {
        var v = await VacancyAsync(match.VacancyId, ct);
        var resume = await db.HhProspectResumes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == match.ResumeRowId, ct);
        var data = HhSearchRules.FromDataJson(resume?.DataJson);
        if (v is null || resume is null || data is null)
        {
            return false;
        }

        var prospect = await db.HhProspects.AsNoTracking().Where(p => p.Id == match.ProspectId).Select(p => new { p.ContactsOpenedAt }).FirstAsync(ct);
        var ai = match.AnalysisStatus == HhAnalysisStatus.Done ? HhMatchRules.Details(match.DetailsJson) : null;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", resume.DataHash, ai is null ? "-" : match.AnalyzedHash ?? "?",
            match.AnalyzedAt?.UtcTicks, v.ProfileHash, prospect.ContactsOpenedAt is not null, match.EligibilityDecision, match.EligibilityDecisionAt?.UtcTicks,
            AdvancedMatching.EngineVersion))));
        var latest = match.AnalysisVersion == 0 ? null
            : await db.HhMatchScores.FirstOrDefaultAsync(s => s.MatchId == match.Id && s.Version == match.AnalysisVersion, ct);
        var unfinished = latest is { MatchGroup: null };
        if (!unfinished && match.EvaluatedHash == hash && match.EngineVersion == AdvancedMatching.EngineVersion)
        {
            return false;
        }

        var (text, _) = HhMatchRules.ResumeText(data);
        var now = clock.GetUtcNow();
        var candidate = CompetencyProfiles.Candidate(data, ai?.JobProfiles, ScreeningRules.NormalizeSource(text), now);
        var b = AdvancedMatching.Evaluate(new MatchInput(v.Profile, candidate, data, v.Brief, ai, v.Thresholds, prospect.ContactsOpenedAt is not null,
            match.EligibilityDecision, match.EligibilityDecisionNote, now));
        var changed = match.Score != b.Score || match.MatchGroup != b.Group || match.Eligibility != b.Eligibility;
        var eligibilityChanged = match.Eligibility != b.Eligibility;
        var breakdownJson = AdvancedMatching.Json(b);
        (match.Score, match.Category, match.MatchGroup, match.Eligibility, match.EligibilityReason) =
            (b.Score, HhSearchRules.Category(b.Score), b.Group, b.Eligibility, Cut(b.EligibilityReason.Text, 1000));
        (match.IndustryScore, match.Confidence, match.BreakdownJson, match.EvaluatedHash, match.EngineVersion, match.EvaluatedAt) =
            (b.IndustryMatch, b.Confidence, breakdownJson, hash, AdvancedMatching.EngineVersion, now);
        if (ai is null)
        {
            match.Basis = data.Full ? "full" : "short";
        }

        var weights = System.Text.Json.JsonSerializer.Serialize(v.Profile.Weights);
        if (unfinished && latest is { } version)
        {
            (version.Score, version.Category, version.MatchGroup, version.Eligibility, version.EligibilityReason) =
                (b.Score, match.Category, b.Group, b.Eligibility, match.EligibilityReason);
            (version.IndustryScore, version.Confidence, version.BreakdownJson) = (b.IndustryMatch, b.Confidence, breakdownJson);
        }
        else if (changed)
        {
            match.AnalysisVersion++;
            db.HhMatchScores.Add(new HhMatchScore
            {
                MatchId = match.Id, Version = match.AnalysisVersion, Score = b.Score, Completeness = match.Completeness ?? b.Confidence,
                Unconfirmed = match.Unconfirmed ?? b.Criteria.Count(c => c.State == "unknown"), Basis = match.Basis ?? "short", Category = match.Category,
                DetailsJson = match.DetailsJson, WeightsJson = Cut(weights, 300), Model = EngineModel, ResumeHash = resume.DataHash, MatchGroup = b.Group,
                Eligibility = b.Eligibility, EligibilityReason = match.EligibilityReason, IndustryScore = b.IndustryMatch, Confidence = b.Confidence,
                BreakdownJson = breakdownJson, CreatedAt = now,
            });
        }

        if (eligibilityChanged)
        {
            store.Event(match.ProspectId, "eligibility", null, match.VacancyId, match.Id,
                Cut($"Допуск к платным контактам: {ContactUnlockEligibility.Label(b.Eligibility)}. {b.EligibilityReason.Text}", 2000),
                new { b.Eligibility, b.Score, b.Group, b.Confidence, industry = b.IndustryMatch });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Параллельный запрос (два нажатия, окно и открытие) уже записал эту оценку — берём его результат.
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added && e.Entity is HhMatchScore or HhProspectEvent).ToList())
            {
                entry.State = EntityState.Detached;
            }

            await db.Entry(match).ReloadAsync(ct);
            return false;
        }
        if (changed)
        {
            await store.BestScoreAsync(match.ProspectId, ct);
        }

        return changed;
    }

    /// <summary>Оценить все соответствия вакансии (после поиска, смены профиля или порогов). Возвращает, сколько изменилось.</summary>
    public async Task<int> EvaluateVacancyAsync(Guid vacancyId, CancellationToken ct)
    {
        _vacancies.Remove(vacancyId);
        var changed = 0;
        foreach (var match in await db.HhMatches.Where(m => m.VacancyId == vacancyId).ToListAsync(ct))
        {
            changed += await ApplyAsync(match, ct) ? 1 : 0;
        }

        return changed;
    }

    /// <summary>Пересчитать соответствия всех открытых вакансий (изменился профиль компании).</summary>
    public async Task EvaluateOpenVacanciesAsync(CancellationToken ct)
    {
        _company = null;
        _vacancies.Clear();
        foreach (var id in await db.Vacancies.AsNoTracking().Where(v => v.Status == VacancyStatus.Open).Select(v => v.Id).ToListAsync(ct))
        {
            await EvaluateVacancyAsync(id, ct);
        }
    }

    /// <summary>
    /// «Составить профиль AI» (кнопка HR): один платный вызов по описанию вакансии (данные HH в модель не уходят); профиль, правленый HR, не
    /// заменяется. Затем — пересчёт соответствий вакансии по правилам.
    /// </summary>
    public async Task BuildAiProfileAsync(RecruitmentContext ctx, Guid vacancyId, IHhQueryWriter? writer, CancellationToken ct)
    {
        var vacancy = await db.Vacancies.AsNoTracking().Include(v => v.Department).FirstOrDefaultAsync(v => v.Id == vacancyId, ct)
                      ?? throw new FieldNotFoundException("Вакансия не найдена.");
        var row = await ConfigRowAsync(vacancyId, ct);
        if (row.ProfileOrigin == CompetencyProfiles.FromHr)
        {
            throw new FieldValidationException("Профиль правил HR — сначала верните автоматический профиль, затем составьте его AI.");
        }

        if (writer is null)
        {
            throw new FieldValidationException("AI не подключён («Настройки → AI») — профиль составлен по правилам из текста вакансии.");
        }

        var draft = await writer.WriteAsync(HhMatchRules.Brief(vacancy, vacancy.Department?.Name), ct);
        if (draft.Profile is not { } profile)
        {
            throw new FieldValidationException("AI не вернул профиль — остаётся профиль по правилам.");
        }

        await SaveAiProfileAsync(vacancy, profile, ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.profile_ai", nameof(HhVacancySearch), vacancyId.ToString(),
            new { draft.Model }, ct);
        await EvaluateVacancyAsync(vacancyId, ct);
    }

    /// <summary>Оценить все соответствия человека (загружено полное резюме, открыты контакты).</summary>
    public async Task EvaluateProspectAsync(Guid prospectId, CancellationToken ct)
    {
        foreach (var match in await db.HhMatches.Where(m => m.ProspectId == prospectId).ToListAsync(ct))
        {
            await ApplyAsync(match, ct);
        }
    }

    /// <summary>Досчитать соответствия, ещё не оценённые текущей версией правил (после обновления), — порциями. Возвращает, сколько обработано.</summary>
    public async Task<int> BackfillAsync(int take, CancellationToken ct)
    {
        var stale = await db.HhMatches.Where(m => m.EngineVersion != AdvancedMatching.EngineVersion || m.EvaluatedHash == null)
            .OrderBy(m => m.VacancyId).Take(take).ToListAsync(ct);
        foreach (var match in stale)
        {
            try
            {
                await ApplyAsync(match, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "HH: оценка соответствия {Match} по правилам не выполнена", match.Id);
                match.EngineVersion = AdvancedMatching.EngineVersion; // не повторять бесконечно; пересчитается при изменении данных
                await db.SaveChangesAsync(ct);
            }
        }

        return stale.Count;
    }

    // ---------- Ручная проверка HR ----------

    /// <summary>
    /// Решение HR о допуске к платному открытию контактов: «допустить» — только кандидата из «нужна проверка HR» (низкое соответствие и
    /// недостаточные данные так не допускаются: для них — полное резюме или отказ); «не подходит» — любого, кроме уже открытых; «снять решение».
    /// В истории — кто, когда и почему.
    /// </summary>
    public async Task<HhMatch> DecideAsync(RecruitmentContext ctx, Guid matchId, HhEligibilityInput input, CancellationToken ct)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Проверять кандидатов может HR (право «Подбор персонала: управление»).");
        }

        var match = await db.HhMatches.FirstOrDefaultAsync(m => m.Id == matchId, ct) ?? throw new FieldNotFoundException("Соответствие не найдено.");
        await ApplyAsync(match, ct);
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        switch (input.Decision)
        {
            case "approve":
                if (match.Eligibility != ContactUnlockEligibility.NeedsReview)
                {
                    throw new FieldValidationException(match.Eligibility switch
                    {
                        ContactUnlockEligibility.Eligible => "Кандидат уже допущен к открытию контакта.",
                        ContactUnlockEligibility.InsufficientData => "Данных недостаточно: загрузите полное резюме — оценка обновится. Допустить вслепую нельзя.",
                        ContactUnlockEligibility.AlreadyUnlocked => "Контакт уже открыт.",
                        _ => "Низкое соответствие вакансии — платное открытие контакта не допускается.",
                    });
                }

                if (note is null)
                {
                    throw new FieldValidationException("Напишите, что проверили: решение о допуске сохраняется с причиной.");
                }

                break;
            case "reject":
                if (match.Eligibility == ContactUnlockEligibility.AlreadyUnlocked)
                {
                    throw new FieldValidationException("Контакт уже открыт — отметьте решение в карточке («Не подходит»).");
                }

                break;
            case "reset":
                break;
            default:
                throw new FieldValidationException("Решение — approve, reject или reset.");
        }

        var reset = input.Decision == "reset";
        match.EligibilityDecision = reset ? null : input.Decision;
        match.EligibilityDecisionById = reset ? null : ctx.UserId;
        match.EligibilityDecisionAt = reset ? null : clock.GetUtcNow();
        match.EligibilityDecisionNote = reset ? null : Cut(note, 1000);
        store.Event(match.ProspectId, "eligibility_review", ctx.UserId, match.VacancyId, match.Id, input.Decision switch
        {
            "approve" => $"HR проверил и допустил к открытию контакта: {note}",
            "reject" => $"HR проверил: не подходит{(note is null ? "." : $" — {note}")}",
            _ => "HR снял решение о допуске.",
        });
        await db.SaveChangesAsync(ct);
        await ApplyAsync(match, ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.eligibility", nameof(HhMatch), matchId.ToString(),
            new { input.Decision, note, match.Eligibility, match.Score }, ct);
        return match;
    }

    // ---------- Обратная связь ----------

    private static readonly Dictionary<string, string> ReasonLabels = new()
    {
        ["industry"] = "не та отрасль или модель продаж",
        ["skills"] = "не хватает навыков",
        ["experience"] = "мало опыта",
        ["management"] = "нет управленческого опыта",
        ["salary"] = "зарплатные ожидания",
        ["location"] = "город",
        ["other"] = "другое",
    };

    public static string ReasonLabel(string? code) => code is not null && ReasonLabels.TryGetValue(code, out var l) ? l : "без причины";

    public static bool KnownReason(string? code) => code is null || ReasonLabels.ContainsKey(code);

    /// <summary>
    /// Обратная связь HR: как HR решал по группам A–D, причины отказов, допуск, исходы подбора (собеседование, оффер, найм); подсказки — где правила
    /// и решения HR расходятся. Веса и критерии сами не меняются: менять их — решение HR в профиле вакансии.
    /// </summary>
    public async Task<HhFeedbackView> FeedbackAsync(RecruitmentContext ctx, Guid? vacancyId, CancellationToken ct)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }

        var rows = await db.HhMatches.AsNoTracking().Where(m => m.MatchGroup != null && (vacancyId == null || m.VacancyId == vacancyId))
            .GroupJoin(db.CandidateApplications.AsNoTracking(), m => m.ApplicationId, a => a.Id, (m, a) => new { m, a })
            .SelectMany(x => x.a.DefaultIfEmpty(), (x, a) => new { x.m.MatchGroup, x.m.Review, x.m.ReviewReason, x.m.Eligibility, Stage = (ApplicationStage?)a!.Stage })
            .ToListAsync(ct);
        var groups = new[] { "A", "B", "C", "D" }.Select(g =>
        {
            var xs = rows.Where(r => r.MatchGroup == g).ToList();
            return new HhFeedbackGroup(g, AdvancedMatching.GroupLabel(g), xs.Count, xs.Count(x => x.Review == HhMatchReview.Shortlisted),
                xs.Count(x => x.Review == HhMatchReview.Rejected), xs.Count(x => x.Review == HhMatchReview.Added),
                xs.Count(x => x.Stage == ApplicationStage.Interview), xs.Count(x => x.Stage == ApplicationStage.Offer), xs.Count(x => x.Stage == ApplicationStage.Hired));
        }).ToList();
        var reasons = rows.Where(r => r.Review == HhMatchReview.Rejected).GroupBy(r => r.ReviewReason ?? "none")
            .Select(g => new HhFeedbackCount(g.Key, ReasonLabel(g.Key == "none" ? null : g.Key), g.Count())).OrderByDescending(x => x.Count).ToList();
        var eligibility = rows.GroupBy(r => r.Eligibility ?? "none").Select(g => new HhFeedbackCount(g.Key, ContactUnlockEligibility.Label(g.Key), g.Count()))
            .OrderByDescending(x => x.Count).ToList();

        var tips = new List<MatchReason>();
        foreach (var g in groups.Where(g => g.Group is "A" or "B"))
        {
            var decided = g.Shortlisted + g.Rejected + g.Added;
            if (decided >= 5 && g.Rejected * 2 >= decided)
            {
                tips.Add(MatchReason.Of("В группе {group} HR отклонил {rejected} из {decided} — проверьте профиль вакансии (товары, каналы, обязанности) и пороги.",
                    ("group", g.Group), ("rejected", g.Rejected.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("decided", decided.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            }
        }

        var low = groups.Where(g => g.Group is "C" or "D").Sum(g => g.Added + g.Hired);
        if (low >= 2)
        {
            tips.Add(MatchReason.Of("HR взял в работу {n} кандидатов из групп C–D — возможно, пороги вакансии завышены или в профиле не хватает близких отраслей.",
                ("n", low.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        if (reasons.FirstOrDefault(r => r.Code != "none") is { Count: >= 3 } top)
        {
            tips.Add(MatchReason.Of("Частая причина отказа — «{reason}» ({n}). Уточните это требование в профиле вакансии.", ("reason", top.Label),
                ("n", top.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        return new HhFeedbackView(vacancyId, groups, reasons, eligibility, tips);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

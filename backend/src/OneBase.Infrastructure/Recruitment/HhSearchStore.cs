using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>Итог приёма найденного резюме: кто, какое резюме, какое соответствие; новый ли человек / соответствие; изменилось ли резюме; новое резюме известного человека.</summary>
public sealed record HhUpsertResult(Guid ProspectId, Guid ResumeRowId, Guid MatchId, bool NewProspect, bool NewMatch, bool ResumeChanged, bool AnotherResume,
    bool InBase, bool DoNotContact);

/// <summary>Настройки поиска для экрана: значения, критерии и веса по умолчанию, подключение HH, последняя проверка доступа, следующий запуск, идущий запуск.</summary>
public sealed record HhSearchSettingsView(
    bool Enabled,
    int IntervalMinutes,
    int MinScore,
    int ResultsPerVacancy,
    int SearchRequestsPerDay,
    int AutoFullResumesPerDay,
    int FullResumesPerDay,
    int ContactsPerDay,
    int AiPerVacancyRun,
    int AiPerDay,
    bool NotifyNew,
    int NotifyMinScore,
    int RetentionDays,
    DateTimeOffset? LastRunAt,
    DateTimeOffset? LastSuccessAt,
    DateTimeOffset? NextRunAt,
    bool Connected,
    bool HhEnabled,
    bool AiOnHhData,
    HhAccessView? Access,
    Guid? RunningId,
    IReadOnlyList<HhCriterion> Criteria,
    IReadOnlyDictionary<string, HhRange> Ranges,
    bool CanManage,
    CompanyProfile? Company = null,
    HhTaxonomyView? Taxonomy = null,
    int MaxResumeAgeDays = HhResumeFreshness.DefaultMaxAgeDays,
    IReadOnlyList<string>? JobSearchStatuses = null,
    IReadOnlyList<HhJobStatusOption>? JobSearchStatusOptions = null);

/// <summary>Поиск по открытой вакансии для экрана: участие, приоритет, веса, порог, запрос и откуда он, итог последнего прохода, сколько найдено.</summary>
public sealed record HhVacancySearchView(
    Guid VacancyId,
    string Code,
    string Title,
    string? City,
    bool Enabled,
    bool Priority,
    IReadOnlyDictionary<string, int> Weights,
    bool DefaultWeights,
    int? MinScore,
    HhResumeQuery? Query,
    string? QueryOrigin,
    DateTimeOffset? QueryBuiltAt,
    string Status,
    DateTimeOffset? LastRunAt,
    DateTimeOffset? LastSuccessAt,
    int LastFound,
    int LastNew,
    int LastUpdated,
    string? LastError,
    int Matches,
    VacancyCompetencyProfile? Profile = null,
    string? ProfileOrigin = null,
    DateTimeOffset? ProfileBuiltAt = null,
    MatchThresholds? Thresholds = null,
    bool DefaultThresholds = true);

/// <summary>ФИО и контакты найденного человека после платного открытия (хранятся зашифрованными).</summary>
public sealed record HhProspectContacts(string? FirstName, string? LastName, string? MiddleName, IReadOnlyList<HhContactItem> Contacts, IReadOnlyList<string> Sites)
{
    public string? FullName => string.Join(' ', new[] { LastName, FirstName, MiddleName }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } n ? n : null;
}

/// <summary>
/// Хранилище «HeadHunter AI Search» (этап 3): настройки поиска и разрешения на расход по ним, поиск по вакансии (запрос, веса, порог), приём
/// найденного резюме без дублей (один человек — одна запись: тот же владелец резюме HH — тот же человек; то же резюме — та же строка; на
/// вакансию — одно соответствие), полное резюме, зашифрованные контакты, история и срок хранения. Найденный человек — не кандидат OneBase:
/// если его резюме HH уже есть в общей базе (CandidateSources «hh»), запись лишь ссылается на кандидата.
/// </summary>
public sealed class HhSearchStore(OneBaseDbContext db, IDataProtectionProvider protection, IAuditLogger audit, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector _contacts = protection.CreateProtector(ProtectionPurposes.HhContacts);

    private static void Manage(RecruitmentContext ctx)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Поиск HH настраивает HR (право «Подбор персонала: управление»).");
        }
    }

    // ---------- Настройки ----------

    public async Task<HhSearchSettings> SettingsAsync(CancellationToken ct)
    {
        var row = await db.HhSearchSettings.FirstOrDefaultAsync(s => s.Id == 1, ct);
        if (row is not null)
        {
            return row;
        }

        row = new HhSearchSettings();
        db.HhSearchSettings.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // строку одновременно создал другой запрос
            db.Entry(row).State = EntityState.Detached;
            row = await db.HhSearchSettings.FirstAsync(s => s.Id == 1, ct);
        }

        return row;
    }

    public async Task<HhSearchSettings> SaveSettingsAsync(RecruitmentContext ctx, HhSearchSettingsInput input, CancellationToken ct)
    {
        Manage(ctx);
        var row = await SettingsAsync(ct);
        int Pick(int? value, int current, string name, string label) => value is { } v ? HhSearchRules.InRange(name, v, label) : current;
        row.Enabled = input.Enabled ?? row.Enabled;
        row.IntervalMinutes = Pick(input.IntervalMinutes, row.IntervalMinutes, "intervalMinutes", "Интервал поиска, минут");
        row.MinScore = Pick(input.MinScore, row.MinScore, "minScore", "Минимальный процент соответствия");
        row.ResultsPerVacancy = Pick(input.ResultsPerVacancy, row.ResultsPerVacancy, "resultsPerVacancy", "Резюме на вакансию за запуск");
        row.SearchRequestsPerDay = Pick(input.SearchRequestsPerDay, row.SearchRequestsPerDay, "searchRequestsPerDay", "Запросов поиска в сутки");
        row.FullResumesPerDay = Pick(input.FullResumesPerDay, row.FullResumesPerDay, "fullResumesPerDay", "Полных резюме в сутки");
        row.AutoFullResumesPerDay = Pick(input.AutoFullResumesPerDay, row.AutoFullResumesPerDay, "autoFullResumesPerDay", "Полных резюме в сутки автоматически");
        row.ContactsPerDay = Pick(input.ContactsPerDay, row.ContactsPerDay, "contactsPerDay", "Платных открытий контактов в сутки");
        row.AiPerVacancyRun = Pick(input.AiPerVacancyRun, row.AiPerVacancyRun, "aiPerVacancyRun", "AI-анализов на вакансию за запуск");
        row.AiPerDay = Pick(input.AiPerDay, row.AiPerDay, "aiPerDay", "AI-анализов в сутки");
        row.NotifyNew = input.NotifyNew ?? row.NotifyNew;
        row.NotifyMinScore = Pick(input.NotifyMinScore, row.NotifyMinScore, "notifyMinScore", "Уведомлять о кандидатах от, %");
        row.RetentionDays = Pick(input.RetentionDays, row.RetentionDays, "retentionDays", "Хранить найденных, дней");
        var (ageBefore, statusesBefore) = (row.MaxResumeAgeDays, HhResumeFreshness.Parse(row.JobSearchStatuses));
        row.MaxResumeAgeDays = Pick(input.MaxResumeAgeDays, row.MaxResumeAgeDays, "maxResumeAgeDays", "Резюме обновлено не позже, дней");
        if (input.JobSearchStatuses is not null)
        {
            row.JobSearchStatuses = HhResumeFreshness.Normalize(input.JobSearchStatuses);
        }

        // Окно поиска шире (срок больше или добавлен статус) — следующий проход ищет заново по всему окну, а не только новое с прошлого раза.
        if (row.MaxResumeAgeDays > ageBefore || HhResumeFreshness.Parse(row.JobSearchStatuses).Except(statusesBefore).Any())
        {
            await db.HhVacancySearches.Where(v => v.SearchedUntil != null).ExecuteUpdateAsync(u => u.SetProperty(v => v.SearchedUntil, (DateTimeOffset?)null), ct);
        }
        if (row.AutoFullResumesPerDay > row.FullResumesPerDay)
        {
            throw new FieldValidationException("Полных резюме автоматически — не больше, чем всего в сутки.");
        }

        if (input.CompanyProducts is not null || input.CompanyChannels is not null || input.CompanyModel is not null)
        {
            var current = CompetencyProfiles.CompanyFromJson(row.CompanyProfileJson);
            var company = CompetencyProfiles.Company(input.CompanyProducts ?? current.Products, input.CompanyChannels ?? current.Channels,
                input.CompanyModel ?? current.Model);
            row.CompanyProfileJson = company.IsEmpty ? null : CompetencyProfiles.Json(company);
        }

        row.UpdatedAt = clock.GetUtcNow();
        row.UpdatedById = ctx.UserId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.settings", nameof(HhSearchSettings), "1", new
        {
            row.Enabled, row.IntervalMinutes, row.MinScore, row.ResultsPerVacancy, row.SearchRequestsPerDay, row.AutoFullResumesPerDay, row.FullResumesPerDay,
            row.ContactsPerDay, row.AiPerVacancyRun, row.AiPerDay, row.NotifyNew, row.NotifyMinScore, row.RetentionDays, row.CompanyProfileJson,
            row.MaxResumeAgeDays, row.JobSearchStatuses,
        }, ct);
        return row;
    }

    /// <summary>
    /// Разрешение OneBase на расход по настройкам: поиск — запросов в сутки; полное резюме — всего в сутки, автоматически — своё число; контакты —
    /// в сутки и только с записью подтверждения. Quota Guard считает вызовы операции за 24 часа по журналу (автоматические и кнопкой HR вместе).
    /// </summary>
    /// <summary>Свежесть резюме по настройкам поиска: сейчас, срок в днях и допущенные статусы поиска работы.</summary>
    public HhFreshness Freshness(HhSearchSettings s, DateTimeOffset? updatedAt, string? status) =>
        HhResumeFreshness.Check(updatedAt, status, clock.GetUtcNow(), s.MaxResumeAgeDays, HhResumeFreshness.Parse(s.JobSearchStatuses));

    public async Task<HhSpendPermit> PermitAsync(string operation, bool manual, Guid? confirmationId, CancellationToken ct)
    {
        var s = await SettingsAsync(ct);
        return operation switch
        {
            HhOperations.ResumeSearch => new HhSpendPermit(operation, s.SearchRequestsPerDay),
            HhOperations.ResumeViewFound => new HhSpendPermit(operation, manual ? s.FullResumesPerDay : Math.Min(s.AutoFullResumesPerDay, s.FullResumesPerDay)),
            HhOperations.Contacts => new HhSpendPermit(operation, manual ? s.ContactsPerDay : 0, confirmationId),
            _ => new HhSpendPermit(operation, 0),
        };
    }

    public async Task<HhSearchSettingsView> SettingsViewAsync(RecruitmentContext ctx, CancellationToken ct)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }

        var s = await SettingsAsync(ct);
        var c = await db.HhConnections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        var connected = c is { ProtectedAccessToken: not null, EmployerId: not null };
        var running = await db.HhSearchRuns.AsNoTracking().Where(r => r.Status == HhSearchRunStatus.Running).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        DateTimeOffset? next = s.Enabled && connected && c!.Enabled ? s.LastRunAt?.AddMinutes(s.IntervalMinutes) ?? clock.GetUtcNow() : null;
        return new HhSearchSettingsView(s.Enabled, s.IntervalMinutes, s.MinScore, s.ResultsPerVacancy, s.SearchRequestsPerDay, s.AutoFullResumesPerDay,
            s.FullResumesPerDay, s.ContactsPerDay, s.AiPerVacancyRun, s.AiPerDay, s.NotifyNew, s.NotifyMinScore, s.RetentionDays, s.LastRunAt, s.LastSuccessAt, next,
            connected, c?.Enabled ?? false, c?.AiOnHhData ?? false, HhService.CachedAccess(s), running, HhSearchRules.Criteria, HhSearchRules.Ranges, ctx.CanManage,
            CompetencyProfiles.CompanyFromJson(s.CompanyProfileJson), HhTaxonomyView.Instance, s.MaxResumeAgeDays, HhResumeFreshness.Parse(s.JobSearchStatuses),
            HhResumeFreshness.Options);
    }

    /// <summary>Открытые вакансии и поиск по каждой (настройки по умолчанию — для тех, по которым ещё не искали).</summary>
    public async Task<IReadOnlyList<HhVacancySearchView>> VacanciesAsync(RecruitmentContext ctx, CancellationToken ct)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }

        var vacancies = await db.Vacancies.AsNoTracking().Where(v => v.Status == VacancyStatus.Open).OrderBy(v => v.Number).ToListAsync(ct);
        var ids = vacancies.Select(v => v.Id).ToList();
        var configs = await db.HhVacancySearches.AsNoTracking().Where(x => ids.Contains(x.VacancyId)).ToDictionaryAsync(x => x.VacancyId, ct);
        var matches = await db.HhMatches.AsNoTracking().Where(m => ids.Contains(m.VacancyId)).GroupBy(m => m.VacancyId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return vacancies.Select(v =>
        {
            var x = configs.GetValueOrDefault(v.Id) ?? new HhVacancySearch { VacancyId = v.Id };
            return new HhVacancySearchView(v.Id, v.Code, v.Title, v.City, x.Enabled, x.Priority, HhSearchRules.Weights(x.WeightsJson), x.WeightsJson is null,
                x.MinScore, HhSearchRules.Query(x.QueryJson), x.QueryOrigin, x.QueryBuiltAt, x.Status.ToString(), x.LastRunAt, x.LastSuccessAt, x.LastFound, x.LastNew,
                x.LastUpdated, x.LastError, matches.GetValueOrDefault(v.Id), CompetencyProfiles.VacancyFromJson(x.ProfileJson), x.ProfileOrigin, x.ProfileBuiltAt,
                AdvancedMatching.Thresholds(x.ThresholdsJson), x.ThresholdsJson is null);
        }).ToList();
    }

    // ---------- Поиск по вакансии ----------

    /// <summary>Поиск по вакансии: сохранённая строка или настройки по умолчанию (не сохраняются, пока HR их не изменит или не пройдёт поиск).</summary>
    public async Task<HhVacancySearch> VacancySearchAsync(Guid vacancyId, CancellationToken ct) =>
        await db.HhVacancySearches.FirstOrDefaultAsync(v => v.VacancyId == vacancyId, ct) ?? new HhVacancySearch { VacancyId = vacancyId };

    public async Task<HhVacancySearch> SaveVacancySearchAsync(RecruitmentContext ctx, Guid vacancyId, HhVacancySearchInput input, CancellationToken ct)
    {
        Manage(ctx);
        if (!await db.Vacancies.AnyAsync(v => v.Id == vacancyId, ct))
        {
            throw new FieldNotFoundException("Вакансия не найдена.");
        }

        // Сначала проверить весь ввод — ошибка не должна оставить в контексте наполовину изменённую строку.
        var weightsJson = input.Weights is { } weights
            ? HhSearchRules.ValidWeights(weights) is { } error ? throw new FieldValidationException(error) : HhSearchRules.WeightsJson(weights)
            : null;
        var minScore = input.MinScore is { } min && !input.ClearMinScore ? HhSearchRules.InRange("minScore", min, "Порог соответствия вакансии") : (int?)null;
        var queryJson = !input.ResetQuery && input.Query is { } query ? HhSearchRules.QueryJson(HhSearchRules.ValidQuery(query)) : null;
        var thresholdsJson = !input.ResetThresholds && input.Thresholds is { } th
            ? th.Invalid() is { } thError ? throw new FieldValidationException(thError) : AdvancedMatching.ThresholdsJson(th)
            : null;

        var row = await db.HhVacancySearches.FirstOrDefaultAsync(v => v.VacancyId == vacancyId, ct);
        if (row is null)
        {
            row = new HhVacancySearch { VacancyId = vacancyId };
            db.HhVacancySearches.Add(row);
        }

        row.Enabled = input.Enabled ?? row.Enabled;
        row.Priority = input.Priority ?? row.Priority;
        row.WeightsJson = weightsJson ?? row.WeightsJson;
        row.MinScore = input.ClearMinScore ? null : minScore ?? row.MinScore;
        if (input.ResetQuery)
        {
            // HR вернул автоматический запрос: при следующем поиске он составится заново по описанию вакансии.
            (row.QueryJson, row.QueryOrigin, row.QuerySourceHash, row.QueryBuiltAt) = (null, null, null, null);
        }
        else if (queryJson is not null)
        {
            (row.QueryJson, row.QueryOrigin, row.QueryBuiltAt) = (queryJson, "hr", clock.GetUtcNow());
        }

        row.ThresholdsJson = input.ResetThresholds ? null : thresholdsJson ?? row.ThresholdsJson;
        if (input.ResetProfile)
        {
            // HR вернул автоматический профиль: составится заново по описанию вакансии (правилами сразу, AI — при поиске).
            (row.ProfileJson, row.ProfileOrigin, row.ProfileSourceHash, row.ProfileBuiltAt) = (null, null, null, null);
        }
        else if (input.Profile is { } profileInput)
        {
            var vacancy = await db.Vacancies.AsNoTracking().Include(v => v.Department).FirstAsync(v => v.Id == vacancyId, ct);
            var company = CompetencyProfiles.CompanyFromJson((await SettingsAsync(ct)).CompanyProfileJson);
            var current = CompetencyProfiles.VacancyFromJson(row.ProfileJson)
                          ?? CompetencyProfiles.Vacancy(HhMatchRules.Brief(vacancy, vacancy.Department?.Name), company);
            (row.ProfileJson, row.ProfileOrigin, row.ProfileBuiltAt) = (CompetencyProfiles.Json(CompetencyProfiles.WithHr(current, profileInput)), CompetencyProfiles.FromHr,
                clock.GetUtcNow());
        }

        row.UpdatedAt = clock.GetUtcNow();
        row.UpdatedById = ctx.UserId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.vacancy", nameof(HhVacancySearch), vacancyId.ToString(),
            new { row.Enabled, row.Priority, row.WeightsJson, row.MinScore, row.QueryOrigin, row.ThresholdsJson, row.ProfileOrigin }, ct);
        if (weightsJson is not null)
        {
            await RescoreVacancyAsync(vacancyId, HhSearchRules.Weights(row.WeightsJson), ct);
        }

        return row;
    }

    // ---------- Найденные резюме ----------

    /// <summary>
    /// Принять резюме из выдачи поиска по вакансии: человек (по владельцу резюме HH) — найти или завести; резюме — найти или добавить, обновить
    /// при изменении (полное не заменяется кратким); соответствие вакансии — одно на человека (резюме — последнее найденное по этой вакансии).
    /// Уже в общей базе по тому же резюме HH — ссылка на кандидата; по резюме действует запрет связи — пометка. Всё — в истории.
    /// </summary>
    public async Task<HhUpsertResult> UpsertFoundAsync(HhResumeData data, Guid vacancyId, Guid? runId, int rank, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(data.Id))
        {
            throw new FieldValidationException("Резюме HH без ID.");
        }

        var now = clock.GetUtcNow();
        var resume = await db.HhProspectResumes.FirstOrDefaultAsync(r => r.ResumeId == data.Id, ct);
        var key = HhSearchRules.PersonKey(data);
        var prospect = resume is not null
            ? await db.HhProspects.FirstAsync(p => p.Id == resume.ProspectId, ct)
            : await db.HhProspects.FirstOrDefaultAsync(p => p.PersonKey == key, ct);
        var newProspect = prospect is null;
        if (prospect is null)
        {
            prospect = new HhProspect { PersonKey = key, OwnerId = data.OwnerId, FirstFoundAt = now, LastSeenAt = now };
            db.HhProspects.Add(prospect);
        }

        // Резюме: новое, обновлённое или то же. Краткое из выдачи не затирает уже загруженное полное.
        var hash = HhSearchRules.Hash(data);
        var anotherResume = !newProspect && resume is null;
        var changed = false;
        if (resume is null)
        {
            resume = NewResume(prospect.Id, data, hash, now);
            db.HhProspectResumes.Add(resume);
            changed = true;
        }
        else if (resume.DataHash != hash && (data.Full || !resume.Full || data.UpdatedAt > resume.HhUpdatedAt))
        {
            Apply(resume, data, hash);
            if (data.Full)
            {
                resume.Full = true;
            }

            changed = true;
        }

        resume.LastSeenAt = now;
        resume.ContactUrl = Cut(data.ContactLinks.GetWithContact, 1000) ?? resume.ContactUrl;
        // Статус поиска работы меняется и без правки резюме — берём каждый раз, когда HH его сообщил.
        resume.JobSearchStatus = Cut(data.JobSearchStatus, 32) ?? resume.JobSearchStatus;

        // Сводка человека — из этого (последнего найденного) резюме.
        prospect.Title = Cut(data.Title, 300);
        prospect.Area = Cut(data.Area, 200);
        (prospect.SalaryAmount, prospect.SalaryCurrency, prospect.ExperienceMonths) = (data.SalaryAmount, Cut(data.SalaryCurrency, 8), data.ExperienceMonths);
        prospect.EducationLevel = Cut(data.EducationLevel, 100);
        prospect.HhUpdatedAt = data.UpdatedAt ?? prospect.HhUpdatedAt;
        prospect.JobSearchStatus = Cut(data.JobSearchStatus, 32) ?? prospect.JobSearchStatus;
        prospect.ContactsHidden = data.ContactsHidden;
        prospect.LastSeenAt = now;

        // Уже в общей базе OneBase по одному из его резюме HH; запрет связи по резюме.
        var resumeIds = await db.HhProspectResumes.Where(r => r.ProspectId == prospect.Id).Select(r => r.ResumeId).ToListAsync(ct);
        resumeIds.Add(data.Id);
        prospect.CandidateId ??= await db.CandidateSources.AsNoTracking().Where(s => s.Source == "hh" && s.ExternalId != null && resumeIds.Contains(s.ExternalId))
            .Select(s => (Guid?)s.CandidateId).FirstOrDefaultAsync(ct);
        if (prospect.CandidateId is not null && prospect.Status is HhProspectStatus.New or HhProspectStatus.Viewed)
        {
            prospect.Status = HhProspectStatus.InBase;
        }

        var hashes = resumeIds.Distinct().Select(id => ContactKeys.Hash("source:hh", id)).ToList();
        prospect.DoNotContact = await db.ContactSuppressions.AsNoTracking().AnyAsync(s => s.LiftedAt == null && hashes.Contains(s.ValueHash), ct);

        // Соответствие вакансии.
        var match = await db.HhMatches.FirstOrDefaultAsync(m => m.ProspectId == prospect.Id && m.VacancyId == vacancyId, ct);
        var newMatch = match is null;
        if (match is null)
        {
            match = new HhMatch { ProspectId = prospect.Id, ResumeRowId = resume.Id, VacancyId = vacancyId, FirstFoundAt = now, FoundInRunId = runId };
            db.HhMatches.Add(match);
        }
        else if (match.ResumeRowId != resume.Id)
        {
            match.ResumeRowId = resume.Id;
            changed = true;
        }

        (match.LastSeenAt, match.SearchRank) = (now, rank);
        if (changed && match.AnalysisStatus != HhAnalysisStatus.Pending && match.AnalyzedHash is not null)
        {
            match.AnalysisStatus = HhAnalysisStatus.Pending; // резюме изменилось — оценку пересчитать
        }

        await db.SaveChangesAsync(ct);

        var kind = newProspect ? "found" : newMatch ? "found" : anotherResume ? "resume_added" : changed ? "resume_updated" : null;
        if (kind is not null)
        {
            Event(prospect.Id, kind, null, vacancyId, match.Id, kind switch
            {
                "resume_added" => "Найдено ещё одно резюме этого человека — карточка та же.",
                "resume_updated" => "Резюме на HH обновилось — оценка будет пересчитана.",
                _ => null,
            }, new { resumeId = data.Id, rank, runId });
            await db.SaveChangesAsync(ct);
        }

        return new HhUpsertResult(prospect.Id, resume.Id, match.Id, newProspect, newMatch, changed && !newProspect, anotherResume, prospect.CandidateId is not null,
            prospect.DoNotContact);
    }

    /// <summary>Модель в истории оценок для пересчёта по новым весам (без вызова AI).</summary>
    public const string WeightsModel = "weights";

    /// <summary>
    /// Записать оценку соответствия: новая версия в истории, текущие значения соответствия (процент, полнота, неподтверждённые, основа — краткое
    /// или полное резюме, категория, рекомендация, детали), лучшая оценка человека, запись в истории действий.
    /// </summary>
    public async Task RecordScoreAsync(HhMatch match, HhScore score, string? summary, string model, string analyzedHash, IReadOnlyDictionary<string, int> weights,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var basis = score.Details.Full ? "full" : "short";
        var detailsJson = HhMatchRules.DetailsJson(score.Details);
        match.AnalysisVersion++;
        db.HhMatchScores.Add(new HhMatchScore
        {
            MatchId = match.Id, Version = match.AnalysisVersion, Score = score.Score, Completeness = score.Completeness, Unconfirmed = score.Unconfirmed, Basis = basis,
            Category = score.Category, Summary = Cut(summary, 4000), DetailsJson = detailsJson, WeightsJson = HhSearchRules.WeightsJson(weights), Model = Cut(model, 100),
            ResumeHash = analyzedHash, CreatedAt = now,
        });
        (match.Score, match.Completeness, match.Unconfirmed, match.Basis, match.Category) = (score.Score, score.Completeness, score.Unconfirmed, basis, score.Category);
        (match.Summary, match.Recommendation, match.DetailsJson) = (Cut(summary, 4000) ?? match.Summary, score.Details.Recommendation, detailsJson);
        (match.AnalyzedAt, match.Model, match.AnalyzedHash, match.AnalysisStatus, match.AnalysisNote) = (now, Cut(model, 100), analyzedHash, HhAnalysisStatus.Done, null);
        await db.SaveChangesAsync(ct);
        await BestScoreAsync(match.ProspectId, ct);
        Event(match.ProspectId, model == WeightsModel ? "rescored" : "analyzed", null, match.VacancyId, match.Id,
            model == WeightsModel
                ? $"Оценка пересчитана по новым весам вакансии: {score.Score}%."
                : $"AI-оценка: {score.Score}% ({HhSearchRules.CategoryLabel(score.Category)}), полнота {score.Completeness}%{(basis == "short" ? ", предварительно — по краткому резюме" : string.Empty)}.",
            new { version = match.AnalysisVersion, score.Score, score.Completeness, score.Unconfirmed, basis });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Лучшая оценка человека среди вакансий — для сортировки списка.</summary>
    public async Task BestScoreAsync(Guid prospectId, CancellationToken ct)
    {
        var best = await db.HhMatches.Where(m => m.ProspectId == prospectId && m.Score != null).MaxAsync(m => (int?)m.Score, ct);
        await db.HhProspects.Where(p => p.Id == prospectId).ExecuteUpdateAsync(u => u.SetProperty(p => p.BestScore, best), ct);
    }

    /// <summary>
    /// Веса вакансии изменились — оценки её соответствий пересчитываются на сервере без нового вызова AI (доля веса и подтверждённость
    /// критериев сохраняются); в истории — новая версия «по новым весам». Возвращает, сколько пересчитано.
    /// </summary>
    public async Task<int> RescoreVacancyAsync(Guid vacancyId, IReadOnlyDictionary<string, int> weights, CancellationToken ct)
    {
        var matches = await db.HhMatches.Where(m => m.VacancyId == vacancyId && m.AnalysisStatus == HhAnalysisStatus.Done && m.DetailsJson != null).ToListAsync(ct);
        var rowIds = matches.Select(m => m.ResumeRowId).Distinct().ToList();
        var hashes = await db.HhProspectResumes.AsNoTracking().Where(r => rowIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.DataHash, ct);
        var count = 0;
        foreach (var match in matches)
        {
            if (HhMatchRules.Details(match.DetailsJson) is not { } details || !hashes.TryGetValue(match.ResumeRowId, out var resumeHash))
            {
                continue;
            }

            var hash = HhSearchRules.AnalysisHash(resumeHash, weights);
            if (hash == match.AnalyzedHash)
            {
                continue;
            }

            await RecordScoreAsync(match, HhMatchRules.Rescore(details, weights), match.Summary, WeightsModel, hash, weights, ct);
            count++;
        }

        return count;
    }

    /// <summary>Полное резюме найденного (без контактов) — заменяет краткое; оценки по нему пересчитываются.</summary>
    public async Task RecordFullAsync(Guid resumeRowId, HhResumeData full, Guid? actorId, CancellationToken ct)
    {
        var resume = await db.HhProspectResumes.FirstOrDefaultAsync(r => r.Id == resumeRowId, ct) ?? throw new FieldNotFoundException("Резюме не найдено.");
        if (full.Id != resume.ResumeId)
        {
            throw new FieldValidationException("HH вернул другое резюме.");
        }

        var now = clock.GetUtcNow();
        Apply(resume, full with { Full = true }, HhSearchRules.Hash(full with { Full = true }));
        (resume.Full, resume.FullFetchedAt, resume.FullFetchedById, resume.LastSeenAt) = (true, now, actorId, now);
        resume.ContactUrl = Cut(full.ContactLinks.GetWithContact, 1000) ?? resume.ContactUrl;
        if (await db.HhProspects.FirstOrDefaultAsync(p => p.Id == resume.ProspectId, ct) is { } prospect)
        {
            // Полное резюме — самые свежие дата обновления и статус поиска работы.
            prospect.HhUpdatedAt = full.UpdatedAt ?? prospect.HhUpdatedAt;
            prospect.JobSearchStatus = Cut(full.JobSearchStatus, 32) ?? prospect.JobSearchStatus;
        }

        await db.HhMatches.Where(m => m.ResumeRowId == resumeRowId && m.AnalysisStatus != HhAnalysisStatus.Pending)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.AnalysisStatus, HhAnalysisStatus.Pending), ct);
        Event(resume.ProspectId, "full_loaded", actorId, null, null, actorId is null ? "Полное резюме загружено автоматически." : "Полное резюме загружено HR.",
            new { resumeId = resume.ResumeId });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>ФИО и контакты после платного открытия — зашифрованы (Data Protection), в открытом виде в базе их нет.</summary>
    public async Task StoreContactsAsync(Guid prospectId, HhResumeData opened, Guid actorId, CancellationToken ct)
    {
        var prospect = await db.HhProspects.FirstOrDefaultAsync(p => p.Id == prospectId, ct) ?? throw new FieldNotFoundException("Найденный кандидат не найден.");
        var contacts = new HhProspectContacts(opened.FirstName, opened.LastName, opened.MiddleName, opened.Contacts, opened.Sites);
        prospect.ProtectedContacts = _contacts.Protect(JsonSerializer.Serialize(contacts, Json));
        (prospect.ContactsOpenedAt, prospect.ContactsOpenedById) = (clock.GetUtcNow(), actorId);
        await db.SaveChangesAsync(ct);
    }

    public async Task<HhProspectContacts?> ContactsAsync(Guid prospectId, CancellationToken ct)
    {
        var value = await db.HhProspects.AsNoTracking().Where(p => p.Id == prospectId).Select(p => p.ProtectedContacts).FirstOrDefaultAsync(ct);
        return value is null ? null : Unprotect(value);
    }

    /// <summary>Расшифровать ФИО и контакты (для карточки и списка тех, у кого контакты открыты).</summary>
    public HhProspectContacts? Unprotect(string protectedContacts)
    {
        try
        {
            return JsonSerializer.Deserialize<HhProspectContacts>(_contacts.Unprotect(protectedContacts), Json);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Срок хранения: найденные, которых нет в общей базе и которые не появлялись в выдаче дольше RetentionDays, удаляются вместе с резюме,
    /// оценками и историей; журнал платных открытий остаётся (без ссылки на человека).
    /// </summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        var before = clock.GetUtcNow().AddDays(-settings.RetentionDays);
        return await db.HhProspects.Where(p => p.CandidateId == null && p.LastSeenAt < before).ExecuteDeleteAsync(ct);
    }

    /// <summary>Запись истории найденного человека (сохраняется вместе с остальными изменениями).</summary>
    public void Event(Guid prospectId, string kind, Guid? actorId, Guid? vacancyId, Guid? matchId, string? text, object? data = null) =>
        db.HhProspectEvents.Add(new HhProspectEvent
        {
            ProspectId = prospectId, Kind = kind, ActorId = actorId, VacancyId = vacancyId, MatchId = matchId, At = clock.GetUtcNow(), Text = Cut(text, 2000),
            DataJson = data is null ? null : JsonSerializer.Serialize(data, Json),
        });

    private static HhProspectResume NewResume(Guid prospectId, HhResumeData data, string hash, DateTimeOffset now)
    {
        var row = new HhProspectResume
        {
            ProspectId = prospectId, ResumeId = data.Id, DataJson = "{}", RawJson = "{}", DataHash = hash, Full = data.Full, FirstFoundAt = now, LastSeenAt = now,
        };
        Apply(row, data, hash);
        return row;
    }

    private static void Apply(HhProspectResume row, HhResumeData data, string hash)
    {
        row.Title = Cut(data.Title, 300);
        row.Area = Cut(data.Area, 200);
        (row.SalaryAmount, row.SalaryCurrency, row.ExperienceMonths) = (data.SalaryAmount, Cut(data.SalaryCurrency, 8), data.ExperienceMonths);
        row.EducationLevel = Cut(data.EducationLevel, 100);
        (row.HhCreatedAt, row.HhUpdatedAt) = (data.CreatedAt, data.UpdatedAt);
        row.JobSearchStatus = Cut(data.JobSearchStatus, 32) ?? row.JobSearchStatus;
        row.SiteUrl = Cut(data.SiteUrl, 500);
        row.ApiUrl = Cut(data.ApiUrl, 500);
        row.PdfUrl = Cut(data.PdfUrl, 1000) ?? row.PdfUrl;
        row.DataJson = HhSearchRules.DataJson(data);
        row.RawJson = string.IsNullOrWhiteSpace(data.RawJson) ? "{}" : data.RawJson;
        row.DataHash = hash;
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

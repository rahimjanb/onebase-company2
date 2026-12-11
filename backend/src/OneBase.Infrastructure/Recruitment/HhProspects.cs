using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>Фильтры и сортировка списка найденных: вакансия, процент, стаж, город, зарплата, дата обнаружения, статус; score / experience / updated / salary_asc / salary_desc / found.</summary>
public sealed record HhProspectQuery(Guid? VacancyId = null, int? MinScore = null, int? MinExperienceMonths = null, string? City = null, int? SalaryFrom = null,
    int? SalaryTo = null, DateTimeOffset? FoundFrom = null, string? Status = null, string Sort = "score", int Page = 1, string? Group = null, string? Eligibility = null);

public sealed record HhMatchBrief(Guid Id, Guid VacancyId, string VacancyCode, string VacancyTitle, int? Score, string? Category, int? Completeness, int? Unconfirmed,
    string? Basis, string AnalysisStatus, string? AnalysisNote, string? Summary, string? Recommendation, string Review, string? Group = null, string? Eligibility = null,
    int? IndustryScore = null, int? Confidence = null, string? LastIndustry = null, string? WhyShort = null);

public sealed record HhProspectRow(Guid Id, string? Name, string? Title, string? Area, int? ExperienceMonths, int? SalaryAmount, string? SalaryCurrency,
    IReadOnlyList<string> Skills, string Status, bool DoNotContact, bool InBase, bool ContactsOpened, DateTimeOffset FirstFoundAt, DateTimeOffset? HhUpdatedAt,
    HhMatchBrief? Match, int Matches, string? JobSearchStatus = null, string? Freshness = null, int? ResumeAgeDays = null);

public sealed record HhSearchKpis(int Total, int New, int High, int Awaiting, int Viewed, int ContactsOpened, int InBase);

public sealed record HhSearchStatusBrief(bool Connected, bool AutoEnabled, DateTimeOffset? LastRunAt, DateTimeOffset? LastSuccessAt, DateTimeOffset? NextRunAt,
    Guid? RunningId, bool AiAllowed, bool? CanSearch, bool? CanViewFound, int? PackageLeft, bool UnlimitedApi, int? ViewsLeftApi, DateTimeOffset? AccessCheckedAt,
    int MinScore);

public sealed record HhVacancyOption(Guid Id, string Code, string Title, int Found);

public sealed record HhSearchPage(HhSearchKpis Kpis, HhSearchStatusBrief Status, IReadOnlyList<HhVacancyOption> Vacancies, IReadOnlyList<HhProspectRow> Items,
    int Total, int Page, int PageSize, bool CanManage);

public sealed record HhScoreVersion(int Version, int Score, int Completeness, int Unconfirmed, string Basis, string? Model, DateTimeOffset CreatedAt,
    string? Group = null, string? Eligibility = null, string? EligibilityReason = null, int? IndustryScore = null, int? Confidence = null);

public sealed record HhMatchView(Guid Id, Guid VacancyId, string VacancyCode, string VacancyTitle, string? VacancyCity, decimal? SalaryFrom, decimal? SalaryTo,
    string? Employment, string? Conditions, int? Score, string? Category, int? Completeness, int? Unconfirmed, string? Basis, string AnalysisStatus,
    string? AnalysisNote, string? Summary, string? Recommendation, HhMatchDetails? Details, IReadOnlyDictionary<string, int> Weights, DateTimeOffset? AnalyzedAt,
    string? Model, int Version, string Review, string? ReviewNote, DateTimeOffset? ReviewedAt, Guid? ApplicationId, Guid ResumeRowId, DateTimeOffset FirstFoundAt,
    int? SearchRank, IReadOnlyList<HhScoreVersion> History, MatchScoreBreakdown? Breakdown = null, string? Group = null, string? Eligibility = null,
    string? EligibilityReason = null, string? Decision = null, string? DecisionNote = null, DateTimeOffset? DecisionAt = null, string? DecisionBy = null,
    string? ReviewReason = null, VacancyCompetencyProfile? Profile = null);

public sealed record HhResumeEntry(Guid Id, string ResumeId, bool Full, DateTimeOffset? FullFetchedAt, DateTimeOffset FirstFoundAt, DateTimeOffset LastSeenAt,
    HhResumeData Data, JsonElement? Raw);

public sealed record HhEventView(DateTimeOffset At, string Kind, string? Actor, string? VacancyCode, string? Text, string? VacancyTitle = null);

public sealed record HhProspectView(Guid Id, string Status, bool DoNotContact, bool ContactsHidden, Guid? CandidateId, DateTimeOffset FirstFoundAt,
    DateTimeOffset LastSeenAt, DateTimeOffset? FirstViewedAt, HhProspectContacts? Contacts, DateTimeOffset? ContactsOpenedAt, string? ContactsOpenedBy,
    IReadOnlyList<HhResumeEntry> Resumes, IReadOnlyList<HhMatchView> Matches, IReadOnlyList<HhEventView> Events, IReadOnlyList<HhVacancyOption> OpenVacancies,
    bool CanManage, bool AiAllowed, bool? CanViewFound, int FullLeftToday, int ContactsLeftToday, bool CanOpenContacts = false, HhOpeningView? Opening = null,
    DateTimeOffset? HhUpdatedAt = null, string? JobSearchStatus = null, string? Freshness = null, string? FreshnessReason = null, int? ResumeAgeDays = null,
    int MaxResumeAgeDays = HhResumeFreshness.DefaultMaxAgeDays);

public sealed record HhReviewInput(Guid MatchId, string Review, string? Note, string? Reason = null);

public sealed record HhCommentInput(string Text);

public sealed record HhAddToBaseInput(Guid? VacancyId);

/// <summary>
/// Раздел «HeadHunter AI Search» (этап 6): список найденных (панель, фильтры, сортировка, страницы), карточка человека (резюме, соответствия
/// вакансиям с разбором оценки и историей, история действий; открытие — в историю), действия HR: решение по вакансии, комментарий, скрыть /
/// вернуть, полное резюме (расходует пакет запросов HH — кнопкой с подтверждением), добавить в общую базу и к вакансии (без сообщений кандидату:
/// найденный в HH не писал первым).
/// </summary>
public sealed class HhProspects(
    OneBaseDbContext db,
    HhSearchStore store,
    HhService hh,
    HhMatchAnalysis analysis,
    HhMatchEvaluator evaluator,
    RecruitmentService recruitment,
    HhQuotaGuard guard,
    IAuditLogger audit,
    TimeProvider clock)
{
    public const int PageSize = 30;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static void See(RecruitmentContext ctx)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }
    }

    private static void Manage(RecruitmentContext ctx)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Менять может HR (право «Подбор персонала: управление»).");
        }
    }

    // ---------- Список ----------

    public async Task<HhSearchPage> ListAsync(RecruitmentContext ctx, HhProspectQuery q, CancellationToken ct)
    {
        See(ctx);
        // Соответствия, ещё не оценённые текущими правилами (после обновления), — досчитать порцией: бесплатно и без AI.
        await evaluator.BackfillAsync(300, ct);
        var settings = await store.SettingsAsync(ct);
        var people = db.HhProspects.AsNoTracking();
        var status = q.Status ?? "active";
        people = status switch
        {
            "new" => people.Where(p => p.Status == HhProspectStatus.New),
            "viewed" => people.Where(p => p.Status == HhProspectStatus.Viewed),
            "in_base" => people.Where(p => p.CandidateId != null),
            "dismissed" => people.Where(p => p.Status == HhProspectStatus.Dismissed),
            "contacts" => people.Where(p => p.ContactsOpenedAt != null),
            "high" => people.Where(p => p.Status != HhProspectStatus.Dismissed && p.BestScore >= 90),
            "all" => people,
            _ => people.Where(p => p.Status != HhProspectStatus.Dismissed),
        };
        var matches = db.HhMatches.AsNoTracking();
        if (status is "shortlisted" or "rejected" or "awaiting")
        {
            var review = status == "shortlisted" ? HhMatchReview.Shortlisted : status == "rejected" ? HhMatchReview.Rejected : HhMatchReview.New;
            var min = settings.MinScore;
            people = people.Where(p => p.Status != HhProspectStatus.Dismissed && matches.Any(m => m.ProspectId == p.Id && m.Review == review
                && (q.VacancyId == null || m.VacancyId == q.VacancyId) && (status != "awaiting" || (m.Score != null && m.Score >= min))));
        }

        if (q.VacancyId is { } vacancyId)
        {
            people = people.Where(p => matches.Any(m => m.ProspectId == p.Id && m.VacancyId == vacancyId
                                                        && (q.MinScore == null || m.Score == null || m.Score >= q.MinScore)));
        }

        // Группа A–D и допуск к контактам — по выбранной вакансии или по любой.
        if (q.Group is { Length: 1 } group)
        {
            people = people.Where(p => matches.Any(m => m.ProspectId == p.Id && m.MatchGroup == group && (q.VacancyId == null || m.VacancyId == q.VacancyId)));
        }

        if (!string.IsNullOrWhiteSpace(q.Eligibility))
        {
            var eligibility = q.Eligibility;
            people = people.Where(p => matches.Any(m => m.ProspectId == p.Id && m.Eligibility == eligibility && (q.VacancyId == null || m.VacancyId == q.VacancyId)));
        }
        else if (q.MinScore is { } min)
        {
            people = people.Where(p => p.BestScore == null || p.BestScore >= min);
        }

        if (q.MinExperienceMonths is { } months)
        {
            people = people.Where(p => p.ExperienceMonths >= months);
        }

        if (!string.IsNullOrWhiteSpace(q.City))
        {
            var city = $"%{q.City.Trim()}%";
            people = people.Where(p => p.Area != null && EF.Functions.ILike(p.Area, city));
        }

        if (q.SalaryFrom is { } from)
        {
            people = people.Where(p => p.SalaryAmount >= from);
        }

        if (q.SalaryTo is { } to)
        {
            people = people.Where(p => p.SalaryAmount <= to);
        }

        if (q.FoundFrom is { } found)
        {
            people = people.Where(p => p.FirstFoundAt >= found);
        }

        var total = await people.CountAsync(ct);
        IQueryable<HhProspect> sorted = q.Sort switch
        {
            "experience" => people.OrderByDescending(p => p.ExperienceMonths.HasValue).ThenByDescending(p => p.ExperienceMonths).ThenByDescending(p => p.BestScore),
            "updated" => people.OrderByDescending(p => p.HhUpdatedAt.HasValue).ThenByDescending(p => p.HhUpdatedAt),
            "salary_asc" => people.OrderByDescending(p => p.SalaryAmount.HasValue).ThenBy(p => p.SalaryAmount),
            "salary_desc" => people.OrderByDescending(p => p.SalaryAmount.HasValue).ThenByDescending(p => p.SalaryAmount),
            "found" => people.OrderByDescending(p => p.FirstFoundAt),
            _ when q.VacancyId is { } v => people.OrderByDescending(p => matches.Where(m => m.ProspectId == p.Id && m.VacancyId == v).Max(m => (int?)m.Score) ?? -1)
                .ThenByDescending(p => p.FirstFoundAt),
            _ => people.OrderByDescending(p => p.BestScore ?? -1).ThenByDescending(p => p.FirstFoundAt),
        };
        var page = Math.Max(1, q.Page);
        var rows = await sorted.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var rowMatches = await matches.Where(m => ids.Contains(m.ProspectId)).ToListAsync(ct);
        var vacancies = await VacancyNamesAsync(rowMatches.Select(m => m.VacancyId), ct);
        var resumes = await db.HhProspectResumes.AsNoTracking().Where(r => ids.Contains(r.ProspectId)).OrderByDescending(r => r.LastSeenAt)
            .Select(r => new { r.ProspectId, r.DataJson }).ToListAsync(ct);
        var items = rows.Select(p =>
        {
            var own = rowMatches.Where(m => m.ProspectId == p.Id).ToList();
            var chosen = q.VacancyId is { } v ? own.FirstOrDefault(m => m.VacancyId == v) : own.OrderByDescending(m => m.Score ?? -1).ThenBy(m => m.FirstFoundAt).FirstOrDefault();
            var data = HhSearchRules.FromDataJson(resumes.FirstOrDefault(r => r.ProspectId == p.Id)?.DataJson);
            var fresh = store.Freshness(settings, p.HhUpdatedAt, p.JobSearchStatus);
            return new HhProspectRow(p.Id, Name(p.ProtectedContacts), p.Title, p.Area, p.ExperienceMonths, p.SalaryAmount, p.SalaryCurrency, Skills(data), p.Status.ToString(),
                p.DoNotContact, p.CandidateId is not null, p.ContactsOpenedAt is not null, p.FirstFoundAt, p.HhUpdatedAt, chosen is null ? null : Brief(chosen, vacancies),
                own.Count, p.JobSearchStatus, fresh.State, fresh.AgeDays);
        }).ToList();

        return new HhSearchPage(await KpisAsync(settings, ct), await StatusAsync(settings, ct), await VacancyOptionsAsync(ct), items, total, page, PageSize, ctx.CanManage);
    }

    private async Task<HhSearchKpis> KpisAsync(HhSearchSettings settings, CancellationToken ct)
    {
        var people = db.HhProspects.AsNoTracking().Where(p => p.Status != HhProspectStatus.Dismissed);
        var min = settings.MinScore;
        return new HhSearchKpis(
            await people.CountAsync(ct),
            await people.CountAsync(p => p.Status == HhProspectStatus.New, ct),
            await people.CountAsync(p => p.BestScore >= 90, ct),
            await people.CountAsync(p => p.CandidateId == null && db.HhMatches.Any(m => m.ProspectId == p.Id && m.Review == HhMatchReview.New && m.Score >= min), ct),
            await people.CountAsync(p => p.Status == HhProspectStatus.Viewed, ct),
            await db.HhProspects.CountAsync(p => p.ContactsOpenedAt != null, ct),
            await people.CountAsync(p => p.CandidateId != null, ct));
    }

    private async Task<HhSearchStatusBrief> StatusAsync(HhSearchSettings s, CancellationToken ct)
    {
        var c = await db.HhConnections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        var connected = c is { ProtectedAccessToken: not null, EmployerId: not null };
        var running = await db.HhSearchRuns.AsNoTracking().Where(r => r.Status == HhSearchRunStatus.Running).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        var access = HhService.CachedAccess(s);
        DateTimeOffset? next = s.Enabled && connected && c!.Enabled ? s.LastRunAt?.AddMinutes(s.IntervalMinutes) ?? clock.GetUtcNow() : null;
        return new HhSearchStatusBrief(connected, s.Enabled, s.LastRunAt, s.LastSuccessAt, next, running, c?.AiOnHhData ?? false, access?.CanSearch, access?.CanViewFound,
            access?.PackageLeft, access?.UnlimitedApi ?? false, access?.Limits?.LeftApi, access?.CheckedAt, s.MinScore);
    }

    private async Task<IReadOnlyList<HhVacancyOption>> VacancyOptionsAsync(CancellationToken ct)
    {
        var open = await db.Vacancies.AsNoTracking().Where(v => v.Status == VacancyStatus.Open).OrderBy(v => v.Number).ToListAsync(ct);
        var ids = open.Select(v => v.Id).ToList();
        var counts = await db.HhMatches.AsNoTracking().Where(m => ids.Contains(m.VacancyId)).GroupBy(m => m.VacancyId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return open.Select(v => new HhVacancyOption(v.Id, v.Code, v.Title, counts.GetValueOrDefault(v.Id))).ToList();
    }

    private async Task<Dictionary<Guid, (string Code, string Title)>> VacancyNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return (await db.Vacancies.AsNoTracking().Where(v => list.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Title }).ToListAsync(ct))
            .ToDictionary(v => v.Id, v => ($"V{v.Number}", v.Title));
    }

    private static HhMatchBrief Brief(HhMatch m, Dictionary<Guid, (string Code, string Title)> names) =>
        new(m.Id, m.VacancyId, names.GetValueOrDefault(m.VacancyId).Code ?? "—", names.GetValueOrDefault(m.VacancyId).Title ?? "—", m.Score, m.Category, m.Completeness,
            m.Unconfirmed, m.Basis, m.AnalysisStatus.ToString(), m.AnalysisNote, m.Summary, m.Recommendation, m.Review.ToString(), m.MatchGroup, m.Eligibility,
            m.IndustryScore, m.Confidence, AdvancedMatching.FromJson(m.BreakdownJson)?.Candidate.LastIndustry, m.EligibilityReason);

    private static IReadOnlyList<string> Skills(HhResumeData? data)
    {
        if (data is null)
        {
            return [];
        }

        return data.Skills.Count > 0 ? data.Skills.Take(6).ToList() : data.ProfessionalRoles.Take(3).ToList();
    }

    private string? Name(string? protectedContacts) => protectedContacts is null ? null : store.Unprotect(protectedContacts)?.FullName;

    // ---------- Карточка ----------

    public async Task<HhProspectView> ViewAsync(RecruitmentContext ctx, Guid id, CancellationToken ct)
    {
        See(ctx);
        var p = await db.HhProspects.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Найденный кандидат не найден (возможно, удалён по сроку хранения).");
        await evaluator.EvaluateProspectAsync(id, ct); // изменились данные или правила — оценка обновится (без AI)

        // Кто и когда открывал карточку — в историю (одна запись на сотрудника в день); новый — становится «просмотрен».
        var now = clock.GetUtcNow();
        if (p.Status == HhProspectStatus.New)
        {
            (p.Status, p.FirstViewedAt, p.FirstViewedById) = (HhProspectStatus.Viewed, now, ctx.UserId);
        }

        var dayStart = now.AddHours(-24);
        if (!await db.HhProspectEvents.AnyAsync(e => e.ProspectId == id && e.Kind == "viewed" && e.ActorId == ctx.UserId && e.At >= dayStart, ct))
        {
            store.Event(id, "viewed", ctx.UserId, null, null, "Открыл карточку.");
        }

        await db.SaveChangesAsync(ct);
        var settings = await store.SettingsAsync(ct);
        var resumes = await db.HhProspectResumes.AsNoTracking().Where(r => r.ProspectId == id).OrderByDescending(r => r.LastSeenAt).ToListAsync(ct);
        var matches = await db.HhMatches.AsNoTracking().Where(m => m.ProspectId == id).OrderByDescending(m => m.Score ?? -1).ToListAsync(ct);
        var vacancyIds = matches.Select(m => m.VacancyId).ToList();
        var vacancies = await db.Vacancies.AsNoTracking().Where(v => vacancyIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var configs = await db.HhVacancySearches.AsNoTracking().Where(c => vacancyIds.Contains(c.VacancyId)).ToDictionaryAsync(c => c.VacancyId, ct);
        var matchIds = matches.Select(m => m.Id).ToList();
        var history = await db.HhMatchScores.AsNoTracking().Where(s => matchIds.Contains(s.MatchId)).OrderByDescending(s => s.Version).ToListAsync(ct);
        var events = await db.HhProspectEvents.AsNoTracking().Where(e => e.ProspectId == id).OrderByDescending(e => e.At).Take(200).ToListAsync(ct);
        var actorIds = events.Where(e => e.ActorId != null).Select(e => e.ActorId!.Value).Append(p.ContactsOpenedById ?? Guid.Empty)
            .Concat(matches.Where(m => m.EligibilityDecisionById != null).Select(m => m.EligibilityDecisionById!.Value)).Distinct().ToList();
        var actors = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var codes = await VacancyNamesAsync(events.Where(e => e.VacancyId != null).Select(e => e.VacancyId!.Value), ct);
        var access = HhService.CachedAccess(settings);
        var freshness = store.Freshness(settings, p.HhUpdatedAt, p.JobSearchStatus);

        var views = matches.Select(m =>
        {
            var v = vacancies[m.VacancyId];
            return new HhMatchView(m.Id, m.VacancyId, v.Code, v.Title, v.City, v.SalaryFrom, v.SalaryTo, v.EmploymentType, v.Conditions, m.Score, m.Category, m.Completeness,
                m.Unconfirmed, m.Basis, m.AnalysisStatus.ToString(), m.AnalysisNote, m.Summary, m.Recommendation, HhMatchRules.Details(m.DetailsJson),
                HhSearchRules.Weights(configs.GetValueOrDefault(m.VacancyId)?.WeightsJson), m.AnalyzedAt, m.Model, m.AnalysisVersion, m.Review.ToString(), m.ReviewNote,
                m.ReviewedAt, m.ApplicationId, m.ResumeRowId, m.FirstFoundAt, m.SearchRank,
                history.Where(s => s.MatchId == m.Id).Select(s => new HhScoreVersion(s.Version, s.Score, s.Completeness, s.Unconfirmed, s.Basis, s.Model, s.CreatedAt,
                    s.MatchGroup, s.Eligibility, s.EligibilityReason, s.IndustryScore, s.Confidence)).ToList(),
                AdvancedMatching.FromJson(m.BreakdownJson), m.MatchGroup, m.Eligibility, m.EligibilityReason, m.EligibilityDecision, m.EligibilityDecisionNote,
                m.EligibilityDecisionAt, m.EligibilityDecisionById is { } dby ? actors.GetValueOrDefault(dby) : null, m.ReviewReason,
                CompetencyProfiles.VacancyFromJson(configs.GetValueOrDefault(m.VacancyId)?.ProfileJson));
        }).ToList();

        return new HhProspectView(p.Id, p.Status.ToString(), p.DoNotContact, p.ContactsHidden, p.CandidateId, p.FirstFoundAt, p.LastSeenAt, p.FirstViewedAt,
            p.ProtectedContacts is null ? null : store.Unprotect(p.ProtectedContacts), p.ContactsOpenedAt,
            p.ContactsOpenedById is { } by ? actors.GetValueOrDefault(by) : null,
            resumes.Select(r => new HhResumeEntry(r.Id, r.ResumeId, r.Full, r.FullFetchedAt, r.FirstFoundAt, r.LastSeenAt,
                HhSearchRules.FromDataJson(r.DataJson) ?? throw new InvalidOperationException("Резюме не читается."), Raw(r.RawJson))).ToList(),
            views,
            events.Select(e => new HhEventView(e.At, e.Kind, e.ActorId is { } a ? actors.GetValueOrDefault(a) ?? "сотрудник" : null,
                e.VacancyId is { } vid ? codes.GetValueOrDefault(vid).Code : null, e.Text,
                e.VacancyId is { } vt ? codes.GetValueOrDefault(vt).Title : null)).ToList(),
            await VacancyOptionsAsync(ct), ctx.CanManage, await analysis.AllowedAsync(ct), access?.CanViewFound,
            Math.Max(0, settings.FullResumesPerDay - await guard.UsedTodayAsync(HhOperations.ResumeViewFound, ct)),
            Math.Max(0, settings.ContactsPerDay - await guard.UsedTodayAsync(HhOperations.Contacts, ct)), ctx.SeesCandidates && ctx.CanOpenHhContacts,
            await LastOpeningAsync(id, ct), p.HhUpdatedAt, p.JobSearchStatus, freshness.State, freshness.Reason, freshness.AgeDays, settings.MaxResumeAgeDays);
    }

    /// <summary>Последнее открытие контактов человека (для «без ответа» — кнопка «Проверить»).</summary>
    private async Task<HhOpeningView?> LastOpeningAsync(Guid prospectId, CancellationToken ct)
    {
        var o = await db.HhContactOpenings.AsNoTracking().Where(x => x.ProspectId == prospectId).OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (o is null)
        {
            return null;
        }

        var user = await db.Users.AsNoTracking().Where(u => u.Id == o.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        var vacancy = o.VacancyId is { } v
            ? await db.Vacancies.AsNoTracking().Where(x => x.Id == v).Select(x => new { Code = "V" + x.Number, x.Title }).FirstOrDefaultAsync(ct)
            : null;
        return new HhOpeningView(o.Id, o.CreatedAt, o.Status.ToString(), user, o.ProspectId, null, o.ResumeId, vacancy?.Code, o.Error, o.CompletedAt, vacancy?.Title);
    }

    private static JsonElement? Raw(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------- Действия HR ----------

    /// <summary>Решение HR по вакансии: отобран для проверки, не подходит, снова «новое»; с заметкой.</summary>
    public async Task ReviewAsync(RecruitmentContext ctx, Guid prospectId, HhReviewInput input, CancellationToken ct)
    {
        Manage(ctx);
        var match = await db.HhMatches.FirstOrDefaultAsync(m => m.Id == input.MatchId && m.ProspectId == prospectId, ct) ?? throw new FieldNotFoundException("Соответствие не найдено.");
        var review = input.Review switch
        {
            "shortlisted" => HhMatchReview.Shortlisted,
            "rejected" => HhMatchReview.Rejected,
            "new" => HhMatchReview.New,
            _ => throw new FieldValidationException("Решение — shortlisted, rejected или new."),
        };
        if (match.Review == HhMatchReview.Added)
        {
            throw new FieldValidationException("Кандидат уже передан в воронку подбора по этой вакансии — решение принимается в его карточке.");
        }

        if (!HhMatchEvaluator.KnownReason(input.Reason))
        {
            throw new FieldValidationException("Причина отказа — industry, skills, experience, management, salary, location или other.");
        }

        (match.Review, match.ReviewedAt, match.ReviewedById, match.ReviewNote) = (review, clock.GetUtcNow(), ctx.UserId, Cut(input.Note?.Trim(), 1000));
        match.ReviewReason = review == HhMatchReview.Rejected ? input.Reason : null;
        store.Event(prospectId, "review", ctx.UserId, match.VacancyId, match.Id, review switch
        {
            HhMatchReview.Shortlisted => "Отобран для проверки.",
            HhMatchReview.Rejected => "Не подходит.",
            _ => "Решение снято.",
        } + (string.IsNullOrWhiteSpace(input.Note) ? string.Empty : $" {input.Note.Trim()}"));
        await db.SaveChangesAsync(ct);
    }

    public async Task CommentAsync(RecruitmentContext ctx, Guid prospectId, HhCommentInput input, CancellationToken ct)
    {
        Manage(ctx);
        var text = input.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            throw new FieldValidationException("Напишите комментарий.");
        }

        if (!await db.HhProspects.AnyAsync(p => p.Id == prospectId, ct))
        {
            throw new FieldNotFoundException("Найденный кандидат не найден.");
        }

        store.Event(prospectId, "comment", ctx.UserId, null, null, Cut(text, 2000));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Скрыть из списка (не подходит ни на что) или вернуть.</summary>
    public async Task DismissAsync(RecruitmentContext ctx, Guid prospectId, bool dismiss, CancellationToken ct)
    {
        Manage(ctx);
        var p = await db.HhProspects.FirstOrDefaultAsync(x => x.Id == prospectId, ct) ?? throw new FieldNotFoundException("Найденный кандидат не найден.");
        p.Status = dismiss ? HhProspectStatus.Dismissed : p.CandidateId is not null ? HhProspectStatus.InBase : HhProspectStatus.Viewed;
        store.Event(prospectId, dismiss ? "dismissed" : "restored", ctx.UserId, null, null, dismiss ? "Скрыт из списка." : "Возвращён в список.");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// «Загрузить полное резюме» (кнопка HR, после подтверждения в окне): расходует 1 запрос пакета API HH и дневной лимит просмотров — в пределах
    /// суточного числа полных резюме. Без контактов. Оценки по этому резюме пересчитываются (если AI-анализ разрешён и не исчерпано суточное число).
    /// </summary>
    public async Task LoadFullAsync(RecruitmentContext ctx, Guid prospectId, Guid resumeRowId, CancellationToken ct)
    {
        Manage(ctx);
        var resume = await db.HhProspectResumes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == resumeRowId && r.ProspectId == prospectId, ct)
                     ?? throw new FieldNotFoundException("Резюме не найдено.");
        var permit = await store.PermitAsync(HhOperations.ResumeViewFound, true, null, ct);
        HhResumeData full;
        try
        {
            full = await hh.FoundResumeAsync(resume.ApiUrl ?? resume.ResumeId, permit, ctx.UserId, ct);
        }
        catch (HhBlockedException ex)
        {
            throw new FieldValidationException(ex.Message);
        }
        catch (HhApiException ex)
        {
            throw new FieldValidationException(ex.Message);
        }

        await store.RecordFullAsync(resumeRowId, full, ctx.UserId, ct);
        await evaluator.EvaluateProspectAsync(prospectId, ct); // по полному резюме — новая оценка правилами сразу, AI — в очереди
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.full_resume", nameof(HhProspect), prospectId.ToString(), new { resume.ResumeId }, ct);
        foreach (var matchId in await db.HhMatches.AsNoTracking().Where(m => m.ResumeRowId == resumeRowId).Select(m => m.Id).ToListAsync(ct))
        {
            try
            {
                await analysis.QueueMatchAsync(matchId, ctx.UserId, ct);
            }
            catch (FieldValidationException)
            {
                // AI-анализ не разрешён или исчерпано суточное число — оценка останется «ждёт»
            }
        }
    }

    /// <summary>
    /// «Добавить в базу OneBase» (и к вакансии): обычный приём кандидата (дубли по резюме HH и подтверждённым контактам, запрет связи), резюме
    /// HH — текстом в документы кандидата, отклик на вакансию. Кандидату ничего не отправляется.
    /// </summary>
    public async Task<Guid> AddToBaseAsync(RecruitmentContext ctx, Guid prospectId, HhAddToBaseInput input, CancellationToken ct)
    {
        Manage(ctx);
        var p = await db.HhProspects.FirstOrDefaultAsync(x => x.Id == prospectId, ct) ?? throw new FieldNotFoundException("Найденный кандидат не найден.");
        if (input.VacancyId is { } vid && !await db.Vacancies.AnyAsync(v => v.Id == vid && v.Status == VacancyStatus.Open, ct))
        {
            throw new FieldValidationException("Привязать можно только к открытой вакансии.");
        }

        var resumeRow = await db.HhProspectResumes.AsNoTracking().Where(r => r.ProspectId == prospectId)
            .OrderByDescending(r => input.VacancyId != null && db.HhMatches.Any(m => m.ResumeRowId == r.Id && m.VacancyId == input.VacancyId))
            .ThenByDescending(r => r.LastSeenAt).FirstAsync(ct);
        var data = HhSearchRules.FromDataJson(resumeRow.DataJson)!;
        var contacts = p.ProtectedContacts is null ? null : store.Unprotect(p.ProtectedContacts);
        var intakeContacts = new List<IntakeContact>();
        foreach (var c in contacts?.Contacts ?? [])
        {
            var kind = c.Kind.Contains("mail", StringComparison.OrdinalIgnoreCase) ? CandidateContactKind.Email
                : c.Kind is "phone" or "cell" or "work" or "home" ? CandidateContactKind.Phone : (CandidateContactKind?)null;
            if (kind is { } k && c.Value is { } value && RecruitmentRules.Normalize(k, value) is not null)
            {
                intakeContacts.Add(new IntakeContact(k, value, c.Verified));
            }
        }

        var name = contacts?.FullName ?? $"Кандидат HH: {data.Title ?? resumeRow.ResumeId[..Math.Min(8, resumeRow.ResumeId.Length)]}";
        var intake = await recruitment.IntakeAsync(new CandidateIntake(name, data.Area, null, null, intakeContacts, "hh", resumeRow.ResumeId,
            Cut(data.SiteUrl, 500), input.VacancyId, "hh"), ctx.UserId, ct);
        db.ChangeTracker.Clear();
        var now = clock.GetUtcNow();
        p = await db.HhProspects.FirstAsync(x => x.Id == prospectId, ct);
        (p.CandidateId, p.Status) = (intake.CandidateId, HhProspectStatus.InBase);
        if (input.VacancyId is { } vacancyId)
        {
            var application = await db.CandidateApplications.AsNoTracking().Where(a => a.CandidateId == intake.CandidateId && a.VacancyId == vacancyId)
                .Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
            var match = await db.HhMatches.FirstOrDefaultAsync(m => m.ProspectId == prospectId && m.VacancyId == vacancyId, ct);
            if (match is not null)
            {
                (match.Review, match.ApplicationId, match.ReviewedAt, match.ReviewedById) = (HhMatchReview.Added, application, now, ctx.UserId);
            }
        }

        store.Event(prospectId, "added_to_base", ctx.UserId, input.VacancyId, null,
            (intake.Created ? "Добавлен в базу OneBase" : "Уже был в базе OneBase — связан с карточкой")
            + (input.VacancyId is null ? "." : " и привязан к вакансии.") + (intake.DoNotContact ? " Внимание: по нему действует запрет связи." : string.Empty));
        await db.SaveChangesAsync(ct);

        // Резюме HH — текстом в документы кандидата (после привязки: сбой хранилища файлов не оставит человека непривязанным).
        var (text, _) = HhMatchRules.ResumeText(data);
        if (text.Length > 0)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            try
            {
                await recruitment.AddResumeAsync(intake.CandidateId, new RecruitmentUpload($"HH — {data.Title ?? "резюме"}.txt", "text/plain", bytes.Length, new MemoryStream(bytes)),
                    "hh", ctx.UserId, ct);
            }
            catch (FieldConflictException)
            {
                // то же резюме уже есть у кандидата
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                store.Event(prospectId, "comment", null, input.VacancyId, null, $"Резюме HH не приложено к карточке кандидата: {Cut(ex.Message, 300)}");
                await db.SaveChangesAsync(ct);
            }
        }

        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.hh_search.add_to_base", nameof(HhProspect), prospectId.ToString(),
            new { intake.CandidateId, intake.Created, input.VacancyId }, ct);
        return intake.CandidateId;
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

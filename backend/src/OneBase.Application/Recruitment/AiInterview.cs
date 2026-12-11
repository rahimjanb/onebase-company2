using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment.Jobs;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;

namespace OneBase.Application.Recruitment;

/// <summary>
/// AI-интервью по отклику: версия набора закрепляется за откликом с первого заданного вопроса (новая версия набора не меняет уже идущее
/// интервью); что AI-рекрутер спросил и как оценил ответы (0–10, компетенция, обоснование, подтверждённые знания, пробелы, нужен ли уточняющий
/// вопрос); сколько вопросов из набора можно задать в переписке; итоговый отчёт (метрики и рекомендация — по правилам, краткое резюме — AI).
/// Вопросы и ответы одного отклика не смешиваются с другими: всё привязано к отклику.
/// </summary>
public sealed class AiInterviewService(IAppDbContext db, RecruitmentJobQueue jobs, IAuditLogger audit, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<InterviewState?> StateAsync(Guid applicationId, CancellationToken ct)
    {
        var application = await db.CandidateApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (application is null)
        {
            return null;
        }

        var items = await db.AiInterviewItems.AsNoTracking().Where(i => i.ApplicationId == applicationId).OrderBy(i => i.AskedAt).ToListAsync(ct);
        var pinned = items.Select(i => i.SetId).FirstOrDefault(s => s is not null);
        var set = pinned is { } id
            ? await db.VacancyQuestionSets.AsNoTracking().Include(s => s.Questions).FirstOrDefaultAsync(s => s.Id == id, ct)
            : await db.VacancyQuestionSets.AsNoTracking().Include(s => s.Questions)
                .FirstOrDefaultAsync(s => s.VacancyId == application.VacancyId && s.Status == QuestionSetStatus.Active, ct);
        var settings = await AiQuestionsService.SettingsOfAsync(db, application.VacancyId, ct);
        return new InterviewState(applicationId, set, set?.Questions.OrderBy(q => q.Order).ToList() ?? [], items, settings.ChatBudget);
    }

    /// <summary>
    /// Ход AI-рекрутера: сначала оценки ответов из сообщения кандидата (к последнему заданному вопросу с этим кодом; ответ без заданного вопроса —
    /// новая запись «отвечено»), затем вопрос, который AI задаёт этим сообщением (из набора — если ещё не задан; уточняющий — к вопросу с кодом).
    /// Возвращает состояние после хода.
    /// </summary>
    public async Task<InterviewState?> RecordAsync(Guid applicationId, InterviewAsk? ask, IReadOnlyList<InterviewEvaluation> evaluations, string? language,
        Guid? conversationId, int? messageId, CancellationToken ct)
    {
        var state = await StateAsync(applicationId, ct);
        if (state is null || state.Set is null || ask is null && evaluations.Count == 0)
        {
            return state;
        }

        var application = await db.CandidateApplications.AsNoTracking().FirstAsync(a => a.Id == applicationId, ct);
        var now = clock.GetUtcNow();
        var items = await db.AiInterviewItems.Where(i => i.ApplicationId == applicationId).OrderBy(i => i.AskedAt).ToListAsync(ct);
        var byCode = state.Questions.ToDictionary(q => q.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var e in evaluations.Take(5))
        {
            var code = Code(e.QuestionCode);
            var item = items.LastOrDefault(i => i.Status == "asked" && (code is null || string.Equals(i.QuestionCode, code, StringComparison.OrdinalIgnoreCase)));
            if (item is null && code is not null && byCode.TryGetValue(code, out var q) && !items.Any(i => i.QuestionId == q.Id && i.Status != "asked"))
            {
                // Кандидат сам рассказал то, о чём вопрос набора (без вопроса) — ответ засчитывается.
                item = NewItem(application, state.Set, q, q.Text, q.Category, now, language, conversationId);
                db.AiInterviewItems.Add(item);
                items.Add(item);
            }

            if (item is null)
            {
                continue;
            }

            item.AnswerText = Cut(e.Answer, 2000);
            item.AnsweredAt = now;
            item.MessageId = messageId;
            item.Language = language ?? item.Language;
            item.Competency = Cut(e.Competency, 200) ?? item.Competency;
            item.Rationale = Cut(e.Rationale, 1000);
            item.ConfirmedJson = List(e.Confirmed);
            item.GapsJson = List(e.Gaps);
            item.NeedsFollowUp = e.FollowUp;
            item.Score = e.Score is { } s ? Math.Clamp(s, 0, 10) : null;
            item.Status = e.Skipped || item.Score is null ? "skipped" : "answered";
        }

        if (ask is not null)
        {
            var code = Code(ask.QuestionCode);
            var parent = Code(ask.FollowUpOf);
            if (code is not null && byCode.TryGetValue(code, out var q) && !items.Any(i => i.QuestionId == q.Id))
            {
                db.AiInterviewItems.Add(NewItem(application, state.Set, q, q.Text, q.Category, now, language, conversationId));
            }
            else if (parent is not null && items.LastOrDefault(i => string.Equals(i.QuestionCode, parent, StringComparison.OrdinalIgnoreCase)) is { } of
                     && !string.IsNullOrWhiteSpace(ask.Text))
            {
                var clarifying = NewItem(application, state.Set, null, Cut(ask.Text, 1000)!, AiQuestionRules.Clarifying, now, language, conversationId);
                clarifying.QuestionCode = of.QuestionCode;
                clarifying.ParentItemId = of.Id;
                clarifying.Competency = of.Competency;
                db.AiInterviewItems.Add(clarifying);
            }
        }

        await db.SaveChangesAsync(ct);
        return await StateAsync(applicationId, ct);
    }

    private static AiInterviewItem NewItem(CandidateApplication a, VacancyQuestionSet set, VacancyQuestion? q, string text, string category, DateTimeOffset now,
        string? language, Guid? conversationId) => new()
    {
        ApplicationId = a.Id,
        CandidateId = a.CandidateId,
        VacancyId = a.VacancyId,
        SetId = set.Id,
        QuestionId = q?.Id,
        QuestionCode = q?.Code,
        Category = category,
        Competency = q?.Competency,
        QuestionText = text,
        Status = "asked",
        AskedAt = now,
        Language = language,
        ConversationId = conversationId,
    };

    private static string? Code(string? code) => code?.Trim().ToUpperInvariant() is { Length: > 0 and <= 8 } c ? c : null;

    private static string? List(IReadOnlyList<string> values)
    {
        var clean = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim().Length <= 200 ? v.Trim() : v.Trim()[..200]).Distinct().Take(10).ToList();
        return clean.Count == 0 ? null : JsonSerializer.Serialize(clean);
    }

    private static IReadOnlyList<string> List(string? json)
    {
        try
        {
            return json is null ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Cut(string? s, int max) => s?.Trim() is { Length: > 0 } t ? (t.Length <= max ? t : t[..max]) : null;

    /// <summary>Итоговый отчёт — в очередь (один на число отвеченных вопросов и повод: повторный ход с тем же итогом второго не ставит).</summary>
    public async Task<bool> RequestReportAsync(Guid applicationId, string trigger, Guid? actorId, CancellationToken ct)
    {
        var answered = await db.AiInterviewItems.CountAsync(i => i.ApplicationId == applicationId && i.Status == "answered", ct);
        return await jobs.EnqueueAsync(RecruitmentQueues.InterviewReport, $"report:{applicationId:N}:{answered}:{trigger}", applicationId,
            JsonSerializer.Serialize(new { trigger, actorId }), trigger == "auto" ? TimeSpan.FromSeconds(20) : null, ct: ct);
    }

    /// <summary>«Сформировать отчёт» в карточке кандидата (HR).</summary>
    public async Task<AiInterviewView> RequestReportAsync(RecruitmentContext ctx, Guid applicationId, CancellationToken ct)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Отчёт формирует HR.");
        }

        var application = await db.CandidateApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, ct) ?? throw new FieldNotFoundException("Отклик не найден.");
        await RequestReportAsync(applicationId, "hr", ctx.UserId, ct);
        return await ViewAsync(ctx, application.CandidateId, ct);
    }

    /// <summary>
    /// Отчёт: сколько задано и отвечено, средняя и по категориям, сильные компетенции (от 8), пробелы (из ответов до 6 и компетенции до 4), что
    /// проверить на живом собеседовании (незаданные профессиональные, технические и ситуационные вопросы набора, ответы, где нужен уточняющий
    /// вопрос, и ответы на 4–6), рекомендация по правилам и краткое резюме от AI (не удалось — отчёт без него, с причиной).
    /// </summary>
    public async Task<AiInterviewReport> BuildReportAsync(Guid applicationId, string trigger, Guid? actorId, IInterviewReportWriter? writer, CancellationToken ct)
    {
        var application = await db.CandidateApplications.AsNoTracking().Include(a => a.Vacancy).Include(a => a.Candidate).FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                          ?? throw new RecruitmentJobFailure("Отклик удалён.");
        var state = await StateAsync(applicationId, ct) ?? throw new RecruitmentJobFailure("Отклик удалён.");
        var items = state.Items;
        var byId = items.ToDictionary(i => i.Id);
        string CategoryOf(AiInterviewItem i) => i.Category == AiQuestionRules.Clarifying && i.ParentItemId is { } p && byId.TryGetValue(p, out var parent) ? parent.Category : i.Category;
        var answered = items.Where(i => i.Status == "answered" && i.Score is not null).ToList();
        decimal? average = answered.Count == 0 ? null : Math.Round((decimal)answered.Average(i => i.Score!.Value), 2);
        var categories = answered.GroupBy(CategoryOf).ToDictionary(g => g.Key, g => Math.Round((decimal)g.Average(i => i.Score!.Value), 2));
        var competencies = answered.Where(i => i.Competency is not null).GroupBy(i => i.Competency!).Select(g => (Name: g.Key, Avg: g.Average(i => i.Score!.Value))).ToList();
        var strong = competencies.Where(c => c.Avg >= 8).OrderByDescending(c => c.Avg).Select(c => c.Name).Take(6).ToList();
        var gaps = answered.Where(i => i.Score <= 6).SelectMany(i => List(i.GapsJson))
            .Concat(competencies.Where(c => c.Avg <= 4).Select(c => c.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        var askedQuestions = items.Where(i => i.QuestionId is not null).Select(i => i.QuestionId!.Value).ToHashSet();
        var toVerify = state.Questions.Where(q => AiQuestionRules.CoreCategories.Contains(q.Category) && !askedQuestions.Contains(q.Id)).Take(5).Select(q => q.Text)
            .Concat(answered.Where(i => i.NeedsFollowUp || i.Score is >= 4 and <= 6).Select(i => $"Уточнить: {i.QuestionText}"))
            .Distinct().Take(8).ToList();
        var coreFailure = answered.Any(i => AiQuestionRules.CoreCategories.Contains(CategoryOf(i)) && i.Score <= 3);
        var recommendation = AiQuestionRules.Recommendation(answered.Count, average, coreFailure);

        AiInterviewSummary? summary = null;
        string? model = null;
        string? error = null;
        if (writer is not null && items.Count > 0)
        {
            try
            {
                var resume = await db.CandidateResumes.AsNoTracking().Where(r => r.CandidateId == application.CandidateId && r.Text != null && r.DocumentType != "id_document")
                    .OrderByDescending(r => r.CreatedAt).Select(r => r.Text).FirstOrDefaultAsync(ct);
                (summary, model) = await writer.WriteAsync(new InterviewReportRequest(application.Candidate!, application.Vacancy!, items,
                    resume is { Length: > 6000 } ? resume[..6000] : resume, application.Candidate!.Notes), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                error = $"Краткое резюме AI не получено: {ex.Message}";
            }
        }

        // Без AI — что известно из профиля резюме (ожидания по зарплате, последняя должность).
        summary ??= new AiInterviewSummary(application.Candidate!.LastJob, [], [], [], application.Candidate.SalaryExpectation, null);
        var report = new AiInterviewReport
        {
            ApplicationId = applicationId,
            CandidateId = application.CandidateId,
            VacancyId = application.VacancyId,
            SetId = state.Set?.Id,
            Trigger = trigger,
            Asked = items.Count,
            Answered = answered.Count,
            AverageScore = average,
            CategoryScoresJson = JsonSerializer.Serialize(categories),
            StrongJson = JsonSerializer.Serialize(strong),
            GapsJson = JsonSerializer.Serialize(gaps),
            ToVerifyJson = JsonSerializer.Serialize(toVerify),
            SummaryJson = JsonSerializer.Serialize(summary, Json),
            Recommendation = recommendation,
            Model = model,
            Error = error is { Length: > 1000 } e ? e[..1000] : error,
            CreatedById = actorId,
            CreatedAt = clock.GetUtcNow(),
        };
        db.AiInterviewReports.Add(report);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(actorId is null ? ActorType.System : ActorType.User, actorId?.ToString() ?? "recruitment", "recruitment.ai_interview.report",
            nameof(CandidateApplication), applicationId.ToString(), new { report.Answered, report.AverageScore, report.Recommendation, trigger }, ct);
        return report;
    }

    public async Task<AiInterviewView> ViewAsync(RecruitmentContext ctx, Guid candidateId, CancellationToken ct)
    {
        if (!ctx.CanRead)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }

        var applications = await db.CandidateApplications.AsNoTracking().Include(a => a.Vacancy).Where(a => a.CandidateId == candidateId)
            .OrderByDescending(a => a.StageChangedAt).ToListAsync(ct);
        var ids = applications.Select(a => a.Id).ToList();
        var items = await db.AiInterviewItems.AsNoTracking().Where(i => ids.Contains(i.ApplicationId)).OrderBy(i => i.AskedAt).ToListAsync(ct);
        var reports = await db.AiInterviewReports.AsNoTracking().Where(r => ids.Contains(r.ApplicationId)).OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
        var pending = await db.RecruitmentJobs.AsNoTracking()
            .Where(j => j.Queue == RecruitmentQueues.InterviewReport && ids.Contains(j.RelatedId) && (j.Status == RecruitmentJobStatus.Pending || j.Status == RecruitmentJobStatus.Running))
            .Select(j => j.RelatedId).ToListAsync(ct);
        var setIds = items.Where(i => i.SetId is not null).Select(i => i.SetId!.Value).Distinct().ToList();
        var versions = await db.VacancyQuestionSets.AsNoTracking().Where(s => setIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Version, ct);
        var result = new List<AiInterviewApplicationView>();
        foreach (var a in applications)
        {
            var mine = items.Where(i => i.ApplicationId == a.Id).ToList();
            var report = reports.FirstOrDefault(r => r.ApplicationId == a.Id);
            var settings = await AiQuestionsService.SettingsOfAsync(db, a.VacancyId, ct);
            result.Add(new AiInterviewApplicationView(a.Id, a.VacancyId, a.Vacancy?.Code ?? "—", a.Vacancy?.Title ?? "—",
                mine.Select(i => i.SetId).FirstOrDefault(s => s is not null) is { } set && versions.TryGetValue(set, out var v) ? v : null, settings.ChatBudget,
                mine.Select(i => new AiInterviewItemView(i.Id, i.QuestionCode, i.Category, AiQuestionRules.CategoryLabel(i.Category), i.Competency, i.QuestionText, i.Status,
                    i.AskedAt, i.AnswerText, i.AnsweredAt, i.Score, i.Score is { } s ? AiQuestionRules.ScoreLabel(s) : null, i.Rationale, List(i.ConfirmedJson),
                    List(i.GapsJson), i.NeedsFollowUp, i.Language, i.ParentItemId)).ToList(),
                report is null ? null : ReportView(report), pending.Contains(a.Id)));
        }

        return new AiInterviewView(candidateId, result, ctx.CanManage);
    }

    private static AiInterviewReportView ReportView(AiInterviewReport r)
    {
        Dictionary<string, decimal> categories;
        AiInterviewSummary? summary;
        try
        {
            categories = r.CategoryScoresJson is null ? [] : JsonSerializer.Deserialize<Dictionary<string, decimal>>(r.CategoryScoresJson) ?? [];
            summary = r.SummaryJson is null ? null : JsonSerializer.Deserialize<AiInterviewSummary>(r.SummaryJson, Json);
        }
        catch (JsonException)
        {
            (categories, summary) = ([], null);
        }

        return new AiInterviewReportView(r.Id, r.CreatedAt, r.Trigger, r.Asked, r.Answered, r.AverageScore, categories, List(r.StrongJson), List(r.GapsJson),
            List(r.ToVerifyJson), summary, r.Recommendation, AiQuestionRules.RecommendationLabel(r.Recommendation), r.Error);
    }
}

/// <summary>Очередь hr.interview.report: итоговый отчёт AI-интервью (краткое резюме — платный вызов hr.interview.report, если AI подключён).</summary>
public sealed class AiInterviewReportJob(AiInterviewService interviews, IEnumerable<IInterviewReportWriter> writers, ILogger<AiInterviewReportJob> logger)
    : IRecruitmentJobHandler
{
    public string Queue => RecruitmentQueues.InterviewReport;

    public async Task RunAsync(RecruitmentJob job, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(job.Payload ?? "{}");
        var trigger = payload.RootElement.TryGetProperty("trigger", out var t) && t.GetString() is { } s ? s : "auto";
        Guid? actor = payload.RootElement.TryGetProperty("actorId", out var a) && a.ValueKind == JsonValueKind.String && Guid.TryParse(a.GetString(), out var g) ? g : null;
        var report = await interviews.BuildReportAsync(job.RelatedId, trigger, actor, writers.FirstOrDefault(), ct);
        logger.LogInformation("AI-интервью: отчёт по отклику {Application} — {Recommendation}", job.RelatedId, report.Recommendation);
    }

    public Task OnFailedAsync(RecruitmentJob job, string error, CancellationToken ct) => Task.CompletedTask;
}

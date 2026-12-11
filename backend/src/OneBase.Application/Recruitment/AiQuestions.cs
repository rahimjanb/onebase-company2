using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment.Jobs;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;

namespace OneBase.Application.Recruitment;

// ---------- Модели ----------

public sealed record AiQuestionSettingsView(string Level, string Difficulty, IReadOnlyDictionary<string, int> Counts, IReadOnlyDictionary<string, string> Categories,
    int ChatBudget, bool AutoGenerate);

public sealed record AiQuestionView(Guid Id, string Code, int Order, string Category, string CategoryLabel, string Competency, string Text, string Difficulty,
    string? Expected, string Origin, bool Approved);

/// <summary>Версия набора: вопросы, профиль компетенций (JSON анализа вакансии), сколько ответов кандидатов по ней.</summary>
public sealed record AiQuestionSetView(Guid Id, int Version, string Status, string Origin, DateTimeOffset CreatedAt, string? CreatedBy, string? Note, string? Model,
    string? Error, JsonElement? Profile, IReadOnlyList<AiQuestionView> Questions, int Answers);

public sealed record AiQuestionVersionRow(Guid Id, int Version, string Status, string Origin, DateTimeOffset CreatedAt, int Questions, int Answers, string? Note, string? Error);

/// <summary>
/// Вкладка «AI-вопросы» вакансии: настройки, действующая версия, все версии, устарел ли набор (вакансия или настройки изменились после него),
/// идёт ли генерация, последняя ошибка, есть ли в вакансии описание или требования.
/// </summary>
public sealed record AiQuestionsView(Guid VacancyId, AiQuestionSettingsView Settings, AiQuestionSetView? Active, IReadOnlyList<AiQuestionVersionRow> Versions,
    bool Outdated, bool Generating, string? LastError, bool HasSubstance, bool CanManage);

public sealed record AiQuestionSettingsInput(string? Level, string? Difficulty, Dictionary<string, int>? Counts, Dictionary<string, string>? Categories, int? ChatBudget,
    bool? AutoGenerate);

public sealed record AiQuestionInput(string Category, string? Competency, string Text, string? Difficulty, string? Expected, bool Approved, string? Origin);

/// <summary>Сохранить версию набора (правка HR): весь список вопросов; BasedOnSetId — версия, от которой правили (профиль переносится).</summary>
public sealed record SaveQuestionsInput(IReadOnlyList<AiQuestionInput> Questions, string? Note, Guid? BasedOnSetId);

public sealed record AiInterviewItemView(Guid Id, string? Code, string Category, string CategoryLabel, string? Competency, string Question, string Status,
    DateTimeOffset AskedAt, string? Answer, DateTimeOffset? AnsweredAt, int? Score, string? ScoreLabel, string? Rationale, IReadOnlyList<string> Confirmed,
    IReadOnlyList<string> Gaps, bool NeedsFollowUp, string? Language, Guid? ParentItemId);

public sealed record AiInterviewSummary(string? Experience, IReadOnlyList<string> Skills, IReadOnlyList<string> Strengths, IReadOnlyList<string> Weaknesses,
    string? Salary, string? Fit);

public sealed record AiInterviewReportView(Guid Id, DateTimeOffset CreatedAt, string Trigger, int Asked, int Answered, decimal? Average,
    IReadOnlyDictionary<string, decimal> CategoryScores, IReadOnlyList<string> Strong, IReadOnlyList<string> Gaps, IReadOnlyList<string> ToVerify,
    AiInterviewSummary? Summary, string Recommendation, string RecommendationLabel, string? Error);

public sealed record AiInterviewApplicationView(Guid ApplicationId, Guid VacancyId, string VacancyCode, string VacancyTitle, int? SetVersion, int Budget,
    IReadOnlyList<AiInterviewItemView> Items, AiInterviewReportView? Report, bool ReportPending);

/// <summary>Вкладка «AI-интервью» кандидата: по каждому отклику — вопросы и ответы с оценками, последний отчёт.</summary>
public sealed record AiInterviewView(Guid CandidateId, IReadOnlyList<AiInterviewApplicationView> Applications, bool CanManage);

/// <summary>Какой вопрос AI-рекрутер задаёт этим сообщением: из набора (код) или уточняющий к вопросу (код), Text — сообщение кандидату.</summary>
public sealed record InterviewAsk(string? QuestionCode, string? FollowUpOf, string? Text);

/// <summary>Оценка ответа кандидата моделью: на какой вопрос, суть ответа, 0–10, компетенция, обоснование, подтверждено, пробелы, нужен ли уточняющий.</summary>
public sealed record InterviewEvaluation(string? QuestionCode, string? Answer, int? Score, string? Competency, string? Rationale, IReadOnlyList<string> Confirmed,
    IReadOnlyList<string> Gaps, bool FollowUp, bool Skipped);

/// <summary>Интервью по отклику: версия набора (закреплена за откликом с первого вопроса), вопросы, заданные и отвеченные, сколько можно задать.</summary>
public sealed record InterviewState(Guid ApplicationId, VacancyQuestionSet? Set, IReadOnlyList<VacancyQuestion> Questions, IReadOnlyList<AiInterviewItem> Items, int Budget)
{
    public int Asked => Items.Count(i => i.Category != AiQuestionRules.Clarifying);
    public int Answered => Items.Count(i => i.Status == "answered");
    public bool BudgetReached => Asked >= Budget;
}

// ---------- AI: генерация и отчёт (реализации — OneBase.AI) ----------

/// <summary>Что дать генератору: вакансия, отдел, настройки, вопросы HR, которые сохраняются, и вопросы, которые не повторять.</summary>
public sealed record QuestionGenerationRequest(Vacancy Vacancy, string? Department, AiQuestionRules.Settings Settings, IReadOnlyList<AiQuestionRules.Draft> Keep,
    IReadOnlyList<string> Avoid);

public sealed record GeneratedQuestions(string? ProfileJson, IReadOnlyList<AiQuestionRules.Draft> Questions, string Model, int InputTokens, int OutputTokens);

public interface IVacancyQuestionGenerator
{
    Task<GeneratedQuestions> GenerateAsync(QuestionGenerationRequest request, CancellationToken ct);
}

public sealed record InterviewReportRequest(Candidate Candidate, Vacancy Vacancy, IReadOnlyList<AiInterviewItem> Items, string? Resume, string? Notes);

public interface IInterviewReportWriter
{
    /// <summary>Краткое резюме кандидата по интервью и резюме (опыт, навыки, сильные и слабые стороны, ожидания по зарплате, соответствие).</summary>
    Task<(AiInterviewSummary Summary, string Model)> WriteAsync(InterviewReportRequest request, CancellationToken ct);
}

/// <summary>
/// AI-вопросы вакансии: настройки, версии наборов (не перезаписываются: правка и новая генерация — новая версия, действующая одна), генерация
/// в очереди заданий (при создании и открытии вакансии — сама, если включено и есть описание; по команде HR — всегда), защита от повторной
/// генерации по тем же данным, правка HR, возврат к прежней версии.
/// </summary>
public sealed class AiQuestionsService(IAppDbContext db, RecruitmentJobQueue jobs, IAuditLogger audit, TimeProvider clock)
{
    public const string Queue = RecruitmentQueues.Questions;

    private static void Read(RecruitmentContext ctx)
    {
        if (!ctx.CanRead)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }
    }

    private static void Manage(RecruitmentContext ctx)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("AI-вопросы меняет HR.");
        }
    }

    private async Task<(Vacancy Vacancy, string? Department)> VacancyAsync(Guid id, CancellationToken ct)
    {
        var v = await db.Vacancies.AsNoTracking().Include(x => x.Department).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Вакансия не найдена.");
        return (v, v.Department?.Name);
    }

    public static async Task<AiQuestionRules.Settings> SettingsOfAsync(IAppDbContext db, Guid vacancyId, CancellationToken ct) =>
        AiQuestionRules.Of(await db.VacancyQuestionSettings.AsNoTracking().FirstOrDefaultAsync(s => s.VacancyId == vacancyId, ct));

    public async Task<AiQuestionsView> ViewAsync(RecruitmentContext ctx, Guid vacancyId, CancellationToken ct)
    {
        Read(ctx);
        var (vacancy, department) = await VacancyAsync(vacancyId, ct);
        var settings = await SettingsOfAsync(db, vacancyId, ct);
        var sets = await db.VacancyQuestionSets.AsNoTracking().Where(s => s.VacancyId == vacancyId).OrderByDescending(s => s.Version)
            .Select(s => new { s.Id, s.Version, s.Status, s.Origin, s.CreatedAt, s.Note, s.Error, s.SourceHash, Questions = s.Questions.Count }).ToListAsync(ct);
        var ids = sets.Select(s => s.Id).ToList();
        var answers = await db.AiInterviewItems.AsNoTracking().Where(i => i.SetId != null && ids.Contains(i.SetId.Value) && i.Status == "answered")
            .GroupBy(i => i.SetId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var active = sets.FirstOrDefault(s => s.Status == QuestionSetStatus.Active);
        var generating = await db.RecruitmentJobs.AsNoTracking()
            .AnyAsync(j => j.Queue == Queue && j.RelatedId == vacancyId && (j.Status == RecruitmentJobStatus.Pending || j.Status == RecruitmentJobStatus.Running), ct);
        var lastFailed = sets.FirstOrDefault(s => s.Status == QuestionSetStatus.Failed);
        return new AiQuestionsView(vacancyId, View(settings), active is null ? null : await SetAsync(active.Id, answers.GetValueOrDefault(active.Id), ct),
            sets.Where(s => s.Status != QuestionSetStatus.Generating)
                .Select(s => new AiQuestionVersionRow(s.Id, s.Version, s.Status.ToString(), s.Origin, s.CreatedAt, s.Questions, answers.GetValueOrDefault(s.Id), s.Note, s.Error))
                .ToList(),
            active is not null && active.SourceHash != AiQuestionRules.SourceHash(vacancy, department, settings), generating,
            lastFailed is not null && (active is null || lastFailed.Version > active.Version) ? lastFailed.Error : null, AiQuestionRules.HasSubstance(vacancy), ctx.CanManage);
    }

    public async Task<AiQuestionSetView> VersionAsync(RecruitmentContext ctx, Guid vacancyId, Guid setId, CancellationToken ct)
    {
        Read(ctx);
        if (!await db.VacancyQuestionSets.AnyAsync(s => s.Id == setId && s.VacancyId == vacancyId, ct))
        {
            throw new FieldNotFoundException("Версия не найдена.");
        }

        var answers = await db.AiInterviewItems.CountAsync(i => i.SetId == setId && i.Status == "answered", ct);
        return await SetAsync(setId, answers, ct);
    }

    private async Task<AiQuestionSetView> SetAsync(Guid id, int answers, CancellationToken ct)
    {
        var s = await db.VacancyQuestionSets.AsNoTracking().Include(x => x.Questions).FirstAsync(x => x.Id == id, ct);
        var author = s.CreatedById is { } u ? await db.Users.AsNoTracking().Where(x => x.Id == u).Select(x => x.FullName).FirstOrDefaultAsync(ct) : null;
        JsonElement? profile = null;
        if (s.ProfileJson is { } json)
        {
            try
            {
                profile = JsonSerializer.Deserialize<JsonElement>(json);
            }
            catch (JsonException)
            {
                // профиль не по формату — без него
            }
        }

        return new AiQuestionSetView(s.Id, s.Version, s.Status.ToString(), s.Origin, s.CreatedAt, author, s.Note, s.Model, s.Error, profile,
            s.Questions.OrderBy(q => q.Order).Select(q => new AiQuestionView(q.Id, q.Code, q.Order, q.Category, AiQuestionRules.CategoryLabel(q.Category), q.Competency, q.Text,
                q.Difficulty, q.Expected, q.Origin, q.Approved)).ToList(), answers);
    }

    private static AiQuestionSettingsView View(AiQuestionRules.Settings s) => new(s.Level, s.Difficulty, s.Counts, s.Modes, s.ChatBudget, s.AutoGenerate);

    public async Task<AiQuestionsView> SaveSettingsAsync(RecruitmentContext ctx, Guid vacancyId, AiQuestionSettingsInput input, CancellationToken ct)
    {
        Manage(ctx);
        await VacancyAsync(vacancyId, ct);
        var current = await SettingsOfAsync(db, vacancyId, ct);
        if (input.Level is { } level && !AiQuestionRules.Levels.Contains(level))
        {
            throw new FieldValidationException("Уровень: авто, junior, middle, senior или lead.");
        }

        if (input.Difficulty is { } difficulty && !AiQuestionRules.Difficulties.Contains(difficulty))
        {
            throw new FieldValidationException("Сложность: авто, базовая, средняя или высокая.");
        }

        var counts = AiQuestionRules.Categories.ToDictionary(c => c, c => input.Counts is { } m && m.TryGetValue(c, out var n)
            ? n >= AiQuestionRules.Ranges[c].Min && n <= AiQuestionRules.Ranges[c].Max
                ? n
                : throw new FieldValidationException($"«{AiQuestionRules.CategoryLabel(c)}»: от {AiQuestionRules.Ranges[c].Min} до {AiQuestionRules.Ranges[c].Max} вопросов.")
            : current.Counts[c]);
        var modes = AiQuestionRules.Categories.ToDictionary(c => c, c => input.Categories is { } m && m.TryGetValue(c, out var v)
            ? AiQuestionRules.Modes.Contains(v) ? v : throw new FieldValidationException("Категория: всегда, нет или по должности.")
            : current.Modes[c]);
        if (modes.All(m => m.Value == "off"))
        {
            throw new FieldValidationException("Оставьте хотя бы одну категорию вопросов.");
        }

        var budget = input.ChatBudget ?? current.ChatBudget;
        if (budget is < 1 or > 30)
        {
            throw new FieldValidationException("Вопросов в переписке — от 1 до 30.");
        }

        var row = await db.VacancyQuestionSettings.FirstOrDefaultAsync(s => s.VacancyId == vacancyId, ct);
        if (row is null)
        {
            row = new VacancyQuestionSettings { VacancyId = vacancyId };
            db.VacancyQuestionSettings.Add(row);
        }

        row.Level = input.Level ?? current.Level;
        row.Difficulty = input.Difficulty ?? current.Difficulty;
        row.CountsJson = AiQuestionRules.Json(counts);
        row.CategoriesJson = AiQuestionRules.Json(modes);
        row.ChatBudget = budget;
        row.AutoGenerate = input.AutoGenerate ?? current.AutoGenerate;
        row.UpdatedAt = clock.GetUtcNow();
        row.UpdatedById = ctx.UserId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.ai_questions.settings", nameof(Vacancy), vacancyId.ToString(),
            new { row.Level, row.Difficulty, row.ChatBudget, row.AutoGenerate }, ct);
        return await ViewAsync(ctx, vacancyId, ct);
    }

    /// <summary>
    /// «Сгенерировать новый набор» (HR): задание в очереди. По тем же данным — новая формулировка (прежние вопросы, кроме утверждённых, не
    /// повторяются); идёт генерация по тем же данным — второе задание не ставится.
    /// </summary>
    public async Task<AiQuestionsView> GenerateAsync(RecruitmentContext ctx, Guid vacancyId, CancellationToken ct)
    {
        Manage(ctx);
        var (vacancy, department) = await VacancyAsync(vacancyId, ct);
        var hash = AiQuestionRules.SourceHash(vacancy, department, await SettingsOfAsync(db, vacancyId, ct));
        var queued = await jobs.EnqueueAsync(Queue, $"questions:{vacancyId:N}:{hash[..16]}:hr", vacancyId,
            JsonSerializer.Serialize(new QuestionJobPayload(false, true, hash, ctx.UserId)), ct: ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.ai_questions.generate", nameof(Vacancy), vacancyId.ToString(), new { queued }, ct);
        return await ViewAsync(ctx, vacancyId, ct);
    }

    /// <summary>
    /// Автоматическая генерация (создание, правка, открытие вакансии): включена в настройках, в вакансии есть описание или требования, действующего
    /// набора ещё нет, генерация не идёт. Правка вакансии с действующим набором — набор только «устаревает» (новую версию запускает HR).
    /// </summary>
    public static async Task<bool> RequestAutoAsync(IAppDbContext db, TimeProvider clock, Guid vacancyId, CancellationToken ct)
    {
        var vacancy = await db.Vacancies.AsNoTracking().Include(v => v.Department).FirstOrDefaultAsync(v => v.Id == vacancyId, ct);
        var settings = await SettingsOfAsync(db, vacancyId, ct);
        if (vacancy is null || !settings.AutoGenerate || !AiQuestionRules.HasSubstance(vacancy) || vacancy.Status == VacancyStatus.Closed
            || await db.VacancyQuestionSets.AnyAsync(s => s.VacancyId == vacancyId && s.Status == QuestionSetStatus.Active, ct))
        {
            return false;
        }

        var hash = AiQuestionRules.SourceHash(vacancy, vacancy.Department?.Name, settings);
        return await new RecruitmentJobQueue(db, clock).EnqueueAsync(Queue, $"questions:{vacancyId:N}:{hash[..16]}:auto", vacancyId,
            JsonSerializer.Serialize(new QuestionJobPayload(true, false, hash, null)), TimeSpan.FromSeconds(30), ct: ct);
    }

    /// <summary>
    /// Сохранить версию (правка HR): весь список вопросов — новая действующая версия, прежняя — в архив; ответы кандидатов остаются при своих
    /// версиях. Повторы (в том числе одинаковые по смыслу) и пустые вопросы — ошибка с перечнем.
    /// </summary>
    public async Task<AiQuestionsView> SaveVersionAsync(RecruitmentContext ctx, Guid vacancyId, SaveQuestionsInput input, CancellationToken ct)
    {
        Manage(ctx);
        var (vacancy, department) = await VacancyAsync(vacancyId, ct);
        if (input.Questions is not { Count: > 0 })
        {
            throw new FieldValidationException("Добавьте хотя бы один вопрос.");
        }

        if (input.Questions.Count > AiQuestionRules.MaxQuestions)
        {
            throw new FieldValidationException($"Не больше {AiQuestionRules.MaxQuestions} вопросов в наборе.");
        }

        var drafts = new List<AiQuestionRules.Draft>();
        foreach (var q in input.Questions)
        {
            var category = q.Category?.Trim().ToLowerInvariant() ?? string.Empty;
            if (!AiQuestionRules.Categories.Contains(category))
            {
                throw new FieldValidationException("Категория вопроса: общие, профессиональные, ситуационные, технические, поведенческие или управленческие.");
            }

            var text = q.Text?.Trim() ?? string.Empty;
            if (text.Length < 10 || text.Length > AiQuestionRules.MaxText)
            {
                throw new FieldValidationException($"Текст вопроса — от 10 до {AiQuestionRules.MaxText} символов: «{(text.Length > 40 ? text[..40] + "…" : text)}».");
            }

            var twin = drafts.FirstOrDefault(d => AiQuestionRules.Same(d.Text, text));
            if (twin is not null)
            {
                throw new FieldValidationException($"Повтор: «{text}» и «{twin.Text}» — одинаковые вопросы. Оставьте один.");
            }

            drafts.Add(new AiQuestionRules.Draft(category, string.IsNullOrWhiteSpace(q.Competency) ? AiQuestionRules.CategoryLabel(category) : q.Competency.Trim(), text,
                AiQuestionRules.QuestionDifficulties.Contains(q.Difficulty) ? q.Difficulty! : "standard", string.IsNullOrWhiteSpace(q.Expected) ? null : q.Expected.Trim(),
                q.Origin == "ai" ? "ai" : "hr", q.Approved));
        }

        var basedOn = input.BasedOnSetId is { } b
            ? await db.VacancyQuestionSets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == b && s.VacancyId == vacancyId, ct)
            : null;
        var settings = await SettingsOfAsync(db, vacancyId, ct);
        var set = await AddVersionAsync(vacancyId, drafts, drafts.Any(d => d.Origin == "ai") ? "ai+hr" : "hr", AiQuestionRules.SourceHash(vacancy, department, settings),
            settings, basedOn?.ProfileJson, null, 0, 0, Clean(input.Note, 500) ?? "Правка HR", basedOn?.Id, ctx.UserId, ct);
        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.ai_questions.saved", nameof(Vacancy), vacancyId.ToString(),
            new { set.Version, questions = drafts.Count }, ct);
        return await ViewAsync(ctx, vacancyId, ct);
    }

    /// <summary>Сделать прежнюю версию снова действующей (повторное использование утверждённого набора).</summary>
    public async Task<AiQuestionsView> ActivateAsync(RecruitmentContext ctx, Guid vacancyId, Guid setId, CancellationToken ct)
    {
        Manage(ctx);
        await using (var tx = await db.LockedTransactionAsync([LockKey(vacancyId)], ct))
        {
            // Статусы — прямо в базе: версия могла остаться в контексте с прежним статусом (сохранили в этом же запросе), и изменение не записалось бы.
            var status = await db.VacancyQuestionSets.AsNoTracking().Where(s => s.Id == setId && s.VacancyId == vacancyId).Select(s => (QuestionSetStatus?)s.Status)
                             .FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Версия не найдена.");
            if (status is QuestionSetStatus.Failed or QuestionSetStatus.Generating)
            {
                throw new FieldValidationException("Эта версия не содержит вопросов.");
            }

            await db.VacancyQuestionSets.Where(s => s.VacancyId == vacancyId && s.Status == QuestionSetStatus.Active && s.Id != setId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, QuestionSetStatus.Archived), ct);
            var now = clock.GetUtcNow();
            await db.VacancyQuestionSets.Where(s => s.Id == setId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, QuestionSetStatus.Active).SetProperty(s => s.ActivatedAt, now), ct);
            await tx.CommitAsync(ct);
        }

        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.ai_questions.activated", nameof(Vacancy), vacancyId.ToString(), new { setId }, ct);
        return await ViewAsync(ctx, vacancyId, ct);
    }

    public static long LockKey(Guid vacancyId) => BitConverter.ToInt64(vacancyId.ToByteArray(), 0) ^ 0x5157_4149_5154_4e53; // «QSTN»

    /// <summary>Новая действующая версия (под блокировкой вакансии): номер — следующий, прежняя действующая — в архив.</summary>
    public async Task<VacancyQuestionSet> AddVersionAsync(Guid vacancyId, IReadOnlyList<AiQuestionRules.Draft> questions, string origin, string sourceHash,
        AiQuestionRules.Settings settings, string? profileJson, string? model, int input, int output, string? note, Guid? basedOn, Guid? actorId, CancellationToken ct)
    {
        await using var tx = await db.LockedTransactionAsync([LockKey(vacancyId)], ct);
        var version = (await db.VacancyQuestionSets.Where(s => s.VacancyId == vacancyId).MaxAsync(s => (int?)s.Version, ct) ?? 0) + 1;
        await db.VacancyQuestionSets.Where(s => s.VacancyId == vacancyId && s.Status == QuestionSetStatus.Active)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, QuestionSetStatus.Archived), ct);
        var now = clock.GetUtcNow();
        var set = new VacancyQuestionSet
        {
            VacancyId = vacancyId,
            Version = version,
            Status = QuestionSetStatus.Active,
            Origin = origin,
            SourceHash = sourceHash,
            SettingsJson = AiQuestionRules.SettingsJson(settings),
            ProfileJson = profileJson is { Length: > 8000 } ? null : profileJson,
            Model = model,
            InputTokens = input,
            OutputTokens = output,
            Note = note,
            BasedOnSetId = basedOn,
            CreatedById = actorId,
            CreatedAt = now,
            ActivatedAt = now,
        };
        var order = 0;
        foreach (var q in questions)
        {
            order++;
            set.Questions.Add(new VacancyQuestion
            {
                SetId = set.Id,
                Code = $"Q{order}",
                Order = order,
                Category = q.Category,
                Competency = q.Competency.Length <= 200 ? q.Competency : q.Competency[..200],
                Text = q.Text,
                Difficulty = q.Difficulty,
                Expected = q.Expected is { Length: > 1000 } e ? e[..1000] : q.Expected,
                Origin = q.Origin,
                Approved = q.Approved,
            });
        }

        db.VacancyQuestionSets.Add(set);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return set;
    }

    /// <summary>Генерация не удалась после всех попыток — запись версии «ошибка» (журнал генерации), действующий набор не трогается.</summary>
    public async Task FailAsync(Guid vacancyId, string sourceHash, string error, Guid? actorId, CancellationToken ct)
    {
        await using var tx = await db.LockedTransactionAsync([LockKey(vacancyId)], ct);
        var version = (await db.VacancyQuestionSets.Where(s => s.VacancyId == vacancyId).MaxAsync(s => (int?)s.Version, ct) ?? 0) + 1;
        db.VacancyQuestionSets.Add(new VacancyQuestionSet
        {
            VacancyId = vacancyId,
            Version = version,
            Status = QuestionSetStatus.Failed,
            Origin = "ai",
            SourceHash = sourceHash,
            Error = error.Length <= 1000 ? error : error[..1000],
            CreatedById = actorId,
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static string? Clean(string? s, int max) => s?.Trim() is { Length: > 0 } t ? (t.Length <= max ? t : t[..max]) : null;
}

/// <summary>Задание генерации: auto — автоматически (по отпечатку), force — по команде HR, отпечаток вакансии, кто запустил.</summary>
public sealed record QuestionJobPayload(bool Auto, bool Force, string Hash, Guid? ActorId);

/// <summary>
/// Очередь hr.questions.generate: анализ вакансии и набор вопросов (платный вызов, назначение hr.questions.generate). Автоматическое задание по
/// устаревшему отпечатку (вакансию успели изменить) или при уже действующем наборе по тем же данным — пропускается. Утверждённые вопросы HR
/// переходят в новую версию без изменений. AI недоступен — ошибка без повторов; иначе — повтор очереди; после последней попытки — версия «ошибка».
/// </summary>
public sealed class AiQuestionsJob(IAppDbContext db, AiQuestionsService questions, IEnumerable<IVacancyQuestionGenerator> generators, IAuditLogger audit,
    ILogger<AiQuestionsJob> logger) : IRecruitmentJobHandler
{
    public string Queue => RecruitmentQueues.Questions;

    public async Task RunAsync(RecruitmentJob job, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<QuestionJobPayload>(job.Payload ?? "{}") ?? new QuestionJobPayload(true, false, string.Empty, null);
        var vacancy = await db.Vacancies.AsNoTracking().Include(v => v.Department).FirstOrDefaultAsync(v => v.Id == job.RelatedId, ct);
        if (vacancy is null)
        {
            return;
        }

        var settings = await AiQuestionsService.SettingsOfAsync(db, vacancy.Id, ct);
        var hash = AiQuestionRules.SourceHash(vacancy, vacancy.Department?.Name, settings);
        var active = await db.VacancyQuestionSets.AsNoTracking().Include(s => s.Questions).FirstOrDefaultAsync(s => s.VacancyId == vacancy.Id && s.Status == QuestionSetStatus.Active, ct);
        if (payload.Auto && (hash != payload.Hash || active is not null))
        {
            logger.LogInformation("AI-вопросы вакансии {Vacancy}: автоматическая генерация не нужна (вакансия изменилась или набор уже есть)", vacancy.Code);
            return;
        }

        if (generators.FirstOrDefault() is not { } generator)
        {
            throw new RecruitmentJobFailure("AI не подключён — вопросы не сгенерированы.");
        }

        var keep = active?.Questions.Where(q => q.Approved).OrderBy(q => q.Order)
            .Select(q => new AiQuestionRules.Draft(q.Category, q.Competency, q.Text, q.Difficulty, q.Expected, q.Origin, true)).ToList() ?? [];
        var avoid = payload.Force && active is not null && active.SourceHash == hash
            ? active.Questions.Where(q => !q.Approved).Select(q => q.Text).ToList()
            : [];
        var generated = await generator.GenerateAsync(new QuestionGenerationRequest(vacancy, vacancy.Department?.Name, settings, keep, avoid), ct);
        var clean = AiQuestionRules.Clean(generated.Questions, keep, settings, out var notes);
        if (clean.Count(q => !q.Approved) == 0)
        {
            throw new RecruitmentJobFailure("AI не предложил ни одного подходящего вопроса — попробуйте ещё раз или дополните описание вакансии.");
        }

        var set = await questions.AddVersionAsync(vacancy.Id, clean, keep.Count > 0 ? "ai+hr" : "ai", hash, settings, generated.ProfileJson, generated.Model,
            generated.InputTokens, generated.OutputTokens, string.Join("; ", new[] { payload.Auto ? "Создан автоматически" : "Сгенерирован по команде HR" }.Concat(notes)),
            active?.Id, payload.ActorId, ct);
        await audit.LogAsync(payload.ActorId is null ? ActorType.System : ActorType.User, payload.ActorId?.ToString() ?? "recruitment", "recruitment.ai_questions.generated",
            nameof(Vacancy), vacancy.Id.ToString(), new { set.Version, questions = clean.Count, kept = keep.Count, generated.Model, generated.InputTokens, generated.OutputTokens }, ct);
    }

    public async Task OnFailedAsync(RecruitmentJob job, string error, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<QuestionJobPayload>(job.Payload ?? "{}");
        await questions.FailAsync(job.RelatedId, payload?.Hash ?? string.Empty, $"Генерация не удалась: {error}", payload?.ActorId, ct);
    }
}

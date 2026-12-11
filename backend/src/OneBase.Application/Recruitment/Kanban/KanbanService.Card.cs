using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Recruitment.Screening;
using OneBase.Application.Recruitment.Telegram;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Recruitment.Kanban;

public sealed partial class KanbanService
{
    // ---------- Карточка кандидата ----------

    public async Task<KanbanCardDetail> CardAsync(RecruitmentContext ctx, Guid applicationId, CancellationToken ct)
    {
        Read(ctx);
        var app = await db.CandidateApplications.AsNoTracking().Include(a => a.Candidate).ThenInclude(c => c!.Contacts)
                      .Include(a => a.Candidate).ThenInclude(c => c!.Skills)
                      .FirstOrDefaultAsync(a => a.Id == applicationId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        var candidate = app.Candidate!;
        var follow = await db.RecruitmentSettings.AsNoTracking().Select(s => (int?)s.FollowUpHours).FirstOrDefaultAsync(ct) ?? 24;
        var card = (await CardsAsync(ctx, [applicationId], follow, ct))[applicationId];

        var hhResume = await db.CandidateSources.AsNoTracking().Where(s => s.CandidateId == candidate.Id && s.Source == "hh" && s.ExternalId != null)
            .Select(s => s.ExternalId).FirstOrDefaultAsync(ct);
        var hhUrl = await db.HhNegotiations.AsNoTracking().Where(n => n.ApplicationId == applicationId && n.ResumeUrl != null).Select(n => n.ResumeUrl).FirstOrDefaultAsync(ct)
                    ?? (hhResume is null ? null : HhLinks.Resume(hhResume));
        var resume = await db.CandidateResumes.AsNoTracking().Where(r => r.CandidateId == candidate.Id)
            .OrderByDescending(r => r.ApplicationId == applicationId).ThenByDescending(r => r.CreatedAt)
            .Select(r => new { r.Id, r.Summary }).FirstOrDefaultAsync(ct);
        var score = await db.CandidateScores.AsNoTracking().Where(s => s.ApplicationId == applicationId).OrderByDescending(s => s.CreatedAt)
            .Select(s => new KanbanScoreView(s.Overall, s.Confidence, s.Summary, s.CreatedAt)).FirstOrDefaultAsync(ct);
        var others = await db.CandidateApplications.AsNoTracking().Where(a => a.CandidateId == candidate.Id && a.Id != applicationId)
            .OrderByDescending(a => a.StageChangedAt).Select(a => new { a.Id, Vacancy = a.Vacancy!.Title, a.Stage }).ToListAsync(ct);

        var dialogs = await HrConversations().AsNoTracking().Where(c => c.RelatedId == candidate.Id).OrderByDescending(c => c.LastMessageAt)
            .Select(c => new { c.Id, c.Mode, c.AssignedUserId, c.LastMessageAt }).ToListAsync(ct);
        var dialogIds = dialogs.Select(d => d.Id).ToList();
        var unread = await db.TelegramConversationMessages.AsNoTracking()
            .Where(m => dialogIds.Contains(m.ConversationId) && m.Direction == TelegramMessageDirection.In
                        && !db.DialogReads.Any(r => r.ConversationId == m.ConversationId && r.UserId == ctx.UserId && r.ReadAt >= m.SentAt))
            .GroupBy(m => m.ConversationId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var lastAt = await db.TelegramConversationMessages.AsNoTracking().Where(m => dialogIds.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId).Select(g => new { g.Key, At = g.Max(m => m.SentAt) }).ToDictionaryAsync(x => x.Key, x => x.At, ct);

        var interviews = await db.Interviews.AsNoTracking().Where(i => i.ApplicationId == applicationId).OrderByDescending(i => i.StartsAt ?? i.CreatedAt).ToListAsync(ct);
        var interviewIds = interviews.Select(i => i.Id).ToList();
        var feedback = await db.InterviewFeedback.AsNoTracking().Where(f => interviewIds.Contains(f.InterviewId)).ToListAsync(ct);
        var offers = await db.CandidateOffers.AsNoTracking().Where(o => o.ApplicationId == applicationId).OrderByDescending(o => o.SentAt).ToListAsync(ct);
        var internships = await db.CandidateInternships.AsNoTracking().Where(i => i.ApplicationId == applicationId).OrderByDescending(i => i.StartOn).ToListAsync(ct);
        var names = await UserNamesAsync(interviews.Select(i => i.InterviewerId).Concat(feedback.Select(f => (Guid?)f.AuthorId)).Concat(offers.Select(o => (Guid?)o.ApprovedById))
            .Concat(internships.Select(i => i.SupervisorId)).Concat(dialogs.Select(d => d.AssignedUserId)), ct);
        var departments = await db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var consent = await db.CandidateConsents.AsNoTracking().AnyAsync(c => c.CandidateId == candidate.Id && c.WithdrawnAt == null, ct);

        return new KanbanCardDetail(card, candidate.City,
            candidate.Contacts.OrderBy(c => c.Kind).Select(c => new KanbanContact(c.Kind.ToString(), c.Value, c.Verified)).ToList(),
            hhUrl, candidate.DesiredPosition, candidate.ExperienceMonths, candidate.LastJob, candidate.Education, candidate.SalaryExpectation,
            candidate.Skills.Select(s => s.Name).OrderBy(s => s).ToList(), resume?.Summary, resume?.Id, candidate.Notes, score,
            app.RejectReason, others.Select(o => new KanbanOtherApplication(o.Id, o.Vacancy, o.Stage.ToString(), KanbanRules.ColumnOf(o.Stage))).ToList(),
            dialogs.Select(d => new KanbanDialogView(d.Id, d.Mode.ToString(), d.AssignedUserId is not null && d.Mode == TelegramConversationMode.Manual,
                d.AssignedUserId is { } u ? names.GetValueOrDefault(u) : null, lastAt.TryGetValue(d.Id, out var at) ? at : d.LastMessageAt, unread.GetValueOrDefault(d.Id))).ToList(),
            interviews.Select(i => new KanbanInterviewView(i.Id, i.StartsAt, i.Status.ToString(), i.CandidateConfirmation.ToString(), i.Format, i.Location,
                i.InterviewerId is { } iv ? names.GetValueOrDefault(iv) : null,
                feedback.Where(f => f.InterviewId == i.Id).Select(f => new KanbanFeedbackView(names.GetValueOrDefault(f.AuthorId) ?? "—", f.Result.ToString(), f.Technical,
                    f.Communication, f.Professional, f.Comments, f.Recommendation)).ToList())).ToList(),
            offers.Select(o => new KanbanOfferView(o.Id, o.Position, o.Salary, o.Currency, o.Conditions, o.SentAt, o.ExpiresOn, o.Status.ToString(),
                names.GetValueOrDefault(o.ApprovedById) ?? "—", o.MessageSent, o.RespondedAt, o.ResponseNote)).ToList(),
            internships.Select(i => new KanbanInternshipView(i.Id, i.StartOn, i.EndOn, i.SupervisorId is { } s ? names.GetValueOrDefault(s) : null, i.SupervisorId,
                i.DepartmentId is { } d ? departments.GetValueOrDefault(d) : null, i.Status.ToString(), i.Score, i.Result, i.SupervisorComment, i.CompletedAt)).ToList(),
            ctx.CanManage, ctx.CanOffer, consent);
    }

    // ---------- Перенос ----------

    /// <summary>
    /// Перенос карточки HR (доска, меню «Изменить статус»): правила KanbanRules, проверка, что карточку никто не успел передвинуть (ExpectedStage),
    /// причина отказа, а для «Собеседования», «Оффера» и «Стажировки» — нужна форма (409 с need: interview / offer / internship).
    /// </summary>
    public async Task<KanbanCard> MoveAsync(RecruitmentContext ctx, Guid applicationId, KanbanMoveInput input, CancellationToken ct)
    {
        Manage(ctx);
        var app = await db.CandidateApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new FieldNotFoundException("Заявка не найдена.");
        await EnsureExpectedAsync(app, input.ExpectedStage, ct);
        var to = KanbanRules.StageOf(input.Column)
                 ?? throw new FieldValidationException(input.Column == KanbanRules.Waiting
                     ? "В «Ожидание отклика» карточка попадает сама: когда последнее сообщение — наше, а кандидат ещё не ответил."
                     : "Такой колонки нет.");
        if (to == app.Stage || (to == ApplicationStage.Rejected && app.Stage == ApplicationStage.Withdrawn))
        {
            return await CardOfAsync(ctx, applicationId, ct);
        }

        if (!KanbanRules.Targets(app.Stage).Contains(to))
        {
            throw new FieldValidationException($"Из «{KanbanRules.Column(KanbanRules.ColumnOf(app.Stage))!.Title}» в «{KanbanRules.Column(KanbanRules.ColumnOf(to))!.Title}» " +
                                               "перенести нельзя — двигайте по этапам или откройте карточку.");
        }

        var hasInterview = await db.Interviews.AnyAsync(i => i.ApplicationId == applicationId && LiveInterviews.Contains(i.Status), ct);
        var accepted = await db.CandidateOffers.AnyAsync(o => o.ApplicationId == applicationId && o.Status == OfferStatus.Accepted, ct);
        switch (KanbanRules.Requirement(app.Stage, to, hasInterview, accepted))
        {
            case "reason":
                return await RejectAsync(ctx, app, input.Reason, input.Comment, StageSources.Hr, ct);
            case "interview":
                throw new FieldConflictException("Сначала пригласите кандидата на собеседование: варианты времени или конкретное время.", new { need = "interview" });
            case "offer":
                throw new FieldConflictException("Заполните оффер: должность, зарплата, срок ответа.", new { need = "offer" });
            case "internship":
                throw new FieldConflictException("Укажите даты стажировки и руководителя.", new { need = "internship" });
            case "internship_result":
                throw new FieldConflictException("Внесите итог стажировки: пройдена ли, оценка, комментарий руководителя.", new { need = "internship_result" });
            case "offer_accepted":
                throw new FieldValidationException("Сначала отметьте в карточке, что кандидат принял оффер.");
        }

        await recruitment.ChangeStageAsync(ctx, applicationId, new StageInput(to, Clean(input.Comment, 1000) ?? MovedText(app.Stage, to), null), ct);
        return await CardOfAsync(ctx, applicationId, ct);
    }

    /// <summary>Повторно открыть закрытую заявку («Отказ», «Закрыто») — в «Заявки» или «Кандидаты»; причина закрытия снимается.</summary>
    public async Task<KanbanCard> ReopenAsync(RecruitmentContext ctx, Guid applicationId, KanbanReopenInput input, CancellationToken ct)
    {
        Manage(ctx);
        var app = await db.CandidateApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (!RecruitmentRules.IsClosed(app.Stage))
        {
            throw new FieldValidationException("Заявка и так в работе.");
        }

        var to = input.Column == KanbanRules.Candidates ? ApplicationStage.Screening : ApplicationStage.New;
        await recruitment.ChangeStageAsync(ctx, applicationId, new StageInput(to, Clean(input.Comment, 1000) ?? "Заявка открыта повторно", null), ct);
        return await CardOfAsync(ctx, applicationId, ct);
    }

    /// <summary>
    /// Отказ: причина из списка (код — CloseReason, текст — RejectReason с комментарием). Кандидат отказался сам — этап «Отозвал», иначе «Отказ».
    /// Действующий оффер отзывается (кандидат отклонил — «отклонён»), идущая стажировка — «не пройдена».
    /// </summary>
    private async Task<KanbanCard> RejectAsync(RecruitmentContext ctx, CandidateApplication app, string? reasonCode, string? comment, string source, CancellationToken ct)
    {
        var reason = KanbanRules.RejectReasons.FirstOrDefault(r => r.Code == reasonCode)
                     ?? throw new FieldConflictException("Укажите причину отказа.", new { need = "reason" });
        var note = Clean(comment, 800);
        if (reason.Code == KanbanRules.Other && note is null)
        {
            throw new FieldValidationException("«Другая причина» — опишите её в комментарии.");
        }

        var text = note is null ? reason.Label : $"{reason.Label}: {note}";
        var stage = KanbanRules.ByCandidate(reason.Code) ? ApplicationStage.Withdrawn : ApplicationStage.Rejected;
        var now = clock.GetUtcNow();
        foreach (var offer in await db.CandidateOffers.Where(o => o.ApplicationId == app.Id && (o.Status == OfferStatus.Pending || o.Status == OfferStatus.Negotiation)).ToListAsync(ct))
        {
            offer.Status = reason.Code == "OFFER_DECLINED" ? OfferStatus.Declined : OfferStatus.Withdrawn;
            offer.RespondedAt ??= now;
            offer.RespondedById ??= ctx.UserId;
            offer.UpdatedAt = now;
        }

        foreach (var internship in await db.CandidateInternships.Where(i => i.ApplicationId == app.Id && i.Status == InternshipStatus.Active).ToListAsync(ct))
        {
            internship.Status = InternshipStatus.Failed;
            internship.CompletedAt = now;
            internship.CompletedById = ctx.UserId;
            internship.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        await recruitment.ChangeStageAsync(ctx, app.Id, new StageInput(stage, text, stage == ApplicationStage.Rejected ? text : null, reason.Code), ct);
        if (source != StageSources.Hr)
        {
            await db.ApplicationEvents.Where(e => e.ApplicationId == app.Id && e.ToStage == stage).OrderByDescending(e => e.At).Take(1)
                .ExecuteUpdateAsync(u => u.SetProperty(e => e.Source, source), ct);
        }

        return await CardOfAsync(ctx, app.Id, ct);
    }

    private async Task EnsureExpectedAsync(CandidateApplication app, string? expected, CancellationToken ct)
    {
        if (expected is null || string.Equals(expected, app.Stage.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var last = await db.ApplicationEvents.AsNoTracking().Where(e => e.ApplicationId == app.Id).OrderByDescending(e => e.At)
            .Select(e => new { e.ActorId, e.At, e.Source }).FirstOrDefaultAsync(ct);
        var who = last?.ActorId is { } actor ? (await UserNamesAsync([actor], ct)).GetValueOrDefault(actor) : last?.Source == StageSources.Ai ? "AI-рекрутер" : "система";
        throw new FieldConflictException(
            $"Карточку уже переместили: сейчас «{KanbanRules.Column(KanbanRules.ColumnOf(app.Stage))!.Title}»{(who is null ? "" : $" ({who})")}. Доска обновлена.",
            new { stage = app.Stage.ToString() });
    }

    private static string MovedText(ApplicationStage from, ApplicationStage to) =>
        $"Перенесено на доске: «{KanbanRules.Column(KanbanRules.ColumnOf(from))!.Title}» → «{KanbanRules.Column(KanbanRules.ColumnOf(to))!.Title}»";

    private async Task<KanbanCard> CardOfAsync(RecruitmentContext ctx, Guid applicationId, CancellationToken ct)
    {
        var follow = await db.RecruitmentSettings.AsNoTracking().Select(s => (int?)s.FollowUpHours).FirstOrDefaultAsync(ct) ?? 24;
        return (await CardsAsync(ctx, [applicationId], follow, ct))[applicationId];
    }

    // ---------- Действия ----------

    public async Task<KanbanCard> AssignAsync(RecruitmentContext ctx, Guid applicationId, KanbanAssignInput input, CancellationToken ct)
    {
        Manage(ctx);
        var app = await db.CandidateApplications.FirstOrDefaultAsync(a => a.Id == applicationId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (input.UserId is { } user && !await db.Users.AnyAsync(u => u.Id == user && u.IsActive, ct))
        {
            throw new FieldValidationException("Сотрудник не найден.");
        }

        var before = app.AssignedToId;
        app.AssignedToId = input.UserId;
        app.UpdatedAt = clock.GetUtcNow();
        var names = await UserNamesAsync([before, input.UserId], ct);
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            ApplicationId = app.Id, FromStage = app.Stage, ToStage = app.Stage, ActorId = ctx.UserId, At = clock.GetUtcNow(), Source = StageSources.Hr,
            Comment = $"Ответственный: {(input.UserId is { } u ? names.GetValueOrDefault(u) : "рекрутер вакансии")}",
        });
        if (input.UserId is { } assignee && assignee != ctx.UserId)
        {
            new Work.UserNotifier(db).Notify(assignee, Domain.Work.UserNotificationKind.RecruitmentAlert, "Вам назначен кандидат",
                await db.Candidates.Where(c => c.Id == app.CandidateId).Select(c => c.FullName).FirstAsync(ct), $"/hr/recruitment/kanban?card={app.Id:N}");
        }

        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.assigned", app.Id, new { from = before, to = input.UserId }, ct);
        return await CardOfAsync(ctx, applicationId, ct);
    }

    /// <summary>Сменить вакансию заявки (кандидат больше подходит на другую). На ту вакансию у кандидата уже есть заявка — откройте её.</summary>
    public async Task<KanbanCard> ChangeVacancyAsync(RecruitmentContext ctx, Guid applicationId, KanbanVacancyInput input, CancellationToken ct)
    {
        Manage(ctx);
        var app = await db.CandidateApplications.Include(a => a.Vacancy).FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (app.VacancyId == input.VacancyId)
        {
            return await CardOfAsync(ctx, applicationId, ct);
        }

        var vacancy = await db.Vacancies.FirstOrDefaultAsync(v => v.Id == input.VacancyId && v.ArchivedAt == null, ct) ?? throw new FieldNotFoundException("Вакансия не найдена.");
        if (await db.CandidateApplications.AnyAsync(a => a.CandidateId == app.CandidateId && a.VacancyId == vacancy.Id, ct))
        {
            throw new FieldConflictException("У кандидата уже есть заявка на эту вакансию — откройте её.");
        }

        var before = app.Vacancy?.Title;
        app.VacancyId = vacancy.Id;
        app.UpdatedAt = clock.GetUtcNow();
        await db.Interviews.Where(i => i.ApplicationId == app.Id).ExecuteUpdateAsync(u => u.SetProperty(i => i.VacancyId, vacancy.Id), ct);
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            ApplicationId = app.Id, FromStage = app.Stage, ToStage = app.Stage, ActorId = ctx.UserId, At = clock.GetUtcNow(), Source = StageSources.Hr,
            Comment = $"Вакансия: «{before}» → «{vacancy.Title}»",
        });
        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.vacancy", app.Id, new { to = vacancy.Id }, ct);
        return await CardOfAsync(ctx, applicationId, ct);
    }

    public async Task<KanbanCard> SetAutomationAsync(RecruitmentContext ctx, Guid applicationId, KanbanToggleInput input, CancellationToken ct)
    {
        Manage(ctx);
        var app = await db.CandidateApplications.FirstOrDefaultAsync(a => a.Id == applicationId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (app.AutoMovesOff != input.Off)
        {
            app.AutoMovesOff = input.Off;
            app.UpdatedAt = clock.GetUtcNow();
            db.ApplicationEvents.Add(new ApplicationEvent
            {
                ApplicationId = app.Id, FromStage = app.Stage, ToStage = app.Stage, ActorId = ctx.UserId, At = clock.GetUtcNow(), Source = StageSources.Hr,
                Comment = input.Off ? "Автопереходы по событиям выключены — этапы меняет только человек" : "Автопереходы по событиям включены",
            });
            await db.SaveChangesAsync(ct);
            await AuditAsync(ctx, "recruitment.kanban.automation", app.Id, new { off = input.Off }, ct);
        }

        return await CardOfAsync(ctx, applicationId, ct);
    }

    /// <summary>
    /// AI или человек ведёт диалог кандидата. manual — сотрудник берёт диалог: неотправленные ответы AI отменяются, AI молчит, сам по таймеру
    /// к AI не возвращается (держит этот сотрудник). ai — вернуть AI-рекрутеру. Диалог Telegram один на человека — режим общий для всех его заявок.
    /// </summary>
    public async Task<KanbanCardDetail> SetAiAsync(RecruitmentContext ctx, Guid applicationId, KanbanAiInput input, CancellationToken ct)
    {
        Manage(ctx);
        var candidateId = await db.CandidateApplications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => (Guid?)a.CandidateId).FirstOrDefaultAsync(ct)
                          ?? throw new FieldNotFoundException("Заявка не найдена.");
        var manual = input.Mode switch
        {
            "manual" => true,
            "ai" => false,
            _ => throw new FieldValidationException("Режим: manual или ai."),
        };
        var dialogs = await HrConversations().AsNoTracking().Where(c => c.RelatedId == candidateId).Select(c => c.Id).ToListAsync(ct);
        if (dialogs.Count == 0)
        {
            throw new FieldValidationException("У кандидата нет диалога в Telegram HR — управлять AI нечем.");
        }

        foreach (var id in dialogs)
        {
            await telegram.SetModeAsync(ctx, id, manual ? TelegramConversationMode.Manual : TelegramConversationMode.Ai, ct);
            await db.TelegramConversations.Where(c => c.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.AssignedUserId, manual ? ctx.UserId : null), ct);
        }

        db.ApplicationEvents.Add(new ApplicationEvent
        {
            ApplicationId = applicationId, FromStage = await StageOfAsync(applicationId, ct), ToStage = await StageOfAsync(applicationId, ct), ActorId = ctx.UserId,
            At = clock.GetUtcNow(), Source = StageSources.Hr,
            Comment = manual ? "Диалог взят под ручное управление — AI не пишет" : "Диалог возвращён AI-рекрутеру",
        });
        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.ai_mode", applicationId, new { mode = input.Mode }, ct);
        return await CardAsync(ctx, applicationId, ct);
    }

    /// <summary>В кадровый резерв — отметка скрининга (нужно согласие кандидата на хранение данных).</summary>
    public async Task<KanbanCard> ReserveAsync(RecruitmentContext ctx, Guid applicationId, CancellationToken ct)
    {
        Manage(ctx);
        await screening.SetStatusAsync(ctx, applicationId, new ScreeningStatusInput("reserve", "Добавлен в кадровый резерв (доска подбора)", null), ct);
        return await CardOfAsync(ctx, applicationId, ct);
    }

    private async Task<ApplicationStage> StageOfAsync(Guid applicationId, CancellationToken ct) =>
        await db.CandidateApplications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => a.Stage).FirstAsync(ct);

    public async Task<(bool Automation, bool InternshipAfterOffer)> SaveSettingsAsync(RecruitmentContext ctx, KanbanSettingsInput input, CancellationToken ct)
    {
        Manage(ctx);
        var settings = await db.RecruitmentSettings.FirstOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new RecruitmentSettings();
            db.RecruitmentSettings.Add(settings);
        }

        settings.KanbanAutomation = input.Automation;
        settings.InternshipAfterOffer = input.InternshipAfterOffer;
        settings.UpdatedAt = clock.GetUtcNow();
        settings.UpdatedById = ctx.UserId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(Domain.Audit.ActorType.User, ctx.UserId.ToString(), "recruitment.kanban.settings", nameof(RecruitmentSettings), "1", input, ct);
        return (settings.KanbanAutomation, settings.InternshipAfterOffer);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

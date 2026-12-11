using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Recruitment.Telegram;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Recruitment.Kanban;

public sealed partial class KanbanService
{
    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);

    private sealed record CommentEdit(string Text, DateTimeOffset At, Guid By);

    // ---------- Комментарии HR (кандидату не уходят) ----------

    public async Task<IReadOnlyList<KanbanCommentView>> CommentsAsync(RecruitmentContext ctx, Guid applicationId, CancellationToken ct)
    {
        Read(ctx);
        var rows = await db.ApplicationComments.AsNoTracking().Where(c => c.ApplicationId == applicationId).OrderBy(c => c.CreatedAt).ToListAsync(ct);
        var names = await UserNamesAsync(rows.Select(r => (Guid?)r.AuthorId), ct);
        return rows.Select(r => new KanbanCommentView(r.Id, r.AuthorId, names.GetValueOrDefault(r.AuthorId) ?? "—", r.DeletedAt is null ? r.Text : string.Empty, r.CreatedAt,
            r.UpdatedAt, Edits(r.Edits).Count, r.DeletedAt is not null, r.DeletedAt is null && (r.AuthorId == ctx.UserId || ctx.CanManage))).ToList();
    }

    public async Task<IReadOnlyList<KanbanCommentView>> AddCommentAsync(RecruitmentContext ctx, Guid applicationId, KanbanCommentInput input, CancellationToken ct)
    {
        Read(ctx);
        var text = Clean(input.Text, 4000) ?? throw new FieldValidationException("Напишите комментарий.");
        if (!await db.CandidateApplications.AnyAsync(a => a.Id == applicationId, ct))
        {
            throw new FieldNotFoundException("Заявка не найдена.");
        }

        db.ApplicationComments.Add(new ApplicationComment { ApplicationId = applicationId, AuthorId = ctx.UserId, Text = text, CreatedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.comment", applicationId, null, ct);
        return await CommentsAsync(ctx, applicationId, ct);
    }

    /// <summary>Правка — автор (или HR с правом управления); прежний текст — в истории правок.</summary>
    public async Task<IReadOnlyList<KanbanCommentView>> EditCommentAsync(RecruitmentContext ctx, Guid commentId, KanbanCommentInput input, CancellationToken ct)
    {
        var comment = await EditableAsync(ctx, commentId, ct);
        var text = Clean(input.Text, 4000) ?? throw new FieldValidationException("Напишите комментарий.");
        if (text != comment.Text)
        {
            var edits = Edits(comment.Edits);
            edits.Add(new CommentEdit(comment.Text, comment.UpdatedAt ?? comment.CreatedAt, ctx.UserId));
            comment.Edits = JsonSerializer.Serialize(edits, JsonWeb);
            comment.Text = text;
            comment.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await AuditAsync(ctx, "recruitment.kanban.comment_edited", comment.ApplicationId, new { comment = comment.Id }, ct);
        }

        return await CommentsAsync(ctx, comment.ApplicationId, ct);
    }

    /// <summary>Удаление мягкое: в истории остаётся, что комментарий был и кто его удалил.</summary>
    public async Task<IReadOnlyList<KanbanCommentView>> DeleteCommentAsync(RecruitmentContext ctx, Guid commentId, CancellationToken ct)
    {
        var comment = await EditableAsync(ctx, commentId, ct);
        comment.DeletedAt = clock.GetUtcNow();
        comment.DeletedById = ctx.UserId;
        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.comment_deleted", comment.ApplicationId, new { comment = comment.Id }, ct);
        return await CommentsAsync(ctx, comment.ApplicationId, ct);
    }

    private async Task<ApplicationComment> EditableAsync(RecruitmentContext ctx, Guid commentId, CancellationToken ct)
    {
        Read(ctx);
        var comment = await db.ApplicationComments.FirstOrDefaultAsync(c => c.Id == commentId, ct) ?? throw new FieldNotFoundException("Комментарий не найден.");
        if (comment.DeletedAt is not null)
        {
            throw new FieldValidationException("Комментарий уже удалён.");
        }

        return comment.AuthorId == ctx.UserId || ctx.CanManage
            ? comment
            : throw new FieldForbiddenException("Править и удалять чужие комментарии может только HR.");
    }

    private static List<CommentEdit> Edits(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<CommentEdit>>(json, JsonWeb) ?? [];

    // ---------- История ----------

    /// <summary>
    /// Хронология заявки: профиль и заявка, этапы (кто и почему: HR, AI, правило, кандидат), сообщения диалога, собеседования и итоги, офферы,
    /// стажировки, намерения кандидата, комментарии. Новые сверху.
    /// </summary>
    public async Task<IReadOnlyList<KanbanHistoryItem>> HistoryAsync(RecruitmentContext ctx, Guid applicationId, CancellationToken ct)
    {
        Read(ctx);
        var app = await db.CandidateApplications.AsNoTracking().Include(a => a.Candidate).Include(a => a.Vacancy)
                      .FirstOrDefaultAsync(a => a.Id == applicationId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        var items = new List<KanbanHistoryItem>
        {
            new(app.Candidate!.CreatedAt, "profile", "Создан профиль кандидата", null, StageSources.System),
            new(app.CreatedAt, "application", $"Заявка на вакансию «{app.Vacancy?.Title}», источник: {SourceLabel(app.Source)}", null, app.Source),
        };

        var events = await db.ApplicationEvents.AsNoTracking().Where(e => e.ApplicationId == applicationId).OrderBy(e => e.At).ToListAsync(ct);
        var comments = await db.ApplicationComments.AsNoTracking().Where(c => c.ApplicationId == applicationId).ToListAsync(ct);
        var interviews = await db.Interviews.AsNoTracking().Where(i => i.ApplicationId == applicationId).ToListAsync(ct);
        var interviewIds = interviews.Select(i => i.Id).ToList();
        var feedback = await db.InterviewFeedback.AsNoTracking().Where(f => interviewIds.Contains(f.InterviewId)).ToListAsync(ct);
        var offers = await db.CandidateOffers.AsNoTracking().Where(o => o.ApplicationId == applicationId).ToListAsync(ct);
        var internships = await db.CandidateInternships.AsNoTracking().Where(i => i.ApplicationId == applicationId).ToListAsync(ct);
        var intents = await db.CandidateIntentEvents.AsNoTracking().Where(i => i.ApplicationId == applicationId).ToListAsync(ct);
        var dialogs = await HrConversations().AsNoTracking().Where(c => c.RelatedId == app.CandidateId).Select(c => c.Id).ToListAsync(ct);
        var messages = await db.TelegramConversationMessages.AsNoTracking().Where(m => dialogs.Contains(m.ConversationId))
            .OrderByDescending(m => m.SentAt).Take(150).Select(m => new { m.SentAt, m.Direction, m.Author, m.AuthorUserId, m.Text, m.FileName }).ToListAsync(ct);
        var names = await UserNamesAsync(events.Select(e => e.ActorId).Concat(comments.Select(c => (Guid?)c.AuthorId)).Concat(comments.Select(c => c.DeletedById))
            .Concat(feedback.Select(f => (Guid?)f.AuthorId)).Concat(offers.Select(o => (Guid?)o.ApprovedById)).Concat(offers.Select(o => o.RespondedById))
            .Concat(internships.Select(i => i.CompletedById)).Concat(messages.Select(m => m.AuthorUserId)).Concat(interviews.Select(i => i.CreatedById)), ct);
        string? Name(Guid? id) => id is { } x ? names.GetValueOrDefault(x) : null;

        foreach (var e in events.Where(e => !(e.FromStage is null && e.ToStage == ApplicationStage.New && e.Mark is null)))
        {
            var actor = Name(e.ActorId) ?? SourceName(e.Source);
            var text = e.Mark is { } mark
                ? $"Отметка скрининга: {MarkLabel(mark)}"
                : e.FromStage == e.ToStage
                    ? e.Comment ?? "Изменение заявки"
                    : $"Этап: «{StageTitle(e.FromStage)}» → «{StageTitle(e.ToStage)}»{(e.Comment is { Length: > 0 } c ? $". {c}" : "")}";
            items.Add(new KanbanHistoryItem(e.At, e.FromStage == e.ToStage && e.Mark is null ? "change" : "stage", text, actor, e.Source ?? (e.ActorId is null ? StageSources.System : StageSources.Hr)));
        }

        if (messages.Count > 0)
        {
            var first = messages[^1];
            items.Add(new KanbanHistoryItem(first.SentAt, "dialog", "Начало переписки в Telegram", null, StageSources.System));
        }

        foreach (var m in messages)
        {
            var author = m.Direction == TelegramMessageDirection.In ? "Кандидат" : m.Author switch
            {
                "ai" => "AI-рекрутер",
                "user" => Name(m.AuthorUserId) ?? "HR",
                "phone" => "HR (с телефона)",
                _ => "Система",
            };
            var text = Snippet(m.Text) ?? (m.FileName is { } f ? $"Файл: {f}" : "Сообщение");
            items.Add(new KanbanHistoryItem(m.SentAt, m.Direction == TelegramMessageDirection.In ? "message_in" : "message_out", text, author,
                m.Direction == TelegramMessageDirection.In ? StageSources.Candidate : m.Author == "ai" ? StageSources.Ai : StageSources.Hr));
        }

        foreach (var i in interviews)
        {
            items.Add(new KanbanHistoryItem(i.CreatedAt, "interview", i.StartsAt is { } at
                ? $"Собеседование на {Local(at)} ({FormatLabel(i.Format)})" : "Кандидату предложены варианты времени собеседования",
                Name(i.CreatedById) ?? (i.CreatedById is null ? "AI-рекрутер" : null), i.CreatedById is null ? StageSources.Ai : StageSources.Hr));
            if (i.ConfirmedAt is { } confirmed)
            {
                items.Add(new KanbanHistoryItem(confirmed, "interview", i.CandidateConfirmation == CandidateConfirmation.ByHr
                    ? "Собеседование подтверждено HR" : "Кандидат подтвердил собеседование", null, StageSources.Candidate));
            }

            if (i.CancelledAt is { } cancelled)
            {
                items.Add(new KanbanHistoryItem(cancelled, "interview", $"Собеседование отменено{(i.CancelReason is { } r ? $": {r}" : "")}", null, StageSources.System));
            }

            if (i.CompletedAt is { } completed)
            {
                items.Add(new KanbanHistoryItem(completed, "interview", i.Status == InterviewStatus.NoShow ? "Кандидат не пришёл на собеседование" : "Собеседование прошло",
                    null, StageSources.Hr));
            }
        }

        foreach (var f in feedback)
        {
            items.Add(new KanbanHistoryItem(f.UpdatedAt ?? f.CreatedAt, "feedback", $"Итоги собеседования: {ResultLabel(f.Result)}" +
                (f.Comments is { Length: > 0 } c ? $". {Snippet(c)}" : ""), Name(f.AuthorId), StageSources.Hr));
        }

        foreach (var o in offers)
        {
            items.Add(new KanbanHistoryItem(o.SentAt, "offer", $"Оффер: {o.Position}{(o.Salary is { } s ? $", {s.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {o.Currency}" : "")}" +
                (o.ExpiresOn is { } e ? $", ответ до {e:dd.MM.yyyy}" : "") + (o.MessageSent ? " — отправлен кандидату в Telegram" : ""), Name(o.ApprovedById), StageSources.Hr));
            if (o.RespondedAt is { } responded)
            {
                items.Add(new KanbanHistoryItem(responded, "offer", $"Ответ на оффер: {OfferLabel(o.Status)}{(o.ResponseNote is { } n ? $". {n}" : "")}", Name(o.RespondedById),
                    StageSources.Hr));
            }
        }

        foreach (var i in internships)
        {
            items.Add(new KanbanHistoryItem(new DateTimeOffset(i.StartOn.ToDateTime(TimeOnly.MinValue), Tashkent), "internship",
                $"Стажировка с {i.StartOn:dd.MM.yyyy}{(i.EndOn is { } end ? $" по {end:dd.MM.yyyy}" : "")}", null, StageSources.Hr));
            if (i.CompletedAt is { } done)
            {
                items.Add(new KanbanHistoryItem(done, "internship", i.Status == InternshipStatus.Passed
                    ? $"Стажировка пройдена{(i.Score is { } sc ? $", оценка {sc}/5" : "")}" : "Стажировка не пройдена", Name(i.CompletedById), StageSources.Hr));
            }
        }

        foreach (var i in intents)
        {
            items.Add(new KanbanHistoryItem(i.CreatedAt, "intent", $"Намерение кандидата: {CandidateIntents.Label(i.Intent)}{(i.Reason is { } r ? $". {r}" : "")}",
                i.Detector == "hr" ? "HR" : i.Detector == "ai" ? "AI-рекрутер" : "Правило", i.Detector == "ai" ? StageSources.Ai : StageSources.Candidate));
        }

        foreach (var c in comments)
        {
            items.Add(new KanbanHistoryItem(c.CreatedAt, "comment", "Комментарий HR добавлен", Name(c.AuthorId), StageSources.Hr));
            if (c.DeletedAt is { } deleted)
            {
                items.Add(new KanbanHistoryItem(deleted, "comment", "Комментарий HR удалён", Name(c.DeletedById), StageSources.Hr));
            }
        }

        return items.OrderByDescending(i => i.At).ToList();
    }

    // ---------- Оффер ----------

    /// <summary>
    /// Отправить оффер («Ожидают решения» или новый оффер вместо прежнего): утверждает человек с правом «Подбор: офферы». Текст — кандидату в его
    /// диалог Telegram HR (если отмечено и диалог есть; диалог переходит к сотруднику), заявка — в «Оффер».
    /// </summary>
    public async Task<KanbanCardDetail> SendOfferAsync(RecruitmentContext ctx, Guid applicationId, KanbanOfferInput input, CancellationToken ct)
    {
        Offers(ctx);
        var app = await db.CandidateApplications.AsNoTracking().Include(a => a.Vacancy).FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (app.Stage is not (ApplicationStage.Decision or ApplicationStage.Offer))
        {
            throw new FieldValidationException("Оффер отправляют после собеседования: заявка должна быть в «Ожидают решения» (или уже в «Оффере»).");
        }

        var position = Clean(input.Position, 300) ?? app.Vacancy?.Title ?? throw new FieldValidationException("Укажите должность.");
        if (input.Salary is < 0 or > 10_000_000_000m)
        {
            throw new FieldValidationException("Зарплата — неотрицательное число.");
        }

        var now = clock.GetUtcNow();
        if (input.ExpiresOn is { } expires && expires < DateOnly.FromDateTime(now.ToOffset(Tashkent).Date))
        {
            throw new FieldValidationException("Срок ответа уже прошёл.");
        }

        foreach (var old in await db.CandidateOffers.Where(o => o.ApplicationId == applicationId && (o.Status == OfferStatus.Pending || o.Status == OfferStatus.Negotiation))
                     .ToListAsync(ct))
        {
            old.Status = OfferStatus.Withdrawn;
            old.UpdatedAt = now;
        }

        var offer = new CandidateOffer
        {
            ApplicationId = applicationId, Position = position, Salary = input.Salary, Currency = Clean(input.Currency, 8)?.ToUpperInvariant() ?? "UZS",
            Conditions = Clean(input.Conditions, 4000), SentAt = now, ExpiresOn = input.ExpiresOn, ApprovedById = ctx.UserId,
        };
        db.CandidateOffers.Add(offer);
        await db.SaveChangesAsync(ct);

        if (input.SendMessage)
        {
            var dialog = await HrConversations().AsNoTracking().Where(c => c.RelatedId == app.CandidateId).OrderByDescending(c => c.LastMessageAt)
                .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct) ?? throw new FieldValidationException("У кандидата нет диалога в Telegram HR — передайте оффер сами.");
            var text = Clean(input.Message, 3500) ?? OfferText(offer);
            await telegram.SendAsync(ctx, dialog, new SendInput(text, offer.Id), ct);
            offer.MessageSent = true;
            await db.SaveChangesAsync(ct);
        }

        if (app.Stage != ApplicationStage.Offer)
        {
            await recruitment.ChangeStageAsync(ctx, applicationId, new StageInput(ApplicationStage.Offer, $"Отправлен оффер: {position}", null), ct);
        }

        await AuditAsync(ctx, "recruitment.kanban.offer_sent", applicationId, new { offer = offer.Id, salary = offer.Salary, offer.Currency, offer.ExpiresOn }, ct);
        return await CardAsync(ctx, applicationId, ct);
    }

    /// <summary>
    /// Ответ кандидата на оффер. Принят — стажировка (по настройке подбора; даты и руководитель из формы, по умолчанию — с сегодня) или сразу
    /// «Закрыто». Отклонён — «Отказ» (кандидат отклонил оффер). Требует обсуждения — заявка остаётся в «Оффере» с этой отметкой.
    /// </summary>
    public async Task<KanbanCardDetail> RespondOfferAsync(RecruitmentContext ctx, Guid offerId, KanbanOfferResponseInput input, CancellationToken ct)
    {
        if (!ctx.CanOffer && !ctx.CanManage)
        {
            Offers(ctx);
        }

        var offer = await db.CandidateOffers.FirstOrDefaultAsync(o => o.Id == offerId, ct) ?? throw new FieldNotFoundException("Оффер не найден.");
        if (offer.Status is not (OfferStatus.Pending or OfferStatus.Negotiation))
        {
            throw new FieldConflictException("По этому офферу ответ уже отмечен — обновите карточку.");
        }

        var status = input.Status switch
        {
            "Accepted" => OfferStatus.Accepted,
            "Declined" => OfferStatus.Declined,
            "Negotiation" => OfferStatus.Negotiation,
            _ => throw new FieldValidationException("Ответ: принят, отклонён или требует переговоров."),
        };
        var now = clock.GetUtcNow();
        offer.Status = status;
        offer.ResponseNote = Clean(input.Note, 1000);
        offer.RespondedAt = now;
        offer.RespondedById = ctx.UserId;
        offer.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.offer_response", offer.ApplicationId, new { offer = offer.Id, status = status.ToString() }, ct);

        var app = await db.CandidateApplications.AsNoTracking().Include(a => a.Vacancy).FirstAsync(a => a.Id == offer.ApplicationId, ct);
        switch (status)
        {
            case OfferStatus.Accepted:
                var internship = await db.RecruitmentSettings.AsNoTracking().Select(s => (bool?)s.InternshipAfterOffer).FirstOrDefaultAsync(ct) ?? true;
                if (internship)
                {
                    await StartInternshipCoreAsync(ctx, app, input.StartOn ?? DateOnly.FromDateTime(now.ToOffset(Tashkent).Date), input.EndOn, input.SupervisorId,
                        "Оффер принят — стажировка", ct);
                }
                else
                {
                    await recruitment.ChangeStageAsync(ctx, app.Id, new StageInput(ApplicationStage.Hired, "Оффер принят — кандидат принят на работу", null), ct);
                }

                await KanbanAutomation.NotifyOwnerAsync(db, app.Id, "Кандидат принял оффер", app.Vacancy?.Title, now, ct);
                break;
            case OfferStatus.Declined:
                await RejectAsync(ctx, app, "OFFER_DECLINED", offer.ResponseNote, StageSources.Hr, ct);
                await KanbanAutomation.NotifyOwnerAsync(db, app.Id, "Кандидат отклонил оффер", app.Vacancy?.Title, now, ct);
                break;
        }

        await db.SaveChangesAsync(ct);
        return await CardAsync(ctx, app.Id, ct);
    }

    public static string OfferText(CandidateOffer offer)
    {
        var lines = new List<string> { $"Предлагаем Вам должность «{offer.Position}»." };
        if (offer.Salary is { } salary)
        {
            lines.Add($"Заработная плата: {salary.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {offer.Currency}.");
        }

        if (offer.Conditions is { } conditions)
        {
            lines.Add(conditions);
        }

        if (offer.ExpiresOn is { } expires)
        {
            lines.Add($"Просим ответить до {expires:dd.MM.yyyy}.");
        }

        return string.Join("\n", lines);
    }

    // ---------- Стажировка ----------

    public async Task<KanbanCardDetail> StartInternshipAsync(RecruitmentContext ctx, Guid applicationId, KanbanInternshipInput input, CancellationToken ct)
    {
        Manage(ctx);
        var app = await db.CandidateApplications.AsNoTracking().Include(a => a.Vacancy).FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                  ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (app.Stage != ApplicationStage.Offer)
        {
            throw new FieldValidationException("На стажировку переводят из «Оффера».");
        }

        foreach (var offer in await db.CandidateOffers.Where(o => o.ApplicationId == applicationId && (o.Status == OfferStatus.Pending || o.Status == OfferStatus.Negotiation))
                     .ToListAsync(ct))
        {
            // Перевод на стажировку — значит, оффер принят (HR отметил это переводом).
            offer.Status = OfferStatus.Accepted;
            offer.RespondedAt = clock.GetUtcNow();
            offer.RespondedById = ctx.UserId;
            offer.UpdatedAt = clock.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);
        await StartInternshipCoreAsync(ctx, app, input.StartOn, input.EndOn, input.SupervisorId, Clean(input.Comment, 500) ?? "Переведён на стажировку", ct);
        return await CardAsync(ctx, applicationId, ct);
    }

    private async Task StartInternshipCoreAsync(RecruitmentContext ctx, CandidateApplication app, DateOnly start, DateOnly? end, Guid? supervisorId, string comment,
        CancellationToken ct)
    {
        if (end is { } e && e < start)
        {
            throw new FieldValidationException("Конец стажировки раньше начала.");
        }

        if (supervisorId is { } s && !await db.Users.AnyAsync(u => u.Id == s && u.IsActive, ct))
        {
            throw new FieldValidationException("Руководитель стажировки не найден.");
        }

        db.CandidateInternships.Add(new CandidateInternship
        {
            ApplicationId = app.Id, StartOn = start, EndOn = end, SupervisorId = supervisorId, DepartmentId = app.Vacancy?.DepartmentId,
        });
        await db.SaveChangesAsync(ct);
        await recruitment.ChangeStageAsync(ctx, app.Id, new StageInput(ApplicationStage.Internship, comment, null), ct);
        if (supervisorId is { } supervisor && supervisor != ctx.UserId)
        {
            new Work.UserNotifier(db).Notify(supervisor, Domain.Work.UserNotificationKind.RecruitmentAlert, "Вы — руководитель стажировки",
                $"{await db.Candidates.Where(c => c.Id == app.CandidateId).Select(c => c.FullName).FirstAsync(ct)}, с {start:dd.MM.yyyy}",
                $"/hr/recruitment/kanban?card={app.Id:N}");
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Итог стажировки: пройдена — «Закрыто» (принят), не пройдена — «Отказ» (не прошёл стажировку). Оценка 1–5, итог, комментарий руководителя.</summary>
    public async Task<KanbanCardDetail> CompleteInternshipAsync(RecruitmentContext ctx, Guid internshipId, KanbanInternshipResultInput input, CancellationToken ct)
    {
        Manage(ctx);
        var internship = await db.CandidateInternships.FirstOrDefaultAsync(i => i.Id == internshipId, ct) ?? throw new FieldNotFoundException("Стажировка не найдена.");
        if (internship.Status != InternshipStatus.Active)
        {
            throw new FieldConflictException("Итог стажировки уже внесён — обновите карточку.");
        }

        if (input.Score is < 1 or > 5)
        {
            throw new FieldValidationException("Оценка — от 1 до 5.");
        }

        var now = clock.GetUtcNow();
        internship.Status = input.Passed ? InternshipStatus.Passed : InternshipStatus.Failed;
        internship.Score = input.Score;
        internship.Result = Clean(input.Result, 2000);
        internship.SupervisorComment = Clean(input.SupervisorComment, 2000);
        internship.CompletedAt = now;
        internship.CompletedById = ctx.UserId;
        internship.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        var app = await db.CandidateApplications.AsNoTracking().FirstAsync(a => a.Id == internship.ApplicationId, ct);
        if (input.Passed)
        {
            await recruitment.ChangeStageAsync(ctx, app.Id, new StageInput(ApplicationStage.Hired,
                $"Стажировка пройдена{(input.Score is { } s ? $", оценка {s}/5" : "")} — принят на работу", null), ct);
        }
        else
        {
            await RejectAsync(ctx, app, "INTERNSHIP_FAILED", internship.Result, StageSources.Hr, ct);
        }

        await KanbanAutomation.NotifyOwnerAsync(db, app.Id, input.Passed ? "Стажировка пройдена" : "Стажировка не пройдена", null, now, ct);
        await db.SaveChangesAsync(ct);
        await AuditAsync(ctx, "recruitment.kanban.internship_done", app.Id, new { passed = input.Passed, input.Score }, ct);
        return await CardAsync(ctx, app.Id, ct);
    }

    // ---------- Подписи ----------

    private static string StageTitle(ApplicationStage? stage) => stage is { } s ? stage switch
    {
        ApplicationStage.Withdrawn => "Отказ (кандидат)",
        _ => KanbanRules.Column(KanbanRules.ColumnOf(s))!.Title,
    } : "—";

    private static string SourceName(string? source) => source switch
    {
        StageSources.Ai => "AI-рекрутер",
        StageSources.Candidate => "Кандидат",
        StageSources.System => "Правило доски",
        _ => "Система",
    };

    private static string MarkLabel(ApplicationMark mark) => mark switch
    {
        ApplicationMark.Suitable => "подходит",
        ApplicationMark.Recommended => "рекомендован",
        ApplicationMark.Reserve => "в кадровом резерве",
        _ => "снята",
    };

    private static string ResultLabel(InterviewResult result) => result switch
    {
        InterviewResult.Passed => "прошёл",
        InterviewResult.Rejected => "не прошёл",
        InterviewResult.AdditionalInterview => "нужно ещё собеседование",
        _ => "ждёт решения",
    };

    private static string OfferLabel(OfferStatus status) => status switch
    {
        OfferStatus.Accepted => "принят",
        OfferStatus.Declined => "отклонён",
        OfferStatus.Negotiation => "требует переговоров",
        OfferStatus.Withdrawn => "отозван",
        _ => "ждём ответа",
    };

    private static string FormatLabel(string? format) => format switch
    {
        "online" => "онлайн",
        "phone" => "по телефону",
        _ => "в офисе",
    };

    private static string Local(DateTimeOffset at) => at.ToOffset(Tashkent).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    private static string? Snippet(string? text)
    {
        var t = text?.Replace('\n', ' ').Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length <= 160 ? t : t[..159] + "…";
    }
}

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment.Screening;
using OneBase.Application.Recruitment.Telegram;
using OneBase.Application.Security;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Recruitment.Kanban;

/// <summary>
/// Доска подбора (HR → Подбор → Kanban): девять колонок поверх заявок (CandidateApplication), карточка кандидата по заявке, переносы с
/// проверкой правил (KanbanRules), ответственный, комментарии, офферы, стажировки, «Неразобранные» и показатели. Этапы меняет
/// RecruitmentService.ChangeStageAsync (история, срок хранения, аудит) — у доски нет своей смены этапа. Права — как у подбора: смотреть —
/// «Подбор: просмотр», менять — «Подбор: управление», офферы — «Подбор: офферы».
/// </summary>
public sealed partial class KanbanService(
    IAppDbContext db,
    RecruitmentService recruitment,
    ScreeningService screening,
    RecruitmentTelegramService telegram,
    IAuditLogger audit,
    TimeProvider clock)
{
    private static readonly InterviewStatus[] LiveInterviews =
        [InterviewStatus.Proposed, InterviewStatus.Awaiting, InterviewStatus.Confirmed, InterviewStatus.Rescheduled];

    private static readonly TimeSpan Tashkent = TimeSpan.FromHours(5);

    // ---------- Доска ----------

    public async Task<KanbanBoardView> BoardAsync(RecruitmentContext ctx, KanbanQuery query, CancellationToken ct)
    {
        Read(ctx);
        var settings = await db.RecruitmentSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var filtered = Filtered(ctx, query);
        var columns = new List<KanbanColumnView>();
        var ids = new List<(string Column, int Total, List<Guid> Ids)>();
        foreach (var column in KanbanRules.Columns)
        {
            var q = InColumn(filtered, column.Key);
            ids.Add((column.Key, await q.CountAsync(ct), await Page(q, 0, KanbanRules.PageSize).ToListAsync(ct)));
        }

        var cards = await CardsAsync(ctx, ids.SelectMany(x => x.Ids).ToList(), settings?.FollowUpHours ?? 24, ct);
        foreach (var column in KanbanRules.Columns)
        {
            var (_, total, list) = ids.First(x => x.Column == column.Key);
            columns.Add(new KanbanColumnView(column.Key, column.Title, total, list.Where(cards.ContainsKey).Select(id => cards[id]).ToList()));
        }

        return new KanbanBoardView(columns, await UnsortedQuery().CountAsync(ct), ctx.CanManage, ctx.CanOffer,
            settings?.KanbanAutomation ?? true, settings?.InternshipAfterOffer ?? true,
            await db.Vacancies.AsNoTracking().Where(v => v.ArchivedAt == null).OrderBy(v => v.Title).Select(v => new RecruitmentOption(v.Id, v.Title, null)).ToListAsync(ct),
            await RecruitersAsync(ct),
            await db.Departments.AsNoTracking().OrderBy(d => d.Name).Select(d => new RecruitmentOption(d.Id, d.Name, null)).ToListAsync(ct),
            RecruitmentRules.Sources.Select(s => new KanbanOption(s, SourceLabel(s))).ToList(),
            KanbanRules.RejectReasons);
    }

    /// <summary>Следующая страница колонки («Показать ещё»).</summary>
    public async Task<KanbanColumnView> ColumnAsync(RecruitmentContext ctx, string key, KanbanQuery query, int offset, int size, CancellationToken ct)
    {
        Read(ctx);
        var column = KanbanRules.Column(key) ?? throw new FieldNotFoundException("Колонки нет.");
        var q = InColumn(Filtered(ctx, query), key);
        var list = await Page(q, Math.Max(0, offset), Math.Clamp(size, 1, KanbanRules.MaxPageSize)).ToListAsync(ct);
        var follow = await db.RecruitmentSettings.AsNoTracking().Select(s => (int?)s.FollowUpHours).FirstOrDefaultAsync(ct) ?? 24;
        var cards = await CardsAsync(ctx, list, follow, ct);
        return new KanbanColumnView(column.Key, column.Title, await q.CountAsync(ct), list.Where(cards.ContainsKey).Select(id => cards[id]).ToList());
    }

    private static IQueryable<Guid> Page(IQueryable<CandidateApplication> q, int offset, int size) =>
        q.OrderByDescending(a => a.StageChangedAt).ThenByDescending(a => a.Id).Skip(offset).Take(size).Select(a => a.Id);

    /// <summary>Диалоги HR с кандидатами (Telegram-номер HR).</summary>
    private IQueryable<TelegramConversation> HrConversations() =>
        db.TelegramConversations.Where(c => c.Department == TelegramDepartments.Hr && c.RelatedType == RecruitmentService.CandidateRelation && c.RelatedId != null);

    /// <summary>Кандидаты, от которых ждём ответа: в их диалоге HR последнее сообщение — наше (AI или HR), а не кандидата.</summary>
    private IQueryable<Guid> WaitingCandidates() =>
        HrConversations()
            .Where(c => db.TelegramConversationMessages.Where(m => m.ConversationId == c.Id).OrderByDescending(m => m.SentAt).ThenByDescending(m => m.Id)
                .Select(m => m.Direction).FirstOrDefault() == TelegramMessageDirection.Out
                && db.TelegramConversationMessages.Any(m => m.ConversationId == c.Id))
            .Select(c => c.RelatedId!.Value);

    private IQueryable<CandidateApplication> InColumn(IQueryable<CandidateApplication> q, string column)
    {
        var waiting = WaitingCandidates();
        return column switch
        {
            KanbanRules.Applications => q.Where(a => a.Stage == ApplicationStage.New && !waiting.Contains(a.CandidateId)),
            KanbanRules.Candidates => q.Where(a => a.Stage == ApplicationStage.Screening && !waiting.Contains(a.CandidateId)),
            KanbanRules.Waiting => q.Where(a => (a.Stage == ApplicationStage.New || a.Stage == ApplicationStage.Screening) && waiting.Contains(a.CandidateId)),
            _ => KanbanRules.Column(column) is { } c ? q.Where(StageIn(c.Stages)) : q.Where(_ => false),
        };
    }

    private static Expression<Func<CandidateApplication, bool>> StageIn(IReadOnlyList<ApplicationStage> stages)
    {
        var list = stages.ToList();
        return a => list.Contains(a.Stage);
    }

    /// <summary>Фильтры и быстрое представление — в SQL: колонки и их счётчики считает база.</summary>
    private IQueryable<CandidateApplication> Filtered(RecruitmentContext ctx, KanbanQuery query)
    {
        var q = db.CandidateApplications.AsNoTracking();
        if (Clean(query.Search, 200) is { } search)
        {
            var lower = search.ToLowerInvariant();
            var digits = new string(search.Where(char.IsDigit).ToArray());
            var phone = digits.Length >= 5 ? digits : null;
            q = q.Where(a => a.Candidate!.FullName.ToLower().Contains(lower)
                             || a.Vacancy!.Title.ToLower().Contains(lower)
                             || db.CandidateContacts.Any(c => c.CandidateId == a.CandidateId && (c.Value.ToLower().Contains(lower) || (phone != null && c.Value.Contains(phone))))
                             || db.CandidateSources.Any(s => s.CandidateId == a.CandidateId && s.ExternalId == search)
                             || db.HhNegotiations.Any(n => n.ApplicationId == a.Id && (n.NegotiationId == search || n.ResumeId == search)));
        }

        if (query.VacancyId is { } vacancy)
        {
            q = q.Where(a => a.VacancyId == vacancy);
        }

        if (Clean(query.Source, 16) is { } source)
        {
            q = q.Where(a => a.Source == source);
        }

        if (query.AssignedTo is { } owner)
        {
            q = q.Where(a => a.AssignedToId == owner || (a.AssignedToId == null && a.Vacancy!.RecruiterId == owner));
        }

        if (query.DepartmentId is { } department)
        {
            q = q.Where(a => a.Vacancy!.DepartmentId == department);
        }

        if (query.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), Tashkent);
            q = q.Where(a => a.CreatedAt >= start);
        }

        if (query.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), Tashkent);
            q = q.Where(a => a.CreatedAt < end);
        }

        if (query.MinScore is > 0 and var min)
        {
            q = q.Where(a => db.CandidateScores.Where(s => s.ApplicationId == a.Id).OrderByDescending(s => s.CreatedAt).Select(s => (int?)s.Overall).FirstOrDefault() >= min);
        }

        if (Clean(query.Reason, 32) is { } reason)
        {
            q = q.Where(a => a.CloseReason == reason);
        }

        if (query.Unread)
        {
            q = q.Where(UnreadFor(ctx.UserId));
        }

        var now = clock.GetUtcNow();
        switch (query.View)
        {
            case "mine":
                q = q.Where(a => a.AssignedToId == ctx.UserId || (a.AssignedToId == null && a.Vacancy!.RecruiterId == ctx.UserId));
                break;
            case "new":
                q = q.Where(a => a.Stage == ApplicationStage.New);
                break;
            case "ai":
                var aiCandidates = HrConversations().Where(c => c.Mode == TelegramConversationMode.Ai && c.Status == TelegramConversationStatus.Active)
                    .Select(c => c.RelatedId!.Value);
                q = q.Where(a => a.ClosedAt == null && aiCandidates.Contains(a.CandidateId));
                break;
            case "attention":
                var needHr = db.RecruitmentExceptions.Where(e => e.Status == RecruitmentExceptionStatus.Open && e.CandidateId != null).Select(e => e.CandidateId!.Value);
                var unread = UnreadFor(ctx.UserId);
                q = q.Where(a => a.ClosedAt == null).Where(a => a.Stage == ApplicationStage.Decision || needHr.Contains(a.CandidateId)
                                                                || db.CandidateOffers.Any(o => o.ApplicationId == a.Id && o.Status == OfferStatus.Negotiation))
                    .Union(q.Where(a => a.ClosedAt == null).Where(unread));
                break;
            case "waiting":
                var waiting = WaitingCandidates();
                q = q.Where(a => (a.Stage == ApplicationStage.New || a.Stage == ApplicationStage.Screening) && waiting.Contains(a.CandidateId));
                break;
            case "today":
                var local = now.ToOffset(Tashkent);
                var dayStart = new DateTimeOffset(local.Date, Tashkent);
                var dayEnd = dayStart.AddDays(1);
                q = q.Where(a => db.Interviews.Any(i => i.ApplicationId == a.Id && i.StartsAt >= dayStart && i.StartsAt < dayEnd
                                                       && (i.Status == InterviewStatus.Confirmed || i.Status == InterviewStatus.Awaiting
                                                           || i.Status == InterviewStatus.Rescheduled || i.Status == InterviewStatus.Completed)));
                break;
            case "hired":
                q = q.Where(a => a.Stage == ApplicationStage.Hired);
                break;
            case "rejected":
                q = q.Where(a => a.Stage == ApplicationStage.Rejected || a.Stage == ApplicationStage.Withdrawn);
                break;
        }

        return q;
    }

    /// <summary>Заявки, у кандидата которых есть входящие в диалоге HR, не прочитанные этим сотрудником.</summary>
    private Expression<Func<CandidateApplication, bool>> UnreadFor(Guid userId)
    {
        var unreadCandidates = HrConversations()
            .Where(c => db.TelegramConversationMessages.Any(m => m.ConversationId == c.Id && m.Direction == TelegramMessageDirection.In
                                                                  && !db.DialogReads.Any(r => r.ConversationId == c.Id && r.UserId == userId && r.ReadAt >= m.SentAt)))
            .Select(c => c.RelatedId!.Value);
        return a => unreadCandidates.Contains(a.CandidateId);
    }

    /// <summary>Карточки по id заявок: всё, что видно на доске, за несколько запросов на всю страницу.</summary>
    private async Task<Dictionary<Guid, KanbanCard>> CardsAsync(RecruitmentContext ctx, IReadOnlyCollection<Guid> ids, int followUpHours, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.CandidateApplications.AsNoTracking().Where(a => ids.Contains(a.Id))
            .Select(a => new
            {
                a.Id, a.CandidateId, Name = a.Candidate!.FullName, a.VacancyId, Vacancy = a.Vacancy!.Title, a.Source, a.Stage, a.CreatedAt, a.StageChangedAt,
                LastActivity = a.Candidate.LastActivityAt, Owner = a.AssignedToId ?? a.Vacancy.RecruiterId, a.AutoMovesOff, a.CloseReason, a.RejectReason,
            })
            .ToListAsync(ct);
        var candidateIds = rows.Select(r => r.CandidateId).Distinct().ToList();
        var scores = await db.CandidateScores.AsNoTracking().Where(s => ids.Contains(s.ApplicationId))
            .GroupBy(s => s.ApplicationId).Select(g => new { g.Key, Overall = g.OrderByDescending(s => s.CreatedAt).Select(s => s.Overall).First() })
            .ToDictionaryAsync(x => x.Key, x => x.Overall, ct);
        var names = await UserNamesAsync(rows.Select(r => r.Owner), ct);
        var conversations = await HrConversations().AsNoTracking().Where(c => candidateIds.Contains(c.RelatedId!.Value))
            .Select(c => new { c.Id, Candidate = c.RelatedId!.Value, c.Mode, c.Status }).ToListAsync(ct);
        var conversationIds = conversations.Select(c => c.Id).ToList();
        var stats = await db.TelegramConversationMessages.AsNoTracking().Where(m => conversationIds.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId)
            .Select(g => new { g.Key, Count = g.Count(), LastIn = g.Where(m => m.Direction == TelegramMessageDirection.In).Max(m => (DateTimeOffset?)m.SentAt) })
            .ToDictionaryAsync(x => x.Key, ct);
        // Последнее сообщение диалога (как в WaitingCandidates: по времени, при равном — позднее записанное): наше — ждём ответа кандидата.
        var lastMessage = await db.TelegramConversationMessages.AsNoTracking()
            .Where(m => conversationIds.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId)
            .Select(g => g.OrderByDescending(m => m.SentAt).ThenByDescending(m => m.Id).Select(m => new { m.ConversationId, m.SentAt, m.Author, m.Direction }).First())
            .ToDictionaryAsync(x => x.ConversationId, ct);
        var reads = await db.DialogReads.AsNoTracking().Where(r => r.UserId == ctx.UserId && conversationIds.Contains(r.ConversationId))
            .ToDictionaryAsync(r => r.ConversationId, r => r.ReadAt, ct);
        var unread = await db.TelegramConversationMessages.AsNoTracking()
            .Where(m => conversationIds.Contains(m.ConversationId) && m.Direction == TelegramMessageDirection.In
                        && !db.DialogReads.Any(r => r.ConversationId == m.ConversationId && r.UserId == ctx.UserId && r.ReadAt >= m.SentAt))
            .GroupBy(m => m.ConversationId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var interviews = await db.Interviews.AsNoTracking().Where(i => ids.Contains(i.ApplicationId))
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new { i.ApplicationId, i.StartsAt, i.Status, i.CandidateConfirmation, i.Format }).ToListAsync(ct);
        var offers = await db.CandidateOffers.AsNoTracking().Where(o => ids.Contains(o.ApplicationId))
            .OrderByDescending(o => o.SentAt).Select(o => new { o.ApplicationId, o.Status }).ToListAsync(ct);
        var internships = await db.CandidateInternships.AsNoTracking().Where(i => ids.Contains(i.ApplicationId))
            .OrderByDescending(i => i.StartOn).Select(i => new { i.ApplicationId, i.EndOn }).ToListAsync(ct);
        var needHr = await db.RecruitmentExceptions.AsNoTracking()
            .Where(e => e.Status == RecruitmentExceptionStatus.Open && e.CandidateId != null && candidateIds.Contains(e.CandidateId!.Value))
            .Select(e => e.CandidateId!.Value).Distinct().ToListAsync(ct);
        var sources = await db.ApplicationEvents.AsNoTracking()
            .Where(e => ids.Contains(e.ApplicationId) && (e.ToStage == ApplicationStage.Rejected || e.ToStage == ApplicationStage.Withdrawn))
            .GroupBy(e => e.ApplicationId).Select(g => g.OrderByDescending(e => e.At).Select(e => new { e.ApplicationId, e.Source }).First())
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Source, ct);

        var result = new Dictionary<Guid, KanbanCard>();
        foreach (var r in rows)
        {
            var dialogs = conversations.Where(c => c.Candidate == r.CandidateId).ToList();
            var messages = dialogs.Sum(d => stats.TryGetValue(d.Id, out var s) ? s.Count : 0);
            KanbanWaitingBadge? waiting = null;
            if (r.Stage is ApplicationStage.New or ApplicationStage.Screening)
            {
                foreach (var d in dialogs)
                {
                    if (lastMessage.TryGetValue(d.Id, out var last) && last.Direction == TelegramMessageDirection.Out)
                    {
                        waiting = new KanbanWaitingBadge(last.SentAt, last.Author, last.SentAt.AddHours(followUpHours));
                    }
                }
            }

            var interview = interviews.FirstOrDefault(i => i.ApplicationId == r.Id && LiveInterviews.Contains(i.Status))
                            ?? interviews.FirstOrDefault(i => i.ApplicationId == r.Id);
            var lastIn = dialogs.Select(d => stats.TryGetValue(d.Id, out var s) ? s.LastIn : null).Max();
            result[r.Id] = new KanbanCard(r.Id, r.CandidateId, r.Name, r.VacancyId, r.Vacancy, r.Source, r.Stage.ToString(),
                KanbanRules.ColumnOf(r.Stage, waiting is not null), scores.TryGetValue(r.Id, out var score) ? score : null, r.CreatedAt, r.StageChangedAt,
                new[] { r.LastActivity, r.StageChangedAt, lastIn ?? DateTimeOffset.MinValue }.Max(), r.Owner, r.Owner is { } o2 ? names.GetValueOrDefault(o2) : null,
                dialogs.Sum(d => unread.GetValueOrDefault(d.Id)), messages,
                dialogs.Any(d => d.Mode == TelegramConversationMode.Ai && d.Status == TelegramConversationStatus.Active), r.AutoMovesOff,
                interview is null ? null : new KanbanInterviewBadge(interview.StartsAt, interview.Status.ToString(), interview.CandidateConfirmation.ToString(), interview.Format),
                waiting, offers.FirstOrDefault(o => o.ApplicationId == r.Id)?.Status.ToString(),
                internships.FirstOrDefault(i => i.ApplicationId == r.Id)?.EndOn,
                RecruitmentRules.IsClosed(r.Stage) && r.Stage != ApplicationStage.Hired ? KanbanRules.ReasonLabel(r.CloseReason) ?? r.RejectReason : null,
                RecruitmentRules.IsClosed(r.Stage) && r.Stage != ApplicationStage.Hired ? sources.GetValueOrDefault(r.Id) : null,
                needHr.Contains(r.CandidateId), ctx.CanManage ? Moves(r.Stage) : []);
        }

        return result;
    }

    /// <summary>Колонки, куда HR может перенести карточку этапа.</summary>
    private static IReadOnlyList<string> Moves(ApplicationStage stage) =>
        KanbanRules.Targets(stage).Select(KanbanRules.ColumnOf).Distinct().ToList();

    private async Task<List<RecruitmentOption>> RecruitersAsync(CancellationToken ct)
    {
        var ids = (await db.ActiveUsersWithAsync(Permissions.HrRecruitmentManage, ct))
            .Concat(await db.ActiveUsersWithAsync(Permissions.HrRecruitmentOffers, ct)).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName)
            .Select(u => new RecruitmentOption(u.Id, u.FullName, null)).ToListAsync(ct);
    }

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return list.Count == 0 ? [] : await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    public static string SourceLabel(string source) => source switch
    {
        "hh" => "HeadHunter",
        "telegram" => "Telegram",
        "manual" => "Вручную",
        "referral" => "Рекомендация",
        _ => "Другое",
    };

    private static void Read(RecruitmentContext ctx)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору: нужно право «Подбор персонала: просмотр».");
        }
    }

    private static void Manage(RecruitmentContext ctx)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Менять этапы и данные подбора может только HR (право «Подбор персонала: управление»).");
        }
    }

    private static void Offers(RecruitmentContext ctx)
    {
        if (!ctx.CanOffer)
        {
            throw new FieldForbiddenException("Офферы утверждает и отправляет сотрудник с правом «Подбор персонала: офферы».");
        }
    }

    private static string? Clean(string? value, int max)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length <= max ? v : v[..max];
    }

    private Task AuditAsync(RecruitmentContext ctx, string action, Guid id, object? data, CancellationToken ct) =>
        audit.LogAsync(ActorType.User, ctx.UserId.ToString(), action, nameof(CandidateApplication), id.ToString(), data, ct);
}

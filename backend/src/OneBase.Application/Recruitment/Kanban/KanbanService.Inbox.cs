using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Recruitment.Kanban;

public sealed partial class KanbanService
{
    private static readonly string[] JobWords =
    [
        "работ", "ваканс", "резюме", "устро", "должност", "зарплат", "оклад", "собеседов", "стаж", "ishga", "ish joy", "vakans", "rezyume", "maosh",
        "ишга", "иш жой", "ваканс", "маош", "ишлаш", "ishlash",
    ];

    // ---------- Неразобранные обращения ----------

    /// <summary>
    /// Диалоги HR, у человека в которых нет ни одной заявки на вакансию (написал, но откликом это ещё не стало), — кроме закрытых HR, пока человек
    /// не написал снова. На доске они не смешиваются с этапами найма.
    /// </summary>
    private IQueryable<TelegramConversation> UnsortedQuery() =>
        HrConversations().Where(c => c.Status == TelegramConversationStatus.Active
                                     && !db.CandidateApplications.Any(a => a.CandidateId == c.RelatedId)
                                     && db.TelegramConversationMessages.Any(m => m.ConversationId == c.Id && m.Direction == TelegramMessageDirection.In
                                         && !db.Candidates.Any(x => x.Id == c.RelatedId && x.InquiryClosedAt != null && x.InquiryClosedAt >= m.SentAt)));

    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedAsync(RecruitmentContext ctx, CancellationToken ct)
    {
        Read(ctx);
        var rows = await UnsortedQuery().AsNoTracking().OrderByDescending(c => c.LastMessageAt).Take(200)
            .Select(c => new
            {
                c.Id, Candidate = c.RelatedId!.Value, c.Mode,
                Name = db.Candidates.Where(x => x.Id == c.RelatedId).Select(x => x.FullName).FirstOrDefault(),
                Username = db.CandidateContacts.Where(x => x.CandidateId == c.RelatedId && x.Kind == CandidateContactKind.TelegramUsername).Select(x => x.Value).FirstOrDefault(),
            })
            .ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var messages = await db.TelegramConversationMessages.AsNoTracking().Where(m => ids.Contains(m.ConversationId))
            .OrderByDescending(m => m.SentAt).Select(m => new { m.ConversationId, m.Direction, m.Text, m.SentAt }).Take(4000).ToListAsync(ct);
        var vacancies = await db.Vacancies.AsNoTracking().Where(v => v.Status == VacancyStatus.Open && v.ArchivedAt == null).Select(v => new { v.Id, v.Title, v.Number })
            .ToListAsync(ct);
        var result = new List<KanbanUnsortedItem>();
        foreach (var r in rows)
        {
            var own = messages.Where(m => m.ConversationId == r.Id).ToList();
            var inbound = string.Join("\n", own.Where(m => m.Direction == TelegramMessageDirection.In).Take(10).Select(m => m.Text ?? string.Empty)).ToLowerInvariant();
            var (intent, vacancy) = Intent(inbound, vacancies.Select(v => (v.Id, v.Title, v.Number)).ToList());
            var last = own.FirstOrDefault();
            result.Add(new KanbanUnsortedItem(r.Id, r.Candidate, r.Name ?? "—", r.Username, Snippet(last?.Text), last?.SentAt, own.Count, intent,
                vacancy?.Id, vacancy?.Title, r.Mode.ToString()));
        }

        return result;
    }

    /// <summary>
    /// Подсказка по словам (не модель — без платных вызовов): упомянута открытая вакансия (название или код V12) — vacancy с подсказкой; слова о
    /// работе — job; вопрос — question; иначе unknown. Решает HR.
    /// </summary>
    public static (string Intent, (Guid Id, string Title)? Vacancy) Intent(string text, IReadOnlyList<(Guid Id, string Title, int Number)> vacancies)
    {
        var t = text.ToLowerInvariant();
        foreach (var v in vacancies)
        {
            var title = v.Title.ToLowerInvariant().Trim();
            if ((title.Length >= 4 && t.Contains(title, StringComparison.Ordinal)) || t.Contains($"v{v.Number}", StringComparison.Ordinal)
                || t.Contains($"#v{v.Number}", StringComparison.Ordinal))
            {
                return ("vacancy", (v.Id, v.Title));
            }
        }

        if (JobWords.Any(w => t.Contains(w, StringComparison.Ordinal)))
        {
            return ("job", null);
        }

        return t.Contains('?') ? ("question", null) : ("unknown", null);
    }

    /// <summary>Назначить вакансию: у человека появляется заявка («Заявки на вакансию»), обращение уходит из «Неразобранных».</summary>
    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedVacancyAsync(RecruitmentContext ctx, Guid conversationId, KanbanUnsortedVacancyInput input, CancellationToken ct)
    {
        Manage(ctx);
        var candidateId = await CandidateOfAsync(conversationId, ct);
        if (!await db.Vacancies.AnyAsync(v => v.Id == input.VacancyId && v.ArchivedAt == null, ct))
        {
            throw new FieldNotFoundException("Вакансия не найдена.");
        }

        if (!await recruitment.AttachVacancyAsync(candidateId, input.VacancyId, "telegram", ctx.UserId, ct))
        {
            throw new FieldValidationException("Заявку создать не удалось: вакансия закрыта или заявка уже есть.");
        }

        await audit.LogAsync(Domain.Audit.ActorType.User, ctx.UserId.ToString(), "recruitment.kanban.unsorted_vacancy", nameof(Candidate), candidateId.ToString(),
            new { vacancy = input.VacancyId }, ct);
        return await UnsortedAsync(ctx, ct);
    }

    /// <summary>
    /// Связать с существующим кандидатом: профиль обращения объединяется с ним (переписка, контакты и история — к существующему, лишний профиль
    /// удаляется). Обращение уходит из списка, если у существующего есть заявки.
    /// </summary>
    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedLinkAsync(RecruitmentContext ctx, Guid conversationId, KanbanUnsortedLinkInput input, CancellationToken ct)
    {
        Manage(ctx);
        var candidateId = await CandidateOfAsync(conversationId, ct);
        if (candidateId == input.CandidateId)
        {
            return await UnsortedAsync(ctx, ct);
        }

        if (!await db.Candidates.AnyAsync(c => c.Id == input.CandidateId, ct))
        {
            throw new FieldNotFoundException("Кандидат не найден.");
        }

        var duplicate = await db.CandidateDuplicates.FirstOrDefaultAsync(d => d.CandidateId == candidateId && d.OtherCandidateId == input.CandidateId
                                                                             && d.Status == CandidateDuplicateStatus.Open, ct);
        if (duplicate is null)
        {
            duplicate = new CandidateDuplicate
            {
                CandidateId = candidateId, OtherCandidateId = input.CandidateId, Kind = CandidateContactKind.Telegram, Value = $"hr-link:{conversationId:N}",
            };
            db.CandidateDuplicates.Add(duplicate);
            await db.SaveChangesAsync(ct);
        }

        await recruitment.MergeDuplicateAsync(ctx, duplicate.Id, input.CandidateId, ct);
        return await UnsortedAsync(ctx, ct);
    }

    /// <summary>Закрыть обращение (не по подбору или разобрано): из списка уходит до нового сообщения человека. Профиль без заявок удалит служба хранения.</summary>
    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedCloseAsync(RecruitmentContext ctx, Guid conversationId, CancellationToken ct)
    {
        Manage(ctx);
        var candidateId = await CandidateOfAsync(conversationId, ct);
        await db.Candidates.Where(c => c.Id == candidateId).ExecuteUpdateAsync(u => u.SetProperty(c => c.InquiryClosedAt, clock.GetUtcNow()), ct);
        await audit.LogAsync(Domain.Audit.ActorType.User, ctx.UserId.ToString(), "recruitment.kanban.unsorted_closed", nameof(Candidate), candidateId.ToString(), null, ct);
        return await UnsortedAsync(ctx, ct);
    }

    private async Task<Guid> CandidateOfAsync(Guid conversationId, CancellationToken ct) =>
        await HrConversations().AsNoTracking().Where(c => c.Id == conversationId).Select(c => c.RelatedId).FirstOrDefaultAsync(ct)
        ?? throw new FieldNotFoundException("Обращение не найдено.");

    // ---------- Показатели ----------

    /// <summary>
    /// Показатели доски по реальным заявкам и событиям: счётчики колонок (с фильтрами доски) и за период поступления — сколько дошло до собеседования,
    /// оффера, найма; конверсии, доля отказов, дни до найма и до закрытия вакансии, источники, HR, AI-рекрутер.
    /// </summary>
    public async Task<KanbanKpiView> KpiAsync(RecruitmentContext ctx, KanbanQuery query, CancellationToken ct)
    {
        Read(ctx);
        var filtered = Filtered(ctx, query with { View = null });
        var columns = new Dictionary<string, int>();
        foreach (var column in KanbanRules.Columns)
        {
            columns[column.Key] = await InColumn(filtered, column.Key).CountAsync(ct);
        }

        var period = filtered;
        var apps = await period.Select(a => new
        {
            a.Id, a.Source, a.Stage, a.CreatedAt, a.ClosedAt, Owner = a.AssignedToId ?? a.Vacancy!.RecruiterId,
        }).ToListAsync(ct);
        var ids = apps.Select(a => a.Id).ToList();
        var reached = await db.ApplicationEvents.AsNoTracking().Where(e => ids.Contains(e.ApplicationId))
            .Select(e => new { e.ApplicationId, e.ToStage, e.Source }).ToListAsync(ct);
        // Дошёл до собеседования — был на этапе «Собеседование» или дальше по воронке (решение, оффер, стажировка, найм), или у заявки есть
        // собеседование; до оффера — был на «Оффере» или «Стажировке», или у заявки есть оффер. Так конверсии не больше 100%, даже если HR
        // переносил этап через ступень.
        ApplicationStage[] afterInterview = [ApplicationStage.Interview, ApplicationStage.Decision, ApplicationStage.Offer, ApplicationStage.Internship, ApplicationStage.Hired];
        var interviewed = reached.Where(e => afterInterview.Contains(e.ToStage)).Select(e => e.ApplicationId)
            .Concat(apps.Where(a => afterInterview.Contains(a.Stage)).Select(a => a.Id))
            .Concat(await db.Interviews.AsNoTracking().Where(i => ids.Contains(i.ApplicationId)).Select(i => i.ApplicationId).ToListAsync(ct)).ToHashSet();
        var offered = reached.Where(e => e.ToStage is ApplicationStage.Offer or ApplicationStage.Internship).Select(e => e.ApplicationId)
            .Concat(await db.CandidateOffers.AsNoTracking().Where(o => ids.Contains(o.ApplicationId)).Select(o => o.ApplicationId).ToListAsync(ct)).ToHashSet();
        var hired = apps.Where(a => a.Stage == ApplicationStage.Hired).ToList();
        var rejected = apps.Count(a => a.Stage is ApplicationStage.Rejected or ApplicationStage.Withdrawn);
        var closed = apps.Count(a => RecruitmentRules.IsClosed(a.Stage));
        var scored = await db.CandidateScores.AsNoTracking().Where(s => ids.Contains(s.ApplicationId)).GroupBy(s => s.ApplicationId)
            .Select(g => new { g.Key, Overall = g.OrderByDescending(s => s.CreatedAt).Select(s => s.Overall).First() }).ToListAsync(ct);
        var aiMoved = reached.Where(e => e.Source == StageSources.Ai).Select(e => e.ApplicationId).ToHashSet();
        var aiInvited = reached.Where(e => e.Source == StageSources.Ai && e.ToStage == ApplicationStage.Interview).Select(e => e.ApplicationId).ToHashSet();

        var vacancyDays = await db.Vacancies.AsNoTracking().Where(v => v.OpenedAt != null && v.ClosedAt != null)
            .Where(v => query.VacancyId == null || v.Id == query.VacancyId).Where(v => query.DepartmentId == null || v.DepartmentId == query.DepartmentId)
            .Select(v => new { v.OpenedAt, v.ClosedAt }).ToListAsync(ct);
        var names = await UserNamesAsync(apps.Select(a => a.Owner), ct);

        return new KanbanKpiView(columns, columns.Values.Sum(), apps.Count, interviewed.Count, offered.Count, hired.Count, rejected,
            Share(interviewed.Count, apps.Count), Share(offered.Count, interviewed.Count), Share(hired.Count, offered.Count), Share(rejected, closed),
            hired.Count == 0 ? null : Math.Round((decimal)hired.Where(h => h.ClosedAt is not null).Select(h => (h.ClosedAt!.Value - h.CreatedAt).TotalDays).DefaultIfEmpty().Average(), 1),
            vacancyDays.Count == 0 ? null : Math.Round((decimal)vacancyDays.Average(v => (v.ClosedAt!.Value - v.OpenedAt!.Value).TotalDays), 1),
            apps.GroupBy(a => a.Source).OrderByDescending(g => g.Count())
                .Select(g => new KanbanSourceKpi(g.Key, g.Count(), g.Count(a => interviewed.Contains(a.Id)), g.Count(a => a.Stage == ApplicationStage.Hired))).ToList(),
            apps.GroupBy(a => a.Owner).OrderByDescending(g => g.Count())
                .Select(g => new KanbanRecruiterKpi(g.Key, g.Key is { } u ? names.GetValueOrDefault(u) ?? "—" : "Не назначен", g.Count(),
                    g.Count(a => interviewed.Contains(a.Id)), g.Count(a => offered.Contains(a.Id)), g.Count(a => a.Stage == ApplicationStage.Hired))).ToList(),
            new KanbanAiKpi(scored.Count, scored.Count(s => s.Overall >= Screening.ScreeningService.Suitable), aiMoved.Count, aiInvited.Count,
                hired.Count(h => aiMoved.Contains(h.Id))));
    }

    private static decimal? Share(int part, int whole) => whole == 0 ? null : Math.Round(part * 100m / whole, 1);
}

using Microsoft.EntityFrameworkCore;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Recruitment;

/// <summary>Намерения кандидата: закрытие откликов по отказу, список запретов при повторном появлении, контекст для распознавания.</summary>
public sealed partial class RecruitmentService
{
    private static readonly InterviewStatus[] PendingInterview =
        [InterviewStatus.Proposed, InterviewStatus.Awaiting, InterviewStatus.Confirmed, InterviewStatus.Rescheduled];

    /// <summary>
    /// Закрыть отклик по намерению кандидата: этап «Отозвал», код причины (NOT_INTERESTED, FOUND_ANOTHER_JOB…), событие в истории этапов, срок
    /// хранения. Уже закрыт — false (ничего не меняется).
    /// </summary>
    public async Task<bool> CloseByIntentAsync(Guid applicationId, CandidateIntent intent, string comment, Guid? actorId, CancellationToken ct)
    {
        var application = await db.CandidateApplications.FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (application is null || application.ClosedAt is not null)
        {
            return false;
        }

        Stage(application, ApplicationStage.Withdrawn, comment, null, actorId, clock.GetUtcNow(), actorId is null ? Kanban.StageSources.Candidate : null,
            CandidateIntents.Code(intent));
        await db.SaveChangesAsync(ct);
        await RefreshRetentionAsync(application.CandidateId, touch: true, ct);
        await audit.LogAsync(actorId is null ? ActorType.System : ActorType.User, actorId?.ToString() ?? "recruitment", "recruitment.application.closed_by_intent",
            nameof(Candidate), application.CandidateId.ToString(), new { application = application.Id, intent = application.CloseReason }, ct);
        return true;
    }

    /// <summary>Закрыть все открытые отклики кандидата (запрет связи, отказ от участия). Возвращает закрытые.</summary>
    public async Task<List<Guid>> CloseOpenApplicationsAsync(Guid candidateId, CandidateIntent intent, string comment, Guid? actorId, CancellationToken ct)
    {
        var open = await db.CandidateApplications.AsNoTracking().Where(a => a.CandidateId == candidateId && a.ClosedAt == null).Select(a => a.Id).ToListAsync(ct);
        var closed = new List<Guid>();
        foreach (var id in open)
        {
            if (await CloseByIntentAsync(id, intent, comment, actorId, ct))
            {
                closed.Add(id);
            }
        }

        return closed;
    }

    /// <summary>
    /// Кандидат принят (Telegram, HH, вручную) — проверка по списку запретов связи: совпал любой его идентификатор (Telegram ID, username, телефон,
    /// e-mail, резюме HH) — запрет переходит на него, все его идентификаторы добавляются в список, запись в журнал; пришёл сам (HH, Telegram) —
    /// исключение для HR. Автоматически запрет не снимается никогда. Возвращает, стоит ли запрет.
    /// </summary>
    private async Task<bool> ApplySuppressionAsync(Guid candidateId, string source, Guid? vacancyId, Guid? actorId, CancellationToken ct)
    {
        var candidate = await db.Candidates.Include(c => c.Contacts).Include(c => c.Sources).FirstAsync(c => c.Id == candidateId, ct);
        var peers = await db.TelegramConversations.AsNoTracking()
            .Where(c => c.Department == TelegramDepartments.Hr && c.RelatedType == CandidateRelation && c.RelatedId == candidateId).Select(c => c.PeerId).ToListAsync(ct);
        var ids = ContactKeys.Of(candidate.Contacts, candidate.Sources, peers);
        var hashes = ids.Select(x => ContactKeys.Hash(x.Kind, x.Value)).ToList();
        var matches = hashes.Count == 0 ? [] : await db.ContactSuppressions.Where(s => s.LiftedAt == null && hashes.Contains(s.ValueHash)).ToListAsync(ct);
        matches = matches.Where(m => ids.Any(x => x.Kind == m.Kind && ContactKeys.Hash(x.Kind, x.Value) == m.ValueHash)).ToList();
        if (matches.Count == 0)
        {
            return candidate.DoNotContact;
        }

        var now = clock.GetUtcNow();
        var already = candidate.DoNotContact;
        foreach (var m in matches)
        {
            m.CandidateId ??= candidateId;
        }

        foreach (var (kind, value) in ids)
        {
            var hash = ContactKeys.Hash(kind, value);
            if (!matches.Any(m => m.Kind == kind && m.ValueHash == hash)
                && !await db.ContactSuppressions.AnyAsync(s => s.Kind == kind && s.ValueHash == hash && s.LiftedAt == null, ct))
            {
                db.ContactSuppressions.Add(new ContactSuppression
                {
                    Kind = kind,
                    ValueHash = hash,
                    CandidateId = candidateId,
                    Reason = CandidateIntents.Code(CandidateIntent.DoNotContact),
                    Source = "suppression",
                    CreatedAt = now,
                    CreatedById = actorId,
                });
            }
        }

        if (!already)
        {
            candidate.DoNotContact = true;
            candidate.DoNotContactAt = matches.Min(m => m.CreatedAt);
            candidate.DoNotContactSource = "suppression";
            candidate.DoNotContactReason = "Этот человек раньше просил больше не писать (совпал контакт из списка запретов связи).";
        }

        var kinds = string.Join(", ", matches.Select(m => m.Kind).Distinct());
        IntentJournal.Add(db, candidateId, CandidateIntents.Code(CandidateIntent.DoNotContact), "system", "reentry", already ? "skipped" : "done", now,
            reason: $"Снова появился ({source}); совпало со списком запретов: {kinds}. Автоматические сообщения запрещены.", statusAfter: "do_not_contact",
            actorId: actorId);
        await db.SaveChangesAsync(ct);
        if (actorId is null && !already)
        {
            await exceptions.RaiseAsync("review",
                $"Человек, который просил больше не писать, снова появился ({source}). Автоматические сообщения ему запрещены. Снимите запрет в карточке, " +
                "только если он сам явно попросил возобновить общение.", candidateId, vacancyId, dedupKey: $"dnc-reentry:{candidateId:N}", ct: ct);
        }

        return true;
    }

    /// <summary>
    /// Контекст для распознавания намерения: сегодня по Ташкенту, последнее сообщение компании кандидату в этом диалоге, идёт ли собеседование
    /// (предложено, ждёт подтверждения, назначено), есть ли открытый отклик.
    /// </summary>
    public async Task<IntentContext> IntentContextAsync(Guid? conversationId, Guid candidateId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime((clock.GetUtcNow() + TimeSpan.FromHours(5)).DateTime);
        var last = conversationId is { } c
            ? await db.TelegramConversationMessages.AsNoTracking().Where(m => m.ConversationId == c && m.Direction == TelegramMessageDirection.Out)
                .OrderByDescending(m => m.SentAt).Select(m => m.Text).FirstOrDefaultAsync(ct)
            : null;
        var interview = await db.Interviews.AsNoTracking().AnyAsync(i => i.CandidateId == candidateId && PendingInterview.Contains(i.Status), ct);
        var application = await db.CandidateApplications.AsNoTracking().AnyAsync(a => a.CandidateId == candidateId && a.ClosedAt == null, ct);
        return new IntentContext(today, last, interview, application);
    }
}

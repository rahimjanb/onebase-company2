using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Outbox;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Audit;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Recruitment;

/// <summary>
/// Идентификаторы человека для списка запретов связи: Telegram ID, username, телефон, e-mail (как они нормализованы в контактах кандидата) и ID в
/// источнике (резюме HH). В базе — только SHA-256 строки «вид:значение» (псевдонимизация: без имени и самих контактов).
/// </summary>
public static class ContactKeys
{
    public const string Telegram = "telegram";

    public static string Hash(string kind, string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"onebase:contact:v1:{kind}:{value.Trim().ToLowerInvariant()}")));

    public static string KindOf(CandidateContactKind kind) => kind switch
    {
        CandidateContactKind.Telegram => Telegram,
        CandidateContactKind.TelegramUsername => "telegram_username",
        CandidateContactKind.Phone => "phone",
        _ => "email",
    };

    /// <summary>Ключ блокировки собеседника HR (тот же — у очереди исходящих перед отправкой и у запрета связи).</summary>
    public static long LockKey(long peerId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"onebase:hr-contact:{peerId.ToString(CultureInfo.InvariantCulture)}"));
        return BitConverter.ToInt64(bytes, 0);
    }

    /// <summary>Все идентификаторы кандидата (вид, значение): контакты, ID в источниках, собеседники Telegram в диалогах HR.</summary>
    public static IReadOnlyList<(string Kind, string Value)> Of(IEnumerable<CandidateContact> contacts, IEnumerable<CandidateSource> sources, IEnumerable<long> peers) =>
        contacts.Select(c => (KindOf(c.Kind), c.Value))
            .Concat(sources.Where(s => !string.IsNullOrWhiteSpace(s.ExternalId)).Select(s => ($"source:{s.Source}", s.ExternalId!)))
            .Concat(peers.Select(p => (Telegram, p.ToString(CultureInfo.InvariantCulture))))
            .Distinct().ToList();
}

/// <summary>Запись журнала намерений кандидата (CandidateIntentEvent) — общая для правил, модели, HR и системы.</summary>
public static class IntentJournal
{
    public static CandidateIntentEvent Add(IAppDbContext db, Guid candidateId, string intent, string detector, string action, string result, DateTimeOffset at,
        string? text = null, string? language = null, double confidence = 1, Guid? applicationId = null, Guid? conversationId = null, int? messageId = null,
        string? statusBefore = null, string? statusAfter = null, string? reason = null, int cancelledMessages = 0, int cancelledInterviews = 0, Guid? actorId = null)
    {
        var row = new CandidateIntentEvent
        {
            CandidateId = candidateId,
            ApplicationId = applicationId,
            ConversationId = conversationId,
            MessageId = messageId,
            Text = text is { Length: > 2000 } ? text[..2000] : text,
            Intent = intent,
            Language = language,
            Confidence = Math.Round((decimal)Math.Clamp(confidence, 0, 1), 2),
            Detector = detector,
            Action = action,
            StatusBefore = Cut(statusBefore, 64),
            StatusAfter = Cut(statusAfter, 64),
            Reason = Cut(reason, 1000),
            CancelledMessages = cancelledMessages,
            CancelledInterviews = cancelledInterviews,
            Result = result,
            ActorId = actorId,
            CreatedAt = at,
        };
        db.CandidateIntentEvents.Add(row);
        return row;
    }

    private static string? Cut(string? s, int max) => s is { Length: > 0 } t ? (t.Length <= max ? t : t[..max]) : null;
}

/// <summary>
/// Проверка очереди исходящих HR перед каждой отправкой: запрет связи (список запретов — по Telegram ID собеседника, переживает удаление данных
/// кандидата) — ни одного сообщения; пауза по просьбе кандидата — без автоматических напоминаний (ответы на его сообщения и действия HR идут);
/// ответ AI и автосообщение — только человеку в личном чате (не в группу, канал, боту или служебному чату Telegram).
/// Только чтение базы — без зависимостей от служб подбора (их нет в цепочке очереди).
/// </summary>
public sealed class HrContactGate(IAppDbContext db, TimeProvider clock) : ITelegramOutboxGate
{
    public const string BlockedText = "Кандидат просил больше не писать (запрет связи) — сообщение не отправлено. Снять запрет можно в карточке кандидата, только по его явной просьбе.";

    /// <summary>Автоматические напоминания, которые пауза кандидата останавливает.</summary>
    public static readonly string[] PausedKinds = ["reminder", "followup"];

    public bool Guards(string department) => department == TelegramDepartments.Hr;

    public long LockKey(long peerId) => ContactKeys.LockKey(peerId);

    public async Task<string?> BlockReasonAsync(string department, Guid accountId, long peerId, string kind, string author, CancellationToken ct)
    {
        if (kind == "publication")
        {
            return null; // публикация вакансии — в группу или канал, не кандидату
        }

        if (author is "ai" or "system" && await NotPersonAsync(accountId, peerId, ct) is { } notPerson)
        {
            return notPerson;
        }

        var hash = ContactKeys.Hash(ContactKeys.Telegram, peerId.ToString(CultureInfo.InvariantCulture));
        if (await db.ContactSuppressions.AsNoTracking().AnyAsync(s => s.Kind == ContactKeys.Telegram && s.ValueHash == hash && s.LiftedAt == null, ct))
        {
            return BlockedText;
        }

        if (PausedKinds.Contains(kind))
        {
            var now = clock.GetUtcNow();
            var paused = await db.TelegramConversations.AsNoTracking()
                .Where(c => c.PeerId == peerId && c.Department == TelegramDepartments.Hr && c.RelatedType == RecruitmentService.CandidateRelation && c.RelatedId != null)
                .Join(db.Candidates.AsNoTracking(), c => c.RelatedId, x => x.Id, (c, x) => x.ContactPausedUntil)
                .Where(p => p != null && p > now).Select(p => p).FirstOrDefaultAsync(ct);
            if (paused is { } until)
            {
                return $"Кандидат просил связаться позже — до {(until + TimeSpan.FromHours(5)):dd.MM.yyyy}: автоматические напоминания не отправляются.";
            }
        }

        return null;
    }

    public const string GroupText = "AI-рекрутер не пишет в группы и каналы — только людям в личные сообщения. Сообщение не отправлено.";
    public const string BotText = "AI-рекрутер не пишет ботам и служебному чату Telegram — только людям. Сообщение не отправлено.";

    /// <summary>
    /// Ответ AI и автосообщение HR — только человеку в личном чате: группа, канал, бот или служебный чат Telegram (коды входа) — причина отказа.
    /// Сообщения HR из OneBase и публикации вакансий это правило не трогает.
    /// </summary>
    private async Task<string?> NotPersonAsync(Guid accountId, long peerId, CancellationToken ct)
    {
        if (peerId == TelegramRules.ServiceUserId)
        {
            return BotText;
        }

        var chat = await db.TelegramChats.AsNoTracking().Where(c => c.AccountId == accountId && c.PeerId == peerId)
            .Select(c => new { c.Type, c.CannotSendReason }).FirstOrDefaultAsync(ct);
        if (chat is not null && chat.Type != TelegramChatType.Private)
        {
            return GroupText;
        }

        if (chat?.CannotSendReason is TelegramRules.BotChatReason or TelegramRules.ServiceChatReason)
        {
            return BotText;
        }

        var conversation = await db.TelegramConversations.AsNoTracking().Where(c => c.AccountId == accountId && c.PeerId == peerId)
            .Select(c => (TelegramChatType?)c.ChatType).FirstOrDefaultAsync(ct);
        return conversation is { } type && type != TelegramChatType.Private ? GroupText : null;
    }
}

/// <summary>Сведения о сообщении, из которого распознано намерение (для журнала).</summary>
public sealed record IntentSource(string? Text, string? Language, double Confidence, string Detector, Guid? ConversationId = null, int? MessageId = null);

/// <summary>Итог запрета связи: отменено сообщений в очереди, закрыто откликов, отменено собеседований; Already — запрет уже стоял.</summary>
public sealed record BlockResult(bool Already, int CancelledMessages, int ClosedApplications, int CancelledInterviews);

/// <summary>
/// Запрет связи и пауза по просьбе кандидата (DO_NOT_CONTACT, PAUSED_BY_CANDIDATE).
/// Запрет: под блокировкой каждого собеседника Telegram этого человека (той же, что у очереди перед отправкой) — флаг у кандидата, строки списка
/// запретов по всем его идентификаторам, отмена всего неотправленного в очереди HR, закрытие откликов («Отозвал», причина DO_NOT_CONTACT),
/// диалог — на человека; затем отмена собеседований (слот освобождается, напоминаний нет) и запись в журнал. Снимает только HR с основанием.
/// </summary>
public sealed class ContactBlocks(
    IAppDbContext db,
    RecruitmentService recruitment,
    InterviewService interviews,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<ContactBlocks> logger)
{
    private static readonly TimeSpan Tashkent = TimeSpan.FromHours(5);

    public const string BlockedMessageError = "Кандидат попросил больше не писать — сообщение отменено.";

    /// <summary>Собеседники Telegram кандидата: его Telegram ID и чаты диалогов HR с ним.</summary>
    private async Task<List<long>> PeersAsync(Guid candidateId, IEnumerable<CandidateContact> contacts, CancellationToken ct)
    {
        var peers = contacts.Where(c => c.Kind == CandidateContactKind.Telegram)
            .Select(c => long.TryParse(c.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(id => id != 0).ToList();
        peers.AddRange(await db.TelegramConversations.AsNoTracking()
            .Where(c => c.Department == TelegramDepartments.Hr && c.RelatedType == RecruitmentService.CandidateRelation && c.RelatedId == candidateId)
            .Select(c => c.PeerId).ToListAsync(ct));
        return peers.Distinct().ToList();
    }

    /// <summary>
    /// Поставить запрет связи. source: candidate (сам попросил), hr (поставил сотрудник). Повтор — без новых строк, но очередь снова чистится.
    /// </summary>
    public async Task<BlockResult> BlockAsync(Guid candidateId, string source, string reason, IntentSource? from, Guid? actorId, CancellationToken ct)
    {
        var candidate = await db.Candidates.Include(c => c.Contacts).Include(c => c.Sources).FirstOrDefaultAsync(c => c.Id == candidateId, ct);
        if (candidate is null)
        {
            return new BlockResult(false, 0, 0, 0);
        }

        var peers = await PeersAsync(candidateId, candidate.Contacts, ct);
        var now = clock.GetUtcNow();
        var already = candidate.DoNotContact;
        int cancelled;
        List<Guid> closed;
        Guid? applicationId;
        await using (var tx = await db.LockedTransactionAsync(peers.Select(ContactKeys.LockKey).ToList(), ct))
        {
            if (!already)
            {
                candidate.DoNotContact = true;
                candidate.DoNotContactAt = now;
                candidate.DoNotContactReason = Cut(reason, 1000);
                candidate.DoNotContactSource = source;
                candidate.ContactPausedUntil = null;
                candidate.ContactPauseReason = null;
            }

            await SuppressAsync(candidate, peers, source, actorId, now, ct);
            cancelled = peers.Count == 0 ? 0 : await db.TelegramOutgoingMessages
                .Where(m => m.Department == TelegramDepartments.Hr && peers.Contains(m.PeerId) && m.Status == TelegramOutboxStatus.Pending && m.Kind != "publication")
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, TelegramOutboxStatus.Cancelled).SetProperty(m => m.Error, BlockedMessageError)
                    .SetProperty(m => m.UpdatedAt, now), ct);

            // Диалог — на человека: AI не отвечает, «час без ответа HR» его не вернёт (HrWaiting пропускает запрет).
            await db.TelegramConversations.Where(c => c.Department == TelegramDepartments.Hr && c.RelatedType == RecruitmentService.CandidateRelation && c.RelatedId == candidateId)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Mode, TelegramConversationMode.Manual).SetProperty(c => c.UpdatedAt, now), ct);
            await db.SaveChangesAsync(ct);
            applicationId = await db.CandidateApplications.AsNoTracking().Where(a => a.CandidateId == candidateId && a.ClosedAt == null)
                .OrderByDescending(a => a.StageChangedAt).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
            closed = await recruitment.CloseOpenApplicationsAsync(candidateId, CandidateIntent.DoNotContact, "Кандидат попросил больше не писать", actorId, ct);
            await tx.CommitAsync(ct);
        }

        var cancelledInterviews = await CancelInterviewsAsync(candidateId, "Кандидат попросил больше не писать.", actorId, ct);
        IntentJournal.Add(db, candidateId, CandidateIntents.Code(CandidateIntent.DoNotContact), from?.Detector ?? (source == "hr" ? "hr" : "system"), "block",
            already ? "skipped" : "done", now, from?.Text, from?.Language, from?.Confidence ?? 1, applicationId, from?.ConversationId, from?.MessageId,
            already ? "do_not_contact" : "contact_allowed", "do_not_contact", reason, cancelled, cancelledInterviews, actorId);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(actorId is null ? ActorType.System : ActorType.User, actorId?.ToString() ?? "recruitment", "recruitment.candidate.do_not_contact",
            nameof(Candidate), candidateId.ToString(), new { source, already, cancelled, closed = closed.Count, interviews = cancelledInterviews }, ct);
        logger.LogInformation("Подбор: запрет связи с кандидатом {Candidate} ({Source}); отменено сообщений {Messages}, откликов закрыто {Applications}",
            candidateId, source, cancelled, closed.Count);
        return new BlockResult(already, cancelled, closed.Count, cancelledInterviews);
    }

    /// <summary>Строки списка запретов по всем идентификаторам кандидата (нет активной — добавить; есть без кандидата — привязать).</summary>
    private async Task SuppressAsync(Candidate candidate, IReadOnlyCollection<long> peers, string source, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var (kind, value) in ContactKeys.Of(candidate.Contacts, candidate.Sources, peers))
        {
            var hash = ContactKeys.Hash(kind, value);
            var row = await db.ContactSuppressions.FirstOrDefaultAsync(s => s.Kind == kind && s.ValueHash == hash && s.LiftedAt == null, ct)
                      ?? db.ContactSuppressions.Local.FirstOrDefault(s => s.Kind == kind && s.ValueHash == hash && s.LiftedAt == null);
            if (row is null)
            {
                db.ContactSuppressions.Add(new ContactSuppression
                {
                    Kind = kind,
                    ValueHash = hash,
                    CandidateId = candidate.Id,
                    Reason = CandidateIntents.Code(CandidateIntent.DoNotContact),
                    Source = source,
                    CreatedAt = now,
                    CreatedById = actorId,
                });
            }
            else
            {
                row.CandidateId ??= candidate.Id;
            }
        }
    }

    private async Task<int> CancelInterviewsAsync(Guid candidateId, string reason, Guid? actorId, CancellationToken ct)
    {
        var open = await db.Interviews.AsNoTracking()
            .Where(i => i.CandidateId == candidateId && i.Status != InterviewStatus.Cancelled && i.Status != InterviewStatus.Completed && i.Status != InterviewStatus.NoShow)
            .Select(i => i.Id).ToListAsync(ct);
        foreach (var id in open)
        {
            await interviews.CancelAsync(id, "candidate", reason, actorId, ct);
        }

        return open.Count;
    }

    /// <summary>
    /// Снять запрет — только HR и только с документированным основанием (явная просьба самого кандидата возобновить общение — когда и как он
    /// это сказал). Отклики остаются закрытыми: вернуть в подбор — сменой этапа. Строки списка запретов остаются историей (LiftedAt, основание).
    /// </summary>
    public async Task LiftAsync(RecruitmentContext ctx, Guid candidateId, string basis, CancellationToken ct)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Снять запрет связи может только HR.");
        }

        var text = basis?.Trim() ?? string.Empty;
        if (text.Length < 15)
        {
            throw new FieldValidationException("Укажите основание: когда и как кандидат сам попросил возобновить общение (не короче 15 символов).");
        }

        var candidate = await db.Candidates.Include(c => c.Contacts).Include(c => c.Sources).FirstOrDefaultAsync(c => c.Id == candidateId, ct)
                        ?? throw new FieldNotFoundException("Кандидат не найден.");
        if (!candidate.DoNotContact)
        {
            throw new FieldValidationException("Запрета связи у кандидата нет.");
        }

        var peers = await PeersAsync(candidateId, candidate.Contacts, ct);
        var hashes = ContactKeys.Of(candidate.Contacts, candidate.Sources, peers).Select(x => (x.Kind, Hash: ContactKeys.Hash(x.Kind, x.Value))).ToList();
        var now = clock.GetUtcNow();
        await using (var tx = await db.LockedTransactionAsync(peers.Select(ContactKeys.LockKey).ToList(), ct))
        {
            var values = hashes.Select(h => h.Hash).ToList();
            var rows = await db.ContactSuppressions.Where(s => s.LiftedAt == null && (s.CandidateId == candidateId || values.Contains(s.ValueHash))).ToListAsync(ct);
            foreach (var row in rows.Where(r => r.CandidateId == candidateId || hashes.Contains((r.Kind, r.ValueHash))))
            {
                row.LiftedAt = now;
                row.LiftedById = ctx.UserId;
                row.LiftBasis = Cut(text, 1000);
            }

            candidate.DoNotContact = false;
            candidate.DoNotContactReason = null;
            candidate.DoNotContactSource = null;
            candidate.DoNotContactAt = null;
            IntentJournal.Add(db, candidateId, "DO_NOT_CONTACT_LIFTED", "hr", "lift", "done", now, statusBefore: "do_not_contact", statusAfter: "contact_allowed",
                reason: text, actorId: ctx.UserId);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await audit.LogAsync(ActorType.User, ctx.UserId.ToString(), "recruitment.candidate.do_not_contact_lifted", nameof(Candidate), candidateId.ToString(),
            new { basis = text.Length }, ct);
    }

    /// <summary>
    /// Пауза по просьбе кандидата («напишите через месяц»): до даты (названной; нет — через DefaultPauseDays) в 10:00 по Ташкенту — никаких
    /// автоматических напоминаний, неотправленные напоминания отменены, собеседования отменены (кандидат сейчас не готов). Затем одно повторное
    /// обращение (RecruitmentAutomation). Отклик не закрывается. Возвращает дату.
    /// </summary>
    public async Task<DateOnly> PauseAsync(Guid candidateId, DateOnly? until, IntentSource from, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime((clock.GetUtcNow() + Tashkent).DateTime);
        var day = until is { } u && u > today ? u : today.AddDays(CandidateIntents.DefaultPauseDays);
        var candidate = await db.Candidates.Include(c => c.Contacts).FirstOrDefaultAsync(c => c.Id == candidateId, ct);
        if (candidate is null || candidate.DoNotContact)
        {
            return day;
        }

        var now = clock.GetUtcNow();
        var resumeAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero) - Tashkent;
        var before = candidate.ContactPausedUntil is { } p && p > now ? $"paused_until:{p:yyyy-MM-dd}" : "active";
        candidate.ContactPausedUntil = resumeAt;
        candidate.ContactPauseReason = Cut(from.Text is { } t ? $"Кандидат написал: «{t}»" : "Пауза по просьбе кандидата", 1000);
        var peers = await PeersAsync(candidateId, candidate.Contacts, ct);
        var cancelled = peers.Count == 0 ? 0 : await db.TelegramOutgoingMessages
            .Where(m => m.Department == TelegramDepartments.Hr && peers.Contains(m.PeerId) && m.Status == TelegramOutboxStatus.Pending && HrContactGate.PausedKinds.Contains(m.Kind))
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, TelegramOutboxStatus.Cancelled)
                .SetProperty(m => m.Error, "Кандидат просил связаться позже — напоминание отменено.").SetProperty(m => m.UpdatedAt, now), ct);
        await db.SaveChangesAsync(ct);
        var interviewsCancelled = await CancelInterviewsAsync(candidateId, "Кандидат просил связаться позже.", null, ct);
        var application = await db.CandidateApplications.AsNoTracking().Where(a => a.CandidateId == candidateId && a.ClosedAt == null)
            .OrderByDescending(a => a.StageChangedAt).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
        IntentJournal.Add(db, candidateId, CandidateIntents.Code(CandidateIntent.PausedByCandidate), from.Detector, "pause", "done", now, from.Text, from.Language,
            from.Confidence, application, from.ConversationId, from.MessageId, before, $"paused_until:{day:yyyy-MM-dd}",
            until is null ? $"Дата не названа — повторное обращение через {CandidateIntents.DefaultPauseDays} дней." : $"Повторное обращение {day:dd.MM.yyyy}.",
            cancelled, interviewsCancelled);
        await db.SaveChangesAsync(ct);
        return day;
    }

    /// <summary>Кандидат написал сам во время паузы — пауза снимается (он вернулся к разговору).</summary>
    public async Task<bool> EndPauseOnMessageAsync(Guid candidateId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ended = await db.Candidates.Where(c => c.Id == candidateId && c.ContactPausedUntil != null)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ContactPausedUntil, (DateTimeOffset?)null).SetProperty(c => c.ContactPauseReason, (string?)null), ct);
        if (ended > 0)
        {
            IntentJournal.Add(db, candidateId, CandidateIntents.Code(CandidateIntent.PausedByCandidate), "system", "resume", "done", now,
                statusBefore: "paused", statusAfter: "active", reason: "Кандидат написал сам — пауза снята.");
            await db.SaveChangesAsync(ct);
        }

        return ended > 0;
    }

    private static string? Cut(string? s, int max) => s is { Length: > 0 } t ? (t.Length <= max ? t : t[..max]) : null;
}

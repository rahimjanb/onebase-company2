using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Telegram.Outbox;

/// <summary>Что отправить: аккаунт, чат, подразделение, вид, текст, ключ идемпотентности (одно действие — одна отправка), автор, связанная запись.</summary>
public sealed record OutboxRequest(
    Guid AccountId,
    long PeerId,
    Guid? ConversationId,
    string Department,
    string Kind,
    string Text,
    string IdempotencyKey,
    string Author,
    Guid? CreatedById = null,
    int? ReplyToMessageId = null,
    string? RelatedType = null,
    Guid? RelatedId = null,
    DateTimeOffset? NotBefore = null,
    OutboxFile? File = null);

/// <summary>Файл к сообщению: уже в хранилище (ключ), имя, тип, размер; текст сообщения — подпись к нему.</summary>
public sealed record OutboxFile(string Key, string FileName, string ContentType, long Size);

/// <summary>После отправки или окончательной ошибки — подразделение обновляет свои записи (история переписки, публикация, исключение для HR).</summary>
public interface ITelegramOutboxObserver
{
    Task OnSentAsync(TelegramOutgoingMessage row, CancellationToken ct);

    Task OnFailedAsync(TelegramOutgoingMessage row, CancellationToken ct);
}

/// <summary>
/// Проверка перед отправкой, которую подразделение ставит на свои сообщения (HR — запрет связи DO_NOT_CONTACT и пауза кандидата). Причина —
/// сообщение не уходит. Очередь проверяет дважды: при постановке (сообщение HR из OneBase — сразу понятная ошибка, автоматическое — строка
/// «отменено» с причиной) и непосредственно перед отправкой — в транзакции с блокировкой LockKey собеседника, в которой сообщение и
/// захватывается: подразделение ставит запрет под той же блокировкой, поэтому параллельные задачи его не обходят.
/// </summary>
public interface ITelegramOutboxGate
{
    /// <summary>Подразделение, сообщения которого проверяются (hr).</summary>
    bool Guards(string department);

    /// <summary>Ключ блокировки PostgreSQL (pg_advisory_xact_lock) для собеседника.</summary>
    long LockKey(long peerId);

    /// <summary>Почему нельзя отправлять (null — можно).</summary>
    Task<string?> BlockReasonAsync(string department, Guid accountId, long peerId, string kind, string author, CancellationToken ct);
}

/// <summary>
/// Сигнал очереди исходящих: новое сообщение — круг отправки сразу, не дожидаясь очередных 3 секунд (ответ ИИ-агента уходит в тот же миг).
/// </summary>
public sealed class TelegramOutboxSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // круг уже запрошен
        }
    }

    /// <summary>Ждать сигнала, но не дольше timeout (очередь всё равно проверяется регулярно — отложенные сообщения, повторы).</summary>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

/// <summary>Поставить сообщение в очередь исходящих подразделения. Тот же ключ — та же строка (повтор действия дубля не даёт).</summary>
public sealed class TelegramOutbox(IAppDbContext db, TimeProvider clock, TelegramOutboxSignal? signal = null, IEnumerable<ITelegramOutboxGate>? gates = null)
{
    private readonly IReadOnlyList<ITelegramOutboxGate> _gates = gates?.ToList() ?? [];

    public async Task<TelegramOutgoingMessage> EnqueueAsync(OutboxRequest r, CancellationToken ct)
    {
        var existing = await db.TelegramOutgoingMessages.FirstOrDefaultAsync(m => m.IdempotencyKey == r.IdempotencyKey, ct);
        if (existing is not null)
        {
            return existing;
        }

        // Запрет подразделения (HR: кандидат просил не писать). Сотрудник видит причину сразу; автоматическое сообщение остаётся в очереди
        // строкой «отменено» с причиной — для истории и чтобы повтор с тем же ключом не поставил его снова.
        string? blocked = null;
        foreach (var gate in _gates.Where(g => g.Guards(r.Department)))
        {
            blocked ??= await gate.BlockReasonAsync(r.Department, r.AccountId, r.PeerId, r.Kind, r.Author, ct);
        }

        if (blocked is not null && r.Author == "user")
        {
            throw new FieldValidationException(blocked);
        }

        var text = r.Text.Trim();
        if (text.Length == 0 && r.File is null)
        {
            throw new FieldValidationException("Пустое сообщение.");
        }

        if (text.Length > TelegramRules.MaxMessageLength)
        {
            throw new FieldValidationException($"Сообщение длиннее {TelegramRules.MaxMessageLength} символов.");
        }

        var row = new TelegramOutgoingMessage
        {
            AccountId = r.AccountId,
            PeerId = r.PeerId,
            ConversationId = r.ConversationId,
            Department = r.Department,
            Kind = r.Kind,
            Text = text,
            ReplyToMessageId = r.ReplyToMessageId,
            IdempotencyKey = r.IdempotencyKey,
            Author = r.Author,
            CreatedById = r.CreatedById,
            RelatedType = r.RelatedType,
            RelatedId = r.RelatedId,
            NextAttemptAt = r.NotBefore ?? clock.GetUtcNow(),
            Status = blocked is null ? TelegramOutboxStatus.Pending : TelegramOutboxStatus.Cancelled,
            Error = blocked,
            FileKey = r.File?.Key,
            FileName = r.File?.FileName,
            FileContentType = r.File?.ContentType,
            FileSize = r.File?.Size,
        };
        db.TelegramOutgoingMessages.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
            if (blocked is null)
            {
                signal?.Notify();
            }

            return row;
        }
        catch (DbUpdateException)
        {
            db.TelegramOutgoingMessages.Remove(row);
            return await db.TelegramOutgoingMessages.FirstAsync(m => m.IdempotencyKey == r.IdempotencyKey, ct);
        }
    }
}

/// <summary>
/// Отправка очереди исходящих: по одному сообщению на аккаунт и подразделение за круг (части одного ответа ИИ-агента — подряд), с паузой и
/// суточным лимитом подразделения на номере.
/// FLOOD_WAIT — ждём, сколько просит Telegram (попыткой не считается); временная ошибка — до 3 попыток; «неизвестно, дошло ли» — Unknown без
/// автоповтора; PEER_FLOOD — отправка подразделения с номера останавливается на сутки (продажи этим не останавливаются).
/// </summary>
public sealed class TelegramOutboxRunner(
    IAppDbContext db,
    ITelegramGateway telegram,
    IFileStorage storage,
    IEnumerable<ITelegramOutboxObserver> observers,
    TimeProvider clock,
    ILogger<TelegramOutboxRunner> logger,
    IEnumerable<ITelegramOutboxGate>? gates = null)
{
    private readonly IReadOnlyList<ITelegramOutboxGate> _gates = gates?.ToList() ?? [];

    public static readonly TimeSpan PeerFloodPause = TimeSpan.FromHours(24);

    private static readonly TimeSpan Tashkent = TimeSpan.FromHours(5);

    /// <summary>После запуска сервера: «отправляется» — в Unknown (могло уйти), без автоповтора.</summary>
    public Task<int> RecoverAsync(CancellationToken ct) =>
        db.TelegramOutgoingMessages.Where(m => m.Status == TelegramOutboxStatus.Sending)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, TelegramOutboxStatus.Unknown)
                .SetProperty(m => m.Error, "Сервер перезапустился во время отправки — неизвестно, дошло ли сообщение; проверьте чат."), ct);

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var stale = now - TelegramRules.StaleSending;
        await db.TelegramOutgoingMessages.Where(m => m.Status == TelegramOutboxStatus.Sending && m.UpdatedAt < stale)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, TelegramOutboxStatus.Unknown)
                .SetProperty(m => m.Error, "Telegram долго не подтверждал отправку — неизвестно, дошло ли сообщение; проверьте чат."), ct);

        var due = await db.TelegramOutgoingMessages.AsNoTracking().Where(m => m.Status == TelegramOutboxStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt).Take(200).ToListAsync(ct);
        var sent = 0;
        foreach (var group in due.GroupBy(m => (m.AccountId, m.Department)))
        {
            var settings = await db.TelegramAccountDepartments.AsNoTracking()
                .FirstOrDefaultAsync(d => d.AccountId == group.Key.AccountId && d.Department == group.Key.Department, ct);
            if (settings?.PausedUntil is { } paused && paused > now)
            {
                continue;
            }

            var interval = TimeSpan.FromSeconds(Math.Max(1, settings?.MinIntervalSeconds ?? 5));
            var last = await db.TelegramOutgoingMessages.AsNoTracking()
                .Where(m => m.AccountId == group.Key.AccountId && m.Department == group.Key.Department && m.SentAt != null)
                .OrderByDescending(m => m.SentAt).Select(m => new { m.SentAt, m.RelatedType, m.RelatedId, m.PeerId }).FirstOrDefaultAsync(ct);

            // Части ответа ставятся в очередь по одной: круг, разбуженный первой частью, мог её уже отправить без остальных. Продолжение
            // начатого ответа тому же собеседнику — первым и без паузы номера (пауза — между разными собеседниками и сообщениями).
            var continuation = last is { RelatedType: { } lastType, RelatedId: { } lastRelated, PeerId: var lastPeer }
                ? group.FirstOrDefault(m => m.RelatedType == lastType && m.RelatedId == lastRelated && m.PeerId == lastPeer)
                : null;
            if (continuation is null && last?.SentAt is { } l && now - l < interval)
            {
                continue;
            }

            var dayStart = new DateTimeOffset((now + Tashkent).Date, TimeSpan.Zero) - Tashkent;
            var today = await db.TelegramOutgoingMessages.CountAsync(m => m.AccountId == group.Key.AccountId && m.Department == group.Key.Department
                && m.Status == TelegramOutboxStatus.Sent && m.SentAt >= dayStart, ct);
            if (today >= (settings?.DailyLimit ?? 200))
            {
                continue;
            }

            var first = continuation ?? group.First();
            if (!await SendAsync(first.Id, now, ct))
            {
                continue;
            }

            sent++;

            // Остальные части того же ответа ИИ-агента — сразу следом, без паузы номера: собеседник получает ответ целиком, в тот же миг.
            if (first.RelatedType is { } relatedType && first.RelatedId is { } related)
            {
                var left = (settings?.DailyLimit ?? 200) - today - 1;
                foreach (var next in group.Where(m => m.Id != first.Id && m.RelatedType == relatedType && m.RelatedId == related && m.PeerId == first.PeerId))
                {
                    if (left-- <= 0 || !await SendAsync(next.Id, clock.GetUtcNow(), ct))
                    {
                        break;
                    }

                    sent++;
                }
            }
        }

        return sent;
    }

    private Task<int> ClaimAsync(Guid id, DateTimeOffset now, CancellationToken ct) =>
        db.TelegramOutgoingMessages.Where(m => m.Id == id && m.Status == TelegramOutboxStatus.Pending)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, TelegramOutboxStatus.Sending).SetProperty(m => m.Attempts, m => m.Attempts + 1)
                .SetProperty(m => m.UpdatedAt, now), ct);

    /// <summary>
    /// Захват сообщения. Есть проверка подразделения (HR) — проверка и захват в одной транзакции под блокировкой собеседника. Запрет ставится под
    /// той же блокировкой (ContactBlocks), поэтому порядок строгий: либо запрет зафиксирован раньше — здесь он виден и сообщение отменяется, либо
    /// захват был раньше — сообщение уже уходило в Telegram в момент запрета. Параллельная задача не может проверить «до» запрета и отправить
    /// «после». Без проверок — прежний условный UPDATE.
    /// </summary>
    private async Task<bool> GuardedClaimAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        var head = await db.TelegramOutgoingMessages.AsNoTracking().Where(m => m.Id == id)
            .Select(m => new { m.Department, m.AccountId, m.PeerId, m.Kind, m.Author }).FirstOrDefaultAsync(ct);
        var gates = head is null ? [] : _gates.Where(g => g.Guards(head.Department)).ToList();
        if (head is null || gates.Count == 0)
        {
            return await ClaimAsync(id, now, ct) > 0;
        }

        await using var tx = await db.LockedTransactionAsync(gates.Select(g => g.LockKey(head.PeerId)).ToList(), ct);
        foreach (var gate in gates)
        {
            if (await gate.BlockReasonAsync(head.Department, head.AccountId, head.PeerId, head.Kind, head.Author, ct) is { } reason)
            {
                await db.TelegramOutgoingMessages.Where(m => m.Id == id && m.Status == TelegramOutboxStatus.Pending)
                    .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, TelegramOutboxStatus.Cancelled).SetProperty(m => m.Error, reason)
                        .SetProperty(m => m.UpdatedAt, now), ct);
                await tx.CommitAsync(ct);
                logger.LogInformation("Очередь исходящих: сообщение {Message} не отправлено — {Reason}", id, reason);
                return false;
            }
        }

        var claimed = await ClaimAsync(id, now, ct);
        await tx.CommitAsync(ct);
        return claimed > 0;
    }

    private async Task<bool> SendAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        if (!await GuardedClaimAsync(id, now, ct))
        {
            return false;
        }

        var row = await db.TelegramOutgoingMessages.FirstAsync(m => m.Id == id, ct);
        var chat = await db.TelegramChats.AsNoTracking().FirstOrDefaultAsync(c => c.AccountId == row.AccountId && c.PeerId == row.PeerId, ct);
        if (chat is null)
        {
            await FailAsync(row, TelegramOutboxStatus.Failed, "Чат не найден у аккаунта — обновите список чатов в «Настройки → Telegram».", ct);
            return false;
        }

        var peer = new TelegramPeerRef(chat.PeerId, chat.Type, chat.IsChannelPeer, chat.AccessHash);
        try
        {
            IReadOnlyList<TelegramFile> files = [];
            if (row.FileKey is { } key)
            {
                // Файл от HR: из хранилища OneBase; изображение — фото, остальное — документ; текст — подпись.
                using var buffer = new MemoryStream();
                await storage.DownloadAsync(key, buffer, ct);
                var type = row.FileContentType ?? "application/octet-stream";
                files = [new TelegramFile(row.FileName ?? "file", type, buffer.ToArray(), type is "image/jpeg" or "image/png")];
            }

            var result = await telegram.SendAsync(row.AccountId, peer, new TelegramOutgoing(row.Text.Length == 0 ? null : row.Text, false, files, row.ReplyToMessageId), ct);
            row.Status = TelegramOutboxStatus.Sent;
            row.SentAt = clock.GetUtcNow();
            row.UpdatedAt = row.SentAt;
            row.MessageIds = string.Join(',', result.MessageIds);
            row.Error = null;
            await db.SaveChangesAsync(ct);
            foreach (var observer in observers)
            {
                await observer.OnSentAsync(row, ct);
            }

            return true;
        }
        catch (TelegramException ex) when (ex.Kind == TelegramErrorKind.Flood)
        {
            row.Status = TelegramOutboxStatus.Pending;
            row.Attempts = Math.Max(0, row.Attempts - 1);
            row.NextAttemptAt = clock.GetUtcNow().AddSeconds(Math.Max(5, ex.WaitSeconds ?? 60));
            row.Error = ex.Message;
            await db.SaveChangesAsync(ct);
        }
        catch (TelegramException ex) when (ex.Kind == TelegramErrorKind.Transient && row.Attempts < TelegramRules.MaxAttempts)
        {
            row.Status = TelegramOutboxStatus.Pending;
            row.NextAttemptAt = clock.GetUtcNow() + TelegramRules.RetryDelay(row.Attempts);
            row.Error = ex.Message;
            await db.SaveChangesAsync(ct);
        }
        catch (TelegramException ex) when (ex.Message.Contains("PEER_FLOOD", StringComparison.Ordinal))
        {
            await db.TelegramAccountDepartments.Where(d => d.AccountId == row.AccountId && d.Department == row.Department)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.PausedUntil, clock.GetUtcNow() + PeerFloodPause).SetProperty(d => d.PauseReason, ex.Message), ct);
            logger.LogWarning("Telegram {Account}: PEER_FLOOD — отправка подразделения {Department} остановлена на сутки", row.AccountId, row.Department);
            await FailAsync(row, TelegramOutboxStatus.Failed, ex.Message, ct);
        }
        catch (TelegramException ex)
        {
            var unknown = ex.Message.Contains("неизвестно, дошло ли", StringComparison.Ordinal);
            await FailAsync(row, unknown ? TelegramOutboxStatus.Unknown : TelegramOutboxStatus.Failed, ex.Message, ct);
        }

        return false;
    }

    private async Task FailAsync(TelegramOutgoingMessage row, TelegramOutboxStatus status, string error, CancellationToken ct)
    {
        row.Status = status;
        row.Error = error.Length <= 1000 ? error : error[..1000];
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        foreach (var observer in observers)
        {
            await observer.OnFailedAsync(row, ct);
        }
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Security;
using OneBase.Application.Telegram;
using OneBase.Domain.Audit;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>
/// Обработка одного обновления Telegram для «AI-финансиста»:
/// <list type="bullet">
/// <item>личка: привязка Telegram одноразовым кодом из OneBase (/start КОД), /help, /status, приём документов и текстовых сообщений;</item>
/// <item>группы: бота добавили — группа ждёт администратора (юрлицо и включение); в включённой группе принимаются файлы от привязанных
/// сотрудников с доступом к юрлицу группы;</item>
/// <item>кнопки: выбор юрлица для документа из лички, если у сотрудника их несколько.</item>
/// </list>
/// Непривязанные и сотрудники без доступа ничего не сохраняют. Документ — оригинал в хранилище и строка в базе; повтор того же файла
/// (тот же SHA-256 или file_unique_id) не сохраняется второй раз.
/// </summary>
public sealed class FinanceAgentProcessor(
    IAppDbContext db,
    FinanceAgentBotStore bots,
    ITelegramBotApi api,
    IFileStorage storage,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<FinanceAgentProcessor> logger)
{
    /// <summary>Больше попыток на одно обновление не делается (сбои сети, хранилища) — оно помечается ошибкой.</summary>
    public const int MaxAttempts = 5;

    private const string LegalEntityCallback = "le:";

    /// <summary>Обработать обновление; исключение — сбой, который можно повторить (строка остаётся в очереди до MaxAttempts).</summary>
    public async Task ProcessAsync(Guid updateRowId, CancellationToken ct)
    {
        var row = await db.FinanceAgentUpdates.FirstOrDefaultAsync(u => u.Id == updateRowId && u.Status == FinanceAgentUpdateStatus.Received, ct);
        if (row is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        row.Attempts++;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        var bot = await bots.ReadyAsync(ct);
        var update = TgUpdate.Parse(row.Payload);
        FinanceAgentUpdateStatus status;
        if (bot is null || update is null)
        {
            status = FinanceAgentUpdateStatus.Ignored;
            row.Error = bot is null ? "Бот не подключён." : "Не обновление Telegram.";
        }
        else
        {
            status = await HandleAsync(bot, update, ct);
            row.Error = null;
            bot.Bot.LastUpdateAt = now;
        }

        row.Status = status;
        row.ProcessedAt = clock.GetUtcNow();
        row.UpdatedAt = row.ProcessedAt.Value;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Сбой обработки: повторить позже или (после MaxAttempts) пометить ошибкой. Вызывается в новой области (чистый контекст).</summary>
    public async Task FailAsync(Guid updateRowId, string error, bool retry, CancellationToken ct)
    {
        var row = await db.FinanceAgentUpdates.FirstOrDefaultAsync(u => u.Id == updateRowId, ct);
        if (row is null || row.Status != FinanceAgentUpdateStatus.Received)
        {
            return;
        }

        row.Error = Short(error, 1000);
        row.UpdatedAt = clock.GetUtcNow();
        if (!retry || row.Attempts >= MaxAttempts)
        {
            row.Status = FinanceAgentUpdateStatus.Failed;
            row.ProcessedAt = row.UpdatedAt;
        }

        await db.SaveChangesAsync(ct);
    }

    private Task<FinanceAgentUpdateStatus> HandleAsync(FinanceAgentBotContext bot, TgUpdate update, CancellationToken ct)
    {
        if (update.Message is { } message)
        {
            return message.Chat.IsPrivate ? PrivateAsync(bot, message, ct)
                : message.Chat.IsGroup ? GroupAsync(bot, message, ct)
                : Task.FromResult(FinanceAgentUpdateStatus.Ignored);
        }

        if (update.CallbackQuery is { } callback)
        {
            return CallbackAsync(bot, callback, ct);
        }

        if (update.MyChatMember is { } member)
        {
            return MembershipAsync(bot, member, ct);
        }

        // Правки сообщений и посты каналов документами не считаются.
        return Task.FromResult(FinanceAgentUpdateStatus.Ignored);
    }

    // ---------- Личка ----------

    private async Task<FinanceAgentUpdateStatus> PrivateAsync(FinanceAgentBotContext bot, TgMessage message, CancellationToken ct)
    {
        if (message.From is not { IsBot: false } from)
        {
            return FinanceAgentUpdateStatus.Ignored;
        }

        var text = message.Text?.Trim();
        var command = Command(text, bot.Bot.Username);
        var link = await db.FinanceAgentUsers.FirstOrDefaultAsync(u => u.TelegramUserId == from.Id, ct);
        if (link is not null)
        {
            link.PrivateChatId = message.Chat.Id;
            link.Username = Short(from.Username, 64);
            link.Name = Short(from.Name, 200);
        }

        var code = TelegramRules.FindLinkCode(command is "/start" ? text![6..] : text);
        if (code is not null && !HasFile(message))
        {
            await RedeemAsync(bot, message, from, link, code, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        switch (command)
        {
            case "/start":
                await ReplyAsync(bot, message, link is null ? Texts.HowToLink : Texts.Welcome, ct);
                return FinanceAgentUpdateStatus.Processed;
            case "/help":
                await ReplyAsync(bot, message, link is null ? Texts.HowToLink : Texts.Help, ct);
                return FinanceAgentUpdateStatus.Processed;
            case "/status":
                await ReplyAsync(bot, message, link is null ? Texts.HowToLink : await StatusAsync(link.UserId, ct), ct);
                return FinanceAgentUpdateStatus.Processed;
            case not null:
                await ReplyAsync(bot, message, Texts.UnknownCommand, ct);
                return FinanceAgentUpdateStatus.Processed;
        }

        if (!HasFile(message) && string.IsNullOrWhiteSpace(text))
        {
            return FinanceAgentUpdateStatus.Ignored;
        }

        if (link is null)
        {
            await ReplyAsync(bot, message, Texts.HowToLink, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        var actor = await db.FinanceAgentActorAsync(link.UserId, ct);
        if (actor is not { CanUse: true })
        {
            await ReplyAsync(bot, message, Texts.NoAccess, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        if (!HasFile(message) && !LooksFinancial(text))
        {
            // «Спасибо», «ок» — не документ.
            await ReplyAsync(bot, message, Texts.NotADocument, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        await IntakeAsync(bot, message, actor, null, ct);
        return FinanceAgentUpdateStatus.Processed;
    }

    private async Task RedeemAsync(FinanceAgentBotContext bot, TgMessage message, TgUser from, FinanceAgentUser? link, string code, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = TelegramRules.HashLinkCode(code);
        var row = await db.TelegramLinkCodes.FirstOrDefaultAsync(c => c.CodeHash == hash, ct);
        if (row is null || row.UsedAt is not null)
        {
            await ReplyAsync(bot, message, Texts.CodeInvalid, ct);
            return;
        }

        if (row.ExpiresAt <= now)
        {
            await ReplyAsync(bot, message, Texts.CodeExpired, ct);
            return;
        }

        var actor = await db.FinanceAgentActorAsync(row.UserId, ct);
        if (actor is not { CanUse: true })
        {
            // Код не гасится: доступ могут выдать, пока код действует.
            await ReplyAsync(bot, message, Texts.NoAccess, ct);
            return;
        }

        if (link is not null && link.UserId != row.UserId)
        {
            await ReplyAsync(bot, message, Texts.LinkedToOther, ct);
            return;
        }

        if (link is null)
        {
            link = new FinanceAgentUser { TelegramUserId = from.Id, UserId = row.UserId, LinkedAt = now };
            db.FinanceAgentUsers.Add(link);
        }

        link.Username = Short(from.Username, 64);
        link.Name = Short(from.Name, 200);
        link.PrivateChatId = message.Chat.Id;
        link.UpdatedAt = now;
        row.UsedAt = now;
        row.TelegramUserId = from.Id;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, row.UserId.ToString(), "finagent.link.verified", nameof(FinanceAgentUser), link.Id.ToString(),
            new { telegramUserId = from.Id }, ct);

        var entities = await EntityNamesAsync(actor.SubmitEntities, ct);
        await ReplyAsync(bot, message, Texts.Linked(actor.Name, entities), ct);
    }

    private async Task<string> StatusAsync(Guid userId, CancellationToken ct)
    {
        var actor = await db.FinanceAgentActorAsync(userId, ct);
        if (actor is not { CanUse: true })
        {
            return Texts.NoAccess;
        }

        var entities = await EntityNamesAsync(actor.SubmitEntities, ct);
        var recent = await db.FinanceAgentDocuments.AsNoTracking()
            .Where(d => d.SenderId == userId && d.DeletedAt == null)
            .OrderByDescending(d => d.Number)
            .Take(5)
            .Select(d => new { d.Number, d.FileName, d.Status, d.CreatedAt, Entity = d.LegalEntity!.Name })
            .ToListAsync(ct);
        var sb = new StringBuilder();
        sb.Append("Вы: ").Append(actor.Name).AppendLine();
        sb.Append("Юрлица: ").AppendLine(entities.Count > 0 ? string.Join(", ", entities) : "нет доступа ни к одному — попросите администратора");
        if (recent.Count > 0)
        {
            sb.AppendLine().AppendLine("Последние документы:");
            foreach (var d in recent)
            {
                sb.Append('№').Append(d.Number).Append(" · ").Append(d.FileName).Append(" · ").Append(Texts.Status(d.Status));
                if (d.Entity is not null)
                {
                    sb.Append(" · ").Append(d.Entity);
                }

                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd();
    }

    // ---------- Группы ----------

    private async Task<FinanceAgentUpdateStatus> GroupAsync(FinanceAgentBotContext bot, TgMessage message, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var group = await db.FinanceAgentGroups.FirstOrDefaultAsync(g => g.ChatId == message.Chat.Id, ct);
        if (message.MigrateToChatId is { } newChatId)
        {
            // Группа стала супергруппой: у неё новый id — настройки переходят на него.
            if (group is not null && !await db.FinanceAgentGroups.AnyAsync(g => g.ChatId == newChatId, ct))
            {
                group.ChatId = newChatId;
                group.ChatType = "supergroup";
                group.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }

            return FinanceAgentUpdateStatus.Processed;
        }

        if (group is null)
        {
            // Бота добавили раньше, чем он начал вести список: группа появляется в OneBase и ждёт администратора.
            group = NewGroup(message.Chat, message.From?.Id);
            db.FinanceAgentGroups.Add(group);
        }

        group.Title = Short(message.NewChatTitle ?? message.Chat.Title, 255) ?? group.Title;
        group.ChatType = message.Chat.Type;
        group.LastMessageAt = now;
        group.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        var text = message.Text ?? message.Caption;
        if (TelegramRules.FindLinkCode(text) is { } code)
        {
            await BurnAsync(code, ct);
            await ReplyAsync(bot, message, Texts.CodeInGroup, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        var command = Command(message.Text?.Trim(), bot.Bot.Username);
        if (command is "/help" or "/start")
        {
            await ReplyAsync(bot, message, group.Status == FinanceAgentGroupStatus.Active ? Texts.GroupHelp : Texts.GroupPending, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        if (group.Status != FinanceAgentGroupStatus.Active || group.LegalEntityId is not { } entityId || !HasFile(message)
            || message.From is not { IsBot: false } from)
        {
            return FinanceAgentUpdateStatus.Ignored;
        }

        var link = await db.FinanceAgentUsers.AsNoTracking().FirstOrDefaultAsync(u => u.TelegramUserId == from.Id, ct);
        if (link is null)
        {
            await ReplyAsync(bot, message, Texts.GroupNotLinked, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        var actor = await db.FinanceAgentActorAsync(link.UserId, ct);
        if (actor is not { CanUse: true })
        {
            await ReplyAsync(bot, message, Texts.NoAccess, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        if (!actor.Can(entityId, FinanceLegalEntityAccessLevel.Submit))
        {
            await ReplyAsync(bot, message, Texts.NoEntityAccess, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        if (group.OnlyListedUsers && !actor.CanManage
                                  && !await db.FinanceAgentGroupUsers.AnyAsync(u => u.GroupId == group.Id && u.UserId == actor.UserId && u.CanSubmit, ct))
        {
            await ReplyAsync(bot, message, Texts.NotInGroupList, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        await IntakeAsync(bot, message, actor, group, ct);
        return FinanceAgentUpdateStatus.Processed;
    }

    private async Task<FinanceAgentUpdateStatus> MembershipAsync(FinanceAgentBotContext bot, TgChatMemberUpdated member, CancellationToken ct)
    {
        if (!member.Chat.IsGroup || member.NewChatMember is null)
        {
            return FinanceAgentUpdateStatus.Ignored;
        }

        var now = clock.GetUtcNow();
        var group = await db.FinanceAgentGroups.FirstOrDefaultAsync(g => g.ChatId == member.Chat.Id, ct);
        var joined = member.NewChatMember.IsIn;
        var wasIn = member.OldChatMember?.IsIn ?? false;
        if (joined)
        {
            if (group is null)
            {
                group = NewGroup(member.Chat, member.From.Id);
                db.FinanceAgentGroups.Add(group);
            }
            else if (group.Status == FinanceAgentGroupStatus.Left)
            {
                // Вернули в группу: снова ждёт администратора — включённым без проверки не становится.
                group.Status = FinanceAgentGroupStatus.Pending;
                group.AddedByTelegramUserId = member.From.Id;
            }

            group.BotIsAdmin = member.NewChatMember.Status is "administrator" or "creator";
        }
        else if (group is not null)
        {
            group.Status = FinanceAgentGroupStatus.Left;
            group.BotIsAdmin = false;
        }
        else
        {
            return FinanceAgentUpdateStatus.Ignored;
        }

        group.Title = Short(member.Chat.Title, 255) ?? group.Title;
        group.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.System, "finance-agent", joined ? "finagent.group.joined" : "finagent.group.left", nameof(FinanceAgentGroup),
            group.Id.ToString(), new { chatId = member.Chat.Id, byTelegramUserId = member.From.Id, admin = group.BotIsAdmin }, ct);

        if (joined && !wasIn)
        {
            await SendAsync(bot, member.Chat.Id, group.Status == FinanceAgentGroupStatus.Active ? Texts.GroupHelp : Texts.GroupPending, null, null, ct);
        }

        return FinanceAgentUpdateStatus.Processed;
    }

    private static FinanceAgentGroup NewGroup(TgChat chat, long? addedBy) => new()
    {
        ChatId = chat.Id,
        Title = Short(chat.Title, 255) ?? $"Группа {chat.Id}",
        ChatType = chat.Type,
        Status = FinanceAgentGroupStatus.Pending,
        AddedByTelegramUserId = addedBy,
    };

    // ---------- Приём документа ----------

    private sealed record DuplicateRow(Guid Id, long Number, DateTimeOffset CreatedAt, Guid? SenderId, Guid? LegalEntityId, string? Sender);

    private sealed record Incoming(string? FileId, string? UniqueId, long? Size, string? FileName, bool IsPhoto, bool IsVoice);

    /// <summary>Текст похож на описание операции: есть цифры (сумма, номер, дата) и он не короче пары слов.</summary>
    private static bool LooksFinancial(string? text) => text is { Length: >= 8 } && text.Any(char.IsDigit);

    private static bool HasFile(TgMessage m) => m.Document is not null || m.Photo is { Count: > 0 } || m.Voice is not null || m.Audio is not null;

    private static Incoming? Pick(TgMessage m)
    {
        if (m.Document is { } d)
        {
            return new Incoming(d.FileId, d.FileUniqueId, d.FileSize, d.FileName, false, false);
        }

        if (m.Photo is { Count: > 0 } photos)
        {
            // Самый крупный размер — последний.
            var p = photos.OrderBy(x => (long)x.Width * x.Height).Last();
            return new Incoming(p.FileId, p.FileUniqueId, p.FileSize, null, true, false);
        }

        if ((m.Voice ?? m.Audio) is { } v)
        {
            return new Incoming(v.FileId, v.FileUniqueId, v.FileSize, v.FileName, false, true);
        }

        return null;
    }

    private async Task IntakeAsync(FinanceAgentBotContext bot, TgMessage message, FinanceAgentActor actor, FinanceAgentGroup? group, CancellationToken ct)
    {
        var chatId = message.Chat.Id;
        if (await db.FinanceAgentDocuments.AnyAsync(d => d.ChatId == chatId && d.MessageId == message.MessageId, ct))
        {
            return; // повторная обработка того же сообщения
        }

        var maxBytes = (long)Math.Clamp(bot.Bot.MaxFileMb, 1, FinanceAgentFiles.MaxFileMbLimit) * 1024 * 1024;
        var allowed = FinanceAgentFiles.ParseKinds(group?.AllowedKinds ?? bot.Bot.AllowedKinds);
        var incoming = Pick(message);
        byte[] data;
        FinanceAgentFileCheck check;
        string fileName;
        if (incoming is null)
        {
            // Текстовое сообщение в личке: «оплатили поставщику…» — тоже документ (разбор — по тексту).
            var text = message.Text!.Trim();
            data = Encoding.UTF8.GetBytes(text);
            check = new FinanceAgentFileCheck(FinanceAgentFileKind.Text, "text/plain; charset=utf-8", ".txt", null);
            fileName = $"сообщение-{message.MessageId}.txt";
        }
        else
        {
            if (incoming.Size > maxBytes)
            {
                await ReplyAsync(bot, message, Texts.TooLarge(bot.Bot.MaxFileMb), ct);
                return;
            }

            try
            {
                var file = await api.GetFileAsync(bot.Token, incoming.FileId!, ct);
                if (file.FileSize > maxBytes || file.FilePath is null)
                {
                    await ReplyAsync(bot, message, Texts.TooLarge(bot.Bot.MaxFileMb), ct);
                    return;
                }

                data = await api.DownloadFileAsync(bot.Token, file.FilePath, maxBytes, ct);
            }
            catch (TelegramBotFileTooLargeException)
            {
                await ReplyAsync(bot, message, Texts.TooLarge(bot.Bot.MaxFileMb), ct);
                return;
            }
            catch (TelegramBotApiException e) when (e.Code == 400)
            {
                // «file is too big» и подобное — повтор не поможет.
                await ReplyAsync(bot, message, Texts.TooLarge(bot.Bot.MaxFileMb), ct);
                return;
            }

            check = FinanceAgentFiles.Check(data, incoming.FileName);
            if (!check.Ok)
            {
                await audit.LogAsync(ActorType.User, actor.UserId.ToString(), "finagent.document.rejected", nameof(FinanceAgentDocument), null,
                    new { chatId, messageId = message.MessageId, reason = check.Error, size = data.Length }, ct);
                await ReplyAsync(bot, message, check.Error!, ct);
                return;
            }

            fileName = CleanFileName(incoming.FileName)
                       ?? (incoming.IsPhoto ? $"фото-{message.MessageId}{check.Extension}" : incoming.IsVoice ? $"голосовое-{message.MessageId}{check.Extension}"
                           : $"файл-{message.MessageId}{check.Extension}");
        }

        if (!allowed.Contains(check.Kind))
        {
            await ReplyAsync(bot, message, Texts.KindNotAllowed(check.Kind, allowed), ct);
            return;
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(data));
        var uniqueId = incoming?.UniqueId is { Length: > 0 } u ? u : null;
        // Повтор файла — тот же SHA-256 или file_unique_id. Текст сообщения повтором не считается: «оплатили 5 млн» дважды — бывают две оплаты
        // (двойные операции ловит сверка реквизитов при разборе).
        var duplicate = incoming is null
            ? null
            : await db.FinanceAgentDocuments.AsNoTracking()
                .Where(d => d.DeletedAt == null && d.Kind != FinanceAgentFileKind.Text && (d.Sha256 == sha || (uniqueId != null && d.FileUniqueId == uniqueId)))
                .OrderBy(d => d.Number)
                .Select(d => new DuplicateRow(d.Id, d.Number, d.CreatedAt, d.SenderId, d.LegalEntityId, d.Sender!.FullName))
                .FirstOrDefaultAsync(ct);
        if (duplicate is not null)
        {
            var visible = actor.CanManage || duplicate.SenderId == actor.UserId
                                          || (duplicate.LegalEntityId is { } e && actor.Can(e, FinanceLegalEntityAccessLevel.View));
            await audit.LogAsync(ActorType.User, actor.UserId.ToString(), "finagent.document.duplicate", nameof(FinanceAgentDocument), duplicate.Id.ToString(),
                new { chatId, messageId = message.MessageId }, ct);
            await ReplyAsync(bot, message, visible ? Texts.Duplicate(duplicate.Number, duplicate.CreatedAt, duplicate.Sender) : Texts.DuplicateHidden, ct);
            return;
        }

        // Юрлицо: из группы; в личке — единственное доступное, названное в подписи или выбранное кнопкой.
        Guid? entityId = group?.LegalEntityId;
        List<(Guid Id, string Name)> choices = [];
        if (group is null)
        {
            var submit = actor.SubmitEntities.ToList();
            var candidates = await db.FinanceLegalEntities.AsNoTracking()
                .Where(e => e.Active && submit.Contains(e.Id))
                .OrderBy(e => e.SortOrder).ThenBy(e => e.Name)
                .Select(e => new { e.Id, e.Name, e.Inn })
                .ToListAsync(ct);
            if (candidates.Count == 0)
            {
                await ReplyAsync(bot, message, Texts.NoEntities, ct);
                return;
            }

            var hint = (message.Caption ?? message.Text ?? "").ToLowerInvariant();
            var named = candidates.Where(c => hint.Contains(c.Name.ToLowerInvariant()) || (c.Inn is { Length: > 0 } inn && hint.Contains(inn))).ToList();
            entityId = candidates.Count == 1 ? candidates[0].Id : named.Count == 1 ? named[0].Id : null;
            choices = candidates.Select(c => (c.Id, c.Name)).ToList();
        }

        var now = clock.GetUtcNow();
        var doc = new FinanceAgentDocument
        {
            LegalEntityId = entityId,
            GroupId = group?.Id,
            ChatId = chatId,
            MessageId = message.MessageId,
            TelegramUserId = message.From!.Id,
            SenderId = actor.UserId,
            Kind = check.Kind,
            FileName = fileName,
            ContentType = check.ContentType,
            SizeBytes = data.Length,
            Sha256 = sha,
            FileUniqueId = uniqueId,
            Caption = Short(incoming is null ? null : message.Caption, 4096),
            Status = entityId is null ? FinanceAgentDocumentStatus.NeedsLegalEntity : FinanceAgentDocumentStatus.Received,
            CreatedAt = now,
            UpdatedAt = now,
        };
        doc.StorageKey = StorageKey(entityId, now, doc.Id, check.Extension);
        await storage.PutAsync(doc.StorageKey, new MemoryStream(data, writable: false), data.Length, check.ContentType, ct);
        db.FinanceAgentDocuments.Add(doc);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Строка не записалась (в том числе то же сообщение параллельно) — оригинал без строки не оставляем.
            db.FinanceAgentDocuments.Entry(doc).State = EntityState.Detached;
            await storage.DeleteAsync(doc.StorageKey, CancellationToken.None);
            throw;
        }

        await audit.LogAsync(ActorType.User, actor.UserId.ToString(), "finagent.document.received", nameof(FinanceAgentDocument), doc.Id.ToString(),
            new { doc.Number, kind = doc.Kind.ToString(), doc.SizeBytes, legalEntityId = entityId, groupId = group?.Id, chatId }, ct);

        string reply;
        IReadOnlyList<IReadOnlyList<TgButton>>? buttons = null;
        if (entityId is { } chosen)
        {
            var entityName = await db.FinanceLegalEntities.AsNoTracking().Where(e => e.Id == chosen).Select(e => e.Name).FirstAsync(ct);
            reply = Texts.Received(doc.Number, fileName, data.Length, entityName);
        }
        else
        {
            reply = Texts.ChooseEntity(doc.Number, fileName);
            buttons = choices.Select(c => (IReadOnlyList<TgButton>)[new TgButton(Short(c.Name, 60)!, $"{LegalEntityCallback}{doc.Number}:{GuidToken(c.Id)}")]).ToList();
        }

        doc.ReplyMessageId = await ReplyAsync(bot, message, reply, ct, buttons);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Ключ оригинала: finance-documents/{юрлицо или unassigned}/{гггг}/{мм}/{документ}/original{.ext}. Имена юрлиц в ключ не попадают.</summary>
    public static string StorageKey(Guid? legalEntityId, DateTimeOffset at, Guid documentId, string extension) =>
        $"finance-documents/{legalEntityId?.ToString("N") ?? "unassigned"}/{at.UtcDateTime:yyyy}/{at.UtcDateTime:MM}/{documentId:N}/original{extension}";

    // ---------- Кнопки ----------

    private async Task<FinanceAgentUpdateStatus> CallbackAsync(FinanceAgentBotContext bot, TgCallbackQuery callback, CancellationToken ct)
    {
        var data = callback.Data ?? "";
        if (!data.StartsWith(LegalEntityCallback, StringComparison.Ordinal) || data[LegalEntityCallback.Length..].Split(':') is not [var numberText, var entityToken]
            || !long.TryParse(numberText, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || ParseGuidToken(entityToken) is not { } entityId)
        {
            await AnswerAsync(bot, callback, null, ct);
            return FinanceAgentUpdateStatus.Ignored;
        }

        var link = await db.FinanceAgentUsers.AsNoTracking().FirstOrDefaultAsync(u => u.TelegramUserId == callback.From.Id, ct);
        var actor = link is null ? null : await db.FinanceAgentActorAsync(link.UserId, ct);
        var doc = await db.FinanceAgentDocuments.FirstOrDefaultAsync(d => d.Number == number && d.DeletedAt == null, ct);
        if (actor is not { CanUse: true } || doc is null || (doc.SenderId != actor.UserId && !actor.CanManage)
            || !actor.Can(entityId, FinanceLegalEntityAccessLevel.Submit))
        {
            await AnswerAsync(bot, callback, Texts.ButtonNotYours, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        if (doc.Status != FinanceAgentDocumentStatus.NeedsLegalEntity || doc.LegalEntityId is not null)
        {
            await AnswerAsync(bot, callback, Texts.AlreadyChosen, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        var entityName = await db.FinanceLegalEntities.AsNoTracking().Where(e => e.Id == entityId && e.Active).Select(e => e.Name).FirstOrDefaultAsync(ct);
        if (entityName is null)
        {
            await AnswerAsync(bot, callback, Texts.ButtonNotYours, ct);
            return FinanceAgentUpdateStatus.Processed;
        }

        // Оригинал переезжает в папку юрлица: скопировать, записать новый ключ, затем удалить старый объект.
        var oldKey = doc.StorageKey;
        if (oldKey is not null)
        {
            var newKey = StorageKey(entityId, doc.CreatedAt, doc.Id, Path.GetExtension(oldKey));
            using var buffer = new MemoryStream();
            await storage.DownloadAsync(oldKey, buffer, ct);
            buffer.Position = 0;
            await storage.PutAsync(newKey, buffer, buffer.Length, doc.ContentType, ct);
            doc.StorageKey = newKey;
        }

        doc.LegalEntityId = entityId;
        doc.Status = FinanceAgentDocumentStatus.Received;
        doc.StatusText = null;
        doc.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        if (oldKey is not null && oldKey != doc.StorageKey)
        {
            await storage.DeleteAsync(oldKey, ct);
        }

        await audit.LogAsync(ActorType.User, actor.UserId.ToString(), "finagent.document.legal_entity_set", nameof(FinanceAgentDocument), doc.Id.ToString(),
            new { doc.Number, legalEntityId = entityId }, ct);
        await AnswerAsync(bot, callback, entityName, ct);
        if (callback.Message is { } shown)
        {
            await TryAsync(() => api.EditMessageAsync(bot.Token, shown.Chat.Id, shown.MessageId, Texts.Received(doc.Number, doc.FileName, doc.SizeBytes, entityName), null, ct));
        }

        return FinanceAgentUpdateStatus.Processed;
    }

    // ---------- Общее ----------

    private async Task BurnAsync(string code, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = TelegramRules.HashLinkCode(code);
        var row = await db.TelegramLinkCodes.FirstOrDefaultAsync(c => c.CodeHash == hash && c.UsedAt == null && c.ExpiresAt > now, ct);
        if (row is not null)
        {
            row.ExpiresAt = now;
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<List<string>> EntityNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.ToList();
        return await db.FinanceLegalEntities.AsNoTracking().Where(e => list.Contains(e.Id)).OrderBy(e => e.SortOrder).ThenBy(e => e.Name)
            .Select(e => e.Name).ToListAsync(ct);
    }

    private Task<long?> ReplyAsync(FinanceAgentBotContext bot, TgMessage to, string text, CancellationToken ct,
        IReadOnlyList<IReadOnlyList<TgButton>>? buttons = null) =>
        SendAsync(bot, to.Chat.Id, text, to.Chat.IsPrivate ? null : to.MessageId, buttons, ct);

    /// <summary>Ответ в Telegram. Не отправилось (бот удалён из чата, пользователь его заблокировал) — запись уже сделана, ответ не повторяется.</summary>
    private async Task<long?> SendAsync(FinanceAgentBotContext bot, long chatId, string text, long? replyTo, IReadOnlyList<IReadOnlyList<TgButton>>? buttons,
        CancellationToken ct)
    {
        try
        {
            return await api.SendMessageAsync(bot.Token, chatId, text, replyTo, buttons, ct);
        }
        catch (TelegramBotApiException e) when (e.Code is 400 or 403)
        {
            logger.LogInformation("AI-финансист: ответ в чат {ChatId} не отправлен: {Error}", chatId, e.Description);
            return null;
        }
    }

    private async Task AnswerAsync(FinanceAgentBotContext bot, TgCallbackQuery callback, string? text, CancellationToken ct) =>
        await TryAsync(() => api.AnswerCallbackAsync(bot.Token, callback.Id, text, ct));

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (TelegramBotApiException e) when (e.Code is 400 or 403)
        {
            logger.LogInformation("AI-финансист: {Error}", e.Description);
        }
    }

    /// <summary>Команда в начале сообщения («/help», «/help@бот»); у чужого бота — null.</summary>
    private static string? Command(string? text, string? botUsername)
    {
        if (text is null || !text.StartsWith('/'))
        {
            return null;
        }

        var word = text.Split([' ', '\n'], 2)[0];
        var at = word.IndexOf('@');
        if (at > 0)
        {
            if (botUsername is not null && !word[(at + 1)..].Equals(botUsername, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            word = word[..at];
        }

        return word.ToLowerInvariant();
    }

    public static string GuidToken(Guid id) => Convert.ToBase64String(id.ToByteArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static Guid? ParseGuidToken(string token)
    {
        if (token.Length != 22)
        {
            return null;
        }

        try
        {
            return new Guid(Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=="));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? CleanFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var clean = new string(Path.GetFileName(name.Trim()).Where(c => !char.IsControl(c) && c is not ('/' or '\\')).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? null : clean.Length > 255 ? clean[^255..] : clean;
    }

    private static string? Short(string? value, int max)
    {
        var t = value?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }

    /// <summary>Тексты бота.</summary>
    public static class Texts
    {
        public const string HowToLink =
            "Здравствуйте! Я AI-финансист OneBase: принимаю счета, акты, платёжки, чеки и другие финансовые документы.\n\n"
            + "Чтобы присылать документы, привяжите Telegram к OneBase: откройте OneBase → AI-финансист → «Привязать Telegram» и отправьте мне код "
            + "(или нажмите ссылку оттуда).";

        public const string Welcome = "Telegram привязан. Присылайте документы сюда или в рабочие группы: PDF, Word, Excel, фото, скриншоты, голосовые. /help — подсказка.";

        public const string Help =
            "Что я принимаю: PDF, Word (DOCX, DOC), Excel (XLSX, XLS), фото и скриншоты, голосовые и текст.\n"
            + "Если у вас несколько юрлиц — спрошу, к какому относится документ (или напишите название юрлица в подписи).\n"
            + "Один и тот же файл дважды не сохраняется.\n\n/status — ваши юрлица и последние документы.";

        public const string UnknownCommand = "Такой команды нет. /help — подсказка.";

        public const string NotADocument =
            "Пришлите документ (PDF, Word, Excel, фото, скриншот, голосовое) или опишите операцию текстом: сумма, кому или от кого, за что.";

        public const string CodeInvalid = "Код не подходит или уже использован. Получите новый: OneBase → AI-финансист → «Привязать Telegram».";
        public const string CodeExpired = "Код истёк (действует 15 минут). Получите новый: OneBase → AI-финансист → «Привязать Telegram».";
        public const string LinkedToOther = "Этот Telegram уже привязан к другому сотруднику OneBase. Сначала его отвяжут в OneBase → AI-финансист.";
        public const string NoAccess = "У вашей учётной записи OneBase нет доступа к AI-финансисту — обратитесь к администратору.";
        public const string NoEntities = "У вас нет доступа ни к одному юрлицу — документ не сохранён. Попросите администратора открыть доступ.";
        public const string NoEntityAccess = "Документ не принят: у вас нет доступа к юрлицу этой группы.";
        public const string NotInGroupList = "Документ не принят: в этой группе документы присылают только сотрудники из списка группы.";
        public const string GroupNotLinked = "Документ не принят: ваш Telegram не привязан к OneBase. Напишите мне в личку — подскажу, как привязать.";

        public const string CodeInGroup = "Код привязки нельзя отправлять в группу — его видят все. Этот код погашен: получите новый и отправьте мне в личку.";

        public const string GroupPending =
            "Здравствуйте! Я AI-финансист OneBase: принимаю финансовые документы. Чтобы я начал работать в этой группе, администратор OneBase "
            + "должен подключить её к юрлицу: OneBase → AI-финансист → Группы.";

        public const string GroupHelp =
            "Присылайте сюда документы: PDF, Word, Excel, фото, скриншоты, голосовые. Принимаю от сотрудников, чей Telegram привязан к OneBase "
            + "и у кого есть доступ к юрлицу группы.";

        public const string DuplicateHidden = "Этот файл уже загружен ранее — повторно не сохраняю.";
        public const string ButtonNotYours = "Нет доступа.";
        public const string AlreadyChosen = "Юрлицо уже выбрано.";

        public static string Linked(string name, IReadOnlyList<string> entities) =>
            $"Готово, {name}: Telegram привязан к OneBase.\n"
            + (entities.Count > 0
                ? $"Юрлица: {string.Join(", ", entities)}.\nПрисылайте документы сюда или в рабочие группы."
                : "Доступа к юрлицам пока нет — попросите администратора открыть его, без этого документы не сохраняются.");

        public static string TooLarge(int mb) => $"Файл больше {mb} МБ — не принят. Сожмите его или пришлите по частям.";

        public static string KindNotAllowed(FinanceAgentFileKind kind, IReadOnlySet<FinanceAgentFileKind> allowed) =>
            $"Здесь не принимаются: {FinanceAgentFiles.Label(kind)}. Можно: {string.Join(", ", allowed.OrderBy(k => k).Select(FinanceAgentFiles.Label))}.";

        public static string Duplicate(long number, DateTimeOffset at, string? sender) =>
            $"Этот файл уже загружен: документ №{number} от {at.ToOffset(TimeSpan.FromHours(5)):dd.MM.yyyy HH:mm}"
            + (sender is null ? "" : $", прислал(а) {sender}") + ". Повторно не сохраняю.";

        public static string Received(long number, string fileName, long size, string entity) =>
            $"Документ №{number} принят и сохранён: {fileName} ({Size(size)}).\nЮрлицо: {entity}.";

        public static string ChooseEntity(long number, string fileName) => $"Документ №{number} сохранён: {fileName}.\nК какому юрлицу он относится?";

        public static string Status(FinanceAgentDocumentStatus status) => status switch
        {
            FinanceAgentDocumentStatus.Received => "принят",
            FinanceAgentDocumentStatus.NeedsLegalEntity => "ждёт выбора юрлица",
            FinanceAgentDocumentStatus.Processing => "разбирается",
            FinanceAgentDocumentStatus.Processed => "разобран",
            FinanceAgentDocumentStatus.Failed => "ошибка разбора",
            _ => status.ToString(),
        };

        private static string Size(long bytes) => bytes switch
        {
            < 1024 => $"{bytes} Б",
            < 1024 * 1024 => $"{bytes / 1024.0:0.#} КБ",
            _ => $"{bytes / 1024.0 / 1024.0:0.#} МБ",
        };
    }
}

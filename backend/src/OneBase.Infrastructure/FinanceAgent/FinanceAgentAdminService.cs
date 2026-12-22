using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Telegram;
using OneBase.Domain.Audit;
using OneBase.Domain.FinanceAgent;
using OneBase.Domain.Telegram;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>
/// «AI-финансист» в OneBase: бот (токен, режим приёма), группы Telegram и их юрлица, юрлица и доступ сотрудников, привязки Telegram,
/// документы и журнал обновлений. Управление — finagent.manage; документы — по доступу к юрлицу (и свои); привязка — каждому с finagent.use.
/// </summary>
public sealed class FinanceAgentAdminService(
    IAppDbContext db,
    FinanceAgentBotStore bots,
    ITelegramBotApi api,
    IFileStorage storage,
    IAuditLogger audit,
    TimeProvider clock)
{
    // ---------- Бот ----------

    public async Task<FinAgentOverview> OverviewAsync(CancellationToken ct)
    {
        var bot = await bots.GetAsync(ct);
        // Начало суток по Ташкенту (UTC+5); в базу — в UTC: Npgsql пишет timestamptz только со смещением 0.
        var today = new DateTimeOffset(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(5)).Date, TimeSpan.FromHours(5)).ToUniversalTime();
        var groups = await db.FinanceAgentGroups.AsNoTracking().GroupBy(g => g.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new FinAgentOverview(
            View(bot),
            groups.Where(g => g.Key == FinanceAgentGroupStatus.Pending).Sum(g => g.Count),
            groups.Where(g => g.Key == FinanceAgentGroupStatus.Active).Sum(g => g.Count),
            await db.FinanceAgentUsers.CountAsync(ct),
            await db.FinanceLegalEntities.CountAsync(e => e.Active, ct),
            await db.FinanceAgentDocuments.CountAsync(d => d.DeletedAt == null && d.CreatedAt >= today, ct),
            await db.FinanceAgentDocuments.CountAsync(d => d.DeletedAt == null, ct),
            await db.FinanceAgentDocuments.CountAsync(d => d.DeletedAt == null && d.Status == FinanceAgentDocumentStatus.NeedsLegalEntity, ct),
            await db.FinanceAgentUpdates.CountAsync(u => u.Status == FinanceAgentUpdateStatus.Failed, ct));
    }

    private FinAgentBotView View(FinanceAgentBot? bot) => bot is null
        ? new FinAgentBotView(false, null, null, null, null, "off", null, false, FinanceAgentFiles.MaxFileMbLimit, Kinds(null), null, null, null)
        : new FinAgentBotView(bots.Token(bot) is not null, bot.TokenHint, bot.BotId, bot.Username, bot.Name, bot.Mode.ToString().ToLowerInvariant(), bot.WebhookUrl,
            bot.CanReadAllGroupMessages, bot.MaxFileMb, Kinds(bot.AllowedKinds), bot.LastUpdateAt, bot.LastError, bot.LastErrorAt);

    private static List<string> Kinds(string? value) => FinanceAgentFiles.ParseKinds(value).OrderBy(k => k).Select(k => k.ToString().ToLowerInvariant()).ToList();

    /// <summary>Новый токен: проверяется у Telegram (getMe), сохраняется зашифрованным. Работающий режим переподключается с новым токеном.</summary>
    public async Task<FinAgentBotView> SetTokenAsync(Guid userId, FinAgentTokenInput input, CancellationToken ct)
    {
        var token = input.Token?.Trim() ?? "";
        if (!FinanceAgentBotStore.LooksLikeToken(token))
        {
            throw new FieldValidationException("Это не токен бота: он выглядит как «123456789:AA…» — возьмите его у @BotFather.");
        }

        TgBotInfo me;
        try
        {
            me = await api.GetMeAsync(token, ct);
        }
        catch (TelegramBotApiException e) when (e.Code is 401 or 404)
        {
            throw new FieldValidationException("Telegram не принял токен — проверьте его в @BotFather.");
        }
        catch (Exception e) when (e is TelegramBotApiException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new FieldValidationException("Нет связи с Telegram — попробуйте ещё раз.");
        }

        if (!me.IsBot)
        {
            throw new FieldValidationException("Это не токен бота.");
        }

        var bot = await bots.GetOrCreateAsync(ct);
        var oldToken = bots.Token(bot);
        if (oldToken is not null && bot.Mode != FinanceAgentBotMode.Off && bot.BotId != me.Id)
        {
            // Другой бот: старый перестаёт получать обновления.
            await TryAsync(() => api.DeleteWebhookAsync(oldToken, ct));
        }

        if (bot.BotId != me.Id)
        {
            bot.PollingOffset = null;
        }

        bot.TokenProtected = bots.Protect(token);
        bot.TokenHint = FinanceAgentBotStore.Hint(token);
        bot.BotId = me.Id;
        bot.Username = me.Username;
        bot.Name = me.FirstName;
        bot.CanReadAllGroupMessages = me.CanReadAllGroupMessages;
        bot.LastError = null;
        bot.LastErrorAt = null;
        bot.UpdatedById = userId;
        bot.UpdatedAt = clock.GetUtcNow();
        if (bot.Mode == FinanceAgentBotMode.Webhook && bot.WebhookUrl is { } url)
        {
            await ConnectWebhookAsync(bot, token, url, ct);
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.bot.token_set", nameof(FinanceAgentBot), bot.Id.ToString(),
            new { botId = me.Id, username = me.Username }, ct);
        return View(bot);
    }

    /// <summary>Режим приёма: webhook (адрес сайта OneBase по https), опрос (getUpdates) или выключен.</summary>
    public async Task<FinAgentBotView> SetModeAsync(Guid userId, FinAgentModeInput input, CancellationToken ct)
    {
        if (!Enum.TryParse<FinanceAgentBotMode>(input.Mode?.Trim(), true, out var mode) || !Enum.IsDefined(mode))
        {
            throw new FieldValidationException("Режим: off, webhook или polling.");
        }

        var bot = await bots.GetAsync(ct);
        var token = bot is null ? null : bots.Token(bot);
        if (mode != FinanceAgentBotMode.Off && (bot is null || token is null))
        {
            throw new FieldValidationException("Сначала укажите токен бота.");
        }

        if (bot is null)
        {
            return View(null);
        }

        switch (mode)
        {
            case FinanceAgentBotMode.Webhook:
                var url = WebhookUrl(input.BaseUrl);
                await ConnectWebhookAsync(bot, token!, url, ct);
                break;
            default:
                if (token is not null)
                {
                    await TryAsync(() => api.DeleteWebhookAsync(token, ct));
                }

                bot.WebhookUrl = null;
                bot.WebhookSecretHash = null;
                break;
        }

        bot.Mode = mode;
        bot.LastError = null;
        bot.LastErrorAt = null;
        bot.UpdatedById = userId;
        bot.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.bot.mode_set", nameof(FinanceAgentBot), bot.Id.ToString(),
            new { mode = mode.ToString(), bot.WebhookUrl }, ct);
        return View(bot);
    }

    private async Task ConnectWebhookAsync(FinanceAgentBot bot, string token, string url, CancellationToken ct)
    {
        // Хеш секрета сохраняет вызывающий после ответа Telegram; обновления, пришедшие раньше, получат 404 — Telegram их повторит.
        var secret = FinanceAgentBotStore.NewWebhookSecret();
        bot.WebhookSecretHash = FinanceAgentBotStore.HashSecret(secret);
        bot.WebhookUrl = url;
        bot.Mode = FinanceAgentBotMode.Webhook;
        try
        {
            await api.SetWebhookAsync(token, url, secret, ct);
        }
        catch (TelegramBotApiException e)
        {
            throw new FieldValidationException($"Telegram не подключил webhook: {e.Description}. Адрес должен открываться из интернета по https.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new FieldValidationException("Нет связи с Telegram — попробуйте ещё раз.");
        }
    }

    /// <summary>Адрес webhook из адреса сайта: только https и без пути, логина и параметров.</summary>
    public static string WebhookUrl(string? baseUrl)
    {
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Host is "localhost" or "127.0.0.1")
        {
            throw new FieldValidationException("Для webhook нужен адрес сайта OneBase по https, доступный из интернета. Без него — режим «опрос».");
        }

        return $"https://{uri.Authority}{FinanceAgentBotStore.WebhookPath}";
    }

    /// <summary>Убрать бота: webhook отключается, токен стирается, документы и группы остаются.</summary>
    public async Task RemoveTokenAsync(Guid userId, CancellationToken ct)
    {
        var bot = await bots.GetAsync(ct);
        if (bot is null)
        {
            return;
        }

        if (bots.Token(bot) is { } token)
        {
            await TryAsync(() => api.DeleteWebhookAsync(token, ct));
        }

        bot.TokenProtected = null;
        bot.TokenHint = null;
        bot.Mode = FinanceAgentBotMode.Off;
        bot.WebhookUrl = null;
        bot.WebhookSecretHash = null;
        bot.UpdatedById = userId;
        bot.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.bot.token_removed", nameof(FinanceAgentBot), bot.Id.ToString(), null, ct);
    }

    public async Task<FinAgentBotView> SetLimitsAsync(Guid userId, FinAgentLimitsInput input, CancellationToken ct)
    {
        if (input.MaxFileMb is < 1 or > FinanceAgentFiles.MaxFileMbLimit)
        {
            throw new FieldValidationException($"Размер файла — от 1 до {FinanceAgentFiles.MaxFileMbLimit} МБ (больше Telegram ботам не отдаёт).");
        }

        var kinds = ParseKindList(input.Kinds);
        var bot = await bots.GetOrCreateAsync(ct);
        bot.MaxFileMb = input.MaxFileMb;
        bot.AllowedKinds = FinanceAgentFiles.FormatKinds(kinds);
        bot.UpdatedById = userId;
        bot.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.bot.limits_set", nameof(FinanceAgentBot), bot.Id.ToString(),
            new { bot.MaxFileMb, bot.AllowedKinds }, ct);
        return View(bot);
    }

    private static List<FinanceAgentFileKind>? ParseKindList(IReadOnlyList<string>? kinds)
    {
        if (kinds is null)
        {
            return null;
        }

        var list = new List<FinanceAgentFileKind>();
        foreach (var k in kinds)
        {
            if (!Enum.TryParse<FinanceAgentFileKind>(k, true, out var kind) || !Enum.IsDefined(kind))
            {
                throw new FieldValidationException($"Неизвестный вид файлов: «{k}».");
            }

            list.Add(kind);
        }

        if (list.Count == 0)
        {
            throw new FieldValidationException("Отметьте хотя бы один вид файлов.");
        }

        return list;
    }

    // ---------- Юрлица ----------

    public async Task<List<FinLegalEntityView>> LegalEntitiesAsync(CancellationToken ct)
    {
        var rows = await db.FinanceLegalEntities.AsNoTracking().OrderBy(e => e.SortOrder).ThenBy(e => e.Name)
            .Select(e => new
            {
                e.Id, e.Name, e.Inn, e.OneCOrganizationId, e.Active, e.SortOrder,
                Groups = db.FinanceAgentGroups.Count(g => g.LegalEntityId == e.Id && g.Status != FinanceAgentGroupStatus.Left),
                Documents = db.FinanceAgentDocuments.Count(d => d.LegalEntityId == e.Id && d.DeletedAt == null),
            })
            .ToListAsync(ct);
        var access = await db.FinanceLegalEntityAccess.AsNoTracking()
            .OrderBy(a => a.User!.FullName)
            .Select(a => new { a.LegalEntityId, a.UserId, a.User!.FullName, a.Level })
            .ToListAsync(ct);
        return rows.Select(e => new FinLegalEntityView(e.Id, e.Name, e.Inn, e.OneCOrganizationId, e.Active, e.SortOrder, e.Groups, e.Documents,
                access.Where(a => a.LegalEntityId == e.Id).Select(a => new FinLegalEntityAccessView(a.UserId, a.FullName, FinanceAgentAccess.LevelCode(a.Level))).ToList()))
            .ToList();
    }

    public async Task<Guid> SaveLegalEntityAsync(Guid userId, Guid? id, FinLegalEntityInput input, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is 0 or > 200)
        {
            throw new FieldValidationException("Название юрлица — от 1 до 200 символов.");
        }

        var inn = string.IsNullOrWhiteSpace(input.Inn) ? null : input.Inn.Trim();
        if (inn is not null && (inn.Length is < 9 or > 20 || !inn.All(char.IsAsciiDigit)))
        {
            throw new FieldValidationException("ИНН — только цифры (9–20).");
        }

        if (await db.FinanceLegalEntities.AnyAsync(e => e.Id != id && (e.Name.ToLower() == name.ToLower() || (inn != null && e.Inn == inn)), ct))
        {
            throw new FieldValidationException("Юрлицо с таким названием или ИНН уже есть.");
        }

        FinanceLegalEntity entity;
        if (id is { } existing)
        {
            entity = await db.FinanceLegalEntities.FirstOrDefaultAsync(e => e.Id == existing, ct) ?? throw new FieldNotFoundException("Юрлицо не найдено.");
        }
        else
        {
            entity = new FinanceLegalEntity { Name = name };
            db.FinanceLegalEntities.Add(entity);
        }

        if (!input.Active && entity.Active
                          && await db.FinanceAgentGroups.AnyAsync(g => g.LegalEntityId == entity.Id && g.Status == FinanceAgentGroupStatus.Active, ct))
        {
            throw new FieldValidationException("К юрлицу подключены рабочие группы — сначала выключите их или переключите на другое юрлицо.");
        }

        entity.Name = name;
        entity.Inn = inn;
        entity.OneCOrganizationId = string.IsNullOrWhiteSpace(input.OneCOrganizationId) ? null : input.OneCOrganizationId.Trim();
        entity.Active = input.Active;
        entity.SortOrder = input.SortOrder;
        entity.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), id is null ? "finagent.legal_entity.created" : "finagent.legal_entity.updated",
            nameof(FinanceLegalEntity), entity.Id.ToString(), new { entity.Name, entity.Inn, entity.Active }, ct);
        return entity.Id;
    }

    /// <summary>Доступ сотрудника к юрлицу: уровень или убрать. Права «подтверждать» без finagent.approve не действуют (их видно в списке).</summary>
    public async Task SetAccessAsync(Guid userId, Guid legalEntityId, FinLegalEntityAccessInput input, CancellationToken ct)
    {
        if (!await db.FinanceLegalEntities.AnyAsync(e => e.Id == legalEntityId, ct))
        {
            throw new FieldNotFoundException("Юрлицо не найдено.");
        }

        if (!await db.Users.AnyAsync(u => u.Id == input.UserId, ct))
        {
            throw new FieldNotFoundException("Сотрудник не найден.");
        }

        var level = string.IsNullOrWhiteSpace(input.Level) ? (FinanceLegalEntityAccessLevel?)null : FinanceAgentAccess.ParseLevel(input.Level)
                                                                      ?? throw new FieldValidationException("Уровень: view, submit или approve.");
        var row = await db.FinanceLegalEntityAccess.FirstOrDefaultAsync(a => a.LegalEntityId == legalEntityId && a.UserId == input.UserId, ct);
        if (level is null)
        {
            if (row is not null)
            {
                db.FinanceLegalEntityAccess.Remove(row);
            }
        }
        else if (row is null)
        {
            db.FinanceLegalEntityAccess.Add(new FinanceLegalEntityAccess { LegalEntityId = legalEntityId, UserId = input.UserId, Level = level.Value });
        }
        else
        {
            row.Level = level.Value;
            row.UpdatedAt = clock.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.access.set", nameof(FinanceLegalEntityAccess), legalEntityId.ToString(),
            new { user = input.UserId, level = level?.ToString() }, ct);
    }

    // ---------- Группы ----------

    public async Task<List<FinAgentGroupView>> GroupsAsync(CancellationToken ct)
    {
        var groups = await db.FinanceAgentGroups.AsNoTracking()
            .OrderBy(g => g.Status == FinanceAgentGroupStatus.Pending ? 0 : g.Status == FinanceAgentGroupStatus.Active ? 1 : 2).ThenBy(g => g.Title)
            .Select(g => new
            {
                g.Id, g.ChatId, g.Title, g.ChatType, g.Status, g.LegalEntityId, Entity = g.LegalEntity!.Name, g.BotIsAdmin, g.AutoAnalyze, g.RequireApproval,
                g.OnlyListedUsers, g.AllowedKinds, g.CreatedAt, g.LastMessageAt,
                Documents = db.FinanceAgentDocuments.Count(d => d.GroupId == g.Id && d.DeletedAt == null),
                Users = g.Users.OrderBy(u => u.User!.FullName).Select(u => new FinAgentGroupUserView(u.UserId, u.User!.FullName, u.CanSubmit, u.CanApprove)).ToList(),
            })
            .ToListAsync(ct);
        return groups.Select(g => new FinAgentGroupView(g.Id, g.ChatId, g.Title, g.ChatType, g.Status.ToString().ToLowerInvariant(), g.LegalEntityId, g.Entity,
            g.BotIsAdmin, g.AutoAnalyze, g.RequireApproval, g.OnlyListedUsers, Kinds(g.AllowedKinds), g.CreatedAt, g.LastMessageAt, g.Documents, g.Users)).ToList();
    }

    /// <summary>
    /// Настройки группы. Включить — только с активным юрлицом; группа, из которой бота удалили, включается только после того, как его вернут.
    /// Смена юрлица не переносит уже принятые документы: они остаются в своём юрлице.
    /// </summary>
    public async Task SaveGroupAsync(Guid userId, Guid id, FinAgentGroupInput input, CancellationToken ct)
    {
        var group = await db.FinanceAgentGroups.Include(g => g.Users).FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw new FieldNotFoundException("Группа не найдена.");
        if (!Enum.TryParse<FinanceAgentGroupStatus>(input.Status?.Trim(), true, out var status) || !Enum.IsDefined(status) || status == FinanceAgentGroupStatus.Left)
        {
            throw new FieldValidationException("Статус группы: active или disabled.");
        }

        if (group.Status == FinanceAgentGroupStatus.Left && status != FinanceAgentGroupStatus.Disabled)
        {
            throw new FieldValidationException("Бота удалили из этой группы — сначала добавьте его обратно.");
        }

        if (status == FinanceAgentGroupStatus.Pending && group.Status != FinanceAgentGroupStatus.Pending)
        {
            throw new FieldValidationException("Статус группы: active или disabled.");
        }

        if (input.LegalEntityId is { } entityId && !await db.FinanceLegalEntities.AnyAsync(e => e.Id == entityId && e.Active, ct))
        {
            throw new FieldValidationException("Юрлицо не найдено или выключено.");
        }

        if (status == FinanceAgentGroupStatus.Active && input.LegalEntityId is null)
        {
            throw new FieldValidationException("Чтобы включить группу, выберите юрлицо: документы группы записываются только в него.");
        }

        var users = input.Users ?? [];
        if (users.Select(u => u.UserId).Distinct().Count() != users.Count)
        {
            throw new FieldValidationException("Сотрудник указан в списке дважды.");
        }

        var ids = users.Select(u => u.UserId).ToList();
        if (await db.Users.CountAsync(u => ids.Contains(u.Id), ct) != ids.Count)
        {
            throw new FieldNotFoundException("Сотрудник не найден.");
        }

        var kinds = ParseKindList(input.Kinds);
        var wasActive = group.Status == FinanceAgentGroupStatus.Active;
        var oldEntity = group.LegalEntityId;
        group.Status = status;
        group.LegalEntityId = input.LegalEntityId;
        group.AutoAnalyze = input.AutoAnalyze;
        group.RequireApproval = input.RequireApproval;
        group.OnlyListedUsers = input.OnlyListedUsers;
        group.AllowedKinds = FinanceAgentFiles.FormatKinds(kinds);
        group.UpdatedById = userId;
        group.UpdatedAt = clock.GetUtcNow();
        db.FinanceAgentGroupUsers.RemoveRange(group.Users.Where(u => !ids.Contains(u.UserId)));
        foreach (var input1 in users)
        {
            var row = group.Users.FirstOrDefault(u => u.UserId == input1.UserId);
            if (row is null)
            {
                // Явно через набор: у новой строки Id задан сразу (Version 7), и найденная через навигацию она ушла бы в UPDATE.
                db.FinanceAgentGroupUsers.Add(new FinanceAgentGroupUser { GroupId = group.Id, UserId = input1.UserId, CanSubmit = input1.CanSubmit, CanApprove = input1.CanApprove });
            }
            else
            {
                row.CanSubmit = input1.CanSubmit;
                row.CanApprove = input1.CanApprove;
            }
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.group.updated", nameof(FinanceAgentGroup), group.Id.ToString(),
            new { status = status.ToString(), legalEntityId = group.LegalEntityId, oldLegalEntityId = oldEntity, users = ids.Count }, ct);

        // Группу включили или сменили юрлицо — бот говорит в группе, куда теперь идут документы.
        if (status == FinanceAgentGroupStatus.Active && (!wasActive || oldEntity != group.LegalEntityId) && await bots.ReadyAsync(ct) is { } bot)
        {
            var entity = await db.FinanceLegalEntities.AsNoTracking().Where(e => e.Id == group.LegalEntityId).Select(e => e.Name).FirstAsync(ct);
            await TryAsync(() => api.SendMessageAsync(bot.Token, group.ChatId,
                $"Группа подключена к AI-финансисту. Юрлицо: {entity}.\n{FinanceAgentProcessor.Texts.GroupHelp}", null, null, ct));
        }
    }

    // ---------- Привязки Telegram ----------

    public async Task<List<FinAgentLinkedUserView>> LinkedUsersAsync(CancellationToken ct) =>
        await db.FinanceAgentUsers.AsNoTracking().OrderBy(u => u.User!.FullName)
            .Select(u => new FinAgentLinkedUserView(u.Id, u.TelegramUserId, u.Username, u.Name, u.UserId, u.User!.FullName, u.User.IsActive, u.LinkedAt))
            .ToListAsync(ct);

    /// <summary>Отвязать Telegram: своё — любой; чужое — только управляющий.</summary>
    public async Task UnlinkAsync(Guid userId, bool canManage, Guid linkId, CancellationToken ct)
    {
        var link = await db.FinanceAgentUsers.FirstOrDefaultAsync(u => u.Id == linkId && (canManage || u.UserId == userId), ct)
                   ?? throw new FieldNotFoundException("Привязка не найдена.");
        db.FinanceAgentUsers.Remove(link);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.link.removed", nameof(FinanceAgentUser), link.Id.ToString(),
            new { link.TelegramUserId, user = link.UserId }, ct);
    }

    public async Task<FinAgentMeView> MeAsync(Guid userId, CancellationToken ct)
    {
        var actor = await db.FinanceAgentActorAsync(userId, ct) ?? throw new FieldForbiddenException("Нет доступа.");
        var bot = await bots.GetAsync(ct);
        var links = await db.FinanceAgentUsers.AsNoTracking().Where(u => u.UserId == userId).OrderBy(u => u.LinkedAt)
            .Select(u => new FinAgentMyLink(u.Id, u.TelegramUserId, u.Username, u.Name, u.LinkedAt)).ToListAsync(ct);
        var ids = actor.Entities.Keys.ToList();
        var entities = await db.FinanceLegalEntities.AsNoTracking().Where(e => ids.Contains(e.Id)).OrderBy(e => e.SortOrder).ThenBy(e => e.Name)
            .Select(e => new { e.Id, e.Name }).ToListAsync(ct);
        return new FinAgentMeView(bot?.Username, bot is { Mode: not FinanceAgentBotMode.Off } && bots.Token(bot) is not null, actor.CanManage, actor.CanApprove, links,
            entities.Select(e => new FinAgentMyEntity(e.Id, e.Name, FinanceAgentAccess.LevelCode(actor.Entities[e.Id]))).ToList());
    }

    /// <summary>
    /// Код привязки (общий с разделом Telegram: та же таблица и те же правила — 15 минут, не больше 10 в час, прежние коды гаснут). Ссылка
    /// t.me/бот?start=КОД открывает личку с ботом и сразу отправляет код.
    /// </summary>
    public async Task<FinAgentLinkCodeView> CreateLinkCodeAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (await db.TelegramLinkCodes.CountAsync(c => c.UserId == userId && c.CreatedAt > now.AddHours(-1), ct) >= 10)
        {
            throw new FieldValidationException("Слишком много кодов за час — попробуйте позже.");
        }

        await db.TelegramLinkCodes.Where(c => c.UserId == userId && c.UsedAt == null && c.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ExpiresAt, now), ct);
        var code = TelegramRules.NewLinkCode();
        var row = new TelegramLinkCode { UserId = userId, CodeHash = TelegramRules.HashLinkCode(code), ExpiresAt = now + TelegramRules.LinkCodeLifetime, CreatedAt = now };
        db.TelegramLinkCodes.Add(row);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.link.code_created", nameof(TelegramLinkCode), row.Id.ToString(), null, ct);
        var bot = await bots.GetAsync(ct);
        return new FinAgentLinkCodeView(code, row.ExpiresAt, bot?.Username is { Length: > 0 } name ? $"https://t.me/{name}?start={code}" : null);
    }

    // ---------- Документы ----------

    public async Task<FinAgentDocumentPage> DocumentsAsync(Guid userId, Guid? legalEntityId, string? status, string? search, int skip, int take, CancellationToken ct)
    {
        var actor = await db.FinanceAgentActorAsync(userId, ct) ?? throw new FieldForbiddenException("Нет доступа.");
        var query = Visible(actor);
        if (legalEntityId is { } entity)
        {
            query = query.Where(d => d.LegalEntityId == entity);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<FinanceAgentDocumentStatus>(status.Replace("_", ""), true, out var s) || !Enum.IsDefined(s))
            {
                throw new FieldValidationException("Неизвестный статус.");
            }

            query = query.Where(d => d.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            if (long.TryParse(text.TrimStart('№', '#'), out var number))
            {
                query = query.Where(d => d.Number == number);
            }
            else
            {
                var like = $"%{text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
                query = query.Where(d => EF.Functions.ILike(d.FileName, like) || (d.Caption != null && EF.Functions.ILike(d.Caption, like)));
            }
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(d => d.Number).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 200))
            .Select(d => new
            {
                d.Id, d.Number, d.FileName, d.Kind, d.ContentType, d.SizeBytes, d.Status, d.StatusText, d.LegalEntityId, Entity = d.LegalEntity!.Name,
                Group = d.Group!.Title, d.GroupId, Sender = d.Sender!.FullName,
                Duplicate = db.FinanceAgentDocuments.Where(o => o.Id == d.DuplicateOfId).Select(o => (long?)o.Number).FirstOrDefault(), d.Caption, d.CreatedAt,
            })
            .ToListAsync(ct);
        return new FinAgentDocumentPage(rows.Select(d => new FinAgentDocumentView(d.Id, d.Number, d.FileName, d.Kind.ToString().ToLowerInvariant(), d.ContentType,
            d.SizeBytes, Code(d.Status), d.StatusText, d.LegalEntityId, d.Entity, d.Group, d.GroupId is null, d.Sender, d.Duplicate, d.Caption, d.CreatedAt)).ToList(), total);
    }

    /// <summary>Документы, которые видит сотрудник: управляющий — все; остальные — свои и юрлиц с доступом.</summary>
    private IQueryable<FinanceAgentDocument> Visible(FinanceAgentActor actor)
    {
        var query = db.FinanceAgentDocuments.AsNoTracking().Where(d => d.DeletedAt == null);
        if (actor.CanManage)
        {
            return query;
        }

        var entities = actor.CanUse ? actor.Entities.Keys.ToList() : [];
        return query.Where(d => d.SenderId == actor.UserId || (d.LegalEntityId != null && entities.Contains(d.LegalEntityId.Value)));
    }

    /// <summary>Оригинал документа (только через API, с проверкой доступа); скачивание — в журнал аудита.</summary>
    public async Task<(string FileName, string ContentType, Stream Content)> DownloadAsync(Guid userId, Guid documentId, CancellationToken ct)
    {
        var actor = await db.FinanceAgentActorAsync(userId, ct) ?? throw new FieldForbiddenException("Нет доступа.");
        var doc = await Visible(actor).FirstOrDefaultAsync(d => d.Id == documentId, ct) ?? throw new FieldNotFoundException("Документ не найден.");
        if (doc.StorageKey is null)
        {
            throw new FieldNotFoundException("Файла документа нет.");
        }

        var buffer = new MemoryStream();
        await storage.DownloadAsync(doc.StorageKey, buffer, ct);
        buffer.Position = 0;
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.document.downloaded", nameof(FinanceAgentDocument), doc.Id.ToString(),
            new { doc.Number }, ct);
        return (doc.FileName, doc.ContentType, buffer);
    }

    // ---------- Журнал обновлений ----------

    public async Task<List<FinAgentUpdateView>> UpdatesAsync(string? status, int take, CancellationToken ct)
    {
        var query = db.FinanceAgentUpdates.AsNoTracking();
        if (Enum.TryParse<FinanceAgentUpdateStatus>(status, true, out var s))
        {
            query = query.Where(u => u.Status == s);
        }

        var rows = await query.OrderByDescending(u => u.UpdateId).Take(Math.Clamp(take, 1, 500))
            .Select(u => new { u.UpdateId, u.Kind, u.ChatId, u.Status, u.Attempts, u.Error, u.CreatedAt, u.ProcessedAt })
            .ToListAsync(ct);
        return rows.Select(u => new FinAgentUpdateView(u.UpdateId, u.Kind, u.ChatId, u.Status.ToString().ToLowerInvariant(), u.Attempts, u.Error, u.CreatedAt, u.ProcessedAt))
            .ToList();
    }

    /// <summary>Повторить обработку обновлений с ошибкой (например, после сбоя хранилища).</summary>
    public async Task<int> RetryFailedAsync(Guid userId, CancellationToken ct)
    {
        var count = await db.FinanceAgentUpdates.Where(u => u.Status == FinanceAgentUpdateStatus.Failed)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, FinanceAgentUpdateStatus.Received).SetProperty(x => x.Attempts, 0), ct);
        await audit.LogAsync(ActorType.User, userId.ToString(), "finagent.updates.retry", nameof(FinanceAgentUpdate), null, new { count }, ct);
        return count;
    }

    public async Task<List<FinAgentUserOption>> UserOptionsAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.FullName)
            .Select(u => new FinAgentUserOption(u.Id, u.FullName, u.Position)).ToListAsync(ct);

    /// <summary>Статус документа для API: received, needs_legal_entity, processing, processed, failed.</summary>
    public static string Code(FinanceAgentDocumentStatus status) => status switch
    {
        FinanceAgentDocumentStatus.NeedsLegalEntity => "needs_legal_entity",
        _ => status.ToString().ToLowerInvariant(),
    };

    private static async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is TelegramBotApiException or HttpRequestException or TaskCanceledException)
        {
            // Не критично: настройка в OneBase уже сохранена.
        }
    }
}

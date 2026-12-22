namespace OneBase.Application.FinanceAgent;

// Ответы и запросы API «AI-финансиста». Токен бота и секрет webhook в ответы не попадают никогда — только последние символы токена.

public sealed record FinAgentBotView(
    bool Configured,
    string? TokenHint,
    long? BotId,
    string? Username,
    string? Name,
    string Mode,
    string? WebhookUrl,
    bool CanReadAllGroupMessages,
    int MaxFileMb,
    IReadOnlyList<string> AllowedKinds,
    DateTimeOffset? LastUpdateAt,
    string? LastError,
    DateTimeOffset? LastErrorAt);

public sealed record FinAgentOverview(
    FinAgentBotView Bot,
    int GroupsPending,
    int GroupsActive,
    int LinkedUsers,
    int LegalEntities,
    int DocumentsToday,
    int DocumentsTotal,
    int DocumentsWaiting,
    int UpdatesFailed);

public sealed record FinAgentTokenInput(string Token);

/// <summary>Режим: off, webhook, polling. Для webhook — адрес сайта OneBase (https), к нему добавляется путь webhook.</summary>
public sealed record FinAgentModeInput(string Mode, string? BaseUrl);

public sealed record FinAgentLimitsInput(int MaxFileMb, IReadOnlyList<string>? Kinds);

public sealed record FinAgentGroupUserView(Guid UserId, string Name, bool CanSubmit, bool CanApprove);

public sealed record FinAgentGroupView(
    Guid Id,
    long ChatId,
    string Title,
    string? ChatType,
    string Status,
    Guid? LegalEntityId,
    string? LegalEntityName,
    bool BotIsAdmin,
    bool AutoAnalyze,
    bool RequireApproval,
    bool OnlyListedUsers,
    IReadOnlyList<string> AllowedKinds,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastMessageAt,
    int Documents,
    IReadOnlyList<FinAgentGroupUserView> Users);

public sealed record FinAgentGroupUserInput(Guid UserId, bool CanSubmit = true, bool CanApprove = false);

/// <summary>Статус: active, disabled (pending — только как было). Включить группу можно только с юрлицом.</summary>
public sealed record FinAgentGroupInput(
    string Status,
    Guid? LegalEntityId,
    bool AutoAnalyze = true,
    bool RequireApproval = true,
    bool OnlyListedUsers = false,
    IReadOnlyList<string>? Kinds = null,
    IReadOnlyList<FinAgentGroupUserInput>? Users = null);

public sealed record FinLegalEntityAccessView(Guid UserId, string Name, string Level);

public sealed record FinLegalEntityView(
    Guid Id,
    string Name,
    string? Inn,
    string? OneCOrganizationId,
    bool Active,
    int SortOrder,
    int Groups,
    int Documents,
    IReadOnlyList<FinLegalEntityAccessView> Access);

public sealed record FinLegalEntityInput(string Name, string? Inn = null, string? OneCOrganizationId = null, bool Active = true, int SortOrder = 0);

/// <summary>Уровень: view, submit, approve; пусто — убрать доступ.</summary>
public sealed record FinLegalEntityAccessInput(Guid UserId, string? Level);

public sealed record FinAgentLinkedUserView(Guid Id, long TelegramUserId, string? Username, string? TelegramName, Guid UserId, string EmployeeName, bool UserActive, DateTimeOffset LinkedAt);

public sealed record FinAgentDocumentView(
    Guid Id,
    long Number,
    string FileName,
    string Kind,
    string ContentType,
    long SizeBytes,
    string Status,
    string? StatusText,
    Guid? LegalEntityId,
    string? LegalEntityName,
    string? GroupTitle,
    bool FromPrivateChat,
    string? SenderName,
    long? DuplicateOfNumber,
    string? Caption,
    DateTimeOffset CreatedAt);

public sealed record FinAgentDocumentPage(IReadOnlyList<FinAgentDocumentView> Items, int Total);

public sealed record FinAgentMyLink(Guid Id, long TelegramUserId, string? Username, string? Name, DateTimeOffset LinkedAt);

public sealed record FinAgentMyEntity(Guid Id, string Name, string Level);

public sealed record FinAgentMeView(string? BotUsername, bool BotReady, bool CanManage, bool CanApprove, IReadOnlyList<FinAgentMyLink> Links, IReadOnlyList<FinAgentMyEntity> LegalEntities);

public sealed record FinAgentLinkCodeView(string Code, DateTimeOffset ExpiresAt, string? DeepLink);

public sealed record FinAgentUpdateView(long UpdateId, string Kind, long? ChatId, string Status, int Attempts, string? Error, DateTimeOffset CreatedAt, DateTimeOffset? ProcessedAt);

public sealed record FinAgentUserOption(Guid Id, string Name, string? Position);

using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.FinanceAgent;

// «AI-финансист»: бот Telegram (Bot API) принимает финансовые документы сотрудников — в личке и в группах, привязанных к юрлицу.
// Схема finagent — бот, сотрудники в Telegram, группы, входящие обновления, документы; схема finance — свои юрлица и доступ к ним.

/// <summary>Как бот получает обновления Telegram.</summary>
public enum FinanceAgentBotMode
{
    /// <summary>Бот не подключён: обновления не принимаются.</summary>
    Off,

    /// <summary>Telegram присылает обновления на адрес сервера (POST с секретом в заголовке).</summary>
    Webhook,

    /// <summary>Сервер сам забирает обновления (getUpdates): для разработки и серверов без внешнего адреса.</summary>
    Polling,
}

/// <summary>Бот «AI-финансиста» — одна строка: токен (зашифрован), режим, хеш секрета webhook, ограничения приёма файлов.</summary>
public class FinanceAgentBot : Entity
{
    /// <summary>Токен @BotFather, зашифрованный Data Protection. В ответах API не отдаётся — только последние символы.</summary>
    public string? TokenProtected { get; set; }

    public string? TokenHint { get; set; }

    public long? BotId { get; set; }
    public string? Username { get; set; }
    public string? Name { get; set; }

    /// <summary>getMe: видит ли бот все сообщения групп (privacy mode выключен в @BotFather).</summary>
    public bool CanReadAllGroupMessages { get; set; }

    public FinanceAgentBotMode Mode { get; set; }

    /// <summary>Адрес webhook, который передан Telegram.</summary>
    public string? WebhookUrl { get; set; }

    /// <summary>SHA-256 секрета webhook (заголовок X-Telegram-Bot-Api-Secret-Token): сам секрет нигде не хранится.</summary>
    public string? WebhookSecretHash { get; set; }

    /// <summary>Следующее обновление для getUpdates (режим Polling).</summary>
    public long? PollingOffset { get; set; }

    /// <summary>Наибольший размер файла, МБ (Bot API отдаёт ботам файлы до 20 МБ).</summary>
    public int MaxFileMb { get; set; } = 20;

    /// <summary>Разрешённые виды файлов через запятую (FinanceAgentFileKind в нижнем регистре); пусто — все поддерживаемые.</summary>
    public string? AllowedKinds { get; set; }

    public DateTimeOffset? LastUpdateAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastErrorAt { get; set; }

    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }
}

/// <summary>Сотрудник в Telegram ↔ пользователь OneBase: привязка одноразовым кодом из OneBase, присланным боту в личку.</summary>
public class FinanceAgentUser : Entity
{
    public long TelegramUserId { get; set; }
    public string? Username { get; set; }
    public string? Name { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Личный чат с ботом (для уведомлений) — тот же id, что у пользователя, если он писал боту сам.</summary>
    public long? PrivateChatId { get; set; }

    public DateTimeOffset LinkedAt { get; set; }
}

public enum FinanceAgentGroupStatus
{
    /// <summary>Бота добавили в группу — ждёт администратора: привязать к юрлицу и включить.</summary>
    Pending,

    Active,
    Disabled,

    /// <summary>Бота удалили из группы.</summary>
    Left,
}

/// <summary>Группа Telegram, где работает бот: привязана к одному юрлицу и записывает только в него.</summary>
public class FinanceAgentGroup : Entity
{
    public long ChatId { get; set; }
    public required string Title { get; set; }
    public string? ChatType { get; set; }

    public FinanceAgentGroupStatus Status { get; set; }

    public Guid? LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    /// <summary>Бот — администратор группы (видит все сообщения, даже при включённом privacy mode).</summary>
    public bool BotIsAdmin { get; set; }

    /// <summary>Разбирать документы сразу, без команды.</summary>
    public bool AutoAnalyze { get; set; } = true;

    /// <summary>Операции из группы — только с подтверждением человека.</summary>
    public bool RequireApproval { get; set; } = true;

    /// <summary>Присылать документы могут только сотрудники из списка группы (иначе — все с доступом к юрлицу).</summary>
    public bool OnlyListedUsers { get; set; }

    /// <summary>Разрешённые виды файлов группы через запятую; пусто — как у бота.</summary>
    public string? AllowedKinds { get; set; }

    public long? AddedByTelegramUserId { get; set; }
    public DateTimeOffset? LastMessageAt { get; set; }

    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }

    public List<FinanceAgentGroupUser> Users { get; set; } = [];
}

/// <summary>Сотрудник в списке группы: может присылать документы и/или подтверждать операции этой группы.</summary>
public class FinanceAgentGroupUser : Entity
{
    public Guid GroupId { get; set; }
    public FinanceAgentGroup? Group { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public bool CanSubmit { get; set; } = true;
    public bool CanApprove { get; set; }
}

public enum FinanceAgentUpdateStatus
{
    Received,
    Processed,
    Ignored,
    Failed,
}

/// <summary>
/// Входящее обновление Telegram: журнал и очередь. Уникальный update_id — повторная доставка (Telegram повторяет, пока не получит 200)
/// не обрабатывается дважды; запись в базе переживает перезапуск сервера.
/// </summary>
public class FinanceAgentUpdate : Entity
{
    public long UpdateId { get; set; }
    public required string Kind { get; set; }
    public long? ChatId { get; set; }
    public long? FromId { get; set; }

    /// <summary>Обновление как прислал Telegram (JSON).</summary>
    public required string Payload { get; set; }

    public FinanceAgentUpdateStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
}

/// <summary>Вид файла — по содержимому (сигнатуре), а не по имени.</summary>
public enum FinanceAgentFileKind
{
    Pdf,
    Docx,
    Doc,
    Xlsx,
    Xls,
    Image,
    Voice,
    Text,
}

public enum FinanceAgentDocumentStatus
{
    /// <summary>Получен и сохранён — ждёт разбора.</summary>
    Received,

    /// <summary>Нужно выбрать юрлицо (отправитель работает с несколькими, а в личке юрлицо не определилось).</summary>
    NeedsLegalEntity,

    Processing,
    Processed,
    Failed,
}

/// <summary>Документ от сотрудника: оригинал — в хранилище (MinIO), здесь — кто, откуда, что и в каком состоянии.</summary>
public class FinanceAgentDocument : Entity
{
    /// <summary>Номер документа для людей (сквозной).</summary>
    public long Number { get; set; }

    public Guid? LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    public Guid? GroupId { get; set; }
    public FinanceAgentGroup? Group { get; set; }

    public long ChatId { get; set; }
    public long MessageId { get; set; }
    public long TelegramUserId { get; set; }

    public Guid? SenderId { get; set; }
    public User? Sender { get; set; }

    public FinanceAgentFileKind Kind { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }

    /// <summary>SHA-256 содержимого (поиск повторов).</summary>
    public required string Sha256 { get; set; }

    /// <summary>file_unique_id Telegram: один и тот же файл, пересланный снова.</summary>
    public string? FileUniqueId { get; set; }

    public string? StorageKey { get; set; }

    /// <summary>Подпись к файлу или текст сообщения.</summary>
    public string? Caption { get; set; }

    public FinanceAgentDocumentStatus Status { get; set; }
    public string? StatusText { get; set; }

    /// <summary>Такой же файл уже присылали (тот же хеш или file_unique_id) — какой.</summary>
    public Guid? DuplicateOfId { get; set; }

    /// <summary>Сообщение бота «получен» в этом чате (чтобы потом дописывать в него результат).</summary>
    public long? ReplyMessageId { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Своё юрлицо (организация) — у каждого свои документы, обязательства, правила и доступ сотрудников.</summary>
public class FinanceLegalEntity : Entity
{
    public required string Name { get; set; }
    public string? Inn { get; set; }

    /// <summary>Организация 1С (SourceEntityId), если база 1С подключена.</summary>
    public string? OneCOrganizationId { get; set; }

    public bool Active { get; set; } = true;
    public int SortOrder { get; set; }
}

public enum FinanceLegalEntityAccessLevel
{
    /// <summary>Видеть документы и операции юрлица.</summary>
    View = 1,

    /// <summary>Присылать документы.</summary>
    Submit = 2,

    /// <summary>Подтверждать операции.</summary>
    Approve = 3,
}

/// <summary>Доступ сотрудника к юрлицу: без строки — юрлицо ему не видно (кроме управляющих «AI-финансистом»).</summary>
public class FinanceLegalEntityAccess : Entity
{
    public Guid LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public FinanceLegalEntityAccessLevel Level { get; set; }
}

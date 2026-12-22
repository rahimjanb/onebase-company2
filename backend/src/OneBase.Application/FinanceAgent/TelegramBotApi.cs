using System.Text.Json;
using System.Text.Json.Serialization;

namespace OneBase.Application.FinanceAgent;

/// <summary>
/// Telegram Bot API для бота «AI-финансиста» (не путать с пользовательскими аккаунтами MTProto раздела Telegram). Токен передаётся в каждом
/// вызове: клиент его не хранит и не пишет в журнал.
/// </summary>
public interface ITelegramBotApi
{
    Task<TgBotInfo> GetMeAsync(string token, CancellationToken ct);

    /// <summary>Подключить webhook: Telegram будет присылать обновления на url с секретом в заголовке X-Telegram-Bot-Api-Secret-Token.</summary>
    Task SetWebhookAsync(string token, string url, string secret, CancellationToken ct);

    Task DeleteWebhookAsync(string token, CancellationToken ct);

    /// <summary>Обновления (long polling): каждое — как прислал Telegram (JSON) и его update_id.</summary>
    Task<IReadOnlyList<TgRawUpdate>> GetUpdatesAsync(string token, long? offset, int timeoutSeconds, CancellationToken ct);

    /// <summary>Отправить сообщение (обычный текст, без разметки); вернуть его id.</summary>
    Task<long> SendMessageAsync(string token, long chatId, string text, long? replyTo, IReadOnlyList<IReadOnlyList<TgButton>>? buttons, CancellationToken ct);

    Task EditMessageAsync(string token, long chatId, long messageId, string text, IReadOnlyList<IReadOnlyList<TgButton>>? buttons, CancellationToken ct);

    Task AnswerCallbackAsync(string token, string callbackId, string? text, CancellationToken ct);

    Task<TgFile> GetFileAsync(string token, string fileId, CancellationToken ct);

    /// <summary>Скачать файл; больше maxBytes — <see cref="TelegramBotFileTooLargeException"/> (загрузка обрывается, а не дочитывается).</summary>
    Task<byte[]> DownloadFileAsync(string token, string filePath, long maxBytes, CancellationToken ct);
}

/// <summary>Ошибка Bot API: код и описание Telegram (без токена и адреса запроса).</summary>
public sealed class TelegramBotApiException(int code, string description) : Exception($"Telegram Bot API {code}: {description}")
{
    public int Code { get; } = code;
    public string Description { get; } = description;
}

public sealed class TelegramBotFileTooLargeException(long limit) : Exception($"Файл больше {limit} байт.")
{
    public long Limit { get; } = limit;
}

public sealed record TgRawUpdate(long UpdateId, string Json);

public sealed record TgButton(string Text, string CallbackData);

public sealed class TgBotInfo
{
    [JsonPropertyName("id")] public long Id { get; init; }
    [JsonPropertyName("is_bot")] public bool IsBot { get; init; }
    [JsonPropertyName("first_name")] public string? FirstName { get; init; }
    [JsonPropertyName("username")] public string? Username { get; init; }
    [JsonPropertyName("can_join_groups")] public bool CanJoinGroups { get; init; }
    [JsonPropertyName("can_read_all_group_messages")] public bool CanReadAllGroupMessages { get; init; }
}

public sealed class TgFile
{
    [JsonPropertyName("file_id")] public string FileId { get; init; } = "";
    [JsonPropertyName("file_unique_id")] public string? FileUniqueId { get; init; }
    [JsonPropertyName("file_size")] public long? FileSize { get; init; }
    [JsonPropertyName("file_path")] public string? FilePath { get; init; }
}

// ---------- Обновления (только нужные поля) ----------

public sealed class TgUpdate
{
    [JsonPropertyName("update_id")] public long UpdateId { get; init; }
    [JsonPropertyName("message")] public TgMessage? Message { get; init; }
    [JsonPropertyName("edited_message")] public TgMessage? EditedMessage { get; init; }
    [JsonPropertyName("channel_post")] public TgMessage? ChannelPost { get; init; }
    [JsonPropertyName("callback_query")] public TgCallbackQuery? CallbackQuery { get; init; }
    [JsonPropertyName("my_chat_member")] public TgChatMemberUpdated? MyChatMember { get; init; }

    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    /// <summary>Разобрать JSON обновления; не JSON или без update_id — null.</summary>
    public static TgUpdate? Parse(string json)
    {
        try
        {
            var update = JsonSerializer.Deserialize<TgUpdate>(json, Options);
            return update is { UpdateId: > 0 } ? update : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Вид обновления — для журнала.</summary>
    public string Kind => Message is not null ? "message"
        : CallbackQuery is not null ? "callback_query"
        : MyChatMember is not null ? "my_chat_member"
        : EditedMessage is not null ? "edited_message"
        : ChannelPost is not null ? "channel_post"
        : "other";

    public long? ChatId => (Message ?? EditedMessage ?? ChannelPost)?.Chat.Id ?? CallbackQuery?.Message?.Chat.Id ?? MyChatMember?.Chat.Id;

    public long? FromId => (Message ?? EditedMessage)?.From?.Id ?? CallbackQuery?.From.Id ?? MyChatMember?.From.Id;
}

public sealed class TgUser
{
    [JsonPropertyName("id")] public long Id { get; init; }
    [JsonPropertyName("is_bot")] public bool IsBot { get; init; }
    [JsonPropertyName("first_name")] public string? FirstName { get; init; }
    [JsonPropertyName("last_name")] public string? LastName { get; init; }
    [JsonPropertyName("username")] public string? Username { get; init; }

    public string Name => string.Join(' ', new[] { FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
}

public sealed class TgChat
{
    [JsonPropertyName("id")] public long Id { get; init; }

    /// <summary>private, group, supergroup, channel.</summary>
    [JsonPropertyName("type")] public string Type { get; init; } = "";

    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("username")] public string? Username { get; init; }

    public bool IsPrivate => Type == "private";
    public bool IsGroup => Type is "group" or "supergroup";
}

public sealed class TgMessage
{
    [JsonPropertyName("message_id")] public long MessageId { get; init; }
    [JsonPropertyName("from")] public TgUser? From { get; init; }
    [JsonPropertyName("chat")] public TgChat Chat { get; init; } = new();
    [JsonPropertyName("date")] public long Date { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("caption")] public string? Caption { get; init; }
    [JsonPropertyName("document")] public TgDocument? Document { get; init; }
    [JsonPropertyName("photo")] public List<TgPhotoSize>? Photo { get; init; }
    [JsonPropertyName("voice")] public TgVoice? Voice { get; init; }
    [JsonPropertyName("audio")] public TgVoice? Audio { get; init; }
    [JsonPropertyName("video")] public TgFileRef? Video { get; init; }
    [JsonPropertyName("sticker")] public TgFileRef? Sticker { get; init; }
    [JsonPropertyName("migrate_to_chat_id")] public long? MigrateToChatId { get; init; }
    [JsonPropertyName("new_chat_title")] public string? NewChatTitle { get; init; }
}

public class TgFileRef
{
    [JsonPropertyName("file_id")] public string FileId { get; init; } = "";
    [JsonPropertyName("file_unique_id")] public string FileUniqueId { get; init; } = "";
    [JsonPropertyName("file_size")] public long? FileSize { get; init; }
}

public sealed class TgDocument : TgFileRef
{
    [JsonPropertyName("file_name")] public string? FileName { get; init; }
    [JsonPropertyName("mime_type")] public string? MimeType { get; init; }
}

public sealed class TgPhotoSize : TgFileRef
{
    [JsonPropertyName("width")] public int Width { get; init; }
    [JsonPropertyName("height")] public int Height { get; init; }
}

public sealed class TgVoice : TgFileRef
{
    [JsonPropertyName("duration")] public int Duration { get; init; }
    [JsonPropertyName("mime_type")] public string? MimeType { get; init; }
    [JsonPropertyName("file_name")] public string? FileName { get; init; }
}

public sealed class TgCallbackQuery
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("from")] public TgUser From { get; init; } = new();
    [JsonPropertyName("message")] public TgMessage? Message { get; init; }
    [JsonPropertyName("data")] public string? Data { get; init; }
}

public sealed class TgChatMemberUpdated
{
    [JsonPropertyName("chat")] public TgChat Chat { get; init; } = new();
    [JsonPropertyName("from")] public TgUser From { get; init; } = new();
    [JsonPropertyName("old_chat_member")] public TgChatMember? OldChatMember { get; init; }
    [JsonPropertyName("new_chat_member")] public TgChatMember? NewChatMember { get; init; }
}

public sealed class TgChatMember
{
    /// <summary>creator, administrator, member, restricted, left, kicked.</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = "";

    [JsonPropertyName("user")] public TgUser? User { get; init; }

    public bool IsIn => Status is "creator" or "administrator" or "member" or "restricted";
}

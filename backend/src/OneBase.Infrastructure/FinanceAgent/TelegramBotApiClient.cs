using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using OneBase.Application.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>
/// Telegram Bot API через HttpClient (https://api.telegram.org). Токен — часть адреса запроса, поэтому ни адрес, ни исключения
/// HttpClient с ним наружу не выходят: ошибки сети заменяются своими, без адреса.
/// </summary>
public sealed class TelegramBotApiClient(HttpClient http) : ITelegramBotApi
{
    public const string BaseUrl = "https://api.telegram.org";

    private static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString };

    public async Task<TgBotInfo> GetMeAsync(string token, CancellationToken ct) =>
        (await CallAsync(token, "getMe", null, ct)).Deserialize<TgBotInfo>(Json) ?? throw new TelegramBotApiException(0, "пустой ответ");

    public async Task SetWebhookAsync(string token, string url, string secret, CancellationToken ct) =>
        await CallAsync(token, "setWebhook", new JsonObject
        {
            ["url"] = url,
            ["secret_token"] = secret,
            ["allowed_updates"] = new JsonArray("message", "edited_message", "callback_query", "my_chat_member"),
            ["drop_pending_updates"] = false,
            ["max_connections"] = 10,
        }, ct);

    public async Task DeleteWebhookAsync(string token, CancellationToken ct) =>
        await CallAsync(token, "deleteWebhook", new JsonObject { ["drop_pending_updates"] = false }, ct);

    public async Task<IReadOnlyList<TgRawUpdate>> GetUpdatesAsync(string token, long? offset, int timeoutSeconds, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["timeout"] = timeoutSeconds,
            ["allowed_updates"] = new JsonArray("message", "edited_message", "callback_query", "my_chat_member"),
        };
        if (offset is { } o)
        {
            body["offset"] = o;
        }

        var result = await CallAsync(token, "getUpdates", body, ct);
        var list = new List<TgRawUpdate>();
        if (result is JsonArray items)
        {
            foreach (var item in items)
            {
                if (item?["update_id"]?.GetValue<long>() is { } id)
                {
                    list.Add(new TgRawUpdate(id, item.ToJsonString()));
                }
            }
        }

        return list;
    }

    public async Task<long> SendMessageAsync(string token, long chatId, string text, long? replyTo, IReadOnlyList<IReadOnlyList<TgButton>>? buttons,
        CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["chat_id"] = chatId,
            ["text"] = Limit(text),
            ["link_preview_options"] = new JsonObject { ["is_disabled"] = true },
        };
        if (replyTo is { } r)
        {
            body["reply_parameters"] = new JsonObject { ["message_id"] = r, ["allow_sending_without_reply"] = true };
        }

        if (buttons is { Count: > 0 })
        {
            body["reply_markup"] = Keyboard(buttons);
        }

        var result = await CallAsync(token, "sendMessage", body, ct);
        return result?["message_id"]?.GetValue<long>() ?? 0;
    }

    public async Task EditMessageAsync(string token, long chatId, long messageId, string text, IReadOnlyList<IReadOnlyList<TgButton>>? buttons,
        CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["chat_id"] = chatId,
            ["message_id"] = messageId,
            ["text"] = Limit(text),
            ["link_preview_options"] = new JsonObject { ["is_disabled"] = true },
            ["reply_markup"] = Keyboard(buttons ?? []),
        };
        await CallAsync(token, "editMessageText", body, ct);
    }

    public async Task AnswerCallbackAsync(string token, string callbackId, string? text, CancellationToken ct)
    {
        var body = new JsonObject { ["callback_query_id"] = callbackId };
        if (!string.IsNullOrEmpty(text))
        {
            body["text"] = text.Length > 200 ? text[..200] : text;
        }

        await CallAsync(token, "answerCallbackQuery", body, ct);
    }

    public async Task<TgFile> GetFileAsync(string token, string fileId, CancellationToken ct) =>
        (await CallAsync(token, "getFile", new JsonObject { ["file_id"] = fileId }, ct)).Deserialize<TgFile>(Json)
        ?? throw new TelegramBotApiException(0, "пустой ответ");

    public async Task<byte[]> DownloadFileAsync(string token, string filePath, long maxBytes, CancellationToken ct)
    {
        if (filePath.Contains("..", StringComparison.Ordinal) || filePath.StartsWith('/'))
        {
            throw new TelegramBotApiException(0, "неверный путь файла");
        }

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync($"{BaseUrl}/file/bot{token}/{filePath}", HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException)
        {
            throw new HttpRequestException("Telegram Bot API: файл не скачался (сеть).");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new TelegramBotApiException((int)response.StatusCode, "файл не скачался");
            }

            if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
            {
                throw new TelegramBotFileTooLargeException(maxBytes);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    throw new TelegramBotFileTooLargeException(maxBytes);
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
    }

    private async Task<JsonNode?> CallAsync(string token, string method, JsonObject? body, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsJsonAsync($"{BaseUrl}/bot{token}/{method}", body ?? new JsonObject(), ct);
        }
        catch (HttpRequestException)
        {
            // В тексте исключения HttpClient бывает адрес запроса — а в нём токен.
            throw new HttpRequestException($"Telegram Bot API: {method} — нет связи с api.telegram.org.");
        }

        using (response)
        {
            JsonNode? root;
            try
            {
                root = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
            }
            catch (JsonException)
            {
                throw new TelegramBotApiException((int)response.StatusCode, $"{method}: ответ не JSON");
            }

            if (root?["ok"]?.GetValue<bool>() == true)
            {
                return root["result"];
            }

            var code = root?["error_code"]?.GetValue<int>() ?? (int)response.StatusCode;
            var description = root?["description"]?.GetValue<string>() ?? response.ReasonPhrase ?? "ошибка";
            throw new TelegramBotApiException(code, $"{method}: {description}");
        }
    }

    private static JsonObject Keyboard(IReadOnlyList<IReadOnlyList<TgButton>> rows)
    {
        var keyboard = new JsonArray();
        foreach (var row in rows)
        {
            var line = new JsonArray();
            foreach (var button in row)
            {
                line.Add(new JsonObject { ["text"] = button.Text, ["callback_data"] = button.CallbackData });
            }

            keyboard.Add(line);
        }

        return new JsonObject { ["inline_keyboard"] = keyboard };
    }

    /// <summary>Сообщение Telegram — не длиннее 4096 символов.</summary>
    private static string Limit(string text) => text.Length <= 4096 ? text : text[..4093] + "…";
}

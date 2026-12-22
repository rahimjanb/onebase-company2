using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>Бот и рабочий токен для вызова Bot API.</summary>
public sealed record FinanceAgentBotContext(FinanceAgentBot Bot, string Token);

/// <summary>
/// Строка бота «AI-финансиста» и его секреты: токен хранится зашифрованным (Data Protection), секрет webhook — только хешем SHA-256.
/// Ни токен, ни секрет не выводятся в журнал и в ответы API.
/// </summary>
public sealed class FinanceAgentBotStore(IAppDbContext db, IDataProtectionProvider protection)
{
    public const string WebhookPath = "/api/finance-agent/telegram/webhook";
    public const string SecretHeader = "X-Telegram-Bot-Api-Secret-Token";

    private IDataProtector Protector => protection.CreateProtector(ProtectionPurposes.FinanceAgentBotToken);

    public Task<FinanceAgentBot?> GetAsync(CancellationToken ct) => db.FinanceAgentBots.OrderBy(b => b.CreatedAt).FirstOrDefaultAsync(ct);

    public async Task<FinanceAgentBot> GetOrCreateAsync(CancellationToken ct)
    {
        var bot = await GetAsync(ct);
        if (bot is null)
        {
            bot = new FinanceAgentBot { Mode = FinanceAgentBotMode.Off };
            db.FinanceAgentBots.Add(bot);
        }

        return bot;
    }

    /// <summary>Бот подключён (токен есть и расшифровывается, режим не «выключен»); иначе null.</summary>
    public async Task<FinanceAgentBotContext?> ReadyAsync(CancellationToken ct)
    {
        var bot = await GetAsync(ct);
        return bot is { Mode: not FinanceAgentBotMode.Off } && Token(bot) is { } token ? new FinanceAgentBotContext(bot, token) : null;
    }

    public string Protect(string token) => Protector.Protect(token);

    /// <summary>Токен бота; не расшифровался (другие ключи Data Protection) — null.</summary>
    public string? Token(FinanceAgentBot bot)
    {
        if (string.IsNullOrEmpty(bot.TokenProtected))
        {
            return null;
        }

        try
        {
            return Protector.Unprotect(bot.TokenProtected);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Новый секрет webhook: 32 случайных байта (символы, которые Telegram допускает в заголовке: A-Z a-z 0-9 _ -).</summary>
    public static string NewWebhookSecret()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string HashSecret(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>Секрет из заголовка запроса совпадает с сохранённым (сравнение за постоянное время) и бот работает через webhook.</summary>
    public static bool WebhookSecretMatches(FinanceAgentBot? bot, string? secret)
    {
        if (bot is not { Mode: FinanceAgentBotMode.Webhook, WebhookSecretHash: { Length: 64 } stored } || string.IsNullOrEmpty(secret) || secret.Length > 256)
        {
            return false;
        }

        var actual = Encoding.ASCII.GetBytes(HashSecret(secret));
        var expected = Encoding.ASCII.GetBytes(stored);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Токен @BotFather: «123456789:AA…» (id бота, двоеточие, 30+ символов).</summary>
    public static bool LooksLikeToken(string? token) =>
        token is { Length: >= 40 and <= 100 } && token.IndexOf(':') is var colon and > 3
                                               && token[..colon].All(char.IsAsciiDigit)
                                               && token[(colon + 1)..].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public static string Hint(string token) => "…" + token[^4..];
}

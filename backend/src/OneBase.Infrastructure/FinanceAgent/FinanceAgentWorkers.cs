using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OneBase.Application.Abstractions;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>
/// Обработчик очереди обновлений «AI-финансиста» (finagent.Updates): по одному, каждое в своей области. Сбой (сеть, хранилище) — повтор с
/// паузой до <see cref="FinanceAgentProcessor.MaxAttempts"/> попыток, затем «ошибка» (видно в OneBase, можно повторить). Обработанные
/// обновления старше 30 дней удаляются: в них текст переписки.
/// </summary>
public sealed class FinanceAgentUpdateWorker(IServiceScopeFactory scopes, FinanceAgentSignal signal, TimeProvider clock, ILogger<FinanceAgentUpdateWorker> logger)
    : BackgroundService
{
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await RunOnceAsync(scopes, clock, logger, stoppingToken);
                if (clock.GetUtcNow() - _lastCleanup > TimeSpan.FromHours(6))
                {
                    await CleanupAsync(stoppingToken);
                    _lastCleanup = clock.GetUtcNow();
                }

                if (processed > 0)
                {
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogError(e, "AI-финансист: очередь обновлений");
            }

            try
            {
                await signal.WaitAsync(Idle, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Обработать готовые к обработке обновления (новые и те, чья пауза после сбоя прошла); вернуть, сколько взято.</summary>
    public static async Task<int> RunOnceAsync(IServiceScopeFactory scopes, TimeProvider clock, ILogger logger, CancellationToken ct, int max = 50)
    {
        List<(Guid Id, int Attempts, DateTimeOffset UpdatedAt)> due;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            var rows = await db.FinanceAgentUpdates.AsNoTracking()
                .Where(u => u.Status == FinanceAgentUpdateStatus.Received)
                .OrderBy(u => u.UpdateId)
                .Take(max * 4)
                .Select(u => new { u.Id, u.Attempts, u.UpdatedAt })
                .ToListAsync(ct);
            var now = clock.GetUtcNow();
            // Пауза после сбоя растёт: 30 с, 1 мин, 2 мин, 4 мин.
            due = rows.Where(r => r.Attempts == 0 || (r.UpdatedAt ?? DateTimeOffset.MinValue) + TimeSpan.FromSeconds(15 * Math.Pow(2, r.Attempts)) <= now)
                .Take(max).Select(r => (r.Id, r.Attempts, r.UpdatedAt ?? DateTimeOffset.MinValue)).ToList();
        }

        foreach (var (id, _, _) in due)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<FinanceAgentProcessor>().ProcessAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                var retry = e is HttpRequestException or TaskCanceledException or IOException or DbUpdateException
                            || e is TelegramBotApiException { Code: 429 or >= 500 or 0 }
                            || e.GetType().Namespace?.StartsWith("Minio", StringComparison.Ordinal) == true;
                logger.LogWarning("AI-финансист: обновление {Id} не обработано ({Type}): {Message}", id, e.GetType().Name, e.Message);
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<FinanceAgentProcessor>().FailAsync(id, $"{e.GetType().Name}: {e.Message}", retry, ct);
            }
        }

        return due.Count;
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var before = clock.GetUtcNow() - Keep;
        await db.FinanceAgentUpdates
            .Where(u => (u.Status == FinanceAgentUpdateStatus.Processed || u.Status == FinanceAgentUpdateStatus.Ignored) && u.CreatedAt < before)
            .ExecuteDeleteAsync(ct);
    }
}

/// <summary>
/// Режим «опрос» (без внешнего адреса): long polling getUpdates, каждое обновление — в очередь (finagent.Updates), смещение — в строке бота
/// после записи. В других режимах служба ждёт.
/// </summary>
public sealed class FinanceAgentPollingWorker(IServiceScopeFactory scopes, ILogger<FinanceAgentPollingWorker> logger, TimeProvider clock) : BackgroundService
{
    public const int PollSeconds = 25;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan pause;
            try
            {
                pause = await PollOnceAsync(stoppingToken) ? TimeSpan.Zero : TimeSpan.FromSeconds(10);
                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                failures++;
                pause = TimeSpan.FromSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(failures, 6))));
                logger.LogWarning("AI-финансист: опрос Telegram не удался ({Type}): {Message}", e.GetType().Name, e.Message);
                await RecordErrorAsync(e, stoppingToken);
            }

            if (pause > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(pause, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Один запрос getUpdates; false — бот не в режиме опроса.</summary>
    public async Task<bool> PollOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var bots = scope.ServiceProvider.GetRequiredService<FinanceAgentBotStore>();
        var ready = await bots.ReadyAsync(ct);
        if (ready is not { Bot.Mode: FinanceAgentBotMode.Polling })
        {
            return false;
        }

        var api = scope.ServiceProvider.GetRequiredService<ITelegramBotApi>();
        var updates = await api.GetUpdatesAsync(ready.Token, ready.Bot.PollingOffset, PollSeconds, ct);
        if (updates.Count == 0)
        {
            return true;
        }

        var inbox = scope.ServiceProvider.GetRequiredService<FinanceAgentInbox>();
        foreach (var update in updates)
        {
            await inbox.StoreAsync(update.Json, ct);
        }

        // Смещение — только после записи в базу: сбой между ними даст повтор, а повтор отсеет уникальный update_id.
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var bot = await db.FinanceAgentBots.FirstAsync(b => b.Id == ready.Bot.Id, ct);
        bot.PollingOffset = updates.Max(u => u.UpdateId) + 1;
        bot.LastError = null;
        bot.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task RecordErrorAsync(Exception e, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            var bot = await db.FinanceAgentBots.OrderBy(b => b.CreatedAt).FirstOrDefaultAsync(ct);
            if (bot is not null)
            {
                var text = e is TelegramBotApiException api ? api.Description : e.Message;
                bot.LastError = text.Length > 1000 ? text[..1000] : text;
                bot.LastErrorAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
            }
        }
        catch (Exception inner) when (inner is not OperationCanceledException)
        {
            logger.LogWarning("AI-финансист: ошибка опроса не записана: {Message}", inner.Message);
        }
    }
}

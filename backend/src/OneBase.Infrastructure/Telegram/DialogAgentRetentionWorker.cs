using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OneBase.Application.Agents;

namespace OneBase.Infrastructure.Telegram;

/// <summary>
/// Раз в час — удаление журнала ответов ИИ-агентов отделов старше 90 дней (<see cref="DialogAgentService.PurgeOldRepliesAsync"/>). Внутренняя
/// служба: наружу не ходит и никому не пишет, поэтому работает и в копии для проверки.
/// </summary>
internal sealed class DialogAgentRetentionWorker(IServiceScopeFactory scopes, ILogger<DialogAgentRetentionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartDelay, stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<DialogAgentService>().PurgeOldRepliesAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "ИИ-агенты отделов: журнал ответов по сроку хранения не очищен");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // остановка сервера
        }
    }
}

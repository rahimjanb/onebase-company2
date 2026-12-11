using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>
/// Фоновый поиск кандидатов по базе резюме HH: раз в 30 секунд (или сразу по кнопке HR) — идёт запуск (в том числе прерванный перезапуском
/// сервера) — продолжить его; иначе по расписанию пора — начать (<see cref="HhSearchRunner.TickAsync"/>). Запуски выполняются по одному. В копии
/// для проверки не регистрируется (ходит во внешний API).
/// </summary>
internal sealed class HhSearchWorker(IServiceScopeFactory scopes, ILogger<HhSearchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<HhSearchRunner>().TickAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "HH: поиск по базе резюме — шаг не выполнен");
                }

                await HhSearchSignal.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // остановка сервера
        }
    }
}

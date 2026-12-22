using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OneBase.Application.Workflow;

namespace OneBase.Infrastructure.Workflow;

/// <summary>
/// Фоновый обработчик процессов: раз в минуту — сработавшие таймеры (просрочка этапа — запись в журнал и уведомление исполнителям; ожидание
/// по времени — процесс идёт дальше) и проверка ожиданий (заказ отгружен, приёмка проведена, оплата, документы). Таймер срабатывает один раз
/// (отметка в базе), поэтому перезапуск и повторные проходы не дублируют. Выключается Workflow:Timers:Enabled = false.
/// </summary>
internal sealed class WorkflowTimerWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<WorkflowTimerWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private List<string> Ticks()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetServices<IWorkflowTick>().Select(t => t.Name).ToList();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Workflow:Timers:Enabled", true))
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().TickAsync(stoppingToken);
                    if (result.Timers + result.Advanced + result.Failed > 0)
                    {
                        logger.LogInformation("Процессы: таймеров {Timers}, проверено ожиданий {Checked}, продвинуто {Advanced}, не удалось {Failed}",
                            result.Timers, result.Checked, result.Advanced, result.Failed);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Процессы: проход таймеров и ожиданий не выполнен");
                }

                // Работа модулей (график платежей, уведомления о сроках, правила) — каждая в своей области: ошибка одной не мешает другим.
                foreach (var name in Ticks())
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        var tick = scope.ServiceProvider.GetServices<IWorkflowTick>().First(t => t.Name == name);
                        var done = await tick.TickAsync(stoppingToken);
                        if (done > 0)
                        {
                            logger.LogInformation("Процессы: {Name} — {Done}", name, done);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Процессы: {Name} не выполнено", name);
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }
}

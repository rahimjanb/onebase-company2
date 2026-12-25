using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Work;

namespace OneBase.Infrastructure.Work;

/// <summary>
/// Напоминания раздела «Задачи»: раз в 15 минут после 09:00 по Ташкенту — «срок завтра» и «просрочена». Одно уведомление на срок
/// (отметка ставится условным обновлением в базе — см. WorkTaskService.RemindAsync), поэтому перезапуск и частые проверки не дублируют.
/// Тем же проходом — снабжение (ProcurementReminderService): поставка завтра, поставка просрочена, остаток ниже минимума, ежедневная сводка
/// руководству, эскалация просроченных задач снабжения. И «Управление» (CrmService.RemindManagementAsync): просроченные вопросы руководства и
/// утренние сводки в Telegram (раз в день, пн–сб). И «Товары» (CrmService.RemindGoodsAsync) — раз в день: заказы, погашенные закупками 1С,
/// закрываются, а о товарах, попавших в «Заказать сейчас», уведомляются те, кто ведёт товары (каждый товар — один раз).
/// Выключается Work:Reminders:Enabled = false.
/// </summary>
internal sealed class WorkTaskReminderWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<WorkTaskReminderWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);
    private static readonly TimeOnly From = new(9, 0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Work:Reminders:Enabled", true))
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            DateOnly? goodsDay = null;
            do
            {
                var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(5));
                if (TimeOnly.FromDateTime(now.DateTime) < From)
                {
                    continue;
                }

                try
                {
                    using var scope = scopes.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<WorkTaskService>().RemindAsync(FieldClock.Today, stoppingToken, FieldClock.TimeOfDay);
                    if (result.DueSoon + result.Overdue > 0)
                    {
                        logger.LogInformation("Задачи: напоминаний «срок завтра» {DueSoon}, «просрочена» {Overdue}", result.DueSoon, result.Overdue);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Задачи: напоминания о сроках не отправлены");
                }

                try
                {
                    using var scope = scopes.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<ProcurementReminderService>().RemindAsync(FieldClock.Today, stoppingToken);
                    if (result.DueSoon + result.Overdue + result.LowStock + result.Escalated > 0 || result.Digest)
                    {
                        logger.LogInformation("Снабжение: «поставка завтра» {DueSoon}, «поставка просрочена» {Overdue}, «ниже минимума» {LowStock}, сводка {Digest}, эскалаций {Escalated}",
                            result.DueSoon, result.Overdue, result.LowStock, result.Digest, result.Escalated);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Снабжение: напоминания о поставках и остатках не отправлены");
                }

                try
                {
                    using var scope = scopes.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<CrmService>().RemindManagementAsync(FieldClock.Today, stoppingToken);
                    if (result.DigestsQueued + result.DigestsFailed + result.IssuesOverdue > 0)
                    {
                        logger.LogInformation("Управление: сводок в Telegram {Queued}, не ушло {Failed}, просроченных вопросов {Issues}",
                            result.DigestsQueued, result.DigestsFailed, result.IssuesOverdue);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Управление: сводки и напоминания о вопросах не отправлены");
                }

                // Товары считаются по всей номенклатуре — раз в день (после перезапуска — ещё раз, отметки в базе не дадут повторов).
                if (goodsDay != FieldClock.Today)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        var result = await scope.ServiceProvider.GetRequiredService<CrmService>().RemindGoodsAsync(stoppingToken);
                        goodsDay = FieldClock.Today;
                        if (result.Closed + result.Alerts + result.Recovered > 0)
                        {
                            logger.LogInformation("Товары: заказов закрыто закупками 1С {Closed}, «пора заказать» {Alerts}, вышло из «пора заказать» {Recovered}",
                                result.Closed, result.Alerts, result.Recovered);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Товары: ежедневная проверка не выполнена");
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

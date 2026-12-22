using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

/// <summary>Сигнал обработчику обновлений: пришло новое (webhook или опрос) — не ждать следующего круга.</summary>
public sealed class FinanceAgentSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // уже разбужен
        }
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

/// <summary>
/// Приём обновлений Telegram: каждое сначала записывается в базу (finagent.Updates) и только потом обрабатывается. Повтор того же update_id
/// (Telegram повторяет доставку, пока не получит 200) второй строки не создаёт — уникальный индекс.
/// </summary>
public sealed class FinanceAgentInbox(IAppDbContext db, FinanceAgentSignal signal, TimeProvider clock)
{
    /// <summary>Записать обновление; false — не обновление Telegram или уже было.</summary>
    public async Task<bool> StoreAsync(string json, CancellationToken ct)
    {
        var update = TgUpdate.Parse(json);
        if (update is null)
        {
            return false;
        }

        if (await db.FinanceAgentUpdates.AnyAsync(u => u.UpdateId == update.UpdateId, ct))
        {
            return false;
        }

        var row = new FinanceAgentUpdate
        {
            UpdateId = update.UpdateId,
            Kind = update.Kind,
            ChatId = update.ChatId,
            FromId = update.FromId,
            Payload = json,
            Status = FinanceAgentUpdateStatus.Received,
            CreatedAt = clock.GetUtcNow(),
            UpdatedAt = clock.GetUtcNow(),
        };
        db.FinanceAgentUpdates.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is System.Data.Common.DbException { SqlState: "23505" })
        {
            // Та же доставка пришла одновременно дважды — первая уже записана.
            db.FinanceAgentUpdates.Entry(row).State = EntityState.Detached;
            return false;
        }

        signal.Notify();
        return true;
    }
}

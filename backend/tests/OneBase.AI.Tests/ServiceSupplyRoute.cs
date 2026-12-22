using Microsoft.EntityFrameworkCore;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Путь запчастей сервисных заявок в тестах: начальные данные закупок выбирают тип «Запчасти» (новые заявки снабжения из сервиса идут
/// его процессом). Тесты прежнего пути (сразу в снабжение без согласования — так доходят уже переданные заявки) выключают выбор.
/// </summary>
public static class ServiceSupplyRoute
{
    public static async Task OldAsync(OneBaseDbContext db)
    {
        await db.ProcurementSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.ServiceTypeId, (Guid?)null));
    }
}

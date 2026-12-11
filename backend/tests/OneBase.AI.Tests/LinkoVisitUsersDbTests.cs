using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Domain.Sales;
using OneBase.Infrastructure.Linko;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Агенты, которых API пользователей Linko не отдаёт (на 05.12.2026: 595 «Кибрай 1», 477, 496 — тысячи визитов и заказов, в users их нет),
/// заводятся в справочник по визиту: имя из визита, без должности (признак «известен только по визитам» — такой пользователь считается ТП).
/// Пользователь, которого API уже отдал, по визиту не меняется.
/// </summary>
public class LinkoVisitUsersDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Agent_missing_from_users_api_is_added_from_visits()
    {
        await fixture.ResetAsync();
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 4, 6, 0, 0, TimeSpan.Zero);
        const long kibray = DataManagerDb.FakeLinkoIds + 595;
        const long known = DataManagerDb.FakeLinkoIds + 600;
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        try
        {
            db.LinkoUsers.Add(new LinkoUser { Id = known, FirstName = "Анвар", SecondName = "Каримов", JobName = "Агент", IsActive = true });
            await db.SaveChangesAsync();
            var day = new DateTime(2026, 12, 4, 9, 0, 0);
            fixture.Linko.Visits.Add(new { id = DataManagerDb.FakeLinkoIds + 1, date = day, status = "done", is_in_plan = true, market = (object?)null,
                user = new { id = kibray, username = "kibray1", first_name = "Кибрай", second_name = "1" } });
            fixture.Linko.Visits.Add(new { id = DataManagerDb.FakeLinkoIds + 2, date = day, status = "done", is_in_plan = true, market = (object?)null,
                user = new { id = known, username = "other", first_name = "Другое", second_name = "Имя" } });

            var report = await scope.ServiceProvider.GetRequiredService<LinkoSyncService>().SyncAsync(LinkoSyncMode.Incremental);
            Assert.True(report.Success, string.Join("; ", report.Entities.Where(e => e.Error is not null).Select(e => $"{e.Entity}: {e.Error}")));

            var added = await db.LinkoUsers.AsNoTracking().SingleAsync(u => u.Id == kibray);
            Assert.Equal(("Кибрай 1", (string?)null, true), (added.DisplayName, added.JobName, added.IsActive));
            Assert.Equal(kibray, (await db.LinkoVisits.AsNoTracking().SingleAsync(v => v.Id == DataManagerDb.FakeLinkoIds + 1)).UserId);
            var kept = await db.LinkoUsers.AsNoTracking().SingleAsync(u => u.Id == known);
            Assert.Equal(("Анвар Каримов", "Агент"), (kept.DisplayName, kept.JobName));
        }
        finally
        {
            await db.LinkoVisits.Where(v => v.Id >= DataManagerDb.FakeLinkoIds).ExecuteDeleteAsync();
            await db.LinkoUsers.Where(u => u.Id == kibray || u.Id == known).ExecuteDeleteAsync();
        }
    }
}

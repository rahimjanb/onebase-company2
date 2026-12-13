using Microsoft.EntityFrameworkCore;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Категория сырья (IsProduction — маршрут «Закупка сырья») для тестов снабжения. Системной категории «Сырьё» установка не засевает —
/// тест создаёт её сам, одну на базу; тесты идут параллельно, поэтому вставка не падает, если категорию уже создал соседний тест.
/// </summary>
internal static class TestRawCategory
{
    public const string Name = "Сырьё";

    public static async Task<Guid> EnsureAsync(OneBaseDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO procurement."Categories" ("Id", "Name", "IsProduction", "SortOrder", "IsActive", "CreatedAt")
            VALUES (gen_random_uuid(), {0}, TRUE, 5, TRUE, now())
            ON CONFLICT DO NOTHING
            """, Name);
        return await db.ProcurementCategories.Where(c => c.Name == Name).Select(c => c.Id).SingleAsync();
    }
}

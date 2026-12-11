using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Hr;
using OneBase.Application.Security;
using OneBase.Domain.Hr;
using OneBase.Domain.Identity;
using OneBase.Domain.Work;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// HR → «Оргструктура» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): стартовое штатное расписание из миграции
/// (коммерческий блок 228 / 145 / 31), итоги = свои ставки + подчинённые, права HR / руководителя отдела / постороннего, правка с пересчётом
/// итогов вверх по дереву, проверки ввода и журнал аудита. Каждый тест возвращает расписание к исходному.
/// </summary>
public class HrOrgDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly IReadOnlySet<string> Hr = new HashSet<string> { Permissions.HrRead };
    private static readonly IReadOnlySet<string> Nobody = new HashSet<string> { Permissions.FilesRead };

    private static HrOrgNodeView Node(HrOrgTree tree, string title) => All(tree.Root).Single(n => n.Title == title);

    private static IEnumerable<HrOrgNodeView> All(IEnumerable<HrOrgNodeView> nodes) => nodes.SelectMany(n => All(n.Children).Prepend(n));

    /// <summary>Выполнить тест и вернуть расписание как было (узлы — в порядке «руководитель раньше подчинённых»).</summary>
    private async Task WithOrgAsync(Func<IServiceProvider, OneBaseDbContext, Task> test)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var saved = await db.HrOrgNodes.AsNoTracking().ToListAsync();
        try
        {
            await test(scope.ServiceProvider, db);
        }
        finally
        {
            // Сначала снять подчинение (FK на себя — RESTRICT), потом удалить: ссылки заявок на узлы обнуляются сами (SET NULL).
            await db.Database.ExecuteSqlRawAsync("UPDATE hr.\"OrgNodes\" SET \"ParentId\" = NULL");
            await db.Database.ExecuteSqlRawAsync("DELETE FROM hr.\"OrgNodes\"");
            await db.WorkDepartmentHeads.Where(h => h.UserId == fixture.ViewerId).ExecuteDeleteAsync();
            db.ChangeTracker.Clear();
            var ids = saved.Select(n => n.Id).ToHashSet();
            var added = new HashSet<Guid>();
            while (added.Count < saved.Count)
            {
                foreach (var n in saved.Where(n => !added.Contains(n.Id) && (n.ParentId is null || added.Contains(n.ParentId.Value) || !ids.Contains(n.ParentId.Value))))
                {
                    db.HrOrgNodes.Add(n);
                    await db.SaveChangesAsync();
                    added.Add(n.Id);
                }
            }
        }
    }

    [PostgresFact]
    public async Task Starting_schedule_adds_up_to_the_commercial_block_228_145_31() => await WithOrgAsync(async (sp, _) =>
    {
        var org = sp.GetRequiredService<HrOrgService>();
        var tree = await org.TreeAsync(await org.ContextAsync(fixture.AdminId, Hr, default), default);

        Assert.Equal(["Финансовый директор", "Директор маркетинга", "Коммерческий директор", "Директор производства", "HR-директор"], tree.Root.Select(r => r.Title));
        var commercial = Node(tree, "Коммерческий директор");
        Assert.Equal(new HrOrgStaffing(228, 145, 31), commercial.Total);
        Assert.Equal((22, 7, 4), (commercial.Regions, commercial.RegionsWithoutSvr, commercial.Pms));
        Assert.Equal(new HrOrgStaffing(224, 141, 31), Node(tree, "РОП · руководитель отдела продаж").Total);
        Assert.Equal([69, 41, 62, 44], new[] { "PM 1", "PM 2", "PM 3", "PM 4" }.Select(t => Node(tree, t).Total.Positions));
        Assert.Equal(new HrOrgStaffing(69, 26, 22), Node(tree, "PM 1").Total);
        Assert.Null(Node(tree, "PM 3").PersonName);
        Assert.Equal(new HrOrgStaffing(7, 3, 4), Node(tree, "Сети и операции").Total);
        Assert.Equal(new HrOrgStaffing(27, 14, 4), Node(tree, "Ташкент город").Total);
        Assert.Equal("Сотрудник 12", Node(tree, "Ташкент город").PersonName);
        Assert.Null(Node(tree, "Чирчик").PersonName);
        Assert.Equal(["Сотрудник 9", "Сотрудник 10"], Node(tree, "РОП экспорта").Children.Select(c => c.PersonName));
        Assert.Equal(new HrOrgStaffing(0, 0, 0), Node(tree, "Финансовый директор").Total);
        Assert.Equal(new HrOrgStaffing(228, 145, 31), tree.Totals);
        Assert.Equal((22, 7), (tree.Regions, tree.RegionsWithoutSvr));
        Assert.True(tree.CanEdit);

        // Экспорт в Excel: дерево с отступами, итоги уровней как на экране, файл собирается общим писателем отчётов.
        var report = HrOrgExport.Build(tree, new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var rows = Assert.Single(report.Sheets).Rows;
        Assert.Equal(41, rows.Count);
        Assert.Equal("Финансовый директор", rows[0][0].GetString());
        var tashkent = rows.Single(r => r[0].GetString()!.Trim() == "Ташкент город");
        Assert.Equal(new string(' ', 12) + "Ташкент город", tashkent[0].GetString());
        Assert.Equal("Сотрудник 12", tashkent[1].GetString());
        Assert.Equal((27, 14, 51.9m, 4), (tashkent[3].GetInt32(), tashkent[4].GetInt32(), tashkent[5].GetDecimal(), tashkent[6].GetInt32()));
        Assert.Equal("СВР вакансия · общий", rows.Single(r => r[0].GetString()!.Trim() == "Чирчик")[1].GetString());
        Assert.Equal("ФИО не указано", rows.Single(r => r[0].GetString()!.Trim() == "PM 3")[1].GetString());
        var bytes = sp.GetRequiredService<OneBase.Application.Reports.IReportWorkbookWriter>().Write(report, DateTimeOffset.UtcNow);
        Assert.True(bytes.Length > 1000);
    });

    [PostgresFact]
    public async Task Hr_edits_department_heads_only_see_and_others_get_nothing() => await WithOrgAsync(async (sp, db) =>
    {
        var org = sp.GetRequiredService<HrOrgService>();
        await Assert.ThrowsAsync<FieldForbiddenException>(() => org.ContextAsync(fixture.ViewerId, Nobody, default));
        Assert.False(await org.CanSeeAsync(fixture.ViewerId, Nobody, default));
        Assert.True(await org.CanSeeAsync(fixture.ViewerId, Hr, default));

        var department = await db.Departments.FirstOrDefaultAsync(d => d.Code == "sales") ?? db.Departments.Add(new Department { Code = "sales", Name = "Продажи" }).Entity;
        await db.SaveChangesAsync();
        db.WorkDepartmentHeads.Add(new WorkDepartmentHead { DepartmentId = department.Id, UserId = fixture.ViewerId });
        await db.SaveChangesAsync();

        Assert.True(await org.CanSeeAsync(fixture.ViewerId, Nobody, default));
        var head = await org.ContextAsync(fixture.ViewerId, Nobody, default);
        var tree = await org.TreeAsync(head, default);
        Assert.False(tree.CanEdit);
        Assert.Equal(228, Node(tree, "Коммерческий директор").Total.Positions);
        var chirchik = Node(tree, "Чирчик");
        await Assert.ThrowsAsync<FieldForbiddenException>(() => org.UpdateAsync(head, chirchik.Id, Input(chirchik) with { Filled = 1 }, default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => org.DeleteAsync(head, chirchik.Id, default));
    });

    [PostgresFact]
    public async Task Edit_recounts_every_level_up_and_is_audited() => await WithOrgAsync(async (sp, db) =>
    {
        var org = sp.GetRequiredService<HrOrgService>();
        var hr = await org.ContextAsync(fixture.AdminId, Hr, default);
        var tree = await org.TreeAsync(hr, default);
        var chirchik = Node(tree, "Чирчик");

        // Наняли СВР и двух ТП в Чирчик: занято 0 → 3, вакансий 6 → 3, у региона появился СВР.
        var updated = await org.UpdateAsync(hr, chirchik.Id, Input(chirchik) with { Filled = 3, Vacancies = 3, PersonName = "  Шерзод   Каримов " }, default);
        Assert.Equal("Шерзод Каримов", updated.PersonName);
        Assert.Equal(new HrOrgStaffing(8, 3, 3), updated.Total);

        tree = await org.TreeAsync(hr, default);
        Assert.Equal(new HrOrgStaffing(69, 29, 19), Node(tree, "PM 1").Total);
        Assert.Equal(new HrOrgStaffing(224, 144, 28), Node(tree, "РОП · руководитель отдела продаж").Total);
        Assert.Equal(new HrOrgStaffing(228, 148, 28), Node(tree, "Коммерческий директор").Total);
        Assert.Equal(6, tree.RegionsWithoutSvr);

        var log = await db.AuditLogs.AsNoTracking().Where(a => a.Action == "hr.org.updated" && a.EntityId == chirchik.Id.ToString()).ToListAsync();
        var entry = Assert.Single(log);
        Assert.Contains("Шерзод Каримов", entry.Data);

        var history = await org.HistoryAsync(hr, chirchik.Id, default);
        var change = Assert.Single(history);
        Assert.Equal("updated", change.Action);
        Assert.NotNull(change.Actor);
        Assert.Contains(new HrOrgChange("filled", "0", "3"), change.Changes);
        Assert.Contains(new HrOrgChange("vacancies", "6", "3"), change.Changes);
        Assert.Contains(new HrOrgChange("person", null, "Шерзод Каримов"), change.Changes);
        Assert.DoesNotContain(change.Changes, c => c.Field == "positions");

        // Без изменений — без записи в журнал.
        await org.UpdateAsync(hr, chirchik.Id, Input(Node(tree, "Чирчик")), default);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "hr.org.updated" && a.EntityId == chirchik.Id.ToString()));

        // Новая ставка под PM 2 и её удаление.
        var pm2 = Node(tree, "PM 2");
        var added = await org.CreateAsync(hr, new HrOrgNodeInput(pm2.Id, "region", "Учкурган", null, null, null, null, 5, 0, 5, null, null, null), default);
        Assert.Equal(new HrOrgStaffing(46, 31, 6), Node(await org.TreeAsync(hr, default), "PM 2").Total);
        Assert.Equal(50, added.SortOrder);
        await org.DeleteAsync(hr, added.Id, default);
        Assert.Equal(new HrOrgStaffing(41, 31, 1), Node(await org.TreeAsync(hr, default), "PM 2").Total);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "hr.org.deleted" && a.EntityId == added.Id.ToString()));
    });

    [PostgresFact]
    public async Task Wrong_input_is_refused_and_nothing_changes() => await WithOrgAsync(async (sp, db) =>
    {
        var org = sp.GetRequiredService<HrOrgService>();
        var hr = await org.ContextAsync(fixture.AdminId, Hr, default);
        var tree = await org.TreeAsync(hr, default);
        var pm1 = Node(tree, "PM 1");
        var tashkent = Node(tree, "Ташкент город");

        var logged = await db.AuditLogs.CountAsync(a => a.Action.StartsWith("hr.org."));

        async Task Refused(string message, Func<Task> act) => Assert.Contains(message, (await Assert.ThrowsAsync<FieldValidationException>(act)).Message);

        await Refused("больше ставок", () => org.UpdateAsync(hr, tashkent.Id, Input(tashkent) with { Filled = 28 }, default));
        await Refused("от 0 до", () => org.UpdateAsync(hr, tashkent.Id, Input(tashkent) with { Vacancies = -1 }, default));
        await Refused("Укажите роль", () => org.UpdateAsync(hr, tashkent.Id, Input(tashkent) with { Title = "  " }, default));
        await Refused("вид узла", () => org.UpdateAsync(hr, tashkent.Id, Input(tashkent) with { Kind = "boss" }, default));
        await Refused("только директор", () => org.UpdateAsync(hr, tashkent.Id, Input(tashkent) with { ParentId = null }, default));
        await Refused("самому себе", () => org.UpdateAsync(hr, pm1.Id, Input(pm1) with { ParentId = tashkent.Id }, default));
        await Refused("самому себе", () => org.UpdateAsync(hr, pm1.Id, Input(pm1) with { ParentId = pm1.Id }, default));
        await Refused("подчинённых", () => org.DeleteAsync(hr, pm1.Id, default));
        await Assert.ThrowsAsync<FieldNotFoundException>(() => org.UpdateAsync(hr, Guid.NewGuid(), Input(tashkent), default));

        var after = await org.TreeAsync(hr, default);
        Assert.Equal(new HrOrgStaffing(228, 145, 31), Node(after, "Коммерческий директор").Total);
        Assert.Equal(logged, await db.AuditLogs.CountAsync(a => a.Action.StartsWith("hr.org.")));
    });

    private static HrOrgNodeInput Input(HrOrgNodeView n) =>
        new(n.ParentId, n.Kind, n.Title, n.Tag, n.PersonName, n.Meta, n.Tone, n.Own.Positions, n.Own.Filled, n.Own.Vacancies, null, n.DepartmentId, n.EmployeeId);
}

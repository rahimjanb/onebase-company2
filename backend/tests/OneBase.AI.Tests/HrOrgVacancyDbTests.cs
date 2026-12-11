using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Hr;
using OneBase.Application.Recruitment;
using OneBase.Application.Security;
using OneBase.Domain.Identity;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Work;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// «Заявки на сотрудника» → «Вакансии оргструктуры» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): все 31 вакансия
/// стартового расписания с цепочкой руководителей и подсказкой должности; заявка по ставке не больше свободных; руководитель — только за свой
/// отдел; поданные и одобренные заявки закрывают ставки, отклонённые и закрытые вакансии — освобождают; замена с «+1 вакансией» тоже закрывает.
/// </summary>
public class HrOrgVacancyDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly IReadOnlySet<string> HrPerms = new HashSet<string> { Permissions.HrRead, Permissions.HrRecruitmentRead, Permissions.HrRecruitmentManage };
    private static readonly IReadOnlySet<string> HeadPerms = new HashSet<string> { Permissions.FilesRead };

    [PostgresFact]
    public async Task Org_vacancies_are_listed_requested_without_duplicates_and_freed_when_closed()
    {
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        foreach (var (code, name) in new[] { ("sales", "Продажи"), ("production", "Производство") })
        {
            if (!await db.Departments.AnyAsync(d => d.Code == code))
            {
                db.Departments.Add(new Department { Code = code, Name = name });
            }
        }

        await db.SaveChangesAsync();
        var sales = await db.Departments.FirstAsync(d => d.Code == "sales");
        var production = await db.Departments.FirstAsync(d => d.Code == "production");
        var service = sp.GetRequiredService<HrOrgVacancyService>();
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var replacements = sp.GetRequiredService<HrReplacementService>();
        var hr = await recruitment.ContextAsync(fixture.AdminId, HrPerms, default);

        // HR видит все вакансии расписания: 10 узлов, 31 вакансия, все свободны; у региона — ТП региона, город и цепочка руководителей.
        var list = await service.ListAsync(fixture.AdminId, HrPerms, default);
        Assert.True(list.Available && list.CanOpen);
        Assert.Equal((10, 31, 0, 31), (list.Rows.Count, list.Vacancies, list.Covered, list.Free));
        var tashkent = list.Rows.Single(r => r.Title == "Ташкент город");
        Assert.Equal(("Торговый представитель (ТП) — Ташкент город", "Ташкент город", 27, 14, 4, 4), (tashkent.Position, tashkent.City, tashkent.Positions,
            tashkent.Filled, tashkent.Vacancies, tashkent.Free));
        Assert.Equal(["Коммерческий директор", "РОП · руководитель отдела продаж", "PM 1"], tashkent.Path);
        Assert.Equal(3, tashkent.AncestorIds.Count);
        Assert.Equal("Алмалык", list.Rows.Single(r => r.Title == "Алмалык · Ахангаран · Ангрен").City);
        var merch = list.Rows.Single(r => r.Title == "Мерчендайзеры");
        Assert.Equal(("Мерчендайзеры", 4), (merch.Position, merch.Free));
        Assert.Null(merch.City);

        db.WorkDepartmentHeads.Add(new WorkDepartmentHead { DepartmentId = sales.Id, UserId = fixture.ViewerId });
        await db.SaveChangesAsync();
        try
        {
            // Руководитель продаж: видит ставки своей ветки, просит не больше свободных; заявка — «новая» по ставке, причина с цепочкой.
            var head = await service.ListAsync(fixture.ViewerId, HeadPerms, default);
            Assert.True(head.Available && !head.CanOpen && head.CanRequest);
            Assert.Equal(31, head.Free);
            await Assert.ThrowsAsync<FieldValidationException>(() => service.RequestAsync(fixture.ViewerId, HeadPerms, tashkent.NodeId,
                new HrOrgVacancyRequestInput("ТП — Ташкент", 5, null, null, null, null, null), default));
            var asked = await service.RequestAsync(fixture.ViewerId, HeadPerms, tashkent.NodeId,
                new HrOrgVacancyRequestInput("ТП — Ташкент", 3, "Открываем новые маршруты", null, null, null, null), default);
            var stored = await db.HiringRequests.AsNoTracking().SingleAsync(r => r.Id == asked.Id);
            Assert.Equal((HiringRequestKind.New, "org", tashkent.NodeId, true, sales.Id, 3, HiringRequestStatus.Submitted),
                (stored.Kind, stored.Source, stored.OrgNodeId!.Value, stored.OrgVacancyAdded, stored.DepartmentId, stored.Headcount, stored.Status));
            Assert.Equal("Вакансия оргструктуры: Коммерческий директор › РОП · руководитель отдела продаж › PM 1 › Ташкент город (свободно 4 из 4). Открываем новые маршруты",
                stored.Reason);
            Assert.Equal("Ташкент город", asked.OrgNodeTitle);

            // HR закрывает последнюю ставку вакансией; больше заявок по узлу нет — отказ со ссылками на заявки.
            var last = await service.RequestAsync(fixture.AdminId, HrPerms, tashkent.NodeId, new HrOrgVacancyRequestInput("ТП — Ташкент", 1, null, null, null, null, null), default);
            var approved = await recruitment.ApproveWithVacancyAsync(hr, last.Id, new ApproveWithVacancyInput(
                new VacancyInput("Торговый представитель — Ташкент", sales.Id, null, null, null, null, null, "Ташкент", "full", 1, null), true, null), default);
            Assert.Equal("Open", approved.VacancyStatus);
            var full = (await service.ListAsync(fixture.AdminId, HrPerms, default)).Rows.Single(r => r.NodeId == tashkent.NodeId);
            Assert.Equal((4, 0), (full.Covered, full.Free));
            Assert.Equal([asked.Number, last.Number], full.Requests.Select(r => r.Number));
            var conflict = await Assert.ThrowsAsync<FieldConflictException>(() => service.RequestAsync(fixture.AdminId, HrPerms, tashkent.NodeId,
                new HrOrgVacancyRequestInput("ТП — Ташкент", 1, null, null, null, null, null), default));
            Assert.Contains($"№ {asked.Number}, № {last.Number}", conflict.Message);

            // Отклонённая заявка и закрытая вакансия освобождают ставки.
            await recruitment.RejectRequestAsync(hr, asked.Id, new DecisionInput("Сначала закроем Чирчик"), default);
            Assert.Equal(3, (await service.ListAsync(fixture.AdminId, HrPerms, default)).Rows.Single(r => r.NodeId == tashkent.NodeId).Free);
            await recruitment.SetVacancyStatusAsync(hr, approved.VacancyId!.Value, VacancyStatus.Closed, default);
            Assert.Equal(4, (await service.ListAsync(fixture.AdminId, HrPerms, default)).Rows.Single(r => r.NodeId == tashkent.NodeId).Free);

            // Узел без вакансий — заявка не нужна; руководитель другого отдела — не может.
            var pm1 = await db.HrOrgNodes.AsNoTracking().SingleAsync(n => n.Title == "PM 1");
            await Assert.ThrowsAsync<FieldConflictException>(() => service.RequestAsync(fixture.AdminId, HrPerms, pm1.Id,
                new HrOrgVacancyRequestInput("PM", 1, null, null, null, null, null), default));
            await db.WorkDepartmentHeads.Where(h => h.UserId == fixture.ViewerId).ExecuteDeleteAsync();
            db.WorkDepartmentHeads.Add(new WorkDepartmentHead { DepartmentId = production.Id, UserId = fixture.ViewerId });
            await db.SaveChangesAsync();
            Assert.Empty((await service.ListAsync(fixture.ViewerId, HeadPerms, default)).Rows);
            await Assert.ThrowsAsync<FieldForbiddenException>(() => service.RequestAsync(fixture.ViewerId, HeadPerms, tashkent.NodeId,
                new HrOrgVacancyRequestInput("ТП", 1, null, null, null, null, null), default));

            // Замена PM 1: пока HR не поставил +1 вакансию, в «Вакансиях оргструктуры» её нет; поставил — узел с закрытой заменой ставкой.
            var replace = await replacements.RequestNodeAsync(fixture.AdminId, HrPerms, pm1.Id, new HrReplacementRequestInput("Не держит регион", false), default);
            Assert.DoesNotContain((await service.ListAsync(fixture.AdminId, HrPerms, default)).Rows, r => r.NodeId == pm1.Id);
            await db.HrOrgNodes.Where(n => n.Id == pm1.Id).ExecuteUpdateAsync(u => u.SetProperty(n => n.Vacancies, 1));
            await recruitment.MarkOrgVacancyAddedAsync(replace.Id, default);
            var pmRow = (await service.ListAsync(fixture.AdminId, HrPerms, default)).Rows.Single(r => r.NodeId == pm1.Id);
            Assert.Equal((1, 1, 0, "Replacement", "Сотрудник 11"), (pmRow.Vacancies, pmRow.Covered, pmRow.Free, pmRow.Requests[0].Kind, pmRow.Requests[0].ReplacedName));
            await db.HrOrgNodes.Where(n => n.Id == pm1.Id).ExecuteUpdateAsync(u => u.SetProperty(n => n.Vacancies, 0));
        }
        finally
        {
            await db.WorkDepartmentHeads.Where(h => h.UserId == fixture.ViewerId).ExecuteDeleteAsync();
        }
    }
}

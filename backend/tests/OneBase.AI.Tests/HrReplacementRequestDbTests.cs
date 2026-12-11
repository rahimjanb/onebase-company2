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
/// «Заявки на замену» на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): руководитель выдвигает человека из оргструктуры
/// (заявка вида «замена» в отделе ветки), одна действующая заявка на человека, регион без СВР, отдельные списки «новые» и «замены», HR
/// одобряет с заполненной и сразу открытой вакансией, после закрытия вакансии можно подать снова, чужой отдел — отказ.
/// </summary>
public class HrReplacementRequestDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly IReadOnlySet<string> HrPerms = new HashSet<string> { Permissions.HrRead, Permissions.HrRecruitmentRead, Permissions.HrRecruitmentManage };

    [PostgresFact]
    public async Task Manager_nominates_hr_approves_with_an_open_vacancy_and_duplicates_are_refused()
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
        await db.HiringRequests.Where(r => r.Kind == HiringRequestKind.Replacement).ExecuteDeleteAsync();

        var replacements = sp.GetRequiredService<HrReplacementService>();
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var org = sp.GetRequiredService<HrOrgService>();
        var tree = await org.TreeAsync(await org.ContextAsync(fixture.AdminId, HrPerms, default), default);
        var all = Flatten(tree.Root).ToList();
        var pm1 = all.Single(n => n.Title == "PM 1");
        var chirchik = all.Single(n => n.Title == "Чирчик");
        var tashkent = all.Single(n => n.Title == "Ташкент город");

        // Руководитель отдела продаж выдвигает PM 1 (Сотрудник 11): заявка вида «замена» в отделе продаж, должность — роль узла.
        db.WorkDepartmentHeads.Add(new WorkDepartmentHead { DepartmentId = sales.Id, UserId = fixture.ViewerId });
        await db.SaveChangesAsync();
        try
        {
            var viewerPerms = new HashSet<string> { Permissions.FilesRead };
            await Assert.ThrowsAsync<FieldValidationException>(() => replacements.RequestNodeAsync(fixture.ViewerId, viewerPerms, pm1.Id, new HrReplacementRequestInput("", false), default));
            var made = await replacements.RequestNodeAsync(fixture.ViewerId, viewerPerms, pm1.Id, new HrReplacementRequestInput("Регион проседает третий месяц", false), default);
            var request = await db.HiringRequests.AsNoTracking().SingleAsync(r => r.Id == made.Id);
            Assert.Equal((HiringRequestKind.Replacement, "Сотрудник 11", pm1.Id, "manager", sales.Id, "PM 1"),
                (request.Kind, request.ReplacedName, request.OrgNodeId, request.Source, request.DepartmentId, request.Position));
            Assert.Contains("Регион проседает третий месяц", request.Reason);

            // Повторно — отказ: по человеку одна действующая заявка.
            var dup = await Assert.ThrowsAsync<FieldConflictException>(() =>
                replacements.RequestNodeAsync(fixture.ViewerId, viewerPerms, pm1.Id, new HrReplacementRequestInput("Ещё раз", false), default));
            Assert.Contains($"№ {request.Number}", dup.Message);

            // У региона без СВР заменять некого; СВР Ташкента — можно (должность «Супервайзер (СВР) — Ташкент город»).
            await Assert.ThrowsAsync<FieldValidationException>(() =>
                replacements.RequestNodeAsync(fixture.ViewerId, viewerPerms, chirchik.Id, new HrReplacementRequestInput("Нет результата", false), default));
            var svr = await replacements.RequestNodeAsync(fixture.AdminId, HrPerms, tashkent.Id, new HrReplacementRequestInput("Не держит команду", false), default);
            Assert.Equal("Супервайзер (СВР) — Ташкент город", (await db.HiringRequests.AsNoTracking().SingleAsync(r => r.Id == svr.Id)).Position);

            // Руководитель другого отдела за продажи не подаёт.
            db.WorkDepartmentHeads.RemoveRange(db.WorkDepartmentHeads.Where(h => h.UserId == fixture.ViewerId));
            db.WorkDepartmentHeads.Add(new WorkDepartmentHead { DepartmentId = production.Id, UserId = fixture.ViewerId });
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<FieldForbiddenException>(() =>
                replacements.RequestNodeAsync(fixture.ViewerId, viewerPerms, all.Single(n => n.Title == "PM 2").Id, new HrReplacementRequestInput("Причина", false), default));

            // Списки: замены — отдельно от заявок на новых сотрудников.
            var hr = await recruitment.ContextAsync(fixture.AdminId, HrPerms, default);
            Assert.DoesNotContain(await recruitment.RequestsAsync(hr, null, default, HiringRequestKind.New), r => r.Kind == "Replacement");
            var listed = await recruitment.RequestsAsync(hr, null, default, HiringRequestKind.Replacement);
            Assert.Equal(2, listed.Count);
            Assert.All(listed, r => Assert.Equal("Replacement", r.Kind));

            // HR одобряет: вакансия с полями HR, сразу открыта и связана с заявкой.
            var approved = await recruitment.ApproveWithVacancyAsync(hr, made.Id, new ApproveWithVacancyInput(
                new VacancyInput("Региональный менеджер — Ташкент", sales.Id, "Замена PM 1", "Опыт РМ от 2 лет", "Офис в Ташкенте", 12_000_000, 18_000_000,
                    "Ташкент", "full", 1, null), true, "Ищем быстро"), default);
            Assert.Equal("Approved", approved.Status);
            var vacancy = await db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == approved.VacancyId);
            Assert.Equal((VacancyStatus.Open, made.Id, "Региональный менеджер — Ташкент", "Ташкент", (decimal?)12_000_000, fixture.AdminId),
                (vacancy.Status, vacancy.HiringRequestId!.Value, vacancy.Title, vacancy.City, vacancy.SalaryFrom, vacancy.RecruiterId!.Value));
            Assert.Equal("Open", approved.VacancyStatus);

            // Пока вакансия не закрыта — новой заявки на того же человека нет; закрыли — можно снова.
            await Assert.ThrowsAsync<FieldConflictException>(() =>
                replacements.RequestNodeAsync(fixture.AdminId, HrPerms, pm1.Id, new HrReplacementRequestInput("Снова", false), default));
            await recruitment.SetVacancyStatusAsync(hr, vacancy.Id, VacancyStatus.Closed, default);
            var again = await replacements.RequestNodeAsync(fixture.AdminId, HrPerms, pm1.Id, new HrReplacementRequestInput("Новый PM не вышел", false), default);
            Assert.Equal("Submitted", again.Status);
        }
        finally
        {
            await db.WorkDepartmentHeads.Where(h => h.UserId == fixture.ViewerId).ExecuteDeleteAsync();
        }
    }

    private static IEnumerable<HrOrgNodeView> Flatten(IEnumerable<HrOrgNodeView> nodes) => nodes.SelectMany(n => Flatten(n.Children).Prepend(n));
}

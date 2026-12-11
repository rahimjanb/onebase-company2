using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OneBase.Api.Auth;
using OneBase.Application.Security;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Настройки → Интеграции → HR → HH.uz»: карточка интеграции (название, отдел, состояние). Сами настройки приложения, вход работодателя, загрузка
/// откликов, «Проверить доступ HH» и Quota Guard — <see cref="RecruitmentHhController"/> (api/hr/recruitment/hh). Открывают администратор интеграций
/// и HR с правом «Подбор персонала: управление»; связь вакансий HH с вакансиями OneBase — только HR.
/// </summary>
[ApiController]
[Authorize]
[Route("api/integrations/hh")]
public sealed class HhIntegrationController(HhService hh, OneBaseDbContext db) : ControllerBase
{
    public const string Code = "hh";

    public const string Department = "hr";

    public const string Name = "HH.uz";

    public const string Description = "Отклики на вакансии, поиск по базе резюме hh.uz и платные контакты — официальный API HeadHunter.";

    /// <summary>Подключение HH настраивают администратор интеграций и HR с правом «Подбор персонала: управление».</summary>
    public static bool CanConfigure(ClaimsPrincipal user) =>
        user.HasClaim(OneBaseClaims.Permission, Permissions.IntegrationsManage) || user.HasClaim(OneBaseClaims.Permission, Permissions.HrRecruitmentManage);

    [HttpGet]
    public async Task<IActionResult> Details(CancellationToken ct)
    {
        if (!CanConfigure(User))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "HH.uz настраивает администратор интеграций или HR (право «Подбор персонала: управление»)." });
        }

        var (status, dataAsOf) = await hh.IntegrationStatusAsync(ct);
        var department = await db.Departments.AsNoTracking().Where(d => d.Code == Department).Select(d => d.Name).FirstOrDefaultAsync(ct);
        return Ok(new
        {
            Code,
            Name,
            Description,
            DepartmentCode = Department,
            DepartmentName = department ?? "HR",
            Status = status,
            DataAsOf = dataAsOf,
            CanLinkVacancies = User.HasClaim(OneBaseClaims.Permission, Permissions.HrRecruitmentManage),
        });
    }
}

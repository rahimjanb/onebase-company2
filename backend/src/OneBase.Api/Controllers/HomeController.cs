using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Reports;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// Главная «Обзор»: каждый блок — отдельный запрос, чтобы медленный или недоступный раздел не задерживал остальные. Право на блок — право его
/// раздела; «Требует внимания» собирается из разделов, открытых пользователю.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/home")]
public sealed class HomeController(CrmService crm) : ControllerBase
{
    private IReadOnlySet<string> Granted => User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet();

    [HttpGet("attention")]
    public Task<HomeAttention> Attention(CancellationToken ct) => crm.HomeAttentionAsync(User.GetUserId(), Granted, ct);

    /// <summary>«Экспорт»: сводка по компании — Excel (format=xlsx) или PDF (format=pdf).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromServices] IReportWorkbookWriter excel, [FromServices] IReportPdfWriter pdf, [FromQuery] string format = "xlsx",
        CancellationToken ct = default)
    {
        var kind = format.Trim().ToLowerInvariant();
        if (kind is not ("xlsx" or "pdf"))
        {
            throw new FieldValidationException("Формат: xlsx или pdf.");
        }

        var report = await crm.HomeReportAsync(User.GetUserId(), Granted, ct);
        var name = $"company-summary-{crm.Today:yyyy-MM-dd}";
        return kind == "pdf"
            ? File(pdf.Write(report, DateTimeOffset.UtcNow), "application/pdf", $"{name}.pdf")
            : File(excel.Write(report, DateTimeOffset.UtcNow), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx");
    }

    [HttpGet("crm")]
    [HasPermission(Permissions.CrmUse)]
    public Task<HomeCrm> Crm(CancellationToken ct) => crm.HomeCrmAsync(ct);

    [HttpGet("money")]
    [HasPermission(Permissions.FinanceRead)]
    public Task<HomeMoney> Money(CancellationToken ct) => crm.HomeMoneyAsync(Granted.Contains(Permissions.CrmUse), ct);

    [HttpGet("trade")]
    [HasPermission(Permissions.CrmUse)]
    public Task<HomeTrade> Trade(CancellationToken ct) => crm.HomeTradeAsync(CrmService.Context(User.GetUserId(), Granted), ct);

    [HttpGet("goods")]
    [HasPermission(Permissions.GoodsRead)]
    public Task<HomeGoods> Goods(CancellationToken ct) => crm.HomeGoodsAsync(ct);

    [HttpGet("service")]
    [HasPermission(Permissions.ServiceUse)]
    public Task<HomeService> Service(CancellationToken ct) => crm.HomeServiceAsync(CrmService.ServiceContextOf(User.GetUserId(), Granted), ct);
}

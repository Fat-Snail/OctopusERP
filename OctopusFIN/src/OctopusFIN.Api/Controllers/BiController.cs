using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

/// <summary>
/// 角色化 BI 看板（docs/plans/FIN_SYSTEM_PLAN.md 第 3 节）。
/// 数据范围在服务端强制：业务员看板只按当前登录用户过滤，不接受前端传 salesRepId。
/// </summary>
[Authorize]
[ApiController]
[Route("api/bi")]
public class BiController(BiService svc, PaymentMovementService movement) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    /// <summary>当前用户的 FIN 角色（前端首页分流用）</summary>
    [HttpGet("role")]
    public async Task<IActionResult> Role()
    {
        var role = await svc.GetRoleAsync(UserId);
        return Ok(new { code = 200, msg = "ok", data = role });
    }

    /// <summary>总裁看板：经营全貌 + 多维下钻</summary>
    [HttpGet("ceo")]
    [RequirePermission(FinPermissions.BiCeo)]
    public async Task<IActionResult> Ceo([FromQuery] long? periodId, [FromQuery] long? organizationId)
    {
        var data = await svc.GetCeoAsync(periodId, organizationId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>业务员看板：仅本人业绩与回款（服务端强制，不接受传参）</summary>
    [HttpGet("sales")]
    [RequirePermission(FinPermissions.BiSales)]
    public async Task<IActionResult> Sales([FromQuery] long? periodId)
    {
        var data = await svc.GetSalesAsync(UserId, periodId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>
    /// 货款动向（YE-31）：定金 / 已结单 / 未收余额 + 本月/本季度/半年/上年成交量与回款。
    /// 数据范围服务端强制为当前登录用户（不接受前端传 salesRepId）。
    /// </summary>
    [HttpGet("payment-movement")]
    [RequirePermission(FinPermissions.BiSales)]
    public async Task<IActionResult> PaymentMovement()
    {
        var data = await movement.GetAsync(UserId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>会计看板：账务待办、平衡与异常预警</summary>
    [HttpGet("accountant")]
    [RequirePermission(FinPermissions.BiAccountant)]
    public async Task<IActionResult> Accountant([FromQuery] long? periodId)
    {
        var data = await svc.GetAccountantAsync(periodId);
        return Ok(new { code = 200, msg = "ok", data });
    }
}

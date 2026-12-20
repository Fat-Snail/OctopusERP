using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Filters;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

/// <summary>成本核算查询与重算（docs/plans/FIN_SYSTEM_PLAN.md 第 5 节）。</summary>
[Authorize]
[ApiController]
[Route("api/cost")]
public class CostController(CostService svc) : ControllerBase
{
    /// <summary>成本对象列表</summary>
    [HttpGet("objects")]
    [RequirePermission(FinPermissions.CostRead)]
    public async Task<IActionResult> Objects()
    {
        var data = await svc.GetObjectsAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>产品标准成本列表（含售价与毛利率）</summary>
    [HttpGet("products")]
    [RequirePermission(FinPermissions.CostRead)]
    public async Task<IActionResult> Products()
    {
        var data = await svc.GetProductCostsAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>成本项目明细（BOM 物料 / 工序 / 制造费用分摊）</summary>
    [HttpGet("products/{costId:long}/components")]
    [RequirePermission(FinPermissions.CostRead)]
    public async Task<IActionResult> Components(long costId)
    {
        var data = await svc.GetComponentsAsync(costId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>按契约口径重算产品成本（BOM 或采购价变更后刷新）</summary>
    [HttpPost("recalculate")]
    [RequirePermission(FinPermissions.CostManage)]
    [OperationLog("重算产品成本")]
    public async Task<IActionResult> Recalculate()
    {
        var (updated, error) = await svc.RecalculateAsync();
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = $"已重算 {updated} 款产品成本", data = new { updated } });
    }
}

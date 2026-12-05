using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/stats")]
public class StatsController(WmsStatsService svc, CrossBorderDashboardService dashboard) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var data = await svc.GetSummaryAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>CB-36 跨境工作台：在途头程/清关异常/库龄/履约时效/渠道库存五区块。</summary>
    [HttpGet("cross-border")]
    public async Task<IActionResult> CrossBorder()
    {
        var data = await dashboard.GetAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }
}

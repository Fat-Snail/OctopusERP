using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-26 申报要素与禁限运校验（下单/出库前调用）。</summary>
[Authorize]
[ApiController]
[Route("api/compliance")]
public class ComplianceController(ComplianceService svc) : ControllerBase
{
    [HttpGet("rules")]
    public async Task<IActionResult> Rules()
        => Ok(new { code = 200, msg = "ok", data = await svc.GetRulesAsync() });

    [HttpPost("rules")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> UpsertRule([FromBody] UpsertComplianceRuleRequest req)
    {
        var (data, error) = await svc.UpsertAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "规则已保存", data });
    }

    [HttpPost("validate")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Validate([FromBody] ComplianceCheckRequest req)
        => Ok(new { code = 200, msg = "ok", data = await svc.ValidateAsync(req) });
}

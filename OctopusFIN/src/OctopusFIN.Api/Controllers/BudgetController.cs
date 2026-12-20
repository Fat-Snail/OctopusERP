using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/budgets")]
public class BudgetController(BudgetService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("{periodId:long}")]
    [RequirePermission(FinPermissions.BudgetRead)]
    public async Task<IActionResult> Get(long periodId, CancellationToken ct)
    {
        var (data, error) = await svc.GetAsync(periodId, ct);
        if (error is not null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPut("{periodId:long}")]
    [RequirePermission(FinPermissions.BudgetManage)]
    public async Task<IActionResult> Set(long periodId, [FromBody] SetBudgetInput req, CancellationToken ct)
    {
        var (data, error) = await svc.SetAsync(periodId, req, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "预算已保存", data });
    }
}

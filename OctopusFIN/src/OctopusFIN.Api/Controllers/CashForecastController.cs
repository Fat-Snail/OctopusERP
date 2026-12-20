using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/cash-forecast")]
public class CashForecastController(CashForecastService svc) : ControllerBase
{
    [HttpGet]
    [RequirePermission(FinPermissions.ReportRead)]
    public async Task<IActionResult> Get([FromQuery] DateTime? asOf = null, [FromQuery] int days = 30, CancellationToken ct = default)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetAsync(asOf, days, ct) });
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-25 关税/增值税税率维护、预估与出库单写入。</summary>
[Authorize]
[ApiController]
[Route("api/tax")]
public class TaxController(TaxService svc) : ControllerBase
{
    [HttpGet("rates")]
    public async Task<IActionResult> Rates()
        => Ok(new { code = 200, msg = "ok", data = await svc.GetRatesAsync() });

    [HttpPost("rates")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> UpsertRate([FromBody] UpsertTaxRateRequest req)
    {
        var (data, error) = await svc.UpsertAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "税率已保存", data });
    }

    [HttpPost("quote")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Quote([FromBody] TaxQuoteRequest req)
    {
        var (data, error) = await svc.QuoteAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("quote/outbound/{outboundId:long}")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> QuoteOutbound(long outboundId)
    {
        var (data, error) = await svc.QuoteForOutboundAsync(outboundId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "税费预估已写入出库单", data });
    }
}

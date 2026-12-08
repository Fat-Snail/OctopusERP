using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-04 汇率维护、币种换算、双金额台账与 FIN 过账。</summary>
[Authorize]
[ApiController]
[Route("api/currency")]
public class CurrencyController(CurrencyService svc) : ControllerBase
{
    [HttpGet("rates")]
    public async Task<IActionResult> Rates()
        => Ok(new { code = 200, msg = "ok", data = await svc.GetRatesAsync() });

    [HttpPost("rates")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> UpsertRate([FromBody] UpsertRateRequest req)
    {
        var (data, error) = await svc.UpsertAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "汇率已保存", data });
    }

    [HttpPost("convert")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Convert([FromBody] ConvertRequest req)
    {
        var (amount, rate, error) = await svc.ConvertAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = new { amount, rate, from = req.From, to = req.To } });
    }

    [HttpPost("amounts")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Record([FromBody] RecordAmountRequest req)
    {
        var (data, error) = await svc.RecordAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "双金额已登记", data });
    }

    [HttpGet("amounts")]
    public async Task<IActionResult> Amounts([FromQuery] string? refType, [FromQuery] string? refNo)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetAmountsAsync(refType, refNo) });

    [HttpPut("amounts/{amountId:long}/post")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Post(long amountId, [FromBody] PostVoucherRequest req)
    {
        var (data, error) = await svc.PostToFinAsync(amountId, req.VoucherNo);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已过账", data });
    }
}

public record PostVoucherRequest(string VoucherNo);

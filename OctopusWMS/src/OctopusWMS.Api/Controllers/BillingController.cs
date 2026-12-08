using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-33 仓储计费引擎：费率、计费事件、账单与过账。</summary>
[Authorize]
[ApiController]
[Route("api/billing")]
public class BillingController(BillingService svc) : ControllerBase
{
    [HttpGet("rules")]
    public async Task<IActionResult> Rules([FromQuery] long? ownerId, [FromQuery] string? feeType)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetRulesAsync(ownerId, feeType) });

    [HttpPost("rules")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> UpsertRule([FromBody] WmsBillingRule req)
    {
        var (data, error) = await svc.UpsertRuleAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "规则已保存", data });
    }

    [HttpPost("calculate/storage")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> CalcStorage([FromBody] StorageCalcRequest req)
        => Result(await svc.CalculateStorageAsync(req.OwnerId, req.From, req.To), "仓租已登记");

    [HttpPost("calculate/outbound/{outboundId:long}")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> CalcOutbound(long outboundId)
        => Result(await svc.CalculateOutboundAsync(outboundId), "出库操作费已登记");

    [HttpPost("calculate/labeling/{orderId:long}")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> CalcLabeling(long orderId)
        => Result(await svc.CalculateLabelingAsync(orderId), "贴标费已登记");

    [HttpPost("calculate/first-mile/{shipmentId:long}")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> CalcFirstMile(long shipmentId)
        => Result(await svc.CalculateFirstMileAsync(shipmentId), "头程运费已登记");

    [HttpGet("charge-events")]
    public async Task<IActionResult> ChargeEvents([FromQuery] string? feeType)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetUnbilledAsync(feeType) });

    [HttpPost("bills")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> GenerateBill([FromBody] GenerateBillRequest req)
        => Result(await svc.GenerateBillAsync(req.OwnerId, req.BillNo, req.From, req.To), "账单已生成");

    [HttpGet("bills")]
    public async Task<IActionResult> Bills([FromQuery] long? ownerId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetBillsAsync(ownerId, status) });

    [HttpPost("bills/{billId:long}/post")]
    [RequirePermission(WmsPermissions.BillingManage)]
    public async Task<IActionResult> PostBill(long billId, [FromBody] PostBillRequest req)
        => Result(await svc.PostBillAsync(billId, req.VoucherNo), "账单已过账");

    private IActionResult Result((WmsChargeEvent? Ev, string? Error) r, string okMsg)
        => r.Error is not null
            ? Ok(new { code = 400, msg = r.Error, data = (object?)null })
            : Ok(new { code = 200, msg = okMsg, data = r.Ev });
    private IActionResult Result((WmsBillingBill? Bill, string? Error) r, string okMsg)
        => r.Error is not null
            ? Ok(new { code = 400, msg = r.Error, data = (object?)null })
            : Ok(new { code = 200, msg = okMsg, data = r.Bill });
}

public record StorageCalcRequest(long? OwnerId, DateTime From, DateTime To);
public record GenerateBillRequest(long? OwnerId, string BillNo, DateTime From, DateTime To);
public record PostBillRequest(string VoucherNo);

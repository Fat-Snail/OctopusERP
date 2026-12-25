using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Linking;
using OctopusWMS.Api.Filters;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/outbound")]
public class OutboundController(
    OutboundService svc,
    OutboundInterceptService interceptSvc,
    OutboundCustomsInfoService customsInfoSvc,
    WmsDbContext db) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    /// <summary>
    /// 阶段 2：读取出库单跨境信息（外挂表优先、主表回退）。
    /// 独立端点，不改现有详情契约；后续前端可迁到此端点，最终移除主表跨境字段。
    /// </summary>
    [HttpGet("{id}/customs-info")]
    public async Task<IActionResult> GetCustomsInfo(long id)
    {
        var data = await customsInfoSvc.GetAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "出库单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? keyword,
        [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20, [FromQuery] string? rules = null)
    {
        var data = await svc.GetListAsync(status, pageNum, pageSize, keyword, rules);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "出库单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>
    /// P2：出库单反查 OMS 订单摘要。使用出库单上已同步的业务键（OmsOrderId / PlatformOrderNo），
    /// 不引入反向 HTTP 调用；WMS 无法拿到买家/金额等 OMS 主数据，因此返回链接让前端跳转查看。
    /// </summary>
    [HttpGet("{id}/oms-order")]
    public async Task<IActionResult> GetOmsOrder(long id)
    {
        var outbound = await db.OutboundOrders.FirstOrDefaultAsync(x => x.OutboundId == id);
        if (outbound is null) return Ok(new { code = 404, msg = "出库单不存在", data = (object?)null });
        // 阶段 2 收尾：目的国从外挂服务读取（外挂优先、回退主表）
        var customs = await customsInfoSvc.GetAsync(id);

        var links = new List<RelatedLink>();
        if (outbound.OmsOrderId.HasValue)
            links.Add(new RelatedLink("OMS", "order", outbound.OmsOrderId.ToString(),
                $"OMS 订单 {outbound.OmsOrderId}", SystemUrls.Order(outbound.OmsOrderId.Value)));
        if (!string.IsNullOrWhiteSpace(outbound.PlatformOrderNo))
            links.Add(new RelatedLink("OMS", "platform-order", outbound.PlatformOrderNo,
                $"平台订单 {outbound.PlatformOrderNo}", null));

        var data = new
        {
            outboundId = outbound.OutboundId,
            outboundCode = outbound.OutboundCode,
            omsOrderId = outbound.OmsOrderId,
            platformOrderNo = outbound.PlatformOrderNo,
            recipient = outbound.Recipient,
            destinationCountry = customs?.DestinationCountry,
            status = outbound.Status,
            holdStatus = outbound.HoldStatus,
            hasLinkedOrder = outbound.OmsOrderId.HasValue || !string.IsNullOrWhiteSpace(outbound.PlatformOrderNo),
            links,
        };
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("创建出库单")]
    public async Task<IActionResult> Create([FromBody] WmsOutboundOrder req)
    {
        var data = await svc.CreateAsync(req, UserId);
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id}/ship")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("出库发货")]
    public async Task<IActionResult> Ship(long id)
    {
        // CB-20：跨境单缺申报档案时给出明确原因，不静默扣库存。
        var (ok, error, _) = await svc.ValidateDeclarationAsync(id);
        if (!ok) return Ok(new { code = 400, msg = $"申报信息不完整，禁止出库：{error}", data = (object?)null });
        var (data, shipError) = await svc.ShipAsync(id);
        if (shipError is not null || data is null)
            return Ok(new { code = 400, msg = shipError ?? "操作失败（单据不存在或状态非待出库）", data = (object?)null });
        return Ok(new { code = 200, msg = "出库成功", data });
    }

    [HttpGet("{id}/declaration")]
    public async Task<IActionResult> Declaration(long id)
    {
        var (ok, error, snapshot) = await svc.ValidateDeclarationAsync(id);
        if (!ok) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = snapshot });
    }

    [HttpPut("{id}/pack")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("打包称重")]
    public async Task<IActionResult> Pack(long id, [FromBody] PackRequest req)
    {
        var (data, error) = await svc.PackAsync(id, req.WeightKg, req.VolumeM3, req.ParcelCount);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "打包称重完成", data });
    }

    [HttpGet("{id}/parcels")]
    public async Task<IActionResult> Parcels(long id)
    {
        var data = await svc.GetParcelsAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "出库单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    // ── CB-24 出库前拦截 / 合拆单 ──────────────────────────────
    [HttpPut("{id}/hold")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("拦截出库单")]
    public async Task<IActionResult> Hold(long id, [FromBody] ReasonRequest req)
        => InterceptResult(await interceptSvc.HoldAsync(id, req.Reason, UserId), "已拦截");

    [HttpPut("{id}/release")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("解除出库拦截")]
    public async Task<IActionResult> Release(long id)
        => InterceptResult(await interceptSvc.ReleaseAsync(id, UserId), "已解除拦截");

    [HttpPut("{id}/cancel")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("取消出库单")]
    public async Task<IActionResult> Cancel(long id, [FromBody] ReasonRequest req)
        => InterceptResult(await interceptSvc.CancelAsync(id, req.Reason, UserId), "已取消");

    [HttpPut("{id}/change-address")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("出库改址")]
    public async Task<IActionResult> ChangeAddress(long id, [FromBody] AddressRequest req)
        => InterceptResult(await interceptSvc.ChangeAddressAsync(id, req.Address, UserId), "已改址");

    [HttpPost("merge")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("合单")]
    public async Task<IActionResult> Merge([FromBody] MergeRequest req)
    {
        var (data, error) = await interceptSvc.MergeAsync(req.Ids, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已合单", data });
    }

    [HttpPost("{id}/split")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    [OperationLog("拆单")]
    public async Task<IActionResult> Split(long id)
    {
        var (data, error) = await interceptSvc.SplitAsync(id, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已拆单", data });
    }

    [HttpGet("{id}/intercepts")]
    public async Task<IActionResult> Intercepts(long id)
        => Ok(new { code = 200, msg = "ok", data = await interceptSvc.GetInterceptsAsync(id) });

    private IActionResult InterceptResult((WmsOutboundOrder? Order, string? Error) r, string okMsg)
        => r.Error is not null
            ? Ok(new { code = 400, msg = r.Error, data = (object?)null })
            : Ok(new { code = 200, msg = okMsg, data = r.Order });
}

public record ReasonRequest(string Reason);
public record AddressRequest(string Address);
public record MergeRequest(long[] Ids);

public record PackRequest(decimal WeightKg, decimal VolumeM3, int ParcelCount = 1);

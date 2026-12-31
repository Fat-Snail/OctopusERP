using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCommon.Linking;
using OctopusOMS.Api.Filters;
using OctopusOMS.Api.Persistence;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/order")]
public class OrderController(OrderService svc, OmsPermissionService perm,
    FulfillmentEnrichmentService enrichment, OrderSplitMergeService splitMerge) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    /// <summary>服务端强制的订单创建人范围；null 表示不限，空集合表示无可见订单。</summary>
    private Task<IReadOnlyList<long>?> ScopeAsync() => perm.ScopedUserIdsAsync();

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? shopId, [FromQuery] string? status,
        [FromQuery] string? keyword, [FromQuery] long? channelId,
        [FromQuery] DateTime? dateFrom, [FromQuery] DateTime? dateTo,
        [FromQuery] string? orderType, [FromQuery] long? createdBy,
        [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? rules = null,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null, [FromQuery] string? sortPreset = null)
    {
        var (rows, total) = await svc.GetListAsync(shopId, status, pageNum, pageSize,
            keyword, channelId, dateFrom, dateTo, orderType, createdBy, await ScopeAsync(), rules,
            sortBy, sortDir, sortPreset);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    /// <summary>调整订单履约截止时间（传 null 清空）；「最近/最晚到期」组合排序依赖该字段。</summary>
    [HttpPut("{id:long}/fulfillment-due")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("调整履约截止时间")]
    public async Task<IActionResult> UpdateFulfillmentDue(long id, [FromBody] FulfillmentDueRequest req)
    {
        if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await svc.UpdateFulfillmentDueAsync(id, req.DueAt);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已更新履约截止时间", data });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data == null || !InScope(data, await ScopeAsync())) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>越权判定：有数据范围时只允许本人订单，防业务员凭 ID 探测/操作他人订单。</summary>
    private static bool InScope(OmsOrder order, IReadOnlyList<long>? scope)
    {
        return scope is null || scope.Contains(order.CreatedBy);
    }

    /// <summary>写操作前置校验：订单不存在或超出本人数据范围时返回 404。</summary>
    private async Task<bool> CanOperateAsync(long id)
    {
        var scope = await ScopeAsync();
        if (scope is null) return true; // 全局管理员全量，省一次查询
        if (scope.Count == 0) return false;
        var order = await svc.GetByIdAsync(id);
        return order is not null && scope.Contains(order.CreatedBy);
    }

    /// <summary>
    /// P2：订单履约聚合。数据来自订单实体已同步的 WMS 回写字段，
    /// 不引入跨系统 HTTP 调用，避免 WMS 不可达时拖慢订单页。
    /// </summary>
    [HttpGet("{id:long}/fulfillment")]
    public async Task<IActionResult> GetFulfillment(long id)
    {
        var order = await svc.GetByIdAsync(id);
        if (order is null || !InScope(order, await ScopeAsync())) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });

        var links = new List<RelatedLink>();
        if (order.WmsOutboundOrderId.HasValue)
            links.Add(new RelatedLink("WMS", "outbound", order.WmsOutboundOrderId.ToString(),
                $"出库单 {order.WmsOutboundOrderId}", SystemUrls.Outbound(order.WmsOutboundOrderId.Value)));
        if (!string.IsNullOrWhiteSpace(order.PlatformOrderNo))
            links.Add(new RelatedLink("OMS", "platform-order", order.PlatformOrderNo,
                $"平台订单 {order.PlatformOrderNo}", null));

        var data = new
        {
            orderId = order.OrderId,
            platformOrderNo = order.PlatformOrderNo ?? order.ExternalOrderNo,
            wmsOutboundOrderId = order.WmsOutboundOrderId,
            carrier = order.Carrier,
            trackingNo = order.TrackingNo,
            trackingStatus = order.TrackingStatus,
            shippedAt = order.ShippedAt,
            hasFulfillment = order.WmsOutboundOrderId.HasValue || !string.IsNullOrWhiteSpace(order.TrackingNo),
            links,
        };
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>
    /// YE-28 履约详情：在履约信息之上叠加 WMS 物料齐套 + MES 排产时间轴。
    /// 权限：沿用订单数据范围（业务员仅本人订单）；任一跨系统不可达即降级，不影响基础履约字段。
    /// </summary>
    [HttpGet("{id:long}/fulfillment-detail")]
    public async Task<IActionResult> GetFulfillmentDetail(long id)
    {
        var order = await svc.GetByIdAsync(id);
        if (order is null || !InScope(order, await ScopeAsync())) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });

        var detail = await enrichment.BuildAsync(order, HttpContext.RequestAborted);
        return Ok(new { code = 200, msg = "ok", data = new { fulfillment = new
        {
            orderId = order.OrderId,
            platformOrderNo = order.PlatformOrderNo ?? order.ExternalOrderNo,
            wmsOutboundOrderId = order.WmsOutboundOrderId,
            carrier = order.Carrier,
            trackingNo = order.TrackingNo,
            trackingStatus = order.TrackingStatus,
            shippedAt = order.ShippedAt,
            hasFulfillment = order.WmsOutboundOrderId.HasValue || !string.IsNullOrWhiteSpace(order.TrackingNo),
        }, detail.Lines, detail.Overall } });
    }

    [HttpPost]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("创建订单")]
    public async Task<IActionResult> Create([FromBody] CreateOrderInput req)
    {
        var (data, error) = await svc.CreateAsync(req, UserId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data });
    }

    [HttpPut("{id:long}/pay")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("订单支付")]
    public async Task<IActionResult> Pay(long id, [FromBody] PayRequest req)
    {
        if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await svc.MarkPaidAsync(id, req.Amount);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已支付", data });
    }

    [HttpPut("{id:long}/push-wms")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("下推 WMS")]
    public async Task<IActionResult> PushWms(long id)
    {
        if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await svc.PushToWmsAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已下推", data });
    }

    [HttpPut("{id:long}/activate-presale")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("预售转正式")]
    public async Task<IActionResult> ActivatePresale(long id)
    {
        if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await svc.ActivatePresaleAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "预售已激活", data });
    }

    [HttpPut("{id:long}/cancel")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("取消订单")]
    public async Task<IActionResult> Cancel(long id, [FromBody] CancelRequest req)
    {
        if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await svc.CancelAsync(id, req.Reason ?? "");
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已取消", data });
    }

    /// <summary>人工合单：把多张同上下文订单的明细并入主单，源单作废并写血缘。</summary>
    [HttpPost("merge")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("订单合单")]
    public async Task<IActionResult> Merge([FromBody] MergeOrderInput req)
    {
        foreach (var id in req.OrderIds ?? [])
            if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await splitMerge.MergeAsync(req, UserId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已合单", data });
    }

    /// <summary>人工拆单：按整条明细重新归组生成子单，原单作废并写血缘。</summary>
    [HttpPost("{id:long}/split")]
    [RequirePermission(OmsPermissions.OrderManage)]
    [OperationLog("订单拆单")]
    public async Task<IActionResult> Split(long id, [FromBody] SplitOrderInput req)
    {
        if (!await CanOperateAsync(id)) return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        var (data, error) = await splitMerge.SplitAsync(id, req, UserId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已拆单", data });
    }

    /// <summary>血缘追溯：列出涉及该订单的所有拆合单操作与守恒快照。</summary>
    [HttpGet("{id:long}/lineage")]
    public async Task<IActionResult> GetLineage(long id)
    {
        var order = await svc.GetByIdAsync(id);
        if (order is null || !InScope(order, await ScopeAsync()))
            return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = await splitMerge.GetLineageAsync(id) });
    }

    /// <summary>合单候选：同店铺/买家/地址/仓/币种/状态的可合并订单。</summary>
    [HttpGet("{id:long}/merge-candidates")]
    public async Task<IActionResult> GetMergeCandidates(long id)
    {
        var order = await svc.GetByIdAsync(id);
        if (order is null || !InScope(order, await ScopeAsync()))
            return Ok(new { code = 404, msg = "订单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = await splitMerge.GetMergeCandidatesAsync(id) });
    }
}

public record PayRequest(decimal Amount);
public record CancelRequest(string? Reason);
public record FulfillmentDueRequest(DateTime? DueAt);

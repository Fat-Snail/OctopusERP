using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Filters;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/catalog")]
public class CatalogController(CatalogService svc) : ControllerBase
{
    [HttpGet("channels")]
    public async Task<IActionResult> Channels()
    {
        var data = await svc.GetChannelsAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("shops")]
    public async Task<IActionResult> Shops([FromQuery] long? channelId)
    {
        var data = await svc.GetShopsAsync(channelId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("sku-mappings")]
    public async Task<IActionResult> Mappings([FromQuery] long? channelId)
    {
        var data = await svc.GetMappingsAsync(channelId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("sku-mappings")]
    [RequirePermission(OmsPermissions.CatalogManage)]
    [OperationLog("创建 SKU 映射")]
    public async Task<IActionResult> CreateMapping([FromBody] CreateMappingRequest req)
    {
        var (data, error) = await svc.CreateMappingAsync(req.ChannelId, req.ChannelSkuCode, req.PlmProductId, req.Note);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data });
    }
}

[Authorize]
[ApiController]
[Route("api/after-sale")]
public class AfterSaleController(
    AfterSaleService svc, AfterSaleWebhookService webhook, AfterSaleFinanceClient finance) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? type)
    {
        var data = await svc.GetListAsync(status, type);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var row = await svc.GetAsync(id);
        if (row == null) return Ok(new { code = 404, msg = "售后单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = row });
    }

    [HttpGet("{id:long}/audit")]
    public async Task<IActionResult> Audit(long id)
    {
        var rows = await svc.AuditAsync(id);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpPost]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    [OperationLog("发起售后")]
    public async Task<IActionResult> Create([FromBody] CreateAfterSaleRequest req)
    {
        var items = req.Items?.Select(i => new AfterSaleItemInput(i.ChannelSkuCode, i.Quantity, i.Amount)).ToList();
        var (data, error) = await svc.CreateAsync(req.OrderId, req.Type, req.Amount, req.Reason ?? "", req.Note, UserId, items);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data });
    }

    [HttpPut("{id:long}/approve")]
    [RequirePermission(OmsPermissions.RefundApprove)]
    [OperationLog("批准售后")]
    public async Task<IActionResult> Approve(long id, [FromBody] ApproveAfterSaleRequest req)
    {
        var (data, error) = await svc.ApproveAsync(id, req.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已批准", data });
    }

    [HttpPut("{id:long}/reject")]
    [RequirePermission(OmsPermissions.RefundApprove)]
    [OperationLog("驳回售后")]
    public async Task<IActionResult> Reject(long id, [FromBody] ApproveAfterSaleRequest req)
    {
        var (data, error) = await svc.RejectAsync(id, req.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已驳回", data });
    }

    [HttpPut("{id:long}/process")]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    [OperationLog("开始处理售后")]
    public async Task<IActionResult> Process(long id, [FromBody] ApproveAfterSaleRequest? req)
    {
        var (data, error) = await svc.StartProcessingAsync(id, req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已开始处理", data });
    }

    [HttpPut("{id:long}/cancel")]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    [OperationLog("取消售后")]
    public async Task<IActionResult> Cancel(long id, [FromBody] ApproveAfterSaleRequest? req)
    {
        var (data, error) = await svc.CancelAsync(id, req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已取消", data });
    }

    /// <summary>CB-29：退货入库后进入 receiving，登记 WMS RMA 单号。</summary>
    [HttpPut("{id:long}/receiving")]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    [OperationLog("退货已入库")]
    public async Task<IActionResult> Receiving(long id, [FromBody] ReceivingAfterSaleRequest? req)
    {
        var (data, error) = await svc.MarkReceivingAsync(id, req?.RmaNo, req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已登记退货入库", data });
    }

    /// <summary>CB-29：换货换出后进入 replaced，登记 WMS 出库单号。</summary>
    [HttpPut("{id:long}/replaced")]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    [OperationLog("换货已换出")]
    public async Task<IActionResult> Replaced(long id, [FromBody] CompleteAfterSaleRequest? req)
    {
        var (data, error) = await svc.MarkReplacedAsync(id, req?.WmsOutboundOrderId, req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已登记换出", data });
    }

    [HttpPut("{id:long}/complete")]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    [OperationLog("完成售后")]
    public async Task<IActionResult> Complete(long id, [FromBody] CompleteAfterSaleRequest? req)
    {
        var (data, error) = await svc.CompleteAsync(id, req?.FinanceVoucherNo, req?.WmsOutboundOrderId,
            req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        // CB-32：售后完成事件推送 WMS 联动库存（未配置地址时落 skipped 事件，不阻断主流程）
        if (data != null) await webhook.PushAsync(data);
        if (data != null && string.IsNullOrWhiteSpace(data.FinanceVoucherNo)
            && data.AfterSaleType is "refund" or "return" && data.Amount > 0)
        {
            var (voucherNo, _) = await finance.PostRefundAsync(data);
            if (voucherNo is not null)
            {
                await svc.SetFinanceVoucherAsync(data.AfterSaleId, voucherNo);
                data.FinanceVoucherNo = voucherNo;
            }
            // 财务失败不回滚已完成的实物售后；可稍后调用 sync-finance 重试财务入账。
        }
        return Ok(new { code = 200, msg = "已完成", data });
    }

    /// <summary>售后完成后财务凭证未生成的补偿入口；按售后单号幂等。</summary>
    [HttpPost("{id:long}/sync-finance")]
    [RequirePermission(OmsPermissions.AfterSaleManage)]
    public async Task<IActionResult> SyncFinance(long id)
    {
        var data = await svc.GetAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "售后单不存在", data = (object?)null });
        if (data.Status != "completed") return Ok(new { code = 400, msg = "仅已完成售后可同步财务", data = (object?)null });
        if (!string.IsNullOrWhiteSpace(data.FinanceVoucherNo))
            return Ok(new { code = 200, msg = "财务凭证已同步", data });
        var (voucherNo, error) = await finance.PostRefundAsync(data);
        if (voucherNo is null) return Ok(new { code = 400, msg = error ?? "无需生成退款凭证", data = (object?)null });
        await svc.SetFinanceVoucherAsync(id, voucherNo);
        data.FinanceVoucherNo = voucherNo;
        return Ok(new { code = 200, msg = "财务凭证已回写", data });
    }

    /// <summary>CB-32 售后联动回执列表。</summary>
    [HttpGet("webhooks")]
    public async Task<IActionResult> Webhooks()
        => Ok(new { code = 200, msg = "ok", data = await webhook.GetEventsAsync() });
}

public record CreateMappingRequest(long ChannelId, string ChannelSkuCode, long PlmProductId, string? Note);
public record CreateAfterSaleRequest(long OrderId, string Type, decimal Amount, string? Reason, string? Note,
    List<AfterSaleItemRequest>? Items = null);
public record AfterSaleItemRequest(string ChannelSkuCode, decimal Quantity, decimal Amount = 0);
public record ApproveAfterSaleRequest(string? Note);
public record CompleteAfterSaleRequest(string? FinanceVoucherNo, long? WmsOutboundOrderId, string? Note);
public record ReceivingAfterSaleRequest(string? RmaNo, string? Note);

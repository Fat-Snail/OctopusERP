using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
public class AfterSaleController(AfterSaleService svc) : ControllerBase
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
    [OperationLog("发起售后")]
    public async Task<IActionResult> Create([FromBody] CreateAfterSaleRequest req)
    {
        var items = req.Items?.Select(i => new AfterSaleItemInput(i.ChannelSkuCode, i.Quantity, i.Amount)).ToList();
        var (data, error) = await svc.CreateAsync(req.OrderId, req.Type, req.Amount, req.Reason ?? "", req.Note, UserId, items);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data });
    }

    [HttpPut("{id:long}/approve")]
    [OperationLog("批准售后")]
    public async Task<IActionResult> Approve(long id, [FromBody] ApproveAfterSaleRequest req)
    {
        var (data, error) = await svc.ApproveAsync(id, req.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已批准", data });
    }

    [HttpPut("{id:long}/reject")]
    [OperationLog("驳回售后")]
    public async Task<IActionResult> Reject(long id, [FromBody] ApproveAfterSaleRequest req)
    {
        var (data, error) = await svc.RejectAsync(id, req.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已驳回", data });
    }

    [HttpPut("{id:long}/process")]
    [OperationLog("开始处理售后")]
    public async Task<IActionResult> Process(long id, [FromBody] ApproveAfterSaleRequest? req)
    {
        var (data, error) = await svc.StartProcessingAsync(id, req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已开始处理", data });
    }

    [HttpPut("{id:long}/cancel")]
    [OperationLog("取消售后")]
    public async Task<IActionResult> Cancel(long id, [FromBody] ApproveAfterSaleRequest? req)
    {
        var (data, error) = await svc.CancelAsync(id, req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已取消", data });
    }

    [HttpPut("{id:long}/complete")]
    [OperationLog("完成售后")]
    public async Task<IActionResult> Complete(long id, [FromBody] CompleteAfterSaleRequest? req)
    {
        var (data, error) = await svc.CompleteAsync(id, req?.FinanceVoucherNo, req?.WmsOutboundOrderId,
            req?.Note, User.Identity?.Name);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已完成", data });
    }
}

public record CreateMappingRequest(long ChannelId, string ChannelSkuCode, long PlmProductId, string? Note);
public record CreateAfterSaleRequest(long OrderId, string Type, decimal Amount, string? Reason, string? Note,
    List<AfterSaleItemRequest>? Items = null);
public record AfterSaleItemRequest(string ChannelSkuCode, decimal Quantity, decimal Amount = 0);
public record ApproveAfterSaleRequest(string? Note);
public record CompleteAfterSaleRequest(string? FinanceVoucherNo, long? WmsOutboundOrderId, string? Note);

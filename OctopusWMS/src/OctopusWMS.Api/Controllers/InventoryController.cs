using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/inventory")]
public class InventoryController(InventoryService svc, CrossBorderStockService crossBorderSvc) : ControllerBase
{
    /// <summary>CB-13 多仓统一库存视图（在途单列，不进可售）。</summary>
    [HttpGet("cross-border-view")]
    public async Task<IActionResult> CrossBorderView(
        [FromQuery] string? countryCode, [FromQuery] string? warehouseType,
        [FromQuery] string? stockType, [FromQuery] string? keyword)
    {
        var data = await crossBorderSvc.GetViewAsync(countryCode, warehouseType, stockType, keyword);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? warehouseId, [FromQuery] string? keyword, [FromQuery] string? stockType, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20)
    {
        var data = await svc.GetListAsync(warehouseId, keyword, pageNum, pageSize, stockType);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var data = await svc.GetSummaryAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("low-stock")]
    public async Task<IActionResult> LowStock()
    {
        var data = await svc.GetLowStockAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPut("{id}/adjust")]
    public async Task<IActionResult> Adjust(long id, [FromBody] AdjustRequest req)
    {
        var data = await svc.AdjustAsync(id, req.Delta, req.Reason ?? "手动调整");
        if (data is null) return Ok(new { code = 404, msg = "库存记录不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "调整成功", data });
    }

    /// <summary>CB-14：冻结 / 解冻库存占用量</summary>
    [HttpPut("{id}/freeze")]
    public async Task<IActionResult> Freeze(long id, [FromBody] FreezeRequest req)
    {
        var data = await svc.FreezeAsync(id, req.LockedQty);
        if (data is null) return Ok(new { code = 400, msg = "冻结量必须在 0 与库存量之间", data = (object?)null });
        return Ok(new { code = 200, msg = "冻结状态已更新", data });
    }

    /// <summary>批量查询多个 PlmProductId 的跨仓库存汇总（供 PLM 列表页拉取 totalStock）</summary>
    [HttpPost("by-products")]
    [AllowAnonymous]
    public async Task<IActionResult> GetByProducts([FromBody] ByProductsRequest req)
    {
        var data = await svc.GetByProductsAsync(req.ProductIds ?? Array.Empty<long>());
        return Ok(new { code = 200, msg = "ok", data });
    }
}

public record AdjustRequest(decimal Delta, string? Reason);
public record FreezeRequest(decimal LockedQty);
public record ByProductsRequest(long[] ProductIds);

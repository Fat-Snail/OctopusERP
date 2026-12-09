using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Filters;
using OctopusOMS.Api.Persistence;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>FR-05/FR-06 库存分配规则、库存账、WMS 反向同步与渠道库存回写入口。</summary>
[Authorize]
[ApiController]
[Route("api/inventory")]
public class InventoryController(
    OmsDbContext db,
    InventoryRuleService rules,
    InventorySyncService sync,
    InventorySyncRetryCoordinator retryCoordinator) : ControllerBase
{
    private string? Operator =>
        User.FindFirst("sub")?.Value ?? User.Identity?.Name;

    // ── 规则配置 ──────────────────────────────────────────────────────
    [HttpGet("rules")]
    public async Task<IActionResult> ListRules([FromQuery] long? shopId, [FromQuery] string? ruleType,
        [FromQuery] bool? isActive)
    {
        var rows = await rules.ListAsync(shopId, ruleType, isActive);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpGet("rules/{id:long}")]
    public async Task<IActionResult> GetRule(long id)
    {
        var rule = await rules.GetAsync(id);
        if (rule == null) return Ok(new { code = 404, msg = "规则不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = rule });
    }

    [HttpPost("rules")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("创建库存规则")]
    public async Task<IActionResult> CreateRule([FromBody] InventoryRuleInput req)
    {
        var (rule, error) = await rules.CreateAsync(req, Operator);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data = rule });
    }

    [HttpPut("rules/{id:long}")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("更新库存规则")]
    public async Task<IActionResult> UpdateRule(long id, [FromBody] InventoryRuleInput req)
    {
        var (rule, error) = await rules.UpdateAsync(id, req, Operator);
        if (error != null) return Ok(new { code = error == "规则不存在" ? 404 : 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已更新", data = rule });
    }

    [HttpDelete("rules/{id:long}")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("删除库存规则")]
    public async Task<IActionResult> DeleteRule(long id)
    {
        var deleted = await rules.DeleteAsync(id, Operator);
        if (!deleted) return Ok(new { code = 404, msg = "规则不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "已删除", data = true });
    }

    [HttpGet("rules/{id:long}/audit")]
    public async Task<IActionResult> Audit(long id)
    {
        var rows = await rules.AuditAsync(id);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    // ── 库存账 ────────────────────────────────────────────────────────
    [HttpGet("stocks")]
    public async Task<IActionResult> Stocks([FromQuery] string? skuCode)
    {
        var rows = await rules.GetStocksAsync(skuCode);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpPost("stocks")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("更新库存账")]
    public async Task<IActionResult> UpsertStock([FromBody] InventoryStockInput req)
    {
        var (ok, message) = await rules.UpsertStockAsync(req, Operator);
        return Ok(new { code = ok ? 200 : 400, msg = message, data = ok });
    }

    // ── WMS 反向同步 / 渠道回写 ────────────────────────────────────────
    [HttpPost("wms/apply")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("WMS 库存回写")]
    public async Task<IActionResult> ApplyWms([FromBody] WmsStockInput req)
    {
        var (ok, message) = await sync.ApplyWmsStockAsync(
            req.ChannelSkuCode, req.WarehouseCode, req.AvailableQty, req.PlmProductId);
        return Ok(new { code = ok ? 200 : 400, msg = message, data = ok });
    }

    /// <summary>CB-17：WMS 按 PLM 商品 + 仓推送可售库存，OMS 展开到全部渠道 SKU 覆盖更新（防超卖）。</summary>
    [HttpPost("wms/apply-plm")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("WMS 多渠道库存共享")]
    public async Task<IActionResult> ApplyWmsByPlm([FromBody] WmsPlmStockInput req)
    {
        var (ok, message, affected) = await sync.ApplyWmsStockByPlmAsync(
            req.PlmProductId, req.WarehouseCode, req.AvailableQty,
            req.StockType, req.InTransitQty, req.CountryCode);
        return Ok(new { code = ok ? 200 : 400, msg = message, data = new { ok, affected } });
    }

    [HttpPost("push/{shopId:long}")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("渠道库存回写")]
    public async Task<IActionResult> PushToChannel(long shopId, [FromBody] PushChannelStockInput? req)
    {
        try
        {
            var rows = await sync.PushToChannelAsync(shopId, req?.SkuCodes);
            return Ok(new
            {
                code = rows.All(x => x.Success) ? 200 : 400,
                msg = rows.Count == 0 ? "无可回写库存" : $"回写 {rows.Count} 个 SKU",
                data = rows,
            });
        }
        catch (InvalidOperationException ex)
        {
            return Ok(new { code = 400, msg = ex.Message, data = (object?)null });
        }
    }

    // ── FR-06 回写事件与重试 ──────────────────────────────────────────
    [HttpGet("sync-events")]
    public async Task<IActionResult> SyncEvents([FromQuery] long? shopId, [FromQuery] string? status)
    {
        var q = db.InventorySyncEvents.AsQueryable();
        if (shopId.HasValue) q = q.Where(x => x.ShopId == shopId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.EventId).Take(200).ToListAsync();
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpPost("sync-events/{id:long}/retry")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("手动重试库存回写")]
    public async Task<IActionResult> RetrySyncEvent(long id)
    {
        var (ok, message) = await retryCoordinator.RetryNowAsync(id);
        return Ok(new { code = ok ? 200 : 400, msg = message, data = ok });
    }

    public record WmsStockInput(string ChannelSkuCode, string WarehouseCode, int AvailableQty, long? PlmProductId);
    public record WmsPlmStockInput(
        long PlmProductId, string WarehouseCode, int AvailableQty,
        string? StockType = null, int InTransitQty = 0, string? CountryCode = null);
    public record PushChannelStockInput(List<string>? SkuCodes);
}

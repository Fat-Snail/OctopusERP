using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/inventory")]
public class InventoryController(
    InventoryService svc,
    CrossBorderStockService crossBorderSvc,
    DataScopeService dataScope,
    IConfiguration config,
    IHostEnvironment env,
    OctopusWMS.Api.Persistence.WmsDbContext db) : ControllerBase
{
    /// <summary>
    /// 阶段 3.1 人工复核清单：D3 回填时按仓库 CustomsRegime 推断为 bonded 的质量类库存。
    /// 这些记录的监管归属是推断值，需业务核对。只读，不改动数据。
    /// </summary>
    [HttpGet("stock-dimension-review")]
    public async Task<IActionResult> StockDimensionReview()
    {
        var rows = await db.Inventories
            .Where(x => (x.StockStatus == StockStatuses.Inspect
                      || x.StockStatus == StockStatuses.Defect
                      || x.StockStatus == StockStatuses.Return)
                      && x.CustomsStatus == CustomsStatuses.Bonded)
            .Select(x => new
            {
                x.InventoryId, x.WarehouseId, x.ProductName, x.PlmProductId,
                legacyStockType = x.StockType, x.StockStatus, x.CustomsStatus,
                warehouseRegime = db.Warehouses.Where(w => w.WarehouseId == x.WarehouseId)
                    .Select(w => w.CustomsRegime).FirstOrDefault(),
                x.Quantity,
            })
            .OrderBy(x => x.WarehouseId).ThenBy(x => x.InventoryId)
            .ToListAsync();
        return Ok(new { code = 200, msg = "ok", data = rows, total = rows.Count });
    }

    /// <summary>CB-13 多仓统一库存视图（在途单列，不进可售）。</summary>
    [HttpGet("cross-border-view")]
    public async Task<IActionResult> CrossBorderView(
        [FromQuery] string? countryCode, [FromQuery] string? warehouseType,
        [FromQuery] string? stockType, [FromQuery] string? keyword,
        [FromQuery] string? stockStatus, [FromQuery] string? customsStatus)
    {
        var data = await crossBorderSvc.GetViewAsync(countryCode, warehouseType, stockType, keyword, stockStatus, customsStatus);
        // V2 P3：scope 仅诊断当前用户范围，不过滤数据
        return Ok(new { code = 200, msg = "ok", data, scope = await dataScope.GetEffectiveScopeAsync() });
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? warehouseId, [FromQuery] string? keyword, [FromQuery] string? stockType,
        [FromQuery] string? stockStatus, [FromQuery] string? customsStatus, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20, [FromQuery] string? rules = null,
        [FromQuery] string? orderBy = null, [FromQuery] string? orderDir = null)
    {
        var data = await svc.GetListAsync(warehouseId, keyword, pageNum, pageSize, stockType, stockStatus, customsStatus, rules, orderBy, orderDir);
        return Ok(new { code = 200, msg = "ok", data, scope = await dataScope.GetEffectiveScopeAsync() });
    }

    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var data = await svc.GetSummaryAsync();
        return Ok(new { code = 200, msg = "ok", data, scope = await dataScope.GetEffectiveScopeAsync() });
    }

    [HttpGet("low-stock")]
    public async Task<IActionResult> LowStock()
    {
        var data = await svc.GetLowStockAsync();
        return Ok(new { code = 200, msg = "ok", data, scope = await dataScope.GetEffectiveScopeAsync() });
    }

    [HttpPut("{id}/adjust")]
    [RequirePermission(WmsPermissions.InventoryAdjust)]
    public async Task<IActionResult> Adjust(long id, [FromBody] AdjustRequest req)
    {
        var data = await svc.AdjustAsync(id, req.Delta, req.Reason ?? "手动调整");
        if (data is null) return Ok(new { code = 404, msg = "库存记录不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "调整成功", data });
    }

    /// <summary>CB-14：冻结 / 解冻库存占用量</summary>
    [HttpPut("{id}/freeze")]
    [RequirePermission(WmsPermissions.InventoryAdjust)]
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
        return Ok(new { code = 200, msg = "ok", data, scope = await dataScope.GetEffectiveScopeAsync() });
    }

    /// <summary>
    /// P1b：单商品分仓实时仓储明细（供 PLM 商品详情页"实时仓储"面板）。
    /// HMAC 鉴权：X-Wms-Signature: sha256={HMAC-SHA256(queryString, Webhooks:WmsSecret)}。
    /// </summary>
    [HttpGet("by-product/{plmProductId:long}/detail")]
    [AllowAnonymous]
    public async Task<IActionResult> GetProductDetail(long plmProductId, [FromQuery] string? signature = null)
    {
        var secret = config["Webhooks:PlmSecret"];
        if (string.IsNullOrWhiteSpace(secret) && (env.IsDevelopment() || env.IsEnvironment("Test")))
            secret = "plm-shared-secret-dev";
        if (string.IsNullOrWhiteSpace(secret))
            return StatusCode(503, new { code = 503, msg = "内部接口密钥未配置" });

        // 签名消息固定为商品 ID 字符串，避免查询串顺序/编码歧义
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(plmProductId.ToString())));
        if (string.IsNullOrEmpty(signature) || !signature.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return Unauthorized(new { code = 401, msg = "缺少签名" });
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature["sha256=".Length..])))
            return Unauthorized(new { code = 401, msg = "签名验证失败" });

        var data = await svc.GetDetailsByProductAsync(plmProductId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    // ─── 内部接口（供零售商城等子系统调用；X-Internal-Secret 鉴权，非浏览器） ───
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool InternalAuthorized() =>
        InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    /// <summary>内部：按 PlmProductId 列库存行（供零售商城定位 InventoryId）。</summary>
    [HttpGet("internal/by-product/{plmProductId:long}")]
    [AllowAnonymous]
    public async Task<IActionResult> InternalByProduct(long plmProductId)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!InternalAuthorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
        var data = await svc.GetRowsByProductAsync(plmProductId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>内部：增量冻结/释放库存（delta 可负）。</summary>
    [HttpPost("internal/{id:long}/freeze-delta")]
    [AllowAnonymous]
    public async Task<IActionResult> InternalFreezeDelta(long id, [FromBody] FreezeDeltaRequest req)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!InternalAuthorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
        var data = await svc.FreezeDeltaAsync(id, req.Delta);
        if (data is null) return Ok(new { code = 400, msg = "冻结量超界", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }
}

public record AdjustRequest(decimal Delta, string? Reason);
public record FreezeRequest(decimal LockedQty);
public record ByProductsRequest(long[] ProductIds);
public record FreezeDeltaRequest(decimal Delta);

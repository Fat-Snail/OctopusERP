using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>内部可用库存汇总，供 MES MRP 做供需净算；只返回扣减锁定后的可用量。</summary>
[ApiController]
[Route("api/internal/stock")]
public class InternalStockController(
    WmsDbContext db, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);

    [HttpGet("available")]
    [AllowAnonymous]
    public IActionResult Available()
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret))
            return Unauthorized(new { code = 401, msg = "无权访问" });

        // 在内存里做维度归一，兼容存量库可能为空的旧维度列。
        var rows = db.Inventories.AsNoTracking().ToList()
            .Where(x => !string.IsNullOrWhiteSpace(x.ProductCode)
                        && StockStatuses.Normalize(x.StockStatus) == StockStatuses.Available
                        && CustomsStatuses.Normalize(x.CustomsStatus) != CustomsStatuses.Bonded
                        && x.Quantity - x.LockedQuantity > 0)
            .GroupBy(x => x.ProductCode!.Trim())
            .Select(g => new
            {
                productCode = g.Key,
                productName = g.First().ProductName,
                unit = g.First().Unit,
                availableQty = g.Sum(x => Math.Max(0m, x.Quantity - x.LockedQuantity)),
            })
            .OrderBy(x => x.productCode).ToList();
        return Ok(new { code = 200, msg = "ok", data = new { rows, asOfUtc = DateTime.UtcNow } });
    }
}

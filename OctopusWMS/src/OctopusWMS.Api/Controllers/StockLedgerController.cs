using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-11 库存流水账查询：保税/完税逐笔可追溯。</summary>
[Authorize]
[ApiController]
[Route("api/stock-ledger")]
public class StockLedgerController(StockLedgerService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] long? warehouseId, [FromQuery] string? stockType,
        [FromQuery] long? plmProductId, [FromQuery] string? refNo, [FromQuery] int take = 200,
        [FromQuery] string? stockStatus = null, [FromQuery] string? customsStatus = null)
    {
        var data = await svc.QueryAsync(warehouseId, stockType, plmProductId, refNo, take, stockStatus, customsStatus);
        return Ok(new { code = 200, msg = "ok", data = new { rows = data, total = data.Count } });
    }

    [HttpGet("types")]
    public IActionResult Types() => Ok(new
    {
        code = 200, msg = "ok",
        data = StockTypes.All.OrderBy(x => x).ToList(),
    });
}

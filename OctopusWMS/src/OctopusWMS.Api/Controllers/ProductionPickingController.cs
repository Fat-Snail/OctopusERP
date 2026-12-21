using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 生产领料与齐套发料：齐套看板 / 配套拣选波次 / 扫码拣选 / 漏扫拦截交接。</summary>
[Authorize]
[ApiController]
[Route("api/production-picking")]
public class ProductionPickingController(ProductionPickingService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("kitting-board")]
    public async Task<IActionResult> KittingBoard([FromQuery] long? warehouseId)
        => Ok(new { code = 200, msg = "ok", data = await svc.KittingBoardAsync(warehouseId) });

    [HttpGet("waves")]
    public async Task<IActionResult> Waves([FromQuery] long? warehouseId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetWavesAsync(warehouseId, status) });

    [HttpGet("waves/{id:long}")]
    public async Task<IActionResult> Wave(long id)
    {
        var wave = await svc.GetWaveAsync(id);
        return wave is null
            ? Ok(new { code = 404, msg = "波次不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data = wave });
    }

    [HttpPost("waves/release")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Release([FromBody] ReleaseWaveRequest req)
    {
        var (wave, error) = await svc.ReleaseWaveAsync(req, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "波次已释放，请按配餐清单拣选", data = wave });
    }

    [HttpPost("waves/{id:long}/scan-pick")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> ScanPick(long id, [FromBody] ScanPickRequest req)
    {
        var (wave, error) = await svc.ScanPickAsync(id, req.MaterialCode, req.Quantity, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "扫码已记录", data = wave });
    }

    [HttpPost("waves/{id:long}/handover")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Handover(long id, [FromBody] HandoverRequest req)
    {
        var (wave, error) = await svc.HandoverAsync(id, req.FeedDocNo, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "交接放行，库存所有权已转车间", data = wave });
    }

    [HttpPost("waves/{id:long}/cancel")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Cancel(long id)
    {
        var (wave, error) = await svc.CancelWaveAsync(id);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "波次已取消，锁定与预占已释放", data = wave });
    }
}

public sealed record ScanPickRequest(string MaterialCode, decimal Quantity);
public sealed record HandoverRequest(string FeedDocNo);
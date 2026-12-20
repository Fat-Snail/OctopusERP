using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/mrp")]
public class MrpController(MesMrpService mrp) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet("runs")]
    public async Task<IActionResult> Runs(CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await mrp.ListRunsAsync(ct) });

    [HttpGet("runs/{id:long}")]
    public async Task<IActionResult> Run(long id, CancellationToken ct)
    {
        var data = await mrp.GetRunAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "MRP 运行记录不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("runs")]
    [RequirePermission(MesPermissions.MrpManage)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        try
        {
            var data = await mrp.RunAsync(UserId, ct);
            return Ok(new { code = 200, msg = "MRP 运算完成", data });
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            return Ok(new { code = 400, msg = ex.Message, data = (object?)null });
        }
    }

    /// <summary>供应口径 ATP：给定 SKU、数量和需求日期，返回当前与交期前可承诺量。</summary>
    [HttpGet("atp")]
    public async Task<IActionResult> Atp(
        [FromQuery] string skuCode, [FromQuery] decimal quantity = 1m,
        [FromQuery] DateTime? requiredDate = null, CancellationToken ct = default)
    {
        var (data, error) = await mrp.QueryAtpAsync(skuCode, quantity, requiredDate, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = data!.CanPromiseNow ? "可立即承诺" : data.CanPromiseByDate ? "可按交期承诺" : "供应不足", data });
    }

    [HttpGet("runs/{id:long}/release")]
    public async Task<IActionResult> GetRelease(long id, CancellationToken ct)
    {
        var data = await mrp.GetReleaseAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "该 MRP 运行尚未释放", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>把建议释放成草稿单：make → 草稿生产订单；buy → 一张草稿采购申请。重复调用幂等。</summary>
    [HttpPost("runs/{id:long}/release")]
    [RequirePermission(MesPermissions.MrpManage)]
    public async Task<IActionResult> Release(long id, CancellationToken ct)
    {
        var (data, error) = await mrp.ReleaseAsync(id, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "MRP 建议已释放为草稿单", data });
    }
}

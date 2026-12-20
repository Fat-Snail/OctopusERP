using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/fixed-assets")]
public class FixedAssetController(FixedAssetService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    [RequirePermission(FinPermissions.FixedAssetRead)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(ct) });

    [HttpGet("{id:long}")]
    [RequirePermission(FinPermissions.FixedAssetRead)]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var data = await svc.GetAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "固定资产不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(FinPermissions.FixedAssetManage)]
    public async Task<IActionResult> Create([FromBody] FixedAssetInput req, CancellationToken ct)
    {
        var (data, error) = await svc.CreateAsync(req, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "固定资产卡片已创建", data });
    }

    [HttpGet("{id:long}/depreciations")]
    [RequirePermission(FinPermissions.FixedAssetRead)]
    public async Task<IActionResult> Depreciations(long id, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListDepreciationsAsync(id, ct) });

    /// <summary>按期间计提直线法折旧；同期间重复调用幂等，返回原结果。</summary>
    [HttpPost("depreciate/{periodId:long}")]
    [RequirePermission(FinPermissions.FixedAssetManage)]
    public async Task<IActionResult> Depreciate(long periodId, CancellationToken ct)
    {
        var (data, error) = await svc.RunDepreciationAsync(periodId, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "折旧已计提", data });
    }

    /// <summary>出售或报废处置；自动生成清理凭证并封存卡片，不能重复处置。</summary>
    [HttpPost("{id:long}/dispose")]
    [RequirePermission(FinPermissions.FixedAssetManage)]
    public async Task<IActionResult> Dispose(long id, [FromBody] DisposeFixedAssetRequest req, CancellationToken ct)
    {
        var (asset, voucher, error) = await svc.DisposeAsync(id, req.Proceeds, req.Reason, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "固定资产已处置", data = new { asset, voucherId = voucher!.VoucherId, voucherNo = voucher.VoucherNo } });
    }
}

public record DisposeFixedAssetRequest(decimal Proceeds = 0m, string? Reason = null);

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/ap/supplier-invoices")]
public class SupplierInvoiceController(PurchaseMatchingService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListInvoicesAsync(status, ct) });

    [HttpGet("{id:long}")]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var data = await svc.GetInvoiceAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "供应商发票不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>录入供应商发票并立即做三单匹配；只有完全一致才产生应付与凭证。</summary>
    [HttpPost]
    [RequirePermission(FinPermissions.ApPayment)]
    public async Task<IActionResult> Submit([FromBody] SupplierInvoiceInput req, CancellationToken ct)
    {
        var (data, error) = await svc.SubmitInvoiceAsync(req, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new
        {
            code = 200,
            msg = data!.Status == "matched" ? "三单匹配通过，已生成应付" : "三单匹配发现差异，未生成应付",
            data,
        });
    }

    /// <summary>分批收货更新或发票更正后重新匹配；已入账的发票幂等返回。</summary>
    [HttpPost("{id:long}/rematch")]
    [RequirePermission(FinPermissions.ApPayment)]
    public async Task<IActionResult> Rematch(long id, CancellationToken ct)
    {
        var (data, error) = await svc.RematchAsync(id, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new
        {
            code = 200,
            msg = data!.Status == "matched" ? "三单匹配通过，已生成应付" : "仍存在差异，未生成应付",
            data,
        });
    }

    public sealed record ApproveExceptionRequest(string? Reason);

    [HttpPost("{id:long}/approve-exception")]
    [RequirePermission(FinPermissions.ApPayment)]
    public async Task<IActionResult> ApproveException(long id, [FromBody] ApproveExceptionRequest req, CancellationToken ct)
    {
        var (data, error) = await svc.ApproveExceptionAsync(id, req.Reason, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "例外已审批，发票已入账", data });
    }
}

[Authorize]
[ApiController]
[Route("api/ap/goods-receipts")]
public class GoodsReceiptController(PurchaseMatchingService svc) : ControllerBase
{
    [HttpGet]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListReceiptsAsync(ct) });

    [HttpGet("{id:long}")]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var data = await svc.GetReceiptAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "收货快照不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }
}

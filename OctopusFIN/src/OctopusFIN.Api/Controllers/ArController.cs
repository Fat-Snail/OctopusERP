using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Filters;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/ar")]
public class ArController(ArService svc, AgingService agingSvc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    [RequirePermission(FinPermissions.ArRead)]
    public async Task<IActionResult> List([FromQuery] string? status)
    {
        var data = await svc.GetListAsync(status);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>应收账龄分析（未结清发票按 0-30/31-60/61-90/90+ 分桶）。</summary>
    [HttpGet("aging")]
    [RequirePermission(FinPermissions.ArRead)]
    public async Task<IActionResult> Aging([FromQuery] DateTime? asOf)
    {
        var data = await agingSvc.GetArAsync(asOf);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id:long}")]
    [RequirePermission(FinPermissions.ArRead)]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data == null) return Ok(new { code = 404, msg = "应收发票不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id:long}/credit-notes")]
    [RequirePermission(FinPermissions.ArRead)]
    public async Task<IActionResult> CreditNotes(long id)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetCreditNotesAsync(id) });

    [HttpPost("{id:long}/credit-notes")]
    [RequirePermission(FinPermissions.ArReceipt)]
    [OperationLog("登记应收贷项")]
    public async Task<IActionResult> CreateCreditNote(long id, [FromBody] CreateCreditNoteRequest req)
    {
        var (data, error) = await svc.CreateCreditNoteAsync(id, req.Amount, req.Reason ?? "", UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "贷项通知单已登记", data });
    }

    [HttpPost("{id:long}/receipt")]
    [RequirePermission(FinPermissions.ArReceipt)]
    [OperationLog("登记收款")]
    public async Task<IActionResult> Receipt(long id, [FromBody] RegisterReceiptRequest req)
    {
        var (data, error) = await svc.RegisterReceiptAsync(id, req.Amount, req.PaymentMethod, req.BankReference, UserId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "收款已登记", data });
    }
}

public record RegisterReceiptRequest(decimal Amount, string? PaymentMethod, string? BankReference);
public record CreateCreditNoteRequest(decimal Amount, string? Reason);

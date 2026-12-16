using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Filters;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/ap")]
public class ApController(ApService svc, AgingService agingSvc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> List([FromQuery] string? status)
    {
        var data = await svc.GetListAsync(status);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>应付账龄分析（未结清发票按 0-30/31-60/61-90/90+ 分桶）。</summary>
    [HttpGet("aging")]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> Aging([FromQuery] DateTime? asOf)
    {
        var data = await agingSvc.GetApAsync(asOf);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>应付付款计划（按到期剩余天数：逾期/7 天内/8-30/31-90/90+）。</summary>
    [HttpGet("payment-plan")]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> PaymentPlan([FromQuery] DateTime? asOf)
    {
        var data = await agingSvc.GetApPaymentPlanAsync(asOf);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id:long}")]
    [RequirePermission(FinPermissions.ApRead)]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data == null) return Ok(new { code = 404, msg = "应付发票不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("{id:long}/payment")]
    [RequirePermission(FinPermissions.ApPayment)]
    [OperationLog("登记付款")]
    public async Task<IActionResult> Payment(long id, [FromBody] RegisterPaymentRequest req)
    {
        var (data, error) = await svc.RegisterPaymentAsync(id, req.Amount, req.PaymentMethod, req.BankReference, UserId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "付款已登记", data });
    }
}

public record RegisterPaymentRequest(decimal Amount, string? PaymentMethod, string? BankReference);

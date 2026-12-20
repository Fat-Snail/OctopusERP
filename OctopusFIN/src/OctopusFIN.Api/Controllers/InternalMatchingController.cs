using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

/// <summary>
/// YE-34 三单匹配汇总（MES 采购工作台聚合用，非浏览器）。
/// 只读汇总待匹配 / 已匹配 / 异常的供应商发票，不改写任何单据。
/// 鉴权沿用共享约定：X-Internal-Secret: {InternalApi:SharedSecret}。
/// </summary>
[ApiController]
[Route("api/internal/matching-summary")]
public class InternalMatchingController(
    PurchaseMatchingService svc, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get(CancellationToken ct = default)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });

        var invoices = await svc.ListInvoicesAsync(null, ct);
        var rows = invoices
            .OrderByDescending(x => x.SupplierInvoiceId).Take(50)
            .Select(x => new
            {
                supplierInvoiceId = x.SupplierInvoiceId,
                invoiceNo = x.InvoiceNo,
                purchaseOrderId = x.MesPurchaseOrderId,
                supplierName = x.SupplierName,
                totalAmount = x.TotalAmount,
                status = x.Status,
                exceptionReason = x.ExceptionReason,
                invoiceDate = x.InvoiceDate,
            }).ToList();

        var data = new
        {
            generatedAt = DateTime.UtcNow,
            pending = invoices.Count(x => x.Status == "pending"),
            matched = invoices.Count(x => x.Status == "matched"),
            exception = invoices.Count(x => x.Status == "exception"),
            rows,
        };
        return Ok(new { code = 200, msg = "ok", data });
    }
}

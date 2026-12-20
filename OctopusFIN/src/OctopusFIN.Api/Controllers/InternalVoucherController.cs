using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusFIN.Api.Controllers;

/// <summary>
/// 上游系统的财务凭证关联确认接口。它不创建凭证，只确认指定凭证真实存在、已过账且金额一致，
/// 防止 WMS 等系统把本地状态标成“已过账”而 FIN 中并没有对应账务。
/// </summary>
[ApiController]
[Route("api/internal/vouchers")]
public class InternalVoucherController(FinDbContext db, IConfiguration config) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    [HttpPost]
    public async Task<IActionResult> Confirm()
    {
        var secret = config["Webhooks:FinSecret"];
        if (string.IsNullOrWhiteSpace(secret))
            return StatusCode(403, new { code = 403, msg = "FIN 凭证确认接口未配置密钥" });

        Request.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        var expected = "sha256=" + Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        if (!string.Equals(Request.Headers["X-Fin-Signature"].ToString(), expected, StringComparison.OrdinalIgnoreCase))
            return Unauthorized(new { code = 401, msg = "签名验证失败" });

        var req = JsonSerializer.Deserialize<VoucherConfirmationRequest>(body, JsonOpts);
        if (req is null || string.IsNullOrWhiteSpace(req.VoucherNo))
            return Ok(new { code = 400, msg = "凭证号不能为空", data = (object?)null });

        var voucher = await db.Vouchers.FirstOrDefaultAsync(x => x.VoucherNo == req.VoucherNo);
        if (voucher is null)
            return Ok(new { code = 400, msg = $"FIN 凭证 {req.VoucherNo} 不存在", data = (object?)null });
        if (voucher.Status != "posted")
            return Ok(new { code = 400, msg = $"FIN 凭证 {req.VoucherNo} 未过账，不能确认", data = (object?)null });
        if (req.BaseAmount > 0 && Math.Abs(voucher.TotalDebit - req.BaseAmount) > 0.01m)
            return Ok(new
            {
                code = 400,
                msg = $"凭证金额不一致：FIN={voucher.TotalDebit}，上游={req.BaseAmount}",
                data = (object?)null,
            });

        return Ok(new
        {
            code = 200,
            msg = "凭证已确认",
            data = new
            {
                voucherId = voucher.VoucherId,
                voucherNo = voucher.VoucherNo,
                status = voucher.Status,
                totalDebit = voucher.TotalDebit,
            },
        });
    }
}

public record VoucherConfirmationRequest(
    string VoucherNo,
    string? RefType,
    string? RefNo,
    string? Currency,
    decimal OriginalAmount,
    string? BaseCurrency,
    decimal BaseAmount);

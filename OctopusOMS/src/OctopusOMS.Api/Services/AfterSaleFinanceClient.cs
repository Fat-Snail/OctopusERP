using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>售后完成后的财务退款凭证客户端。按售后单号幂等，凭证号回写 OMS。</summary>
public class AfterSaleFinanceClient(
    IHttpClientFactory factory, IConfiguration config, ILogger<AfterSaleFinanceClient> logger,
    OmsDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(string? VoucherNo, string? Error)> PostRefundAsync(OmsAfterSale sale)
    {
        if (sale.AfterSaleType is not ("refund" or "return") || sale.Amount <= 0)
            return (null, null);
        var baseUrl = config["Webhooks:FinBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return (null, "未配置 FIN 地址");
        try
        {
            var crmContractId = await db.Orders.Where(x => x.OrderId == sale.OrderId)
                .Select(x => x.CrmContractId).FirstOrDefaultAsync();
            var body = JsonSerializer.Serialize(new
            {
                afterSaleNo = sale.AfterSaleNo,
                orderNo = (string?)null,
                amount = sale.Amount,
                refundType = sale.AfterSaleType,
                crmContractId,
            }, Json);
            var secret = config["Webhooks:FinSecret"] ?? "";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/webhook/oms/refund-completed")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("X-Fin-Signature",
                "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant());
            using var client = factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(5);
            using var resp = await client.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) return (null, $"FIN 退款入账失败 HTTP {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var code) || code.GetInt32() != 200)
                return (null, root.TryGetProperty("msg", out var msg) ? msg.GetString() : "FIN 退款入账失败");
            var voucherNo = root.GetProperty("data").TryGetProperty("voucherNo", out var v) ? v.GetString() : null;
            return (voucherNo, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[after-sale→FIN] refund post failed {AfterSaleNo}", sale.AfterSaleNo);
            return (null, "FIN 退款服务不可用");
        }
    }
}

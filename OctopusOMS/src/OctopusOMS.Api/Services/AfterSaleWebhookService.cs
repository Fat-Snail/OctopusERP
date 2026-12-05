using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// CB-32 OMS → WMS 售后联动发件器：把售后完成事件以 HMAC 签名推送到 WMS，
/// 落 oms_after_sale_webhook 事件表（成功/失败/跳过），未配置 WmsBaseUrl 时静默跳过。
/// </summary>
public class AfterSaleWebhookService(
    OmsDbContext db, IHttpClientFactory factory, IConfiguration config,
    ILogger<AfterSaleWebhookService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task<string> PushAsync(OmsAfterSale sale)
    {
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            return await RecordAsync(sale, "skipped", "未配置 WMS 地址");
        var secret = config["Webhooks:WmsSecret"] ?? "wms-shared-secret-dev";
        var body = JsonSerializer.Serialize(new
        {
            sale.AfterSaleNo, sale.AfterSaleType, sale.Status, sale.Amount,
            WarehouseCode = SaleWarehouse(sale), SkuCode = sale.Items.FirstOrDefault()?.ChannelSkuCode,
            Quantity = sale.Items.Sum(x => x.Quantity), Note = sale.OperatorNote,
        }, JsonOpts);

        try
        {
            var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/webhook/aftersale")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("X-Wms-Signature", "sha256=" + ComputeHmac(body, secret));
            var client = factory.CreateClient();
            using var resp = await client.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var code = doc.RootElement.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
                return await RecordAsync(sale, code == 200 ? "success" : "failed", json);
            }
            return await RecordAsync(sale, "failed", $"HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[aftersale-webhook] push failed {No}", sale.AfterSaleNo);
            return await RecordAsync(sale, "failed", ex.Message);
        }
    }

    public async Task<object> GetEventsAsync()
        => await db.AfterSaleWebhooks.OrderByDescending(x => x.EventId).Take(100).ToListAsync();

    private string? SaleWarehouse(OmsAfterSale sale)
    {
        // 售后单未直接存仓库，从关联订单取（订单仓库由履约规则填入）
        return db.Orders.Where(x => x.OrderId == sale.OrderId)
            .Select(x => x.WarehouseCode).FirstOrDefault();
    }

    private async Task<string> RecordAsync(OmsAfterSale sale, string status, string? detail)
    {
        db.AfterSaleWebhooks.Add(new OmsAfterSaleWebhook
        {
            AfterSaleNo = sale.AfterSaleNo, AfterSaleType = sale.AfterSaleType,
            Status = status, PayloadJson = detail, CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return status;
    }

    public static string ComputeHmac(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLower();
    }
}

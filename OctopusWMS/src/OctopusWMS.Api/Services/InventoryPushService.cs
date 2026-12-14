using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-17：WMS 按 PLM 商品 + 仓汇总可共享库存，推送 OMS 展开到多渠道。</summary>
public record InventoryPushRow(
    long PlmProductId, string SkuCode, string ProductName, string WarehouseCode, string WarehouseName,
    string CountryCode, string StockType, int SellableQty, int InTransitQty, int LockedQty);

public record InventoryPushResult(
    string Status, string Message, int Pushed, int Failed, List<InventoryPushRow> Rows);

/// <summary>
/// CB-17 多渠道库存共享防超卖：WMS 侧推送端。
/// 可售库存 = 完税库存 - 锁定；在途/保税/待检/不良/退货均不计入可售。
/// 未配置 OmsBaseUrl 时静默跳过（status=skipped）但仍返回 rows，便于前端预览与测试验证口径。
/// </summary>
public class InventoryPushService(
    WmsDbContext db, IHttpClientFactory factory, IConfiguration config, ILogger<InventoryPushService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>汇总可推送库存：按 PLM 商品 + 仓 + StockType 分组。</summary>
    public async Task<List<InventoryPushRow>> BuildRowsAsync()
    {
        var rows = await (from inv in db.Inventories
                          join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId
                          where inv.PlmProductId.HasValue
                              && inv.StockStatus == StockStatuses.Available && inv.CustomsStatus == CustomsStatuses.DutyPaid
                          select new
                          {
                              inv.PlmProductId, inv.ProductCode, inv.ProductName,
                              wh.WarehouseCode, wh.WarehouseName, wh.CountryCode,
                              inv.Quantity, inv.LockedQuantity,
                          }).ToListAsync();

        var grouped = rows.GroupBy(x => new
            {
                x.PlmProductId, x.ProductCode, x.ProductName,
                x.WarehouseCode, x.WarehouseName, x.CountryCode,
            })
            .Select(g => new InventoryPushRow(
                g.Key.PlmProductId!.Value, g.Key.ProductCode ?? "", g.Key.ProductName,
                g.Key.WarehouseCode, g.Key.WarehouseName, g.Key.CountryCode ?? "CN",
                StockTypes.DutyPaid,
                (int)Math.Max(0, g.Sum(x => x.Quantity - x.LockedQuantity)),
                0, (int)g.Sum(x => x.LockedQuantity)))
            .ToList();

        // 在途（头程 + 调拨）按目的仓聚合，作为「不可承诺」数量一并推送，OMS 从渠道可售中扣减。
        var headway = await (from h in db.HeadwayShipments
                             join i in db.HeadwayItems on h.ShipmentId equals i.ShipmentId
                             where h.Status == "departed" || h.Status == "in_transit"
                             select new { h.DestinationWarehouseId, i.Quantity }).ToListAsync();
        var transfers = await db.Transfers.Where(x => x.Status == "in_transit")
            .Select(x => new { x.ToWarehouseId, x.Quantity }).ToListAsync();
        var transitByWh = headway.Concat(transfers.Select(t => new { DestinationWarehouseId = t.ToWarehouseId, t.Quantity }))
            .GroupBy(x => x.DestinationWarehouseId)
            .ToDictionary(g => g.Key, g => (int)g.Sum(x => x.Quantity));
        var whIdByCode = await db.Warehouses.ToDictionaryAsync(x => x.WarehouseCode, x => x.WarehouseId);

        return grouped.Select(r => r with
            {
                InTransitQty = whIdByCode.TryGetValue(r.WarehouseCode, out var wid)
                    ? transitByWh.GetValueOrDefault(wid) : 0,
            })
            .OrderBy(x => x.WarehouseCode).ThenBy(x => x.PlmProductId).ToList();
    }

    /// <summary>推送到 OMS。未配置地址时 status=skipped（不视为失败）。</summary>
    public async Task<InventoryPushResult> PushAsync()
    {
        var rows = await BuildRowsAsync();
        var baseUrl = config["Webhooks:OmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            return new InventoryPushResult("skipped", "未配置 OMS 地址，仅预览不推送", 0, 0, rows);

        var secret = config["Webhooks:OmsSecret"] ?? "";
        var client = factory.CreateClient();
        var url = baseUrl.TrimEnd('/') + "/api/inventory/wms/apply-plm";
        var pushed = 0; var failed = 0; string? lastError = null;
        foreach (var r in rows)
        {
            var body = JsonSerializer.Serialize(new
            {
                r.PlmProductId, r.WarehouseCode, r.SellableQty, r.StockType, r.InTransitQty, r.CountryCode,
            }, JsonOpts);
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                req.Headers.TryAddWithoutValidation("X-Oms-Signature", ComputeHmac(body, secret));
                using var resp = await client.SendAsync(req);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("code", out var code) && code.GetInt32() == 200) pushed++;
                    else { failed++; lastError = "OMS 拒绝：" + json; }
                }
                else { failed++; lastError = $"OMS HTTP {(int)resp.StatusCode}"; }
            }
            catch (Exception ex)
            {
                failed++; lastError = ex.Message;
                logger.LogWarning(ex, "[inventory-share] push failed plm={Plm} wh={Wh}", r.PlmProductId, r.WarehouseCode);
            }
        }
        var msg = failed == 0 ? $"已推送 {pushed} 条" : $"推送 {pushed} 条，失败 {failed} 条：{lastError}";
        return new InventoryPushResult(failed == 0 ? "ok" : "partial", msg, pushed, failed, rows);
    }

    public static string ComputeHmac(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLower();
    }
}

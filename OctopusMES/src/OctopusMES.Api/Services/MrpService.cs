using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusMES.Api.Persistence;
using System.Text.Json;

namespace OctopusMES.Api.Services;

public sealed record MrpDemandLine(
    string OrderNo, string OrderStatus, string SkuCode, string ProductName,
    decimal Quantity, long? PlmProductId, DateTime OrderDate);

public sealed record MrpStockRow(
    string ProductCode, string ProductName, string? Unit, decimal AvailableQty);

public sealed record MrpInputSnapshot(
    IReadOnlyList<MrpDemandLine> Demand, IReadOnlyList<MrpStockRow> Stock,
    IReadOnlyList<string> Warnings);

public sealed record MrpSuggestion(
    string Type, string ItemCode, string ItemName, string? Unit,
    decimal DemandQty, decimal OnHandQty, decimal OpenSupplyQty, decimal NetQty,
    DateTime? DueDate, string Reason);

public sealed record MrpRunResult(
    long RunId, string RunCode, DateTime AsOfUtc, string Status,
    int DemandLineCount, IReadOnlyList<MrpSuggestion> Suggestions,
    IReadOnlyList<string> Warnings);

public sealed record MrpReleaseResult(
    long ReleaseId, long RunId, string ReleaseCode, DateTime ReleasedAt,
    IReadOnlyList<long> ProductionOrderIds, long? PurchaseRequisitionId,
    int PurchaseRequisitionItemCount);

public sealed record AtpQueryResult(
    string ProductCode, string ProductName, decimal RequestedQty, DateTime RequiredDate,
    decimal OnHandQty, decimal FirmDemandQty, decimal OpenSupplyByDate,
    decimal AvailableNow, decimal ProjectedByDate,
    bool CanPromiseNow, bool CanPromiseByDate, decimal ShortfallByDate);

public interface IMrpUpstreamClient
{
    Task<MrpInputSnapshot> LoadAsync(CancellationToken ct = default);
}

/// <summary>订单驱动的单层 MRP：销售需求 - 可用库存 - 未完工生产订单 = 净生产需求，再按 BOM 展开采购缺口。</summary>
public class MesMrpService(
    MesDbContext db, IMrpUpstreamClient upstream, ILogger<MesMrpService> logger)
{
    private static readonly string[] FirmOrderStatuses = ["paid", "processing"];

    public async Task<MrpRunResult> RunAsync(long userId, CancellationToken ct = default)
    {
        var snapshot = await upstream.LoadAsync(ct);
        var warnings = snapshot.Warnings.ToList();
        var products = await db.Products.AsNoTracking()
            .Include(x => x.Boms).ThenInclude(b => b.Items).ToListAsync(ct);
        var syncLinks = await db.PlmProductSyncRecords.AsNoTracking()
            .Where(x => x.MesProductId != null).ToListAsync(ct);
        var stockByCode = snapshot.Stock
            .GroupBy(x => x.ProductCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AvailableQty), StringComparer.OrdinalIgnoreCase);
        var stockName = snapshot.Stock.GroupBy(x => x.ProductCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var demandLines = snapshot.Demand.Where(x =>
            FirmOrderStatuses.Contains(x.OrderStatus, StringComparer.OrdinalIgnoreCase) && x.Quantity > 0).ToList();
        var byProduct = new Dictionary<long, (MesProduct Product, decimal Qty, DateTime Due)>();
        foreach (var line in demandLines)
        {
            var product = ResolveProduct(line, products, syncLinks);
            if (product is null)
            {
                warnings.Add($"需求 {line.OrderNo}/{line.SkuCode} 未匹配到 MES 产品，未参与净算");
                continue;
            }
            if (byProduct.TryGetValue(product.ProductId, out var old))
                byProduct[product.ProductId] = (product, old.Qty + line.Quantity,
                    old.Due <= line.OrderDate ? old.Due : line.OrderDate);
            else
                byProduct[product.ProductId] = (product, line.Quantity, line.OrderDate);
        }

        var openOrders = await db.ProductionOrders.AsNoTracking()
            .Where(x => x.ProductId != null &&
                        (x.Status == "planned" || x.Status == "released" || x.Status == "in_progress"))
            .Select(x => new { ProductId = x.ProductId!.Value, x.PlannedQty, x.CompletedQty })
            .ToListAsync(ct);
        var openSupplyByProduct = openOrders.GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => Math.Max(0m, x.PlannedQty - x.CompletedQty)));

        var suggestions = new List<MrpSuggestion>();
        var materialDemand = new Dictionary<string, (string Name, decimal Qty)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, (product, demandQty, due)) in byProduct)
        {
            var bom = product.Boms.Where(x => x.Status == "active").OrderByDescending(x => x.BomId).FirstOrDefault();
            if (bom is null || bom.Items.Count == 0)
            {
                warnings.Add($"产品 {product.ProductCode} 没有有效 BOM，无法展开物料需求");
                continue;
            }
            var onHand = stockByCode.GetValueOrDefault(product.ProductCode, 0m);
            var openSupply = openSupplyByProduct.GetValueOrDefault(product.ProductId, 0m);
            var netMake = Math.Ceiling(Math.Max(0m, demandQty - onHand - openSupply));
            if (netMake > 0)
            {
                suggestions.Add(new MrpSuggestion("make", product.ProductCode, product.ProductName, "件",
                    demandQty, onHand, openSupply, netMake, due, $"销售需求 {demandQty}，可用 {onHand}，在制 {openSupply}"));
                foreach (var item in bom.Items)
                {
                    var required = item.Quantity * (1m + item.LossRate) * netMake;
                    if (materialDemand.TryGetValue(item.MaterialCode, out var existing))
                        materialDemand[item.MaterialCode] = (existing.Name, existing.Qty + required);
                    else
                        materialDemand[item.MaterialCode] = (item.MaterialName, required);
                }
            }
        }

        foreach (var (code, requirement) in materialDemand)
        {
            var onHand = stockByCode.GetValueOrDefault(code, 0m);
            var shortage = Math.Ceiling(Math.Max(0m, requirement.Qty - onHand));
            if (shortage <= 0) continue;
            stockName.TryGetValue(code, out var stock);
            suggestions.Add(new MrpSuggestion("buy", code, requirement.Name, stock?.Unit,
                requirement.Qty, onHand, 0m, shortage, null, "BOM 展开需求扣除可用库存后的采购缺口"));
        }

        var run = new MesMrpRun
        {
            RunCode = $"MRP-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            AsOfUtc = DateTime.UtcNow,
            Status = warnings.Count == 0 ? "completed" : "partial",
            DemandLineCount = demandLines.Count,
            SuggestionCount = suggestions.Count,
            WarningsJson = JsonSerializer.Serialize(warnings),
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
        };
        db.MrpRuns.Add(run);
        await db.SaveChangesAsync(ct);

        var result = new MrpRunResult(run.RunId, run.RunCode, run.AsOfUtc, run.Status,
            run.DemandLineCount, suggestions, warnings);
        run.ResultJson = JsonSerializer.Serialize(result);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("MRP run {RunCode}: demand={Demand}, suggestions={Suggestions}, warnings={Warnings}",
            run.RunCode, run.DemandLineCount, run.SuggestionCount, warnings.Count);
        return result;
    }

    public async Task<List<MesMrpRun>> ListRunsAsync(CancellationToken ct = default) =>
        await db.MrpRuns.AsNoTracking().OrderByDescending(x => x.RunId).Take(50).ToListAsync(ct);

    public async Task<MrpRunResult?> GetRunAsync(long id, CancellationToken ct = default)
    {
        var json = await db.MrpRuns.AsNoTracking().Where(x => x.RunId == id)
            .Select(x => x.ResultJson).FirstOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<MrpRunResult>(json);
    }

    /// <summary>供应口径 ATP：当前可用=库存-已付款需求；指定日期可承诺=当前可用+该日期前在制供应。</summary>
    public async Task<(AtpQueryResult? Result, string? Error)> QueryAtpAsync(
        string skuCode, decimal quantity, DateTime? requiredDate, CancellationToken ct = default)
    {
        var sku = (skuCode ?? "").Trim();
        if (sku.Length == 0) return (null, "skuCode 不能为空");
        if (quantity <= 0) return (null, "承诺数量必须大于 0");
        var date = (requiredDate ?? DateTime.UtcNow).ToUniversalTime();
        var snapshot = await upstream.LoadAsync(ct);
        var products = await db.Products.AsNoTracking().Include(x => x.Boms).ThenInclude(x => x.Items).ToListAsync(ct);
        var product = products.FirstOrDefault(x => string.Equals(x.ProductCode, sku, StringComparison.OrdinalIgnoreCase));
        if (product is null) return (null, $"MES 产品 {sku} 不存在");

        var syncLinks = await db.PlmProductSyncRecords.AsNoTracking().Where(x => x.MesProductId != null).ToListAsync(ct);
        var demand = snapshot.Demand
            .Where(x => FirmOrderStatuses.Contains(x.OrderStatus, StringComparer.OrdinalIgnoreCase))
            .Where(x => ResolveProduct(x, products, syncLinks)?.ProductId == product.ProductId)
            .Sum(x => x.Quantity);
        var onHand = snapshot.Stock.Where(x => string.Equals(x.ProductCode, sku, StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.AvailableQty);
        var openSupply = await db.ProductionOrders.AsNoTracking()
            .Where(x => x.ProductId == product.ProductId
                        && (x.Status == "planned" || x.Status == "released" || x.Status == "in_progress")
                        && x.DueDate != null && x.DueDate <= date)
            .Select(x => new { x.PlannedQty, x.CompletedQty }).ToListAsync(ct);
        var supplyByDate = openSupply.Sum(x => Math.Max(0m, x.PlannedQty - x.CompletedQty));
        var availableNow = Math.Max(0m, onHand - demand);
        var projected = Math.Max(0m, onHand + supplyByDate - demand);
        return (new AtpQueryResult(product.ProductCode, product.ProductName, quantity, date,
            onHand, demand, supplyByDate, availableNow, projected,
            availableNow >= quantity, projected >= quantity, Math.Max(0m, quantity - projected)), null);
    }

    public async Task<MrpReleaseResult?> GetReleaseAsync(long runId, CancellationToken ct = default)
    {
        var json = await db.MrpReleases.AsNoTracking().Where(x => x.RunId == runId)
            .Select(x => x.ResultJson).FirstOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<MrpReleaseResult>(json);
    }

    public async Task<(MrpReleaseResult? Release, string? Error)> ReleaseAsync(
        long runId, long userId, CancellationToken ct = default)
    {
        var existing = await GetReleaseAsync(runId, ct);
        if (existing is not null) return (existing, null);

        var run = await db.MrpRuns.FirstOrDefaultAsync(x => x.RunId == runId, ct);
        if (run is null) return (null, "MRP 运行记录不存在");
        var result = JsonSerializer.Deserialize<MrpRunResult>(run.ResultJson);
        if (result is null) return (null, "MRP 运行结果无法解析");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var productionOrderIds = new List<long>();
        try
        {
            var productionService = new ProductionOrderService(db);
            var index = 0;
            foreach (var suggestion in result.Suggestions.Where(x => x.Type == "make"))
            {
                var product = await db.Products.Include(x => x.Routings).FirstOrDefaultAsync(
                    x => x.ProductCode == suggestion.ItemCode, ct);
                if (product is null) return (null, $"生产建议物料 {suggestion.ItemCode} 在 MES 中不存在");
                index++;
                var productionOrder = await productionService.CreateAsync(new MesProductionOrder
                {
                    ProductionOrderCode = $"MO-{run.RunCode}-{index}",
                    ProductId = product.ProductId,
                    RoutingId = product.Routings.FirstOrDefault(x => x.Status == "active")?.RoutingId,
                    PlannedQty = suggestion.NetQty,
                    DueDate = suggestion.DueDate,
                    Priority = 50,
                }, userId);
                productionOrderIds.Add(productionOrder.ProductionOrderId);
            }

            MesPurchaseRequisition? requisition = null;
            var buy = result.Suggestions.Where(x => x.Type == "buy").ToList();
            if (buy.Count > 0)
            {
                requisition = new MesPurchaseRequisition
                {
                    RequisitionCode = $"PR-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                    Status = "draft",
                    SourceType = "mrp",
                    SourceRunId = run.RunId,
                    Remark = $"MRP {run.RunCode} 采购缺口",
                    RequestedBy = userId,
                    RequestedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    Items = buy.Select(x => new MesPurchaseRequisitionItem
                    {
                        MaterialCode = x.ItemCode,
                        MaterialName = x.ItemName,
                        Unit = x.Unit,
                        Quantity = x.NetQty,
                        RequiredDate = x.DueDate,
                        Remark = x.Reason,
                    }).ToList(),
                };
                db.PurchaseRequisitions.Add(requisition);
                await db.SaveChangesAsync(ct);
            }

            var release = new MesMrpRelease
            {
                RunId = run.RunId,
                ReleaseCode = $"MRP-REL-{run.RunCode}",
                ReleasedBy = userId,
                ReleasedAt = DateTime.UtcNow,
            };
            db.MrpReleases.Add(release);
            await db.SaveChangesAsync(ct);
            var releaseResult = new MrpReleaseResult(release.ReleaseId, run.RunId, release.ReleaseCode,
                release.ReleasedAt, productionOrderIds, requisition?.RequisitionId, requisition?.Items.Count ?? 0);
            release.ResultJson = JsonSerializer.Serialize(releaseResult);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (releaseResult, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            await tx.RollbackAsync(ct);
            return (null, $"释放 MRP 建议失败：{ex.Message}");
        }
    }

    private static MesProduct? ResolveProduct(
        MrpDemandLine line, List<MesProduct> products, List<MesPlmProductSyncRecord> syncLinks)
    {
        if (line.PlmProductId.HasValue)
        {
            var sync = syncLinks.FirstOrDefault(x => x.PlmProductId == line.PlmProductId.Value && x.MesProductId != null);
            if (sync is not null)
            {
                var mapped = products.FirstOrDefault(x => x.ProductId == sync.MesProductId!.Value);
                if (mapped is not null) return mapped;
            }
        }
        return products.FirstOrDefault(x => string.Equals(x.ProductCode, line.SkuCode, StringComparison.OrdinalIgnoreCase))
            ?? products.FirstOrDefault(x => string.Equals(x.ProductName, line.ProductName, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>MES 读取 OMS 已支付/处理中订单和 WMS 可用库存；两者不可用则本次 MRP 不运行。</summary>
public class HttpMrpUpstreamClient(
    IHttpClientFactory factory, IConfiguration config, IHostEnvironment env) : IMrpUpstreamClient
{
    public async Task<MrpInputSnapshot> LoadAsync(CancellationToken ct = default)
    {
        var secret = InternalApiSecret.Resolve(config, env);
        if (secret is null) throw new InvalidOperationException("未配置内部接口密钥");
        var omsBase = config["Webhooks:OmsBaseUrl"];
        var wmsBase = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(omsBase) || string.IsNullOrWhiteSpace(wmsBase))
            throw new InvalidOperationException("MRP 需要同时配置 OMS 与 WMS 地址");

        using var ordersDoc = await GetAsync(omsBase, "/api/internal/orders", secret, ct);
        using var stockDoc = await GetAsync(wmsBase, "/api/internal/stock/available", secret, ct);
        var warnings = new List<string>();
        var demand = new List<MrpDemandLine>();
        foreach (var order in ordersDoc.RootElement.GetProperty("data").EnumerateArray())
        {
            var status = order.GetProperty("status").GetString() ?? "";
            var orderNo = order.GetProperty("orderNo").GetString() ?? "";
            var orderDate = order.GetProperty("orderDate").GetDateTime();
            foreach (var item in order.GetProperty("items").EnumerateArray())
            {
                demand.Add(new MrpDemandLine(
                    orderNo, status,
                    item.GetProperty("skuCode").GetString() ?? "",
                    item.GetProperty("productName").GetString() ?? "",
                    item.GetProperty("quantity").GetDecimal(),
                    item.TryGetProperty("plmProductId", out var pid) && pid.ValueKind == JsonValueKind.Number ? pid.GetInt64() : null,
                    orderDate));
            }
        }

        var stock = stockDoc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().Select(x =>
            new MrpStockRow(
                x.GetProperty("productCode").GetString() ?? "",
                x.GetProperty("productName").GetString() ?? "",
                x.TryGetProperty("unit", out var unit) && unit.ValueKind == JsonValueKind.String ? unit.GetString() : null,
                x.GetProperty("availableQty").GetDecimal())).ToList();
        return new MrpInputSnapshot(demand, stock, warnings);
    }

    private async Task<JsonDocument> GetAsync(string baseUrl, string path, string secret, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + path);
        req.Headers.TryAddWithoutValidation("X-Internal-Secret", secret);
        using var resp = await factory.CreateClient().SendAsync(req, timeout.Token);
        var text = await resp.Content.ReadAsStringAsync(timeout.Token);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"上游 {path} 返回 HTTP {(int)resp.StatusCode}");
        var doc = JsonDocument.Parse(text);
        if (doc.RootElement.GetProperty("code").GetInt32() != 200)
        {
            doc.Dispose();
            throw new InvalidOperationException($"上游 {path} 返回业务失败");
        }
        return doc;
    }
}

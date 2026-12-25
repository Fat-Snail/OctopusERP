using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

public class OutboundService(
    WmsDbContext db, WebhookSender webhook, StockLedgerService ledger, UmcUserService umc,
    ComplianceService compliance, OutboundCustomsInfoService customsInfo,
    WmsOutboxService outbox)
{
    /// <summary>CB-20 申报快照：每个明细对应的 HS Code / 中英文申报名 / 申报价值。</summary>
    public record DeclareLine(long? PlmProductId, string ProductName, decimal Qty, string? HsCode, string? DeclareNameEn, decimal DeclareValue);

    /// <summary>CB-20 出库前申报校验：跨境单（有目的国）必须有申报快照且每条明细 HS Code 与申报价值齐全。</summary>
    public async Task<(bool Ok, string? Error, object? Snapshot)> ValidateDeclarationAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return (false, "出库单不存在", null);
        // 阶段 2 收尾：跨境字段统一走外挂服务读取（外挂优先、回退主表）
        var customs = await customsInfo.GetForOrderAsync(order);
        if (string.IsNullOrWhiteSpace(customs.DestinationCountry)) return (true, null, null); // 国内单不校验

        var lines = new List<DeclareLine>();
        var errors = new List<string>();
        foreach (var item in order.Items)
        {
            var cp = item.PlmProductId.HasValue
                ? await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == item.PlmProductId.Value)
                : null;
            var hs = cp?.HsCode;
            var en = cp?.DeclareNameEn;
            var value = cp?.DeclareValue ?? 0m;
            if (string.IsNullOrWhiteSpace(hs)) errors.Add($"{item.ProductName} 缺 HS Code");
            if (string.IsNullOrWhiteSpace(en)) errors.Add($"{item.ProductName} 缺英文申报名");
            if (value <= 0) errors.Add($"{item.ProductName} 申报价值非正数");
            lines.Add(new DeclareLine(item.PlmProductId, item.ProductName, item.RequestedQty, hs, en, value));
        }
        if (errors.Count > 0) return (false, string.Join("；", errors), null);
        return (true, null, new { destinationCountry = customs.DestinationCountry, lines });
    }

    /// <summary>CB-20 打包称重：写实重/体积/包裹数，并生成申报快照 JSON。</summary>
    public async Task<(WmsOutboundOrder? Order, string? Error)> PackAsync(
        long id, decimal weightKg, decimal volumeM3, int parcelCount)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status != "pending") return (null, "仅待出库单可打包称重");
        if (weightKg <= 0 || volumeM3 < 0 || parcelCount < 1) return (null, "实重/包裹数必须为正，体积不得为负");

        var (ok, error, snapshot) = await ValidateDeclarationAsync(id);
        if (!ok) return (null, error);

        order.PackageWeight = weightKg;
        order.PackageVolume = volumeM3;
        order.ParcelCount = parcelCount;
        if (snapshot != null) order.DeclareInfoJson = JsonSerializer.Serialize(snapshot);
        await db.SaveChangesAsync();
        return (order, null);
    }

    /// <summary>CB-20 多包裹拆包：按包裹数均摊实重/体积，明细按数量分摊到各包裹。</summary>
    public async Task<object?> GetParcelsAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return null;
        var customs = await customsInfo.GetForOrderAsync(order);
        if (customs.ParcelCount < 1) return null;
        var n = customs.ParcelCount;
        var parcels = Enumerable.Range(1, n).Select(i => new
        {
            parcelNo = i,
            weightKg = Math.Round(customs.PackageWeight / n, 4),
            volumeM3 = Math.Round(customs.PackageVolume / n, 4),
            items = order.Items.Select(x => new
            {
                x.ProductName,
                qty = Math.Round(x.RequestedQty / n, 4),
            }).ToList(),
        }).ToList();
        return new { outboundCode = order.OutboundCode, parcelCount = n, parcels };
    }

    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize, string? keyword = null, string? rules = null)
    {
        var q = db.OutboundOrders.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            q = q.Where(x => x.OutboundCode.Contains(k)
                          || (x.Recipient != null && x.Recipient.Contains(k))
                          || (x.Remark != null && x.Remark.Contains(k)));
        }

        q = WmsFilterSpecs.Apply(q, rules);
        var total = await q.CountAsync();
        var list = await q.OrderByDescending(x => x.CreatedAt).Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        await umc.FillOperatorsAsync(list);
        return new { rows = list, total };
    }

    public async Task<WmsOutboundOrder?> GetByIdAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).Include(x => x.Warehouse).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is not null) await umc.FillOperatorsAsync([order]);
        return order;
    }

    public async Task<WmsOutboundOrder> CreateAsync(WmsOutboundOrder req, long userId)
    {
        req.OutboundCode = $"OUT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        if (!StockTypes.IsValid(req.StockType)) req.StockType = StockTypes.DutyPaid;
        // FIX-07：贸易术语规范化，非法值兜底 DDP；DDU 为合法值按原样保留。
        req.Incoterm = Incoterms.IsValid(req.Incoterm) ? Incoterms.Normalize(req.Incoterm) : Incoterms.Ddp;
        req.Status = "pending";
        req.CreatedBy = userId;
        req.CreatedAt = DateTime.UtcNow;
        db.OutboundOrders.Add(req);
        await db.SaveChangesAsync();
        return req;
    }

    /// <summary>
    /// 出库发货。任何缺货 / 合规拦截都会整体拒绝，不扣库存、不改状态、不发 webhook。
    /// </summary>
    public async Task<(WmsOutboundOrder? Order, string? Error)> ShipAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status != "pending") return (null, "仅待出库单可发货");
        // CB-24：被拦截的出库单禁止发货（需先 release）
        if (order.HoldStatus == "held") return (null, "出库单被拦截，需先解除拦截");

        // CB-20 验收：跨境单缺 HS Code / 申报价值不得出库。
        // 阶段 2 收尾：目的国从外挂服务读取，决定是否为跨境单。
        var customs = await customsInfo.GetForOrderAsync(order);
        if (!string.IsNullOrWhiteSpace(customs.DestinationCountry))
        {
            var (ok, error, _) = await ValidateDeclarationAsync(id);
            if (!ok) return (null, $"申报信息不完整：{error}");

            // FIX-03：禁限运合规校验（电池/液体/粉末/品牌侵权），逐行校验所有商品，
            // block 级违规拒绝发货。
            var allViolations = new List<ComplianceViolation>();
            foreach (var item in order.Items)
            {
                if (!item.PlmProductId.HasValue) continue;
                var result = await compliance.ValidateAsync(new ComplianceCheckRequest(
                    item.PlmProductId.Value, customs.DestinationCountry!));
                allViolations.AddRange(result.Violations);
            }
            if (allViolations.Any(x => x.Severity == "block"))
            {
                var reasons = string.Join("；", allViolations.Where(x => x.Severity == "block")
                    .Select(v => $"{v.Code} {v.Message}"));
                return (null, $"合规校验未通过，禁止出库：{reasons}");
            }
        }

        // FIX-02：先做完整库存预检，任一行不足则整体拒绝，避免扣一半才发现缺货。
        var stockType = StockTypes.Normalize(order.StockType);
        // 阶段 3.4：出库单 StockType 单值派生为双维度后入库存查询（不跨监管态消耗）。
        var (outQuality, outCustoms) = StockDimensionMapper.FromStockType(stockType);
        var shortfalls = new List<string>();
        var plans = new List<(WmsOutboundItem Item, List<(WmsInventory Inv, decimal Qty)> Allocations)>();
        foreach (var item in order.Items)
        {
            var invs = await db.Inventories
                .Where(x => x.WarehouseId == order.WarehouseId
                    && x.StockStatus == outQuality && x.CustomsStatus == outCustoms
                    && ((x.PlmProductId == item.PlmProductId && (string.IsNullOrWhiteSpace(item.ProductName) || x.ProductName == item.ProductName))
                        || (x.PlmProductId == null && x.ProductName == item.ProductName)))
                .ToListAsync();
            var available = invs.Sum(x => Math.Max(0, x.Quantity - x.LockedQuantity));
            if (available < item.RequestedQty)
                shortfalls.Add($"{item.ProductName} 需 {item.RequestedQty}，可用 {available}（仓库/库存属性 {stockType}）");

            var batchById = invs.Where(x => x.BatchId.HasValue).Select(x => x.BatchId!.Value).Distinct().ToArray();
            var batches = batchById.Length == 0
                ? new Dictionary<long, DateTime?>()
                : await db.Batches
                    .Where(b => batchById.Contains(b.BatchId))
                    .ToDictionaryAsync(b => b.BatchId, b => b.ExpireDate);

            // FEFO：按批次效期升序；无批次/无有效期的排最后
            var ordered = invs
                .OrderBy(x => x.BatchId.HasValue && batches.TryGetValue(x.BatchId.Value, out var d) && d.HasValue
                    ? d.Value : DateTime.MaxValue)
                .ToList();

            var allocations = new List<(WmsInventory, decimal)>();
            var remaining = item.RequestedQty;
            foreach (var inv in ordered)
            {
                if (remaining <= 0) break;
                var usable = Math.Max(0, inv.Quantity - inv.LockedQuantity);
                var take = Math.Min(usable, remaining);
                if (take <= 0) continue;
                allocations.Add((inv, take));
                remaining -= take;
            }
            plans.Add((item, allocations));
        }
        if (shortfalls.Count > 0)
            return (null, $"库存不足，禁止发货：{string.Join("；", shortfalls)}");

        // 预检通过后才真正扣减，逐行写流水账
        var cogsAmount = 0m;
        foreach (var (item, allocations) in plans)
        {
            foreach (var (inv, qty) in allocations)
            {
                cogsAmount += qty * inv.AverageCost;
                var (_, error) = await ledger.AdjustAsync(inv, -qty, "OUTBOUND", order.OutboundCode, "out", order.CreatedBy);
                if (error is not null) return (null, error);
            }
            item.ShippedQty = item.RequestedQty;
        }

        order.Status = "shipped";
        order.ShippedAt = DateTime.UtcNow;
        WmsOutboxMessage? omsCallback = null;
        WmsOutboxMessage? cogsCallback = null;
        if (order.OmsOrderId.HasValue)
        {
            omsCallback = outbox.Add("OMS", "/api/webhook/wms/shipped", new
            {
                omsOrderId = order.OmsOrderId.Value,
                wmsOutboundOrderId = order.OutboundId,
                shippedAt = order.ShippedAt,
            });
        }
        if (cogsAmount > 0)
        {
            cogsCallback = outbox.Add("FIN", "/api/webhook/wms-cogs", new
            {
                outboundCode = order.OutboundCode,
                amount = Math.Round(cogsAmount, 4),
                shippedAt = order.ShippedAt,
            });
        }
        await db.SaveChangesAsync();

        if (order.CrmContractId.HasValue)
        {
            webhook.PostToCrm("/api/webhook/ship-confirm", new
            {
                CrmContractId = order.CrmContractId.Value,
                ShippedAt = order.ShippedAt
            });
        }
        if (omsCallback is not null)
            await outbox.TryDeliverAsync(omsCallback);
        if (cogsCallback is not null)
            await outbox.TryDeliverAsync(cogsCallback);
        return (order, null);
    }
}

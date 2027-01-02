using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 生产领料与齐套发料（蔡明）：
/// MES 次日计划 → BOM 展开 → 齐套看板（绿=可配料）→ 释放配套拣选波次（"配餐"而非"撒胡椒面"）。
/// 余料优先：同规格余料台账先预占，不足部分才锁定主库新料。
/// 交接区 PDA 扫投料单 + 逐件物料扫码，「单、料、量」一致才放行；漏扫不放行。
/// 交接后库存所有权由仓库转移到车间：主库扣减，线边仓 LS-IN 以 in_production 增加（不计齐套）。
/// 所有库存增减统一经 StockLedgerService 留流水账。
/// </summary>
public class ProductionPickingService(WmsDbContext db, StockLedgerService ledger, KittingService kitting)
{
    private static readonly string[] ActiveWaveStatuses = ["released", "picking"];

    // ── 齐套看板 ─────────────────────────────────────────────

    /// <summary>
    /// 齐套看板：契约生产工单逐单实时卷积（含损耗率），
    /// complete → green（可配料）；rate ≥ 0.5 → yellow（部分齐套）；否则 red。
    /// 附最新波次状态，供看板展示「已释放/拣选中/已交接」。
    /// </summary>
    public async Task<object> KittingBoardAsync(long? warehouseId)
    {
        var waves = await db.PickWaves.AsNoTracking()
            .Where(x => warehouseId == null || x.WarehouseId == warehouseId)
            .OrderByDescending(x => x.WaveId).ToListAsync();
        var rows = new List<object>();
        foreach (var wo in DemoCompanyProfile.ProductionOrders)
        {
            var result = await kitting.ComputeAsync(wo.SkuCode, wo.PlannedQty);
            var light = result.Complete ? "green" : result.Rate >= 0.5m ? "yellow" : "red";
            var wave = waves.FirstOrDefault(x => x.WorkOrderCode == wo.Code);
            rows.Add(new
            {
                workOrderCode = wo.Code,
                mesWorkOrderId = DemoCompanyProfile.WorkOrderIdFor(wo.Code),
                skuCode = wo.SkuCode,
                productName = DemoCompanyProfile.Products.FirstOrDefault(p => p.SkuCode == wo.SkuCode).ProductName ?? wo.SkuCode,
                workshop = wo.Workshop,
                plannedQty = wo.PlannedQty,
                plannedStart = wo.PlannedStart,
                status = wo.Status,
                kittingRate = result.Rate,
                kittingComplete = result.Complete,
                light,
                totalLines = result.TotalLines,
                satisfiedLines = result.SatisfiedLines,
                shortages = result.Shortages,
                lines = result.Lines,
                latestWave = wave is null ? null : new
                {
                    wave.WaveId, wave.WaveNo, wave.Status, wave.FeedDocNo, wave.CreatedAt, wave.HandoverAt,
                },
            });
        }
        return new { rows, total = rows.Count };
    }

    // ── 波次查询 ─────────────────────────────────────────────

    public async Task<object> GetWavesAsync(long? warehouseId, string? status)
    {
        var q = db.PickWaves.Include(x => x.Items).AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.WaveId).Take(200).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<WmsPickWave?> GetWaveAsync(long waveId) =>
        await db.PickWaves.Include(x => x.Items).FirstOrDefaultAsync(x => x.WaveId == waveId);

    // ── 释放波次（齐套门禁 + 余料优先 + 主库锁定）─────────────

    public async Task<(WmsPickWave? Wave, string? Error)> ReleaseWaveAsync(ReleaseWaveRequest req, long userId)
    {
        var workOrderCode = req.WorkOrderCode?.Trim() ?? "";
        var wo = DemoCompanyProfile.FindProductionOrder(workOrderCode);
        if (wo is null) return (null, $"工单 {workOrderCode} 不存在（契约生产计划）");
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (warehouse is null) return (null, "仓库不存在");

        var plannedQty = req.PlannedQty ?? wo.PlannedQty;
        if (plannedQty <= 0) return (null, "配料数量必须大于 0");

        // 同工单禁止重复活跃波次，避免同一批料被配两次。
        var dup = await db.PickWaves.AnyAsync(x => x.WarehouseId == req.WarehouseId
            && x.WorkOrderCode == workOrderCode && ActiveWaveStatuses.Contains(x.Status));
        if (dup) return (null, $"工单 {workOrderCode} 已有活跃波次，不能重复释放");

        // 齐套门禁：缺料禁止释放（看板红灯/黄灯不允许配料）。
        var result = await kitting.ComputeAsync(wo.SkuCode, plannedQty);
        if (!result.HasBom)
            return (null, $"该 SKU 未定义 BOM，无法进行齐套校验：{wo.SkuCode}");
        if (!result.Complete)
        {
            var missing = string.Join("、", result.Shortages.Select(s => $"{s.MaterialCode} 缺 {s.Shortage}{s.Unit}"));
            return (null, $"齐套不足，禁止释放波次：{missing}");
        }

        var wave = new WmsPickWave
        {
            WaveNo = $"WV-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            WarehouseId = req.WarehouseId,
            MesWorkOrderId = DemoCompanyProfile.WorkOrderIdFor(workOrderCode),
            WorkOrderCode = workOrderCode,
            SkuCode = wo.SkuCode,
            ProductName = DemoCompanyProfile.Products.FirstOrDefault(p => p.SkuCode == wo.SkuCode).ProductName ?? wo.SkuCode,
            PlannedQty = plannedQty,
            Status = "released",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Remark = req.Remark,
        };

        foreach (var line in result.Lines)
        {
            var item = new WmsPickWaveItem
            {
                MaterialCode = line.MaterialCode,
                MaterialName = line.MaterialName,
                Unit = line.Unit,
                RequiredQty = line.Required,
                PickedQty = 0,
            };

            // 余料优先：同物料 in_stock 余料按可用量（Quantity − ReservedQty）预占。
            var remnants = await db.Remnants
                .Where(x => x.WarehouseId == req.WarehouseId && x.MaterialCode == line.MaterialCode
                            && x.Status == "in_stock" && x.Quantity - x.ReservedQty > 0)
                .OrderBy(x => x.RemnantId).ToListAsync();
            var need = line.Required;
            foreach (var remnant in remnants)
            {
                if (need <= 0) break;
                var take = Math.Min(need, remnant.Quantity - remnant.ReservedQty);
                remnant.ReservedQty += take;
                remnant.UpdatedAt = DateTime.UtcNow;
                item.RemnantQty += take;
                item.RemnantId ??= remnant.RemnantId;
                need -= take;
            }

            // 主库锁定量 = 需求 − 余料预占；逐行锁定 available/none 库存（防被其他出库挪用）。
            item.LockedQty = need;
            if (need > 0)
            {
                var rows = await db.Inventories
                    .Where(x => x.WarehouseId == req.WarehouseId && x.ProductCode == line.MaterialCode
                                && x.StockStatus == StockStatuses.Available
                                && x.CustomsStatus != CustomsStatuses.Bonded
                                && x.Quantity - x.LockedQuantity > 0)
                    .OrderBy(x => x.LocationId == null ? 1 : 0).ThenBy(x => x.InventoryId)
                    .ToListAsync();
                var remaining = need;
                foreach (var inv in rows)
                {
                    if (remaining <= 0) break;
                    var take = Math.Min(remaining, inv.Quantity - inv.LockedQuantity);
                    inv.LockedQuantity += take;
                    inv.UpdatedAt = DateTime.UtcNow;
                    item.SourceLocationId ??= inv.LocationId;
                    remaining -= take;
                }
                if (remaining > 0)
                    return (null, $"物料 {line.MaterialCode} 可锁定库存不足（需 {need}，缺 {remaining}）");
            }

            wave.Items.Add(item);
        }

        db.PickWaves.Add(wave);
        await db.SaveChangesAsync();
        return (wave, null);
    }

    // ── 扫码拣选 ─────────────────────────────────────────────

    /// <summary>PDA 逐件扫码累计；扫到波次外物料或超出需求量一律拒绝。</summary>
    public async Task<(WmsPickWave? Wave, string? Error)> ScanPickAsync(
        long waveId, string materialCode, decimal quantity, long userId)
    {
        if (quantity <= 0) return (null, "扫码数量必须大于 0");
        var wave = await db.PickWaves.Include(x => x.Items).FirstOrDefaultAsync(x => x.WaveId == waveId);
        if (wave is null) return (null, "波次不存在");
        if (!ActiveWaveStatuses.Contains(wave.Status)) return (null, $"波次状态 {wave.Status}，不能拣选");

        var code = materialCode?.Trim() ?? "";
        var item = wave.Items.FirstOrDefault(x => x.MaterialCode == code);
        if (item is null) return (null, $"波次不含物料 {code}，已拦截（请核对配餐清单）");
        if (item.PickedQty + quantity > item.RequiredQty)
            return (null, $"物料 {code} 超出需求：已扫 {item.PickedQty} + 本次 {quantity} > 需求 {item.RequiredQty}，已拦截");

        item.PickedQty += quantity;
        item.ScannedAt = DateTime.UtcNow;
        wave.Status = "picking";
        await db.SaveChangesAsync();
        return (wave, null);
    }

    // ── 交接（漏扫不放行 + 所有权转移）────────────────────────

    /// <summary>
    /// 交接区放行：必须扫投料单号；逐行核对「单、料、量」——任何一行未扫齐即拦截并列出漏扫清单。
    /// 通过后：主库解锁并扣减锁定量，余料台账扣减预占，线边仓 LS-IN 以 in_production 增加全量需求。
    /// </summary>
    public async Task<(WmsPickWave? Wave, string? Error)> HandoverAsync(long waveId, string feedDocNo, long userId)
    {
        var wave = await db.PickWaves.Include(x => x.Items).FirstOrDefaultAsync(x => x.WaveId == waveId);
        if (wave is null) return (null, "波次不存在");
        if (!ActiveWaveStatuses.Contains(wave.Status)) return (null, $"波次状态 {wave.Status}，不能交接");
        if (string.IsNullOrWhiteSpace(feedDocNo)) return (null, "请先扫描投料单号（交接必须单料对应）");

        var missing = wave.Items.Where(x => x.PickedQty < x.RequiredQty).ToList();
        if (missing.Count > 0)
        {
            var list = string.Join("、", missing.Select(x => $"{x.MaterialCode} 已扫 {x.PickedQty}/{x.RequiredQty}"));
            return (null, $"漏扫不放行：{list}");
        }

        var lineWh = await db.Warehouses.FirstOrDefaultAsync(x =>
            x.WarehouseCode == DemoCompanyProfile.ProductionWarehouse.LineSideWarehouseCode);
        if (lineWh is null) return (null, "线边仓不存在，无法完成所有权转移");
        var lsIn = await db.Locations.FirstOrDefaultAsync(x => x.WarehouseId == lineWh.WarehouseId
            && x.LocationCode == DemoCompanyProfile.ProductionWarehouse.LineInLocation);
        if (lsIn is null) return (null, "线边仓接收位 LS-IN 不存在");

        foreach (var item in wave.Items)
        {
            // 主库：解锁并扣减本波次锁定量（余料部分走独立台账，不占主库可用库存），逐笔留流水。
            var rows = await db.Inventories
                .Where(x => x.WarehouseId == wave.WarehouseId && x.ProductCode == item.MaterialCode
                            && x.StockStatus == StockStatuses.Available && x.LockedQuantity > 0)
                .OrderByDescending(x => x.LocationId != null).ThenBy(x => x.InventoryId)
                .ToListAsync();
            var remaining = item.LockedQty;
            foreach (var inv in rows)
            {
                if (remaining <= 0) break;
                var take = Math.Min(remaining, inv.LockedQuantity);
                inv.LockedQuantity -= take;
                var (_, err) = await ledger.AdjustAsync(inv, -take, "PROD_ISSUE", wave.WaveNo, "out", userId,
                    $"齐套发料交接 {wave.WorkOrderCode} → 车间");
                if (err is not null) return (null, err);
                remaining -= take;
            }
            if (remaining > 0)
                return (null, $"物料 {item.MaterialCode} 锁定库存不足，交接失败（缺 {remaining}）");

            // 余料台账：扣减实物与预占；用尽转 consumed。
            if (item.RemnantQty > 0 && item.RemnantId.HasValue)
            {
                var remnant = await db.Remnants.FirstOrDefaultAsync(x => x.RemnantId == item.RemnantId.Value);
                if (remnant is not null)
                {
                    remnant.Quantity -= item.RemnantQty;
                    remnant.ReservedQty = Math.Max(0, remnant.ReservedQty - item.RemnantQty);
                    if (remnant.Quantity <= 0) remnant.Status = "consumed";
                    remnant.UpdatedAt = DateTime.UtcNow;
                }
            }

            // 线边仓：所有权转移到车间（in_production 不计齐套，避免干扰主库可用口径）。
            var mat = DemoCompanyProfile.Materials.FirstOrDefault(m => m.Code == item.MaterialCode);
            var dst = await ledger.FindByDimensionsAsync(lineWh.WarehouseId, null,
                mat.Name ?? item.MaterialName, StockStatuses.InProduction, CustomsStatuses.None,
                lsIn.LocationId, createIfMissing: true,
                productCode: item.MaterialCode, unit: item.Unit);
            if (dst is null) return (null, "线边库存行建立失败");
            var (_, inErr) = await ledger.AdjustAsync(dst, item.RequiredQty, "PROD_ISSUE", wave.WaveNo, "in", userId,
                $"车间接收 {wave.WorkOrderCode} 投料单 {feedDocNo}");
            if (inErr is not null) return (null, inErr);
        }

        wave.Status = "handed_over";
        wave.FeedDocNo = feedDocNo.Trim();
        wave.HandoverAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (wave, null);
    }

    // ── 取消波次（解锁 + 释放余料预占）────────────────────────

    public async Task<(WmsPickWave? Wave, string? Error)> CancelWaveAsync(long waveId)
    {
        var wave = await db.PickWaves.Include(x => x.Items).FirstOrDefaultAsync(x => x.WaveId == waveId);
        if (wave is null) return (null, "波次不存在");
        if (!ActiveWaveStatuses.Contains(wave.Status)) return (null, $"波次状态 {wave.Status}，不能取消");

        foreach (var item in wave.Items)
        {
            if (item.LockedQty > 0)
            {
                var rows = await db.Inventories
                    .Where(x => x.WarehouseId == wave.WarehouseId && x.ProductCode == item.MaterialCode
                                && x.StockStatus == StockStatuses.Available && x.LockedQuantity > 0)
                    .OrderByDescending(x => x.LocationId != null).ThenBy(x => x.InventoryId)
                    .ToListAsync();
                var remaining = item.LockedQty;
                foreach (var inv in rows)
                {
                    if (remaining <= 0) break;
                    var take = Math.Min(remaining, inv.LockedQuantity);
                    inv.LockedQuantity -= take;
                    inv.UpdatedAt = DateTime.UtcNow;
                    remaining -= take;
                }
            }
            if (item.RemnantQty > 0 && item.RemnantId.HasValue)
            {
                var remnant = await db.Remnants.FirstOrDefaultAsync(x => x.RemnantId == item.RemnantId.Value);
                if (remnant is not null)
                {
                    remnant.ReservedQty = Math.Max(0, remnant.ReservedQty - item.RemnantQty);
                    remnant.UpdatedAt = DateTime.UtcNow;
                }
            }
        }

        wave.Status = "cancelled";
        await db.SaveChangesAsync();
        return (wave, null);
    }
}

public sealed record ReleaseWaveRequest(
    long WarehouseId, string WorkOrderCode, decimal? PlannedQty = null, string? Remark = null);
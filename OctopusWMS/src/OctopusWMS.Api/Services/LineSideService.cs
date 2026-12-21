using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 线边仓触发式补料（蔡明）：
/// 工位库位 × 物料维护 min/max 存量规则（双箱法 two_bin / 电子看板 kanban）。
/// 线边消耗到触发线（当前存量 &lt; MinQty）自动生成 JIT 补料工单（补到 MaxQty），推送到仓库主管终端。
/// 配送时扫线边库位码 + 物料码，系统同步扣减主库、增加线边仓（in_production），逐笔留流水。
/// </summary>
public class LineSideService(WmsDbContext db, StockLedgerService ledger)
{
    // ── 规则维护 ─────────────────────────────────────────────

    public async Task<object> GetRulesAsync(long? warehouseId)
    {
        var q = db.LineSideRules.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        var rules = await q.OrderBy(x => x.RuleId).ToListAsync();
        var rows = new List<object>();
        foreach (var rule in rules)
        {
            var current = await CurrentQtyAsync(rule.WarehouseId, rule.LocationId, rule.MaterialCode);
            var loc = await db.Locations.AsNoTracking().FirstOrDefaultAsync(x => x.LocationId == rule.LocationId);
            var pendingJit = await db.JitReplenishments.AsNoTracking().FirstOrDefaultAsync(x =>
                x.TargetLocationId == rule.LocationId && x.MaterialCode == rule.MaterialCode && x.Status == "pending");
            rows.Add(new
            {
                ruleId = rule.RuleId, warehouseId = rule.WarehouseId, locationId = rule.LocationId,
                locationCode = loc?.LocationCode,
                materialCode = rule.MaterialCode, materialName = rule.MaterialName, unit = rule.Unit,
                minQty = rule.MinQty, maxQty = rule.MaxQty, triggerMode = rule.TriggerMode, isActive = rule.IsActive,
                currentQty = current,
                belowMin = current < rule.MinQty,
                pendingJit = pendingJit is null ? null : new { jitId = pendingJit.JitId, jitNo = pendingJit.JitNo, quantity = pendingJit.Quantity },
            });
        }
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsLineSideRule? Rule, string? Error)> UpsertRuleAsync(UpsertLineSideRuleRequest req, long userId)
    {
        if (req.MinQty < 0 || req.MaxQty <= 0 || req.MinQty >= req.MaxQty)
            return (null, "存量规则不合法：需 0 ≤ 最小存量 < 最大存量");
        var loc = await db.Locations.FirstOrDefaultAsync(x =>
            x.LocationId == req.LocationId && x.WarehouseId == req.WarehouseId);
        if (loc is null) return (null, "线边库位不存在或不属于该仓库");
        var code = req.MaterialCode?.Trim() ?? "";
        if (code.Length == 0) return (null, "物料编码不能为空");
        var mat = DemoCompanyProfile.Materials.FirstOrDefault(m => m.Code == code);

        var rule = await db.LineSideRules.FirstOrDefaultAsync(x =>
            x.LocationId == req.LocationId && x.MaterialCode == code);
        if (rule is null)
        {
            rule = new WmsLineSideRule
            {
                WarehouseId = req.WarehouseId,
                LocationId = req.LocationId,
                MaterialCode = code,
                MaterialName = mat.Name ?? code,
                Unit = mat.Unit,
                CreatedAt = DateTime.UtcNow,
            };
            db.LineSideRules.Add(rule);
        }
        rule.MinQty = req.MinQty;
        rule.MaxQty = req.MaxQty;
        rule.TriggerMode = req.TriggerMode == "kanban" ? "kanban" : "two_bin";
        rule.IsActive = req.IsActive;
        rule.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (rule, null);
    }

    // ── 触发检查（消耗到线自动生成 JIT）──────────────────────

    /// <summary>
    /// 逐规则检查线边存量：低于 MinQty 且无在途 JIT 时自动生成补料工单（补到 MaxQty）。
    /// 返回看板行 + 本次新建的 JIT 清单。
    /// </summary>
    public async Task<object> CheckTriggersAsync(long? warehouseId)
    {
        var q = db.LineSideRules.Where(x => x.IsActive);
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        var rules = await q.OrderBy(x => x.RuleId).ToListAsync();
        var created = new List<WmsJitReplenishment>();
        var rows = new List<object>();
        foreach (var rule in rules)
        {
            var current = await CurrentQtyAsync(rule.WarehouseId, rule.LocationId, rule.MaterialCode);
            var belowMin = current < rule.MinQty;
            var pending = await db.JitReplenishments.FirstOrDefaultAsync(x =>
                x.TargetLocationId == rule.LocationId && x.MaterialCode == rule.MaterialCode && x.Status == "pending");
            if (belowMin && pending is null)
            {
                var sourceWh = await db.Warehouses.FirstOrDefaultAsync(x =>
                    x.WarehouseCode == DemoCompanyProfile.ProductionWarehouse.MainWarehouseCode);
                if (sourceWh is not null)
                {
                    var jit = new WmsJitReplenishment
                    {
                        JitNo = $"JIT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                        SourceWarehouseId = sourceWh.WarehouseId,
                        TargetWarehouseId = rule.WarehouseId,
                        TargetLocationId = rule.LocationId,
                        MaterialCode = rule.MaterialCode,
                        MaterialName = rule.MaterialName,
                        Unit = rule.Unit,
                        Quantity = rule.MaxQty - current,
                        TriggerType = rule.TriggerMode == "kanban" ? "kanban" : "min_max",
                        TriggerRefNo = $"RULE-{rule.RuleId}",
                        Status = "pending",
                        CreatedAt = DateTime.UtcNow,
                        Remark = $"线边存量 {current} 低于触发线 {rule.MinQty}，补至 {rule.MaxQty}",
                    };
                    db.JitReplenishments.Add(jit);
                    created.Add(jit);
                    pending = jit;
                }
            }
            var loc = await db.Locations.AsNoTracking().FirstOrDefaultAsync(x => x.LocationId == rule.LocationId);
            rows.Add(new
            {
                ruleId = rule.RuleId, locationId = rule.LocationId, locationCode = loc?.LocationCode,
                materialCode = rule.MaterialCode, materialName = rule.MaterialName, unit = rule.Unit,
                minQty = rule.MinQty, maxQty = rule.MaxQty, triggerMode = rule.TriggerMode,
                currentQty = current, belowMin,
                pendingJit = pending is null ? null : new { jitId = pending.JitId, jitNo = pending.JitNo, quantity = pending.Quantity, status = pending.Status },
            });
        }
        await db.SaveChangesAsync();
        return new { rows, created, total = rows.Count };
    }

    // ── JIT 工单 ─────────────────────────────────────────────

    public async Task<object> GetJitListAsync(long? warehouseId, string? status)
    {
        var q = db.JitReplenishments.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.TargetWarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.JitId).Take(200).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>手工触发补料（电子看板人工亮灯 / 临时加量）。</summary>
    public async Task<(WmsJitReplenishment? Jit, string? Error)> TriggerManualAsync(long ruleId, decimal? quantity, long userId)
    {
        var rule = await db.LineSideRules.FirstOrDefaultAsync(x => x.RuleId == ruleId);
        if (rule is null) return (null, "线边规则不存在");
        var current = await CurrentQtyAsync(rule.WarehouseId, rule.LocationId, rule.MaterialCode);
        var qty = quantity ?? rule.MaxQty - current;
        if (qty <= 0) return (null, "补料数量必须大于 0（线边存量已达上限）");
        var dup = await db.JitReplenishments.AnyAsync(x =>
            x.TargetLocationId == rule.LocationId && x.MaterialCode == rule.MaterialCode && x.Status == "pending");
        if (dup) return (null, "该工位已有在途补料工单，不能重复触发");
        var sourceWh = await db.Warehouses.FirstOrDefaultAsync(x =>
            x.WarehouseCode == DemoCompanyProfile.ProductionWarehouse.MainWarehouseCode);
        if (sourceWh is null) return (null, "生产主仓不存在");

        var jit = new WmsJitReplenishment
        {
            JitNo = $"JIT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            SourceWarehouseId = sourceWh.WarehouseId,
            TargetWarehouseId = rule.WarehouseId,
            TargetLocationId = rule.LocationId,
            MaterialCode = rule.MaterialCode,
            MaterialName = rule.MaterialName,
            Unit = rule.Unit,
            Quantity = qty,
            TriggerType = "manual",
            TriggerRefNo = $"RULE-{rule.RuleId}",
            Status = "pending",
            CreatedAt = DateTime.UtcNow,
            OperatorId = userId,
        };
        db.JitReplenishments.Add(jit);
        await db.SaveChangesAsync();
        return (jit, null);
    }

    /// <summary>
    /// 配送确认：扫线边库位码 + 物料码，与工单不符一律拦截。
    /// 通过后主库扣减（available）、线边仓增加（in_production），所有权同步转移。
    /// </summary>
    public async Task<(WmsJitReplenishment? Jit, string? Error)> DeliverAsync(
        long jitId, string locationCode, string materialCode, long userId)
    {
        var jit = await db.JitReplenishments.FirstOrDefaultAsync(x => x.JitId == jitId);
        if (jit is null) return (null, "补料工单不存在");
        if (jit.Status != "pending") return (null, $"工单状态 {jit.Status}，不能配送");

        var locCode = locationCode?.Trim() ?? "";
        var loc = await db.Locations.FirstOrDefaultAsync(x =>
            x.WarehouseId == jit.TargetWarehouseId && x.LocationCode == locCode);
        if (loc is null) return (null, $"线边库位 {locCode} 不存在");
        if (loc.LocationId != jit.TargetLocationId)
        {
            var target = await db.Locations.FirstOrDefaultAsync(x => x.LocationId == jit.TargetLocationId);
            return (null, $"库位不符：工单要求 {target?.LocationCode}，扫描 {locCode}，已拦截");
        }
        if (!string.Equals(jit.MaterialCode, materialCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            return (null, $"物料条码不符：工单要求 {jit.MaterialCode}，扫描 {materialCode}，已拦截");

        // 主库扣减：优先有库位的行，其次无库位行；可用量（扣锁定）不足即拦截。
        var rows = await db.Inventories
            .Where(x => x.WarehouseId == jit.SourceWarehouseId && x.ProductCode == jit.MaterialCode
                        && x.StockStatus == StockStatuses.Available
                        && x.CustomsStatus != CustomsStatuses.Bonded
                        && x.Quantity - x.LockedQuantity > 0)
            .OrderBy(x => x.LocationId == null ? 1 : 0).ThenBy(x => x.InventoryId)
            .ToListAsync();
        var remaining = jit.Quantity;
        foreach (var inv in rows)
        {
            if (remaining <= 0) break;
            var take = Math.Min(remaining, inv.Quantity - inv.LockedQuantity);
            var (_, err) = await ledger.AdjustAsync(inv, -take, "JIT_REPLEN", jit.JitNo, "out", userId,
                $"线边补料 → {locCode}");
            if (err is not null) return (null, err);
            remaining -= take;
        }
        if (remaining > 0) return (null, $"主库可用库存不足（{jit.MaterialCode} 缺 {remaining}），补料拦截");

        var dst = await ledger.FindByDimensionsAsync(jit.TargetWarehouseId, null, jit.MaterialName,
            StockStatuses.InProduction, CustomsStatuses.None, loc.LocationId, createIfMissing: true,
            productCode: jit.MaterialCode, unit: jit.Unit);
        if (dst is null) return (null, "线边库存行建立失败");
        var (_, inErr) = await ledger.AdjustAsync(dst, jit.Quantity, "JIT_REPLEN", jit.JitNo, "in", userId,
            $"线边接收 {locCode}");
        if (inErr is not null) return (null, inErr);

        jit.Status = "done";
        jit.OperatorId = userId;
        jit.DeliveredAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (jit, null);
    }

    public async Task<(WmsJitReplenishment? Jit, string? Error)> CancelAsync(long jitId)
    {
        var jit = await db.JitReplenishments.FirstOrDefaultAsync(x => x.JitId == jitId);
        if (jit is null) return (null, "补料工单不存在");
        if (jit.Status != "pending") return (null, $"工单状态 {jit.Status}，不能取消");
        jit.Status = "cancelled";
        await db.SaveChangesAsync();
        return (jit, null);
    }

    /// <summary>线边当前存量：in_production 态、指定库位与物料（线边库存不计齐套）。</summary>
    private async Task<decimal> CurrentQtyAsync(long warehouseId, long locationId, string materialCode) =>
        await db.Inventories.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && x.LocationId == locationId
                        && x.ProductCode == materialCode && x.StockStatus == StockStatuses.InProduction)
            .SumAsync(x => (decimal?)x.Quantity) ?? 0m;
}

public sealed record UpsertLineSideRuleRequest(
    long WarehouseId, long LocationId, string MaterialCode,
    decimal MinQty, decimal MaxQty, string TriggerMode = "two_bin", bool IsActive = true);
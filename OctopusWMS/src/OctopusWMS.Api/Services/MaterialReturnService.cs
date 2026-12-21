using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 退料闭环（蔡明）：工单完工后车间余料送回仓库待退料区，逐件扫码接收。
/// 系统按 BOM 理论损耗核算：应退 = 实发 − 理论消耗（按完工数卷积，含损耗率）。
/// 实退 &lt; 应退 → 预警「超耗」，必须车间说明原因才能闭环；
/// 实退 &gt; 应退 → 提示核查漏发/错发。
/// 闭环时：合格退料入 return 态待退料区并生成上架任务（回库转可用）；
/// 边角余料赋码入余料台账（专属货位 B-01-01），下次同规格工单优先领用。
/// </summary>
public class MaterialReturnService(WmsDbContext db, StockLedgerService ledger, PutawayService putaway)
{
    // ── 建单（按已交接波次核算应退）──────────────────────────

    public async Task<(WmsMaterialReturn? Return, string? Error)> CreateAsync(CreateReturnRequest req, long userId)
    {
        var workOrderCode = req.WorkOrderCode?.Trim() ?? "";
        var wo = DemoCompanyProfile.FindProductionOrder(workOrderCode);
        if (wo is null) return (null, $"工单 {workOrderCode} 不存在（契约生产计划）");
        if (req.CompletedQty <= 0) return (null, "完工数量必须大于 0");
        if (req.CompletedQty > wo.PlannedQty) return (null, $"完工数量不能超计划量 {wo.PlannedQty}");
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (warehouse is null) return (null, "仓库不存在");

        // 实发口径：该工单已交接波次的物料行合计（所有权已转车间的部分）。
        var waves = await db.PickWaves.Include(x => x.Items)
            .Where(x => x.WarehouseId == req.WarehouseId && x.WorkOrderCode == workOrderCode
                        && x.Status == "handed_over")
            .ToListAsync();
        if (waves.Count == 0) return (null, $"工单 {workOrderCode} 没有已交接的发料波次，无法核算退料");
        var issued = waves.SelectMany(x => x.Items)
            .GroupBy(x => x.MaterialCode)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.RequiredQty));

        var ret = new WmsMaterialReturn
        {
            ReturnNo = $"RT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            WarehouseId = req.WarehouseId,
            MesWorkOrderId = DemoCompanyProfile.WorkOrderIdFor(workOrderCode),
            WorkOrderCode = workOrderCode,
            Workshop = string.IsNullOrWhiteSpace(req.Workshop) ? wo.Workshop : req.Workshop.Trim(),
            CompletedQty = req.CompletedQty,
            Status = "requested",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Remark = req.Remark,
        };
        foreach (var (code, issuedQty) in issued.OrderBy(x => x.Key))
        {
            var consumed = DemoCompanyProfile.MaterialRequirementFor(wo.SkuCode, code, req.CompletedQty);
            var mat = DemoCompanyProfile.Materials.FirstOrDefault(m => m.Code == code);
            ret.Items.Add(new WmsMaterialReturnItem
            {
                MaterialCode = code,
                MaterialName = mat.Name ?? code,
                Unit = mat.Unit,
                IssuedQty = issuedQty,
                ConsumedQty = consumed,
                ExpectedRemnantQty = Math.Max(0, issuedQty - consumed),
                ReturnedQty = 0,
                DiffQty = 0,
            });
        }
        db.MaterialReturns.Add(ret);
        await db.SaveChangesAsync();
        return (ret, null);
    }

    public async Task<object> GetListAsync(long? warehouseId, string? status)
    {
        var q = db.MaterialReturns.Include(x => x.Items).AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.ReturnId).Take(200).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<WmsMaterialReturn?> GetAsync(long returnId) =>
        await db.MaterialReturns.Include(x => x.Items).FirstOrDefaultAsync(x => x.ReturnId == returnId);

    // ── 逐件扫码接收 ─────────────────────────────────────────

    public async Task<(WmsMaterialReturn? Return, string? Error)> ScanReceiveAsync(
        long returnId, string materialCode, decimal quantity, long userId)
    {
        if (quantity <= 0) return (null, "退料数量必须大于 0");
        var ret = await db.MaterialReturns.Include(x => x.Items).FirstOrDefaultAsync(x => x.ReturnId == returnId);
        if (ret is null) return (null, "退料单不存在");
        if (ret.Status is not ("requested" or "receiving")) return (null, $"退料单状态 {ret.Status}，不能接收");

        var code = materialCode?.Trim() ?? "";
        var item = ret.Items.FirstOrDefault(x => x.MaterialCode == code);
        if (item is null) return (null, $"退料单不含物料 {code}，已拦截（请核对发料清单）");
        item.ReturnedQty += quantity;
        item.ReceivedAt = DateTime.UtcNow;
        ret.Status = "receiving";
        await db.SaveChangesAsync();
        return (ret, null);
    }

    // ── 闭环（超耗必填原因 + 过账 + 余料赋码 + 上架任务）──────

    /// <summary>
    /// 确认闭环：差异 = 实退 − 应退。超耗（&lt;0）行必须提供车间说明原因；
    /// 偏多（&gt;0）行输出核查提示（漏发/错发）。
    /// 合格退料入 return 态待退料区并自动生成上架任务；余料部分赋码入台账。
    /// </summary>
    public async Task<(WmsMaterialReturn? Return, string? Error, List<string> Warnings)> CloseAsync(
        long returnId, List<CloseReturnItemInput> inputs, long userId)
    {
        var ret = await db.MaterialReturns.Include(x => x.Items).FirstOrDefaultAsync(x => x.ReturnId == returnId);
        if (ret is null) return (null, "退料单不存在", []);
        if (ret.Status is not ("requested" or "receiving")) return (null, $"退料单状态 {ret.Status}，不能闭环", []);

        var inputMap = (inputs ?? []).ToDictionary(x => x.MaterialCode?.Trim() ?? "", x => x);
        var warnings = new List<string>();

        // 先核算差异并校验超耗原因，全部通过才动库存。
        foreach (var item in ret.Items)
        {
            item.DiffQty = item.ReturnedQty - item.ExpectedRemnantQty;
            item.OverConsumption = item.DiffQty < 0;
            var input = inputMap.GetValueOrDefault(item.MaterialCode);
            if (item.OverConsumption)
            {
                var reason = input?.OverConsumptionReason?.Trim();
                if (string.IsNullOrWhiteSpace(reason))
                    return (null, $"物料 {item.MaterialCode} 超耗 {-item.DiffQty}{item.Unit}，必须车间说明原因后才能闭环", []);
                item.OverConsumptionReason = reason;
            }
            if (item.DiffQty > 0)
                warnings.Add($"物料 {item.MaterialCode} 实退多于应退 {item.DiffQty}{item.Unit}，请核查是否漏发/错发");

            var remnantQty = input?.RemnantQty ?? 0;
            if (remnantQty < 0 || remnantQty > item.ReturnedQty)
                return (null, $"物料 {item.MaterialCode} 余料数量不合法（0 ≤ 余料 ≤ 实退 {item.ReturnedQty}）", []);
            item.RemnantQty = remnantQty;
        }

        var rtnLoc = await db.Locations.FirstOrDefaultAsync(x => x.WarehouseId == ret.WarehouseId
            && x.LocationCode == DemoCompanyProfile.ProductionWarehouse.ReturnLocation);
        var remnantLoc = await db.Locations.FirstOrDefaultAsync(x => x.WarehouseId == ret.WarehouseId
            && x.LocationCode == DemoCompanyProfile.ProductionWarehouse.RemnantLocation);

        foreach (var item in ret.Items)
        {
            if (item.ReturnedQty <= 0) continue;
            var normalQty = item.ReturnedQty - item.RemnantQty;

            // 合格退料：入 return 态待退料区（不改可用库存），随后上架回库转可用。
            if (normalQty > 0)
            {
                if (rtnLoc is null) return (null, "待退料区库位 RTN-01 不存在", []);
                var dst = await ledger.FindByDimensionsAsync(ret.WarehouseId, null, item.MaterialName,
                    StockStatuses.Return, CustomsStatuses.None, rtnLoc.LocationId, createIfMissing: true,
                    productCode: item.MaterialCode, unit: item.Unit);
                if (dst is null) return (null, "退料库存行建立失败", []);
                var (_, err) = await ledger.AdjustAsync(dst, normalQty, "MAT_RETURN", ret.ReturnNo, "in", userId,
                    $"退料接收 {ret.WorkOrderCode} → 待退料区");
                if (err is not null) return (null, err, []);

                var (task, taskErr) = await putaway.CreateAsync(new CreatePutawayRequest(
                    ret.WarehouseId, item.MaterialCode, item.MaterialName, normalQty,
                    Unit: item.Unit, SourceType: "return", SourceRefNo: ret.ReturnNo,
                    FromLocationId: rtnLoc.LocationId, Remark: $"退料回库 {ret.ReturnNo}"), userId);
                if (taskErr is not null) return (null, taskErr, []);
            }

            // 边角余料：赋码记账入余料台账（专属货位），下次同规格工单优先领用。
            if (item.RemnantQty > 0)
            {
                if (remnantLoc is null) return (null, "余料专属货位 B-01-01 不存在", []);
                var code = await NextRemnantCodeAsync();
                db.Remnants.Add(new WmsRemnant
                {
                    RemnantCode = code,
                    MaterialCode = item.MaterialCode,
                    MaterialName = item.MaterialName,
                    Spec = inputMap.GetValueOrDefault(item.MaterialCode)?.RemnantSpec,
                    Unit = item.Unit,
                    Quantity = item.RemnantQty,
                    ReservedQty = 0,
                    WarehouseId = ret.WarehouseId,
                    LocationId = remnantLoc.LocationId,
                    SourceReturnNo = ret.ReturnNo,
                    Status = "in_stock",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                });
                item.RemnantCode = code;
            }
        }

        ret.Status = "closed";
        ret.ClosedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (ret, null, warnings);
    }

    private async Task<string> NextRemnantCodeAsync()
    {
        var count = await db.Remnants.CountAsync();
        while (true)
        {
            count++;
            var code = $"RM-EY-{count:D6}";
            if (!await db.Remnants.AnyAsync(x => x.RemnantCode == code)) return code;
        }
    }
}

public sealed record CreateReturnRequest(
    long WarehouseId, string WorkOrderCode, decimal CompletedQty,
    string? Workshop = null, string? Remark = null);

/// <summary>闭环行输入：超耗原因（超耗必填）+ 其中边角余料数量与规格。</summary>
public sealed record CloseReturnItemInput(
    string MaterialCode, string? OverConsumptionReason = null,
    decimal RemnantQty = 0, string? RemnantSpec = null);
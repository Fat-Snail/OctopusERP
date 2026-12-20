using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-30 退货质检分级：可再售/换标/维修/报废四级，分别回写库存状态；换标复用贴标作业单；
/// 所有库存增减经 StockLedgerService.AdjustAsync 留流水账，跨属性绝不直接改 Quantity。
/// </summary>
public class QcService(WmsDbContext db, StockLedgerService ledger, SerialLabelService labels)
{
    public static readonly string[] Grades = ["resalable", "relabel", "repair", "scrap"];

    /// <summary>grade → 目标库存态映射：可再售→完税可售，换标/维修→待检，报废→不良品。</summary>
    public static string TargetStockType(string grade) => grade switch
    {
        "resalable" => StockTypes.DutyPaid,
        "relabel" => StockTypes.Inspect,
        "repair" => StockTypes.Inspect,
        "scrap" => StockTypes.Defect,
        _ => StockTypes.Inspect,
    };

    public async Task<object> GetListAsync(string? status)
    {
        var q = db.QcOrders.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.QcOrderId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsQcOrder? Order, string? Error)> CreateAsync(CreateQcRequest req)
    {
        if (req.Quantity <= 0) return (null, "质检数量必须大于 0");
        var qc = new WmsQcOrder
        {
            QcNo = $"QC-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            RmaNo = req.RmaNo, WarehouseId = req.WarehouseId,
            PlmProductId = req.PlmProductId, ProductName = req.ProductName,
            ProductCode = req.ProductCode, Quantity = req.Quantity,
            OwnerId = req.OwnerId, Inspector = req.Inspector,
            Status = "pending", CreatedAt = DateTime.UtcNow,
        };
        db.QcOrders.Add(qc);
        await db.SaveChangesAsync();
        return (qc, null);
    }

    /// <summary>分级：从退货库存（return）扣减，按 grade 落到目标库存态。</summary>
    public async Task<(WmsQcOrder? Order, string? Error)> GradeAsync(long qcOrderId, string grade, string? note, long userId = 1)
    {
        var qc = await db.QcOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.QcOrderId == qcOrderId);
        if (qc is null) return (null, "质检单不存在");
        if (qc.SourceType != "return") return (null, "该质检单不是退货来源，不能按退货分级处理");
        if (qc.Status != "pending") return (null, "质检单已分级");
        grade = grade?.Trim().ToLowerInvariant() ?? "";
        if (!Grades.Contains(grade)) return (null, $"分级必须是 {string.Join("/", Grades)}");

        // 退货库存（return）
        var returnInv = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
            StockTypes.Return, productCode: qc.ProductCode);
        if (returnInv is null || returnInv.Quantity < qc.Quantity)
            return (null, $"退货库存不足（当前 {returnInv?.Quantity ?? 0}，需要 {qc.Quantity}）");
        var (_, outErr) = await ledger.AdjustAsync(returnInv, -qc.Quantity, "QC_GRADE", qc.QcNo, "out", userId, $"退货质检分级-{grade}");
        if (outErr is not null) return (null, outErr);

        // 目标库存态
        var targetType = TargetStockType(grade);
        var targetInv = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
            targetType, createIfMissing: true, productCode: qc.ProductCode);
        if (targetInv is null) return (null, $"非法目标库存态 {targetType}");
        var (_, inErr) = await ledger.AdjustAsync(targetInv, qc.Quantity, "QC_GRADE", qc.QcNo, "in", userId,
            $"退货质检入库-{grade}", unitCost: returnInv.AverageCost);
        if (inErr is not null) return (null, inErr);

        qc.Grade = grade;
        qc.Status = "graded";
        qc.GradedAt = DateTime.UtcNow;
        qc.DefectJson = note is null ? null : $"{{\"note\":\"{note}\"}}";
        foreach (var item in qc.Items) item.Grade = grade;

        // 换标分级：自动生成贴标换标作业单（原 FNSKU 记为退货回流，目标 FNSKU 保持商品码）
        if (grade == "relabel")
            await labels.CreateOrderAsync(new CreateLabelOrderRequest(
                "relabel", qc.WarehouseId, qc.PlmProductId ?? 0, qc.ProductName,
                "RETURN-REFURB", qc.ProductCode ?? "REFURB", (int)qc.Quantity));

        await db.SaveChangesAsync();
        return (qc, null);
    }

    /// <summary>
    /// 采购来料质检：从待检库存扣减，把合格数量转入采购原库存属性、不合格数量转入不良品。
    /// 支持一次检验部分合格、部分拒收。
    /// </summary>
    public async Task<(WmsQcOrder? Order, string? Error)> CompleteIncomingAsync(
        long qcOrderId, decimal acceptedQty, decimal rejectedQty, string? note, long userId = 1)
    {
        var qc = await db.QcOrders.FirstOrDefaultAsync(x => x.QcOrderId == qcOrderId);
        if (qc is null) return (null, "质检单不存在");
        if (qc.SourceType != "incoming") return (null, "该质检单不是采购来料质检");
        if (qc.Status != "pending") return (null, "质检单已完成");
        if (acceptedQty < 0 || rejectedQty < 0 || acceptedQty + rejectedQty != qc.Quantity)
            return (null, $"合格数量 + 不合格数量必须等于送检数量 {qc.Quantity}");

        var inspectInv = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
            StockTypes.Inspect, qc.LocationId, productCode: qc.ProductCode);
        if (inspectInv is null || inspectInv.Quantity < qc.Quantity)
            return (null, $"待检库存不足（需要 {qc.Quantity}，当前 {inspectInv?.Quantity ?? 0}）");
        var (_, outError) = await ledger.AdjustAsync(inspectInv, -qc.Quantity,
            "INCOMING_QC", qc.QcNo, "out", userId, "采购来料质检扣减待检库存");
        if (outError is not null) return (null, outError);

        if (acceptedQty > 0)
        {
            var targetType = StockTypes.Normalize(qc.TargetStockType ?? StockTypes.DutyPaid);
            var target = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
                targetType, qc.LocationId, createIfMissing: true, productCode: qc.ProductCode);
            if (target is null) return (null, $"目标库存属性 {targetType} 无效");
            var (_, error) = await ledger.AdjustAsync(target, acceptedQty,
                "INCOMING_QC", qc.QcNo, "in", userId, "来料质检合格转可售",
                unitCost: inspectInv.AverageCost);
            if (error is not null) return (null, error);
        }
        if (rejectedQty > 0)
        {
            var defect = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
                StockTypes.Defect, qc.LocationId, createIfMissing: true, productCode: qc.ProductCode);
            if (defect is null) return (null, "无法建立不良品库存");
            var (_, error) = await ledger.AdjustAsync(defect, rejectedQty,
                "INCOMING_QC", qc.QcNo, "in", userId, "来料质检不合格转不良品",
                unitCost: inspectInv.AverageCost);
            if (error is not null) return (null, error);
        }

        qc.AcceptedQty = acceptedQty;
        qc.RejectedQty = rejectedQty;
        qc.CompletedAt = DateTime.UtcNow;
        qc.Status = acceptedQty == 0 ? "rejected" : rejectedQty == 0 ? "passed" : "partially_passed";
        qc.DefectJson = string.IsNullOrWhiteSpace(note) ? null : JsonSerializer.Serialize(new { note });
        await db.SaveChangesAsync();
        return (qc, null);
    }

    /// <summary>二次上架：把待检/inspect 库存转为完税可售（duty_paid）。</summary>
    public async Task<(WmsQcOrder? Order, string? Error)> RelistAsync(long qcOrderId, long userId = 1)
    {
        var qc = await db.QcOrders.FirstOrDefaultAsync(x => x.QcOrderId == qcOrderId);
        if (qc is null) return (null, "质检单不存在");
        if (qc.SourceType != "return") return (null, "该质检单不是退货来源");
        if (qc.Status != "graded") return (null, "质检单尚未分级");
        if (qc.Grade is not ("relabel" or "repair"))
            return (null, "仅换标/维修分级需要二次上架，可再售已直接可售，报废不可上架");

        var inspectInv = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
            StockTypes.Inspect, productCode: qc.ProductCode);
        if (inspectInv is null || inspectInv.Quantity < qc.Quantity)
            return (null, "待检库存不足，无法二次上架");
        var (_, outErr) = await ledger.AdjustAsync(inspectInv, -qc.Quantity, "QC_RELIST", qc.QcNo, "out", userId, "二次上架转出待检");
        if (outErr is not null) return (null, outErr);

        var saleInv = await ledger.FindAsync(qc.WarehouseId, qc.PlmProductId, qc.ProductName,
            StockTypes.DutyPaid, createIfMissing: true, productCode: qc.ProductCode);
        if (saleInv is null) return (null, "目标可售库存无效");
        var (_, inErr) = await ledger.AdjustAsync(saleInv, qc.Quantity, "QC_RELIST", qc.QcNo, "in", userId,
            "二次上架转入可售", unitCost: inspectInv.AverageCost);
        if (inErr is not null) return (null, inErr);

        qc.Status = "relisted";
        qc.RelistedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (qc, null);
    }
}

public record CreateQcRequest(string? RmaNo, long WarehouseId, long? PlmProductId, string ProductName,
    string? ProductCode, decimal Quantity, long? OwnerId, string? Inspector);

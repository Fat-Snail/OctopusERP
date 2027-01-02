using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

/// <summary>
/// YE-28 排产查询（只读）：按 SKU 反查 MES 生产工单的计划开工/完工时间轴，供 OMS 履约 / CRM 工作台展示。
///
/// 设计约束（对齐 docs/plans/SALES_WORKBENCH_PLAN.md 4.3 / 7.2）：
/// - 系统无独立 MRP 运算，本服务回答的是「已排产工单的开工/完工日」，不是 MRP 运算结果；
/// - 排产权威在 MesWorkOrder.PlannedStart/PlannedEnd（生产工单）；无排产时间的工单不算入时间轴；
/// - SKU 映射以 PlmProductId = 契约 ProductIdFor(sku) 为权威，Spec 前缀兜底（存量/人工工单）；
/// - 只读，不改排产、不下推任何单据。
/// </summary>
public class ProductionScheduleQueryService(MesDbContext db, KittingBomQueryService? bomQuery = null)
{
    private readonly KittingBomQueryService _bomQuery = bomQuery ?? new KittingBomQueryService(db);
    /// <summary>单工单排产条目。</summary>
    public sealed record ScheduleEntry(
        string WorkOrderCode,
        string WorkshopName,
        decimal PlannedQty,
        decimal CompletedQty,
        string Status,
        DateTime? PlannedStart,
        DateTime? PlannedEnd,
        DateTime? ActualStart,
        DateTime? ActualEnd);

    /// <summary>按 SKU 聚合的排产视图。</summary>
    public sealed record ScheduleResult(
        string SkuCode,
        DateTime? EarliestStart,
        DateTime? LatestEnd,
        string? TimelineStatus,
        int WorkOrderCount,
        IReadOnlyList<ScheduleEntry> Orders)
    {
        /// <summary>是否已排产（任一工单有计划开工时间）。</summary>
        public bool HasSchedule => EarliestStart.HasValue;
    }

    /// <summary>按 SKU 查排产；无匹配工单返回空结果（HasSchedule=false），便于跨系统降级。</summary>
    public async Task<ScheduleResult> QueryAsync(string skuCode)
    {
        var sku = (skuCode ?? string.Empty).Trim();
        if (sku.Length == 0)
            return new ScheduleResult(sku, null, null, null, 0, []);

        // 演示档案 + 数据库（产品编码 / BOM 组件反查，覆盖独立站导入商品）
        var productIds = await _bomQuery.ResolveCandidateProductIdsAsync(sku);
        var prefix = sku + " ·";

        var orders = await db.WorkOrders.AsNoTracking()
            .Where(w =>
                (w.PlmProductId != null && productIds.Contains(w.PlmProductId.Value))
                || (w.Spec != null && w.Spec.StartsWith(prefix)))
            .OrderBy(w => w.PlannedStart ?? DateTime.MaxValue)
            .ToListAsync();

        var entries = orders.Select(w => new ScheduleEntry(
            w.WorkOrderCode,
            w.WorkshopName ?? string.Empty,
            w.PlannedQty,
            w.CompletedQty,
            w.Status,
            w.PlannedStart,
            w.PlannedEnd,
            w.ActualStart,
            w.ActualEnd)).ToList();

        var starts = entries.Where(e => e.PlannedStart.HasValue).Select(e => e.PlannedStart!.Value).ToList();
        var ends = entries.Where(e => e.PlannedEnd.HasValue).Select(e => e.PlannedEnd!.Value).ToList();
        DateTime? earliest = starts.Count == 0 ? null : starts.Min();
        DateTime? latest = ends.Count == 0 ? null : ends.Max();
        var status = TimelineStatus(entries);

        return new ScheduleResult(sku, earliest, latest, status, entries.Count, entries);
    }

    /// <summary>时间轴状态：全部完成=completed，任一在产=in_progress，仅排产未开工=scheduled，无排产=null。</summary>
    internal static string? TimelineStatus(IReadOnlyList<ScheduleEntry> entries)
    {
        var withPlan = entries.Where(e => e.PlannedStart.HasValue).ToList();
        if (withPlan.Count == 0) return null;
        if (withPlan.All(e => string.Equals(e.Status, "completed", StringComparison.OrdinalIgnoreCase)))
            return "completed";
        if (withPlan.Any(e => string.Equals(e.Status, "in_progress", StringComparison.OrdinalIgnoreCase)
                              || e.ActualStart.HasValue && !e.ActualEnd.HasValue))
            return "in_progress";
        return "scheduled";
    }
}

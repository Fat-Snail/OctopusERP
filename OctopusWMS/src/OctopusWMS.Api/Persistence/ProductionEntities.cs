namespace OctopusWMS.Api.Persistence;

// ================================================================
// YE-35 生产仓域（仓库主管蔡明）：用系统指令驱动实物移动，用扫码动作锁定账物一致。
// 五大环节：到货收货与上架 / 生产领料与齐套发料 / 线边仓触发式补料 /
//           退料与余料闭环 / ABC 循环盘点与差异闭环。
// 所有库存增减仍统一经 StockLedgerService 留流水账，本域只新增作业单据与规则。
// ================================================================

/// <summary>
/// 上架任务：质检放行 / 退料接收 / 余料回库后生成，推荐目标库位。
/// 执行时先扫库位码再扫物料码，扫错库位终端报警拦截（Status 保持 pending）。
/// </summary>
public class WmsPutawayTask
{
    public long PutawayId { get; set; }
    public string TaskNo { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    /// <summary>qc（质检放行）/ return（退料回库）/ remnant（余料回库）/ manual</summary>
    public string SourceType { get; set; } = "qc";
    public string? SourceRefNo { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; }
    public long? FromLocationId { get; set; }
    public long RecommendedLocationId { get; set; }
    public long? ActualLocationId { get; set; }
    /// <summary>pending / done / cancelled</summary>
    public string Status { get; set; } = "pending";
    public long? OperatorId { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

/// <summary>
/// 配套拣选波次：按工单 BOM 一次性配齐全部物料（"配餐"而非"撒胡椒面"）。
/// 交接时逐件扫码确认「单、料、量」一致，漏扫不放行；交接后库存所有权由仓库转移到车间（线边仓）。
/// </summary>
public class WmsPickWave
{
    public long WaveId { get; set; }
    public string WaveNo { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    public long? MesWorkOrderId { get; set; }
    public string WorkOrderCode { get; set; } = string.Empty;
    public string SkuCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal PlannedQty { get; set; }
    /// <summary>released / picking / handed_over / cancelled</summary>
    public string Status { get; set; } = "released";
    /// <summary>投料单号（交接扫码时录入）</summary>
    public string? FeedDocNo { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? HandoverAt { get; set; }
    public string? Remark { get; set; }

    public List<WmsPickWaveItem> Items { get; set; } = new();
}

/// <summary>波次物料行：需求含 BOM 损耗；余料优先分配（RemnantId）；PickedQty 即扫码累计数。</summary>
public class WmsPickWaveItem
{
    public long ItemId { get; set; }
    public long WaveId { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal RequiredQty { get; set; }
    public decimal PickedQty { get; set; }
    public long? SourceLocationId { get; set; }
    /// <summary>余料优先：本行从余料台账分配的数量（交接时扣减余料）</summary>
    public decimal RemnantQty { get; set; }
    public long? RemnantId { get; set; }
    /// <summary>主库实际锁定量 = RequiredQty - RemnantQty（释放时锁定，交接/取消时解锁）</summary>
    public decimal LockedQty { get; set; }
    public DateTime? ScannedAt { get; set; }

    public WmsPickWave? Wave { get; set; }
}

/// <summary>线边仓存量规则：工位库位 × 物料的最小/最大存量（双箱法或电子看板）。</summary>
public class WmsLineSideRule
{
    public long RuleId { get; set; }
    public long WarehouseId { get; set; }
    public long LocationId { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal MinQty { get; set; }
    public decimal MaxQty { get; set; }
    /// <summary>two_bin（双箱法）/ kanban（电子看板亮灯）</summary>
    public string TriggerMode { get; set; } = "two_bin";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// JIT 补料工单：线边消耗到触发线自动生成，推送到仓库主管终端；
/// 配送时扫线边库位码 + 物料码，系统同步扣减主库、增加线边仓。
/// </summary>
public class WmsJitReplenishment
{
    public long JitId { get; set; }
    public string JitNo { get; set; } = string.Empty;
    public long SourceWarehouseId { get; set; }
    public long TargetWarehouseId { get; set; }
    public long TargetLocationId { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>min_max / kanban / manual</summary>
    public string TriggerType { get; set; } = "min_max";
    public string? TriggerRefNo { get; set; }
    /// <summary>pending / done / cancelled</summary>
    public string Status { get; set; } = "pending";
    public long? OperatorId { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
}

/// <summary>
/// 退料单：工单完工后车间盘点余料 / 不良品 / 边角余料，送回仓库待退料区逐件扫码接收。
/// 系统核对退料数量与 BOM 理论损耗：偏少预警「超耗」需车间说明原因；偏多核查是否漏发错发。
/// </summary>
public class WmsMaterialReturn
{
    public long ReturnId { get; set; }
    public string ReturnNo { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    public long? MesWorkOrderId { get; set; }
    public string WorkOrderCode { get; set; } = string.Empty;
    public string Workshop { get; set; } = string.Empty;
    /// <summary>退料核算口径：工单已完工数量（BOM 理论消耗按此卷积）</summary>
    public decimal CompletedQty { get; set; }
    /// <summary>requested / receiving / received / closed / cancelled</summary>
    public string Status { get; set; } = "requested";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? Remark { get; set; }

    public List<WmsMaterialReturnItem> Items { get; set; } = new();
}

/// <summary>退料明细：应退 = 实发 - BOM 理论消耗；差异 &lt; 0 为超耗，&gt; 0 提示核查漏发/错发。</summary>
public class WmsMaterialReturnItem
{
    public long ItemId { get; set; }
    public long ReturnId { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal IssuedQty { get; set; }
    public decimal ConsumedQty { get; set; }
    public decimal ExpectedRemnantQty { get; set; }
    public decimal ReturnedQty { get; set; }
    public decimal DiffQty { get; set; }
    public bool OverConsumption { get; set; }
    public string? OverConsumptionReason { get; set; }
    /// <summary>其中边角余料数量（赋码入余料专属货位）</summary>
    public decimal RemnantQty { get; set; }
    public string? RemnantCode { get; set; }
    public DateTime? ReceivedAt { get; set; }

    public WmsMaterialReturn? Return { get; set; }
}

/// <summary>
/// 余料台账：切割后剩余的边角余料「赋码记账」，退回原料库余料专属货位；
/// 下次相同规格工单领料时系统优先指引领用余料，而不是直接发新料。
/// </summary>
public class WmsRemnant
{
    public long RemnantId { get; set; }
    public string RemnantCode { get; set; } = string.Empty;
    public string MaterialCode { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    /// <summary>余料规格描述（尺寸/可利用方式）</summary>
    public string? Spec { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>已被波次预占的数量（释放波次时预占，交接时扣减）</summary>
    public decimal ReservedQty { get; set; }
    public long WarehouseId { get; set; }
    public long LocationId { get; set; }
    public string? SourceReturnNo { get; set; }
    /// <summary>in_stock / issued / consumed</summary>
    public string Status { get; set; } = "in_stock";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// 循环盘点任务：按 ABC 分类频率推送（A 类每天 / B 类每周 / C 类每月），差异不过夜。
/// 差异必须选择原因并关联单据/操作人，确认后生成调整单，当日复核闭环。
/// </summary>
public class WmsCycleCount
{
    public long CountId { get; set; }
    public string CountNo { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    /// <summary>A / B / C</summary>
    public string AbcClass { get; set; } = "A";
    public int FrequencyDays { get; set; } = 1;
    public DateTime DueDate { get; set; }
    /// <summary>open / counting / diff_pending / closed / cancelled</summary>
    public string Status { get; set; } = "open";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? Remark { get; set; }

    public List<WmsCycleCountItem> Items { get; set; } = new();
}

/// <summary>循环盘点明细：按库位逐件清点；差异原因 + 关联单据必填后方可生成调整单。</summary>
public class WmsCycleCountItem
{
    public long ItemId { get; set; }
    public long CountId { get; set; }
    public long LocationId { get; set; }
    public string LocationCode { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string? ProductCode { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal BookQty { get; set; }
    public decimal ActualQty { get; set; }
    public decimal DiffQty { get; set; }
    /// <summary>missed_outbound（漏出库）/ wrong_issue（错发）/ return_not_posted（退料未入账）/ receiving_error（收货差错）/ other</summary>
    public string? DiffReason { get; set; }
    public string? RefDocNo { get; set; }
    public long? CountedBy { get; set; }
    public DateTime? CountedAt { get; set; }
    public long? AdjustId { get; set; }

    public WmsCycleCount? Count { get; set; }
}

/// <summary>库存调整单：盘点差异确认后生成，过账才动库存（逐笔留流水账）。</summary>
public class WmsStockAdjust
{
    public long AdjustId { get; set; }
    public string AdjustNo { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    /// <summary>cycle_count / manual</summary>
    public string SourceType { get; set; } = "cycle_count";
    public string? SourceRefNo { get; set; }
    /// <summary>pending / applied / cancelled</summary>
    public string Status { get; set; } = "pending";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? AppliedBy { get; set; }
    public DateTime? AppliedAt { get; set; }
    public string? Remark { get; set; }

    public List<WmsStockAdjustItem> Items { get; set; } = new();
}

/// <summary>调整单明细：有符号差异数量（盘盈 + / 盘亏 -）。</summary>
public class WmsStockAdjustItem
{
    public long AdjustItemId { get; set; }
    public long AdjustId { get; set; }
    public long? LocationId { get; set; }
    public long? PlmProductId { get; set; }
    public string? ProductCode { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal DiffQty { get; set; }
    public string? Reason { get; set; }
    public string? RefDocNo { get; set; }

    public WmsStockAdjust? Adjust { get; set; }
}
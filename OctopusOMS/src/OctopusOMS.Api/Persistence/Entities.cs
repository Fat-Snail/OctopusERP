using System.ComponentModel.DataAnnotations.Schema;
using OctopusCommon.Services;

namespace OctopusOMS.Api.Persistence;

/// <summary>渠道：淘宝/天猫/京东/拼多多/抖音/Shopify/Amazon</summary>
public class OmsChannel
{
    public long ChannelId { get; set; }
    public string ChannelCode { get; set; } = string.Empty;
    public string ChannelName { get; set; } = string.Empty;
    /// <summary>marketplace（电商平台）/ self_built（独立站）/ offline（线下）</summary>
    public string ChannelType { get; set; } = "marketplace";
    public string Status { get; set; } = "active";
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>店铺（一个渠道下可有多个店铺）</summary>
public class OmsShop
{
    public long ShopId { get; set; }
    public long ChannelId { get; set; }
    public string ShopCode { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public string? Region { get; set; }       // 国内 / 海外
    public string? Currency { get; set; } = "CNY";
    public string Status { get; set; } = "active";
    public DateTime CreatedAt { get; set; }

    public OmsChannel? Channel { get; set; }
}

/// <summary>外部订单（拉取自渠道平台或人工录入）</summary>
public class OmsOrder : IOperatorStamped
{
    public long OrderId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public long ShopId { get; set; }
    public long? ChannelId { get; set; }
    public string ExternalOrderNo { get; set; } = string.Empty;  // 平台订单号
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? ShipAddress { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public string Currency { get; set; } = "CNY";
    /// <summary>created / paid / processing / shipped / completed / cancelled / refunded</summary>
    public string Status { get; set; } = "created";
    public DateTime OrderDate { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? ShippedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    /// <summary>履约截止时间：默认下单时间 + 履约时效，可在订单详情人工调整；用于「最近/最晚到期」组合排序</summary>
    public DateTime? FulfillmentDueAt { get; set; }
    /// <summary>关联 WMS 出库单</summary>
    public long? WmsOutboundOrderId { get; set; }
    /// <summary>关联 CRM 合同（B2B 订单）</summary>
    public long? CrmContractId { get; set; }
    /// <summary>normal / merged / split / presale</summary>
    public string OrderType { get; set; } = "normal";
    public long? ParentOrderId { get; set; }
    /// <summary>拆单分组标识，同组订单来自同一外部订单</summary>
    public string? SplitGroup { get; set; }
    public DateTime? PresaleActivatedAt { get; set; }
    /// <summary>FR-05 库存分配命中的仓库</summary>
    public string? WarehouseCode { get; set; }
    /// <summary>FR-05 库存分配命中的规则</summary>
    public long? AllocationRuleId { get; set; }
    /// <summary>CB-18 跨境订单目的国（ISO 两位码，如 US / DE）</summary>
    public string? DestinationCountry { get; set; }
    /// <summary>CB-18 跨境订单币种（与 Currency 一致，供履约路由/申报直接读取）</summary>
    public string? CurrencyCode { get; set; }
    /// <summary>CB-18 跨境平台原始订单号（可能与 ExternalOrderNo 不同）</summary>
    public string? PlatformOrderNo { get; set; }
    /// <summary>CB-22 物流轨迹：承运商、运单号与最新轨迹状态</summary>
    public string? Carrier { get; set; }
    public string? TrackingNo { get; set; }
    public string? TrackingStatus { get; set; }
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public OmsShop? Shop { get; set; }
    public List<OmsOrderItem> Items { get; set; } = new();
}

/// <summary>订单明细</summary>
public class OmsOrderItem
{
    public long ItemId { get; set; }
    public long OrderId { get; set; }
    /// <summary>渠道 SKU 编码（平台原始编码）</summary>
    public string ChannelSkuCode { get; set; } = string.Empty;
    /// <summary>映射到 PLM 的 ProductId（通过 sku_mapping 解析）</summary>
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    /// <summary>赠品行：金额为 0，不参与订单金额计算</summary>
    public bool IsGift { get; set; }
    public long? SourceRuleId { get; set; }

    public OmsOrder? Order { get; set; }
}

/// <summary>SKU 映射（渠道 SKU → PLM ProductId）</summary>
public class OmsSkuMapping
{
    public long MappingId { get; set; }
    public long ChannelId { get; set; }
    public string ChannelSkuCode { get; set; } = string.Empty;
    public long PlmProductId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>售后单（退/换/补/退款）</summary>
public class OmsAfterSale : IOperatorStamped
{
    public long AfterSaleId { get; set; }
    public string AfterSaleNo { get; set; } = string.Empty;
    public long OrderId { get; set; }
    /// <summary>refund（退款）/ return（退货）/ exchange（换货）/ supplement（补发）</summary>
    public string AfterSaleType { get; set; } = "refund";
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    /// <summary>
    /// FR-07 状态机：pending → approved → processing → completed；任意未完成后置 rejected/cancelled。
    /// 退货需 receiving（收货）后再 completed；换货需 replaced（换出）后再 completed。
    /// </summary>
    public string Status { get; set; } = "pending";
    public string? CustomerNote { get; set; }
    public string? OperatorNote { get; set; }
    /// <summary>关联的财务凭证号（退款/退货金额联动，由财务侧回写或运营登记）</summary>
    public string? FinanceVoucherNo { get; set; }
    /// <summary>换货/补发出库关联 WMS 单号</summary>
    public long? WmsOutboundOrderId { get; set; }
    /// <summary>CB-29 退货授权：关联 WMS RMA 单号（海外仓本地退货地址/预约/入库）</summary>
    public string? WmsRmaNo { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public List<OmsAfterSaleItem> Items { get; set; } = new();
}

/// <summary>FR-07 售后明细：涉及退/换/补的 SKU 与数量，用于库存回补与出库。</summary>
public class OmsAfterSaleItem
{
    public long ItemId { get; set; }
    public long AfterSaleId { get; set; }
    public long? OrderItemId { get; set; }
    public string ChannelSkuCode { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal Amount { get; set; }
    public OmsAfterSale? AfterSale { get; set; }
}

/// <summary>FR-07 售后状态变更审计：追加写，记录每次状态流转的操作人、备注与快照。</summary>
public class OmsAfterSaleAudit
{
    public long AuditId { get; set; }
    public long AfterSaleId { get; set; }
    public string FromStatus { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Operator { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>订单规则（合单/拆单/预售/赠品）。Conditions/Actions 为 JSON，字段见 OrderRuleService。</summary>
public class OmsOrderRule
{
    public long RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    /// <summary>merge / split / presale / gift</summary>
    public string RuleType { get; set; } = "merge";
    public long? ShopId { get; set; }
    public long? ChannelId { get; set; }
    /// <summary>数值越大越先执行</summary>
    public int Priority { get; set; }
    public bool IsActive { get; set; } = true;
    public string ConditionsJson { get; set; } = "{}";
    public string ActionsJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// FR-05 库存分配 / 同步规则。仓库优先级与不足策略以 JSON 存储，字段见 InventoryRuleConditions / InventoryRuleActions。
/// </summary>
public class OmsInventorySyncRule
{
    public long RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    /// <summary>allocate（库存分配）/ sync（渠道库存回写）</summary>
    public string RuleType { get; set; } = "allocate";
    public long? ShopId { get; set; }
    public long? ChannelId { get; set; }
    public int Priority { get; set; }
    public bool IsActive { get; set; } = true;
    public string ConditionsJson { get; set; } = "{}";
    public string ActionsJson { get; set; } = "{}";
    /// <summary>规则版本号，每次更新 +1（审计留痕）</summary>
    public int Version { get; set; } = 1;
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>FR-05 规则变更审计：追加写，记录每次创建/更新/删除前后的完整规则快照。</summary>
public class OmsInventoryRuleAudit
{
    public long AuditId { get; set; }
    public long RuleId { get; set; }
    public string Action { get; set; } = string.Empty;
    public int Version { get; set; }
    public string SnapshotJson { get; set; } = "{}";
    public string? Operator { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>FR-05 库存账：SKU + 仓库维度的可售/锁定库存。WMS 同步更新 AvailableQty。</summary>
public class OmsInventoryStock
{
    public long StockId { get; set; }
    public string ChannelSkuCode { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string WarehouseCode { get; set; } = string.Empty;
    public int AvailableQty { get; set; }
    public int LockedQty { get; set; }
    public DateTime UpdatedAt { get; set; }
    // CB-17 多渠道库存共享：WMS 推送的库存属性/在途/目的国；仅 duty_paid 计入渠道可售。
    public string StockType { get; set; } = "duty_paid";
    public int InTransitQty { get; set; }
    public string? CountryCode { get; set; }
}

/// <summary>FR-08 风控黑名单：按买家/电话/地址关键词拦截，支持到期时间。</summary>
public class OmsRiskBlacklist
{
    public long BlacklistId { get; set; }
    /// <summary>buyer / phone / address</summary>
    public string MatchType { get; set; } = "buyer";
    public string MatchValue { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? ExpiresAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>FR-08 风控规则：高频/大额/异地等异常检测，条件以 JSON 存储。</summary>
public class OmsRiskRule
{
    public long RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    /// <summary>high_frequency / large_amount / cross_region</summary>
    public string RuleType { get; set; } = "high_frequency";
    public long? ShopId { get; set; }
    public int Priority { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>命中动作：block（直接拦截）/ review（转人工复核）</summary>
    public string Action { get; set; } = "review";
    public string ConditionsJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>FR-08 风控复核队列：命中风控后生成，运营 approve/reject 后写审计。</summary>
public class OmsRiskReview
{
    public long ReviewId { get; set; }
    public long OrderId { get; set; }
    /// <summary>blacklist / rule:{ruleId}</summary>
    public string Source { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    /// <summary>pending / approved / rejected</summary>
    public string Status { get; set; } = "pending";
    public string? Operator { get; set; }
    public string? OperatorNote { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
}

/// <summary>
/// FR-06 渠道库存回写事件：每次回写尝试都落一条，失败进入重试队列（pending → syncing → retry_waiting → success/manual_action）。
/// </summary>
public class OmsInventorySyncEvent
{
    public long EventId { get; set; }
    public long ShopId { get; set; }
    public string ChannelSkuCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    /// <summary>pending / syncing / retry_waiting / success / manual_action</summary>
    public string Status { get; set; } = "pending";
    public int RetryCount { get; set; }
    public DateTime? NextRetryAt { get; set; }
    /// <summary>并发租约，避免多个 worker 实例重复处理同一事件</summary>
    public DateTime? LeaseUntil { get; set; }
    public string? ErrorMessage { get; set; }
    /// <summary>本次回写使用的库存规则（便于差异追溯）</summary>
    public long? RuleId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class OmsSyncUser
{
    public long Id { get; set; }
    public long UmcUserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? NickName { get; set; }
    public string? Email { get; set; }
    public DateTime LastSyncAt { get; set; }
}

/// <summary>CB-22 OMS 接收 WMS 轨迹回执，并按渠道回传平台（仿真默认成功）。</summary>
public class OmsTrackingEvent
{
    public long EventId { get; set; }
    public long WmsLabelId { get; set; }
    public string TrackingNo { get; set; } = string.Empty;
    public string? Carrier { get; set; }
    public string? DestinationCountry { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ExceptionType { get; set; }
    public DateTime EventAt { get; set; }
    /// <summary>matched / unmatched；是否成功匹配到 OMS 订单</summary>
    public string MatchStatus { get; set; } = "unmatched";
    /// <summary>sent / skipped / failed；平台回传结果</summary>
    public string PlatformPushStatus { get; set; } = "skipped";
    public long? OrderId { get; set; }
    public DateTime CreatedAt { get; set; }
}


/// <summary>CB-32：售后完成事件推送 WMS 的回执记录。</summary>
public class OmsAfterSaleWebhook
{
    public long EventId { get; set; }
    public string AfterSaleNo { get; set; } = string.Empty;
    public string AfterSaleType { get; set; } = string.Empty;
    /// <summary>success / failed / skipped</summary>
    public string Status { get; set; } = "skipped";
    public string? PayloadJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// 订单层人工拆合单血缘审计：追加写，一次操作一条，与 WMS CB-24 的 GroupNo 口径一致。
/// OperationId 由调用方生成（clientRequestId），用于幂等去重。
/// </summary>
public class OmsOrderLineage
{
    public long LineageId { get; set; }
    public string OperationId { get; set; } = string.Empty;
    /// <summary>split / merge</summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>SPLIT-xxxx / MERGE-xxxx</summary>
    public string GroupNo { get; set; } = string.Empty;
    /// <summary>JSON 数组：源订单 ID</summary>
    public string SourceOrderIds { get; set; } = "[]";
    /// <summary>JSON 数组：结果订单 ID</summary>
    public string ResultOrderIds { get; set; } = "[]";
    public string? Reason { get; set; }
    public long OperatorId { get; set; }
    public string? OperatorName { get; set; }
    /// <summary>金额/SKU 守恒快照与源单明细摘要</summary>
    public string SnapshotJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// 订单模拟锁库凭证：逐订单明细 × SKU × 仓库记录一次持有，
/// 状态流转（held → consumed / released / transferred）配合事件流水追加写，全程可追溯。
/// </summary>
public class OmsOrderLock
{
    public long LockId { get; set; }
    public long OrderId { get; set; }
    public long OrderItemId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public string ChannelSkuCode { get; set; } = string.Empty;
    public string WarehouseCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    /// <summary>held / consumed / released / transferred</summary>
    public string Status { get; set; } = "held";
    public DateTime LockedAt { get; set; }
    /// <summary>未付款到期时间；null 表示已付款进入履约持有</summary>
    public DateTime? ExpiresAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    /// <summary>拆合单转移时指向原凭证</summary>
    public long? ParentLockId { get; set; }
    /// <summary>关联 oms_order_lineage.OperationId</summary>
    public string? SourceOperationId { get; set; }
    public string? ReleaseReason { get; set; }
    public string? OperatorName { get; set; }
    public long? AllocationRuleId { get; set; }
}

/// <summary>锁库事件流水：追加写，锁定/延期/转移/释放/兑现/对账修复均留痕。</summary>
public class OmsOrderLockEvent
{
    public long EventId { get; set; }
    public long LockId { get; set; }
    public long OrderId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    /// <summary>lock / renew / transfer / release / consume / expire / reconcile</summary>
    public string Action { get; set; } = string.Empty;
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = string.Empty;
    public string ChannelSkuCode { get; set; } = string.Empty;
    public string WarehouseCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public string? Reason { get; set; }
    public string? SourceOperationId { get; set; }
    public string? OperatorName { get; set; }
    public string? SnapshotJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

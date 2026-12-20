using System.ComponentModel.DataAnnotations;

namespace OctopusCRM.Api.Persistence;

// 用户同步缓存
public class CrmSyncUser
{
    public long Id { get; set; }
    public long UmcUserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? NickName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Avatar { get; set; }
    public int Status { get; set; } = 1;
    public DateTime LastSyncAt { get; set; }
}

// 客户档案
public class CrmCustomer
{
    public long CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string? IndustryType { get; set; }
    /// <summary>客户类型（customer/agent/franchisee），见 DemoCompanyProfile.CustomerTypes。</summary>
    public string? CustomerType { get; set; }
    /// <summary>来源渠道（wechat_private/1688/baidu/douyin），见 DemoCompanyProfile.LeadSources。</summary>
    public string? SourceChannel { get; set; }
    /// <summary>业务模式（custom/bulk/franchise/agency），见 DemoCompanyProfile.CustomerBusinessModels。</summary>
    public string? BusinessModel { get; set; }
    public string Level { get; set; } = "C";
    public string Status { get; set; } = "prospect";
    public string? Address { get; set; }
    public string? Website { get; set; }
    public string? Remark { get; set; }
    /// <summary>P16 门户身份绑定：该客户对应的 UMC 用户 sub。为 null 表示内部录入客户，不对外门户开放。</summary>
    public long? UmcUserId { get; set; }
    /// <summary>负责人 UMC UserId；null 表示公海（无主）。</summary>
    public long? OwnerUserId { get; set; }
    /// <summary>归属部门 UMC DeptId。</summary>
    public long? OwnerDeptId { get; set; }
    /// <summary>归属类型：private(专属) / company(公司客户) / pool(公海)。</summary>
    public string OwnershipType { get; set; } = "private";
    /// <summary>生命周期：lead / prospect / qualified / won / pool。</summary>
    public string LifecycleStage { get; set; } = "prospect";
    /// <summary>隐私级别：normal / restricted（restricted 需显式留痕查看联系方式）。</summary>
    public string PrivacyLevel { get; set; } = "normal";
    /// <summary>保护期截止；过期且无有效跟进时自动回池。</summary>
    public DateTime? ProtectionUntil { get; set; }
    /// <summary>最近一次系统留痕跟进时间（有效跟进）。</summary>
    public DateTime? LastFollowUpAt { get; set; }
    /// <summary>信用额度；null 表示尚未设置授信（不做额度拦截）。</summary>
    public decimal? CreditLimit { get; set; }
    /// <summary>active / hold（冻结后不能新提交合同）</summary>
    public string CreditStatus { get; set; } = "active";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<CrmContact> Contacts { get; set; } = new();
    public List<CrmInquiry> Inquiries { get; set; } = new();
}

/// <summary>
/// 客户敏感操作审计：查看明文联系方式、领取/退回、跟进等均留痕。
/// 管理员可查，业务员只能看到自己触发的记录（由服务层保证）。
/// </summary>
public class CrmCustomerAccessLog
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public long UserId { get; set; }
    public string? UserName { get; set; }
    /// <summary>reveal_contact / claim / release / follow_up / auto_release。</summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>查看联系方式的理由、跟进渠道等上下文。</summary>
    public string? Reason { get; set; }
    public string? Detail { get; set; }
    public DateTime CreatedAt { get; set; }

    public CrmCustomer? Customer { get; set; }
}

/// <summary>系统内跟进留痕；只有留痕的沟通才计入有效跟进（LastFollowUpAt）。</summary>
public class CrmCustomerFollowUp
{
    public long FollowUpId { get; set; }
    public long CustomerId { get; set; }
    public long OwnerUserId { get; set; }
    /// <summary>phone / wechat / visit / email / other。</summary>
    public string Channel { get; set; } = "phone";
    public string Content { get; set; } = string.Empty;
    public string? NextAction { get; set; }
    public DateTime ContactedAt { get; set; }
    /// <summary>manual=客户详情登记；reminder=周期性跟进提醒标记完成。</summary>
    public string Source { get; set; } = "manual";
    public long CreatedBy { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime CreatedAt { get; set; }

    public CrmCustomer? Customer { get; set; }
}

// 联系人
public class CrmContact
{
    public long ContactId { get; set; }
    public long CustomerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Title { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool IsPrimary { get; set; } = false;
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }

    public CrmCustomer? Customer { get; set; }
}

// 询盘
public class CrmInquiry
{
    public long InquiryId { get; set; }
    public string InquiryCode { get; set; } = string.Empty;
    public long CustomerId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Status { get; set; } = "open";
    public DateTime? ExpectedDelivery { get; set; }
    public long AssignedTo { get; set; }
    public string? AssignedToName { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public CrmCustomer? Customer { get; set; }
    public List<CrmInquiryItem> Items { get; set; } = new();
}

// 询盘明细
public class CrmInquiryItem
{
    public long ItemId { get; set; }
    public long InquiryId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public decimal Quantity { get; set; }
    public string? Unit { get; set; }
    public string? Remark { get; set; }

    public CrmInquiry? Inquiry { get; set; }
}

// 报价单
public class CrmQuote
{
    public long QuoteId { get; set; }
    public string QuoteCode { get; set; } = string.Empty;
    public long InquiryId { get; set; }
    public long CustomerId { get; set; }
    public string Status { get; set; } = "draft";
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "CNY";
    public DateTime? ValidUntil { get; set; }
    public DateTime? ExpectedDelivery { get; set; }
    public string? Terms { get; set; }
    public string? Remark { get; set; }
    public long? OaApprovalId { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // ── 生命周期与版本（P0）──────────────────────────────────────
    /// <summary>版本链根节点；首版指向自身，修订版指向首版。</summary>
    public long? RootQuoteId { get; set; }
    /// <summary>修订号，首版为 1。</summary>
    public int RevisionNo { get; set; } = 1;
    /// <summary>被哪个版本取代（修订后原版置 superseded）。</summary>
    public long? SupersededByQuoteId { get; set; }
    /// <summary>none / auto_passed / pending / approved / rejected（审批子状态）。</summary>
    public string ApprovalStatus { get; set; } = "none";
    public string? ApprovalComment { get; set; }
    /// <summary>accepted / rejected / expired / cancelled（仅 closed 时有值）。</summary>
    public string? CloseReason { get; set; }
    public DateTime? ActivatedAt { get; set; }
    public long? ActivatedBy { get; set; }
    public DateTime? ClosedAt { get; set; }

    // ── 定价快照（P1）────────────────────────────────────────────
    public long? PriceListId { get; set; }
    public decimal SubtotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal? TotalCost { get; set; }
    public decimal? TotalMarginRate { get; set; }

    public CrmInquiry? Inquiry { get; set; }
    public List<CrmQuoteItem> Items { get; set; } = new();
}

// 报价明细
public class CrmQuoteItem
{
    public long ItemId { get; set; }
    public long QuoteId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public decimal Quantity { get; set; }
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Remark { get; set; }

    // ── 定价快照（P1）────────────────────────────────────────────
    public string? SkuCode { get; set; }
    /// <summary>价目表标准价（取价时写入，之后冻结）。</summary>
    public decimal ListPrice { get; set; }
    public decimal DiscountRate { get; set; }
    public decimal? CostPrice { get; set; }
    public decimal? MarginRate { get; set; }
    /// <summary>price_list / manual / negotiated。</summary>
    public string PriceSource { get; set; } = "manual";
    public long? PriceListId { get; set; }
    /// <summary>非标件标记，命中审批规则时升级。</summary>
    public bool IsNonStandard { get; set; }
    public int SortOrder { get; set; }

    public CrmQuote? Quote { get; set; }
}

// ── 报价生命周期与定价规则（P0~P2）──────────────────────────────

/// <summary>报价状态迁移日志：谁、何时、从哪到哪、原因。</summary>
public class CrmQuoteStatusLog
{
    public long Id { get; set; }
    public long QuoteId { get; set; }
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public long OperatorId { get; set; }
    public string? OperatorName { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>价目表头：按客户维度匹配，版本化、生效时间可控。</summary>
public class CrmPriceList
{
    public long PriceListId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Currency { get; set; } = "CNY";
    public string? CustomerType { get; set; }
    public string? CustomerLevel { get; set; }
    public string? SourceChannel { get; set; }
    public string? BusinessModel { get; set; }
    public int Priority { get; set; }
    public DateTime? EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    /// <summary>active / inactive。</summary>
    public string Status { get; set; } = "active";
    public int CurrentVersion { get; set; } = 1;
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<CrmPriceListItem> Items { get; set; } = new();
    public List<CrmPriceListVersion> Versions { get; set; } = new();
}

/// <summary>价目表明细：按 PLM 商品 / SKU 编码定价。</summary>
public class CrmPriceListItem
{
    public long ItemId { get; set; }
    public long PriceListId { get; set; }
    public long? PlmProductId { get; set; }
    public string? SkuCode { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal MinQty { get; set; }
}

/// <summary>价目表版本快照：每次调价保留历史。</summary>
public class CrmPriceListVersion
{
    public long VersionId { get; set; }
    public long PriceListId { get; set; }
    public int VersionNo { get; set; }
    public string SnapshotJson { get; set; } = "[]";
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>折扣权限矩阵：规则内自动通过，超限进审批。</summary>
public class CrmDiscountPolicy
{
    public long PolicyId { get; set; }
    public string? Role { get; set; }
    public string? CustomerLevel { get; set; }
    public string? CustomerType { get; set; }
    public decimal MaxDiscountRate { get; set; }
    public decimal? MaxAmount { get; set; }
    public decimal? MinMarginRate { get; set; }
    public string? ApproverRole { get; set; }
    public int Priority { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>审批路由规则：命中条件时路由到指定审批人。</summary>
public class CrmQuoteApprovalRule
{
    public long RuleId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>discount_rate / amount / margin_rate / non_standard / special_terms。</summary>
    public string ConditionType { get; set; } = string.Empty;
    public decimal ConditionValue { get; set; }
    /// <summary>user / role。</summary>
    public string ApproverType { get; set; } = "role";
    public string ApproverValue { get; set; } = "admin";
    public int SortOrder { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>报价审批意见留痕：版本 + 审批人 + 意见 + 命中规则。</summary>
public class CrmQuoteApprovalLog
{
    public long LogId { get; set; }
    public long QuoteId { get; set; }
    public long OaApprovalId { get; set; }
    public long? ApproverId { get; set; }
    public string? ApproverName { get; set; }
    /// <summary>approved / rejected。</summary>
    public string Decision { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public string? MatchedRule { get; set; }
    public DateTime CreatedAt { get; set; }
}

// 销售合同
public class CrmContract
{
    public long ContractId { get; set; }
    public string ContractCode { get; set; } = string.Empty;
    public long QuoteId { get; set; }
    public long CustomerId { get; set; }
    public string Title { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "CNY";
    public DateTime? SignDate { get; set; }
    public DateTime? DeliveryDate { get; set; }
    public DateTime? ActualDeliveryDate { get; set; }
    /// <summary>P16 门户物流：发货时登记的运单号/承运商（原 Ship 接口接收但未持久化）</summary>
    public string? TrackingNumber { get; set; }
    public string? Carrier { get; set; }
    public string Status { get; set; } = "draft";
    public long? OaApprovalId { get; set; }
    public string? FileUrl { get; set; }
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // 服装行业字段
    /// <summary>客户款号(如 SYN00001)。同一客户该值唯一</summary>
    public string? CustomerOrderNo { get; set; }
    /// <summary>是否加单(返单/补单)</summary>
    public bool IsAdditional { get; set; }
    /// <summary>原合同 ID(加单时引用最初下单的合同)</summary>
    public long? OriginalContractId { get; set; }
    /// <summary>季节: 22春夏 / 22秋冬</summary>
    public string? Season { get; set; }

    public CrmQuote? Quote { get; set; }
    public List<CrmContractItem> Items { get; set; } = new();
    public List<CrmPayment> Payments { get; set; } = new();
}

// 客户款号字典(服装客户特有：客户款号 ↔ PLM 商品 的稳定映射)
// 同一客户对同一款式可能多次下单/加单，本表记录一次,合同复用
public class CrmCustomerStyle
{
    public long CustomerStyleId { get; set; }
    public long CustomerId { get; set; }
    /// <summary>客户款号: 98071 / CC1557</summary>
    public string CustomerOrderNo { get; set; } = string.Empty;
    /// <summary>关联 PLM 商品(款式)</summary>
    public long? PlmProductId { get; set; }
    /// <summary>款式编码快照(LB5210100龟背绣花)</summary>
    public string? StyleCodeSnapshot { get; set; }
    /// <summary>季节</summary>
    public string? Season { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }

    public CrmCustomer? Customer { get; set; }
}

// 合同明细
public class CrmContractItem
{
    public long ItemId { get; set; }
    public long ContractId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    /// <summary>P3 定价锁定：报价转订单默认 true，改价需显式解锁并留痕。</summary>
    public bool PriceLocked { get; set; }

    public CrmContract? Contract { get; set; }
}

/// <summary>P3 定价解锁留痕：谁、何时、为什么解锁、原价与新价。</summary>
public class CrmPriceUnlockLog
{
    public long Id { get; set; }
    public long ContractId { get; set; }
    public long ItemId { get; set; }
    public decimal OldUnitPrice { get; set; }
    public decimal NewUnitPrice { get; set; }
    public long OperatorId { get; set; }
    public string? OperatorName { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

// 回款记录
public class CrmPayment
{
    public long PaymentId { get; set; }
    public long ContractId { get; set; }
    public decimal Amount { get; set; }
    public string? PaymentMethod { get; set; }
    /// <summary>收款类型（YE-31）：deposit 定金 / balance 尾款·进度款 / full 全款；默认 full 向后兼容</summary>
    public string PaymentType { get; set; } = "full";
    public DateTime? PaymentDate { get; set; }
    public string Status { get; set; } = "pending";
    public long? OaApprovalId { get; set; }
    public string? BankReference { get; set; }
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }

    public CrmContract? Contract { get; set; }
}

// ── P16 客户门户轻量数据 ──────────────────────────────────────────

/// <summary>客户门户在线客服消息。From='me' 客户发出 / 'agent' 客服回复。</summary>
public class CrmPortalChatMessage
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public string From { get; set; } = "agent";
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

/// <summary>客户门户文档下载清单。</summary>
public class CrmPortalDocument
{
    public long Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FileSize { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
    public int Downloads { get; set; }
    public bool IsGlobal { get; set; } = true;  // true=所有客户可见；false=仅 CustomerId 客户
    public long? CustomerId { get; set; }
}

// ── 线索/潜客（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）────────────────────────

/// <summary>
/// 尚未成交的潜客线索。百度/抖音加盟为网络大量潜客，企微私域为小批量定制，1688 为批量采购。
/// 转化后 ConvertedCustomerId 指向由线索生成的正式客户。
/// 来源渠道/业务模式/阶段取值见 DemoCompanyProfile.LeadSources / CustomerBusinessModels / LeadStages。
/// </summary>
public class CrmLead
{
    public long LeadId { get; set; }
    public string LeadCode { get; set; } = string.Empty;
    public string LeadName { get; set; } = string.Empty;
    public string? SourceChannel { get; set; }
    public string? BusinessModel { get; set; }
    public string Stage { get; set; } = "new";
    public string? IntentLevel { get; set; }   // A/B/C 意向等级
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Remark { get; set; }
    /// <summary>转化后关联的正式客户；null 表示尚未转化。</summary>
    public long? ConvertedCustomerId { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// ── 周期性跟进提醒（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）──────────────────

/// <summary>
/// 周期性客户跟进提醒（如"每月23日前主动询问缺货"）。
/// 负责人到期在待办中看到，主动联系客户后标记完成；系统按周期生成下一次。
/// </summary>
public class CrmFollowUpReminder
{
    public long ReminderId { get; set; }
    public string ReminderCode { get; set; } = string.Empty;
    public long CustomerId { get; set; }
    /// <summary>关联产品 SKU 型号（如 TQ-ETWJ-QC-044-1），null 表示客户级提醒。</summary>
    public string? SkuCode { get; set; }
    /// <summary>触发日：每月的几号（1-31）。</summary>
    public int DayOfMonth { get; set; }
    /// <summary>到期要执行的动作，如"主动询问缺货并确认下月订货量"。</summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>负责人 UMC UserId（如李四=3）。</summary>
    public long AssignedTo { get; set; }
    public string? AssignedToName { get; set; }
    /// <summary>active / paused。</summary>
    public string Status { get; set; } = "active";
    /// <summary>最近一次到期已处理月份（yyyy-MM），避免同月重复提醒。</summary>
    public string? LastDoneMonth { get; set; }
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public CrmCustomer? Customer { get; set; }
}

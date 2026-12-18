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

    public CrmQuote? Quote { get; set; }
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

    public CrmContract? Contract { get; set; }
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

// ── 线索/潜客（DEMO_COMPANY_PROFILE.md 契约）────────────────────────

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

// ── 周期性跟进提醒（DEMO_COMPANY_PROFILE.md 契约）──────────────────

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

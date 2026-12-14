namespace OctopusCommon.Seeding;

/// <summary>
/// 演示公司主数据契约：易尤集团 → 易潮玩。
/// 对应 DEMO_COMPANY_PROFILE.md，各模块 DbSeeder 从此处按业务键取值，禁止散落硬编码。
/// 约定对齐 .claude/rules/seed-data.md 规则 8（单一契约表）与规则 2（幂等业务键）。
/// </summary>
public static class DemoCompanyProfile
{
    // ============ 供应商品类常量（MES）============
    public static class SupplierCategories
    {
        public const string Packaging = "packaging";       // 包装
        public const string SemiFinished = "semi_finished"; // 半成品
        public const string Sticker = "sticker";           // 贴纸

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
            { Packaging, SemiFinished, Sticker };

        public static string Normalize(string? c) =>
            string.IsNullOrWhiteSpace(c) ? Packaging : c.Trim().ToLowerInvariant();

        public static bool IsValid(string? c) => All.Contains(Normalize(c));
    }

    // ============ 客户类型常量（CRM）============
    public static class CustomerTypes
    {
        public const string Customer = "customer";     // 客户
        public const string Agent = "agent";           // 代理商
        public const string Franchisee = "franchisee"; // 加盟商

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
            { Customer, Agent, Franchisee };

        public static string Normalize(string? t) =>
            string.IsNullOrWhiteSpace(t) ? Customer : t.Trim().ToLowerInvariant();

        public static bool IsValid(string? t) => All.Contains(Normalize(t));
    }

    // ============ 线索来源渠道（CRM Lead.SourceChannel）============
    public static class LeadSources
    {
        public const string WechatPrivate = "wechat_private"; // 企微私域
        public const string Alibaba1688 = "1688";             // 1688 批量客户
        public const string Baidu = "baidu";                  // 百度加盟代理（网络潜客）
        public const string Douyin = "douyin";                // 抖音加盟（大量潜客）

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
            { WechatPrivate, Alibaba1688, Baidu, Douyin };

        public static string Normalize(string? s) =>
            string.IsNullOrWhiteSpace(s) ? WechatPrivate : s.Trim().ToLowerInvariant();

        public static bool IsValid(string? s) => All.Contains(Normalize(s));
    }

    // ============ 业务模式（CRM Lead/Customer.BusinessModel）============
    public static class CustomerBusinessModels
    {
        public const string Custom = "custom";           // 定制（企微私域小批量定制）
        public const string Bulk = "bulk";               // 批量分销（1688 批量采购发货）
        public const string Franchise = "franchise";     // 加盟（百度/抖音加盟）
        public const string Agency = "agency";           // 代理（百度代理）

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
            { Custom, Bulk, Franchise, Agency };

        public static string Normalize(string? m) =>
            string.IsNullOrWhiteSpace(m) ? Bulk : m.Trim().ToLowerInvariant();

        public static bool IsValid(string? m) => All.Contains(Normalize(m));
    }

    // ============ 线索生命周期阶段（CRM Lead.Stage）============
    public static class LeadStages
    {
        public const string New = "new";             // 新线索
        public const string Contacted = "contacted"; // 已联系
        public const string Qualified = "qualified"; // 已确认意向
        public const string Converted = "converted";  // 已转化
        public const string Lost = "lost";           // 已流失

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
            { New, Contacted, Qualified, Converted, Lost };

        public static string Normalize(string? s) =>
            string.IsNullOrWhiteSpace(s) ? New : s.Trim().ToLowerInvariant();

        public static bool IsValid(string? s) => All.Contains(Normalize(s));
    }

    // ============ 渠道类型：新增内容推广渠道（OMS）============
    public const string ChannelTypePromotion = "promotion";

    // ============ 组织架构（UMC 部门树）============
    /// <summary>(DeptId, ParentId, 名称, OrderNum)。ID 用 500+ 段，避开既有 1-11/100-107。</summary>
    public static readonly (long Id, long ParentId, string Name, int Order)[] Departments =
    [
        (500, 0,   "易尤集团",             0),
        (501, 500, "易潮玩",               0),
        (502, 501, "研发设计部",           1),
        (503, 501, "电商运营部",           2),
        (504, 503, "国内电商组",           1),
        (505, 503, "海外电商组",           2),
        (506, 501, "供应链部",             3),
        (507, 501, "渠道经销部",           4),
    ];

    /// <summary>易潮玩子公司根节点 DeptId，供人员归属演示引用。</summary>
    public const long ChiChaoWanDeptId = 501;

    // ============ 电商渠道（OMS Channel）============
    /// <summary>(ChannelCode, 名称, ChannelType)。复用既有 DOUYIN/AMAZON/SHOPIFY，其余新增。</summary>
    public static readonly (string Code, string Name, string Type)[] Channels =
    [
        ("ALIBABA",   "阿里巴巴 1688",       "marketplace"),
        ("BAIDU",     "百度百家号",          ChannelTypePromotion),
        ("ALIEXPRESS", "速卖通 AliExpress",  "marketplace"),
        ("WECHAT_PRIVATE", "企微私域",       "private_domain"),
    ];

    // ============ 店铺（OMS Shop）============
    /// <summary>(ShopCode, ChannelCode, 名称, Region, Currency)。独立 EY- 编号段。</summary>
    public static readonly (string Code, string ChannelCode, string Name, string Region, string Currency)[] Shops =
    [
        ("EY-ALI-01",  "ALIBABA",   "易潮玩阿里店01",   "国内", "CNY"),
        ("EY-ALI-02",  "ALIBABA",   "易潮玩阿里店02",   "国内", "CNY"),
        ("EY-ALI-03",  "ALIBABA",   "易潮玩阿里店03",   "国内", "CNY"),
        ("EY-ALI-04",  "ALIBABA",   "易潮玩阿里店04",   "国内", "CNY"),
        ("EY-ALI-05",  "ALIBABA",   "易潮玩阿里店05",   "国内", "CNY"),
        ("EY-DY-CUSTOM", "DOUYIN",  "易潮玩抖音定制号", "国内", "CNY"),
        ("EY-BD-PROMO",  "BAIDU",   "易潮玩百家号推广", "国内", "CNY"),
        ("EY-AMZ-US",  "AMAZON",    "ChiChaoWan Amazon US", "海外", "USD"),
        ("EY-AMZ-DE",  "AMAZON",    "ChiChaoWan Amazon DE", "海外", "EUR"),
        ("EY-AE-EU",   "ALIEXPRESS","ChiChaoWan AliExpress EU", "海外", "EUR"),
        ("EY-SHP-EU",  "SHOPIFY",   "ChiChaoWan Shopify EU", "海外", "EUR"),
    ];

    // ============ 上游供应商（MES）============
    /// <summary>(SupplierCode, 名称, 品类)。</summary>
    public static readonly (string Code, string Name, string Category)[] Suppliers =
    [
        ("SUP-EY-001", "东莞彩印包装",   SupplierCategories.Packaging),
        ("SUP-EY-002", "广州礼盒制品",   SupplierCategories.Packaging),
        ("SUP-EY-003", "深圳潮玩半成品", SupplierCategories.SemiFinished),
        ("SUP-EY-004", "义乌潮玩配件",   SupplierCategories.SemiFinished),
        ("SUP-EY-005", "中山贴纸工艺",   SupplierCategories.Sticker),
    ];

    // ============ 下游客户（CRM）============
    /// <summary>(CustomerCode, 名称, 类型, 等级, 来源渠道, 业务模式)。</summary>
    public static readonly (string Code, string Name, string Type, string Level, string Source, string Model)[] Customers =
    [
        ("CUS-EY-001", "潮玩 collections 直营客户", CustomerTypes.Customer,    "A", LeadSources.WechatPrivate, CustomerBusinessModels.Custom),
        ("CUS-EY-002", "星潮文创零售",              CustomerTypes.Customer,    "B", LeadSources.Alibaba1688,   CustomerBusinessModels.Bulk),
        ("CUS-EY-003", "华东潮玩代理商",            CustomerTypes.Agent,       "A", LeadSources.Baidu,         CustomerBusinessModels.Agency),
        ("CUS-EY-004", "华南潮玩代理商",            CustomerTypes.Agent,       "B", LeadSources.Baidu,         CustomerBusinessModels.Agency),
        ("CUS-EY-005", "潮玩加盟·杭州店",           CustomerTypes.Franchisee,  "C", LeadSources.Douyin,        CustomerBusinessModels.Franchise),
        ("CUS-EY-006", "潮玩加盟·成都店",           CustomerTypes.Franchisee,  "C", LeadSources.Douyin,        CustomerBusinessModels.Franchise),
    ];

    // ============ 线索/潜客（CRM Lead）============
    /// <summary>
    /// 尚未成交的潜客线索。(LeadCode, 名称, 来源渠道, 业务模式, 阶段, 意向等级, 联系人, 电话)。
    /// 编号段 LED-EY-；百度/抖音为大量网络潜客，企微/1688 为小批量定制与批量采购线索。
    /// </summary>
    public static readonly (string Code, string Name, string Source, string Model, string Stage, string Intent, string Contact, string Phone)[] Leads =
    [
        ("LED-EY-001", "百度·潮玩加盟意向-北京",   LeadSources.Baidu,         CustomerBusinessModels.Franchise, LeadStages.New,       "A", "王先生", "13900010001"),
        ("LED-EY-002", "百度·潮玩代理意向-上海",   LeadSources.Baidu,         CustomerBusinessModels.Agency,    LeadStages.Contacted,  "B", "李女士", "13900010002"),
        ("LED-EY-003", "百度·潮玩加盟意向-广州",   LeadSources.Baidu,         CustomerBusinessModels.Franchise, LeadStages.Qualified,  "A", "张先生", "13900010003"),
        ("LED-EY-004", "抖音·加盟咨询-成都",       LeadSources.Douyin,        CustomerBusinessModels.Franchise, LeadStages.New,       "B", "陈女士", "13900010004"),
        ("LED-EY-005", "抖音·加盟咨询-武汉",       LeadSources.Douyin,        CustomerBusinessModels.Franchise, LeadStages.Contacted,  "C", "刘先生", "13900010005"),
        ("LED-EY-006", "企微私域·手办小批量定制",  LeadSources.WechatPrivate, CustomerBusinessModels.Custom,    LeadStages.Qualified,  "A", "赵女士", "13900010006"),
        ("LED-EY-007", "1688·批量采购询价-义乌",   LeadSources.Alibaba1688,   CustomerBusinessModels.Bulk,      LeadStages.Contacted,  "A", "孙先生", "13900010007"),
    ];
}

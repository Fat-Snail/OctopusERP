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
    /// <summary>(CustomerCode, 名称, 类型, 等级)。</summary>
    public static readonly (string Code, string Name, string Type, string Level)[] Customers =
    [
        ("CUS-EY-001", "潮玩 collections 直营客户", CustomerTypes.Customer,    "A"),
        ("CUS-EY-002", "星潮文创零售",              CustomerTypes.Customer,    "B"),
        ("CUS-EY-003", "华东潮玩代理商",            CustomerTypes.Agent,       "A"),
        ("CUS-EY-004", "华南潮玩代理商",            CustomerTypes.Agent,       "B"),
        ("CUS-EY-005", "潮玩加盟·杭州店",           CustomerTypes.Franchisee,  "C"),
        ("CUS-EY-006", "潮玩加盟·成都店",           CustomerTypes.Franchisee,  "C"),
    ];
}

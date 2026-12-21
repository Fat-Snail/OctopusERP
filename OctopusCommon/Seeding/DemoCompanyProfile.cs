namespace OctopusCommon.Seeding;

/// <summary>
/// 演示公司主数据契约：易尤集团 → 易潮玩。
/// 对应 docs/requirements/DEMO_COMPANY_PROFILE.md，各模块 DbSeeder 从此处按业务键取值，禁止散落硬编码。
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
        ("EY-WECHAT",  "WECHAT_PRIVATE", "易潮玩企微私域店", "国内", "CNY"),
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
        // YE-34：盲盒综合厂（生肖系列盲盒询价对象 A/B/C 三厂）
        ("SUP-EY-006", "东莞潮玩一厂",   SupplierCategories.SemiFinished),
        ("SUP-EY-007", "汕头澄海玩具二厂", SupplierCategories.SemiFinished),
        ("SUP-EY-008", "揭阳榕城盲盒三厂", SupplierCategories.SemiFinished),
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

    // ================================================================
    // 业务员（UMC 用户，已由既有种子提供 UserId=3 李四，此处仅作契约引用）
    // ================================================================
    /// <summary>业务员李四的 UMC UserId。CRM 询盘/合同/客户的 AssignedTo/CreatedBy 统一引用。</summary>
    public const long SalesRepLiSiUserId = 3;
    public const string SalesRepLiSiName = "李四";

    // ================================================================
    // 演示账号（UMC 用户 + 角色，由 UMC DbSeeder 幂等落地）
    // ================================================================
    /// <summary>
    /// 易尤集团租户管理员：功能权限齐全，数据范围限定易尤集团部门树（500+），
    /// 看不到章鱼科技(1)/海星科技(9)。固定 UserId=510 / RoleId=10，避开既有 1-6/100-105。
    /// </summary>
    public const long YiYouAdminUserId = 510;
    public const string YiYouAdminUserName = "yiyi_admin";
    public const string YiYouAdminDisplayName = "易尤集团管理员";
    public const long YiYouAdminRoleId = 10;
    public const string YiYouAdminRoleKey = "yiyi_admin";

    /// <summary>
    /// 易尤业务员角色：仅本人数据范围（DataScope=4），授销售相关菜单；
    /// 追加给既有李四(UserId=3)，与 FIN 的 sales 视角对齐。固定 RoleId=11。
    /// </summary>
    public const long YiYouSalesRoleId = 11;
    public const string YiYouSalesRoleKey = "yiyi_sales";

    /// <summary>
    /// 采购员李梅（YE-34）：UserId=511 / RoleId=12，归属易潮玩·供应链部(506)。
    /// 登录 MES 见「采购工作台」；询价/模具/来料检验等写权限由 MES 平台角色映射授予。
    /// </summary>
    public const long BuyerLiMeiUserId = 511;
    public const string BuyerLiMeiUserName = "limei";
    public const string BuyerLiMeiDisplayName = "李梅";
    public const long YiYouBuyerRoleId = 12;
    public const string YiYouBuyerRoleKey = "yiyi_buyer";

    /// <summary>
    /// 物控 MC 黄建伟（YE-34）：UserId=512 / RoleId=13，归属易潮玩·供应链部(506)。
    /// 登录 MES 见「MC 物控工作台」；MRP/生产订单/工单/排程写权限由 MES 平台角色映射授予。
    /// </summary>
    public const long McHuangJianweiUserId = 512;
    public const string McHuangJianweiUserName = "huangjianwei";
    public const string McHuangJianweiDisplayName = "黄建伟";
    public const long YiYouMcRoleId = 13;
    public const string YiYouMcRoleKey = "yiyi_mc";

    /// <summary>采购员/物控归属部门：易潮玩→供应链部。</summary>
    public const long SupplyChainDeptId = 506;

    /// <summary>
    /// 仓库主管蔡明（YE-35）：UserId=513 / RoleId=14，归属易潮玩·供应链部(506)。
    /// 登录 WMS 见「生产仓看板」；上架/齐套发料/线边补料/退料余料/循环盘点写权限
    /// 由 WMS 平台角色映射（yiyi_warehouse → 仓库作业岗权限集）授予。
    /// </summary>
    public const long WarehouseCaiMingUserId = 513;
    public const string WarehouseCaiMingUserName = "caiming";
    public const string WarehouseCaiMingDisplayName = "蔡明";
    public const long YiYouWarehouseRoleId = 14;
    public const string YiYouWarehouseRoleKey = "yiyi_warehouse";

    // ================================================================
    // YE-35 生产仓（蔡明）：仓/库位/单据业务键与线边规则契约
    // ================================================================
    /// <summary>
    /// 生产仓场景常量。主库复用原材料仓 WH-003（采购物料库存所在地），
    /// 线边仓 WH-EY-LS 为 line_side 仓型；单据编号独立 CM- 段，不碰既有链路。
    /// </summary>
    public static class ProductionWarehouse
    {
        /// <summary>生产主仓（原材料仓）：收货暂存/质检/存储/退料/余料专属位均在此仓。</summary>
        public const string MainWarehouseCode = "WH-003";
        /// <summary>线边仓（产线工位旁，触发式拉动补料）。</summary>
        public const string LineSideWarehouseCode = "WH-EY-LS";
        public const string LineSideWarehouseName = "易潮玩线边仓";

        // 库位编码（主仓）
        public const string ReceivingLocation = "RCV-01";   // 收货暂存区
        public const string QcLocation = "QC-01";           // 质检区
        public const string StorageA = "A-01-01";           // 存储区 A 类（快动）
        public const string StorageB = "A-01-02";           // 存储区 B 类（中动）
        public const string StorageC = "A-01-03";           // 存储区 C 类（慢动）
        public const string RemnantLocation = "B-01-01";    // 余料专属货位
        public const string ReturnLocation = "RTN-01";      // 待退料区
        public const string DefectLocation = "DFC-01";      // 不良品区
        // 库位编码（线边仓）
        public const string LineInLocation = "LS-IN";       // 车间接收位（齐套发料所有权转移落点）
        public const string LineStation1 = "LS-01";         // 注塑工位
        public const string LineStation2 = "LS-02";         // 组装工位
        public const string LineStation3 = "LS-03";         // 包装工位

        // 演示单据号（CM- 段，幂等 marker）
        public const string AsnNo = "ASN-CM-001";
        public const string InboundNo1 = "IN-CM-001";       // MAT-EY-001 短装差异收货
        public const string InboundNo2 = "IN-CM-002";       // MAT-EY-002 全收待检
        public const string IqcNo1 = "IQC-CM-001";
        public const string IqcNo2 = "IQC-CM-002";
        public const string PutawayNo = "PT-CM-001";
        public const string WaveNo = "WV-CM-001";           // WO-EY-002 已交接波次
        public const string FeedDocNo = "TL-CM-001";        // 投料单
        public const string JitNo = "JIT-CM-001";           // 线边低于触发线已生成
        public const string ReturnNo = "RT-CM-001";         // WO-EY-002 退料（超耗预警）
        public const string RemnantCode = "RM-EY-000001";   // 已赋码余料
        public const string CountNoToday = "CC-CM-001";     // 今日 A 类循环盘点（差异待确认）
        public const string CountNoHistory = "CC-CM-000";   // 昨日 A 类（已闭环，重复差异预警用）
        public const string AdjustNoHistory = "ADJ-CM-000";

        /// <summary>退料演示口径：WO-EY-002 已完工 90 辆（计划 100），按 BOM 卷积理论消耗。</summary>
        public const string ReturnWorkOrderCode = "WO-EY-002";
        public const decimal ReturnCompletedQty = 90m;

        /// <summary>线边存量规则：(工位库位, 物料编码, 最小存量, 最大存量, 触发方式)。</summary>
        public static readonly (string Location, string MaterialCode, decimal Min, decimal Max, string Mode)[] LineSideRules =
        [
            (LineStation1, "MAT-EY-001", 50m, 200m, "two_bin"),
            (LineStation2, "MAT-EY-002", 40m, 160m, "kanban"),
            (LineStation3, "MAT-EY-003", 100m, 400m, "two_bin"),
        ];

        /// <summary>线边初始存量快照（in_production）：LS-01 低于触发线，已生成 JIT-CM-001。</summary>
        public static readonly (string Location, string MaterialCode, decimal Qty)[] LineSideStock =
        [
            (LineStation1, "MAT-EY-001", 30m),
            (LineStation2, "MAT-EY-002", 120m),
            (LineStation3, "MAT-EY-003", 350m),
        ];

        /// <summary>ABC 循环盘点频率（天）：快动品每天 / 中动品每周 / 慢动品每月。</summary>
        public static int CycleFrequencyDays(string abcClass) => abcClass?.Trim().ToUpperInvariant() switch
        {
            "A" => 1,
            "B" => 7,
            "C" => 30,
            _ => 30,
        };
    }

    /// <summary>统一种子密码（与既有 SeedPasswordPolicyTests 约定一致）。</summary>
    public const string DemoAccountPassword = "Admin@123";

    // ================================================================
    // 产品 SKU（PLM）：型号 = SkuCode，供 CRM 合同/询盘明细 PlmProductId 关联
    // ================================================================
    /// <summary>
    /// (SkuCode, 产品名, 系列, 售价, 成本价)。三款均为易潮玩在售潮玩，型号即 SKU 编码。
    /// </summary>
    public static readonly (string SkuCode, string ProductName, string Series, decimal Price, decimal Cost)[] Products =
    [
        ("MC-FRXX-LM-054-A", "鸣潮·凡人联名盲盒",  "鸣潮联名", 68m,  28m),
        ("TQ-ETWJ-QC-044-1", "童趣系列·霹雳赛车",  "童趣系列", 45m,  18m),
        ("TQ-ETWJ-WO-014-1", "童趣系列·艾莎公主玩偶", "童趣系列", 52m, 22m),
    ];

    /// <summary>产品所属类目名（PLM Category），独立新建避免污染既有数码/服装类目。</summary>
    public const string ProductCategoryName = "潮玩";

    /// <summary>按型号取产品定义，供各模块 seeder 引用。</summary>
    public static (string SkuCode, string ProductName, string Series, decimal Price, decimal Cost) RequireProduct(string skuCode) =>
        Array.Find(Products, p => p.SkuCode == skuCode);

    /// <summary>成品计量单位（工单/出入库共用）。</summary>
    public static string ProductUnitFor(string skuCode) => skuCode switch
    {
        "TQ-ETWJ-QC-044-1" => "辆", // 霹雳赛车
        _ => "只",
    };

    /// <summary>
    /// 三款产品固定 ProductId（跨库关联用）。PLM 播种时显式写入此 ID，
    /// CRM 合同明细 PlmProductId 直接引用（CRM 与 PLM 是不同数据库，无法本地查询）。
    /// 9000+ 独立段，避开 PLM 既有自增 ID。按 Products 顺序对应。
    /// </summary>
    public static long ProductIdFor(string skuCode) => skuCode switch
    {
        "MC-FRXX-LM-054-A" => 9001,
        "TQ-ETWJ-QC-044-1" => 9002,
        "TQ-ETWJ-WO-014-1" => 9003,
        _ => 0,
    };

    // ================================================================
    // 李四名下三个真实客户（CRM）：含来源渠道、联系人、电话、公司
    // ================================================================
    /// <summary>
    /// (CustomerCode, 公司/客户名, 来源渠道, 联系人, 电话, 客户类型)。
    /// 编号段 CUS-LS-，与既有 CUS-EY-（主数据演示客户）隔离。
    /// </summary>
    public static readonly (string Code, string Name, string Source, string Contact, string Phone, string Type)[] LiSiCustomers =
    [
        ("CUS-LS-001", "淘乐乐淘宝店铺",   LeadSources.Alibaba1688,   "郭志业", "13008409432", CustomerTypes.Customer),
        ("CUS-LS-002", "天使美贸易公司",   LeadSources.Douyin,        "林美轩", "13108409432", CustomerTypes.Franchisee),
        ("CUS-LS-003", "福州天成超市",     LeadSources.WechatPrivate, "李百诚", "13508409432", CustomerTypes.Customer),
    ];

    // ================================================================
    // 客户治理（CRM 客户归属 / 生命周期 / 隐私 / 公海保护期）
    // ================================================================
    /// <summary>归属类型：专属(负责人唯一) / 公司(基础信息全员可见) / 公海(无负责人可领取)。</summary>
    public static class CustomerOwnershipTypes
    {
        public const string Private = "private";
        public const string Company = "company";
        public const string Pool = "pool";
    }

    /// <summary>生命周期：线索 → 潜客 → 已确认 → 成交 → 公海。</summary>
    public static class CustomerLifecycleStages
    {
        public const string Lead = "lead";
        public const string Prospect = "prospect";
        public const string Qualified = "qualified";
        public const string Won = "won";
        public const string Pool = "pool";
    }

    /// <summary>隐私级别：normal(负责人/管理员可见联系方式) / restricted(显式留痕查看)。</summary>
    public static class CustomerPrivacyLevels
    {
        public const string Normal = "normal";
        public const string Restricted = "restricted";
    }

    /// <summary>易潮玩渠道经销部（UMC DeptId），作为李四客户归属部门。</summary>
    public const long SalesRepLiSiDeptId = 507;

    /// <summary>公海保护期（天）：零售 30 / 加盟 60 / 代理项目 90。</summary>
    public static int ProtectionDaysFor(string? customerType) => CustomerTypes.Normalize(customerType) switch
    {
        CustomerTypes.Franchisee => 60,
        CustomerTypes.Agent => 90,
        _ => 30,
    };

    /// <summary>
    /// 李四三客户的治理属性：(CustomerCode, LifecycleStage, PrivacyLevel, OwnerDeptId)。
    /// 归属人统一 <see cref="SalesRepLiSiUserId"/>；保护期按客户类型由 <see cref="ProtectionDaysFor"/> 推导。
    /// </summary>
    public static readonly (string Code, string Stage, string Privacy, long OwnerDeptId)[] LiSiCustomerGovernance =
    [
        ("CUS-LS-001", CustomerLifecycleStages.Won,      CustomerPrivacyLevels.Restricted, SalesRepLiSiDeptId),
        ("CUS-LS-002", CustomerLifecycleStages.Qualified, CustomerPrivacyLevels.Restricted, SalesRepLiSiDeptId),
        ("CUS-LS-003", CustomerLifecycleStages.Won,      CustomerPrivacyLevels.Restricted, SalesRepLiSiDeptId),
    ];

    // ================================================================
    // 三笔业务（CRM 合同 / 询盘 / 定金 / 周期提醒）
    // ================================================================
    /// <summary>
    /// 业务①：郭志业定制盲盒订单 —— 500只鸣潮·凡人联名盲盒，定金3万，2027-01-21 出库。
    /// 落点：CrmContract + CrmContractItem(PlmProductId) + CrmPayment(定金)。
    /// </summary>
    public sealed record CustomOrderSpec(
        string CustomerCode = "CUS-LS-001",
        string SkuCode = "MC-FRXX-LM-054-A",
        decimal Quantity = 500,
        decimal DepositAmount = 30000m,
        string DeliveryDate = "2027-01-21",
        string Remark = "鸣潮×凡人联名盲盒定制 500 只，定金 3 万");

    /// <summary>
    /// 业务②：林美轩询盘 —— 是否有批量的儿童玩具定制。
    /// 落点：CrmInquiry(AssignedTo=李四) + CrmInquiryItem(产品名, 数量)。
    /// </summary>
    public sealed record InquirySpec(
        string CustomerCode = "CUS-LS-002",
        string Title = "儿童玩具批量定制询盘",
        string Description = "客户询问是否有批量的儿童玩具定制，等待报价与打样",
        string ProductName = "儿童玩具（批量定制）",
        decimal Quantity = 1000);

    /// <summary>
    /// 业务③：李百诚月度按需订购两款童趣系列，每月 23 日前主动询问缺货。
    /// 落点：CrmContract + 2×CrmContractItem + 2×FollowUpReminder。
    /// </summary>
    public sealed record SubscriptionSpec(
        string CustomerCode = "CUS-LS-003"); // 两款 SKU 见 MonthlyOrderSkus

    /// <summary>李百诚每月按需订购的两款 SKU。</summary>
    public static readonly string[] MonthlyOrderSkus =
        ["TQ-ETWJ-QC-044-1", "TQ-ETWJ-WO-014-1"];

    /// <summary>周期性跟进提醒：每月 23 日前主动询问缺货。</summary>
    public const int RestockReminderDayOfMonth = 23;
    public const string RestockReminderAction = "主动询问缺货并确认下月订货量";

    /// <summary>
    /// 其他客户的周期性补货提醒（销售工作台"本月待办"演示）。与李百诚两条 23 日提醒独立编号段 RM-EY-。
    /// (提醒编码, 客户编码, 每月触发日, 动作, 负责人UMCUserId)。
    /// 客户编码引用 <see cref="LiSiCustomers"/>，负责人默认李四(=3)。
    /// </summary>
    public static readonly (string ReminderCode, string CustomerCode, int DayOfMonth, string Action, long AssignedTo)[] AdditionalReminders =
    [
        ("RM-EY-001", "CUS-LS-001", 18, "询问淘宝店铺下月补货计划", SalesRepLiSiUserId),
        ("RM-EY-002", "CUS-LS-002", 25, "跟进批量定制打样进度并确认下单意向", SalesRepLiSiUserId),
        ("RM-EY-003", "CUS-EY-002", 28, "询问星潮文创零售月末补货需求", SalesRepLiSiUserId),
    ];

    /// <summary>三笔业务的单号（独立编号段，幂等 marker）。</summary>
    public static class BizDocs
    {
        public const string CustomContractCode = "HT-LS-001";   // 郭志业定制合同
        public const string DepositCode = "SK-LS-001";          // 定金收款
        public const string InquiryCode = "INQ-LS-002";         // 林美轩询盘
        public const string SubscriptionContractCode = "HT-LS-003"; // 李百诚月度框架合同
    }

    // ================================================================
    // BOM 物料主数据（PLM plm_material）：包装 / 半成品 / 贴纸
    // ================================================================
    /// <summary>
    /// (MaterialCode, 名称, 品类, 单位, 规格, 供应商品编码)。
    /// 物料是采购与 BOM 的共同业务键；品类与供应商品类对齐，便于核查"采购向谁买".
    /// </summary>
    public static readonly (string Code, string Name, string Category, string Unit, string Spec, string SupplierCode)[] Materials =
    [
        ("MAT-EY-001", "盲盒公仔白胚",       SupplierCategories.SemiFinished, "只", "PVC 未上色 8cm",        "SUP-EY-003"),
        ("MAT-EY-002", "鸣潮联名彩盒",       SupplierCategories.Packaging,    "个", "120×90×60mm 四色印刷",  "SUP-EY-001"),
        ("MAT-EY-003", "鸣潮联名贴纸",       SupplierCategories.Sticker,      "张", "热敏不干胶 50×50mm",    "SUP-EY-005"),
        ("MAT-EY-004", "霹雳赛车白胚",       SupplierCategories.SemiFinished, "辆", "合金车模 1:64 未喷漆",  "SUP-EY-004"),
        ("MAT-EY-005", "赛车吸塑包装",       SupplierCategories.Packaging,    "套", "PET 透明吸塑+卡纸",     "SUP-EY-002"),
        ("MAT-EY-006", "童趣系列贴纸",       SupplierCategories.Sticker,      "张", "铜版纸不干胶 30×30mm",  "SUP-EY-005"),
        ("MAT-EY-007", "艾莎公主玩偶白胚",   SupplierCategories.SemiFinished, "只", "毛绒填充 25cm 未着装",  "SUP-EY-003"),
        ("MAT-EY-008", "玩偶开窗礼品盒",     SupplierCategories.Packaging,    "个", "220×160×80mm 开窗",     "SUP-EY-002"),
        // YE-34：生肖系列盲盒备货（公仔白模 + 包装套件）
        ("MAT-EY-009", "生肖盲盒·公仔白模",   SupplierCategories.SemiFinished, "只", "PVC 素体 6cm 含磁吸",             "SUP-EY-006"),
        ("MAT-EY-010", "生肖盲盒·包装套件",   SupplierCategories.Packaging,    "套", "350g 白卡覆哑膜烫金+吸塑内托+角色卡", "SUP-EY-008"),
    ];

    /// <summary>物料固定 MaterialId（9301+ 段）。PLM 内部稳定 ID，避免跨重启漂移。</summary>
    public static long MaterialIdFor(string materialCode)
    {
        var idx = Array.FindIndex(Materials, m => m.Code == materialCode);
        return idx < 0 ? 0 : 9301 + idx;
    }

    /// <summary>按物料编码取定义。</summary>
    public static (string Code, string Name, string Category, string Unit, string Spec, string SupplierCode) RequireMaterial(string materialCode) =>
        Array.Find(Materials, m => m.Code == materialCode);

    // ================================================================
    // 产品类型（ItemType）与半成品产品（PLM plm_product）
    // ================================================================
    /// <summary>
    /// PLM 产品类型：成品 / 半成品。主流 ERP 把成品、半成品统一为"物料/产品"，
    /// 靠类型字段区分，BOM 自关联（半成品既作子项又作父项），不拆成两张表。
    /// </summary>
    public static class ItemTypes
    {
        public const string Finished = "finished";       // 成品
        public const string SemiFinished = "semi_finished"; // 半成品

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
            { Finished, SemiFinished };

        public static bool IsValid(string? t) => !string.IsNullOrWhiteSpace(t) && All.Contains(t.Trim());
    }

    /// <summary>
    /// 半成品产品：与 semi_finished 物料一一对应（SkuCode = MaterialCode，靠业务键关联）。
    /// 幂等种子提升为 plm_product，使产品库同时能看到成品与半成品；物料表身份保留供采购/BOM 引用。
    /// 半成品成本价取物料基准采购价，售价 0（不直接对外销售）。
    /// </summary>
    public sealed record SemiFinishedProductSpec(string SkuCode, string ProductName, string Unit, decimal CostPrice);

    public static readonly SemiFinishedProductSpec[] SemiFinishedProducts =
    [
        new("MAT-EY-001", "盲盒公仔白胚（半成品）", "只", 8.0m),
        new("MAT-EY-004", "霹雳赛车白胚（半成品）", "辆", 12.0m),
        new("MAT-EY-007", "艾莎公主玩偶白胚（半成品）", "只", 12.0m),
    ];

    /// <summary>半成品产品固定 ProductId（9101+ 段，避开成品 9001-9003 与既有自增）。</summary>
    public static long SemiFinishedProductIdFor(string skuCode)
    {
        var idx = Array.FindIndex(SemiFinishedProducts, p => p.SkuCode == skuCode);
        return idx < 0 ? 0 : 9101 + idx;
    }

    // ================================================================
    // 成品 BOM 与工序（PLM ManufacturingVersion + BomItem + Operation）
    // ================================================================
    /// <summary>BOM 明细：(物料编码, 单机用量, 损耗率)。</summary>
    public sealed record BomLineSpec(string MaterialCode, decimal Quantity, decimal LossRate);

    /// <summary>工序：(工序编码, 名称, 所需能力, 标准工时秒, 换型分钟)。</summary>
    public sealed record OperationSpec(string Code, string Name, string Capability, int CycleSec, int SetupMin);

    /// <summary>一款成品的制造版本：BOM 明细 + 工序路线。</summary>
    public sealed record ManufacturingSpec(
        string SkuCode, string Version,
        BomLineSpec[] Lines, OperationSpec[] Operations);

    /// <summary>
    /// 三款成品的制造版本 V1.0。BOM 行由包装/半成品/贴纸构成；工序覆盖成型→表面处理→组装→包装。
    /// 状态统一为 released（已发布），使 PLM→MES 同步校验可放行。
    /// </summary>
    public static readonly ManufacturingSpec[] Manufacturing =
    [
        new("MC-FRXX-LM-054-A", "V1.0",
            [new("MAT-EY-001", 1m, 0.03m), new("MAT-EY-002", 1m, 0.02m), new("MAT-EY-003", 2m, 0.01m)],
            [new("OP-EY-MOLD", "注塑成型", "MOLDING", 45, 20), new("OP-EY-PAINT", "上色喷涂", "PAINTING", 60, 15),
             new("OP-EY-ASSY", "公仔组装", "ASSEMBLY", 30, 5), new("OP-EY-PACK", "装盒贴标", "PACKAGING", 20, 5)]),
        new("TQ-ETWJ-QC-044-1", "V1.0",
            [new("MAT-EY-004", 1m, 0.03m), new("MAT-EY-005", 1m, 0.02m), new("MAT-EY-006", 1m, 0.01m)],
            [new("OP-EY-MOLD", "车模压铸", "MOLDING", 40, 20), new("OP-EY-PAINT", "喷漆", "PAINTING", 50, 15),
             new("OP-EY-ASSY", "车轮组装", "ASSEMBLY", 25, 5), new("OP-EY-PACK", "吸塑包装", "PACKAGING", 18, 5)]),
        new("TQ-ETWJ-WO-014-1", "V1.0",
            [new("MAT-EY-007", 1m, 0.04m), new("MAT-EY-008", 1m, 0.02m), new("MAT-EY-006", 1m, 0.01m)],
            [new("OP-EY-CUT", "毛绒裁片", "CUTTING", 35, 10), new("OP-EY-FILL", "填充缝制", "SEWING", 70, 10),
             new("OP-EY-DRESS", "着装整形", "ASSEMBLY", 40, 5), new("OP-EY-PACK", "装盒贴标", "PACKAGING", 20, 5)]),
    ];

    // ================================================================
    // 采购流程（MES 采购单 → WMS 入库单）
    // ================================================================
    /// <summary>采购明细：(物料编码, 数量, 单价)。金额由 Math.Round(数量×单价,2) 得出。</summary>
    public sealed record PurchaseLineSpec(string MaterialCode, decimal Quantity, decimal UnitPrice);

    /// <summary>
    /// 一张采购单：(单号, 供应商编码, 状态, 预计交货日, 明细)。
    /// 每家易潮玩供应商一张，覆盖包装/半成品/贴纸三类采购。
    /// </summary>
    public sealed record PurchaseSpec(
        string Code, string SupplierCode, string Status, string ExpectedDelivery, PurchaseLineSpec[] Lines);

    /// <summary>采购单号前缀（独立段，不碰 PO-2024-*）。</summary>
    public const string PurchaseCodePrefix = "PO-EY-";
    /// <summary>入库单号前缀（独立段，不碰 IN-2024-* / IN-RMA-*）。</summary>
    public const string InboundCodePrefix = "IN-EY-";

    /// <summary>
    /// 6 张采购单，每家供应商至少一张；状态 approved = 审批通过，已生成 WMS 入库单。
    /// PO-EY-006 为盲盒量产前的贴纸追加备料（首批 600 张不足覆盖 500 只 × 2 张/只的 BOM 用量）。
    /// </summary>
    public static readonly PurchaseSpec[] Purchases =
    [
        new("PO-EY-001", "SUP-EY-001", "approved", "2026-12-20", [new("MAT-EY-002", 600m, 1.5m)]),
        new("PO-EY-002", "SUP-EY-002", "approved", "2026-12-20",
            [new("MAT-EY-005", 400m, 2.2m), new("MAT-EY-008", 400m, 3.0m)]),
        new("PO-EY-003", "SUP-EY-003", "approved", "2026-12-22",
            [new("MAT-EY-001", 600m, 8.0m), new("MAT-EY-007", 400m, 12.0m)]),
        new("PO-EY-004", "SUP-EY-004", "approved", "2026-12-22", [new("MAT-EY-004", 400m, 15.0m)]),
        new("PO-EY-005", "SUP-EY-005", "approved", "2026-12-24",
            [new("MAT-EY-003", 600m, 0.3m), new("MAT-EY-006", 800m, 0.25m)]),
        new("PO-EY-006", "SUP-EY-005", "approved", "2026-12-26", [new("MAT-EY-003", 600m, 0.3m)]),
    ];

    /// <summary>采购单固定 PurchaseId（9401+ 段）。跨库写入 WMS 入库单 MesPurchaseOrderId。</summary>
    public static long PurchaseIdFor(string purchaseCode)
    {
        var idx = Array.FindIndex(Purchases, p => p.Code == purchaseCode);
        return idx < 0 ? 0 : 9401 + idx;
    }

    /// <summary>入库单固定 InboundId（9301+ 段，与 MaterialId 段共享前缀但不同表）。</summary>
    public static long InboundIdFor(string purchaseCode)
    {
        var idx = Array.FindIndex(Purchases, p => p.Code == purchaseCode);
        return idx < 0 ? 0 : 9501 + idx;
    }

    /// <summary>采购单含税金额（元，2 位小数）。</summary>
    public static decimal PurchaseAmount(PurchaseSpec p) =>
        Math.Round(p.Lines.Sum(l => l.Quantity * l.UnitPrice), 2);

    /// <summary>由采购单号派生入库单号（PO-EY-001 → IN-EY-001）。</summary>
    public static string InboundCodeFor(string purchaseCode) =>
        $"{InboundCodePrefix}{purchaseCode[PurchaseCodePrefix.Length..]}";

    // ================================================================
    // 生产流程（MES 工单 + 工序报工 → WMS 完工入库）
    // ================================================================
    /// <summary>工单号前缀（独立段，不碰既有 WO-2024* 演示工单）。</summary>
    public const string WorkOrderCodePrefix = "WO-EY-";

    /// <summary>完工入库单号前缀（独立段，与采购入库 IN-EY- 区分）。</summary>
    public const string ProductionInboundCodePrefix = "IN-PRD-EY-";

    /// <summary>成品仓（完工入库与销售出库共用）。</summary>
    public const string FinishedGoodsWarehouseCode = "WH-001";

    /// <summary>工序能力 → 工作中心（报工归属车间）。</summary>
    public static string WorkCenterFor(string capability) => capability switch
    {
        "MOLDING" => "成型车间",
        "PAINTING" => "涂装车间",
        "ASSEMBLY" => "组装车间",
        "PACKAGING" => "包装车间",
        "CUTTING" => "裁片车间",
        "SEWING" => "缝制车间",
        _ => "综合车间",
    };

    /// <summary>
    /// 一道工序的报工结果：实际节拍、合格/不良/返工数、停机时长与原因、操作工。
    /// OperationCode 与 Manufacturing 的工序编码对齐。
    /// </summary>
    public sealed record ProcessReportSpec(
        string OperationCode, int ActualCycleSec, decimal QualifiedQty, decimal DefectQty,
        decimal ReworkQty, int DowntimeMinutes, string? DowntimeReason, string OperatorName);

    /// <summary>
    /// 一张生产工单：成品、计划/实际起止、状态、完工数与各工序报工明细。
    /// 时间线为演示用 Mock：物料齐套后计划 2026-12-28 开工，2027-01 中旬完工，
    /// 衔接 2027-01-16/21 的销售出库。按演示当前日期（2026-12-18）三张工单
    /// 均为「已排产 · 待开工」：无实际起止、完工数 0、工序报工为 0（开工后才录入）。
    /// </summary>
    public sealed record ProductionOrderSpec(
        string Code, string SkuCode, decimal PlannedQty, string Workshop,
        string PlannedStart, string PlannedEnd, string ActualStart, string ActualEnd,
        string Status, decimal CompletedQty, string Remark, ProcessReportSpec[] Reports);

    /// <summary>
    /// 3 张生产工单：三款成品各一张，数量与 OMS 已成交订单一致
    /// （盲盒 500 只对应郭志业定制单；霹雳赛车/艾莎玩偶各 100 只对应李百诚月度单）。
    /// 状态 scheduled（已排产/待开工）：今天 2026-12-18 尚未到计划开工日 2026-12-28。
    /// Reports 为计划工序（操作工为计划指派），报工数量/停机均为 0，待开工后由 MES 报工填充。
    /// </summary>
    public static readonly ProductionOrderSpec[] ProductionOrders =
    [
        new("WO-EY-001", "MC-FRXX-LM-054-A", 500m, "易潮玩一号车间",
            "2026-12-28", "2027-01-15", "", "",
            "scheduled", 0m, "鸣潮·凡人联名盲盒 500 只（郭志业定制单备货）",
            [
                new("OP-EY-MOLD",  0, 0m, 0m, 0m, 0, null, "王建国"),
                new("OP-EY-PAINT", 0, 0m, 0m, 0m, 0, null, "陈志强"),
                new("OP-EY-ASSY",  0, 0m, 0m, 0m, 0, null, "刘晓敏"),
                new("OP-EY-PACK",  0, 0m, 0m, 0m, 0, null, "周秀兰"),
            ]),
        new("WO-EY-002", "TQ-ETWJ-QC-044-1", 100m, "易潮玩二号车间",
            "2026-12-28", "2027-01-05", "", "",
            "scheduled", 0m, "童趣系列·霹雳赛车 100 辆（李百诚月度单备货）",
            [
                new("OP-EY-MOLD",  0, 0m, 0m, 0m, 0, null, "王建国"),
                new("OP-EY-PAINT", 0, 0m, 0m, 0m, 0, null, "陈志强"),
                new("OP-EY-ASSY",  0, 0m, 0m, 0m, 0, null, "刘晓敏"),
                new("OP-EY-PACK",  0, 0m, 0m, 0m, 0, null, "周秀兰"),
            ]),
        new("WO-EY-003", "TQ-ETWJ-WO-014-1", 100m, "易潮玩二号车间",
            "2026-12-28", "2027-01-08", "", "",
            "scheduled", 0m, "童趣系列·艾莎公主玩偶 100 只（李百诚月度单备货）",
            [
                new("OP-EY-CUT",   0, 0m, 0m, 0m, 0, null, "赵丽华"),
                new("OP-EY-FILL",  0, 0m, 0m, 0m, 0, null, "孙桂芳"),
                new("OP-EY-DRESS", 0, 0m, 0m, 0m, 0, null, "刘晓敏"),
                new("OP-EY-PACK",  0, 0m, 0m, 0m, 0, null, "周秀兰"),
            ]),
    ];

    /// <summary>演示当前日期下「已排产待开工」的工单状态码（MES mes_work_order.status）。</summary>
    public const string WorkOrderStatusScheduled = "scheduled";

    /// <summary>生产工单固定 WorkOrderId（9801+ 段）。WMS 完工入库单据此回链 MesWorkOrderId。</summary>
    public static long WorkOrderIdFor(string workOrderCode)
    {
        var idx = Array.FindIndex(ProductionOrders, w => w.Code == workOrderCode);
        return idx < 0 ? 0 : 9801 + idx;
    }

    /// <summary>完工入库单固定 InboundId（9901+ 段）。</summary>
    public static long ProductionInboundIdFor(string workOrderCode)
    {
        var idx = Array.FindIndex(ProductionOrders, w => w.Code == workOrderCode);
        return idx < 0 ? 0 : 9901 + idx;
    }

    /// <summary>由工单号派生完工入库单号（WO-EY-001 → IN-PRD-EY-001）。</summary>
    public static string ProductionInboundCodeFor(string workOrderCode) =>
        $"{ProductionInboundCodePrefix}{workOrderCode[WorkOrderCodePrefix.Length..]}";

    /// <summary>按工单号取工单定义（不存在返回 null）。</summary>
    public static ProductionOrderSpec? FindProductionOrder(string workOrderCode) =>
        Array.Find(ProductionOrders, w => w.Code == workOrderCode);

    /// <summary>某款成品生产 quantity 只所需的某物料量（含 BOM 损耗率）。</summary>
    public static decimal MaterialRequirementFor(string skuCode, string materialCode, decimal quantity)
    {
        var mfg = Array.Find(Manufacturing, x => x.SkuCode == skuCode);
        var line = mfg?.Lines.FirstOrDefault(l => l.MaterialCode == materialCode);
        return line is null ? 0m : Math.Round(line.Quantity * (1m + line.LossRate) * quantity, 2);
    }

    /// <summary>全部生产工单对某物料的总需求量（含损耗）。</summary>
    public static decimal TotalMaterialRequirement(string materialCode) =>
        ProductionOrders.Sum(w => MaterialRequirementFor(w.SkuCode, materialCode, w.PlannedQty));

    /// <summary>某物料的累计采购量（跨全部采购单）。</summary>
    public static decimal TotalMaterialPurchased(string materialCode) =>
        Purchases.Where(p => p.Status == "approved")
                 .Sum(p => p.Lines.Where(l => l.MaterialCode == materialCode).Sum(l => l.Quantity));

    /// <summary>物料是否齐套（累计采购量 ≥ 全部工单需求量）。</summary>
    public static bool IsMaterialKitComplete(string materialCode) =>
        TotalMaterialPurchased(materialCode) >= TotalMaterialRequirement(materialCode);

    // ================================================================
    // 销售订单（OMS）与出库单（WMS）：李四两笔成交业务
    // ================================================================
    /// <summary>
    /// CRM 合同固定 ID，用于跨库回链 OmsOrder.CrmContractId / WmsOutboundOrder.CrmContractId。
    /// 取自 CrmDbSeeder.SeedLiSiBusiness 的种子顺序（HT-LS-001=7、HT-LS-003=8）；
    /// CRM 与 OMS/WMS 是不同数据库，无法本地查询，故以契约固定。若 CRM 种子顺序变化需同步调整。
    /// </summary>
    public static long CrmContractIdFor(string contractCode) => contractCode switch
    {
        BizDocs.CustomContractCode => 7L,
        BizDocs.SubscriptionContractCode => 8L,
        _ => 0,
    };

    /// <summary>
    /// 一张李四成交订单：(平台单号, 店铺编码, 客户名, 电话, SKU, 数量, 单价, 状态, 下单日, CRM 合同号, 备注)。
    /// 林美轩询盘未成交，不生成 OMS 订单。
    /// </summary>
    public sealed record LiSiOrderSpec(
        string ExternalOrderNo, string ShopCode, string CustomerName, string Phone,
        string SkuCode, decimal Quantity, decimal UnitPrice, string Status,
        string OrderDate, string ContractCode, string Remark);

    /// <summary>3 张订单：郭志业定制 1 张 + 李百诚月度订购按 SKU 拆 2 张。</summary>
    public static readonly LiSiOrderSpec[] LiSiOrders =
    [
        new("EY-LS-CUSTOM-001", "EY-ALI-01", "淘乐乐淘宝店铺 / 郭志业", "13008409432",
            "MC-FRXX-LM-054-A", 500m, 68m, "paid", "2026-12-16",
            BizDocs.CustomContractCode, "鸣潮×凡人联名盲盒定制 500 只；定金 3 万已收，计划 2027-01-21 出库"),
        new("EY-LS-SUB-QC-001", "EY-WECHAT", "福州天成超市 / 李百诚", "13508409432",
            "TQ-ETWJ-QC-044-1", 100m, 45m, "paid", "2026-12-01",
            BizDocs.SubscriptionContractCode, "童趣系列·霹雳赛车月度订购；每月 23 日前主动询问缺货"),
        new("EY-LS-SUB-WO-001", "EY-WECHAT", "福州天成超市 / 李百诚", "13508409432",
            "TQ-ETWJ-WO-014-1", 100m, 52m, "paid", "2026-12-01",
            BizDocs.SubscriptionContractCode, "童趣系列·艾莎公主玩偶月度订购；每月 23 日前主动询问缺货"),
    ];

    /// <summary>李四订单固定 OrderId（9601+ 段，避开既有 1～11）。</summary>
    public static long OrderIdFor(string externalOrderNo)
    {
        var idx = Array.FindIndex(LiSiOrders, o => o.ExternalOrderNo == externalOrderNo);
        return idx < 0 ? 0 : 9601 + idx;
    }

    /// <summary>郭志业定制单的销售出库计划（当前为待出库，2027-01-21 发货）。</summary>
    public const string LiSiOutboundCode = "OUT-LS-001";
    public const long LiSiOutboundId = 9701;
    public const string LiSiOutboundWarehouseCode = "WH-001"; // 华南主仓（成品）
    public const string LiSiOutboundPlanDate = "2027-01-21";

    /// <summary>
    /// 一张销售出库单：(单号, 固定 Id, 平台订单号, 仓库, 计划发货日, 收件人, 地址)。
    /// 全部为 pending（尚未发货），与完工入库后的 2027-01 发货计划一致。
    /// </summary>
    public sealed record SalesOutboundSpec(
        string Code, long Id, string ExternalOrderNo, string WarehouseCode,
        string PlanDate, string Recipient, string ShipAddress);

    /// <summary>
    /// 3 张销售出库单，与 3 张 OMS 订单一一对应：
    /// 郭志业定制盲盒 500 只（2027-01-21）；李百诚月度两款各 100 只（2027-01-16）。
    /// </summary>
    public static readonly SalesOutboundSpec[] SalesOutbounds =
    [
        new(LiSiOutboundCode, LiSiOutboundId, "EY-LS-CUSTOM-001", LiSiOutboundWarehouseCode,
            LiSiOutboundPlanDate, "郭志业 / 淘乐乐淘宝店铺", "浙江省金华市义乌市福田街道国际商贸城 2 区"),
        new("OUT-LS-002", 9702, "EY-LS-SUB-QC-001", LiSiOutboundWarehouseCode,
            "2027-01-16", "李百诚 / 福州天成超市", "福建省福州市鼓楼区五四路 128 号"),
        new("OUT-LS-003", 9703, "EY-LS-SUB-WO-001", LiSiOutboundWarehouseCode,
            "2027-01-16", "李百诚 / 福州天成超市", "福建省福州市鼓楼区五四路 128 号"),
    ];

    // ================================================================
    // FIN 财务管理（应收 / 应付 / 凭证）：李四销售 + 易潮玩采购
    // ================================================================
    /// <summary>李四三张订单的平台单号，供 FIN 记账取金额（与 LiSiOrders 对齐）。</summary>
    public const string GuoOrderNo = "EY-LS-CUSTOM-001";
    public const string LiQcOrderNo = "EY-LS-SUB-QC-001";
    public const string LiWoOrderNo = "EY-LS-SUB-WO-001";

    /// <summary>按平台订单号取李四订单金额（数量 × 单价）。</summary>
    public static decimal LiSiAmount(string externalOrderNo)
    {
        var o = Array.Find(LiSiOrders, x => x.ExternalOrderNo == externalOrderNo);
        return o is null ? 0 : Math.Round(o.Quantity * o.UnitPrice, 2);
    }

    /// <summary>FIN 需补齐的会计期间（幂等按 PeriodCode；均 open 允许记账）。</summary>
    public static readonly (string Code, int Year, int Month)[] FinancePeriods =
    [
        ("2026-12", 2026, 12),
        ("2027-01", 2027, 1),
    ];

    /// <summary>
    /// FIN 业务单号：作为应收/应付发票号、收款/付款 BankReference 与凭证 SourceRef 的稳定业务键。
    /// Source 取 crm-ar / crm-receipt / mes-ap，与 ArService/ApService 既有口径一致。
    /// </summary>
    public static class FinanceDocs
    {
        public const string GuoArInvoice = "AR-LS-001";        // 郭志业定制单应收（¥34,000）
        public const string LiArInvoice = "AR-LS-003";         // 李百诚月度应收（¥9,700）
        public const string GuoDepositReceipt = "RCP-LS-001";  // 郭志业定金收款（¥30,000，2026-12-16）
        public const string LiReceipt = "RCP-LS-003";          // 李百诚月度收款（¥9,700，2026-12-01，OMS 订单 paid）
        public const string ApInvoicePrefix = "AP-EY-";        // 采购应付发票前缀（AP-EY-001..005）
        public const string SourceAr = "crm-ar";
        public const string SourceReceipt = "crm-receipt";
        public const string SourceAp = "mes-ap";
        public const string SourceApPayment = "mes-ap-payment";
    }

    /// <summary>由采购单号派生应付发票号（PO-EY-001 → AP-EY-001）。</summary>
    public static string ApInvoiceNoFor(string purchaseCode) =>
        $"{FinanceDocs.ApInvoicePrefix}{purchaseCode[PurchaseCodePrefix.Length..]}";

    // ================================================================
    // 货款动向（YE-31）：定金 / 已结单 / 四窗口成交量
    // ================================================================

    /// <summary>
    /// 收款类型（定金拆分口径；空/未知按 full 兼容）。
    /// 口径唯一来源：FIN 应收收款（fin_ar_receipt.PaymentType）与 CRM 回款（crm_payment.PaymentType）共用。
    /// </summary>
    public static class PaymentTypes
    {
        public const string Deposit = "deposit"; // 定金
        public const string Balance = "balance"; // 尾款 / 进度款
        public const string Full = "full";       // 全款

        public static string Normalize(string? type)
        {
            var t = type?.Trim().ToLowerInvariant();
            return t is Deposit or Balance or Full ? t : Full;
        }
    }

    /// <summary>成交量时间窗口定义（相对参考日解析，区间左闭右开 [Start, End)）。</summary>
    public sealed record SalesWindowSpec(string Key, string Label);

    /// <summary>
    /// 成交量/回款多窗口口径：
    /// - month：本月（自然月）
    /// - quarter：本季度（自然季）
    /// - halfyear：半年 = 含本月在内的近 6 个自然月（如 2026-12 → 2026-07-01 ~ 2027-01-01）
    /// - lastyear：上年（公历 1/1 ~ 12/31）
    /// 成交量 = 应收发票金额（按发票日期，即成交/开票日）；回款 = 收款单金额（按收款日期）。
    /// </summary>
    public static class SalesWindows
    {
        public const string Month = "month";
        public const string Quarter = "quarter";
        public const string HalfYear = "halfyear";
        public const string LastYear = "lastyear";

        public static readonly SalesWindowSpec[] All =
        [
            new(Month, "本月"),
            new(Quarter, "本季度"),
            new(HalfYear, "半年"),
            new(LastYear, "上年"),
        ];

        public static SalesWindowSpec? Find(string? key) =>
            All.FirstOrDefault(w => string.Equals(w.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>按参考日解析窗口区间；未知 key 返回 null。</summary>
        public static (DateTime Start, DateTime End)? Resolve(string? key, DateTime today)
        {
            var monthStart = new DateTime(today.Year, today.Month, 1);
            return key?.Trim().ToLowerInvariant() switch
            {
                Month => (monthStart, monthStart.AddMonths(1)),
                Quarter => (new DateTime(today.Year, ((today.Month - 1) / 3) * 3 + 1, 1),
                            new DateTime(today.Year, ((today.Month - 1) / 3) * 3 + 1, 1).AddMonths(3)),
                HalfYear => (monthStart.AddMonths(-5), monthStart.AddMonths(1)),
                LastYear => (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year, 1, 1)),
                _ => null,
            };
        }
    }

    // ================================================================
    // FIN 角色化 BI 与成本核算（docs/plans/FIN_SYSTEM_PLAN.md Phase 1）
    // ================================================================

    /// <summary>
    /// CRM 客户固定 CustomerId（跨库维度引用用）。取自 CRM 种子顺序，与 CrmContractIdFor 同策略：
    /// FIN 分录无法本地查 CRM 库，维度只能靠契约固定 ID 关联。
    /// </summary>
    public static long CrmCustomerIdFor(string customerCode) => customerCode switch
    {
        "CUS-LS-001" => 30L, // 淘乐乐淘宝店铺 / 郭志业
        "CUS-LS-002" => 31L, // 天使美贸易公司 / 林美轩
        "CUS-LS-003" => 32L, // 福州天成超市 / 李百诚
        _ => 0,
    };

    /// <summary>按李四订单的客户名取客户编码（FIN 维度回填用）。</summary>
    public static string CustomerCodeForOrder(string externalOrderNo)
    {
        var o = Array.Find(LiSiOrders, x => x.ExternalOrderNo == externalOrderNo);
        if (o is null) return string.Empty;
        return o.CustomerName.Contains("郭志业") || o.CustomerName.Contains("淘乐乐") ? "CUS-LS-001"
             : o.CustomerName.Contains("李百诚") || o.CustomerName.Contains("天成") ? "CUS-LS-003"
             : string.Empty;
    }

    /// <summary>
    /// OMS 渠道固定 ChannelId（FIN 分录渠道维度用）。取自 OMS 渠道种子顺序。
    /// 只列易潮玩业务涉及的渠道，其余返回 0（表示未分配）。
    /// </summary>
    public static long OmsChannelIdFor(string channelCode) => channelCode switch
    {
        "ALIBABA" => 9L,
        "BAIDU" => 10L,
        "WECHAT_PRIVATE" => 12L,
        "DOUYIN" => 4L,
        _ => 0,
    };

    /// <summary>按店铺编码取渠道编码（易潮玩店铺 → 渠道）。</summary>
    public static string ChannelCodeForShop(string shopCode) => shopCode switch
    {
        "EY-ALI-01" or "EY-ALI-02" or "EY-ALI-03" or "EY-ALI-04" or "EY-ALI-05" => "ALIBABA",
        "EY-DOUYIN" => "DOUYIN",
        "EY-WECHAT" => "WECHAT_PRIVATE",
        _ => string.Empty,
    };

    /// <summary>FIN 角色（数据视角，不是权限放大器；数据范围由服务端强制过滤）。</summary>
    public static class FinRoles
    {
        public const string Ceo = "ceo";                // 集团总裁：经营全貌
        public const string Sales = "sales";            // 业务员：仅本人数据
        public const string Accountant = "accountant";  // 会计：账务待办与平衡
    }

    /// <summary>
    /// FIN 角色镜像（UMC 用户 → FIN 角色）。演示用映射，落地到 fin_user_role 表。
    /// admin 同时具备全部视角；editor 为既有「记账员」，映射为会计。
    /// </summary>
    public static readonly (long UmcUserId, string UserName, string FinRole)[] FinUserRoles =
    [
        (1L, "admin",    FinRoles.Ceo),
        (2L, "zhangsan", FinRoles.Ceo),
        (3L, "lisi",     FinRoles.Sales),
        (5L, "editor",   FinRoles.Accountant),
        (YiYouAdminUserId, YiYouAdminUserName, FinRoles.Ceo), // 易尤租户管理员：经营全貌视角
    ];

    // ---------------- 成本核算参数 ----------------

    /// <summary>人工小时费率（元/工时）。成本卷积用，Mock 值可改。</summary>
    public const decimal LaborHourRate = 30m;

    /// <summary>制造费用率（元/工时，按直接人工工时分摊）。成本卷积用，Mock 值可改。</summary>
    public const decimal OverheadRatePerHour = 60m;

    /// <summary>产品成本版本号（幂等键之一）。</summary>
    public const string CostVersion = "V1.0";

    /// <summary>物料最新采购单价（从 Purchases 明细取；未采购过的物料返回 0）。</summary>
    public static decimal MaterialUnitPrice(string materialCode)
    {
        decimal price = 0m;
        foreach (var p in Purchases)
            foreach (var l in p.Lines)
                if (l.MaterialCode == materialCode) price = l.UnitPrice; // 后出现者覆盖，取最新采购价
        return price;
    }

    /// <summary>一款成品的标准成本拆解：(直接材料, 直接人工, 制造费用, 合计)。</summary>
    public static (decimal Material, decimal Labor, decimal Overhead, decimal Total) ProductStandardCost(string skuCode)
    {
        var mfg = Array.Find(Manufacturing, x => x.SkuCode == skuCode);
        if (mfg is null) return (0m, 0m, 0m, 0m);

        // 直接材料 = Σ(用量 × (1+损耗率) × 物料采购单价)
        var material = mfg.Lines.Sum(l =>
            l.Quantity * (1m + l.LossRate) * MaterialUnitPrice(l.MaterialCode));

        // 直接人工 = Σ(工序标准工时秒) × 人工小时费率 ÷ 3600
        // 先乘后除：避免「秒÷3600」产生无限小数后再乘费率导致精度截断（165s×30/3600=1.375 精确）
        var totalCycleSec = mfg.Operations.Sum(o => o.CycleSec);
        var labor = Math.Round(totalCycleSec * LaborHourRate / 3600m, 2);

        // 制造费用 = 直接人工工时 × 制造费用率（同为秒 × 费率 ÷ 3600）
        var overhead = Math.Round(totalCycleSec * OverheadRatePerHour / 3600m, 2);

        material = Math.Round(material, 2);
        return (material, labor, overhead, Math.Round(material + labor + overhead, 2));
    }

    /// <summary>销售成本（COGS）= 数量 × 产品标准成本。</summary>
    public static decimal CogsFor(string skuCode, decimal quantity) =>
        Math.Round(ProductStandardCost(skuCode).Total * quantity, 2);

    // ---------------- 应收应付账龄口径（FIN Phase 1） ----------------

    /// <summary>账龄分桶：(标签, 起天, 止天含)。按发票日起算，未到期（负天数）归入首桶。</summary>
    public static readonly (string Label, int MinDays, int MaxDays)[] AgingBuckets =
    [
        ("0-30 天", 0, 30),
        ("31-60 天", 31, 60),
        ("61-90 天", 61, 90),
        ("90 天以上", 91, int.MaxValue),
    ];

    /// <summary>付款计划分桶：(标签, 起天, 止天含, 是否逾期)。按到期日起算，负数=逾期。</summary>
    public static readonly (string Label, int MinDays, int MaxDays)[] PaymentPlanBuckets =
    [
        ("已逾期", int.MinValue, -1),
        ("7 天内", 0, 7),
        ("8-30 天", 8, 30),
        ("31-90 天", 31, 90),
        ("90 天以上", 91, int.MaxValue),
    ];

    /// <summary>按天数取账龄桶标签（未到期归首桶）。</summary>
    public static string AgingBucketFor(int days) =>
        Array.Find(AgingBuckets, b => days >= b.MinDays && days <= b.MaxDays).Label ?? AgingBuckets[0].Label;

    /// <summary>按到期剩余天数取付款计划桶标签。</summary>
    public static string PaymentPlanBucketFor(int daysUntilDue) =>
        Array.Find(PaymentPlanBuckets, b => daysUntilDue >= b.MinDays && daysUntilDue <= b.MaxDays).Label ?? PaymentPlanBuckets[^1].Label;

    // ================================================================
    // YE-34 盲盒采购询价（RFQ）：生肖系列盲盒 · 3 家工厂分项阶梯报价
    // ================================================================
    /// <summary>
    /// 生肖系列盲盒备货询价演示契约：RFQ 单头/询价行/3 家供应商分项报价（每家 3 行 × 4 档阶梯价）
    /// + 模具台账 + 交期里程碑 + IQC 来料检验。由 MesDbSeeder 幂等落地（单号/编码为业务键）。
    /// 报价口径：首单 5000 套时 A 14.2 / B 14.0 / C 15.0 元/套；年度 3 万套时 C 12.4 元反超（长期成本）。
    /// </summary>
    public static class RfqDemo
    {
        public const string RfqCode = "RFQ-20261220-001";
        public const string Title = "生肖系列盲盒备货询价";
        public const string RequiredDate = "2027-02-10";
        public const decimal EstFirstBatchQty = 5000m;
        public const decimal EstAnnualQty = 30000m;
        public const string Status = "quoted";
        public const string Remark =
            "MC 黄建伟按生产计划核算：采购 PVC 公仔半成品（白模）5000 只 + 盲盒包装套件（外盒/内托/角色卡）5000 套；" +
            "首单 5000 套、年度返单预期 3 万套。三家盲盒综合厂分项报价（素体含喷漆 / 模具摊销 / 包装套件），" +
            "每项按 ≤500、501-2000、2001-5000、>5000 四档阶梯价。";

        /// <summary>发布给 A/B/C 三家盲盒综合厂（SupplierCode 引用 <see cref="Suppliers"/>）。</summary>
        public static readonly string[] InvitedSupplierCodes = ["SUP-EY-006", "SUP-EY-007", "SUP-EY-008"];

        public sealed record RfqDemoItem(string MaterialCode, string Unit, decimal Quantity, string SpecJson, string Remark);

        public sealed record RfqTier(decimal MinQty, decimal? MaxQty, decimal UnitPrice);

        public sealed record RfqQuoteLine(
            string MaterialCode, string CostType, string ItemName, string SpecText, string? Note,
            bool TaxIncluded, bool FreightIncluded, RfqTier[] Tiers);

        public sealed record RfqSupplierQuote(
            string SupplierCode, string QuoteRemark, int DeliveryDays, string ValidUntil,
            bool TaxIncluded, bool FreightIncluded, RfqQuoteLine[] Lines);

        public sealed record ToolingSpec(
            string Code, string Name, string ToolingType, string? MaterialCode, string? SupplierCode,
            string Ownership, string AmortizeMode, decimal Cost, decimal AmortizedQty,
            int? LifeShots, int UsedShots, string Status, string Remark);

        public sealed record MilestoneSpec(
            string PurchaseCode, int Sequence, string Name, string PlannedDate,
            string? ActualDate, string Status, string? Note);

        public sealed record IqcSpec(
            string Code, string PurchaseCode, string SupplierCode, string InspectedAt,
            decimal InspectedQty, decimal QualifiedQty, decimal DefectQty,
            string DefectType, string Disposition, string? ReplacementDueDate, string Remark);

        /// <summary>四档标准阶梯：≤500 / 501-2000 / 2001-5000 / >5000。</summary>
        public static RfqTier[] Tiers(decimal p1, decimal p2, decimal p3, decimal p4) =>
        [
            new(0m,    500m,  p1),
            new(501m,  2000m, p2),
            new(2001m, 5000m, p3),
            new(5001m, null,  p4),
        ];

        private const string DollSpecJson =
            """{"材质":"PVC/ABS","尺寸":"6cm","上色要求":"素体/喷漆/移印","磁吸配件":"含强磁磁吸","隐藏款":"含隐藏款独立模具（单独报价）","组装复杂度":"中等"}""";

        private const string PackSpecJson =
            """{"外盒":"350g 白卡覆哑膜·局部烫金","内托":"吸塑内托（可选植绒）","角色卡":"300g 铜版纸四色印刷","防伪":"镭射防伪贴","装箱":"7 层瓦楞"}""";

        public static readonly RfqDemoItem[] Items =
        [
            new("MAT-EY-009", "只", 5000m, DollSpecJson, "公仔半成品（白模）：按设计部确认的 3D 图拆报价颗粒度"),
            new("MAT-EY-010", "套", 5000m, PackSpecJson, "包装套件按套报价：外盒+吸塑内托+角色卡+镭射防伪贴"),
        ];

        public static readonly RfqSupplierQuote[] Quotes =
        [
            // A 厂 东莞潮玩一厂：首单 5000 套 = 8.5 + 1.2 + 4.5 = 14.2 元/套
            new("SUP-EY-006",
                "A 厂（东莞潮玩一厂）：素体 8.5 元（含喷漆/移印）+ 模具摊销 1.2 元（模具 3.6 万按 3 万套摊）+ 包装 4.5 元 = 14.2 元/套（5000 套）；含税含运费，交期 45 天。",
                45, "2027-01-05", true, true,
                [
                    new("MAT-EY-009", "material",  "PVC 公仔素体（含喷漆）", "PVC 素体 6cm 含磁吸 · 喷漆/移印", "含喷漆、移印加工费", true, true,
                        Tiers(11.50m, 10.20m, 8.50m, 7.90m)),
                    new("MAT-EY-009", "tooling",   "注塑模具摊销（6 穴）",   "模具费 3.6 万按 3 万套摊入单价", "模次寿命 3 万次", true, true,
                        Tiers(4.80m, 3.00m, 1.20m, 0.70m)),
                    new("MAT-EY-010", "packaging", "盲盒包装套件",           "外盒 350g 白卡覆哑膜局部烫金+吸塑内托+角色卡+镭射防伪贴", "按套报价", true, true,
                        Tiers(6.50m, 5.50m, 4.50m, 4.00m)),
                ]),

            // B 厂 汕头澄海玩具二厂：首单 5000 套 = 7.8 + 2.0 + 4.2 = 14.0 元/套（表面最低）
            new("SUP-EY-007",
                "B 厂（汕头澄海玩具二厂）：素体 7.8 元（含喷漆）+ 模具摊销 2.0 元（模具 6 万，寿命约 3 万模次、精度更高）+ 包装 4.2 元 = 14.0 元/套（5000 套）；含税含运费，交期 42 天。隐藏款独立模另计 1.8 万。",
                42, "2027-01-08", true, true,
                [
                    new("MAT-EY-009", "material",  "PVC 公仔素体（含喷漆）", "PVC 素体 6cm 含磁吸 · 喷漆/移印", "含喷漆、移印加工费", true, true,
                        Tiers(10.80m, 9.50m, 7.80m, 7.20m)),
                    new("MAT-EY-009", "tooling",   "注塑模具摊销（高精密）", "模具费 6 万按 3 万套摊入单价", "寿命约 3 万模次、精度更高", true, true,
                        Tiers(5.00m, 3.20m, 2.00m, 1.50m)),
                    new("MAT-EY-010", "packaging", "盲盒包装套件",           "外盒 350g 白卡覆哑膜局部烫金+吸塑内托+角色卡+镭射防伪贴", "按套报价", true, true,
                        Tiers(6.20m, 5.20m, 4.20m, 3.80m)),
                ]),

            // C 厂 揭阳榕城盲盒三厂：首单 5000 套 = 9.2 + 0.8 + 5.0 = 15.0 元/套；年返 3 万套 = 12.4 元/套反超
            new("SUP-EY-008",
                "C 厂（揭阳榕城盲盒三厂）：素体 9.2 元（含喷漆）+ 模具摊销 0.8 元（模具 2.4 万按 3 万套摊）+ 包装 5.0 元 = 15.0 元/套（5000 套）；含税含运费，交期 38 天。模具摊销低，返单 3 万套以上长期单价 12.4 元/套，可反超。",
                38, "2027-01-12", true, true,
                [
                    new("MAT-EY-009", "material",  "PVC 公仔素体（含喷漆）", "PVC 素体 6cm 含磁吸 · 喷漆/移印", "含喷漆、移印加工费", true, true,
                        Tiers(12.50m, 11.00m, 9.20m, 7.90m)),
                    new("MAT-EY-009", "tooling",   "注塑模具摊销（经济模）", "模具费 2.4 万按 3 万套摊入单价", "返单 3 万套以上长期单价可反超", true, true,
                        Tiers(2.50m, 1.40m, 0.80m, 0.30m)),
                    new("MAT-EY-010", "packaging", "盲盒包装套件",           "外盒 350g 白卡覆哑膜局部烫金+吸塑内托+角色卡+镭射防伪贴", "按套报价", true, true,
                        Tiers(7.00m, 6.00m, 5.00m, 4.20m)),
                ]),
        ];

        public static readonly ToolingSpec[] Toolings =
        [
            new("TL-20261220-001", "生肖系列·公仔注塑模（6 穴）", "injection", "MAT-EY-009", "SUP-EY-006",
                "company", "unit_price", 36000m, 30000m, 30000, 1200, "in_progress",
                "按 3 万套摊入单价 1.2 元/套；模次寿命 3 万次，已试模 1200 模次"),
            new("TL-20261220-002", "生肖隐藏款·独立模具（金龙）", "hidden_variant", "MAT-EY-009", "SUP-EY-007",
                "company", "separate", 18000m, 0m, 10000, 0, "pending",
                "隐藏款独立模具，单独报价不摊入常规单价；B 厂另行报价 1.8 万"),
            new("TL-20261220-003", "生肖系列·吸塑内托模", "blister", "MAT-EY-010", "SUP-EY-008",
                "supplier", "one_time", 8000m, 0m, 50000, 800, "trial",
                "供应商承担费用，已进入试模；量产前需确认内托与角色卡配套"),
        ];

        public static readonly MilestoneSpec[] Milestones =
        [
            // PO-EY-003（SUP-EY-003 深圳潮玩半成品）：开模→泥样→注塑→上色→组装→包装
            new("PO-EY-003", 1, "开模",     "2026-12-10", "2026-12-09", "done",        "6 穴公仔注塑模开模完成"),
            new("PO-EY-003", 2, "泥样确认", "2026-12-14", "2026-12-14", "done",        "泥样经设计部确认通过"),
            new("PO-EY-003", 3, "注塑",     "2026-12-18", null,         "in_progress", "注塑车间排产中，待出首批"),
            new("PO-EY-003", 4, "上色",     "2026-12-20", null,         "pending",     "喷漆/移印上色，隐藏款需人工手涂"),
            new("PO-EY-003", 5, "组装",     "2026-12-21", null,         "pending",     "磁吸装配 + 组装"),
            new("PO-EY-003", 6, "包装",     "2026-12-22", null,         "pending",     "包装套件到货后配套装箱"),
            // PO-EY-002（SUP-EY-002 广州礼盒制品）：外盒/吸塑/验收 全部按期完成
            new("PO-EY-002", 1, "外盒印刷", "2026-12-16", "2026-12-15", "done",        "哑膜+局部烫金完成，色差复检合格"),
            new("PO-EY-002", 2, "吸塑内托", "2026-12-18", "2026-12-18", "done",        "PET 吸塑内托到厂"),
            new("PO-EY-002", 3, "配套验收", "2026-12-20", "2026-12-20", "done",        "外盒+内托配套验收合格"),
        ];

        public static readonly IqcSpec[] Inspections =
        [
            // IQC-20261220-001：公仔白胚刮花 5 只 → 补货（带补货交期）
            new("IQC-20261220-001", "PO-EY-003", "SUP-EY-003", "2026-12-20",
                50m, 45m, 5m, "scratch", "replace", "2026-12-24",
                "公仔白胚表面刮花 5 只，已拍照发供应商，要求补货 5 只并确认补货交期；补货到前通知仓库暂扣该批"),
            // IQC-20261218-001：礼盒/吸塑抽检合格（正常入库）
            new("IQC-20261218-001", "PO-EY-002", "SUP-EY-002", "2026-12-18",
                30m, 30m, 0m, "other", "accept", null,
                "彩盒/吸塑内托抽检合格，接收"),
        ];
    }
}

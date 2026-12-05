namespace OctopusCommon.Seeding;

/// <summary>
/// 端到端演示场景契约：PLM → OMS → WMS → FIN 四系统按同一业务键串联。
/// 对应 .claude/rules/seed-data.md 硬规则 8（跨系统引用必须关联真实主数据）。
///
/// 设计原则：
/// 1. 每条链路的 ChainKey 就是平台原始订单号，OMS 的 PlatformOrderNo/ExternalOrderNo、
///    WMS 的出库单号/面单/流水 RefNo、FIN 凭证 SourceRef 全部由它派生，杜绝三处硬编码漂移。
/// 2. 商品只用业务键 SkuCode 引用，WMS 侧通过 DemoPlmCatalog.RequireSku 解析真实 PLM 主数据；
///    本契约不复制商品名称/HS 编码等主数据，避免第二份真相来源。
/// 3. 全部演示数据使用 CB-* 编号段，FIN 凭证不用 SIM- 前缀（SIM- 是 FinDbSeeder 的跳过 marker）。
/// </summary>
public static class DemoScenarioCatalog
{
    public sealed record ScenarioChain(
        string ChainKey,            // 统一业务键 = 平台订单号
        string Platform,            // OMS 渠道编码
        string ShopCode,            // OMS 店铺编码
        string SkuCode,             // PLM SKU 业务键（WMS 侧解析真实主数据）
        string DestinationCountry,
        string Currency,
        string OrderStatus,
        string OutboundStatus,
        string LabelStatus,
        string ClearanceStatus,
        string FinSource,           // FIN Voucher.Source
        string? FinVoucherNo,       // null = 尚未过账（在途链路）
        decimal AmountCny,          // FIN 过账金额（人民币，避免汇率浮点误差）
        string Remark);

    /// <summary>链路 A：亚马逊德国站已妥投完结单，全链路 closed-loop。</summary>
    public static readonly ScenarioChain Completed = new(
        ChainKey: "CB-AMZ-DE-2601",
        Platform: "AMAZON",
        ShopCode: "AMZ-DE",
        SkuCode: "TS-RED-M",
        DestinationCountry: "DE",
        Currency: "EUR",
        OrderStatus: "completed",
        OutboundStatus: "shipped",
        LabelStatus: "delivered",
        ClearanceStatus: "released",
        FinSource: "oms-order",
        FinVoucherNo: "CBV-AMZ-DE-2601",
        AmountCny: 1369.23m,
        Remark: "链路A 完结：亚马逊DE站 T恤 2 件，妥投放行并过账");

    /// <summary>链路 B：Shopify 欧洲站扣关退款单，全异常闭环。</summary>
    public static readonly ScenarioChain Detained = new(
        ChainKey: "CB-SHP-EU-2602",
        Platform: "SHOPIFY",
        ShopCode: "SHP-EU",
        SkuCode: "DR-WHT-S",
        DestinationCountry: "DE",
        Currency: "EUR",
        OrderStatus: "refunded",
        OutboundStatus: "shipped",
        LabelStatus: "exception",
        ClearanceStatus: "detained",
        FinSource: "oms-aftersale",
        FinVoucherNo: "CBV-SHP-EU-2602-R",
        AmountCny: 2300.00m,
        Remark: "链路B 异常：Shopify EU 连衣裙扣关，售后退款红冲");

    /// <summary>链路 C：TikTok US 在途单，尚未妥投/过账，用于展示未完成态。</summary>
    public static readonly ScenarioChain InTransit = new(
        ChainKey: "CB-TT-US-2603",
        Platform: "TIKTOK",
        ShopCode: "TT-US",
        SkuCode: "TS-RED-M",
        DestinationCountry: "US",
        Currency: "USD",
        OrderStatus: "shipped",
        OutboundStatus: "shipped",
        LabelStatus: "in_transit",
        ClearanceStatus: "declared",
        FinSource: "oms-order",
        FinVoucherNo: null,
        AmountCny: 0m,
        Remark: "链路C 在途：TikTok US T恤，清关申报中，未过账");

    public static readonly ScenarioChain[] All = [Completed, Detained, InTransit];

    public static ScenarioChain Require(string chainKey) =>
        All.FirstOrDefault(x => x.ChainKey == chainKey)
        ?? throw new InvalidOperationException($"链路 {chainKey} 未在端到端演示契约中声明。");

    /// <summary>由业务键派生各系统单号，保证四系统用同一把钥匙可串联。</summary>
    public static string OutboundCode(ScenarioChain c) => $"OUT-{c.ChainKey}";
    public static string LabelNo(ScenarioChain c) => $"LBL-{c.ChainKey}";
    public static string TrackingNo(ScenarioChain c) => $"TRK-{c.ChainKey}";
    public static string ClearanceNo(ScenarioChain c) => $"CLR-{c.ChainKey}";
    public static string CustomsDocNo(ScenarioChain c) => $"DEC-{c.ChainKey}";
    public static string OmsOrderNo(ScenarioChain c) => $"OMS-{c.ChainKey}";
    public static string AfterSaleNo(ScenarioChain c) => $"AS-{c.ChainKey}";
    // CB-24~40：B5 全功能单号同样由业务键派生，避免 DEMO 编号与链路脱节。
    public static string RmaNo(ScenarioChain c) => $"RMA-{c.ChainKey}";
    public static string QcNo(ScenarioChain c) => $"QC-{c.ChainKey}";
    public static string BillNo(ScenarioChain c) => $"BILL-{c.ChainKey}";
    public static string SuggestionNo(ScenarioChain c) => $"RPL-{c.ChainKey}";
    public static string LabelOrderNo(ScenarioChain c) => $"LB-{c.ChainKey}";
    public static string HeadwayNo(ScenarioChain c) => $"HW-{c.ChainKey}";
    public static string InboundNo(ScenarioChain c) => $"IN-RMA-{c.ChainKey}";
    public static string AuditTraceId(ScenarioChain c) => $"trace-{c.ChainKey}";

    /// <summary>链路货主维度：链路 A/C 自营货主 1，链路 B 第三方货主 2（CB-40 数据隔离 + CB-33 按货主计费）。</summary>
    public static long OwnerId(ScenarioChain c) => c.ChainKey == Detained.ChainKey ? 2L : 1L;

    /// <summary>链路仓库维度：与 SeedLinkedScenarioDemo 出库仓一致。</summary>
    public static string WarehouseCode(ScenarioChain c) => c.ChainKey == Detained.ChainKey ? "WH-CN-NINGBO"
        : c.ChainKey == InTransit.ChainKey ? "WH-US-LAX" : "WH-DE01";

    /// <summary>
    /// 链路多商品明细：主 SKU（c.SkuCode）+ 可选搭售 SKU，均为 PLM 真实商品。
    /// 一单多 SKU 才能真正压测「订单金额=明细之和」「出库多明细」「计费按件/重累加」。
    /// </summary>
    public sealed record ChainLine(string SkuCode, decimal Qty, decimal UnitPrice);
    public static IReadOnlyList<ChainLine> Lines(ScenarioChain c) => c.ChainKey switch
    {
        var k when k == Completed.ChainKey =>
            [new ChainLine("TS-RED-M", 2m, 89m), new ChainLine("DR-WHT-S", 1m, 299m)], // 混装：T恤2+连衣裙1
        var k when k == Detained.ChainKey =>
            [new ChainLine("DR-WHT-S", 1m, 299m), new ChainLine("TS-RED-M", 1m, 89m)], // 扣关：连衣裙+搭售T恤
        var k when k == InTransit.ChainKey =>
            [new ChainLine("TS-RED-M", 1m, 89m)],                                        // 在途：单品
        _ => [new ChainLine(c.SkuCode, 1m, 89m)],
    };
    /// <summary>链路订单金额 = 明细之和（OMS TotalAmount / WMS 双金额台账 / FIN 过账共用）。</summary>
    public static decimal OrderAmount(ScenarioChain c) => Math.Round(Lines(c).Sum(x => x.Qty * x.UnitPrice), 2);

    /// <summary>
    /// 链路计费事件：每个链路按真实业务动作产生费用（出库操作费/头程/贴标/仓租），
    /// RefNo 指向真实业务单号，账单金额 = 事件金额之和，可逐笔追溯。
    /// </summary>
    public sealed record ChargeSpec(string FeeType, string RefType, string RefNo, decimal Qty, string Unit, decimal UnitPrice);
    public static IReadOnlyList<ChargeSpec> Charges(ScenarioChain c)
    {
        var wh = WarehouseCode(c);
        return
        [
            new ChargeSpec("outbound", "OUTBOUND", OutboundCode(c), 1m, "parcel", 3m),
            new ChargeSpec("first_mile", "HEADWAY", HeadwayNo(c), 2.5m, "kg", 12m),
            new ChargeSpec("storage", "INVENTORY", $"STORAGE-{wh}-{c.ChainKey}", 1.2m, "cbm*day", 2.5m),
        ];
    }

    /// <summary>库存状态多样化矩阵：覆盖完税/保税/待检/不良/退货/低库存/锁定。
    /// 只用契约 SKU 与演示仓 WH-DE01 / WH-CN-NINGBO / WH-US-LAX，
    /// 不触碰仓 4（其 duty_paid 在途 800、可售 0 被 CrossBorderStockTests 精确断言）与 PLM 1/2（汇总 700/600）。</summary>
    public sealed record DemoStockState(
        string WarehouseCode, string SkuCode, string StockType,
        decimal Quantity, decimal LockedQuantity, decimal SafetyStock, string Remark);

    public static readonly DemoStockState[] StockStates =
    [
        new("WH-DE01", "TS-RED-M", "duty_paid", 320m, 20m, 50m, "德国海外仓完税可售"),
        new("WH-DE01", "TS-RED-M", "inspect", 40m, 0m, 0m, "到货待质检隔离"),
        new("WH-DE01", "TS-RED-M", "return", 8m, 0m, 0m, "客户退货待分级"),
        new("WH-DE01", "DR-WHT-S", "duty_paid", 15m, 0m, 30m, "低于安全库存告警样列"),
        new("WH-CN-NINGBO", "DR-WHT-S", "bonded", 200m, 0m, 30m, "保税备货可售"),
        new("WH-CN-NINGBO", "DR-WHT-S", "defect", 12m, 0m, 0m, "质检不良待退运"),
        new("WH-US-LAX", "TS-RED-M", "duty_paid", 120m, 60m, 40m, "美西海外仓高锁定率"),
    ];

    /// <summary>OMS 订单状态多样化补充（不生成 WMS 履约链，仅展示渠道订单状态分布）。</summary>
    public static readonly (string ChainKey, string Status, string OrderType)[] ExtraOrderStates =
    [
        ("CB-OMS-PAID-2604", "paid", "normal"),
        ("CB-OMS-RISK-2605", "risk_hold", "normal"),
        ("CB-OMS-PRE-2606", "presale", "presale"),
        ("CB-OMS-CAN-2607", "cancelled", "normal"),
    ];
}

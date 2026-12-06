namespace OctopusWMS.Api.Persistence;

/// <summary>
/// 跨系统主数据引用契约表（对应 .claude/rules/seed-data.md 硬规则 8）。
/// 演示数据引用 PLM 产品时，必须在此集中声明并按业务键（SkuCode）与 PLM 主数据一一对应；
/// 禁止在种子/测试里散落硬编码 PlmProductId + 自造产品名称。
/// 数据来源：OctopusPLM/src/OctopusPLM.Infrastructure/Persistence/PlmDbSeeder.cs
/// </summary>
public static class DemoPlmCatalog
{
    public sealed record PlmProductRef(
        long ProductId,
        string ProductName,
        string SkuCode,
        string HsCode,
        string DeclareNameZh,
        string DeclareNameEn,
        string Material,
        string Usage,
        decimal DeclareValue,
        decimal GrossWeight,
        decimal NetWeight,
        decimal Length,
        decimal Width,
        decimal Height,
        string CertificationJson);

    /// <summary>PLM ProductId 4：纯棉圆领 T 恤（active，SKU TS-RED-M / TS-BLU-L）。</summary>
    public static readonly PlmProductRef Tshirt = new(
        ProductId: 4,
        ProductName: "纯棉圆领 T 恤",
        SkuCode: "TS-RED-M",
        HsCode: "6109100000",
        DeclareNameZh: "针织棉 T 恤",
        DeclareNameEn: "Knitted Cotton T-shirt",
        Material: "100% 棉",
        Usage: "服装穿着",
        DeclareValue: 89m,
        GrossWeight: 0.18m,
        NetWeight: 0.16m,
        Length: 28m,
        Width: 20m,
        Height: 2m,
        CertificationJson: "{\"OEKO-TEX\":true,\"CE\":true}");

    /// <summary>PLM ProductId 5：法式碎花连衣裙（pending_review，SKU DR-WHT-S）。</summary>
    public static readonly PlmProductRef Dress = new(
        ProductId: 5,
        ProductName: "法式碎花连衣裙",
        SkuCode: "DR-WHT-S",
        HsCode: "6104410000",
        DeclareNameZh: "女式机织连衣裙",
        DeclareNameEn: "Women's Woven Dress",
        Material: "雪纺 70%、聚酯纤维 30%",
        Usage: "服装穿着",
        DeclareValue: 299m,
        GrossWeight: 0.35m,
        NetWeight: 0.32m,
        Length: 32m,
        Width: 24m,
        Height: 3m,
        CertificationJson: "{\"OEKO-TEX\":true,\"CE\":true}");

    /// <summary>PLM ProductId 1：iPhone 15 Pro（active，SKU IP15P-256-8 / IP15P-512-8）。含锂电池，需电池申报要素。</summary>
    public static readonly PlmProductRef Iphone = new(
        ProductId: 1,
        ProductName: "iPhone 15 Pro",
        SkuCode: "IP15P-256-8",
        HsCode: "8517130000",
        DeclareNameZh: "智能手机",
        DeclareNameEn: "Smartphone",
        Material: "钛金属、玻璃",
        Usage: "通讯设备",
        DeclareValue: 7999m,
        GrossWeight: 0.42m,
        NetWeight: 0.187m,
        Length: 15m,
        Width: 7.5m,
        Height: 1.2m,
        CertificationJson: "{\"CE\":true,\"FCC\":true,\"UN38.3\":true}");

    /// <summary>PLM ProductId 2：小米 14（approved，SKU MI14-256-12）。含锂电池，需电池申报要素。</summary>
    public static readonly PlmProductRef Mi14 = new(
        ProductId: 2,
        ProductName: "小米 14",
        SkuCode: "MI14-256-12",
        HsCode: "8517130000",
        DeclareNameZh: "智能手机",
        DeclareNameEn: "Smartphone",
        Material: "铝合金、玻璃",
        Usage: "通讯设备",
        DeclareValue: 4299m,
        GrossWeight: 0.45m,
        NetWeight: 0.193m,
        Length: 15.2m,
        Width: 7.1m,
        Height: 1.1m,
        CertificationJson: "{\"CE\":true,\"CCC\":true,\"UN38.3\":true}");

    /// <summary>PLM ProductId 6：川味麻辣条 100g（active，SKU SNK-SPCY-100）。食品类，需保质期与成分申报。</summary>
    public static readonly PlmProductRef Snack = new(
        ProductId: 6,
        ProductName: "川味麻辣条 100g",
        SkuCode: "SNK-SPCY-100",
        HsCode: "2106909090",
        DeclareNameZh: "调味面制品",
        DeclareNameEn: "Seasoned Wheat Product",
        Material: "小麦粉、食用油、辣椒",
        Usage: "食品食用",
        DeclareValue: 5.5m,
        GrossWeight: 0.11m,
        NetWeight: 0.1m,
        Length: 14m,
        Width: 9m,
        Height: 1.5m,
        CertificationJson: "{\"FDA\":true,\"CIQ\":true}");

    /// <summary>PLM ProductId 7：食品级柠檬酸（draft，SKU CIT-25KG）。化工品，25kg 桶装。</summary>
    public static readonly PlmProductRef CitricAcid = new(
        ProductId: 7,
        ProductName: "食品级柠檬酸",
        SkuCode: "CIT-25KG",
        HsCode: "2918140000",
        DeclareNameZh: "柠檬酸",
        DeclareNameEn: "Citric Acid",
        Material: "柠檬酸 99.5%",
        Usage: "食品添加剂",
        DeclareValue: 320m,
        GrossWeight: 25.6m,
        NetWeight: 25m,
        Length: 40m,
        Width: 30m,
        Height: 35m,
        CertificationJson: "{\"GB1886.235\":true,\"CIQ\":true}");

    /// <summary>
    /// 契约商品全集。注意 PLM 3（MacBook Pro 14）刻意**不在**契约中：
    /// 跨境出库申报校验需要"未建档商品"做拦截样例（见 CrossBorderOutboundTests），
    /// 建档会破坏该拦截测试的前提。
    /// </summary>
    public static readonly PlmProductRef[] All = [Tshirt, Dress, Iphone, Mi14, Snack, CitricAcid];

    /// <summary>按 PLM ProductId 取契约；未声明的 ID 不允许用于演示数据。</summary>
    public static PlmProductRef Require(long plmProductId) =>
        All.FirstOrDefault(x => x.ProductId == plmProductId)
        ?? throw new InvalidOperationException($"PLM {plmProductId} 未在跨系统主数据契约中声明，禁止在演示数据中使用。");

    /// <summary>按 SkuCode（跨系统业务键）取契约，供端到端场景契约 DemoScenarioCatalog 引用。</summary>
    public static PlmProductRef RequireSku(string skuCode) =>
        All.FirstOrDefault(x => x.SkuCode == skuCode)
        ?? throw new InvalidOperationException($"SKU {skuCode} 未在跨系统主数据契约中声明，禁止在演示数据中使用。");
}

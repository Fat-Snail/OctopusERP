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

    public static readonly PlmProductRef[] All = [Tshirt, Dress];

    /// <summary>按 PLM ProductId 取契约；未声明的 ID 不允许用于演示数据。</summary>
    public static PlmProductRef Require(long plmProductId) =>
        All.FirstOrDefault(x => x.ProductId == plmProductId)
        ?? throw new InvalidOperationException($"PLM {plmProductId} 未在跨系统主数据契约中声明，禁止在演示数据中使用。");

    /// <summary>按 SkuCode（跨系统业务键）取契约，供端到端场景契约 DemoScenarioCatalog 引用。</summary>
    public static PlmProductRef RequireSku(string skuCode) =>
        All.FirstOrDefault(x => x.SkuCode == skuCode)
        ?? throw new InvalidOperationException($"SKU {skuCode} 未在跨系统主数据契约中声明，禁止在演示数据中使用。");
}

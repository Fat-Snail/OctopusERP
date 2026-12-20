namespace OctopusCommon.Linking;

/// <summary>
/// 跨系统关联链接的统一契约。所有聚合端点都返回 links 数组，
/// 前端用同一个 RelatedLinks 组件渲染，不再各页面各写跳转逻辑。
/// </summary>
public sealed record RelatedLink(
    string System,
    string Type,
    string? Id,
    string Label,
    string? Url);

/// <summary>各系统前端地址的集中声明（与 docs/architecture/CROSS_SYSTEM_LINKING.md 端口表一致）。</summary>
public static class SystemUrls
{
    public const string Plm = "http://localhost:5175";
    public const string Oms = "http://localhost:5183";
    public const string Wms = "http://localhost:5177";
    public const string Fin = "http://localhost:5181";
    public const string Crm = "http://localhost:5176";
    public const string Mes = "http://localhost:5178";

    public static string Product(long id) => $"{Plm}/product/detail?id={id}";
    public static string Order(long id) => $"{Oms}/orders?id={id}";
    public static string Outbound(long id) => $"{Wms}/outbound?id={id}";
    public static string Voucher(long id) => $"{Fin}/voucher?id={id}";
}

using System.Globalization;
using System.Text.Json;
using OctopusCommon.Security;

namespace OctopusWMS.Api.Services;

/// <summary>BOM 组件行（齐套计算用）。</summary>
public sealed record BomComponent(string MaterialCode, string MaterialName, decimal Quantity, decimal LossRate);

/// <summary>BOM 查询结果；Found=false 表示该 SKU 没有可用 BOM（不是错误）。</summary>
public sealed record BomLookupResult(bool Found, string? BomCode, IReadOnlyList<BomComponent> Lines);

/// <summary>BOM 数据源抽象：齐套计算时按成品 SKU 取 BOM 组件；测试注入 fake。</summary>
public interface IBomSource
{
    Task<BomLookupResult> LookupAsync(string skuCode, CancellationToken ct = default);
}

/// <summary>
/// 兜底 BOM 来源：调用 MES 内部接口 GET /api/internal/kitting-bom，覆盖独立站导入等
/// 不在硬编码演示档案里的商品。3 秒超时，任何失败都降级为 Found=false（交由上层显示「未定义 BOM」）。
/// </summary>
public class MesBomSource(
    IHttpClientFactory factory, IConfiguration config, IHostEnvironment env,
    ILogger<MesBomSource> logger) : IBomSource
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<BomLookupResult> LookupAsync(string skuCode, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:MesBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return NotFound();
        var secret = InternalApiSecret.Resolve(config, env);
        if (secret is null) return NotFound();

        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/kitting-bom?skuCode={Uri.EscapeDataString(skuCode)}";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("X-Internal-Secret", secret);
            using var resp = await factory.CreateClient().SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("[kitting-bom] MES HTTP {Status} sku={Sku}", (int)resp.StatusCode, skuCode);
                return NotFound();
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var c) || c.ValueKind != JsonValueKind.Number || c.GetInt32() != 200
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return NotFound();
            if (!data.TryGetProperty("found", out var f) || f.ValueKind != JsonValueKind.True)
                return NotFound();

            var lines = new List<BomComponent>();
            if (data.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var l in arr.EnumerateArray())
                {
                    var code = Str(l, "materialCode");
                    if (string.IsNullOrWhiteSpace(code)) continue;
                    lines.Add(new BomComponent(code, Str(l, "materialName"), Dec(l, "quantity"), Dec(l, "lossRate")));
                }
            }
            if (lines.Count == 0) return NotFound();
            var bomCode = data.TryGetProperty("bomCode", out var bc) && bc.ValueKind == JsonValueKind.String ? bc.GetString() : null;
            return new BomLookupResult(true, bomCode, lines);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[kitting-bom] MES 取 BOM 失败 sku={Sku}", skuCode);
            return NotFound();
        }
    }

    private static BomLookupResult NotFound() => new(false, null, []);

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static decimal Dec(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)
            ? d
            : e.TryGetProperty(name, out var v2) && v2.ValueKind == JsonValueKind.String
              && decimal.TryParse(v2.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d2)
                ? d2
                : 0m;
}

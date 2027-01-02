using System.Globalization;
using System.Text.Json;
using OctopusCommon.Security;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

// ── YE-28 履约聚合 DTO（OMS 自有类型，避免直接依赖 WMS/MES 程序集）────────────

/// <summary>物料缺料条目。</summary>
public sealed record ShortageBrief(
    string MaterialCode, string MaterialName, string Unit,
    decimal Required, decimal Available, decimal Shortage);

/// <summary>齐套摘要；Ok=false 表示上游不可达（降级），此时其余字段为空。</summary>
public sealed record KittingBrief(
    bool Ok, decimal Rate, bool Complete, int TotalLines, int SatisfiedLines,
    IReadOnlyList<ShortageBrief> Shortages, string? Error);

/// <summary>排产摘要；Ok=false 表示上游不可达（降级）。</summary>
public sealed record ScheduleBrief(
    bool Ok, bool HasSchedule, DateTime? EarliestStart, DateTime? LatestEnd,
    string? TimelineStatus, int WorkOrderCount, string? Error);

/// <summary>跨系统取数客户端：WMS 齐套 + MES 排产。实现用 HTTP + 内部密钥，测试注入 fake。</summary>
public interface IFulfillmentUpstreamClient
{
    Task<KittingBrief> GetKittingAsync(string skuCode, decimal quantity, CancellationToken ct = default);
    Task<ScheduleBrief> GetScheduleAsync(string skuCode, CancellationToken ct = default);
}

/// <summary>
/// YE-28 履约聚合：按订单行的已鉴权 SKU，跨系统只读取 WMS 齐套 + MES 排产，
/// 单行/单系统失败即降级（Ok=false），不影响订单页其余数据。
/// </summary>
public class HttpFulfillmentUpstreamClient(
    IHttpClientFactory factory, IConfiguration config, IHostEnvironment env,
    ILogger<HttpFulfillmentUpstreamClient> logger) : IFulfillmentUpstreamClient
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
    private string? Secret => InternalApiSecret.Resolve(config, env);

    public async Task<KittingBrief> GetKittingAsync(string skuCode, decimal quantity, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return DegradedKitting("未配置 WMS 地址");
        if (Secret is null) return DegradedKitting("内部接口未配置密钥");

        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/kitting"
                      + $"?skuCode={Uri.EscapeDataString(skuCode)}"
                      + $"&quantity={quantity.ToString(CultureInfo.InvariantCulture)}";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("X-Internal-Secret", Secret);
            using var resp = await factory.CreateClient().SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return DegradedKitting($"WMS HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var c) || c.GetInt32() != 200
                || !root.TryGetProperty("data", out var data))
                return DegradedKitting("WMS 返回异常");

            var shortages = new List<ShortageBrief>();
            if (data.TryGetProperty("shortages", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var s in arr.EnumerateArray())
                    shortages.Add(new ShortageBrief(
                        GetStr(s, "materialCode"), GetStr(s, "materialName"), GetStr(s, "unit"),
                        GetDec(s, "required"), GetDec(s, "available"), GetDec(s, "shortage")));

            return new KittingBrief(true,
                GetDec(data, "rate"), GetBool(data, "complete"),
                GetInt(data, "totalLines"), GetInt(data, "satisfiedLines"), shortages, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[fulfillment-kitting] WMS 取数失败 sku={Sku}", skuCode);
            return DegradedKitting(ex.Message);
        }
    }

    public async Task<ScheduleBrief> GetScheduleAsync(string skuCode, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:MesBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return DegradedSchedule("未配置 MES 地址");
        if (Secret is null) return DegradedSchedule("内部接口未配置密钥");

        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/production-schedule"
                      + $"?skuCode={Uri.EscapeDataString(skuCode)}";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("X-Internal-Secret", Secret);
            using var resp = await factory.CreateClient().SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return DegradedSchedule($"MES HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var c) || c.GetInt32() != 200
                || !root.TryGetProperty("data", out var data))
                return DegradedSchedule("MES 返回异常");

            return new ScheduleBrief(true, GetBool(data, "hasSchedule"),
                GetDate(data, "earliestStart"), GetDate(data, "latestEnd"),
                GetStrOrNull(data, "timelineStatus"), GetInt(data, "workOrderCount"), null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[fulfillment-schedule] MES 取数失败 sku={Sku}", skuCode);
            return DegradedSchedule(ex.Message);
        }
    }

    private static KittingBrief DegradedKitting(string err) =>
        new(false, 0m, false, 0, 0, [], err);
    private static ScheduleBrief DegradedSchedule(string err) =>
        new(false, false, null, null, null, 0, err);

    private static string GetStr(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string? GetStrOrNull(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static decimal GetDec(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetDecimal(out var d) ? d : 0m;
    private static int GetInt(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;
    private static bool GetBool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) && v.GetBoolean();
    private static DateTime? GetDate(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;
}

/// <summary>把订单行 + 跨系统齐套/排产聚合成工作台可用的订单履约详情。</summary>
public class FulfillmentEnrichmentService(IFulfillmentUpstreamClient upstream)
{
    public sealed record LineView(
        string SkuCode, string ProductName, decimal Quantity,
        KittingBrief Kitting, ScheduleBrief Schedule);

    public sealed record OverallView(
        bool AllComplete, bool AnyShortage, int DegradedCount,
        DateTime? EarliestStart, DateTime? LatestEnd, int NoBomCount);

    public sealed record DetailResult(IReadOnlyList<LineView> Lines, OverallView Overall);

    public async Task<DetailResult> BuildAsync(OmsOrder order, CancellationToken ct = default)
    {
        var items = order.Items.Where(x => !x.IsGift).ToList();
        var views = new List<LineView>();

        // 订单行不多（演示 1-2 行），逐行聚合；每行内齐套/排产并行，缩短等待。
        foreach (var item in items)
        {
            var kittingTask = upstream.GetKittingAsync(item.ChannelSkuCode, item.Quantity, ct);
            var scheduleTask = upstream.GetScheduleAsync(item.ChannelSkuCode, ct);
            await Task.WhenAll(kittingTask, scheduleTask);
            views.Add(new LineView(item.ChannelSkuCode, item.ProductName, item.Quantity,
                await kittingTask, await scheduleTask));
        }

        var kitOk = views.Where(v => v.Kitting.Ok).ToList();
        var schedOk = views.Where(v => v.Schedule.Ok).ToList();
        var degraded = views.Count(v => !v.Kitting.Ok || !v.Schedule.Ok);

        var starts = schedOk.Where(v => v.Schedule.EarliestStart.HasValue)
            .Select(v => v.Schedule.EarliestStart!.Value).ToList();
        var ends = schedOk.Where(v => v.Schedule.LatestEnd.HasValue)
            .Select(v => v.Schedule.LatestEnd!.Value).ToList();

        var overall = new OverallView(
            // 无 BOM（totalLines=0）不算齐套：没有明细可校验时不能给「全部齐套」
            AllComplete: kitOk.Count > 0 && kitOk.All(v => v.Kitting.Complete && v.Kitting.TotalLines > 0),
            AnyShortage: kitOk.Any(v => v.Kitting.Shortages.Count > 0),
            DegradedCount: degraded,
            EarliestStart: starts.Count == 0 ? null : starts.Min(),
            LatestEnd: ends.Count == 0 ? null : ends.Max(),
            NoBomCount: kitOk.Count(v => v.Kitting.TotalLines == 0));

        return new DetailResult(views, overall);
    }
}

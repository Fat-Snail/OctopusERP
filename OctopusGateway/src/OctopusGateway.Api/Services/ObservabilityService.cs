using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;

namespace OctopusGateway.Api.Services;

/// <summary>单个下游的健康探测结果。</summary>
public record DownstreamHealth(
    string System,
    string Address,
    string Status,
    int? HttpStatus,
    long LatencyMs,
    string? Error);

/// <summary>全量健康聚合结果。overall = healthy / degraded / unhealthy。</summary>
public record HealthFullResult(
    string Overall,
    DateTimeOffset CheckedAt,
    int Total,
    int Healthy,
    int Unhealthy,
    IReadOnlyList<DownstreamHealth> Services);

/// <summary>
/// v1.5.5 可观测性：从网关视角聚合所有下游服务的健康状态。
/// 下游地址来自 ReverseProxy:Clusters，不额外维护清单——加一条路由即自动纳入探测。
/// 单个下游超时/异常只降级为 unhealthy，不影响其它探测，也不让端点本身失败。
/// </summary>
public class ObservabilityService(
    IConfiguration config,
    IHttpClientFactory httpClientFactory)
{
    private static readonly DateTimeOffset ProcessStartedAt = DateTimeOffset.UtcNow;

    public async Task<HealthFullResult> GetFullHealthAsync(CancellationToken ct)
    {
        var timeoutMs = config.GetValue("HealthCheck:TimeoutMs", 2000);
        var probePath = config["HealthCheck:ProbePath"] ?? "/health";

        var clusters = config.GetSection("ReverseProxy:Clusters").GetChildren().ToList();
        var client = httpClientFactory.CreateClient("gateway-health");

        // 并发探测，任一超时不影响其它；self 集群（指向网关自身）纳入，验证回环链路。
        var tasks = clusters.Select(c => ProbeAsync(c.Key, c["Destinations:d1:Address"], probePath, client, timeoutMs, ct));
        var results = (await Task.WhenAll(tasks)).ToList();

        var healthy = results.Count(r => r.Status == "healthy");
        var unhealthy = results.Count - healthy;
        var overall = unhealthy == 0 ? "healthy" : healthy == 0 ? "unhealthy" : "degraded";

        return new HealthFullResult(overall, DateTimeOffset.UtcNow, results.Count, healthy, unhealthy, results);
    }

    private async Task<DownstreamHealth> ProbeAsync(
        string system,
        string? address,
        string probePath,
        HttpClient client,
        int timeoutMs,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(address))
            return new DownstreamHealth(system, "", "unhealthy", null, 0, "no destination configured");

        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            var url = new Uri(new Uri(address), probePath.TrimStart('/')).ToString();
            using var response = await client.GetAsync(url, cts.Token);
            sw.Stop();
            return response.IsSuccessStatusCode
                ? new DownstreamHealth(system, address, "healthy", (int)response.StatusCode, sw.ElapsedMilliseconds, null)
                : new DownstreamHealth(system, address, "unhealthy", (int)response.StatusCode, sw.ElapsedMilliseconds,
                    $"HTTP {(int)response.StatusCode}");
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new DownstreamHealth(system, address, "unhealthy", null, sw.ElapsedMilliseconds,
                $"timeout after {timeoutMs}ms");
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DownstreamHealth(system, address, "unhealthy", null, sw.ElapsedMilliseconds, ex.Message);
        }
    }

    /// <summary>单个下游的跨系统链路状态快照（不含密钥，也不回传错误详情文本）。</summary>
    public sealed record CrossSystemProbe(
        string System,
        string Status,
        int? HttpStatus,
        long LatencyMs,
        IReadOnlyList<CrossSystemLinkSnapshot> Links,
        string? Error);

    public sealed record CrossSystemLinkSnapshot(
        string Source,
        string Target,
        bool Configured,
        bool HasError,
        DateTimeOffset? LastCheckedAt);

    public sealed record CrossSystemAggregate(
        DateTimeOffset CheckedAt,
        int Total,
        int Reachable,
        int Unreachable,
        int ConfiguredLinks,
        int MissingLinks,
        IReadOnlyList<CrossSystemProbe> Systems);

    /// <summary>
    /// 网关视角聚合各下游 /health/cross-system：
    /// - 地址来自 ReverseProxy:Clusters（与 /health/full 同源，无第二份清单）；
    /// - 并发探测 + 短超时，单个下游不可达只降级为 unreachable，诊断端点本身永不失败；
    /// - 只输出 configured / hasError / lastCheckedAt，不回传配置键、密钥值或错误详情。
    /// </summary>
    public async Task<CrossSystemAggregate> GetCrossSystemDiagnosticsAsync(CancellationToken ct)
    {
        var timeoutMs = config.GetValue("CrossSystemDiagnostics:TimeoutMs", 800);
        var probePath = config["CrossSystemDiagnostics:ProbePath"] ?? "/health/cross-system";
        var clusters = config.GetSection("ReverseProxy:Clusters").GetChildren().ToList();
        var client = httpClientFactory.CreateClient("gateway-health");

        var tasks = clusters.Select(c => ProbeCrossSystemAsync(
            c.Key, c["Destinations:d1:Address"], probePath, client, timeoutMs, ct));
        var results = (await Task.WhenAll(tasks)).ToList();

        var allLinks = results.SelectMany(x => x.Links).ToList();
        return new CrossSystemAggregate(
            DateTimeOffset.UtcNow,
            results.Count,
            results.Count(x => x.Status == "ok"),
            results.Count(x => x.Status != "ok"),
            allLinks.Count(x => x.Configured),
            allLinks.Count(x => !x.Configured),
            results);
    }

    private async Task<CrossSystemProbe> ProbeCrossSystemAsync(
        string system, string? address, string probePath, HttpClient client, int timeoutMs, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(address))
            return new CrossSystemProbe(system, "unreachable", null, 0, [], "no destination configured");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            var url = new Uri(new Uri(address), probePath.TrimStart('/')).ToString();
            using var response = await client.GetAsync(url, cts.Token);
            sw.Stop();
            if (!response.IsSuccessStatusCode)
                return new CrossSystemProbe(system, "unsupported", (int)response.StatusCode,
                    sw.ElapsedMilliseconds, [], $"HTTP {(int)response.StatusCode}");

            var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cts.Token);
            var links = new List<CrossSystemLinkSnapshot>();
            if (json is not null && json.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    links.Add(new CrossSystemLinkSnapshot(
                        item.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "",
                        item.TryGetProperty("target", out var t) ? t.GetString() ?? "" : "",
                        item.TryGetProperty("configured", out var c) && c.GetBoolean(),
                        item.TryGetProperty("lastError", out var e) && e.ValueKind != JsonValueKind.Null &&
                            !string.IsNullOrWhiteSpace(e.GetString()),
                        item.TryGetProperty("lastCheckedAt", out var d) && d.ValueKind != JsonValueKind.Null &&
                            DateTimeOffset.TryParse(d.GetString(), out var parsed) ? parsed : null));
                }
            }
            return new CrossSystemProbe(system, "ok", (int)response.StatusCode, sw.ElapsedMilliseconds, links, null);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new CrossSystemProbe(system, "unreachable", null, sw.ElapsedMilliseconds, [],
                $"timeout after {timeoutMs}ms");
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new CrossSystemProbe(system, "unreachable", null, sw.ElapsedMilliseconds, [], ex.Message);
        }
    }

    /// <summary>
    /// 运行时诊断快照：只暴露非敏感的运行信息（版本/环境/运行时长/路由与集群拓扑），
    /// 不输出 JWT authority 之外的任何密钥或凭据。
    /// </summary>
    public Dictionary<string, object?> GetDiagnostics()
    {
        var clusters = config.GetSection("ReverseProxy:Clusters").GetChildren()
            .Select(c => new { System = c.Key, Address = c["Destinations:d1:Address"] })
            .ToList();
        var routes = config.GetSection("ReverseProxy:Routes").GetChildren()
            .Select(r => new { Route = r.Key, Match = r["Match:Path"], Cluster = r["ClusterId"] })
            .ToList();

        return new Dictionary<string, object?>
        {
            ["service"] = "octopus-gateway",
            ["version"] = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0",
            ["environment"] = config["ASPNETCORE_ENVIRONMENT"] ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production",
            ["dotnet"] = Environment.Version.ToString(),
            ["processStartedAt"] = ProcessStartedAt,
            ["uptimeSeconds"] = (long)(DateTimeOffset.UtcNow - ProcessStartedAt).TotalSeconds,
            ["rateLimit"] = new
            {
                permitLimit = config.GetValue("RateLimit:PermitLimit", 120),
                windowSeconds = config.GetValue("RateLimit:WindowSeconds", 10),
            },
            // FR-13：可观测性配置快照（只暴露开关与端点，不含密钥）
            ["telemetry"] = new
            {
                serviceName = "octopus-gateway",
                tracesEnabled = true,
                metricsEnabled = true,
                otlpEndpointConfigured = !string.IsNullOrWhiteSpace(
                    config["OTEL_EXPORTER_OTLP_ENDPOINT"] ?? Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")),
            },
            ["routes"] = routes,
            ["clusters"] = clusters,
        };
    }
}

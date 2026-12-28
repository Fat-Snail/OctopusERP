using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OctopusCommon.Security;

namespace OctopusCommon.Services;

/// <summary>UMC 用户展示快照。只有展示字段，不含任何用户敏感信息。</summary>
public sealed record UmcUserSnapshot(
    long UserId,
    string UserName,
    string NickName,
    long? DeptId,
    string? DeptName,
    int Status,
    string UserType,
    string? CompanyName = null);

/// <summary>UMC 生效权限策略快照（行级范围 + 字段级权限）。</summary>
public sealed record UmcEffectivePolicy(
    long UserId,
    int Scope,
    bool All,
    bool OnlySelf,
    List<long> DeptIds,
    bool CanViewSensitive,
    string FieldsMode);

public sealed record UmcScopedUsers(
    long UserId, bool All, List<long> UserIds, int Scope = 0, List<long>? DeptIds = null);

/// <summary>
/// 各子系统共用的 UMC 用户查询客户端（ADR-010：UMC 是唯一用户主数据源）。
///
/// 设计约束与 PlmProductService 保持一致：
/// - IHttpClientFactory + 3s 超时，不阻塞业务列表页；
/// - 地址未配置 / 密钥未配置 / 超时 / 非 200 → 返回空列表并登记 CrossSystemStatus，
///   调用方据此显示「未知用户」，绝不把原始数字 ID 当成人名展示；
/// - 批量入口 GetBatchAsync 一次最多 200 个 ID，避免 N+1。
/// </summary>
public sealed class UmcUserService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly string[] BaseUrlKeys =
    [
        "Webhooks:UmcBaseUrl",
        "services:umc-api:http:0",
        "services:umc-api:https:0",
        "Umc:BaseUrl",
    ];

    private readonly IHttpClientFactory _factory;
    private readonly IConfiguration _config;
    private readonly ILogger<UmcUserService> _logger;
    private readonly string _source;

    public UmcUserService(
        IHttpClientFactory factory,
        IConfiguration config,
        ILogger<UmcUserService> logger,
        string? source = null)
    {
        _factory = factory;
        _config = config;
        _logger = logger;
        _source = source ?? config["Octopus:SystemName"] ?? "APP";

        var configuredKey = BaseUrlKeys.FirstOrDefault(k => !string.IsNullOrWhiteSpace(config[k]))
                            ?? BaseUrlKeys[0];
        CrossSystemStatus.Register(config, logger, _source, "UMC", configuredKey, warnWhenMissing: false);
    }

    private string BaseUrl =>
        (BaseUrlKeys.Select(k => _config[k]).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
         ?? "http://localhost:5001").TrimEnd('/');

    public async Task<UmcUserSnapshot?> GetAsync(long userId)
    {
        if (userId <= 0) return null;
        var rows = await GetBatchAsync([userId]);
        return rows.FirstOrDefault(x => x.UserId == userId);
    }

    public async Task<IReadOnlyList<UmcUserSnapshot>> GetBatchAsync(IEnumerable<long> userIds)
    {
        var ids = userIds.Where(x => x > 0).Distinct().Take(200).ToList();
        if (ids.Count == 0) return [];

        var secret = _config[InternalApiSecret.ConfigKey];
        if (string.IsNullOrWhiteSpace(secret))
        {
            // fail-closed：没有可信密钥就不带任何默认值去调内部读接口
            var error = $"未配置 {InternalApiSecret.ConfigKey}";
            CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
            _logger.LogWarning("[CrossSystem] {Source} → UMC 跳过：{Error}", _source, error);
            return [];
        }

        try
        {
            var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            var body = JsonSerializer.Serialize(new { userIds = ids });
            using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/internal/users/batch")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Internal-Secret", secret);

            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                var error = $"HTTP {(int)resp.StatusCode}";
                CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
                _logger.LogWarning("[CrossSystem] UMC 用户批量返回 {Error}", error);
                return [];
            }

            var json = await resp.Content.ReadAsStringAsync();
            var wrapper = JsonSerializer.Deserialize<Wrapper<List<UmcUserSnapshot>>>(json, JsonOpts);
            if (wrapper is null || wrapper.Code != 200)
            {
                var error = wrapper?.Msg ?? "响应格式无效";
                CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
                _logger.LogWarning("[CrossSystem] UMC 用户批量失败：{Error}", error);
                return [];
            }

            CrossSystemStatus.Record(_source, "UMC", null, DateTimeOffset.UtcNow);
            return wrapper.Data ?? [];
        }
        catch (Exception ex)
        {
            CrossSystemStatus.Record(_source, "UMC", ex.Message, DateTimeOffset.UtcNow);
            _logger.LogWarning(ex, "[CrossSystem] UMC 用户批量不可达，显示未知用户");
            return [];
        }
    }

    /// <summary>
    /// 查询指定 UMC 用户的生效权限策略（数据范围 + 字段权限）。
    /// 失败一律返回 null 让调用方降级到「只读诊断」，绝不阻塞业务列表。
    /// </summary>
    public async Task<UmcEffectivePolicy?> GetEffectivePolicyAsync(long userId, CancellationToken ct = default)
    {
        if (userId <= 0) return null;

        var secret = _config[InternalApiSecret.ConfigKey];
        if (string.IsNullOrWhiteSpace(secret))
        {
            var error = $"未配置 {InternalApiSecret.ConfigKey}";
            CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
            _logger.LogWarning("[CrossSystem] {Source} → UMC 策略跳过：{Error}", _source, error);
            return null;
        }

        try
        {
            var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            var body = JsonSerializer.Serialize(new { userId });
            using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/internal/users/effective-policy")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Internal-Secret", secret);

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var error = $"HTTP {(int)resp.StatusCode}";
                CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
                _logger.LogWarning("[CrossSystem] UMC 策略返回 {Error}", error);
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            var wrapper = JsonSerializer.Deserialize<Wrapper<UmcEffectivePolicy>>(json, JsonOpts);
            if (wrapper is null || wrapper.Code != 200 || wrapper.Data is null)
            {
                var error = wrapper?.Msg ?? "响应格式无效";
                CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
                _logger.LogWarning("[CrossSystem] UMC 策略失败：{Error}", error);
                return null;
            }

            CrossSystemStatus.Record(_source, "UMC", null, DateTimeOffset.UtcNow);
            return wrapper.Data;
        }
        catch (Exception ex)
        {
            CrossSystemStatus.Record(_source, "UMC", ex.Message, DateTimeOffset.UtcNow);
            _logger.LogWarning(ex, "[CrossSystem] UMC 策略不可达，降级为本地只读诊断");
            return null;
        }
    }

    /// <summary>UMC 数据范围对应的可见用户集合；All=true 表示管理员无限制，失败返回 null。</summary>
    public async Task<UmcScopedUsers?> GetScopedUserIdsAsync(long userId, CancellationToken ct = default)
    {
        if (userId <= 0) return null;
        var secret = _config[InternalApiSecret.ConfigKey];
        if (string.IsNullOrWhiteSpace(secret)) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/internal/users/scoped-user-ids")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { userId }), Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Internal-Secret", secret);
            using var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var wrapper = JsonSerializer.Deserialize<Wrapper<UmcScopedUsers>>(
                await resp.Content.ReadAsStringAsync(ct), JsonOpts);
            return wrapper is { Code: 200, Data: not null } ? wrapper.Data : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[CrossSystem] UMC 数据范围用户集合不可达");
            return null;
        }
    }

    private sealed class Wrapper<T>
    {
        public int Code { get; set; }
        public string? Msg { get; set; }
        public T? Data { get; set; }
    }
}

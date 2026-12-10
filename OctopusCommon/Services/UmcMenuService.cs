using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OctopusCommon.Security;

namespace OctopusCommon.Services;

/// <summary>UMC 下发的菜单节点（扁平化，前端自行按 parentId 构树）。</summary>
public sealed record UmcMenuNode(
    long MenuId,
    long ParentId,
    string SystemCode,
    string MenuName,
    string MenuType,
    string Path,
    string? Component,
    string? Permission,
    string? Icon,
    int OrderNum,
    bool Visible);

/// <summary>
/// 各系统共用的 UMC 菜单查询客户端（MENU_UPGRADE_PLAN P1）。
///
/// 与 UmcUserService 同款约束：
/// - IHttpClientFactory + 3s 超时，不阻塞侧边栏；
/// - 密钥未配置 / 超时 / 非 200 → 返回 null 并登记 CrossSystemStatus，
///   调用方据此回退到本地静态菜单，绝不把用户锁在系统外。
/// </summary>
public sealed class UmcMenuService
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
    private readonly ILogger<UmcMenuService> _logger;
    private readonly string _source;

    public UmcMenuService(
        IHttpClientFactory factory,
        IConfiguration config,
        ILogger<UmcMenuService> logger,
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

    /// <summary>
    /// 拉取指定用户在指定系统可见的菜单。失败返回 null，由调用方降级。
    /// </summary>
    public async Task<List<UmcMenuNode>?> GetMyMenusAsync(
        string systemCode, long userId, CancellationToken ct = default)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(systemCode)) return null;

        var secret = _config[InternalApiSecret.ConfigKey];
        if (string.IsNullOrWhiteSpace(secret))
        {
            var error = $"未配置 {InternalApiSecret.ConfigKey}";
            CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
            _logger.LogWarning("[CrossSystem] UMC 菜单跳过：{Error}", error);
            return null;
        }

        try
        {
            var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            var body = JsonSerializer.Serialize(new { systemCode, userId });
            using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/internal/menus/my-menus")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Internal-Secret", secret);

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var error = $"HTTP {(int)resp.StatusCode}";
                CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
                _logger.LogWarning("[CrossSystem] UMC 菜单返回 {Error}", error);
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            var wrapper = JsonSerializer.Deserialize<Wrapper<List<UmcMenuNode>>>(json, JsonOpts);
            if (wrapper is null || wrapper.Code != 200 || wrapper.Data is null)
            {
                var error = wrapper?.Msg ?? "响应格式无效";
                CrossSystemStatus.Record(_source, "UMC", error, DateTimeOffset.UtcNow);
                _logger.LogWarning("[CrossSystem] UMC 菜单失败：{Error}", error);
                return null;
            }

            CrossSystemStatus.Record(_source, "UMC", null, DateTimeOffset.UtcNow);
            return wrapper.Data;
        }
        catch (Exception ex)
        {
            CrossSystemStatus.Record(_source, "UMC", ex.Message, DateTimeOffset.UtcNow);
            _logger.LogWarning(ex, "[CrossSystem] UMC 菜单不可达，降级为本地菜单");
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

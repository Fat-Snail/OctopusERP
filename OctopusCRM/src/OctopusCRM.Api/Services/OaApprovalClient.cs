using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace OctopusCRM.Api.Services;

/// <summary>
/// CRM 发起 OA 审批的唯一出口。审批 ID 只能来自 OA 的成功响应；
/// 未配置、超时、鉴权失败或业务拒绝都原样返回错误，调用方不得推进本地状态。
/// </summary>
public class OaApprovalClient(
    IHttpClientFactory factory, IConfiguration config, IHttpContextAccessor httpContext,
    ILogger<OaApprovalClient> logger)
{
    public async Task<(long? ApprovalId, string? Error)> SubmitAsync(
        string templateConfigKey, string title, object formData)
    {
        var baseUrl = config["Webhooks:OaBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return (null, "未配置 OA 审批地址");
        if (!long.TryParse(config[templateConfigKey], out var templateId) || templateId <= 0)
            return (null, $"未配置 {templateConfigKey}");

        try
        {
            using var client = factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(5);
            var body = JsonSerializer.Serialize(new { templateId, title, formData });
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/approval/submit")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            // OA 审批以当前用户身份发起；不能以服务账号或匿名替代。
            var authorization = httpContext.HttpContext?.Request.Headers.Authorization.ToString();
            if (authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authorization[7..]);

            using var resp = await client.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("[oa-approval] submit returned HTTP {Status}: {Body}", (int)resp.StatusCode, text);
                return (null, $"OA 审批提交失败（HTTP {(int)resp.StatusCode}）");
            }
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var code) || code.GetInt32() != 200)
                return (null, root.TryGetProperty("msg", out var msg) ? msg.GetString() : "OA 审批提交失败");
            if (!root.TryGetProperty("data", out var data)
                || !data.TryGetProperty("approvalId", out var idEl)
                || !idEl.TryGetInt64(out var approvalId) || approvalId <= 0)
                return (null, "OA 审批响应缺少有效 approvalId");
            return (approvalId, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[oa-approval] submit failed");
            return (null, "OA 审批服务不可用，请稍后重试");
        }
    }
}

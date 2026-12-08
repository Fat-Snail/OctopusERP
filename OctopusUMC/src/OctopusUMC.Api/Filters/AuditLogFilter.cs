using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using OctopusUMC.Api.Attributes;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Filters;

/// <summary>
/// 全局审计采集：覆盖所有写请求（含未标 [Log] 的登录/改密/授权/配置等敏感接口）。
/// 审计落库失败只记警告，绝不影响主链路；GET/HEAD 不采集，避免日志噪声。
/// </summary>
public sealed class AuditLogFilter(
    AuditLogService audit,
    AuditChangeCollector collector,
    ILogger<AuditLogFilter> logger) : IActionFilter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private Stopwatch? _timer;
    private string _body = string.Empty;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        _timer = Stopwatch.StartNew();
        _body = ReadBody(context.HttpContext);
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
        _timer?.Stop();
        var http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) return;

        try
        {
            var statusCode = (context.Result as ObjectResult)?.StatusCode ?? http.Response.StatusCode;
            // UMC 大量接口以 HTTP 200 + ApiResponse.Code=4xx/5xx 表达业务失败，
            // 只看 HTTP 状态码会把失败请求记成成功。
            var businessCode = BusinessCode(context.Result);
            var failed = context.Exception is not null || statusCode >= 400
                         || (businessCode.HasValue && businessCode.Value >= 400);
            var resultCode = businessCode?.ToString() ?? statusCode.ToString();
            var attr = context.ActionDescriptor.EndpointMetadata
                .OfType<LogAttribute>().FirstOrDefault();
            var routes = context.ActionDescriptor.RouteValues;
            var controller = routes.TryGetValue("controller", out var c) ? c?.ToString() : null;
            var action = routes.TryGetValue("action", out var a) ? a?.ToString() : null;

            audit.Append(new AuditLog
            {
                Tenant = http.Request.Headers["X-Tenant-Id"].FirstOrDefault()
                         ?? http.User.FindFirst("tenant")?.Value ?? string.Empty,
                System = "umc",
                UserId = http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                         ?? http.User.FindFirst("sub")?.Value
                         ?? http.User.FindFirst(ClaimTypes.Name)?.Value
                         ?? "anonymous",
                Operation = attr?.Title ?? $"{controller ?? "unknown"}.{action ?? "unknown"}",
                Method = http.Request.Method,
                Path = http.Request.Path,
                Params = AuditSensitivity.MaskQuery(http.Request.QueryString.Value),
                Body = AuditSensitivity.MaskBody(_body),
                Result = resultCode,
                Changes = JsonSerializer.Serialize(collector.Drain(), JsonOptions),
                Status = failed ? 0 : 1,
                Error = ExtractError(context, failed),
                OccurredAt = DateTimeOffset.UtcNow,
                CostMs = _timer?.ElapsedMilliseconds ?? 0,
                TraceId = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier,
                IpAddress = ResolveIp(http),
                UserAgent = Trim(http.Request.Headers.UserAgent.ToString(), 512),
            });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[audit] 审计落库失败（不影响请求）");
        }
    }

    private static string ReadBody(HttpContext http)
    {
        var request = http.Request;
        if (request.Body is null || !request.Body.CanRead) return string.Empty;
        if (request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
            return "<multipart>";

        try
        {
            request.Body.Position = 0;
            using var reader = new StreamReader(request.Body, Encoding.UTF8,
                detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var body = reader.ReadToEndAsync().GetAwaiter().GetResult();
            request.Body.Position = 0;
            return body;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static int? BusinessCode(IActionResult? result)
    {
        if (result is not ObjectResult { Value: not null } objectResult) return null;
        var prop = objectResult.Value.GetType().GetProperty("Code")
                   ?? objectResult.Value.GetType().GetProperty("code");
        return prop?.GetValue(objectResult.Value) is { } raw && int.TryParse(raw.ToString(), out var code)
            ? code
            : null;
    }

    private static string? ExtractError(ActionExecutedContext context, bool failed)
    {
        if (context.Exception is not null) return Trim(context.Exception.Message, 1000);
        if (!failed || context.Result is not ObjectResult { Value: not null } result) return null;

        var type = result.Value.GetType();
        var prop = type.GetProperty("Msg") ?? type.GetProperty("Message");
        return prop?.GetValue(result.Value)?.ToString() is { } msg ? Trim(msg, 1000) : null;
    }

    private static string ResolveIp(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
            return Trim(forwarded.Split(',')[0].Trim(), 64);
        return http.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
    }

    private static string Trim(string value, int max) =>
        value.Length <= max ? value : value[..max];
}

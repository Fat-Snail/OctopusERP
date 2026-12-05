using Microsoft.AspNetCore.Mvc.Filters;
using OctopusWMS.Api.Services;
using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;

namespace OctopusWMS.Api.Filters;

/// <summary>标记需要记录操作日志的动作。</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OperationLogAttribute(string operationName) : Attribute
{
    public string OperationName { get; } = operationName;
}

/// <summary>
/// 全局 Action Filter：对标注了 [OperationLog] 的接口写操作日志。
/// CB-39：ILogger 之外同时落库审计（WmsAuditService 追加写，含脱敏与 TraceId）；
/// 审计失败绝不影响主业务。
/// </summary>
public class OperationLogFilter(ILogger<OperationLogFilter> logger, IServiceProvider services) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var attr = context.ActionDescriptor.EndpointMetadata
            .OfType<OperationLogAttribute>()
            .FirstOrDefault();

        if (attr is null) { await next(); return; }

        var sw = Stopwatch.StartNew();
        var userId = context.HttpContext.User.FindFirstValue("sub") ?? "anonymous";
        var method = context.HttpContext.Request.Method;
        var path = context.HttpContext.Request.Path.ToString();
        string? paramJson = null;
        try { paramJson = JsonSerializer.Serialize(context.ActionArguments); }
        catch { /* 参数不可序列化时忽略 */ }

        var result = await next();
        sw.Stop();

        var statusCode = context.HttpContext.Response.StatusCode;
        var error = result.Exception?.Message;
        if (error is null)
        {
            logger.LogInformation(
                "[OperLog] {Op} user={User} {Method} {Path} → {Status} {Ms}ms",
                attr.OperationName, userId, method, path, statusCode, sw.ElapsedMilliseconds);
        }
        else
        {
            logger.LogWarning(
                "[OperLog] {Op} user={User} {Method} {Path} → EXCEPTION {Ms}ms: {Msg}",
                attr.OperationName, userId, method, path, sw.ElapsedMilliseconds, error);
        }

        try
        {
            using var scope = services.CreateScope();
            var audit = scope.ServiceProvider.GetRequiredService<WmsAuditService>();
            await audit.AppendAsync(attr.OperationName, method, path, paramJson, userId,
                statusCode, sw.ElapsedMilliseconds, error, DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[OperLog] 审计落库失败，已忽略");
        }
    }
}

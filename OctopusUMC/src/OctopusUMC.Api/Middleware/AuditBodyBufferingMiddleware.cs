namespace OctopusUMC.Api.Middleware;

/// <summary>
/// 在模型绑定之前为写请求开启请求体缓冲，使审计 Filter 能读取 body 而不影响控制器绑定。
/// 跳过 multipart（文件上传），避免把大文件读进内存。
/// </summary>
public sealed class AuditBodyBufferingMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var isWrite = !HttpMethods.IsGet(request.Method)
                      && !HttpMethods.IsHead(request.Method)
                      && !HttpMethods.IsOptions(request.Method);
        var hasBody = request.ContentLength > 0
                      || request.Headers.ContainsKey("Transfer-Encoding");
        var isMultipart = request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true;

        if (isWrite && hasBody && !isMultipart)
            request.EnableBuffering();

        await next(context);
    }
}

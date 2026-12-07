using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using OctopusOA.Api.Services;

namespace OctopusOA.Api.Filters;

/// <summary>
/// 声明式 OA 权限门禁：标注的接口需要当前用户具备指定权限码。
///
/// 与前端菜单隐藏是两件事——隐藏只是体验，这里才是安全边界。
/// 判定发生在 action 之前，未通过直接 403，不进业务逻辑。
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class HasOaPermissionAttribute(string permission) : Attribute, IAuthorizationFilter
{
    public string Permission { get; } = permission;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new ObjectResult(new { code = 401, msg = "请先登录", data = (object?)null })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        var svc = context.HttpContext.RequestServices
            .GetService(typeof(OaPermissionService)) as OaPermissionService;

        if (svc is null)
        {
            // 依赖没注册属于配置错误；此处必须失败关闭，不能因为解析不到就放行
            context.Result = new ObjectResult(new { code = 500, msg = "权限服务未注册", data = (object?)null })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
            return;
        }

        // Filter 阶段是同步入口，用 GetAwaiter 避免 async-over-sync 线程池饥饿风险可忽略：
        // 权限解析内部只有一次主键查询且按请求缓存。
        if (!svc.AllowsAsync(Permission, context.HttpContext.RequestAborted)
                .GetAwaiter().GetResult())
        {
            context.Result = new ObjectResult(
                new { code = 403, msg = $"无权执行该操作（缺少权限：{Permission}）", data = (object?)null })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }
    }
}

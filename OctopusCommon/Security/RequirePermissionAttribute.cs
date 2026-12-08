using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace OctopusCommon.Security;

/// <summary>
/// 声明式权限门禁：标注的接口需要当前用户具备指定权限码。
///
/// 与前端菜单隐藏是两件事——隐藏只是体验，这里才是安全边界。
/// 判定发生在 action 之前，未通过直接返回，不进业务逻辑。
///
/// 契约与 OA 的 <c>HasOaPermissionAttribute</c> 保持一致（401 / 403 / 未注册 500），
/// 前端拦截器与各系统测试都按同一形状断言。
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission) : Attribute, IAuthorizationFilter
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
            .GetService(typeof(SystemPermissionService)) as SystemPermissionService;

        if (svc is null)
        {
            // 依赖没注册属于配置错误；此处必须失败关闭，不能因为解析不到就放行
            context.Result = new ObjectResult(new { code = 500, msg = "权限服务未注册", data = (object?)null })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
            return;
        }

        // Filter 入口是同步的；权限解析按请求缓存且默认不查库，无 async-over-sync 风险。
        if (!svc.AllowsAsync(Permission, context.HttpContext.RequestAborted)
                .GetAwaiter().GetResult())
        {
            context.Result = new ObjectResult(new
            {
                code = 403,
                msg = $"无权执行该操作（缺少权限：{Permission}）",
                data = (object?)null
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }
    }
}

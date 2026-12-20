using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

/// <summary>
/// 销售流程看板（YE-30）：聚合「订单 → 物料齐套 → 排产 → 生产 → 出库」五步与异常跳转链接。
/// 权限：管理员（admin / yiyi_admin）看全量；其余登录用户仅看本人数据（按 UMC UserId 传 createdBy 给 OMS 内部接口过滤）。
/// 数据实时取数不落表，前端刷新按钮重新调用即最新状态。
/// </summary>
[ApiController]
[Authorize]
[Route("api/sales-workbench")]
public class SalesWorkbenchController(SalesWorkbenchService svc, CustomerScopeService scope) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        long? createdBy = scope.IsGlobalAdmin ? null : scope.CurrentUserId;
        // 非管理员且取不到当前用户身份：返回空看板，绝不放开成全量
        if (createdBy == 0)
        {
            var empty = new SalesWorkbenchView(DateTime.UtcNow, false, 0, "未识别当前用户",
                [], new SalesWorkbenchSummary(0, 0, 0, 0, 0, 0m), SalesWorkbenchPayments.Down("未识别当前用户"));
            return Ok(new { code = 200, msg = "ok", data = empty });
        }

        var data = await svc.BuildAsync(createdBy, ct);
        return Ok(new { code = 200, msg = "ok", data });
    }
}

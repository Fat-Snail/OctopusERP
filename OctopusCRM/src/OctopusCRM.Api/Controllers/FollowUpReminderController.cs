using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

/// <summary>
/// 周期性客户跟进提醒。如"每月23日前主动询问缺货"（李四名下李百诚两款童趣SKU）。
/// 数据范围：默认仅本人（AssignedTo=当前用户），admin/租户管理员可看全量或指定负责人；
/// 标记完成后记录 LastDoneMonth，下月自动生成新待办。
/// </summary>
[ApiController]
[Route("api/follow-up-reminder")]
[Authorize]
public class FollowUpReminderController(FollowUpReminderService svc) : ControllerBase
{
    /// <summary>
    /// 待办列表：可按负责人/状态筛选；业务员强制只看本人，admin 可按 assignedTo 指定。
    /// 返回带到期状态（done/overdue/due_today/upcoming/paused）的视图。
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetList([FromQuery] long? assignedTo, [FromQuery] string? status,
        [FromQuery] string? rules = null)
    {
        var rows = await svc.GetListAsync(assignedTo, status, rules);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    /// <summary>本月待办（销售工作台）：仅 active 且本月未完成，逾期优先。</summary>
    [HttpGet("due")]
    public async Task<IActionResult> GetDue()
    {
        var rows = await svc.GetDueAsync();
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    /// <summary>新建提醒：业务员负责人强制为本人。</summary>
    [HttpPost]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Create([FromBody] FollowUpReminderService.UpsertReminder req)
    {
        var data = await svc.CreateAsync(req);
        if (data == null) return Ok(new { code = 400, msg = "参数无效或客户不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data });
    }

    /// <summary>编辑提醒：越权返回 404。</summary>
    [HttpPut("{id:long}")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Update(long id, [FromBody] FollowUpReminderService.UpsertReminder req)
    {
        var data = await svc.UpdateAsync(id, req);
        if (data == null) return Ok(new { code = 404, msg = "提醒不存在或无权访问", data = (object?)null });
        return Ok(new { code = 200, msg = "已更新", data });
    }

    /// <summary>删除提醒：越权返回 404。</summary>
    [HttpDelete("{id:long}")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var ok = await svc.DeleteAsync(id);
        if (!ok) return Ok(new { code = 404, msg = "提醒不存在或无权访问", data = (object?)null });
        return Ok(new { code = 200, msg = "已删除", data = (object?)null });
    }

    /// <summary>标记本月已完成：写入 LastDoneMonth（yyyy-MM），下次到期日再提醒。</summary>
    [HttpPut("{id:long}/done")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> MarkDone(long id, [FromBody] MarkDoneRequest req)
    {
        var data = await svc.MarkDoneAsync(id, req.Month);
        if (data == null) return Ok(new { code = 404, msg = "提醒不存在或无权访问", data = (object?)null });
        return Ok(new { code = 200, msg = "已标记完成", data });
    }

    public sealed record MarkDoneRequest(string? Month);
}

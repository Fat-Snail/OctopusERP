using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

/// <summary>
/// 周期性客户跟进提醒。如"每月23日前主动询问缺货"（李四名下李百诚两款童趣SKU）。
/// 列表默认只返回当前负责人的 active 提醒；标记完成后记录 LastDoneMonth，下月自动生成新待办。
/// </summary>
[ApiController]
[Route("api/follow-up-reminder")]
[Authorize]
public class FollowUpReminderController(CrmDbContext db) : ControllerBase
{
    private long GetCurrentUserId() =>
        long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    /// <summary>待办列表：可按负责人/状态筛选；默认只看当前用户。</summary>
    [HttpGet]
    public async Task<IActionResult> GetList([FromQuery] long? assignedTo, [FromQuery] string? status)
    {
        var me = GetCurrentUserId();
        var q = db.FollowUpReminders.AsNoTracking().AsQueryable();
        // 指定负责人时按指定值，否则按当前用户（0 表示未取到身份，返回全部避免空列表）
        var owner = assignedTo ?? (me != 0 ? me : (long?)null);
        if (owner.HasValue) q = q.Where(r => r.AssignedTo == owner.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(r => r.Status == status);

        var rows = await q.OrderBy(r => r.DayOfMonth).ThenBy(r => r.ReminderCode).ToListAsync();
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    /// <summary>标记本月已完成：写入 LastDoneMonth（yyyy-MM），下次到期日再提醒。</summary>
    [HttpPut("{id:long}/done")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> MarkDone(long id, [FromBody] MarkDoneRequest req)
    {
        var r = await db.FollowUpReminders.FindAsync(id);
        if (r == null) return Ok(new { code = 404, msg = "提醒不存在", data = (object?)null });
        r.LastDoneMonth = string.IsNullOrWhiteSpace(req.Month)
            ? DateTime.UtcNow.ToString("yyyy-MM")
            : req.Month!.Trim();
        r.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "已标记完成", data = r });
    }

    public sealed record MarkDoneRequest(string? Month);
}

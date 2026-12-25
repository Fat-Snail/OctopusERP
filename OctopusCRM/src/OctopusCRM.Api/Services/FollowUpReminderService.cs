using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>
/// 周期性客户跟进提醒的业务服务。
///
/// 职责：
/// - 服务端数据范围：默认仅本人（AssignedTo = 当前用户），admin/租户管理员可看全量或指定负责人；
///   不接受前端随意传 assignedTo 越权查看他人提醒（与 OMS/FIN 的数据范围口径一致）。
/// - 到期计算：本月触发日、是否逾期、今日到期、本月是否已完成（基于 DayOfMonth + LastDoneMonth）。
/// - CRUD 与「本月待办」查询，供 CRM 提醒页与销售工作台取数。
/// </summary>
public class FollowUpReminderService(CrmDbContext db, IHttpContextAccessor http)
{
    /// <summary>提醒 + 到期状态视图。</summary>
    public sealed record ReminderView(
        CrmFollowUpReminder Reminder,
        int DueDay,          // 本月实际触发日（DayOfMonth 超出当月天数时取月末）
        string DueState,     // done / overdue / due_today / upcoming / paused
        bool IsDoneThisMonth,
        bool IsOverdue,
        bool IsDueToday);

    public sealed record UpsertReminder(
        long? CustomerId,
        string? SkuCode,
        int DayOfMonth,
        string Action,
        long? AssignedTo,
        string? Status,
        string? Remark);

    private long CurrentUserId =>
        long.TryParse(http.HttpContext?.User?.FindFirst("sub")?.Value, out var id) ? id : 0;

    private string CurrentUserName =>
        http.HttpContext?.User?.FindFirst("name")?.Value ?? $"user{CurrentUserId}";

    /// <summary>
    /// 数据范围负责人：admin / yiyi_admin → null（全量，可指定负责人）；
    /// 其余（含李四 yiyi_sales / common / editor）→ 当前用户（仅本人）。
    /// 这样业务员既看不到他人提醒，也无法靠 assignedTo 传参绕过。
    /// </summary>
    public long? ResolveScopeOwner(long? requestedOwner)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true) return CurrentUserId;

        var roles = principal.FindAll("role").Select(c => c.Value)
            .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var isAdmin = roles.Contains("admin") || roles.Contains(DemoCompanyProfile.YiYouAdminRoleKey);
        if (isAdmin) return requestedOwner; // null=全部；有值=指定负责人
        return CurrentUserId; // 业务员强制仅本人，忽略前端传参
    }

    private static bool IsDoneThisMonth(CrmFollowUpReminder r, string month) => r.LastDoneMonth == month;

    private static int ResolveDueDay(int dayOfMonth, DateTime today) =>
        Math.Min(Math.Max(dayOfMonth, 1), DateTime.DaysInMonth(today.Year, today.Month));

    private static ReminderView ToView(CrmFollowUpReminder r, DateTime today, string month)
    {
        var dueDay = ResolveDueDay(r.DayOfMonth, today);
        var done = IsDoneThisMonth(r, month);
        var paused = !string.Equals(r.Status, "active", StringComparison.OrdinalIgnoreCase);

        string state;
        if (paused) state = "paused";
        else if (done) state = "done";
        else if (today.Day > dueDay) state = "overdue";
        else if (today.Day == dueDay) state = "due_today";
        else state = "upcoming";

        return new ReminderView(r, dueDay, state, done, state == "overdue", state == "due_today");
    }

    /// <summary>列表：按数据范围过滤，可按状态筛选。返回带到期状态的视图。</summary>
    public async Task<List<ReminderView>> GetListAsync(long? assignedTo, string? status, string? rules = null)
    {
        var today = DateTime.Today;
        var month = today.ToString("yyyy-MM");
        var owner = ResolveScopeOwner(assignedTo);
        var q = db.FollowUpReminders.AsNoTracking().AsQueryable();
        if (owner.HasValue) q = q.Where(r => r.AssignedTo == owner.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(r => r.Status == status);
        var extra = DynamicFilterBuilder.Build<CrmFollowUpReminder>(
            DynamicFilterBuilder.Parse(rules), CrmFilterSpecs.FollowUpReminders());
        if (extra is not null) q = q.Where(extra);
        var rows = await q.OrderBy(r => r.DayOfMonth).ThenBy(r => r.ReminderCode).ToListAsync();
        return rows.Select(r => ToView(r, today, month)).ToList();
    }

    /// <summary>
    /// 本月待办（销售工作台）：仅 active 且本月未完成，含逾期与今日到期，按到期日排序。
    /// 逾期在前、今日次之、未到期在后。
    /// </summary>
    public async Task<List<ReminderView>> GetDueAsync()
    {
        var today = DateTime.Today;
        var month = today.ToString("yyyy-MM");
        var owner = ResolveScopeOwner(null); // 工作台只看本人（admin 也看全量待办）
        var q = db.FollowUpReminders.AsNoTracking()
            .Where(r => r.Status == "active" && r.LastDoneMonth != month);
        if (owner.HasValue) q = q.Where(r => r.AssignedTo == owner.Value);
        var rows = await q.ToListAsync();
        return rows.Select(r => ToView(r, today, month))
            .Where(v => v.DueState is "overdue" or "due_today" or "upcoming")
            .OrderBy(v => v.DueState == "overdue" ? 0 : v.DueState == "due_today" ? 1 : 2)
            .ThenBy(v => v.DueDay)
            .ToList();
    }

    /// <summary>按 ID 查（带范围校验）：越权或不存在返回 null。</summary>
    public async Task<CrmFollowUpReminder?> GetInScopeAsync(long id)
    {
        var owner = ResolveScopeOwner(null);
        var q = db.FollowUpReminders.AsQueryable().Where(r => r.ReminderId == id);
        if (owner.HasValue) q = q.Where(r => r.AssignedTo == owner.Value);
        return await q.FirstOrDefaultAsync();
    }

    /// <summary>新建提醒：负责人默认当前用户（非 admin 不可指定他人）。</summary>
    public async Task<CrmFollowUpReminder?> CreateAsync(UpsertReminder input)
    {
        var day = Math.Clamp(input.DayOfMonth, 1, 31);
        var action = input.Action?.Trim() ?? "";
        if (action.Length == 0) return null;

        var owner = ResolveScopeOwner(input.AssignedTo);
        var assignedTo = owner ?? CurrentUserId;
        var now = DateTime.UtcNow;

        // 编号：RM-<userId>-<yyyyMMddHHmmssfff>-<4位随机>，避免同秒并发撞唯一索引
        var code = $"RM-{assignedTo}-{now:yyyyMMddHHmmssfff}-{Random.Shared.Next(1000, 9999)}";
        var customerId = input.CustomerId;
        if (customerId is null || customerId <= 0 || !await db.Customers.AnyAsync(c => c.CustomerId == customerId))
            return null;

        var entity = new CrmFollowUpReminder
        {
            ReminderCode = code,
            CustomerId = customerId.Value,
            SkuCode = string.IsNullOrWhiteSpace(input.SkuCode) ? null : input.SkuCode.Trim(),
            DayOfMonth = day,
            Action = action,
            AssignedTo = assignedTo,
            AssignedToName = assignedTo == DemoCompanyProfile.SalesRepLiSiUserId
                ? DemoCompanyProfile.SalesRepLiSiName : null,
            Status = string.IsNullOrWhiteSpace(input.Status) ? "active" : input.Status.Trim(),
            Remark = string.IsNullOrWhiteSpace(input.Remark) ? null : input.Remark.Trim(),
            CreatedBy = CurrentUserId == 0 ? assignedTo : CurrentUserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.FollowUpReminders.Add(entity);
        await db.SaveChangesAsync();
        return entity;
    }

    /// <summary>编辑提醒：先做范围校验，越权返回 null。</summary>
    public async Task<CrmFollowUpReminder?> UpdateAsync(long id, UpsertReminder input)
    {
        var entity = await GetInScopeAsync(id);
        if (entity == null) return null;

        entity.DayOfMonth = Math.Clamp(input.DayOfMonth, 1, 31);
        var action = input.Action?.Trim();
        if (!string.IsNullOrEmpty(action)) entity.Action = action;
        if (input.CustomerId.HasValue && input.CustomerId > 0
            && await db.Customers.AnyAsync(c => c.CustomerId == input.CustomerId))
            entity.CustomerId = input.CustomerId.Value;
        if (input.SkuCode != null)
            entity.SkuCode = string.IsNullOrWhiteSpace(input.SkuCode) ? null : input.SkuCode.Trim();
        if (!string.IsNullOrWhiteSpace(input.Status)) entity.Status = input.Status.Trim();
        if (input.Remark != null)
            entity.Remark = string.IsNullOrWhiteSpace(input.Remark) ? null : input.Remark.Trim();
        entity.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return entity;
    }

    /// <summary>删除提醒：先做范围校验，越权返回 false。</summary>
    public async Task<bool> DeleteAsync(long id)
    {
        var entity = await GetInScopeAsync(id);
        if (entity == null) return false;
        db.FollowUpReminders.Remove(entity);
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// 标记本月完成：先做范围校验，越权返回 null。
    /// 首次完成同步写入标准跟进日志与审计日志（集团账号可在跟进日志中查看），
    /// 重复点完成不重复留痕；同时更新客户有效跟进时间。
    /// </summary>
    public async Task<CrmFollowUpReminder?> MarkDoneAsync(long id, string? month)
    {
        var entity = await GetInScopeAsync(id);
        if (entity == null) return null;
        var targetMonth = string.IsNullOrWhiteSpace(month)
            ? DateTime.UtcNow.ToString("yyyy-MM")
            : month!.Trim();
        var alreadyDone = string.Equals(entity.LastDoneMonth, targetMonth, StringComparison.Ordinal);
        var now = DateTime.UtcNow;
        entity.LastDoneMonth = targetMonth;
        entity.UpdatedAt = now;

        if (!alreadyDone && entity.CustomerId > 0)
        {
            var content = $"周期性跟进完成：{entity.Action}";
            db.CustomerFollowUps.Add(new CrmCustomerFollowUp
            {
                CustomerId = entity.CustomerId,
                OwnerUserId = entity.AssignedTo,
                Channel = "reminder",
                Content = content,
                NextAction = string.IsNullOrWhiteSpace(entity.Remark) ? null : entity.Remark.Trim(),
                ContactedAt = now,
                Source = "reminder",
                CreatedBy = CurrentUserId,
                CreatedByName = CurrentUserName,
                CreatedAt = now,
            });
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.CustomerId == entity.CustomerId);
            if (customer != null) customer.LastFollowUpAt = now;
            db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
            {
                CustomerId = entity.CustomerId, UserId = CurrentUserId, UserName = CurrentUserName,
                Action = "follow_up", Reason = "reminder", Detail = content, CreatedAt = now,
            });
        }

        await db.SaveChangesAsync();
        return entity;
    }
}

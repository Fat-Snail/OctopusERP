using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Filters;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>订单模拟锁库台账：查询、报表、倒计时延期、释放与作废对账。</summary>
[Authorize]
[ApiController]
[Route("api/order-locks")]
public class OrderLockController(OrderLockService locks, OrderLockQueryService query,
    OmsPermissionService perm) : ControllerBase
{
    private string? Operator => User.FindFirst("sub")?.Value ?? User.Identity?.Name;
    private Task<IReadOnlyList<long>?> ScopeAsync() => perm.ScopedUserIdsAsync();

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? orderNo, [FromQuery] string? skuCode,
        [FromQuery] string? warehouseCode, [FromQuery] string? status, [FromQuery] long? orderId,
        [FromQuery] int? expiringWithinMinutes, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20)
    {
        var (rows, total) = await query.QueryAsync(await ScopeAsync(), orderNo, skuCode,
            warehouseCode, status, orderId, expiringWithinMinutes, pageNum, pageSize);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
        => Ok(new { code = 200, msg = "ok", data = await query.GetSummaryAsync(await ScopeAsync()) });

    [HttpGet("events")]
    public async Task<IActionResult> Events([FromQuery] long? lockId, [FromQuery] long? orderId)
        => Ok(new { code = 200, msg = "ok", data = await query.GetEventsAsync(lockId, orderId) });

    [HttpGet("{id:long}/events")]
    public async Task<IActionResult> LockEvents(long id)
        => Ok(new { code = 200, msg = "ok", data = await query.GetEventsAsync(id, null) });

    [HttpPost("{id:long}/renew")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("调整锁库到期时间")]
    public async Task<IActionResult> Renew(long id, [FromBody] RenewRequest req)
    {
        var (ok, error) = await locks.RenewAsync(id, req.ExpiresInMinutes, Operator);
        return Ok(new { code = ok ? 200 : 400, msg = error ?? "已更新", data = ok });
    }

    [HttpPost("{orderId:long}/release")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("手动释放锁库")]
    public async Task<IActionResult> Release(long orderId, [FromBody] ReleaseRequest? req)
    {
        var reason = string.IsNullOrWhiteSpace(req?.Reason) ? "manual_release" : req!.Reason!.Trim();
        var (count, error) = await locks.ReleaseAsync(orderId, reason, Operator,
            cancelOrder: req?.CancelOrder == true, force: req?.Force == true);
        return Ok(new { code = error == null ? 200 : 400, msg = error ?? $"已释放 {count} 条凭证", data = count });
    }

    [HttpPost("reconcile")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("锁库对账修复")]
    public async Task<IActionResult> Reconcile()
    {
        var fixedCount = await locks.ReconcileAsync(Operator);
        return Ok(new { code = 200, msg = $"已修复 {fixedCount} 条异常锁库", data = fixedCount });
    }

    [HttpPost("expire-now")]
    [RequirePermission(OmsPermissions.InventoryManage)]
    [OperationLog("触发未付款锁库过期释放")]
    public async Task<IActionResult> ExpireNow()
    {
        var released = await locks.ExpireOverdueAsync();
        return Ok(new { code = 200, msg = $"已释放 {released} 条到期锁库", data = released });
    }

    public record RenewRequest(int? ExpiresInMinutes);
    public record ReleaseRequest(string? Reason, bool? CancelOrder, bool? Force);
}

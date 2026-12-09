using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Filters;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>FR-08 风控：黑名单、异常规则与人工复核队列。</summary>
[Authorize]
[ApiController]
[Route("api/risk")]
public class RiskController(RiskService svc) : ControllerBase
{
    private string? Operator => User.FindFirst("sub")?.Value ?? User.Identity?.Name;

    // ── 黑名单 ────────────────────────────────────────────────────────
    [HttpGet("blacklist")]
    public async Task<IActionResult> Blacklist([FromQuery] string? matchType)
    {
        var rows = await svc.ListBlacklistAsync(matchType);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpPost("blacklist")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("新增风控黑名单")]
    public async Task<IActionResult> AddBlacklist([FromBody] AddBlacklistRequest req)
    {
        var (row, error) = await svc.AddBlacklistAsync(req.MatchType, req.MatchValue, req.Reason, req.ExpiresAt, Operator);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已添加", data = row });
    }

    [HttpDelete("blacklist/{id:long}")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("删除风控黑名单")]
    public async Task<IActionResult> RemoveBlacklist(long id)
    {
        var ok = await svc.RemoveBlacklistAsync(id);
        return Ok(new { code = ok ? 200 : 404, msg = ok ? "已删除" : "不存在", data = ok });
    }

    // ── 风控规则 ──────────────────────────────────────────────────────
    [HttpGet("rules")]
    public async Task<IActionResult> Rules([FromQuery] string? ruleType, [FromQuery] bool? isActive)
    {
        var rows = await svc.ListRulesAsync(ruleType, isActive);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpPost("rules")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("创建风控规则")]
    public async Task<IActionResult> CreateRule([FromBody] RiskRuleInput req)
    {
        var (rule, error) = await svc.CreateRuleAsync(req);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data = rule });
    }

    [HttpPut("rules/{id:long}")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("更新风控规则")]
    public async Task<IActionResult> UpdateRule(long id, [FromBody] RiskRuleInput req)
    {
        var (rule, error) = await svc.UpdateRuleAsync(id, req);
        if (error != null) return Ok(new { code = error == "规则不存在" ? 404 : 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已更新", data = rule });
    }

    [HttpDelete("rules/{id:long}")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("删除风控规则")]
    public async Task<IActionResult> DeleteRule(long id)
    {
        var ok = await svc.DeleteRuleAsync(id);
        return Ok(new { code = ok ? 200 : 404, msg = ok ? "已删除" : "不存在", data = ok });
    }

    // ── 人工复核 ──────────────────────────────────────────────────────
    [HttpGet("reviews")]
    public async Task<IActionResult> Reviews([FromQuery] string? status)
    {
        var rows = await svc.ListReviewsAsync(status);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpPost("reviews/{id:long}/approve")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("风控复核通过")]
    public async Task<IActionResult> Approve(long id, [FromBody] ReviewRequest? req)
    {
        var (row, error) = await svc.ReviewAsync(id, true, Operator, req?.Note);
        if (error != null) return Ok(new { code = error == "复核单不存在" ? 404 : 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已通过，订单已放行", data = row });
    }

    [HttpPost("reviews/{id:long}/reject")]
    [RequirePermission(OmsPermissions.RiskManage)]
    [OperationLog("风控复核驳回")]
    public async Task<IActionResult> Reject(long id, [FromBody] ReviewRequest? req)
    {
        var (row, error) = await svc.ReviewAsync(id, false, Operator, req?.Note);
        if (error != null) return Ok(new { code = error == "复核单不存在" ? 404 : 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已驳回，订单已取消", data = row });
    }

    public record AddBlacklistRequest(string MatchType, string MatchValue, string? Reason, DateTime? ExpiresAt);
    public record ReviewRequest(string? Note);
}

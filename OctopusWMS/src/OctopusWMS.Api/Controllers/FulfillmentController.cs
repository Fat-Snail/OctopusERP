using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/fulfillment")]
public class FulfillmentController(FulfillmentRouteService routeService, WmsDbContext db) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("rules")]
    public async Task<IActionResult> ListRules()
        => Ok(new { code = 200, msg = "ok", data = await db.FulfillmentRules.OrderByDescending(x => x.Priority).ToListAsync() });

    [HttpPost("rules")]
    [RequirePermission(WmsPermissions.FulfillmentManage)]
    public async Task<IActionResult> CreateRule([FromBody] WmsFulfillmentRule req)
    {
        req.RuleId = 0;
        req.CreatedAt = DateTime.UtcNow;
        req.UpdatedAt = DateTime.UtcNow;
        db.FulfillmentRules.Add(req);
        await db.SaveChangesAsync();
        await routeService.AuditRuleChangeAsync(req, "created", UserId);
        return Ok(new { code = 200, msg = "规则已创建", data = req });
    }

    [HttpPut("rules/{id:long}")]
    [RequirePermission(WmsPermissions.FulfillmentManage)]
    public async Task<IActionResult> UpdateRule(long id, [FromBody] WmsFulfillmentRule req)
    {
        var rule = await db.FulfillmentRules.FindAsync(id);
        if (rule == null) return Ok(new { code = 404, msg = "规则不存在", data = (object?)null });
        rule.RuleName = req.RuleName;
        rule.DestinationCountry = req.DestinationCountry;
        rule.WarehouseType = req.WarehouseType;
        rule.Priority = req.Priority;
        rule.WeightLeadTime = req.WeightLeadTime;
        rule.WeightShippingCost = req.WeightShippingCost;
        rule.WeightTax = req.WeightTax;
        // 阶段 0.3：口径覆盖值（null = 回退到 FulfillmentDefaults）
        rule.LeadTimeDaysOverride = req.LeadTimeDaysOverride;
        rule.ShippingCostOverride = req.ShippingCostOverride;
        rule.TaxRateOverride = req.TaxRateOverride;
        rule.MinAvailableQty = req.MinAvailableQty;
        rule.IsActive = req.IsActive;
        rule.Remark = req.Remark;
        rule.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await routeService.AuditRuleChangeAsync(rule, "updated", UserId);
        return Ok(new { code = 200, msg = "规则已更新", data = rule });
    }

    /// <summary>CB-19 选仓：按目的国/需求量命中规则并打分选最优仓，留审计。</summary>
    [HttpPost("route")]
    [RequirePermission(WmsPermissions.FulfillmentManage)]
    public async Task<IActionResult> Route([FromBody] RouteRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.OrderNo) || string.IsNullOrWhiteSpace(req.DestinationCountry))
            return Ok(new { code = 400, msg = "订单号与目的国必填", data = (object?)null });
        var data = await routeService.RouteAsync(req.OrderNo.Trim(), req.DestinationCountry.Trim(), req.RequiredQty, UserId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("audits")]
    public async Task<IActionResult> ListAudits([FromQuery] string? orderNo, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20)
    {
        var q = db.FulfillmentAudits.AsQueryable();
        if (!string.IsNullOrWhiteSpace(orderNo)) q = q.Where(x => x.OrderNo.Contains(orderNo));
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.AuditId)
            .Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }
}

public record RouteRequest(string OrderNo, string DestinationCountry, decimal RequiredQty = 1m);

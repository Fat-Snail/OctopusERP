using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Filters;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>FR-04 订单规则配置入口：合单/拆单/预售/赠品</summary>
[Authorize]
[ApiController]
[Route("api/order-rules")]
public class OrderRuleController(OrderRuleService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? shopId, [FromQuery] string? ruleType,
        [FromQuery] bool? isActive)
    {
        var rows = await svc.ListAsync(shopId, ruleType, isActive);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var rule = await svc.GetAsync(id);
        if (rule == null) return Ok(new { code = 404, msg = "规则不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = rule });
    }

    [HttpPost]
    [RequirePermission(OmsPermissions.RuleManage)]
    [OperationLog("创建订单规则")]
    public async Task<IActionResult> Create([FromBody] OrderRuleInput req)
    {
        var (rule, error) = await svc.CreateAsync(req);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已创建", data = rule });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(OmsPermissions.RuleManage)]
    [OperationLog("更新订单规则")]
    public async Task<IActionResult> Update(long id, [FromBody] OrderRuleInput req)
    {
        var (rule, error) = await svc.UpdateAsync(id, req);
        if (error != null) return Ok(new { code = error == "规则不存在" ? 404 : 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已更新", data = rule });
    }

    [HttpDelete("{id:long}")]
    [RequirePermission(OmsPermissions.RuleManage)]
    [OperationLog("删除订单规则")]
    public async Task<IActionResult> Delete(long id)
    {
        var deleted = await svc.DeleteAsync(id);
        if (!deleted) return Ok(new { code = 404, msg = "规则不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "已删除", data = true });
    }
}

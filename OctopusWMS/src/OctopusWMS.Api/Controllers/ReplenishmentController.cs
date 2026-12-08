using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-15 海外仓调拨与补货建议。</summary>
[Authorize]
[ApiController]
[Route("api/replenishment")]
public class ReplenishmentController(ReplenishmentService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("suggestions")]
    public async Task<IActionResult> Suggestions([FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(status) });

    [HttpPost("generate")]
    [RequirePermission(WmsPermissions.ReplenishmentManage)]
    public async Task<IActionResult> Generate([FromBody] GenerateSuggestionRequest? req)
    {
        var (count, rows) = await svc.GenerateAsync(req?.LeadTimeDays ?? 7,
            req?.AvgDailySales, req?.TargetWarehouseId);
        return Ok(new { code = 200, msg = $"已生成 {count} 条建议", data = new { generated = count, rows } });
    }

    [HttpPost("suggestions/{id:long}/to-transfer")]
    [RequirePermission(WmsPermissions.ReplenishmentManage)]
    public async Task<IActionResult> ToTransfer(long id)
    {
        var (data, error) = await svc.ConvertToTransferAsync(id, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已生成调拨单", data });
    }

    [HttpPost("suggestions/{id:long}/ignore")]
    [RequirePermission(WmsPermissions.ReplenishmentManage)]
    public async Task<IActionResult> Ignore(long id)
    {
        var ok = await svc.IgnoreAsync(id);
        return ok
            ? Ok(new { code = 200, msg = "已忽略", data = (object?)true })
            : Ok(new { code = 404, msg = "建议不存在或已处理", data = (object?)false });
    }
}

public record GenerateSuggestionRequest(int LeadTimeDays = 7, Dictionary<string, decimal>? AvgDailySales = null, long? TargetWarehouseId = null);

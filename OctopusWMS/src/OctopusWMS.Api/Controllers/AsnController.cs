using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;
using System.Security.Claims;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/asn")]
public class AsnController(AsnService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] long? warehouseId)
    {
        var data = await svc.GetListAsync(status, warehouseId);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "ASN 不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("diffs")]
    public async Task<IActionResult> Diffs([FromQuery] long? asnId, [FromQuery] string? status)
    {
        var data = await svc.GetDiffsAsync(asnId, status);
        return Ok(new { code = 200, msg = "ok", data = new { rows = data, total = data.Count } });
    }

    [HttpPost]
    [RequirePermission(WmsPermissions.InboundManage)]
    public async Task<IActionResult> Create([FromBody] OctopusWMS.Api.Persistence.WmsAsn req)
    {
        var data = await svc.CreateAsync(req);
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id}/arrive")]
    [RequirePermission(WmsPermissions.InboundManage)]
    public async Task<IActionResult> Arrive(long id)
    {
        var (data, error) = await svc.ArriveAsync(id);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已确认到港", data });
    }

    [HttpPut("{id}/generate-inbound")]
    [RequirePermission(WmsPermissions.InboundManage)]
    public async Task<IActionResult> GenerateInbound(long id)
    {
        var (data, error) = await svc.GenerateInboundAsync(id, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "入库单已生成", data });
    }

    [HttpPut("{id}/receive")]
    [RequirePermission(WmsPermissions.InboundManage)]
    public async Task<IActionResult> Receive(long id, [FromBody] ReceiveRequest req)
    {
        var lines = req.Lines ?? new List<ReceiveLineRequest>();
        var (data, error) = await svc.ReceiveAsync(id, lines.Select(x => new AsnReceiveLine(x.ItemId, x.ReceivedQty, x.DamageQty)), UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "实收已登记", data });
    }

    [HttpPut("diffs/{diffId}/confirm")]
    [RequirePermission(WmsPermissions.InboundManage)]
    public async Task<IActionResult> ConfirmDiff(long diffId, [FromBody] ConfirmRequest req)
    {
        var (data, error) = await svc.ConfirmDiffAsync(diffId, req.Approved, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "差异已确认", data });
    }
}

public record ReceiveRequest(List<ReceiveLineRequest>? Lines);
public record ReceiveLineRequest(long ItemId, decimal ReceivedQty, decimal DamageQty = 0);
public record ConfirmRequest(bool Approved);

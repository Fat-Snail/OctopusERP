using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-08 装箱单/提单维护与按箱收货。</summary>
[Authorize]
[ApiController]
[Route("api/packing")]
public class PackingController(PackingService svc) : ControllerBase
{
    [HttpGet("lists")]
    public async Task<IActionResult> Lists()
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListsAsync() });

    [HttpPost("lists")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Create([FromBody] PackingListRequest req)
    {
        var (data, error) = await svc.CreateAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "装箱单已创建", data });
    }

    [HttpPost("lists/{packingListId:long}/receive-box")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> ReceiveBox(long packingListId, [FromBody] ReceiveBoxRequest req)
    {
        var (data, error) = await svc.ReceiveBoxAsync(packingListId, req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "按箱收货已登记", data });
    }

    [HttpGet("bills")]
    public async Task<IActionResult> Bills()
        => Ok(new { code = 200, msg = "ok", data = await svc.GetBillsAsync() });

    [HttpPost("bills")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> CreateBill([FromBody] BillRequest req)
    {
        var (data, error) = await svc.CreateBillAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "提单已创建", data });
    }
}

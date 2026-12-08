using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-17 多渠道库存共享：预览可推送库存 / 手动推送 OMS。</summary>
[Authorize]
[ApiController]
[Route("api/inventory-share")]
public class InventoryShareController(InventoryPushService svc) : ControllerBase
{
    [HttpGet("preview")]
    public async Task<IActionResult> Preview()
    {
        var rows = await svc.BuildRowsAsync();
        return Ok(new { code = 200, msg = "ok", data = new { rows, total = rows.Count } });
    }

    [HttpPost("push")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Push()
    {
        var result = await svc.PushAsync();
        return Ok(new { code = result.Status == "partial" ? 400 : 200, msg = result.Message, data = result });
    }
}

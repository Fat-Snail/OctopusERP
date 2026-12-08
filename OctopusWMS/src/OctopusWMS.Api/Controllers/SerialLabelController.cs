using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-12 序列号追溯与贴标/换标作业。</summary>
[Authorize]
[ApiController]
[Route("api/serials")]
public class SerialLabelController(SerialLabelService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Serials([FromQuery] string? productCode, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetSerialsAsync(productCode, status) });

    [HttpPost]
    [RequirePermission(WmsPermissions.SerialManage)]
    public async Task<IActionResult> Register([FromBody] RegisterSerialRequest req)
    {
        var (data, error) = await svc.RegisterAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "序列号已登记", data });
    }

    [HttpGet("orders")]
    public async Task<IActionResult> Orders()
        => Ok(new { code = 200, msg = "ok", data = await svc.GetOrdersAsync() });

    [HttpPost("orders")]
    [RequirePermission(WmsPermissions.SerialManage)]
    public async Task<IActionResult> CreateOrder([FromBody] CreateLabelOrderRequest req)
    {
        var (data, error) = await svc.CreateOrderAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "作业单已创建", data });
    }

    [HttpPost("orders/{orderId:long}/execute")]
    [RequirePermission(WmsPermissions.SerialManage)]
    public async Task<IActionResult> Execute(long orderId)
    {
        var (data, error) = await svc.ExecuteAsync(orderId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "作业已完成", data });
    }
}

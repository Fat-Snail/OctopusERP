using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusPLM.Api.Services;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OctopusPLM.Api.Controllers;

[ApiController]
[Route("api/vector/scan")]
[Authorize]
public class VectorScanController(VectorScanService scan) : ControllerBase
{
    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>
    /// 扫描进度。<c>EventSource</c> 无法携带 Bearer 令牌，因此进度读取保持开放；
    /// 它只暴露任务百分比，不包含商品数据。
    /// </summary>
    [AllowAnonymous]
    [HttpGet("status")]
    public IActionResult GetStatus()
    {
        var json = JsonSerializer.Serialize(scan.GetStatus(), _jsonOpts);
        return Content(json, "application/json");
    }

    /// <summary>触发全量向量重建（后台写操作，成本高）：仅管理员。</summary>
    [Authorize(Policy = "VectorAdmin")]
    [HttpPost("start")]
    public IActionResult Start()
    {
        if (!scan.TryStart())
            return Ok(new { code = 409, msg = "扫描任务正在进行中" });
        return Ok(new { code = 200, msg = "扫描已启动" });
    }

    [AllowAnonymous] // 同 status：EventSource 不能带令牌
    [HttpGet("stream")]
    public async Task Stream(CancellationToken ct)
    {
        Response.Headers["Content-Type"] = "text/event-stream";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        while (!ct.IsCancellationRequested)
        {
            var status = scan.GetStatus();
            var json = JsonSerializer.Serialize(status, _jsonOpts);
            await Response.WriteAsync($"data: {json}\n\n", ct);
            await Response.Body.FlushAsync(ct);

            if (status.State == ScanState.Done || status.State == ScanState.Error) break;
            await Task.Delay(400, ct);
        }
    }
}

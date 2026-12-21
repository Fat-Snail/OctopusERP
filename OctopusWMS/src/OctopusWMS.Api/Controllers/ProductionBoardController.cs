using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 生产仓看板：五大环节一屏总览 + 异常高亮 + 最近流水（读开放）。</summary>
[Authorize]
[ApiController]
[Route("api/production-board")]
public class ProductionBoardController(ProductionBoardService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Board([FromQuery] long? warehouseId)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetBoardAsync(warehouseId) });
}
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>库存查询下钻 OMS 订单锁库：查看锁定订单、归属公司与销售人员。</summary>
[Authorize]
[ApiController]
[Route("api/oms-order-locks")]
public class OmsOrderLockController(OmsOrderLockClient client) : ControllerBase
{
    [HttpGet("detail")]
    public async Task<IActionResult> Detail([FromQuery] string sku, [FromQuery] string warehouseCode)
    {
        if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(warehouseCode))
            return Ok(new { code = 400, msg = "缺少 sku 或 warehouseCode", data = (object?)null });
        var data = await client.GetDetailAsync(sku.Trim(), warehouseCode.Trim());
        return Ok(new { code = 200, msg = "ok", data });
    }
}

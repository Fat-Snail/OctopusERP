using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>
/// YE-34 采购询价（RFQ）：拆项报价 · 阶梯价 · 比价 · 定标 · 转采购单。
/// 读端点登录即可（MES 一贯口径），写端点需 <c>mes:rfq:manage</c>（采购员 / admin）。
/// </summary>
[Authorize]
[ApiController]
[Route("api/rfq")]
public class RfqController(RfqService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] string? status, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(keyword, status, ct) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var data = await svc.GetAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "询价单不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> Create([FromBody] RfqCreateInput input, CancellationToken ct)
    {
        var (data, error) = await svc.CreateAsync(input, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> Update(long id, [FromBody] RfqUpdateInput input, CancellationToken ct)
    {
        var (data, error) = await svc.UpdateAsync(id, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data });
    }

    [HttpPost("{id:long}/send")]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> Send(long id, [FromBody] RfqSendInput input, CancellationToken ct)
    {
        var (data, error) = await svc.SendAsync(id, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "询价已发出", data });
    }

    [HttpPost("{id:long}/quotes")]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> SubmitQuote(long id, [FromBody] RfqQuoteInput input, CancellationToken ct)
    {
        var (data, error) = await svc.SubmitQuoteAsync(id, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "报价已保存", data });
    }

    [HttpGet("{id:long}/compare")]
    public async Task<IActionResult> Compare(long id, CancellationToken ct)
    {
        var (data, error) = await svc.CompareAsync(id, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("{id:long}/award")]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> Award(long id, [FromBody] RfqAwardRequest req, CancellationToken ct)
    {
        var (data, error) = await svc.AwardAsync(id, req.QuoteId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "定标成功", data });
    }

    [HttpPost("{id:long}/convert-to-po")]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> ConvertToPo(long id, CancellationToken ct)
    {
        var (order, error) = await svc.ConvertToPurchaseOrderAsync(id, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已生成采购单", data = new { purchaseId = order!.PurchaseId, purchaseCode = order.PurchaseCode, totalAmount = order.TotalAmount } });
    }

    [HttpPost("{id:long}/cancel")]
    [RequirePermission(MesPermissions.RfqManage)]
    public async Task<IActionResult> Cancel(long id, CancellationToken ct)
    {
        var (data, error) = await svc.CancelAsync(id, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已取消", data });
    }
}

public sealed record RfqAwardRequest(long QuoteId);

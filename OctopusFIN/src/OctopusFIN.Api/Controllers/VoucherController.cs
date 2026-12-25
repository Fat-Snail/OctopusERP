using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCommon.Linking;
using OctopusFIN.Api.Filters;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/voucher")]
public class VoucherController(VoucherService svc, FinPermissionService perm) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    /// <summary>当前用户的数据范围：业务员仅本人，其余全量（null）。</summary>
    private Task<long?> ScopeAsync() => perm.GetScopedSalesRepIdAsync(UserId);

    [HttpGet]
    [RequirePermission(FinPermissions.VoucherRead)]
    public async Task<IActionResult> List(
        [FromQuery] long? periodId, [FromQuery] string? status, [FromQuery] string? source,
        [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? rules = null)
    {
        var scope = await ScopeAsync();
        var (rows, total) = await svc.GetListAsync(periodId, status, source, pageNum, pageSize, scope, rules);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    [HttpGet("{id:long}")]
    [RequirePermission(FinPermissions.VoucherRead)]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id, await ScopeAsync());
        if (data == null) return Ok(new { code = 404, msg = "凭证不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>
    /// P2：凭证反查业务源单据。按 SourceRef 前缀路由到 OMS 订单 / WMS 出库单 / 计费账单，
    /// 返回统一 links 契约；源单据摘要需要跨系统查询，此处仅提供可跳转的业务键。
    /// </summary>
    [HttpGet("{id:long}/source")]
    [RequirePermission(FinPermissions.VoucherRead)]
    public async Task<IActionResult> GetSource(long id)
    {
        var voucher = await svc.GetByIdAsync(id, await ScopeAsync());
        if (voucher is null) return Ok(new { code = 404, msg = "凭证不存在", data = (object?)null });

        var links = new List<RelatedLink>();
        var refNo = voucher.SourceRef ?? string.Empty;
        string? sourceSystem = null;
        string? sourceType = null;
        if (refNo.StartsWith("OMS-", StringComparison.OrdinalIgnoreCase) ||
            refNo.StartsWith("CB-", StringComparison.OrdinalIgnoreCase))
        {
            sourceSystem = "OMS"; sourceType = "order";
            links.Add(new RelatedLink("OMS", "order", refNo, refNo,
                $"{SystemUrls.Oms}/orders?keyword={Uri.EscapeDataString(refNo)}"));
        }
        else if (refNo.StartsWith("OUT-", StringComparison.OrdinalIgnoreCase))
        {
            sourceSystem = "WMS"; sourceType = "outbound";
            links.Add(new RelatedLink("WMS", "outbound", refNo, refNo,
                $"{SystemUrls.Wms}/outbound?keyword={Uri.EscapeDataString(refNo)}"));
        }
        else if (refNo.StartsWith("BILL-", StringComparison.OrdinalIgnoreCase))
        {
            sourceSystem = "WMS"; sourceType = "billing";
            links.Add(new RelatedLink("WMS", "billing", refNo, refNo,
                $"{SystemUrls.Wms}/billing?keyword={Uri.EscapeDataString(refNo)}"));
        }

        var data = new
        {
            voucherId = voucher.VoucherId,
            voucherNo = voucher.VoucherNo,
            source = voucher.Source,
            sourceRef = voucher.SourceRef,
            sourceSystem,
            sourceType,
            hasSource = !string.IsNullOrWhiteSpace(refNo),
            links,
        };
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(FinPermissions.VoucherWrite)]
    [OperationLog("录入凭证")]
    public async Task<IActionResult> Create([FromBody] VoucherInput req)
    {
        var (data, error) = await svc.CreateAsync(req, UserId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "凭证已创建（草稿）", data });
    }

    [HttpPut("{id:long}/post")]
    [RequirePermission(FinPermissions.VoucherPost)]
    [OperationLog("过账")]
    public async Task<IActionResult> Post(long id)
    {
        if (await svc.GetByIdAsync(id, await ScopeAsync()) is null)
            return Ok(new { code = 404, msg = "凭证不存在", data = (object?)null });
        var (data, error) = await svc.PostAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已过账", data });
    }

    [HttpPut("{id:long}/void")]
    [RequirePermission(FinPermissions.VoucherVoid)]
    [OperationLog("作废凭证")]
    public async Task<IActionResult> Void(long id)
    {
        if (await svc.GetByIdAsync(id, await ScopeAsync()) is null)
            return Ok(new { code = 404, msg = "凭证不存在", data = (object?)null });
        var (data, error) = await svc.VoidAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已作废", data });
    }
}

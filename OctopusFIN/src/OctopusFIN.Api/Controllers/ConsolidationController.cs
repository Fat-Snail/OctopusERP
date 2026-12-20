using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/consolidation")]
public class ConsolidationController(ConsolidationService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("trial-balance/{periodId:long}")]
    [RequirePermission(FinPermissions.ConsolidationRead)]
    public async Task<IActionResult> TrialBalance(long periodId, CancellationToken ct)
    {
        var (data, error) = await svc.GetTrialBalanceAsync(periodId, ct);
        return error is null
            ? Ok(new { code = 200, msg = "ok", data })
            : Ok(new { code = 404, msg = error, data = (object?)null });
    }

    [HttpGet("eliminations")]
    [RequirePermission(FinPermissions.ConsolidationRead)]
    public async Task<IActionResult> Eliminations([FromQuery] long? periodId, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListEliminationsAsync(periodId, ct) });

    [HttpPost("eliminations")]
    [RequirePermission(FinPermissions.ConsolidationManage)]
    public async Task<IActionResult> AddElimination([FromBody] AddEliminationRequest req, CancellationToken ct)
    {
        var (data, error) = await svc.AddEliminationAsync(req.PeriodId,
            new ConsolidationEliminationInput(req.DebitAccountCode, req.CreditAccountCode, req.Amount, req.Memo), UserId, ct);
        return error is null
            ? Ok(new { code = 200, msg = "抵销分录已保存", data })
            : Ok(new { code = 400, msg = error, data = (object?)null });
    }

    [HttpDelete("eliminations/{id:long}")]
    [RequirePermission(FinPermissions.ConsolidationManage)]
    public async Task<IActionResult> DeleteElimination(long id, CancellationToken ct)
    {
        var error = await svc.DeleteEliminationAsync(id, ct);
        return error is null
            ? Ok(new { code = 200, msg = "抵销分录已删除" })
            : Ok(new { code = 404, msg = error });
    }
}

public record AddEliminationRequest(
    long PeriodId, string DebitAccountCode, string CreditAccountCode, decimal Amount, string? Memo);

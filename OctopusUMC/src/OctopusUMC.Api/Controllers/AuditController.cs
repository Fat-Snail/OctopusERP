using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusUMC.Api.Attributes;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Controllers;

/// <summary>
/// 审计日志查询（只读）。复用「操作日志查看」权限，不新增菜单；
/// 刻意不提供 Update / Delete / Clean 端点。
/// </summary>
[ApiController]
[Route("api/audit")]
public sealed class AuditController(AuditLogService audit) : ControllerBase
{
    [HttpGet("list")]
    [HasPermission("monitor:operlog:list")]
    public ApiResponse<PagedResult<AuditLogResponse>> List(
        [FromQuery] string? system,
        [FromQuery] string? tenant,
        [FromQuery] string? userId,
        [FromQuery] string? operation,
        [FromQuery] int? status,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string? keyword,
        [FromQuery] int pageNum = 1,
        [FromQuery] int pageSize = 50)
    {
        var query = BuildQuery(system, tenant, userId, operation, status, from, to, keyword, pageNum, pageSize);
        var (rows, total) = audit.Query(query);
        return ApiResponse<PagedResult<AuditLogResponse>>.Success(new()
        {
            Rows = rows.Select(ToResponse).ToList(),
            Total = total,
        });
    }

    [HttpGet("detail/{eventId:long}")]
    [HasPermission("monitor:operlog:list")]
    public ApiResponse<AuditLogResponse?> Detail(long eventId)
    {
        var entry = audit.Find(eventId);
        return ApiResponse<AuditLogResponse?>.Success(entry is null ? null : ToResponse(entry));
    }

    /// <summary>CSV 导出，最多 5000 条（含 BOM，Excel 直接打开不乱码）</summary>
    [HttpGet("export")]
    [HasPermission("monitor:operlog:list")]
    public IActionResult Export(
        [FromQuery] string? system,
        [FromQuery] string? tenant,
        [FromQuery] string? userId,
        [FromQuery] string? operation,
        [FromQuery] int? status,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string? keyword)
    {
        var rows = audit.Export(BuildQuery(system, tenant, userId, operation, status, from, to, keyword, 1, 50));
        var sb = new StringBuilder();
        sb.AppendLine("EventId,Tenant,System,UserId,Operation,Method,Path,Params,Body,Result,Status,Error,OccurredAt,CostMs,TraceId,IpAddress,UserAgent,Changes");
        foreach (var e in rows)
            sb.AppendLine(string.Join(',', new[]
            {
                e.EventId.ToString(), Csv(e.Tenant), Csv(e.System), Csv(e.UserId), Csv(e.Operation),
                Csv(e.Method), Csv(e.Path), Csv(e.Params), Csv(e.Body), Csv(e.Result),
                e.Status.ToString(), Csv(e.Error), e.OccurredAt.ToString("O"), e.CostMs.ToString(),
                Csv(e.TraceId), Csv(e.IpAddress), Csv(e.UserAgent), Csv(e.Changes),
            }));

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"umc-audit-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
    }

    private static AuditQuery BuildQuery(string? system, string? tenant, string? userId, string? operation,
        int? status, DateTimeOffset? from, DateTimeOffset? to, string? keyword, int pageNum, int pageSize) =>
        new(system, tenant, userId, operation, status, from, to, keyword, pageNum, pageSize);

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static AuditLogResponse ToResponse(Core.Domain.Entities.AuditLog e) => new()
    {
        EventId = e.EventId,
        Tenant = e.Tenant,
        System = e.System,
        UserId = e.UserId,
        Operation = e.Operation,
        Method = e.Method,
        Path = e.Path,
        Params = e.Params,
        Body = e.Body,
        Result = e.Result,
        Changes = e.Changes,
        Status = e.Status,
        Error = e.Error,
        OccurredAt = e.OccurredAt,
        CostMs = e.CostMs,
        TraceId = e.TraceId,
        IpAddress = e.IpAddress,
        UserAgent = e.UserAgent,
    };
}

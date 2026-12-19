using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

/// <summary>价目表 / 折扣权限 / 审批规则配置（管理员）。</summary>
[ApiController]
[Route("api/pricing")]
[Authorize]
public class PriceListController(CrmDbContext db, IHttpContextAccessor http) : ControllerBase
{
    private long CurrentUserId =>
        long.TryParse(http.HttpContext?.User?.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet("price-lists")]
    public async Task<IActionResult> ListPriceLists() =>
        Ok(new { code = 200, msg = "ok", data = await db.PriceLists.AsNoTracking()
            .OrderByDescending(x => x.Priority).ToListAsync() });

    [HttpGet("price-lists/{id:long}")]
    public async Task<IActionResult> GetPriceList(long id)
    {
        var pl = await db.PriceLists.Include(x => x.Items).Include(x => x.Versions)
            .FirstOrDefaultAsync(x => x.PriceListId == id);
        if (pl == null) return Ok(new { code = 404, msg = "价目表不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = pl });
    }

    [HttpPost("price-lists")]
    [RequirePermission(CrmPermissions.All)]
    public async Task<IActionResult> CreatePriceList([FromBody] PriceListRequest req)
    {
        var now = DateTime.UtcNow;
        var pl = new CrmPriceList
        {
            Code = req.Code, Name = req.Name, Currency = req.Currency ?? "CNY",
            CustomerType = req.CustomerType, CustomerLevel = req.CustomerLevel,
            SourceChannel = req.SourceChannel, BusinessModel = req.BusinessModel,
            Priority = req.Priority, EffectiveFrom = req.EffectiveFrom, EffectiveTo = req.EffectiveTo,
            Status = req.Status ?? "active", CurrentVersion = 1,
            CreatedBy = CurrentUserId, CreatedAt = now, UpdatedAt = now,
        };
        db.PriceLists.Add(pl);
        await db.SaveChangesAsync();
        db.PriceListVersions.Add(new CrmPriceListVersion
        {
            PriceListId = pl.PriceListId, VersionNo = 1, SnapshotJson = "[]",
            Note = "初始版本", CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "已创建", data = pl });
    }

    [HttpPut("price-lists/{id:long}")]
    [RequirePermission(CrmPermissions.All)]
    public async Task<IActionResult> UpdatePriceList(long id, [FromBody] PriceListRequest req)
    {
        var pl = await db.PriceLists.Include(x => x.Items).FirstOrDefaultAsync(x => x.PriceListId == id);
        if (pl == null) return Ok(new { code = 404, msg = "价目表不存在", data = (object?)null });
        pl.Name = req.Name; pl.Currency = req.Currency ?? pl.Currency;
        pl.CustomerType = req.CustomerType; pl.CustomerLevel = req.CustomerLevel;
        pl.SourceChannel = req.SourceChannel; pl.BusinessModel = req.BusinessModel;
        pl.Priority = req.Priority; pl.EffectiveFrom = req.EffectiveFrom; pl.EffectiveTo = req.EffectiveTo;
        pl.Status = req.Status ?? pl.Status; pl.UpdatedAt = DateTime.UtcNow;

        // 每次调整生成新版本快照并保留历史
        var snapshot = System.Text.Json.JsonSerializer.Serialize(pl.Items.Select(x => new
        {
            x.PlmProductId, x.SkuCode, x.ProductName, x.UnitPrice, x.MinQty,
        }));
        pl.CurrentVersion += 1;
        db.PriceListVersions.Add(new CrmPriceListVersion
        {
            PriceListId = pl.PriceListId, VersionNo = pl.CurrentVersion,
            SnapshotJson = snapshot, Note = req.VersionNote, CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "已更新并生成新版本", data = pl });
    }

    [HttpPut("price-lists/{id:long}/items")]
    [RequirePermission(CrmPermissions.All)]
    public async Task<IActionResult> SavePriceListItems(long id, [FromBody] List<PriceListItemRequest> items)
    {
        var pl = await db.PriceLists.Include(x => x.Items).FirstOrDefaultAsync(x => x.PriceListId == id);
        if (pl == null) return Ok(new { code = 404, msg = "价目表不存在", data = (object?)null });
        db.PriceListItems.RemoveRange(pl.Items);
        foreach (var item in items)
        {
            db.PriceListItems.Add(new CrmPriceListItem
            {
                PriceListId = id, PlmProductId = item.PlmProductId, SkuCode = item.SkuCode,
                ProductName = item.ProductName, UnitPrice = item.UnitPrice, MinQty = item.MinQty,
            });
        }
        pl.CurrentVersion += 1;
        db.PriceListVersions.Add(new CrmPriceListVersion
        {
            PriceListId = id, VersionNo = pl.CurrentVersion,
            SnapshotJson = System.Text.Json.JsonSerializer.Serialize(items),
            Note = "明细调整", CreatedAt = DateTime.UtcNow,
        });
        pl.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "明细已保存并生成新版本", data = new { version = pl.CurrentVersion } });
    }

    [HttpGet("discount-policies")]
    public async Task<IActionResult> ListPolicies() =>
        Ok(new { code = 200, msg = "ok", data = await db.DiscountPolicies.AsNoTracking()
            .OrderByDescending(x => x.Priority).ToListAsync() });

    [HttpPut("discount-policies/{id:long}")]
    [RequirePermission(CrmPermissions.All)]
    public async Task<IActionResult> UpdatePolicy(long id, [FromBody] CrmDiscountPolicy req)
    {
        var p = await db.DiscountPolicies.FindAsync(id);
        if (p == null) return Ok(new { code = 404, msg = "策略不存在", data = (object?)null });
        p.MaxDiscountRate = req.MaxDiscountRate; p.MaxAmount = req.MaxAmount;
        p.MinMarginRate = req.MinMarginRate; p.ApproverRole = req.ApproverRole;
        p.Enabled = req.Enabled; p.Priority = req.Priority;
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "已更新", data = p });
    }

    [HttpGet("approval-rules")]
    public async Task<IActionResult> ListRules() =>
        Ok(new { code = 200, msg = "ok", data = await db.QuoteApprovalRules.AsNoTracking()
            .OrderBy(x => x.SortOrder).ToListAsync() });

    [HttpPut("approval-rules/{id:long}")]
    [RequirePermission(CrmPermissions.All)]
    public async Task<IActionResult> UpdateRule(long id, [FromBody] CrmQuoteApprovalRule req)
    {
        var r = await db.QuoteApprovalRules.FindAsync(id);
        if (r == null) return Ok(new { code = 404, msg = "规则不存在", data = (object?)null });
        r.Name = req.Name; r.ConditionType = req.ConditionType;
        r.ConditionValue = req.ConditionValue; r.ApproverType = req.ApproverType;
        r.ApproverValue = req.ApproverValue; r.SortOrder = req.SortOrder; r.Enabled = req.Enabled;
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "已更新", data = r });
    }
}

public record PriceListRequest(
    string Code, string Name, string? Currency, string? CustomerType, string? CustomerLevel,
    string? SourceChannel, string? BusinessModel, int Priority,
    DateTime? EffectiveFrom, DateTime? EffectiveTo, string? Status, string? VersionNote = null);

public record PriceListItemRequest(
    long? PlmProductId, string? SkuCode, string ProductName, decimal UnitPrice, decimal MinQty = 0);

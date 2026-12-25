using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

public record QuoteListRow(
    long QuoteId,
    string QuoteCode,
    long InquiryId,
    string? InquiryCode,
    long CustomerId,
    string CustomerName,
    string Status,
    string ApprovalStatus,
    int RevisionNo,
    long? RootQuoteId,
    decimal TotalAmount,
    string Currency,
    DateTime CreatedAt);

public record QuoteVersionRow(
    long QuoteId, string QuoteCode, int RevisionNo,
    string Status, DateTime CreatedAt, bool IsCurrent);

public record QuoteStatusLogRow(
    long Id, string? FromStatus, string ToStatus, string Action,
    string? Reason, long OperatorId, string? OperatorName, DateTime CreatedAt);

public record QuoteApprovalLogRow(
    long LogId, long OaApprovalId, long? ApproverId, string? ApproverName,
    string Decision, string? Comment, string? MatchedRule, DateTime CreatedAt);

/// <summary>报价预检结论：提交前回答"能不能报、按什么价报、需要谁批"。</summary>
public record QuotePrecheck(
    bool CanSubmit,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    bool RequiresApproval,
    IReadOnlyList<string> MatchedRules,
    string? ApproverRole,
    decimal TotalAmount,
    decimal TotalCost,
    decimal? MarginRate,
    int RedLineCount);

public record QuoteApprovalEvaluation(
    bool RequiresApproval, IReadOnlyList<string> MatchedRules, string? ApproverRole);

public class QuoteService(CrmDbContext db, PlmProductService plm, IHttpContextAccessor http, OaApprovalClient oa)
{
    private long CurrentUserId =>
        long.TryParse(http.HttpContext?.User?.FindFirst("sub")?.Value, out var id) ? id : 0;
    private string CurrentUserName =>
        http.HttpContext?.User?.FindFirst("name")?.Value ?? "system";

    // ── 查询 ──────────────────────────────────────────────────────

    public async Task<(List<QuoteListRow> Rows, int Total)> GetListAsync(
        long? customerId, long? inquiryId, string? status, string? keyword,
        long? rootQuoteId, bool onlyCurrent, int page = 1, int size = 20, string? rulesJson = null)
    {
        var query = db.Quotes.AsQueryable();
        if (customerId.HasValue) query = query.Where(x => x.CustomerId == customerId.Value);
        if (inquiryId.HasValue) query = query.Where(x => x.InquiryId == inquiryId.Value);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (rootQuoteId.HasValue) query = query.Where(x => x.RootQuoteId == rootQuoteId.Value || x.QuoteId == rootQuoteId.Value);
        if (onlyCurrent) query = query.Where(x => x.Status != "superseded" && x.Status != "closed");

        var filterGroup = QuoteFilterBuilder.Parse(rulesJson);
        if (filterGroup is not null)
        {
            long[]? matchedCustomerIds = null;
            long[]? matchedInquiryIds = null;
            if (QuoteFilterBuilder.RequiresCustomerLookup(filterGroup))
            {
                var names = filterGroup.Rules
                    .Where(r => string.Equals(r.Field, "customerName", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.Value))
                    .Select(r => r.Value!.Trim()).Distinct().ToArray();
                matchedCustomerIds = names.Length == 0 ? []
                    : await db.Customers.Where(c => names.Any(n => c.CustomerName.Contains(n)))
                        .Select(c => c.CustomerId).ToArrayAsync();
            }
            if (QuoteFilterBuilder.RequiresInquiryLookup(filterGroup))
            {
                var codes = filterGroup.Rules
                    .Where(r => string.Equals(r.Field, "inquiryCode", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.Value))
                    .Select(r => r.Value!.Trim()).Distinct().ToArray();
                matchedInquiryIds = codes.Length == 0 ? []
                    : await db.Inquiries.Where(i => codes.Any(n => i.InquiryCode.Contains(n)))
                        .Select(i => i.InquiryId).ToArrayAsync();
            }
            var rulesExpr = QuoteFilterBuilder.Build(filterGroup, matchedCustomerIds, matchedInquiryIds);
            if (rulesExpr is not null) query = query.Where(rulesExpr);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            var ids = await db.Quotes.Where(x => x.QuoteCode.Contains(kw)).Select(x => x.QuoteId).ToListAsync();
            var custIds = await db.Customers.Where(x => x.CustomerName.Contains(kw))
                .Select(x => x.CustomerId).ToListAsync();
            query = query.Where(x => ids.Contains(x.QuoteId) || custIds.Contains(x.CustomerId));
        }

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * size).Take(size).ToListAsync();

        var quoteIds = items.Select(x => x.QuoteId).ToList();
        var custIdsAll = items.Select(x => x.CustomerId).Distinct().ToList();
        var customerNames = await db.Customers.Where(x => custIdsAll.Contains(x.CustomerId))
            .ToDictionaryAsync(x => x.CustomerId, x => x.CustomerName);
        var inquiryIds = items.Select(x => x.InquiryId).Distinct().ToList();
        var inquiryCodes = await db.Inquiries.Where(x => inquiryIds.Contains(x.InquiryId))
            .Select(x => new { x.InquiryId, x.InquiryCode }).ToListAsync();
        var quoteInquiry = items.ToDictionary(x => x.QuoteId, x => x.InquiryId);
        var codeMap = inquiryCodes.ToDictionary(x => x.InquiryId, x => x.InquiryCode);

        var rows = items.Select(x => new QuoteListRow(
            x.QuoteId, x.QuoteCode, x.InquiryId,
            quoteInquiry.TryGetValue(x.QuoteId, out var iid) && codeMap.TryGetValue(iid, out var ic) ? ic : null,
            x.CustomerId,
            customerNames.TryGetValue(x.CustomerId, out var cn) ? cn : "",
            x.Status, x.ApprovalStatus, x.RevisionNo, x.RootQuoteId,
            x.TotalAmount, x.Currency, x.CreatedAt)).ToList();
        return (rows, total);
    }

    public async Task<CrmQuote?> GetByIdAsync(long id) => await db.Quotes
        .Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == id);

    public async Task<List<QuoteVersionRow>> GetVersionsAsync(long id)
    {
        var quote = await db.Quotes.AsNoTracking().FirstOrDefaultAsync(x => x.QuoteId == id);
        if (quote == null) return [];
        var rootId = quote.RootQuoteId ?? quote.QuoteId;
        return await db.Quotes.AsNoTracking()
            .Where(x => x.RootQuoteId == rootId || x.QuoteId == rootId)
            .OrderBy(x => x.RevisionNo)
            .Select(x => new QuoteVersionRow(x.QuoteId, x.QuoteCode, x.RevisionNo,
                x.Status, x.CreatedAt, x.Status == "active")).ToListAsync();
    }

    public async Task<List<QuoteStatusLogRow>> GetStatusLogsAsync(long id) =>
        await db.QuoteStatusLogs.AsNoTracking().Where(x => x.QuoteId == id)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new QuoteStatusLogRow(x.Id, x.FromStatus, x.ToStatus, x.Action,
                x.Reason, x.OperatorId, x.OperatorName, x.CreatedAt)).ToListAsync();

    public async Task<List<QuoteApprovalLogRow>> GetApprovalLogsAsync(long id) =>
        await db.QuoteApprovalLogs.AsNoTracking().Where(x => x.QuoteId == id)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new QuoteApprovalLogRow(x.LogId, x.OaApprovalId, x.ApproverId,
                x.ApproverName, x.Decision, x.Comment, x.MatchedRule, x.CreatedAt)).ToListAsync();

    // ── 创建与编辑 ────────────────────────────────────────────────

    public async Task<CrmQuote> CreateAsync(
        long inquiryId, long customerId, string? currency, DateTime? validUntil,
        DateTime? expectedDelivery, string? terms, string? remark, long createdBy,
        long? priceListId = null, bool fromInquiry = true)
    {
        var quote = new CrmQuote
        {
            QuoteCode = await GenerateCodeAsync(), InquiryId = inquiryId, CustomerId = customerId,
            Status = "draft", ApprovalStatus = "none", RevisionNo = 1,
            TotalAmount = 0m, SubtotalAmount = 0m, DiscountAmount = 0m,
            Currency = currency ?? "CNY", ValidUntil = validUntil,
            ExpectedDelivery = expectedDelivery, Terms = terms, Remark = remark,
            PriceListId = priceListId, CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Quotes.Add(quote);
        await db.SaveChangesAsync();
        quote.RootQuoteId = quote.QuoteId;
        await db.SaveChangesAsync();

        // 从商机带出明细（不自动查重，仅复制）
        if (fromInquiry && inquiryId > 0)
        {
            var inquiry = await db.Inquiries.Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.InquiryId == inquiryId);
            if (inquiry != null)
            {
                var order = 0;
                foreach (var item in inquiry.Items)
                {
                    db.QuoteItems.Add(new CrmQuoteItem
                    {
                        QuoteId = quote.QuoteId, PlmProductId = item.PlmProductId,
                        ProductName = item.ProductName, Spec = item.Spec,
                        Quantity = item.Quantity, Unit = item.Unit,
                        UnitPrice = 0m, ListPrice = 0m, PriceSource = "manual",
                        Remark = item.Remark, SortOrder = order++,
                    });
                }
                await db.SaveChangesAsync();
                await RecalcTotalsAsync(quote.QuoteId);
            }
        }
        await WriteStatusLogAsync(quote.QuoteId, null, "draft", "create", "创建报价草稿", createdBy);
        return quote;
    }

    public async Task<string?> UpdateAsync(long id, string? currency, DateTime? validUntil,
        DateTime? expectedDelivery, string? terms, string? remark)
    {
        var quote = await db.Quotes.FindAsync(id);
        if (quote == null) return "报价单不存在";
        if (quote.Status != "draft") return "仅草稿状态可修改";
        if (!string.IsNullOrWhiteSpace(currency)) quote.Currency = currency;
        if (validUntil.HasValue) quote.ValidUntil = validUntil;
        if (expectedDelivery.HasValue) quote.ExpectedDelivery = expectedDelivery;
        if (terms != null) quote.Terms = terms;
        if (remark != null) quote.Remark = remark;
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<string?> DeleteAsync(long id)
    {
        var quote = await db.Quotes.FindAsync(id);
        if (quote == null) return "报价单不存在";
        if (quote.Status != "draft") return "仅草稿状态可删除";
        if (await db.Quotes.AnyAsync(x => x.RootQuoteId == quote.QuoteId && x.QuoteId != quote.QuoteId))
            return "该版本已有修订记录，不可删除";
        db.Quotes.Remove(quote);
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>从其他报价获取产品：不自动查重，仅返回疑似标记由人工确认。</summary>
    public async Task<string?> AddItemsFromSourceAsync(long quoteId, long sourceQuoteId)
    {
        var quote = await db.Quotes.FindAsync(quoteId);
        if (quote == null || quote.Status != "draft") return "仅草稿状态可获取产品";
        var source = await db.Quotes.Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == sourceQuoteId);
        if (source == null) return "来源报价不存在";
        var maxOrder = await db.QuoteItems.Where(x => x.QuoteId == quoteId)
            .Select(x => (int?)x.SortOrder).MaxAsync() ?? -1;
        foreach (var item in source.Items)
        {
            db.QuoteItems.Add(new CrmQuoteItem
            {
                QuoteId = quoteId, PlmProductId = item.PlmProductId, SkuCode = item.SkuCode,
                ProductName = item.ProductName, Spec = item.Spec, Quantity = item.Quantity,
                Unit = item.Unit, UnitPrice = item.UnitPrice, ListPrice = item.ListPrice,
                DiscountRate = item.DiscountRate, CostPrice = item.CostPrice,
                MarginRate = item.MarginRate, PriceSource = item.PriceSource,
                IsNonStandard = item.IsNonStandard, Remark = item.Remark, SortOrder = ++maxOrder,
            });
        }
        await db.SaveChangesAsync();
        await RecalcTotalsAsync(quoteId);
        return null;
    }

    public async Task<(CrmQuoteItem Item, bool PossibleDuplicate)?> AddItemAsync(
        long quoteId, string productName, decimal quantity, decimal unitPrice,
        string? spec, string? unit, long? plmProductId, string? remark, string? skuCode = null)
    {
        var quote = await db.Quotes.FindAsync(quoteId);
        if (quote == null || quote.Status != "draft") return null;
        var possibleDuplicate = plmProductId.HasValue && await db.QuoteItems.AnyAsync(x =>
            x.QuoteId == quoteId && x.PlmProductId == plmProductId);
        var sku = skuCode;
        decimal? cost = null;
        if (plmProductId.HasValue)
        {
            var p = await plm.GetAsync(plmProductId.Value);
            if (p != null)
            {
                var match = string.IsNullOrWhiteSpace(skuCode)
                    ? p.Skus.FirstOrDefault()
                    : p.Skus.FirstOrDefault(x => x.SkuCode == skuCode);
                if (match != null) { sku ??= match.SkuCode; cost = match.CostPrice; }
            }
        }
        var maxOrder = await db.QuoteItems.Where(x => x.QuoteId == quoteId)
            .Select(x => (int?)x.SortOrder).MaxAsync() ?? -1;
        var item = new CrmQuoteItem
        {
            QuoteId = quoteId, PlmProductId = plmProductId, SkuCode = sku,
            ProductName = productName, Spec = spec, Quantity = quantity, Unit = unit,
            UnitPrice = unitPrice, ListPrice = unitPrice, DiscountRate = 0m, CostPrice = cost,
            MarginRate = cost.HasValue && unitPrice > 0 ? (unitPrice - cost.Value) / unitPrice : null,
            PriceSource = "manual", Remark = remark, SortOrder = maxOrder + 1,
            Amount = quantity * unitPrice,
        };
        db.QuoteItems.Add(item);
        await db.SaveChangesAsync();
        await RecalcTotalsAsync(quoteId);
        return (item, possibleDuplicate);
    }

    public async Task<string?> UpdateItemAsync(long itemId, string? productName, decimal? quantity,
        decimal? unitPrice, string? spec, string? unit, string? remark, bool? isNonStandard = null)
    {
        var item = await db.QuoteItems.Include(x => x.Quote).FirstOrDefaultAsync(x => x.ItemId == itemId);
        if (item == null) return "明细不存在";
        if (item.Quote == null || item.Quote.Status != "draft") return "仅草稿状态可修改明细";
        if (!string.IsNullOrWhiteSpace(productName)) item.ProductName = productName;
        if (spec != null) item.Spec = spec;
        if (quantity.HasValue) item.Quantity = quantity.Value;
        if (unit != null) item.Unit = unit;
        if (remark != null) item.Remark = remark;
        if (isNonStandard.HasValue) item.IsNonStandard = isNonStandard.Value;
        if (unitPrice.HasValue)
        {
            item.UnitPrice = unitPrice.Value;
            item.PriceSource = "negotiated";
            if (item.ListPrice <= 0) item.ListPrice = unitPrice.Value;
            item.DiscountRate = item.ListPrice > 0
                ? Math.Max(0m, 1m - item.UnitPrice / item.ListPrice) : 0m;
            item.MarginRate = item.CostPrice.HasValue && item.UnitPrice > 0
                ? (item.UnitPrice - item.CostPrice.Value) / item.UnitPrice : null;
        }
        item.Amount = item.Quantity * item.UnitPrice;
        await db.SaveChangesAsync();
        await RecalcTotalsAsync(item.QuoteId);
        return null;
    }

    public async Task<string?> DeleteItemAsync(long itemId)
    {
        var item = await db.QuoteItems.Include(x => x.Quote).FirstOrDefaultAsync(x => x.ItemId == itemId);
        if (item == null) return "明细不存在";
        if (item.Quote == null || item.Quote.Status != "draft") return "仅草稿状态可删除明细";
        var quoteId = item.QuoteId;
        db.QuoteItems.Remove(item);
        await db.SaveChangesAsync();
        await RecalcTotalsAsync(quoteId);
        return null;
    }

    // ── 审批评估与预检 ────────────────────────────────────────────

    public async Task<QuoteApprovalEvaluation> EvaluateApprovalAsync(long quoteId)
    {
        var quote = await db.Quotes.Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == quoteId);
        if (quote == null) return new QuoteApprovalEvaluation(false, [], null);
        var rules = await db.QuoteApprovalRules.AsNoTracking()
            .Where(x => x.Enabled).OrderBy(x => x.SortOrder).ToListAsync();
        var matched = new List<string>();
        string? approverRole = null;
        foreach (var rule in rules)
        {
            var hit = rule.ConditionType switch
            {
                "discount_rate" => quote.Items.Any(x => x.DiscountRate > rule.ConditionValue),
                "amount" => quote.TotalAmount > rule.ConditionValue,
                "margin_rate" => quote.Items.Any(x => x.MarginRate.HasValue && x.MarginRate.Value < rule.ConditionValue),
                "non_standard" => quote.Items.Any(x => x.IsNonStandard),
                "special_terms" => !string.IsNullOrWhiteSpace(quote.Terms) && quote.Terms.Contains("特殊"),
                _ => false,
            };
            if (!hit) continue;
            matched.Add($"{rule.Name}（{rule.ConditionType} {rule.ConditionValue}）");
            approverRole ??= rule.ApproverValue;
        }
        var role = await CurrentRoleAsync();
        var policy = await db.DiscountPolicies.AsNoTracking()
            .Where(x => x.Enabled && (x.Role == null || x.Role == role))
            .OrderByDescending(x => x.Priority).FirstOrDefaultAsync();
        if (policy != null && quote.Items.Any(x => x.DiscountRate > policy.MaxDiscountRate))
        {
            matched.Add($"折扣超权限（> {policy.MaxDiscountRate:P0}）");
            approverRole ??= policy.ApproverRole;
        }
        return new QuoteApprovalEvaluation(matched.Count > 0, matched, approverRole ?? "admin");
    }

    public async Task<QuotePrecheck> PrecheckAsync(long quoteId)
    {
        var quote = await db.Quotes.Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == quoteId);
        if (quote == null) return new QuotePrecheck(false, ["报价单不存在"], [], false, [], null, 0, 0, null, 0);
        var blockers = new List<string>();
        var warnings = new List<string>();
        if (quote.Status != "draft") blockers.Add("仅草稿可提交激活");
        if (quote.Items.Count == 0) blockers.Add("报价明细为空");
        if (quote.Items.Any(x => x.UnitPrice <= 0)) blockers.Add("存在单价为空或非法的明细");
        var redLines = quote.Items.Count(x => x.CostPrice.HasValue && x.UnitPrice < x.CostPrice.Value);
        if (redLines > 0) blockers.Add($"{redLines} 条明细低于成本线，禁止激活");
        var noCost = quote.Items.Count(x => !x.CostPrice.HasValue);
        if (noCost > 0) warnings.Add($"{noCost} 条明细无成本数据，无法计算毛利");
        var totalCost = quote.Items.Where(x => x.CostPrice.HasValue)
            .Sum(x => x.Quantity * x.CostPrice!.Value);
        var marginRate = quote.TotalAmount > 0 && totalCost > 0
            ? (quote.TotalAmount - totalCost) / quote.TotalAmount : (decimal?)null;
        var eval = await EvaluateApprovalAsync(quoteId);
        if (eval.RequiresApproval) warnings.Add("命中审批规则：" + string.Join("；", eval.MatchedRules));
        return new QuotePrecheck(blockers.Count == 0, blockers, warnings, eval.RequiresApproval,
            eval.MatchedRules, eval.ApproverRole, quote.TotalAmount, totalCost, marginRate, redLines);
    }

    private async Task<string?> CurrentRoleAsync()
    {
        var role = http.HttpContext?.User?.FindFirst("role")?.Value;
        if (!string.IsNullOrWhiteSpace(role)) return role;
        return await db.SyncUsers.AsNoTracking()
            .Where(x => x.UmcUserId == CurrentUserId).Select(x => x.UserName).FirstOrDefaultAsync();
    }

    // ── 生命周期 ──────────────────────────────────────────────────

    public async Task<(bool Activated, bool PendingApproval, string? Error)> ActivateAsync(long id)
    {
        var quote = await db.Quotes.Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == id);
        if (quote == null) return (false, false, "报价单不存在");
        if (quote.Status != "draft") return (false, false, "仅草稿状态可激活");
        var precheck = await PrecheckAsync(id);
        if (!precheck.CanSubmit) return (false, false, string.Join("；", precheck.Blockers));
        var eval = await EvaluateApprovalAsync(id);
        if (eval.RequiresApproval)
        {
            quote.ApprovalStatus = "pending";
            quote.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await WriteStatusLogAsync(id, "draft", "draft", "submit_for_approval",
                "提交审批：" + string.Join("；", eval.MatchedRules), CurrentUserId);
            return (false, true, null);
        }
        quote.Status = "active";
        quote.ApprovalStatus = "auto_passed";
        quote.ActivatedAt = DateTime.UtcNow;
        quote.ActivatedBy = CurrentUserId;
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await WriteStatusLogAsync(id, "draft", "active", "activate", "规则内自动通过", CurrentUserId);
        return (true, false, null);
    }

    /// <summary>审批回调：写审批意见并激活报价。</summary>
    public async Task<string?> ApproveAndActivateAsync(long oaApprovalId, bool approved, string? comment)
    {
        var quote = await db.Quotes.FirstOrDefaultAsync(x => x.OaApprovalId == oaApprovalId);
        if (quote == null) return null;
        db.QuoteApprovalLogs.Add(new CrmQuoteApprovalLog
        {
            QuoteId = quote.QuoteId, OaApprovalId = oaApprovalId,
            ApproverId = CurrentUserId, ApproverName = CurrentUserName,
            Decision = approved ? "approved" : "rejected", Comment = comment,
            CreatedAt = DateTime.UtcNow,
        });
        // 兼容旧端点 submit 产生的 pending_approval 状态：回调写回 approved/rejected
        if (quote.Status == "pending_approval")
        {
            quote.Status = approved ? "approved" : "rejected";
            quote.ApprovalStatus = approved ? "approved" : "rejected";
            quote.ApprovalComment = comment;
            await WriteStatusLogAsync(quote.QuoteId, "pending_approval", quote.Status,
                approved ? "approval_approved" : "approval_rejected", comment, CurrentUserId);
        }
        else if (approved)
        {
            quote.Status = "active";
            quote.ApprovalStatus = "approved";
            quote.ActivatedAt = DateTime.UtcNow;
            quote.ActivatedBy = CurrentUserId;
            quote.ApprovalComment = comment;
            await WriteStatusLogAsync(quote.QuoteId, "draft", "active", "approval_approved", comment, CurrentUserId);
        }
        else
        {
            quote.ApprovalStatus = "rejected";
            quote.ApprovalComment = comment;
            await WriteStatusLogAsync(quote.QuoteId, quote.Status, quote.Status, "approval_rejected", comment, CurrentUserId);
        }
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>修订：复制当前版本生成新草稿，原 active 置 superseded。</summary>
    public async Task<(CrmQuote? Revised, string? Error)> ReviseAsync(long id)
    {
        var source = await db.Quotes.Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == id);
        if (source == null) return (null, "报价单不存在");
        if (source.Status is not ("active" or "superseded")) return (null, "仅激活或被取代的报价可修订");
        var rootId = source.RootQuoteId ?? source.QuoteId;
        var currentActive = await db.Quotes.FirstOrDefaultAsync(x => x.RootQuoteId == rootId && x.Status == "active");
        var maxRev = await db.Quotes.Where(x => x.RootQuoteId == rootId || x.QuoteId == rootId)
            .Select(x => (int?)x.RevisionNo).MaxAsync() ?? 0;
        var revised = new CrmQuote
        {
            QuoteCode = source.QuoteCode, InquiryId = source.InquiryId, CustomerId = source.CustomerId,
            Status = "draft", RevisionNo = maxRev + 1, RootQuoteId = rootId,
            Currency = source.Currency, ValidUntil = source.ValidUntil,
            ExpectedDelivery = source.ExpectedDelivery, Terms = source.Terms, Remark = source.Remark,
            PriceListId = source.PriceListId, ApprovalStatus = "none",
            SubtotalAmount = source.SubtotalAmount, DiscountAmount = source.DiscountAmount,
            TotalCost = source.TotalCost, TotalMarginRate = source.TotalMarginRate,
            CreatedBy = CurrentUserId, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Quotes.Add(revised);
        await db.SaveChangesAsync();
        if (currentActive != null)
        {
            currentActive.Status = "superseded";
            currentActive.SupersededByQuoteId = revised.QuoteId;
            currentActive.UpdatedAt = DateTime.UtcNow;
            await WriteStatusLogAsync(currentActive.QuoteId, "active", "superseded", "revise",
                $"被 R{revised.RevisionNo} 取代", CurrentUserId);
        }
        foreach (var item in source.Items)
        {
            db.QuoteItems.Add(new CrmQuoteItem
            {
                QuoteId = revised.QuoteId, PlmProductId = item.PlmProductId, SkuCode = item.SkuCode,
                ProductName = item.ProductName, Spec = item.Spec, Quantity = item.Quantity,
                Unit = item.Unit, UnitPrice = item.UnitPrice, ListPrice = item.ListPrice,
                DiscountRate = item.DiscountRate, CostPrice = item.CostPrice, MarginRate = item.MarginRate,
                PriceSource = item.PriceSource, PriceListId = item.PriceListId,
                IsNonStandard = item.IsNonStandard, Remark = item.Remark,
                SortOrder = item.SortOrder, Amount = item.Amount,
            });
        }
        await db.SaveChangesAsync();
        await WriteStatusLogAsync(revised.QuoteId, null, "draft", "revise",
            $"由 R{source.RevisionNo} 修订生成", CurrentUserId);
        return (revised, null);
    }

    public async Task<string?> CloseAsync(long id, string reason)
    {
        var quote = await db.Quotes.FindAsync(id);
        if (quote == null) return "报价单不存在";
        if (quote.Status == "closed") return "报价已关闭";
        // 兼容旧口径 approved（旧 submit→callback 流程产生）
        if (quote.Status is not ("active" or "draft" or "approved")) return "仅激活或草稿状态可关闭";
        quote.Status = "closed";
        quote.CloseReason = reason;
        quote.ClosedAt = DateTime.UtcNow;
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await WriteStatusLogAsync(id, "active", "closed", "close", reason, CurrentUserId);
        return null;
    }

    // ── 兼容旧接口 ────────────────────────────────────────────────

    /// <summary>旧端点 submit：保持旧语义（draft -> pending_approval），供历史调用方使用。</summary>
    public async Task<(long OaApprovalId, string? Error)> SubmitAsync(long id)
    {
        var quote = await db.Quotes.FindAsync(id);
        if (quote == null) return (0, "报价单不存在");
        if (quote.Status != "draft") return (0, "仅草稿状态可提交审批");
        var (oaId, oaError) = await oa.SubmitAsync("Webhooks:QuoteApprovalTemplateId",
            $"报价审批 {quote.QuoteCode}", new
            {
                quoteId = quote.QuoteId,
                quoteCode = quote.QuoteCode,
                customerId = quote.CustomerId,
                totalAmount = quote.TotalAmount,
                currency = quote.Currency,
            });
        if (oaId is null) return (0, oaError ?? "OA 审批提交失败");

        quote.Status = "pending_approval";
        quote.OaApprovalId = oaId.Value;
        quote.ApprovalStatus = "pending";
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await WriteStatusLogAsync(id, "draft", "pending_approval", "submit", "提交审批（旧接口）", CurrentUserId);
        return (oaId.Value, null);
    }

    /// <summary>OA 提交失败时撤销“审批中”的临时子状态，保持可编辑且可重试。</summary>
    public async Task ResetApprovalSubmitAsync(long id)
    {
        var quote = await db.Quotes.FirstOrDefaultAsync(x => x.QuoteId == id);
        if (quote is null || quote.Status != "draft" || quote.ApprovalStatus != "pending") return;
        quote.ApprovalStatus = "none";
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<string?> ApprovalCallbackAsync(long oaApprovalId, bool approved) =>
        await ApproveAndActivateAsync(oaApprovalId, approved, null);

    /// <summary>旧端点 confirm：旧口径 approved -> confirmed；新生命周期 active -> closed(accepted)。</summary>
    public async Task<string?> ConfirmAsync(long id)
    {
        var quote = await db.Quotes.Include(x => x.Inquiry).FirstOrDefaultAsync(x => x.QuoteId == id);
        if (quote == null) return "报价单不存在";
        if (quote.Status == "approved")
        {
            // 旧语义：审批通过 -> confirmed
            quote.Status = "confirmed";
            quote.UpdatedAt = DateTime.UtcNow;
            await WriteStatusLogAsync(id, "approved", "confirmed", "confirm", "客户接受（旧接口）", CurrentUserId);
        }
        else
        {
            var error = await CloseAsync(id, "accepted");
            if (error != null) return error;
        }
        if (quote.Inquiry != null && quote.Inquiry.Status == "open")
        {
            quote.Inquiry.Status = "quoted";
            quote.Inquiry.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        return null;
    }

    // ── 内部方法 ──────────────────────────────────────────────────

    private async Task WriteStatusLogAsync(long quoteId, string? from, string to,
        string action, string? reason, long operatorId)
    {
        db.QuoteStatusLogs.Add(new CrmQuoteStatusLog
        {
            QuoteId = quoteId, FromStatus = from, ToStatus = to, Action = action,
            Reason = reason, OperatorId = operatorId, OperatorName = CurrentUserName,
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task RecalcTotalsAsync(long quoteId)
    {
        var quote = await db.Quotes.FindAsync(quoteId);
        if (quote == null) return;
        var items = await db.QuoteItems.Where(x => x.QuoteId == quoteId).ToListAsync();
        quote.SubtotalAmount = items.Sum(x => x.ListPrice * x.Quantity);
        quote.TotalAmount = items.Sum(x => x.Amount);
        quote.DiscountAmount = quote.SubtotalAmount - quote.TotalAmount;
        var withCost = items.Where(x => x.CostPrice.HasValue).ToList();
        quote.TotalCost = withCost.Count > 0 ? withCost.Sum(x => x.CostPrice!.Value * x.Quantity) : null;
        quote.TotalMarginRate = quote.TotalAmount > 0 && quote.TotalCost.HasValue
            ? (quote.TotalAmount - quote.TotalCost.Value) / quote.TotalAmount : null;
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task<string> GenerateCodeAsync()
    {
        var prefix = $"QUO-{DateTime.UtcNow:yyyyMMdd}-";
        var codes = await db.Quotes.Where(x => x.QuoteCode.StartsWith(prefix))
            .Select(x => x.QuoteCode).ToListAsync();
        var seq = codes.Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0)
            .Where(n => n > 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{seq:D3}";
    }
}

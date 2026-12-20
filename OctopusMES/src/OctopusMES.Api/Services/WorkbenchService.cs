using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

// ── YE-34：采购工作台（李梅） / MC 物控工作台（黄建伟）聚合 ───────────────────

public sealed record WorkbenchTodo(string Key, string Label, int Count, string Path);

public sealed record RfqQuoteDue(
    long RfqId, string RfqCode, string Title, long SupplierId, string SupplierName,
    DateTime? ValidUntil, bool Expired, string Status);

public sealed record MatchingRow(
    long SupplierInvoiceId, string InvoiceNo, long PurchaseOrderId, string SupplierName,
    decimal TotalAmount, string Status, string? ExceptionReason, DateTime InvoiceDate);

public sealed record MatchingSummary(
    bool Ok, int Pending, int Matched, int Exception,
    IReadOnlyList<MatchingRow> Rows, string? Error)
{
    public static MatchingSummary Down(string error) => new(false, 0, 0, 0, [], error);
}

public sealed record BuyerWorkbenchView(
    DateTime GeneratedAt, long BuyerId, string? BuyerName, bool ScopeAll,
    int DraftRfq, int SentRfq, int QuotedRfq, int AwardedRfq, int ConvertedRfq,
    IReadOnlyList<RfqListRow> Rfqs,
    IReadOnlyList<RfqQuoteDue> DueQuotes,
    IReadOnlyList<MilestoneRow> OverdueMilestones,
    IReadOnlyList<IqcRow> PendingIqc,
    IReadOnlyList<SupplierScorecardRow> Suppliers,
    ToolingOverview Toolings,
    MatchingSummary Matching);

public sealed record McMrpSuggestion(
    string Type, string ItemCode, string ItemName, string? Unit, decimal NetQty, string Reason);

public sealed record McMrpSnapshot(
    long? RunId, string? RunCode, DateTime? AsOf, int TotalSuggestions,
    IReadOnlyList<McMrpSuggestion> Buy, IReadOnlyList<string> Warnings);

public sealed record McRequisitionRow(
    long RequisitionId, string RequisitionCode, string Status,
    int ItemCount, DateTime RequestedAt, string? Remark);

public sealed record McPurchaseRow(
    long PurchaseId, string PurchaseCode, string SupplierName, string Status,
    DateTime? ExpectedDelivery, decimal TotalAmount, int ItemCount);

public sealed record McRiskItem(
    long RequisitionId, string RequisitionCode, string MaterialCode, string MaterialName,
    decimal Quantity, DateTime? RequiredDate, bool Overdue, int DaysLeft);

public sealed record McWorkbenchView(
    DateTime GeneratedAt,
    McMrpSnapshot Mrp,
    int DraftRequisitions, int SubmittedRequisitions, int ApprovedRequisitions,
    IReadOnlyList<McRequisitionRow> Requisitions,
    IReadOnlyList<McPurchaseRow> InTransit,
    IReadOnlyList<MilestoneRow> OverdueMilestones,
    IReadOnlyList<McRiskItem> RequisitionRisks,
    int PendingWorkOrders);

/// <summary>采购工作台 / MC 物控工作台聚合服务；跨系统（FIN 三单匹配）3 秒超时降级。</summary>
public class WorkbenchService(
    MesDbContext db, RfqService rfq, MilestoneService milestones, IqcService iqc,
    SupplierScorecardService scorecard, ToolingService tooling,
    IHttpClientFactory factory, IConfiguration config, IHostEnvironment env,
    OctopusCommon.Services.UmcUserService umc)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<BuyerWorkbenchView> BuyerAsync(long userId, bool scopeAll, CancellationToken ct = default)
    {
        var rfqs = await rfq.ListAsync(null, null, ct);
        if (!scopeAll)
        {
            rfqs = rfqs.Where(x => x.BuyerId == userId).ToList();
        }

        var buyerName = await ResolveUserNamesAsync([userId], ct);
        var drafts = rfqs.Count(x => x.Status == "draft");
        var sent = rfqs.Count(x => x.Status == "sent");
        var quoted = rfqs.Count(x => x.Status == "quoted");
        var awarded = rfqs.Count(x => x.Status == "awarded");
        var converted = rfqs.Count(x => x.Status == "converted");

        // 报价有效期（7 天内到期 / 已过期且仍是 submitted）
        var rfqIds = rfqs.Where(x => x.Status is "sent" or "quoted").Select(x => x.RfqId).ToList();
        var due = new List<RfqQuoteDue>();
        if (rfqIds.Count > 0)
        {
            var quotes = await db.RfqQuotes.AsNoTracking()
                .Where(q => rfqIds.Contains(q.RfqId) && q.Status == "submitted" && q.ValidUntil != null)
                .ToListAsync(ct);
            var now = DateTime.UtcNow;
            var dueIds = quotes.Where(q => q.ValidUntil <= now.AddDays(7)).Select(q => q.SupplierId).Distinct().ToList();
            var names = dueIds.Count == 0
                ? new Dictionary<long, string>()
                : await db.Suppliers.AsNoTracking().Where(s => dueIds.Contains(s.SupplierId))
                    .ToDictionaryAsync(s => s.SupplierId, s => s.SupplierName, ct);
            foreach (var q in quotes.Where(q => q.ValidUntil <= now.AddDays(7)))
            {
                var r = rfqs.FirstOrDefault(x => x.RfqId == q.RfqId);
                if (r is null) continue;
                due.Add(new RfqQuoteDue(q.RfqId, r.RfqCode, r.Title, q.SupplierId,
                    names.GetValueOrDefault(q.SupplierId) ?? $"供应商#{q.SupplierId}",
                    q.ValidUntil, q.ValidUntil < now, q.Status));
            }
        }

        var overdue = await milestones.ListOverdueAsync(20, ct);
        var pendingIqc = await iqc.PendingExceptionsAsync(20, ct);
        var suppliers = (await scorecard.GetAsync(ct: ct)).Rows.Take(8).ToList();
        var toolingOverview = await tooling.OverviewAsync(ct);
        var matching = await GetMatchingAsync(ct);

        return new BuyerWorkbenchView(
            DateTime.UtcNow, userId, buyerName.GetValueOrDefault(userId), scopeAll,
            drafts, sent, quoted, awarded, converted,
            rfqs.Take(50).ToList(), due, overdue, pendingIqc, suppliers, toolingOverview, matching);
    }

    public async Task<McWorkbenchView> McAsync(CancellationToken ct = default)
    {
        // 最近一次 MRP 缺口（buy 建议）
        var latestRun = await db.MrpRuns.AsNoTracking().OrderByDescending(x => x.RunId).FirstOrDefaultAsync(ct);
        var mrp = new McMrpSnapshot(null, null, null, 0, [], []);
        if (latestRun is not null)
        {
            try
            {
                var result = JsonSerializer.Deserialize<MrpRunResult>(latestRun.ResultJson);
                if (result is not null)
                {
                    var buys = result.Suggestions.Where(x => x.Type == "buy")
                        .OrderByDescending(x => x.NetQty).Take(20)
                        .Select(x => new McMrpSuggestion(x.Type, x.ItemCode, x.ItemName, x.Unit, x.NetQty, x.Reason))
                        .ToList();
                    mrp = new McMrpSnapshot(latestRun.RunId, latestRun.RunCode, latestRun.AsOfUtc,
                        result.Suggestions.Count, buys, result.Warnings.ToList());
                }
            }
            catch { /* 损坏快照不影响工作台 */ }
        }

        var prs = await db.PurchaseRequisitions.AsNoTracking().Include(x => x.Items)
            .OrderByDescending(x => x.RequisitionId).Take(50).ToListAsync(ct);
        var prRows = prs.Select(p => new McRequisitionRow(
            p.RequisitionId, p.RequisitionCode, p.Status, p.Items.Count, p.RequestedAt, p.Remark)).ToList();

        // 未转单的 PR 明细：需求日期临近/逾期 → 缺料风险
        var openPrs = prs.Where(p => p.ConvertedPurchaseOrderId == null && p.Status is "draft" or "submitted" or "approved").ToList();
        var today = DateTime.UtcNow.Date;
        var risks = new List<McRiskItem>();
        foreach (var p in openPrs)
        {
            foreach (var it in p.Items.Where(i => i.RequiredDate.HasValue))
            {
                var d = it.RequiredDate!.Value.Date;
                var daysLeft = (int)(d - today).TotalDays;
                if (daysLeft <= 7)
                {
                    risks.Add(new McRiskItem(p.RequisitionId, p.RequisitionCode, it.MaterialCode, it.MaterialName,
                        it.Quantity, it.RequiredDate, daysLeft < 0, daysLeft));
                }
            }
        }
        risks = risks.OrderBy(x => x.DaysLeft).Take(20).ToList();

        var purchaseRows = await db.PurchaseOrders.AsNoTracking().Include(x => x.Supplier).Include(x => x.Items)
            .Where(x => x.Status != "closed")
            .OrderByDescending(x => x.PurchaseId).Take(30).ToListAsync(ct);
        var inTransit = purchaseRows.Select(p => new McPurchaseRow(
            p.PurchaseId, p.PurchaseCode, p.Supplier?.SupplierName ?? $"供应商#{p.SupplierId}",
            p.Status, p.ExpectedDelivery, p.TotalAmount, p.Items.Count)).ToList();

        var overdue = await milestones.ListOverdueAsync(20, ct);
        var pendingWorkOrders = await db.WorkOrders.AsNoTracking()
            .CountAsync(x => x.Status == "scheduled" || x.Status == "in_progress" || x.Status == "released" || x.Status == "pending", ct);

        return new McWorkbenchView(
            DateTime.UtcNow, mrp,
            prRows.Count(x => x.Status == "draft"),
            prRows.Count(x => x.Status == "submitted"),
            prRows.Count(x => x.Status == "approved"),
            prRows, inTransit, overdue, risks, pendingWorkOrders);
    }

    private async Task<Dictionary<long, string>> ResolveUserNamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Where(x => x > 0).Distinct().ToList();
        if (list.Count == 0) return new Dictionary<long, string>();
        try
        {
            var users = await umc.GetBatchAsync(list);
            return users.ToDictionary(u => u.UserId, u => string.IsNullOrWhiteSpace(u.NickName) ? u.UserName : u.NickName);
        }
        catch { return new Dictionary<long, string>(); }
    }

    /// <summary>FIN 三单匹配汇总（内部接口）。未配置 / 超时 / 失败均降级为空并附错误原因，不阻断工作台。</summary>
    private async Task<MatchingSummary> GetMatchingAsync(CancellationToken ct)
    {
        var baseUrl = config["Webhooks:FinBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return MatchingSummary.Down("未配置 FIN 地址");
        var secret = InternalApiSecret.Resolve(config, env);
        if (string.IsNullOrWhiteSpace(secret)) return MatchingSummary.Down("内部接口未配置密钥");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var client = factory.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/api/internal/matching-summary");
            req.Headers.TryAddWithoutValidation("X-Internal-Secret", secret);
            using var resp = await client.SendAsync(req, timeout.Token);
            if (!resp.IsSuccessStatusCode) return MatchingSummary.Down($"FIN 返回 HTTP {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(timeout.Token));
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data)) return MatchingSummary.Down("FIN 响应格式无效");
            var rows = new List<MatchingRow>();
            if (data.TryGetProperty("rows", out var rowArr) && rowArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in rowArr.EnumerateArray())
                {
                    rows.Add(new MatchingRow(
                        r.TryGetProperty("supplierInvoiceId", out var sid) && sid.ValueKind == JsonValueKind.Number ? sid.GetInt64() : 0,
                        r.TryGetProperty("invoiceNo", out var inv) ? inv.GetString() ?? "" : "",
                        r.TryGetProperty("purchaseOrderId", out var po) && po.ValueKind == JsonValueKind.Number ? po.GetInt64() : 0,
                        r.TryGetProperty("supplierName", out var sn) ? sn.GetString() ?? "" : "",
                        r.TryGetProperty("totalAmount", out var amt) && amt.ValueKind == JsonValueKind.Number ? amt.GetDecimal() : 0m,
                        r.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "",
                        r.TryGetProperty("exceptionReason", out var er) && er.ValueKind == JsonValueKind.String ? er.GetString() : null,
                        r.TryGetProperty("invoiceDate", out var dt) && dt.ValueKind == JsonValueKind.String && DateTime.TryParse(dt.GetString(), out var d) ? d : default));
                }
            }
            return new MatchingSummary(
                true,
                data.TryGetProperty("pending", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0,
                data.TryGetProperty("matched", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : 0,
                data.TryGetProperty("exception", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt32() : 0,
                rows, null);
        }
        catch (OperationCanceledException) { return MatchingSummary.Down("FIN 响应超时（3s）"); }
        catch (Exception ex) { return MatchingSummary.Down($"FIN 不可用：{ex.Message}"); }
    }
}

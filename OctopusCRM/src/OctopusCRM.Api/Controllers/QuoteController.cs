using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

[ApiController]
[Route("api/quote")]
[Authorize]
public class QuoteController(
    QuoteService quoteService,
    PricingService pricingService,
    IHttpClientFactory httpFactory,
    IConfiguration config,
    ILogger<QuoteController> logger) : ControllerBase
{
    private long GetCurrentUserId() =>
        long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> GetList(
        [FromQuery] long? customerId, [FromQuery] long? inquiryId,
        [FromQuery] string? status, [FromQuery] string? keyword,
        [FromQuery] long? rootQuoteId, [FromQuery] bool onlyCurrent = false,
        [FromQuery] int page = 1, [FromQuery] int size = 20)
    {
        // 兼容前端旧参数名 pageNum/pageSize
        var p = Request.Query.ContainsKey("pageNum") && int.TryParse(Request.Query["pageNum"], out var pn) ? pn : page;
        var s = Request.Query.ContainsKey("pageSize") && int.TryParse(Request.Query["pageSize"], out var ps) ? ps : size;
        var (rows, total) = await quoteService.GetListAsync(
            customerId, inquiryId, status, keyword, rootQuoteId, onlyCurrent, p, s);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var quote = await quoteService.GetByIdAsync(id);
        if (quote == null) return Ok(new { code = 404, msg = "报价单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = quote });
    }

    [HttpGet("{id:long}/versions")]
    public async Task<IActionResult> GetVersions(long id) =>
        Ok(new { code = 200, msg = "ok", data = await quoteService.GetVersionsAsync(id) });

    [HttpGet("{id:long}/status-log")]
    public async Task<IActionResult> GetStatusLog(long id) =>
        Ok(new { code = 200, msg = "ok", data = await quoteService.GetStatusLogsAsync(id) });

    [HttpGet("{id:long}/approval-log")]
    public async Task<IActionResult> GetApprovalLog(long id) =>
        Ok(new { code = 200, msg = "ok", data = await quoteService.GetApprovalLogsAsync(id) });

    [HttpGet("{id:long}/precheck")]
    public async Task<IActionResult> Precheck(long id) =>
        Ok(new { code = 200, msg = "ok", data = await quoteService.PrecheckAsync(id) });

    [HttpPost]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Create([FromBody] CreateQuoteRequest req)
    {
        var quote = await quoteService.CreateAsync(
            req.InquiryId, req.CustomerId, req.Currency, req.ValidUntil,
            req.ExpectedDelivery, req.Terms, req.Remark, GetCurrentUserId(),
            req.PriceListId, req.FromInquiry ?? true);
        return Ok(new { code = 200, msg = "创建成功", data = quote });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateQuoteRequest req)
    {
        var error = await quoteService.UpdateAsync(
            id, req.Currency, req.ValidUntil, req.ExpectedDelivery, req.Terms, req.Remark);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = (object?)null });
    }

    [HttpDelete("{id:long}")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var error = await quoteService.DeleteAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "删除成功", data = (object?)null });
    }

    [HttpPost("{id:long}/item")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> AddItem(long id, [FromBody] CreateQuoteItemRequest req)
    {
        var result = await quoteService.AddItemAsync(
            id, req.ProductName, req.Quantity, req.UnitPrice,
            req.Spec, req.Unit, req.PlmProductId, req.Remark, req.SkuCode);
        if (result == null) return Ok(new { code = 400, msg = "仅草稿状态可添加明细", data = (object?)null });
        return Ok(new { code = 200, msg = "添加成功", data = new
        {
            item = result.Value.Item,
            possibleDuplicate = result.Value.PossibleDuplicate,
            warning = result.Value.PossibleDuplicate ? "检测到相同产品，请人工确认是否重复计算" : null,
        } });
    }

    [HttpPost("{id:long}/items/from-quote")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> AddItemsFromQuote(long id, [FromBody] SourceQuoteRequest req)
    {
        var error = await quoteService.AddItemsFromSourceAsync(id, req.SourceQuoteId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "产品已获取（未自动查重，请人工确认）", data = (object?)null });
    }

    [HttpPut("item/{itemId:long}")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> UpdateItem(long itemId, [FromBody] UpdateQuoteItemRequest req)
    {
        var error = await quoteService.UpdateItemAsync(
            itemId, req.ProductName, req.Quantity, req.UnitPrice,
            req.Spec, req.Unit, req.Remark, req.IsNonStandard);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = (object?)null });
    }

    [HttpDelete("item/{itemId:long}")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> DeleteItem(long itemId)
    {
        var error = await quoteService.DeleteItemAsync(itemId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "删除成功", data = (object?)null });
    }

    // ── P1 取价 ──────────────────────────────────────────────────

    [HttpPost("{id:long}/price")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> ApplyPrice(long id, [FromBody] ApplyPriceRequest? req)
    {
        var result = await pricingService.ApplyPriceAsync(id, req?.PriceListId);
        return Ok(new { code = 200, msg = "取价完成", data = result });
    }

    // ── 生命周期 ──────────────────────────────────────────────────

    /// <summary>激活：规则内自动通过；规则外提交 OA 审批（真实发起，返回审批 ID）。</summary>
    [HttpPost("{id:long}/activate")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Activate(long id)
    {
        var (activated, pending, error) = await quoteService.ActivateAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });

        if (pending)
        {
            var evaluation = await quoteService.EvaluateApprovalAsync(id);
            var oaId = await SubmitToOaAsync(id, evaluation);
            var quote = await quoteService.GetByIdAsync(id);
            return Ok(new
            {
                code = 200,
                msg = "已提交审批，等待审批通过后自动激活",
                data = new { activated = false, pendingApproval = true, oaApprovalId = oaId, approverRole = evaluation.ApproverRole },
            });
        }
        return Ok(new { code = 200, msg = "报价已激活", data = new { activated = true, pendingApproval = false } });
    }

    [HttpPost("{id:long}/revise")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Revise(long id)
    {
        var (revised, error) = await quoteService.ReviseAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = $"已生成 R{revised!.RevisionNo} 修订版", data = revised });
    }

    [HttpPost("{id:long}/close")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Close(long id, [FromBody] CloseQuoteRequest req)
    {
        var error = await quoteService.CloseAsync(id, req.Reason);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "报价已关闭", data = (object?)null });
    }

    // ── 旧端点兼容 ────────────────────────────────────────────────

    [HttpPut("{id:long}/submit")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Submit(long id)
    {
        // 旧端点保持旧语义：draft -> pending_approval，供历史调用方/测试使用
        var (oaId, error) = await quoteService.SubmitAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已提交审批", data = new { oaApprovalId = oaId } });
    }

    [HttpPut("{id:long}/confirm")]
    [RequirePermission(CrmPermissions.QuoteManage)]
    public async Task<IActionResult> Confirm(long id)
    {
        var error = await quoteService.ConfirmAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "报价已确认", data = (object?)null });
    }

    /// <summary>调用 OA 发起真实审批；OA 不可达时记录警告并降级为本地待审批。</summary>
    private async Task<long> SubmitToOaAsync(long quoteId, QuoteApprovalEvaluation evaluation)
    {
        var baseUrl = config["Webhooks:OaBaseUrl"];
        var templateId = config["Webhooks:QuoteApprovalTemplateId"];
        if (string.IsNullOrWhiteSpace(baseUrl) || !long.TryParse(templateId, out var tid))
        {
            logger.LogWarning("[quote] OA 审批未配置（OaBaseUrl/QuoteApprovalTemplateId），报价 {QuoteId} 停留在本地待审批", quoteId);
            return quoteId + 100000L;
        }
        try
        {
            var client = httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(5);
            var body = System.Text.Json.JsonSerializer.Serialize(new
            {
                templateId = tid,
                title = $"报价审批 R{quoteId}",
                formData = new { quoteId, matchedRules = evaluation.MatchedRules, approverRole = evaluation.ApproverRole },
            });
            var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/approval/submit")
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            };
            var authHeader = Request.Headers.Authorization.ToString();
            if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", authHeader[7..]);
            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("[quote] OA 审批提交返回 HTTP {Status}", (int)resp.StatusCode);
                return quoteId + 100000L;
            }
            var json = await resp.Content.ReadAsStringAsync();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var oaId = doc.RootElement.GetProperty("data").GetProperty("approvalId").GetInt64();
            return oaId;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[quote] OA 审批不可达，报价 {QuoteId} 停留在本地待审批", quoteId);
            return quoteId + 100000L;
        }
    }
}

public record CreateQuoteRequest(
    long InquiryId, long CustomerId, string? Currency, DateTime? ValidUntil,
    DateTime? ExpectedDelivery, string? Terms, string? Remark,
    long? PriceListId = null, bool? FromInquiry = true);

public record UpdateQuoteRequest(
    string? Currency, DateTime? ValidUntil, DateTime? ExpectedDelivery,
    string? Terms, string? Remark);

public record CreateQuoteItemRequest(
    string ProductName, decimal Quantity, decimal UnitPrice,
    string? Spec, string? Unit, long? PlmProductId, string? Remark, string? SkuCode = null);

public record UpdateQuoteItemRequest(
    string? ProductName, decimal? Quantity, decimal? UnitPrice,
    string? Spec, string? Unit, string? Remark, bool? IsNonStandard = null);

public record SourceQuoteRequest(long SourceQuoteId);
public record ApplyPriceRequest(long? PriceListId = null);
public record CloseQuoteRequest(string Reason);

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Linking;
using OctopusCRM.Api.Filters;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

[ApiController]
[Route("api/contract")]
[Authorize]
public class ContractController(ContractService contractService, CrmDbContext db, PortalIdentityService portalIdentity,
    PlmProductService plmProducts, ContractPricingService pricingService,
    IHttpClientFactory httpFactory, IConfiguration config) : ControllerBase
{
    private long GetCurrentUserId() =>
        long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> GetList(
        [FromQuery] long? customerId, [FromQuery] string? status,
        [FromQuery] int page = 1, [FromQuery] int size = 20)
    {
        // P16 行级过滤：门户客户强制只看本人，忽略前端传入的 customerId（防越权）
        var boundId = await portalIdentity.GetCustomerIdAsync(GetCurrentUserId());
        if (boundId.HasValue) customerId = boundId.Value;

        var (rows, total) = await contractService.GetListAsync(customerId, status, page, size);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var contract = await contractService.GetByIdAsync(id);
        if (contract == null) return Ok(new { code = 404, msg = "合同不存在", data = (object?)null });

        var boundId = await portalIdentity.GetCustomerIdAsync(GetCurrentUserId());
        if (boundId.HasValue && contract.CustomerId != boundId.Value)
            return Ok(new { code = 404, msg = "合同不存在", data = (object?)null });

        return Ok(new { code = 200, msg = "ok", data = contract });
    }

    /// <summary>
    /// 合同明细聚合 PLM 商品主数据：一次批量拉取合同所有明细对应的商品，
    /// 返回明细快照 + 商品详情 + 跳转链接；PLM 不可达时降级为只有本地快照。
    /// </summary>
    [HttpGet("{id:long}/plm-products")]
    public async Task<IActionResult> GetPlmProducts(long id)
    {
        var contract = await contractService.GetByIdAsync(id);
        if (contract == null) return Ok(new { code = 404, msg = "合同不存在", data = (object?)null });

        var boundId = await portalIdentity.GetCustomerIdAsync(GetCurrentUserId());
        if (boundId.HasValue && contract.CustomerId != boundId.Value)
            return Ok(new { code = 404, msg = "合同不存在", data = (object?)null });

        var ids = contract.Items.Where(x => x.PlmProductId.HasValue)
            .Select(x => x.PlmProductId!.Value).Distinct().Take(200).ToList();
        var products = await plmProducts.GetBatchAsync(ids);
        var byId = products.ToDictionary(x => x.ProductId);

        var items = contract.Items.Select(x => new
        {
            x.ItemId,
            x.PlmProductId,
            x.ProductName,
            x.Quantity,
            x.Unit,
            x.UnitPrice,
            x.Amount,
            product = x.PlmProductId.HasValue && byId.TryGetValue(x.PlmProductId.Value, out var p) ? p : null,
            links = x.PlmProductId.HasValue
                ? new[] { new RelatedLink("PLM", "product", x.PlmProductId.Value.ToString(),
                    byId.TryGetValue(x.PlmProductId.Value, out var pp) ? pp.ProductName : x.ProductName,
                    SystemUrls.Product(x.PlmProductId.Value)) }
                : Array.Empty<RelatedLink>(),
        }).ToList();

        var links = new List<RelatedLink>
        {
            new("CRM", "contract", contract.ContractId.ToString(), contract.Title,
                $"{SystemUrls.Crm}/contract?id={contract.ContractId}"),
        };

        var data = new
        {
            contractId = contract.ContractId,
            contractCode = contract.ContractCode,
            title = contract.Title,
            totalAmount = contract.TotalAmount,
            items,
            plmAvailable = products.Count > 0,
            links,
        };
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("创建合同")]
    public async Task<IActionResult> Create([FromBody] CreateContractRequest req)
    {
        var (contract, error) = await contractService.CreateFromQuoteAsync(
            req.QuoteId, req.Title, req.DeliveryDate, req.SignDate,
            req.FileUrl, req.Remark, GetCurrentUserId());
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "创建成功", data = contract });
    }

    // ── P3 定价锁定与解锁 ────────────────────────────────────────

    [HttpPut("{id:long}/items/{itemId:long}/price")]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("合同明细改价/解锁")]
    public async Task<IActionResult> UpdateItemPrice(long id, long itemId, [FromBody] ContractPriceRequest req)
    {
        var error = await pricingService.UpdateItemAsync(itemId, req.Quantity, req.UnitPrice, req.Reason);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已更新" + (req.UnitPrice.HasValue ? "（已记录解锁留痕）" : ""), data = (object?)null });
    }

    [HttpGet("{id:long}/unlock-logs")]
    public async Task<IActionResult> GetUnlockLogs(long id) =>
        Ok(new { code = 200, msg = "ok", data = await pricingService.GetUnlockLogsAsync(id) });

    /// <summary>P3 报价转 OMS 订单：使用报价价格快照，默认锁定定价。</summary>
    [HttpPost("{id:long}/push-oms")]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("合同下推OMS订单")]
    public async Task<IActionResult> PushToOms(long id, [FromBody] PushOmsRequest req)
    {
        var contract = await contractService.GetByIdAsync(id);
        if (contract == null) return Ok(new { code = 404, msg = "合同不存在", data = (object?)null });
        if (contract.Items.Count == 0) return Ok(new { code = 400, msg = "合同明细为空", data = (object?)null });

        var baseUrl = config["Webhooks:OmsBaseUrl"];
        var secret = config["InternalApi:SharedSecret"] ?? "retail-internal-secret-dev";
        if (string.IsNullOrWhiteSpace(baseUrl))
            return Ok(new { code = 400, msg = "OMS 未配置（Webhooks:OmsBaseUrl）", data = (object?)null });

        var payload = new
        {
            shopId = req.ShopId,
            externalOrderNo = $"CRM-CON-{contract.ContractId}",
            customerName = req.CustomerName,
            customerPhone = req.CustomerPhone,
            shipAddress = req.ShipAddress,
            orderDate = DateTime.UtcNow,
            createdBy = GetCurrentUserId(),
            items = contract.Items.Select(x => new
            {
                channelSkuCode = req.SkuMapping.TryGetValue(x.ItemId.ToString(), out var sku) && !string.IsNullOrWhiteSpace(sku)
                    ? sku : x.ProductName,
                productName = x.ProductName,
                spec = (string?)null,
                quantity = x.Quantity,
                unitPrice = x.UnitPrice,
            }).ToList(),
        };
        try
        {
            var client = httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(5);
            var body = System.Text.Json.JsonSerializer.Serialize(payload);
            var httpReq = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/internal/quote-order")
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            };
            httpReq.Headers.Add("X-Internal-Secret", secret);
            using var resp = await client.SendAsync(httpReq);
            var json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                return Ok(new { code = 502, msg = $"OMS 返回 HTTP {(int)resp.StatusCode}", data = json });
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var resultCode = doc.RootElement.GetProperty("code").GetInt32();
            if (resultCode != 200)
                return Ok(new { code = resultCode, msg = doc.RootElement.GetProperty("msg").GetString(), data = (object?)null });
            var data = doc.RootElement.GetProperty("data");
            return Ok(new { code = 200, msg = "已下推 OMS 订单", data = new
            {
                orderId = data.GetProperty("orderId").GetInt64(),
                orderNo = data.GetProperty("orderNo").GetString(),
            } });
        }
        catch (Exception ex)
        {
            return Ok(new { code = 502, msg = "OMS 下推失败：" + ex.Message, data = (object?)null });
        }
    }

    [HttpPut("{id:long}")]
    [RequirePermission(CrmPermissions.ContractManage)]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateContractRequest req)
    {
        var error = await contractService.UpdateAsync(id, req.Title, req.DeliveryDate, req.Remark);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = (object?)null });
    }

    [HttpPut("{id:long}/submit")]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("提交合同审批")]
    public async Task<IActionResult> Submit(long id)
    {
        var (approvalId, error) = await contractService.SubmitAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已提交审批", data = new { oaApprovalId = approvalId } });
    }

    [HttpPut("{id:long}/execute")]
    [RequirePermission(CrmPermissions.ContractManage)]
    public async Task<IActionResult> Execute(long id)
    {
        var error = await contractService.ExecuteAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "合同已激活", data = (object?)null });
    }

    [HttpPut("{id:long}/ship")]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("合同发货")]
    public async Task<IActionResult> Ship(long id, [FromBody] ShipContractRequest req)
    {
        var error = await contractService.ShipAsync(id, req.TrackingNumber, req.ActualDeliveryDate);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "发货成功", data = (object?)null });
    }

    [HttpPut("{id:long}/complete")]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("完成合同")]
    public async Task<IActionResult> Complete(long id)
    {
        var error = await contractService.CompleteAsync(id);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "合同已完成", data = (object?)null });
    }

    [HttpPut("{id:long}/terminate")]
    [RequirePermission(CrmPermissions.ContractManage)]
    [OperationLog("终止合同")]
    public async Task<IActionResult> Terminate(long id, [FromBody] TerminateContractRequest req)
    {
        var error = await contractService.TerminateAsync(id, req.Reason);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "合同已终止", data = (object?)null });
    }

    [HttpPost("{id:long}/payment")]
    [RequirePermission(CrmPermissions.PaymentManage)]
    [OperationLog("添加回款")]
    public async Task<IActionResult> AddPayment(long id, [FromBody] CreatePaymentRequest req)
    {
        var contract = await db.Contracts.FindAsync(id);
        if (contract == null) return Ok(new { code = 404, msg = "合同不存在", data = (object?)null });

        var payment = new CrmPayment
        {
            ContractId = id,
            Amount = req.Amount,
            PaymentMethod = req.PaymentMethod,
            PaymentDate = req.PaymentDate,
            BankReference = req.BankReference,
            Remark = req.Remark,
            Status = "pending",
            CreatedBy = GetCurrentUserId(),
            CreatedAt = DateTime.UtcNow
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "回款记录已创建", data = payment });
    }
}

[ApiController]
[Route("api/payment")]
[Authorize]
public class PaymentController(CrmDbContext db, Services.WebhookSender webhook) : ControllerBase
{
    [HttpPut("{paymentId:long}/submit")]
    [RequirePermission(CrmPermissions.PaymentManage)]
    public async Task<IActionResult> Submit(long paymentId)
    {
        var payment = await db.Payments.FindAsync(paymentId);
        if (payment == null) return Ok(new { code = 404, msg = "回款记录不存在", data = (object?)null });
        if (payment.Status != "pending") return Ok(new { code = 400, msg = "仅待确认状态可提交审批", data = (object?)null });

        payment.Status = "pending_approval";
        payment.OaApprovalId = 99997L; // mock
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "已提交审批", data = new { oaApprovalId = payment.OaApprovalId } });
    }

    [HttpPut("{paymentId:long}/confirm")]
    [RequirePermission(CrmPermissions.PaymentManage)]
    public async Task<IActionResult> Confirm(long paymentId)
    {
        var payment = await db.Payments.FindAsync(paymentId);
        if (payment == null) return Ok(new { code = 404, msg = "回款记录不存在", data = (object?)null });
        if (payment.Status != "pending" && payment.Status != "pending_approval")
            return Ok(new { code = 400, msg = "无法确认当前状态的回款", data = (object?)null });

        payment.Status = "confirmed";
        await db.SaveChangesAsync();

        // Q3-① 回款确认 → 通知 FIN 自动核销应收（收款凭证由 FIN 侧生成，AR 收齐后自动结清）
        webhook.PostToFin("/api/webhook/crm/payment-received", new
        {
            crmContractId = payment.ContractId,
            crmPaymentId = payment.PaymentId,
            amount = payment.Amount,
            paymentMethod = payment.PaymentMethod,
            bankReference = payment.BankReference,
        });

        return Ok(new { code = 200, msg = "回款已确认", data = (object?)null });
    }
}

public record CreateContractRequest(
    long QuoteId,
    string Title,
    DateTime? DeliveryDate,
    DateTime? SignDate,
    string? FileUrl,
    string? Remark);

public record UpdateContractRequest(
    string? Title,
    DateTime? DeliveryDate,
    string? Remark);

public record ShipContractRequest(
    string? TrackingNumber,
    DateTime? ActualDeliveryDate);

public record TerminateContractRequest(string? Reason);

public record ContractPriceRequest(decimal? Quantity, decimal? UnitPrice, string? Reason);

public record PushOmsRequest(
    long ShopId, string? CustomerName, string? CustomerPhone, string? ShipAddress,
    Dictionary<string, string> SkuMapping);

public record CreatePaymentRequest(
    decimal Amount,
    string? PaymentMethod,
    DateTime? PaymentDate,
    string? BankReference,
    string? Remark);

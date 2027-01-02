using System.Globalization;
using System.Text.Json;
using OctopusCommon.Security;

namespace OctopusCRM.Api.Services;

// ── 销售流程看板 DTO（CRM 自有类型，不直接依赖其它系统程序集）──────────────

public sealed record SalesWorkbenchShortage(
    string MaterialCode, string MaterialName, string Unit, decimal Required, decimal Available, decimal Shortage);

public sealed record SalesWorkbenchKitting(
    bool Ok, decimal Rate, bool Complete, int SatisfiedLines, int TotalLines,
    IReadOnlyList<SalesWorkbenchShortage> Shortages, string? Error);

public sealed record SalesWorkbenchWorkOrder(
    string WorkOrderCode, string WorkshopName, string Status,
    decimal PlannedQty, decimal CompletedQty,
    DateTime? PlannedStart, DateTime? PlannedEnd, DateTime? ActualStart, DateTime? ActualEnd);

public sealed record SalesWorkbenchSchedule(
    bool Ok, bool HasSchedule, DateTime? EarliestStart, DateTime? LatestEnd,
    string? TimelineStatus, int WorkOrderCount,
    IReadOnlyList<SalesWorkbenchWorkOrder> WorkOrders, string? Error);

public sealed record SalesWorkbenchOutbound(
    bool Ok, string? OutboundCode, string? Status, DateTime? ShippedAt, string? Error);

// ── 货款动向（YE-31，FIN 内部接口聚合）────────────────────────────────

public sealed record SalesWorkbenchDeposit(
    string ReceiptNo, string InvoiceNo, string CustomerName, decimal Amount, DateTime ReceiptDate);

public sealed record SalesWorkbenchSettledInvoice(
    string InvoiceNo, string CustomerName, decimal Amount, DateTime SettledAt);

public sealed record SalesWorkbenchOpenInvoice(
    string InvoiceNo, string CustomerName, decimal Amount, decimal ReceivedAmount,
    decimal Outstanding, DateTime DueDate, string Status);

public sealed record SalesWorkbenchWindow(
    string Key, string Label, DateTime Start, DateTime End,
    decimal DealAmount, int DealCount, decimal ReceivedAmount);

/// <summary>货款动向：定金 / 已结单 / 未收余额 + 本月/本季度/半年/上年成交量与回款；Ok=false 表示 FIN 不可用已降级。</summary>
public sealed record SalesWorkbenchPayments(
    bool Ok, DateTime? AsOfDate,
    decimal DepositAmount, int DepositCount, IReadOnlyList<SalesWorkbenchDeposit> Deposits,
    decimal SettledAmount, int SettledCount, IReadOnlyList<SalesWorkbenchSettledInvoice> SettledInvoices,
    decimal OutstandingAmount, int OutstandingCount, IReadOnlyList<SalesWorkbenchOpenInvoice> OpenInvoices,
    IReadOnlyList<SalesWorkbenchWindow> Windows, string? Error)
{
    public static SalesWorkbenchPayments Down(string error) =>
        new(false, null, 0m, 0, [], 0m, 0, [], 0m, 0, [], [], error);
}

/// <summary>流程阶段：state = done（已完成）/ active（进行中）/ pending（待开始）/ error（异常）/ warn（不可用）</summary>
public sealed record SalesWorkbenchStage(string Key, string Label, string State, string Text);

public sealed record SalesWorkbenchLink(string System, string Label, string Url);

public sealed record SalesWorkbenchAnomaly(
    string Code, string Level, string Message, string System, string? LinkLabel, string? LinkUrl);

public sealed record SalesWorkbenchLine(
    string SkuCode, string ProductName, decimal Quantity,
    SalesWorkbenchKitting Kitting, SalesWorkbenchSchedule Schedule);

public sealed record SalesWorkbenchOrder(
    long OrderId, string OrderNo, string ExternalOrderNo, string CustomerName, string Status,
    DateTime OrderDate, decimal TotalAmount, decimal PaidAmount, string Currency,
    SalesWorkbenchOutbound Outbound, IReadOnlyList<SalesWorkbenchLine> Lines,
    IReadOnlyList<SalesWorkbenchStage> Stages, IReadOnlyList<SalesWorkbenchAnomaly> Anomalies,
    IReadOnlyList<SalesWorkbenchLink> Links);

public sealed record SalesWorkbenchSummary(
    int OrderCount, int KitCompleteCount, int ScheduledCount, int AnomalyCount, int DegradedCount, decimal TotalAmount);

public sealed record SalesWorkbenchView(
    DateTime GeneratedAt, bool ScopeAll, long ScopeUserId, string? OrdersError,
    IReadOnlyList<SalesWorkbenchOrder> Orders, SalesWorkbenchSummary Summary,
    SalesWorkbenchPayments Payments);

/// <summary>上游订单行（OMS 内部接口返回，已按 createdBy 过滤）。</summary>
public sealed record WorkbenchUpstreamOrder(
    long OrderId, string OrderNo, string ExternalOrderNo, string CustomerName, string Status,
    DateTime OrderDate, decimal TotalAmount, decimal PaidAmount, string Currency,
    IReadOnlyList<WorkbenchUpstreamItem> Items);

public sealed record WorkbenchUpstreamItem(string SkuCode, string ProductName, decimal Quantity);

/// <summary>跨系统取数抽象：OMS 订单 / WMS 齐套 / MES 排产 / WMS 出库状态；HTTP 实现带 3s 超时与降级，测试注入 fake。</summary>
public interface ISalesWorkbenchUpstream
{
    Task<(IReadOnlyList<WorkbenchUpstreamOrder> Orders, string? Error)> GetOrdersAsync(long? createdBy, CancellationToken ct = default);
    Task<SalesWorkbenchKitting> GetKittingAsync(string skuCode, decimal quantity, CancellationToken ct = default);
    Task<SalesWorkbenchSchedule> GetScheduleAsync(string skuCode, CancellationToken ct = default);
    Task<SalesWorkbenchOutbound> GetOutboundAsync(string externalOrderNo, CancellationToken ct = default);
    Task<SalesWorkbenchPayments> GetPaymentMovementAsync(long? salesRepId, CancellationToken ct = default);
}

/// <summary>HTTP 实现：全部走各系统 /api/internal/* 内部接口 + X-Internal-Secret，3s 超时，失败仅该区块降级。</summary>
public sealed class HttpSalesWorkbenchUpstream(
    IHttpClientFactory factory, IConfiguration config, IHostEnvironment env,
    ILogger<HttpSalesWorkbenchUpstream> logger) : ISalesWorkbenchUpstream
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private string? Secret => InternalApiSecret.Resolve(config, env);

    public async Task<(IReadOnlyList<WorkbenchUpstreamOrder> Orders, string? Error)> GetOrdersAsync(
        long? createdBy, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:OmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return ([], "未配置 OMS 地址");
        if (Secret is null) return ([], "内部接口未配置密钥");
        try
        {
            var scope = createdBy.HasValue ? $"&createdBy={createdBy.Value}" : "";
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/orders?_=1{scope}";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("X-Internal-Secret", Secret);
            using var resp = await factory.CreateClient().SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return ([], $"OMS HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var c) || c.GetInt32() != 200 || !root.TryGetProperty("data", out var arr))
                return ([], "OMS 返回异常");

            var result = new List<WorkbenchUpstreamOrder>();
            foreach (var o in arr.EnumerateArray())
            {
                var items = new List<WorkbenchUpstreamItem>();
                if (o.TryGetProperty("items", out var its) && its.ValueKind == JsonValueKind.Array)
                    foreach (var it in its.EnumerateArray())
                        items.Add(new WorkbenchUpstreamItem(
                            Str(it, "skuCode"), Str(it, "productName"), Dec(it, "quantity")));
                result.Add(new WorkbenchUpstreamOrder(
                    Long(o, "orderId"), Str(o, "orderNo"), Str(o, "externalOrderNo"), Str(o, "customerName"),
                    Str(o, "status"), Date(o, "orderDate") ?? DateTime.MinValue,
                    Dec(o, "totalAmount"), Dec(o, "paidAmount"), Str(o, "currency"), items));
            }
            return (result, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("[sales-workbench] OMS 订单取数超时");
            return ([], TimeoutError("OMS"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[sales-workbench] OMS 订单取数失败");
            return ([], ex.Message);
        }
    }

    public async Task<SalesWorkbenchKitting> GetKittingAsync(string skuCode, decimal quantity, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return KittingDown("未配置 WMS 地址");
        if (Secret is null) return KittingDown("内部接口未配置密钥");
        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/kitting"
                      + $"?skuCode={Uri.EscapeDataString(skuCode)}&quantity={quantity.ToString(CultureInfo.InvariantCulture)}";
            var data = await GetDataAsync(url, ct);
            if (data is null) return KittingDown("WMS 返回异常");
            var d = data.Value;
            var shortages = new List<SalesWorkbenchShortage>();
            if (d.TryGetProperty("shortages", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var s in arr.EnumerateArray())
                    shortages.Add(new SalesWorkbenchShortage(
                        Str(s, "materialCode"), Str(s, "materialName"), Str(s, "unit"),
                        Dec(s, "required"), Dec(s, "available"), Dec(s, "shortage")));
            return new SalesWorkbenchKitting(true, Dec(d, "rate"), Bool(d, "complete"),
                Int(d, "satisfiedLines"), Int(d, "totalLines"), shortages, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("[sales-workbench] WMS 齐套取数超时 sku={Sku}", skuCode);
            return KittingDown(TimeoutError("WMS"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[sales-workbench] WMS 齐套取数失败 sku={Sku}", skuCode);
            return KittingDown(ex.Message);
        }
    }

    public async Task<SalesWorkbenchSchedule> GetScheduleAsync(string skuCode, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:MesBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return ScheduleDown("未配置 MES 地址");
        if (Secret is null) return ScheduleDown("内部接口未配置密钥");
        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/production-schedule?skuCode={Uri.EscapeDataString(skuCode)}";
            var data = await GetDataAsync(url, ct);
            if (data is null) return ScheduleDown("MES 返回异常");
            var d = data.Value;
            var orders = new List<SalesWorkbenchWorkOrder>();
            if (d.TryGetProperty("orders", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var w in arr.EnumerateArray())
                    orders.Add(new SalesWorkbenchWorkOrder(
                        Str(w, "workOrderCode"), Str(w, "workshopName"), Str(w, "status"),
                        Dec(w, "plannedQty"), Dec(w, "completedQty"),
                        Date(w, "plannedStart"), Date(w, "plannedEnd"), Date(w, "actualStart"), Date(w, "actualEnd")));
            return new SalesWorkbenchSchedule(true, Bool(d, "hasSchedule"),
                Date(d, "earliestStart"), Date(d, "latestEnd"), StrOrNull(d, "timelineStatus"),
                Int(d, "workOrderCount"), orders, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("[sales-workbench] MES 排产取数超时 sku={Sku}", skuCode);
            return ScheduleDown(TimeoutError("MES"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[sales-workbench] MES 排产取数失败 sku={Sku}", skuCode);
            return ScheduleDown(ex.Message);
        }
    }

    public async Task<SalesWorkbenchOutbound> GetOutboundAsync(string externalOrderNo, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return new(false, null, null, null, "未配置 WMS 地址");
        if (Secret is null) return new(false, null, null, null, "内部接口未配置密钥");
        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/outbound-status?externalOrderNo={Uri.EscapeDataString(externalOrderNo)}";
            var data = await GetDataAsync(url, ct);
            if (data is null) return new(true, null, null, null, null); // 无出库单
            var d = data.Value;
            return new SalesWorkbenchOutbound(true, StrOrNull(d, "outboundCode"), StrOrNull(d, "status"),
                Date(d, "shippedAt"), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("[sales-workbench] WMS 出库状态取数超时 order={Order}", externalOrderNo);
            return new(false, null, null, null, TimeoutError("WMS"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[sales-workbench] WMS 出库状态取数失败 order={Order}", externalOrderNo);
            return new(false, null, null, null, ex.Message);
        }
    }

    public async Task<SalesWorkbenchPayments> GetPaymentMovementAsync(long? salesRepId, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:FinBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return SalesWorkbenchPayments.Down("未配置 FIN 地址");
        if (Secret is null) return SalesWorkbenchPayments.Down("内部接口未配置密钥");
        try
        {
            var url = $"{baseUrl.TrimEnd('/')}/api/internal/payment-movement?salesRepId={salesRepId ?? 0}";
            var data = await GetDataAsync(url, ct);
            if (data is null) return SalesWorkbenchPayments.Down("FIN 返回异常");
            var d = data.Value;

            var deposits = new List<SalesWorkbenchDeposit>();
            if (d.TryGetProperty("deposits", out var dArr) && dArr.ValueKind == JsonValueKind.Array)
                foreach (var x in dArr.EnumerateArray())
                    deposits.Add(new SalesWorkbenchDeposit(
                        Str(x, "receiptNo"), Str(x, "invoiceNo"), Str(x, "customerName"),
                        Dec(x, "amount"), Date(x, "receiptDate") ?? DateTime.MinValue));

            var settled = new List<SalesWorkbenchSettledInvoice>();
            if (d.TryGetProperty("settled", out var sArr) && sArr.ValueKind == JsonValueKind.Array)
                foreach (var x in sArr.EnumerateArray())
                    settled.Add(new SalesWorkbenchSettledInvoice(
                        Str(x, "invoiceNo"), Str(x, "customerName"),
                        Dec(x, "amount"), Date(x, "settledAt") ?? DateTime.MinValue));

            var open = new List<SalesWorkbenchOpenInvoice>();
            if (d.TryGetProperty("outstanding", out var oArr) && oArr.ValueKind == JsonValueKind.Array)
                foreach (var x in oArr.EnumerateArray())
                    open.Add(new SalesWorkbenchOpenInvoice(
                        Str(x, "invoiceNo"), Str(x, "customerName"), Dec(x, "amount"), Dec(x, "receivedAmount"),
                        Dec(x, "outstanding"), Date(x, "dueDate") ?? DateTime.MinValue, Str(x, "status")));

            var windows = new List<SalesWorkbenchWindow>();
            if (d.TryGetProperty("windows", out var wArr) && wArr.ValueKind == JsonValueKind.Array)
                foreach (var w in wArr.EnumerateArray())
                    windows.Add(new SalesWorkbenchWindow(
                        Str(w, "key"), Str(w, "label"),
                        Date(w, "start") ?? DateTime.MinValue, Date(w, "end") ?? DateTime.MinValue,
                        Dec(w, "dealAmount"), Int(w, "dealCount"), Dec(w, "receivedAmount")));

            return new SalesWorkbenchPayments(true, Date(d, "asOfDate"),
                Dec(d, "depositAmount"), Int(d, "depositCount"), deposits,
                Dec(d, "settledAmount"), Int(d, "settledCount"), settled,
                Dec(d, "outstandingAmount"), Int(d, "outstandingCount"), open,
                windows, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("[sales-workbench] FIN 货款动向取数超时");
            return SalesWorkbenchPayments.Down(TimeoutError("FIN"));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[sales-workbench] FIN 货款动向取数失败");
            return SalesWorkbenchPayments.Down(ex.Message);
        }
    }

    private async Task<JsonElement?> GetDataAsync(string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("X-Internal-Secret", Secret);
        using var resp = await factory.CreateClient().SendAsync(req, cts.Token);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        var root = doc.RootElement;
        if (!root.TryGetProperty("code", out var c) || c.GetInt32() != 200) return null;
        if (!root.TryGetProperty("data", out var data) || data.ValueKind == JsonValueKind.Null) return null;
        return data.Clone();
    }

    private static string TimeoutError(string system) =>
        $"{system} 请求超时（{(int)Timeout.TotalSeconds} 秒），请确认 {system} 后端服务已启动";

    private static SalesWorkbenchKitting KittingDown(string err) => new(false, 0m, false, 0, 0, [], err);
    private static SalesWorkbenchSchedule ScheduleDown(string err) => new(false, false, null, null, null, 0, [], err);

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string? StrOrNull(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static decimal Dec(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetDecimal(out var d) ? d : 0m;
    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetInt64(out var l) ? l : 0L;
    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;
    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False && v.GetBoolean();
    private static DateTime? Date(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;
}

/// <summary>
/// 销售流程看板聚合（YE-30）：李四等业务员一屏看全「订单 → 物料齐套 → 排产 → 生产 → 出库」，
/// 异常带跳转链接到对应系统页面。权限在调用方（Controller）按当前用户决定 createdBy 范围：
/// 管理员不传（全量），业务员传本人 UMC UserId（OMS CreatedBy 过滤），工作台不二次提权。
/// </summary>
public class SalesWorkbenchService(ISalesWorkbenchUpstream upstream, IConfiguration config)
{
    public async Task<SalesWorkbenchView> BuildAsync(long? createdBy, CancellationToken ct = default)
    {
        var paymentsTask = upstream.GetPaymentMovementAsync(createdBy, ct);
        var (orders, ordersError) = await upstream.GetOrdersAsync(createdBy, ct);
        var wmsWeb = WebUrl("WebLinks:WmsWebUrl");
        var mesWeb = WebUrl("WebLinks:MesWebUrl");
        var omsWeb = WebUrl("WebLinks:OmsWebUrl");

        var views = new List<SalesWorkbenchOrder>();
        foreach (var o in orders)
        {
            var lines = new List<SalesWorkbenchLine>();
            // 演示订单为单行或两行；逐行并行取齐套 + 排产
            foreach (var item in o.Items)
            {
                var kittingTask = upstream.GetKittingAsync(item.SkuCode, item.Quantity, ct);
                var scheduleTask = upstream.GetScheduleAsync(item.SkuCode, ct);
                await Task.WhenAll(kittingTask, scheduleTask);
                lines.Add(new SalesWorkbenchLine(item.SkuCode, item.ProductName, item.Quantity,
                    await kittingTask, await scheduleTask));
            }
            var outbound = await upstream.GetOutboundAsync(o.ExternalOrderNo, ct);

            var anomalies = new List<SalesWorkbenchAnomaly>();
            var first = lines.FirstOrDefault();
            var sku = first?.SkuCode ?? "";
            var kitting = first?.Kitting;
            var schedule = first?.Schedule;

            // ── 异常 / 降级检测（每条都带跳转链接）────────────────────
            if (kitting is { Ok: false })
                anomalies.Add(new("kitting_down", "warn", $"WMS 齐套数据不可用：{kitting.Error}", "WMS",
                    "去 WMS 库存页", Link(wmsWeb, $"/inventory?keyword={Uri.EscapeDataString(sku)}")));
            else if (kitting is { Ok: true, TotalLines: 0 })
                anomalies.Add(new("no_bom", "warn", $"该 SKU 未定义 BOM，无法校验物料齐套：{sku}", "WMS",
                    "去 WMS 查库存", Link(wmsWeb, $"/inventory?keyword={Uri.EscapeDataString(sku)}")));
            else if (kitting is { Complete: false })
            {
                var codes = string.Join("、", kitting.Shortages.Select(s => $"{s.MaterialCode} 缺 {s.Shortage:0.##}"));
                var firstMat = kitting.Shortages.FirstOrDefault()?.MaterialCode ?? sku;
                anomalies.Add(new("shortage", "error", $"物料缺料（齐套率 {kitting.Rate:P0}）：{codes}", "WMS",
                    "去 WMS 查库存", Link(wmsWeb, $"/inventory?keyword={Uri.EscapeDataString(firstMat)}")));
            }

            if (schedule is { Ok: false })
                anomalies.Add(new("schedule_down", "warn", $"MES 排产数据不可用：{schedule.Error}", "MES",
                    "去 MES 工单页", Link(mesWeb, $"/workorder?keyword={Uri.EscapeDataString(sku)}")));
            else if (schedule is { HasSchedule: false })
                anomalies.Add(new("not_scheduled", "error", $"未排产：{sku} 没有已排产工单", "MES",
                    "去 MES 排查看板", Link(mesWeb, "/scheduling")));

            if (!outbound.Ok)
                anomalies.Add(new("outbound_down", "warn", $"WMS 出库状态不可用：{outbound.Error}", "WMS",
                    "去 WMS 出库页", Link(wmsWeb, "/outbound")));
            else if (outbound.Status is null)
                anomalies.Add(new("no_outbound", "warn", "尚未生成销售出库单", "WMS",
                    "去 WMS 出库页", Link(wmsWeb, "/outbound")));

            // ── 五步流程阶段 ─────────────────────────────────────────
            var orderPaid = o.Status is "paid" or "processing" or "shipped" or "completed";
            var stages = new List<SalesWorkbenchStage>
            {
                new("order", "订单", orderPaid ? "done" : "active",
                    $"{OrderStatusText(o.Status)} · ¥{o.TotalAmount:N0}"),
                KittingStage(kitting, wmsWeb, sku),
                ScheduleStage(schedule, mesWeb, sku),
                ProductionStage(schedule),
                OutboundStage(outbound, o.Status, wmsWeb, outbound.OutboundCode ?? o.ExternalOrderNo),
            };

            var workOrder = schedule?.WorkOrders.FirstOrDefault();
            var links = new List<SalesWorkbenchLink>();
            if (Link(omsWeb, $"/orders?keyword={Uri.EscapeDataString(o.ExternalOrderNo)}") is { } omsLink)
                links.Add(new("OMS", "订单详情", omsLink));
            if (Link(wmsWeb, $"/outbound?keyword={Uri.EscapeDataString(outbound.OutboundCode ?? o.ExternalOrderNo)}") is { } wmsOut)
                links.Add(new("WMS", "出库单", wmsOut));
            if (Link(wmsWeb, $"/inventory?keyword={Uri.EscapeDataString(sku)}") is { } wmsInv)
                links.Add(new("WMS", "库存/齐套", wmsInv));
            if (workOrder is not null && Link(mesWeb, $"/workorder?keyword={Uri.EscapeDataString(workOrder.WorkOrderCode)}") is { } mesWo)
                links.Add(new("MES", $"工单 {workOrder.WorkOrderCode}", mesWo));
            if (Link(mesWeb, "/scheduling") is { } mesSch)
                links.Add(new("MES", "排产看板", mesSch));

            views.Add(new SalesWorkbenchOrder(o.OrderId, o.OrderNo, o.ExternalOrderNo, o.CustomerName, o.Status,
                o.OrderDate, o.TotalAmount, o.PaidAmount, o.Currency, outbound, lines, stages, anomalies, links));
        }

        var payments = await paymentsTask;
        var anomalyCount = views.Sum(v => v.Anomalies.Count(a => a.Level == "error"));
        // 上游降级项：订单五步里的 warn 异常 + FIN 货款动向不可用（独立区块降级，不影响订单区）
        var degraded = views.Sum(v => v.Anomalies.Count(a => a.Level == "warn")) + (payments.Ok ? 0 : 1);
        var kitOk = views.Count(v => v.Lines.Count > 0 && v.Lines.All(l => l.Kitting.Ok && l.Kitting.Complete && l.Kitting.TotalLines > 0));
        var scheduled = views.Count(v => v.Lines.Any(l => l.Schedule.Ok && l.Schedule.HasSchedule));
        var summary = new SalesWorkbenchSummary(views.Count, kitOk, scheduled, anomalyCount, degraded,
            views.Sum(v => v.TotalAmount));
        return new SalesWorkbenchView(DateTime.UtcNow, createdBy is null, createdBy ?? 0, ordersError,
            views, summary, payments);
    }

    private static SalesWorkbenchStage KittingStage(SalesWorkbenchKitting? k, string? wmsWeb, string sku)
    {
        if (k is null) return new("kitting", "物料齐套", "pending", "无订单行");
        if (!k.Ok) return new("kitting", "物料齐套", "warn", "WMS 上游不可用");
        if (k.TotalLines == 0) return new("kitting", "物料齐套", "pending", "未定义 BOM（无 BOM 明细）");
        var text = k.Complete
            ? $"齐套 {k.SatisfiedLines}/{k.TotalLines} 项（{k.Rate:P0}）"
            : $"缺料：满足 {k.SatisfiedLines}/{k.TotalLines} 项（{k.Rate:P0}）";
        return new("kitting", "物料齐套", k.Complete ? "done" : "error", text);
    }

    private static SalesWorkbenchStage ScheduleStage(SalesWorkbenchSchedule? s, string? mesWeb, string sku)
    {
        if (s is null) return new("schedule", "排产", "pending", "无订单行");
        if (!s.Ok) return new("schedule", "排产", "warn", "MES 上游不可用");
        if (!s.HasSchedule) return new("schedule", "排产", "error", "未排产");
        var range = $"{s.EarliestStart:MM-dd} 开工 → {s.LatestEnd:MM-dd} 完工";
        return new("schedule", "排产", "done", $"{TimelineStatusText(s.TimelineStatus)} · {range}");
    }

    private static SalesWorkbenchStage ProductionStage(SalesWorkbenchSchedule? s)
    {
        if (s is null || !s.Ok) return new("production", "生产", "pending", "暂无工单数据");
        if (!s.HasSchedule) return new("production", "生产", "pending", "待排产");
        var wo = s.WorkOrders.FirstOrDefault();
        var progress = wo is null ? "" : $" {wo.WorkOrderCode} {wo.CompletedQty:0}/{wo.PlannedQty:0}";
        return s.TimelineStatus switch
        {
            "completed" => new("production", "生产", "done", $"已完工{progress}"),
            "in_progress" => new("production", "生产", "active", $"生产中{progress}"),
            _ => new("production", "生产", "pending", $"已排产待开工{progress}"),
        };
    }

    private static SalesWorkbenchStage OutboundStage(SalesWorkbenchOutbound o, string orderStatus, string? wmsWeb, string code)
    {
        if (!o.Ok) return new("outbound", "出库发货", "warn", "WMS 出库状态不可用");
        if (o.Status is null) return new("outbound", "出库发货", "pending", "未生成出库单");
        var text = o.Status switch
        {
            "pending" => $"待发货 · {o.OutboundCode}",
            "shipped" => $"已发货 · {o.OutboundCode}",
            "completed" => $"已出库 · {o.OutboundCode}",
            _ => $"{o.OutboundCode} · {o.Status}",
        };
        var state = o.Status is "shipped" or "completed" ? "done"
            : orderStatus is "shipped" or "completed" ? "done" : "pending";
        return new("outbound", "出库发货", state, text);
    }

    private static string OrderStatusText(string status) => status switch
    {
        "paid" => "已付款待发货",
        "processing" => "处理中",
        "shipped" => "已发货",
        "completed" => "已完成",
        "created" => "待付款",
        "cancelled" => "已取消",
        "refunded" => "已退款",
        _ => status,
    };

    private static string TimelineStatusText(string? status) => status switch
    {
        "completed" => "已完工",
        "in_progress" => "生产中",
        "scheduled" => "已排产待开工",
        _ => "未排产",
    };

    private string? WebUrl(string key)
    {
        var v = config[key];
        return string.IsNullOrWhiteSpace(v) ? null : v.TrimEnd('/');
    }

    private static string? Link(string? baseUrl, string path) => baseUrl is null ? null : baseUrl + path;
}

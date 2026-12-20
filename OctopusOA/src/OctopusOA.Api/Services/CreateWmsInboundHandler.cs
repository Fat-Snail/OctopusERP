using System.Text.Json;
using OctopusOA.Api.Workflow;

namespace OctopusOA.Api.Services;

/// <summary>
/// 采购订单审批通过 → 在 WMS 预约待收货单（service_task: create_wms_inbound）。
/// 只传采购单行的业务快照，不直接入库存；仓库后续逐行收货并触发 FIN 应付。
/// </summary>
public class CreateWmsInboundHandler(OaOutboxService outbox) : IServiceTaskHandler
{
    public string Kind => "create_wms_inbound";

    public string? Execute(ServiceTaskContext ctx)
    {
        Dictionary<string, JsonElement> data;
        try { data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(ctx.Instance.FormData) ?? new(); }
        catch { data = new(); }

        var items = ReadItems(data);
        if (items.Count == 0) return "采购表单缺少采购明细";

        outbox.Add("WMS", "/api/webhook/purchase-order-approved", new
        {
            MesPurchaseOrderId = GetInt64(data, "purchaseId") ?? 0L,
            PurchaseCode = GetString(data, "purchaseCode") ?? "",
            MesSupplierId = GetInt64(data, "supplierId"),
            SupplierName = GetString(data, "supplierName"),
            TotalAmount = GetDecimal(data, "amount"),
            WarehouseCode = GetString(data, "warehouseCode"),
            CreatedBy = ctx.Instance.ApplicantId,
            Items = items,
        });
        return null;
    }

    private static List<PurchaseInboundItemPayload> ReadItems(Dictionary<string, JsonElement> data)
    {
        if (!data.TryGetValue("items", out var value) || value.ValueKind != JsonValueKind.Array)
            return new List<PurchaseInboundItemPayload>();
        try
        {
            return JsonSerializer.Deserialize<List<PurchaseInboundItemPayload>>(value.GetRawText(),
                       new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? new List<PurchaseInboundItemPayload>();
        }
        catch (JsonException)
        {
            return new List<PurchaseInboundItemPayload>();
        }
    }

    private static string? GetString(Dictionary<string, JsonElement> d, string k)
        => d.TryGetValue(k, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static long? GetInt64(Dictionary<string, JsonElement> d, string k)
        => d.TryGetValue(k, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : null;

    private static decimal GetDecimal(Dictionary<string, JsonElement> d, string k)
        => d.TryGetValue(k, out var e) && e.ValueKind == JsonValueKind.Number ? e.GetDecimal() : 0;
}

public record PurchaseInboundItemPayload(
    long MesPurchaseItemId,
    long? PlmProductId,
    string? ProductName,
    string? Spec,
    string? Unit,
    decimal Quantity,
    decimal UnitPrice);

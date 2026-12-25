using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

/// <summary>MES 分页列表自定义筛选允许字段（白名单，与前端 mesFilterFields.ts 对齐）。</summary>
public static class MesFilterSpecs
{
    public static IReadOnlyList<FilterFieldSpec> WorkOrders =>
    [
        new("workOrderCode", FilterValueKind.String, nameof(MesWorkOrder.WorkOrderCode)),
        new("productName", FilterValueKind.String, nameof(MesWorkOrder.ProductName)),
        new("spec", FilterValueKind.String, nameof(MesWorkOrder.Spec)),
        new("status", FilterValueKind.String, nameof(MesWorkOrder.Status)),
        new("workshopName", FilterValueKind.String, nameof(MesWorkOrder.WorkshopName)),
        new("remark", FilterValueKind.String, nameof(MesWorkOrder.Remark)),
        new("plmProductId", FilterValueKind.Long, nameof(MesWorkOrder.PlmProductId)),
        new("plannedQuantity", FilterValueKind.Decimal, nameof(MesWorkOrder.PlannedQty)),
        new("completedQuantity", FilterValueKind.Decimal, nameof(MesWorkOrder.CompletedQty)),
        new("leadTimeHr", FilterValueKind.Decimal, nameof(MesWorkOrder.LeadTimeHr)),
        new("scheduleVarianceHr", FilterValueKind.Decimal, nameof(MesWorkOrder.ScheduleVarianceHr)),
        new("plannedStartDate", FilterValueKind.Date, nameof(MesWorkOrder.PlannedStart)),
        new("plannedEndDate", FilterValueKind.Date, nameof(MesWorkOrder.PlannedEnd)),
        new("createdAt", FilterValueKind.Date, nameof(MesWorkOrder.CreatedAt)),
    ];

    public static IReadOnlyList<FilterFieldSpec> PurchaseOrders =>
    [
        new("purchaseCode", FilterValueKind.String, nameof(MesPurchaseOrder.PurchaseCode)),
        new("supplierName", FilterValueKind.String, "Supplier.SupplierName"),
        new("status", FilterValueKind.String, nameof(MesPurchaseOrder.Status)),
        new("currency", FilterValueKind.String, nameof(MesPurchaseOrder.Currency)),
        new("remark", FilterValueKind.String, nameof(MesPurchaseOrder.Remark)),
        new("supplierId", FilterValueKind.Long, nameof(MesPurchaseOrder.SupplierId)),
        new("oaApprovalId", FilterValueKind.Long, nameof(MesPurchaseOrder.OaApprovalId)),
        new("wmsInboundOrderId", FilterValueKind.Long, nameof(MesPurchaseOrder.WmsInboundOrderId)),
        new("totalAmount", FilterValueKind.Decimal, nameof(MesPurchaseOrder.TotalAmount)),
        new("expectedDate", FilterValueKind.Date, nameof(MesPurchaseOrder.ExpectedDelivery)),
        new("createdAt", FilterValueKind.Date, nameof(MesPurchaseOrder.CreatedAt)),
    ];

    public static IReadOnlyList<FilterFieldSpec> Suppliers =>
    [
        new("supplierCode", FilterValueKind.String, nameof(MesSupplier.SupplierCode)),
        new("supplierName", FilterValueKind.String, nameof(MesSupplier.SupplierName)),
        new("contactName", FilterValueKind.String, nameof(MesSupplier.ContactName)),
        new("phone", FilterValueKind.String, nameof(MesSupplier.Phone)),
        new("email", FilterValueKind.String, nameof(MesSupplier.Email)),
        new("category", FilterValueKind.String, nameof(MesSupplier.Category)),
        new("status", FilterValueKind.String, nameof(MesSupplier.Status)),
        new("remark", FilterValueKind.String, nameof(MesSupplier.Remark)),
        new("level", FilterValueKind.Int, nameof(MesSupplier.Level)),
        new("createdAt", FilterValueKind.Date, nameof(MesSupplier.CreatedAt)),
    ];
}

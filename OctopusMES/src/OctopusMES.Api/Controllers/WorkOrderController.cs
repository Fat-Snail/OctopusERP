using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCommon.Linking;
using OctopusMES.Api.Filters;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/workorder")]
public class WorkOrderController(WorkOrderService svc, PlmProductService plmProducts) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? keyword,
        [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20, [FromQuery] string? rules = null)
    {
        var data = await svc.GetListAsync(status, pageNum, pageSize, keyword, rules);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "工单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>工单详情聚合 PLM 商品主数据（规格/SKU/成本/上下架态）+ 跳转链接。</summary>
    [HttpGet("{id}/plm-product")]
    public async Task<IActionResult> GetPlmProduct(long id)
    {
        var order = await svc.GetByIdAsync(id);
        if (order is null) return Ok(new { code = 404, msg = "工单不存在", data = (object?)null });

        var product = order.PlmProductId.HasValue
            ? await plmProducts.GetAsync(order.PlmProductId.Value)
            : null;
        var links = new List<RelatedLink>();
        if (order.PlmProductId.HasValue)
            links.Add(new RelatedLink("PLM", "product", order.PlmProductId.Value.ToString(),
                product?.ProductName ?? order.ProductName, SystemUrls.Product(order.PlmProductId.Value)));

        var data = new
        {
            workOrderId = order.WorkOrderId,
            workOrderCode = order.WorkOrderCode,
            plmProductId = order.PlmProductId,
            productName = order.ProductName,
            spec = order.Spec,
            plannedQty = order.PlannedQty,
            completedQty = order.CompletedQty,
            status = order.Status,
            product,
            hasPlmLink = order.PlmProductId.HasValue,
            plmAvailable = product is not null,
            links,
        };
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    public async Task<IActionResult> Create([FromBody] MesWorkOrder req)
    {
        var data = await svc.CreateAsync(req, UserId);
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id}/start")]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    [OperationLog("开工")]
    public async Task<IActionResult> Start(long id)
    {
        var data = await svc.StartAsync(id);
        if (data is null) return Ok(new { code = 400, msg = "操作失败", data = (object?)null });
        return Ok(new { code = 200, msg = "开工成功", data });
    }

    [HttpPut("{id}/complete")]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    [OperationLog("完工")]
    public async Task<IActionResult> Complete(long id, [FromBody] CompleteRequest req)
    {
        var data = await svc.CompleteAsync(id, req.CompletedQty);
        if (data is null) return Ok(new { code = 400, msg = "操作失败", data = (object?)null });
        return Ok(new { code = 200, msg = "完工成功", data });
    }

    [HttpPut("process/{processId}/status")]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    public async Task<IActionResult> UpdateProcess(long processId, [FromBody] UpdateProcessRequest req)
    {
        var data = await svc.UpdateProcessAsync(processId, req.Status);
        if (data is null) return Ok(new { code = 404, msg = "工序不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data });
    }

    /// <summary>P12：工序报工（PDA 扫码用）</summary>
    [HttpPost("process/{processId}/report")]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    [OperationLog("工序报工")]
    public async Task<IActionResult> ReportProcess(long processId, [FromBody] ReportProcessRequest req)
    {
        var input = new ReportProcessInput(
            req.QualifiedQty, req.DefectQty, req.ReworkQty,
            req.DowntimeMinutes, req.DowntimeReason,
            req.OperatorId, req.OperatorName, req.EquipmentId,
            req.ActualCycleSec, req.Finish);
        var data = await svc.ReportProcessAsync(processId, input);
        if (data is null) return Ok(new { code = 404, msg = "工序不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "报工成功", data });
    }
}

[Authorize]
[ApiController]
[Route("api/equipment")]
public class EquipmentController(WorkOrderService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var data = await svc.GetEquipmentsAsync();
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    [OperationLog("新增设备")]
    public async Task<IActionResult> Create([FromBody] MesEquipment req)
    {
        var data = await svc.CreateEquipmentAsync(req);
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id:long}/status")]
    [RequirePermission(MesPermissions.WorkOrderManage)]
    [OperationLog("设备状态变更")]
    public async Task<IActionResult> UpdateStatus(long id, [FromBody] UpdateEquipmentStatusRequest req)
    {
        var data = await svc.UpdateEquipmentStatusAsync(id, req.Status);
        if (data is null) return Ok(new { code = 404, msg = "设备不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data });
    }
}

public record CompleteRequest(decimal CompletedQty);
public record UpdateProcessRequest(string Status);
public record ReportProcessRequest(
    decimal QualifiedQty,
    decimal DefectQty,
    decimal ReworkQty,
    int DowntimeMinutes,
    string? DowntimeReason,
    long? OperatorId,
    string? OperatorName,
    long? EquipmentId,
    int? ActualCycleSec,
    bool Finish);
public record UpdateEquipmentStatusRequest(string Status);

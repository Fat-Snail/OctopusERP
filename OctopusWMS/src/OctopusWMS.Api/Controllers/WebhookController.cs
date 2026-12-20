using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Security.Cryptography;
using System.Text;

namespace OctopusWMS.Api.Controllers;

[ApiController]
[Route("api/webhook")]
[AllowAnonymous]
public class WebhookController(
    WmsDbContext db, IConfiguration config, AfterSaleSyncService afterSaleSync,
    OmsOutboundIntakeService omsOutboundIntake, PurchaseInboundIntakeService purchaseInboundIntake) : ControllerBase
{
    private const string WmsSignatureHeader = "X-Wms-Signature";

    /// <summary>OA 采购审批通过：按 MES 采购单和明细幂等创建待收货入库单。</summary>
    [HttpPost("purchase-order-approved")]
    public async Task<IActionResult> PurchaseOrderApproved([FromBody] PurchaseInboundRequest req)
    {
        if (!VerifySignature(config["WmsSync:SharedSecret"] ?? "wms-shared-secret-dev", out var err))
            return Unauthorized(new { code = 401, msg = err });

        var (inbound, error) = await purchaseInboundIntake.IntakeAsync(req);
        if (error is not null || inbound is null)
            return Ok(new { code = 400, msg = error ?? "创建采购入库单失败", data = (object?)null });
        return Ok(new
        {
            code = 200,
            msg = "采购入库单已预约",
            data = new { inboundId = inbound.InboundId, inboundCode = inbound.InboundCode, status = inbound.Status },
        });
    }

    /// <summary>OMS 支付成功并下推仓储：幂等创建待出库单，供仓库后续拣货/发货。</summary>
    [HttpPost("oms-create-outbound")]
    public async Task<IActionResult> OmsCreateOutbound([FromBody] OmsOutboundRequest req)
    {
        if (!VerifySignature(config["WmsSync:SharedSecret"] ?? "wms-shared-secret-dev", out var err))
            return Unauthorized(new { code = 401, msg = err });

        var (order, error) = await omsOutboundIntake.IntakeAsync(req);
        if (error is not null || order is null)
            return Ok(new { code = 400, msg = error ?? "创建出库单失败", data = (object?)null });

        return Ok(new
        {
            code = 200,
            msg = "出库单已就绪",
            data = new
            {
                outboundId = order.OutboundId,
                outboundCode = order.OutboundCode,
                status = order.Status,
            },
        });
    }

    [HttpPost("reserve-stock")]
    public async Task<IActionResult> ReserveStock([FromBody] ReserveStockRequest req)
    {
        if (!VerifySignature(config["WmsSync:SharedSecret"] ?? "wms-shared-secret-dev", out var err))
            return Unauthorized(new { code = 401, msg = err });
        if (req.CrmContractId > 0 && await db.StockReservations.AnyAsync(x => x.CrmContractId == req.CrmContractId))
            return Ok(new { code = 200, msg = "该合同库存已预占（重复回调已忽略）", data = (object?)null });

        foreach (var item in req.Items)
        {
            var inv = await db.Inventories.FirstOrDefaultAsync(x =>
                (item.PlmProductId.HasValue && x.PlmProductId == item.PlmProductId) ||
                x.ProductName == item.ProductName);

            if (inv is not null)
            {
                inv.LockedQuantity += item.Quantity;
                inv.UpdatedAt = DateTime.UtcNow;
            }
        }

        if (req.CrmContractId > 0)
            db.StockReservations.Add(new WmsStockReservation
            {
                CrmContractId = req.CrmContractId, ReservedAt = DateTime.UtcNow,
            });
        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "ok", data = (object?)null });
    }

    [HttpPost("receive-goods")]
    public async Task<IActionResult> ReceiveGoods([FromBody] ReceiveGoodsRequest req)
    {
        if (!VerifySignature(config["WmsSync:SharedSecret"] ?? "wms-shared-secret-dev", out var err))
            return Unauthorized(new { code = 401, msg = err });
        if (req.MesWorkOrderId > 0 && await db.InboundOrders.AnyAsync(
                x => x.MesWorkOrderId == req.MesWorkOrderId && x.InboundType == "production"))
            return Ok(new { code = 200, msg = "该工单生产入库已处理（重复回调已忽略）", data = (object?)null });

        var warehouse = await db.Warehouses.OrderBy(x => x.WarehouseId).FirstOrDefaultAsync();
        if (warehouse is null)
            return Ok(new { code = 200, msg = "no warehouse, skipped", data = (object?)null });

        var inbound = new WmsInboundOrder
        {
            InboundCode = $"IN-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}",
            InboundType = req.InboundType ?? "production",
            WarehouseId = warehouse.WarehouseId,
            MesWorkOrderId = req.MesWorkOrderId,
            Status = "completed",
            CreatedBy = 1,
            CreatedAt = DateTime.UtcNow,
            ReceivedAt = DateTime.UtcNow
        };
        db.InboundOrders.Add(inbound);
        await db.SaveChangesAsync();

        db.InboundItems.Add(new WmsInboundItem
        {
            InboundId = inbound.InboundId,
            PlmProductId = req.PlmProductId,
            ProductName = req.ProductName,
            Spec = req.Spec,
            Unit = req.Unit,
            ExpectedQty = req.Quantity,
            ReceivedQty = req.Quantity
        });

        var inv = await db.Inventories.FirstOrDefaultAsync(x =>
            x.WarehouseId == warehouse.WarehouseId &&
            ((req.PlmProductId.HasValue && x.PlmProductId == req.PlmProductId) ||
              x.ProductName == req.ProductName));

        if (inv is null)
        {
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = warehouse.WarehouseId,
                PlmProductId = req.PlmProductId,
                ProductName = req.ProductName,
                Spec = req.Spec,
                Unit = req.Unit,
                Quantity = req.Quantity,
                UpdatedAt = DateTime.UtcNow
            });
        }
        else
        {
            inv.Quantity += req.Quantity;
            inv.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();
        return Ok(new { code = 200, msg = "ok", data = (object?)null });
    }

    /// <summary>CB-32：OMS 售后完成事件 → WMS 库存联动，按 AfterSaleNo 幂等。</summary>
    [HttpPost("aftersale")]
    public async Task<IActionResult> AfterSale([FromBody] AfterSaleWebhook req)
    {
        if (!VerifySignature(config["WmsSync:SharedSecret"] ?? "wms-shared-secret-dev", out var err))
            return Unauthorized(new { code = 401, msg = err });
        var (row, created, error) = await afterSaleSync.ReceiveAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = created ? "售后联动已处理" : "重复事件，已幂等跳过", data = row });
    }

    private bool VerifySignature(string secret, out string error)
    {
        error = string.Empty;
        if (!Request.Headers.TryGetValue(WmsSignatureHeader, out var sig))
        {
            error = "缺少签名";
            return false;
        }

        Request.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = reader.ReadToEndAsync().GetAwaiter().GetResult();

        var expected = "sha256=" + ComputeHmac(body, secret);
        if (!string.Equals(sig.ToString(), expected, StringComparison.OrdinalIgnoreCase))
        {
            error = "签名验证失败";
            return false;
        }
        return true;
    }

    private static string ComputeHmac(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLower();
    }
}

public record ReserveStockRequest(long CrmContractId, ReserveStockItem[] Items);
public record ReserveStockItem(string ProductName, long? PlmProductId, decimal Quantity);
public record ReceiveGoodsRequest(
    long MesWorkOrderId,
    long? PlmProductId,
    string ProductName,
    string? Spec,
    string? Unit,
    decimal Quantity,
    string? InboundType = "production");

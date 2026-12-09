using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Services;
using OctopusOMS.Api.Channels;

namespace OctopusOMS.Api.Controllers;

/// <summary>P2 渠道同步端点：拉单入库 / 发货回传 / 库存回写 / Mock 沙箱查询</summary>
[Authorize]
[ApiController]
[Route("api/channel-sync")]
public class ChannelSyncController(ChannelSyncService syncService, ChannelAdapterFactory factory) : ControllerBase
{
    /// <summary>从渠道拉单并幂等入库（重复拉取自动跳过）</summary>
    [HttpPost("sync/{shopId:long}")]
    [RequirePermission(OmsPermissions.ChannelManage)]
    public async Task<IActionResult> SyncOrders(long shopId, [FromQuery] DateTime? since)
    {
        try
        {
            var outcome = await syncService.SyncOrdersAsync(shopId, since);
            return Ok(new
            {
                code = 200,
                msg = $"拉取 {outcome.Fetched} 笔：新建 {outcome.Created}，跳过 {outcome.Skipped}",
                data = outcome,
            });
        }
        catch (ChannelNotSupportedException ex)
        {
            return Ok(new { code = 400, msg = ex.Message, data = (object?)null });
        }
        catch (InvalidOperationException ex)
        {
            return Ok(new { code = 400, msg = ex.Message, data = (object?)null });
        }
    }

    /// <summary>发货回传（渠道平台确认后本地置 shipped）</summary>
    [HttpPost("shipment/{orderId:long}")]
    [RequirePermission(OmsPermissions.ChannelManage)]
    public async Task<IActionResult> PushShipment(long orderId, [FromBody] PushShipmentRequest req)
    {
        var (order, error) = await syncService.PushShipmentAsync(orderId, req.TrackingNo, req.Carrier);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new
        {
            code = 200,
            msg = "发货回传成功，订单已置 shipped",
            data = new { order!.OrderId, order.OrderNo, order.ExternalOrderNo, order.Status, order.ShippedAt },
        });
    }

    /// <summary>库存回写（渠道可售数量同步）</summary>
    [HttpPost("stock/{shopId:long}")]
    [RequirePermission(OmsPermissions.ChannelManage)]
    public async Task<IActionResult> PushStock(long shopId, [FromBody] PushStockRequest req)
    {
        try
        {
            var (success, message) = await syncService.PushStockAsync(shopId, req.Items);
            return Ok(new { code = success ? 200 : 400, msg = message, data = (object?)null });
        }
        catch (ChannelNotSupportedException ex)
        {
            return Ok(new { code = 400, msg = ex.Message, data = (object?)null });
        }
        catch (InvalidOperationException ex)
        {
            return Ok(new { code = 400, msg = ex.Message, data = (object?)null });
        }
    }

    /// <summary>已注册渠道适配器及其运行模式（live / simulated / sandbox），用于接入诊断</summary>
    [HttpGet("adapters")]
    public IActionResult ListAdapters()
    {
        var data = factory.GetAll().Select(a => new
        {
            channelCode = a.ChannelCode,
            mode = a is TaobaoAdapter taobao ? taobao.Mode
                 : a is SimulatedChannelAdapter sim ? sim.Mode : "sandbox",
            description = a is TaobaoAdapter t
                ? (t.IsSimulated ? "未配置开放平台凭证，使用确定性仿真订单" : "已连接淘宝开放平台 TOP API")
                : a is CrossBorderChannelAdapter cb
                    ? $"CB-18 跨境仿真渠道（{cb.ChannelCode}），带目的国/币种/平台订单号"
                    : a is SimulatedChannelAdapter
                        ? "凭证到位前使用确定性仿真订单（FR-16/FR-17）"
                        : "本地沙箱适配器",
        }).ToList();
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>Mock 沙箱：已回传的发货记录（测试/演示用）</summary>
    [HttpGet("mock/pushed-shipments")]
    public IActionResult MockPushedShipments()
    {
        var mock = factory.GetAll().OfType<MockChannelAdapter>().FirstOrDefault();
        if (mock == null) return Ok(new { code = 400, msg = "Mock 适配器未注册", data = (object?)null });
        return Ok(new
        {
            code = 200,
            msg = "ok",
            data = mock.PushedShipments.Select(kv => new
            {
                externalOrderNo = kv.Key,
                trackingNo = kv.Value.TrackingNo,
                carrier = kv.Value.Carrier,
            }).ToList(),
        });
    }

    /// <summary>Mock 沙箱：已回传的库存批次（验证 FR-05 渠道库存同步结果）</summary>
    [HttpGet("mock/pushed-stocks")]
    public IActionResult MockPushedStocks()
    {
        var mock = factory.GetAll().OfType<MockChannelAdapter>().FirstOrDefault();
        var taobao = factory.GetAll().OfType<TaobaoAdapter>().FirstOrDefault();
        var batches = new Dictionary<string, object>();
        foreach (var kv in mock?.PushedStocks ?? new Dictionary<string, List<ChannelStockSyncItem>>())
            batches[kv.Key] = kv.Value.Select(x => new { skuCode = x.ChannelSkuCode, quantity = x.Quantity }).ToList();
        foreach (var kv in taobao?.PushedStocks ?? new Dictionary<string, List<ChannelStockSyncItem>>())
            batches[kv.Key] = kv.Value.Select(x => new { skuCode = x.ChannelSkuCode, quantity = x.Quantity }).ToList();
        return Ok(new { code = 200, msg = "ok", data = batches });
    }

    public record PushShipmentRequest(string TrackingNo, string Carrier);
    public record PushStockRequest(IReadOnlyList<ChannelStockSyncItem> Items);
}

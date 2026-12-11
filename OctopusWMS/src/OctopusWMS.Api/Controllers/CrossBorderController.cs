using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;
using Microsoft.Extensions.Options;
using OctopusWMS.Api.CrossBorder;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-41 仿真沙箱：模式诊断 + 拉单/面单/报关的可预测调用入口。</summary>
[Authorize]
[ApiController]
[Route("api/cross-border")]
public class CrossBorderController(
    IChannelAdapter channel,
    IShippingProvider shipping,
    ICustomsProvider customs,
    IOptions<CrossBorderOptions> options) : ControllerBase
{
    [HttpGet("diagnostics")]
    public IActionResult Diagnostics()
    {
        var o = options.Value;
        var isSimulated = !o.IsLive;
        // FIX-04：复用启动校验的同一套规则，展示 live 模式缺失的凭证项（仅名称，不含值）。
        var validation = new LiveCredentialValidator().Validate(null, o);
        return Ok(new
        {
            code = 200,
            msg = "ok",
            data = new
            {
                mode = isSimulated ? "simulated" : "live",
                simulated = isSimulated,
                credentialsReady = validation.Succeeded,
                credentialMissing = validation.Succeeded ? Array.Empty<string>() : new[] { validation.FailureMessage },
                failureInjection = new { channel = o.FailChannel, shipping = o.FailShipping, customs = o.FailCustoms },
                components = new object[]
                {
                    Component("channel", channel, o.Live.Channel),
                    Component("shipping", shipping, o.Live.Shipping),
                    Component("customs", customs, o.Live.Customs),
                },
            },
        });
    }

    private static object Component(string name, object provider, LiveEndpointOptions endpoint)
    {
        var mode = provider switch
        {
            IChannelAdapter c => c.Mode,
            IShippingProvider s => s.Mode,
            ICustomsProvider c => c.Mode,
            _ => "unknown",
        };
        // simulated 恒就绪；live 需端点 + 凭证齐备（与启动校验同一口径，但此处不暴露值）。
        var ready = !mode.Equals("live", StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(endpoint.Endpoint)
                        && !string.IsNullOrWhiteSpace(endpoint.ApiKey)
                        && (endpoint.Signer?.Trim().ToLowerInvariant() != "hmac-sha256"
                            || !string.IsNullOrWhiteSpace(endpoint.ApiSecret)));
        return new
        {
            name,
            implementation = provider.GetType().Name,
            mode,
            ready,
        };
    }

    /// <summary>仿真拉单（CB-18 接入前的联调入口）。</summary>
    [HttpGet("orders")]
    public async Task<IActionResult> FetchOrders([FromQuery] string platform, [FromQuery] string? shopId, [FromQuery] DateTime? since)
    {
        var data = await channel.FetchOrdersAsync(new CrossBorderOrderQuery(platform, shopId, since));
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>仿真国际面单（CB-21 接入前的联调入口）。</summary>
    [HttpPost("label")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> CreateLabel([FromBody] ShippingRequest request)
    {
        var data = await shipping.CreateLabelAsync(request);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>仿真报关申报。</summary>
    [HttpPost("declaration")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Declare([FromBody] CustomsDeclarationRequest request)
    {
        var data = await customs.DeclareAsync(request);
        return Ok(new { code = 200, msg = "ok", data });
    }
}

using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.CrossBorder;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-41 仿真沙箱测试：模式诊断、确定性假数据、失败注入与 live 占位实现。</summary>
public class CrossBorderSandboxTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public CrossBorderSandboxTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Diagnostics_ReportsSimulatedByDefault()
    {
        var resp = await _client.GetAsync("/api/cross-border/diagnostics");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("mode").GetString().Should().Be("simulated");
        data.GetProperty("simulated").GetBoolean().Should().BeTrue();
        var components = data.GetProperty("components").EnumerateArray().ToList();
        components.Should().HaveCount(3);
        components.Should().OnlyContain(x =>
            x.GetProperty("mode").GetString() == "simulated" && x.GetProperty("ready").GetBoolean());
        components.Select(x => x.GetProperty("name").GetString())
            .Should().BeEquivalentTo(new[] { "channel", "shipping", "customs" });
    }

    [Fact]
    public async Task FetchOrders_IsDeterministic_AndRespectsSince()
    {
        var first = await ReadData("/api/cross-border/orders?platform=amazon");
        var second = await ReadData("/api/cross-border/orders?platform=AMAZON");
        first.GetRawText().Should().Be(second.GetRawText());

        var orders = first.EnumerateArray().ToList();
        orders.Should().HaveCount(2);
        orders[0].GetProperty("items")[0].GetProperty("platformSku").GetString().Should().Be("ASIN-B0CQ-TEST1");
        orders[0].GetProperty("externalOrderNo").GetString().Should().StartWith("SIM-AMAZON-");

        var future = await ReadData("/api/cross-border/orders?platform=AMAZON&since=2099-01-01");
        future.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Label_And_Declaration_ReturnDeterministicCodes()
    {
        var labelReq = new { orderNo = "SIM-AMAZON-TEST-001", destinationCountry = "US", weightKg = 0.5m, warehouseCode = "WH-US01" };
        var r1 = await _client.PostAsJsonAsync("/api/cross-border/label", labelReq);
        var r2 = await _client.PostAsJsonAsync("/api/cross-border/label", labelReq);
        var label1 = (await ReadDataFrom(r1)).GetProperty("trackingNo").GetString();
        var label2 = (await ReadDataFrom(r2)).GetProperty("trackingNo").GetString();
        label1.Should().Be(label2);
        label1.Should().StartWith("SIM");

        var declareReq = new { orderNo = "SIM-AMAZON-TEST-001", hsCode = "8517130000", declareNameEn = "Smartphone", declareValue = 5000m, originCountry = "CN" };
        var rd = await _client.PostAsJsonAsync("/api/cross-border/declaration", declareReq);
        var declaration = await ReadDataFrom(rd);
        declaration.GetProperty("declarationNo").GetString().Should().StartWith("CUS");
        declaration.GetProperty("status").GetString().Should().Be("simulated_accepted");
    }

    [Fact]
    public async Task FailureInjection_ThrowsFromProviders()
    {
        using var f = _factory.WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CrossBorder:FailChannel"] = "true",
                ["CrossBorder:FailShipping"] = "true",
                ["CrossBorder:FailCustoms"] = "true",
            })));
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var channel = sp.GetRequiredService<IChannelAdapter>();
        var shipping = sp.GetRequiredService<IShippingProvider>();
        var customs = sp.GetRequiredService<ICustomsProvider>();

        (await channel.Invoking(x => x.FetchOrdersAsync(new CrossBorderOrderQuery("AMAZON", null, null)))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("channel");
        (await shipping.Invoking(x => x.CreateLabelAsync(new ShippingRequest("O1", "US", 1m, "WH-US01")))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("shipping");
        (await customs.Invoking(x => x.DeclareAsync(new CustomsDeclarationRequest("O1", "8517130000", "Smartphone", 100m, "CN")))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("customs");
    }

    [Fact]
    public async Task LiveMode_ReportsLive_AndRejectsCalls()
    {
        using var f = _factory.WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CrossBorder:Mode"] = "live",
            })));
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var doc = await (await client.GetAsync("/api/cross-border/diagnostics"))
            .Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("mode").GetString().Should().Be("live");
        data.GetProperty("simulated").GetBoolean().Should().BeFalse();
        // FIX-04：无凭证时 diagnostics 明确报告未就绪，但不阻止服务启动（WMS 还有非跨境功能）。
        data.GetProperty("credentialsReady").GetBoolean().Should().BeFalse();
        data.GetProperty("credentialMissing").EnumerateArray().Should().NotBeEmpty();
        data.GetProperty("components").EnumerateArray()
            .Should().OnlyContain(x => x.GetProperty("mode").GetString() == "live" && !x.GetProperty("ready").GetBoolean());

        using var scope = f.Services.CreateScope();
        var channel = scope.ServiceProvider.GetRequiredService<IChannelAdapter>();
        // FIX-04：真正调用时 fail-fast，且是结构化错误，绝不回退 simulated。
        var ex = await channel.Invoking(x => x.FetchOrdersAsync(new CrossBorderOrderQuery("AMAZON", null, null)))
            .Should().ThrowAsync<OctopusWMS.Api.CrossBorder.LiveProviderException>();
        ex.Which.Reason.Should().Be("credential_missing");
    }

    private async Task<JsonElement> ReadData(string url)
    {
        var resp = await _client.GetAsync(url);
        return await ReadDataFrom(resp);
    }

    private static async Task<JsonElement> ReadDataFrom(HttpResponseMessage resp)
    {
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }
}

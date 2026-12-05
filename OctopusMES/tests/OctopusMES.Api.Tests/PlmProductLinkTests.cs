using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Tests;

/// <summary>MES 工单 → PLM 商品主数据聚合：未配置链路时降级为本地快照 + 跳转链接。</summary>
public class PlmProductLinkTests(MesTestFactory factory) : IClassFixture<MesTestFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Health_CrossSystem_ExposesPlmLinkWithoutSecret()
    {
        var json = await _client.GetFromJsonAsync<JsonDocument>("/health/cross-system");
        var links = json!.RootElement.GetProperty("data").EnumerateArray().ToList();
        var plm = links.FirstOrDefault(x => x.GetProperty("target").GetString() == "PLM");
        plm.Should().NotBe(default);
        plm.GetProperty("source").GetString().Should().Be("MES");
        plm.GetProperty("configured").GetBoolean().Should().BeFalse();
        json.RootElement.GetRawText().Should().NotContain("secret");
    }

    [Fact]
    public async Task WorkOrder_PlmProduct_DegradesToLocalSnapshotWithLink()
    {
        long workOrderId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
            workOrderId = db.WorkOrders.Where(x => x.PlmProductId != null).Select(x => x.WorkOrderId).First();
        }

        var json = await _client.GetFromJsonAsync<JsonDocument>($"/api/workorder/{workOrderId}/plm-product");
        json!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("product").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
        data.GetProperty("plmAvailable").GetBoolean().Should().BeFalse();
        data.GetProperty("hasPlmLink").GetBoolean().Should().BeTrue();

        var links = data.GetProperty("links").EnumerateArray().ToList();
        links.Should().ContainSingle();
        links[0].GetProperty("system").GetString().Should().Be("PLM");
        links[0].GetProperty("url").GetString().Should().Contain("5175");
    }

    [Fact]
    public async Task PlmProduct_Batch_WithoutConfig_ReturnsEmpty()
    {
        var response = await _client.PostAsJsonAsync("/api/plm/products/batch", new { productIds = new long[] { 1, 2 } });
        var json = await response.Content.ReadFromJsonAsync<JsonDocument>();
        json!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        json.RootElement.GetProperty("data").GetArrayLength().Should().Be(0);
    }
}

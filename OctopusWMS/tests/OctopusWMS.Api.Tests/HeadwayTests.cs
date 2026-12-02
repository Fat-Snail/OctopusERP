using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-07 头程运输单测试：列表筛选、状态机、编辑/删除约束。</summary>
public class HeadwayTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public HeadwayTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task GetList_ReturnsSeededShipments_AndFiltersByMode()
    {
        var all = await ReadData("/api/headway");
        all.GetProperty("rows").GetArrayLength().Should().BeGreaterThanOrEqualTo(2);
        var sea = await ReadData("/api/headway?transportMode=sea");
        sea.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("transportMode").GetString() == "sea");
        var arrived = await ReadData("/api/headway?status=arrived");
        arrived.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("status").GetString() == "arrived");
    }

    [Fact]
    public async Task Create_GeneratesNo_AndStartsPlanned()
    {
        var payload = new
        {
            transportMode = "air", originWarehouseId = 1L, destinationWarehouseId = 4L,
            carrier = "SIM-Air", blNo = "AWB-TEST-01", packageCount = 5, grossWeight = 20m,
            items = new[] { new { plmProductId = (long?)1, productName = "iPhone 15 Pro", quantity = 10m, packageCount = 5 } },
        };
        var resp = await _client.PostAsJsonAsync("/api/headway", payload);
        var data = await ReadDataFrom(resp);
        data.GetProperty("shipmentNo").GetString().Should().StartWith("HW-");
        data.GetProperty("status").GetString().Should().Be("planned");
        data.GetProperty("items").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Transition_FollowsStateMachine_AndRejectsIllegalJump()
    {
        var payload = new
        {
            transportMode = "truck", originWarehouseId = 1L, destinationWarehouseId = 5L,
            items = Array.Empty<object>(),
        };
        var created = await ReadDataFrom(await _client.PostAsJsonAsync("/api/headway", payload));
        var id = created.GetProperty("shipmentId").GetInt64();

        var illegal = await _client.PutAsJsonAsync($"/api/headway/{id}/status", new { status = "closed" });
        var errDoc = await illegal.Content.ReadFromJsonAsync<JsonDocument>(_json);
        errDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        errDoc.RootElement.GetProperty("msg").GetString().Should().Contain("不允许");

        foreach (var status in new[] { "departed", "in_transit", "arrived", "customs", "closed" })
        {
            var r = await _client.PutAsJsonAsync($"/api/headway/{id}/status", new { status });
            var doc = await r.Content.ReadFromJsonAsync<JsonDocument>(_json);
            doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        }
        var final = await ReadData($"/api/headway/{id}");
        final.GetProperty("status").GetString().Should().Be("closed");
    }

    [Fact]
    public async Task Cancel_ThenCannotTransitionOrUpdate()
    {
        var payload = new { transportMode = "rail", originWarehouseId = 1L, destinationWarehouseId = 4L, items = Array.Empty<object>() };
        var created = await ReadDataFrom(await _client.PostAsJsonAsync("/api/headway", payload));
        var id = created.GetProperty("shipmentId").GetInt64();

        (await _client.PutAsJsonAsync($"/api/headway/{id}/status", new { status = "cancelled" })).EnsureSuccessStatusCode();
        var again = await _client.PutAsJsonAsync($"/api/headway/{id}/status", new { status = "departed" });
        var doc = await again.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        var update = await _client.PutAsJsonAsync($"/api/headway/{id}", new
        {
            transportMode = "sea", originWarehouseId = 1L, destinationWarehouseId = 4L, items = Array.Empty<object>(),
        });
        var updateDoc = await update.Content.ReadFromJsonAsync<JsonDocument>(_json);
        updateDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task Transitions_Endpoint_ExposesStateMachine()
    {
        var data = await ReadData("/api/headway/transitions");
        data.GetProperty("planned").EnumerateArray().Select(x => x.GetString()).Should().Contain("departed");
        data.GetProperty("in_transit").EnumerateArray().Select(x => x.GetString()).Should().ContainSingle().Which.Should().Be("arrived");
    }

    private async Task<JsonElement> ReadData(string url) => await ReadDataFrom(await _client.GetAsync(url));

    private static async Task<JsonElement> ReadDataFrom(HttpResponseMessage resp)
    {
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }
}

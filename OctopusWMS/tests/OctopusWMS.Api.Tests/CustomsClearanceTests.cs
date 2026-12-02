using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-27 清关状态机与异常单闭环。</summary>
public class CustomsClearanceTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CustomsClearanceTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    private async Task<long> CreateClearance()
    {
        var (_, data, _) = await Read(await _client.PostAsJsonAsync("/api/customs-clearance",
            new { outboundId = (long?)1, destinationCountry = "DE", customsRegime = "9610" }));
        return data.GetProperty("clearanceId").GetInt64();
    }

    [Fact]
    public async Task Seed_HasClearanceAndException()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.Clearances.Any(x => x.ClearanceNo == "CLR-DEMO-0001").Should().BeTrue();
        db.ClearanceExceptions.Any(x => x.Status == "open").Should().BeTrue();
    }

    [Fact]
    public async Task StateMachine_DeclaredToInspectionToReleased()
    {
        var id = await CreateClearance();
        (await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/{id}/status",
            new { status = "inspection", note = "查验中" }))).Data.GetProperty("status").GetString().Should().Be("inspection");
        var (code, data, _) = await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/{id}/status",
            new { status = "released", note = "放行" }));
        code.Should().Be(200);
        data.GetProperty("status").GetString().Should().Be("released");

        var (illegalCode, _, msg) = await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/{id}/status",
            new { status = "inspection" }));
        illegalCode.Should().Be(400);
        msg.Should().Contain("非法");
    }

    [Fact]
    public async Task Detained_CreatesException_AndCanBeResolved()
    {
        var id = await CreateClearance();
        var (_, data, _) = await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/{id}/status",
            new { status = "detained", note = "资料不符", handler = "ops" }));
        data.GetProperty("status").GetString().Should().Be("detained");

        var (_, exceptions, _) = await Read(await _client.GetAsync("/api/customs-clearance/exceptions?status=open"));
        var ex = exceptions.GetProperty("rows").EnumerateArray().Last(x => x.GetProperty("clearanceId").GetInt64() == id);
        long exceptionId = ex.GetProperty("exceptionId").GetInt64();

        var (code, closed, _) = await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/exceptions/{exceptionId}/resolve",
            new { handler = "ops", resolution = "补充发票后放行" }));
        code.Should().Be(200);
        closed.GetProperty("status").GetString().Should().Be("closed");
        closed.GetProperty("resolution").GetString().Should().Be("补充发票后放行");
    }

    [Fact]
    public async Task Create_WithoutReference_IsRejected()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/customs-clearance",
            new { customsDocumentId = (long?)null, headwayShipmentId = (long?)null, outboundId = (long?)null,
                destinationCountry = "DE", customsRegime = "9610", remark = (string?)null }));
        code.Should().Be(400);
        msg.Should().Contain("必须关联");
    }
}

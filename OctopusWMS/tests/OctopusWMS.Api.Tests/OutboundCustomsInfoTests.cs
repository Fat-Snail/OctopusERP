using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 2：出库单跨境字段外挂——SaveChanges 自动双写、外挂优先读取、回退、存量回填。
/// </summary>
public class OutboundCustomsInfoTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public OutboundCustomsInfoTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    private async Task<long> CreateCrossBorderOutboundAsync()
    {
        var payload = new
        {
            outboundType = "sales", warehouseId = 1, stockType = "duty_paid",
            incoterm = "ddu", destinationCountry = "DE", currencyCode = "USD",
            recipient = "外挂测试", shipAddress = "柏林", createdBy = 1,
            items = new[] { new { plmProductId = DemoPlmCatalog.Dress.ProductId, productName = "外挂商品", requestedQty = 2m } },
        };
        var resp = await _client.PostAsJsonAsync("/api/outbound", payload);
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return doc.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();
    }

    [Fact]
    public async Task CreateOutbound_AutoMirrorsCrossBorderFieldsToInfoTable()
    {
        var id = await CreateCrossBorderOutboundAsync();
        using var db = NewDb();
        var info = await db.OutboundCustomsInfos.AsNoTracking().FirstOrDefaultAsync(x => x.OutboundId == id);
        info.Should().NotBeNull("创建出库单应自动双写外挂表");
        info!.DestinationCountry.Should().Be("DE");
        info.Incoterm.Should().Be("DDU");
        info.CurrencyCode.Should().Be("USD");
        info.ParcelCount.Should().Be(1);
    }

    [Fact]
    public async Task UpdateOutbound_UpdatesInfoTableViaSaveChanges()
    {
        var id = await CreateCrossBorderOutboundAsync();
        using (var db = NewDb())
        {
            var order = db.OutboundOrders.Find(id)!;
            order.PackageWeight = 12.5m;
            order.PackageVolume = 0.8m;
            order.DeclareInfoJson = "{\"test\":1}";
            await db.SaveChangesAsync();
        }
        using (var db = NewDb())
        {
            var info = await db.OutboundCustomsInfos.AsNoTracking().FirstOrDefaultAsync(x => x.OutboundId == id);
            info!.PackageWeight.Should().Be(12.5m);
            info.PackageVolume.Should().Be(0.8m);
            info.DeclareInfoJson.Should().Contain("test");
        }
    }

    [Fact]
    public async Task GetAsync_PrefersInfoTableOverCoreFields()
    {
        var id = await CreateCrossBorderOutboundAsync();
        // 人为制造主表与外挂表不一致：改主表但不 SaveChanges 镜像（直接 raw SQL 改主表）
        using (var db = NewDb())
        {
            var conn = db.Database.GetDbConnection();
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"UPDATE wms_outbound_order SET DestinationCountry='US' WHERE OutboundId={id}";
            await cmd.ExecuteNonQueryAsync();
        }
        var svc = new OutboundCustomsInfoService(NewDb());
        var info = await svc.GetAsync(id);
        info!.DestinationCountry.Should().Be("DE", "外挂表优先于主表字段");
    }

    [Fact]
    public async Task GetAsync_FallsBackToCoreFields_WhenInfoMissing()
    {
        var id = await CreateCrossBorderOutboundAsync();
        using (var db = NewDb())
        {
            var conn = db.Database.GetDbConnection();
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DELETE FROM wms_outbound_customs_info WHERE OutboundId={id}";
            await cmd.ExecuteNonQueryAsync();
        }
        var svc = new OutboundCustomsInfoService(NewDb());
        var info = await svc.GetAsync(id);
        info.Should().NotBeNull("外挂记录缺失时应回退主表构造快照");
        info!.DestinationCountry.Should().Be("DE");
        info.Incoterm.Should().Be("DDU");
    }

    [Fact]
    public async Task Backfill_IsIdempotent_AndFillsMissingRows()
    {
        var id = await CreateCrossBorderOutboundAsync();
        using (var db = NewDb())
        {
            var conn = db.Database.GetDbConnection();
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"UPDATE wms_outbound_order SET DestinationCountry='FR' WHERE OutboundId={id};"
                + $"DELETE FROM wms_outbound_customs_info WHERE OutboundId={id};";
            await cmd.ExecuteNonQueryAsync();
        }

        using (var db = NewDb()) WmsDbSeeder.BackfillOutboundCustomsInfo(db);
        using (var db = NewDb())
        {
            var info = await db.OutboundCustomsInfos.AsNoTracking().FirstOrDefaultAsync(x => x.OutboundId == id);
            info!.DestinationCountry.Should().Be("FR", "回填应取主表当前值");
        }

        // 二次回填不覆盖已存在记录
        using (var db = NewDb())
        {
            var conn = db.Database.GetDbConnection();
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"UPDATE wms_outbound_customs_info SET DestinationCountry='JP' WHERE OutboundId={id};";
            await cmd.ExecuteNonQueryAsync();
        }
        using (var db = NewDb()) WmsDbSeeder.BackfillOutboundCustomsInfo(db);
        using (var db = NewDb())
        {
            var info = await db.OutboundCustomsInfos.AsNoTracking().FirstOrDefaultAsync(x => x.OutboundId == id);
            info!.DestinationCountry.Should().Be("JP", "幂等回填不得覆盖已有外挂记录");
        }
    }

    [Fact]
    public async Task CustomsInfoEndpoint_ReturnsMirroredData()
    {
        var id = await CreateCrossBorderOutboundAsync();
        var resp = await _client.GetAsync($"/api/outbound/{id}/customs-info");
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("destinationCountry").GetString().Should().Be("DE");
        data.GetProperty("incoterm").GetString().Should().Be("DDU");
    }

    [Fact]
    public async Task SeedData_HasMirroredCustomsInfo()
    {
        using var db = NewDb();
        var outboundCount = await db.OutboundOrders.CountAsync();
        var infoCount = await db.OutboundCustomsInfos.CountAsync();
        infoCount.Should().Be(outboundCount, "每张出库单都应有对应外挂记录（双写 + 回填全覆盖）");
    }
}

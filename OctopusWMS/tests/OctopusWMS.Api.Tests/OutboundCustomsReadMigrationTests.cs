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
/// 阶段 2 收尾：验证各业务读取点确实通过外挂服务读取（外挂优先、回退主表），
/// 而非直接读主表字段。手法：人为制造主表与外挂表不一致，断言读取点取到外挂表的值。
/// </summary>
public class OutboundCustomsReadMigrationTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public OutboundCustomsReadMigrationTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private IServiceScope NewScope() => _factory.Services.CreateScope();

    private async Task<long> CreateCrossBorderOutboundAsync()
    {
        var payload = new
        {
            outboundType = "sales", warehouseId = 1, stockType = "duty_paid",
            incoterm = "ddp", destinationCountry = "DE", currencyCode = "USD",
            recipient = "读取点迁移测试", shipAddress = "柏林", createdBy = 1,
            items = new[] { new { plmProductId = DemoPlmCatalog.Dress.ProductId, productName = "迁移商品", requestedQty = 2m } },
        };
        var resp = await _client.PostAsJsonAsync("/api/outbound", payload);
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return doc.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();
    }

    /// <summary>制造主表与外挂表不一致：外挂表改目的国/贸易术语，主表保留原值。raw SQL 绕过 SaveChanges 镜像。</summary>
    private async Task DivergeInfoAsync(long id, string infoCountry, string infoIncoterm)
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"UPDATE wms_outbound_customs_info SET DestinationCountry='{infoCountry}', Incoterm='{infoIncoterm}' WHERE OutboundId={id}";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task GetForOrderAsync_PrefersInfoTableOverLoadedCoreEntity()
    {
        var id = await CreateCrossBorderOutboundAsync();
        // 外挂表改成 ZZ / DDU，主表仍是 DE / DDP
        await DivergeInfoAsync(id, "ZZ", "DDU");

        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var order = await db.OutboundOrders.AsNoTracking().FirstAsync(x => x.OutboundId == id);
        order.DestinationCountry.Should().Be("DE", "前提：主表仍为原值");
        var svc = scope.ServiceProvider.GetRequiredService<OutboundCustomsInfoService>();
        var info = await svc.GetForOrderAsync(order);
        info.DestinationCountry.Should().Be("ZZ", "读取点应优先取外挂表值，而非已加载 order 的主表字段");
        info.Incoterm.Should().Be("DDU");
    }

    [Fact]
    public async Task TaxService_ReadsDestinationAndIncotermFromInfoTable()
    {
        var id = await CreateCrossBorderOutboundAsync();
        // 外挂表改成无税率的目的国 ZZ；主表仍为 DE。验证 quote 的目的国取自外挂表。
        await DivergeInfoAsync(id, "ZZ", "DDU");

        using var scope = NewScope();
        var tax = scope.ServiceProvider.GetRequiredService<TaxService>();
        var (_, error) = await tax.QuoteForOutboundAsync(id);
        error.Should().NotBeNull();
        error!.Should().Contain("ZZ", "税费读取点应取外挂表目的国 ZZ，而非主表 DE");
    }

    [Fact]
    public async Task CustomsInfoService_Fallback_WhenInfoRowDeleted()
    {
        var id = await CreateCrossBorderOutboundAsync();
        using (var scope = NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var conn = db.Database.GetDbConnection();
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DELETE FROM wms_outbound_customs_info WHERE OutboundId={id}";
            await cmd.ExecuteNonQueryAsync();
        }
        using var scope2 = NewScope();
        var svc = scope2.ServiceProvider.GetRequiredService<OutboundCustomsInfoService>();
        var order = await scope2.ServiceProvider.GetRequiredService<WmsDbContext>()
            .OutboundOrders.AsNoTracking().FirstAsync(x => x.OutboundId == id);
        var info = await svc.GetForOrderAsync(order);
        info.DestinationCountry.Should().Be("DE", "外挂缺失时应回退主表");
        info.Incoterm.Should().Be("DDP");
    }
}
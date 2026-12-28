using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace OctopusOMS.Api.Tests;

/// <summary>WMS 反查 OMS 订单锁库的内部接口：HMAC 验签、按 SKU+仓汇总、下钻订单/归属公司/销售人员。</summary>
public class OrderLockWmsInternalTests : IClassFixture<SignedOmsTestFactory>
{
    private const string Secret = "oms-webhook-secret-dev";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _client;

    public OrderLockWmsInternalTests(SignedOmsTestFactory factory) => _client = factory.CreateClient();

    private static string Sign(string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    private static async Task<JsonDocument> PostSigned(HttpClient client, string path, object body, bool sign = true)
    {
        var text = JsonSerializer.Serialize(body, Json);
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(text, Encoding.UTF8, "application/json"),
        };
        if (sign) req.Headers.TryAddWithoutValidation("X-Oms-Signature", Sign(text));
        var resp = await client.SendAsync(req);
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Summary_RequiresSignature_AndReturnsHeldQtyBySkuWarehouse()
    {
        using var unsigned = await PostSigned(_client, "/api/internal/wms/order-locks/summary",
            new { keys = new[] { new { sku = "MC-FRXX-LM-054-A", warehouseCode = "WH-YIWU-01" } } }, sign: false);
        unsigned.RootElement.GetProperty("code").GetInt32().Should().Be(401);

        using var signed = await PostSigned(_client, "/api/internal/wms/order-locks/summary",
            new { keys = new[] { new { sku = "MC-FRXX-LM-054-A", warehouseCode = "WH-YIWU-01" } } });
        signed.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = signed.RootElement.GetProperty("data");
        data.TryGetProperty("MC-FRXX-LM-054-A|WH-YIWU-01", out var qty).Should().BeTrue();
        qty.GetInt32().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Detail_ReturnsHeldOrdersWithCompanyAndSalesFields()
    {
        using var doc = await PostSigned(_client, "/api/internal/wms/order-locks/detail",
            new { sku = "MC-FRXX-LM-054-A", warehouseCode = "WH-YIWU-01" });
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("totalQuantity").GetInt32().Should().BeGreaterThan(0);
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        foreach (var r in rows)
        {
            r.GetProperty("orderNo").GetString().Should().StartWith("OMS-");
            r.GetProperty("quantity").GetInt32().Should().BeGreaterThan(0);
            r.TryGetProperty("ownerCompany", out _).Should().BeTrue();
            r.TryGetProperty("salesName", out _).Should().BeTrue();
        }
    }

    [Fact]
    public async Task Ledger_ExposesOwnerCompanyAndSalesNameFields()
    {
        var resp = await _client.GetAsync("/api/order-locks?pageSize=5");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var first = doc.RootElement.GetProperty("data").GetProperty("rows")[0];
        first.TryGetProperty("ownerCompany", out _).Should().BeTrue();
        first.TryGetProperty("salesName", out _).Should().BeTrue();
    }
}

public sealed class SignedOmsTestFactory : OmsTestFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WmsSync:SharedSecret"] = "oms-webhook-secret-dev",
        }));
    }
}

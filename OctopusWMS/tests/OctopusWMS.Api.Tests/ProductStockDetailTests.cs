using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>P1b：分仓实时库存端点必须 HMAC 鉴权，并反映真实库存与在途口径。</summary>
public class ProductStockDetailTests(WmsTestFactory factory) : IClassFixture<WmsTestFactory>
{
    private const string Secret = "plm-shared-secret-dev";

    [Fact]
    public async Task WithoutSignature_IsRejected()
    {
        var client = factory.CreateClient();
        var resp = await client.GetAsync("/api/inventory/by-product/4/detail");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithValidSignature_ReturnsRows()
    {
        var client = factory.CreateClient();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes("4")));
        var resp = await client.GetAsync($"/api/inventory/by-product/4/detail?signature=sha256={sig}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        json.Should().NotBeNull();
        var data = json!.RootElement.GetProperty("data");
        var rows = data.EnumerateArray().ToList();
        // 基准种子：PLM 商品 4（iPhone）在仓 1 / 仓 3 均有库存
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.GetProperty("availableQty").GetDecimal() >= 0);
        rows.Should().OnlyContain(x => x.GetProperty("ageBucket").GetString()!.Length > 0);
    }
}

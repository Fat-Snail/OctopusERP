using FluentAssertions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusPLM.Api.Tests;

/// <summary>P1a：内部商品批量端点必须 HMAC 鉴权，且只返回只读快照。</summary>
public class InternalProductApiTests(PlmTestFactory factory) : IClassFixture<PlmTestFactory>
{
    private const string Url = "/api/product/internal/batch";
    private const string Secret = "plm-shared-secret-dev"; // 测试环境回退值

    [Fact]
    public async Task WithoutSignature_IsRejected()
    {
        var client = factory.CreateClient();
        var resp = await client.PostAsJsonAsync(Url, new { productIds = new long[] { 4 } });
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithBadSignature_IsRejected()
    {
        var client = factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = new StringContent("{\"productIds\":[4]}", Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Plm-Signature", "sha256=deadbeef");
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithValidSignature_ReturnsProductSnapshot()
    {
        var client = factory.CreateClient();
        var body = "{\"productIds\":[4,5]}";
        var req = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));
        req.Headers.TryAddWithoutValidation("X-Plm-Signature", "sha256=" + sig);

        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        json.Should().NotBeNull();
        var data = json!.RootElement.GetProperty("data");
        data.EnumerateArray().Should().Contain(x => x.GetProperty("productId").GetInt64() == 4);
        data.EnumerateArray().Should().Contain(x => x.GetProperty("productId").GetInt64() == 5);
    }

    [Fact]
    public async Task Search_WithValidSignature_ReturnsProductRows_CaseInsensitive()
    {
        var client = factory.CreateClient();
        // 小写 iphone 也应命中 "iPhone 15 Pro"（大小写不敏感）
        var body = "{\"keyword\":\"iphone\",\"page\":1,\"size\":10}";
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/product/internal/search")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));
        req.Headers.TryAddWithoutValidation("X-Plm-Signature", "sha256=" + sig);

        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        var data = json!.RootElement.GetProperty("data");
        var rows = data.GetProperty("rows");
        rows.ValueKind.Should().Be(JsonValueKind.Array);
        rows.EnumerateArray().Should().Contain(x => x.GetProperty("productId").GetInt64() == 1);
    }
}

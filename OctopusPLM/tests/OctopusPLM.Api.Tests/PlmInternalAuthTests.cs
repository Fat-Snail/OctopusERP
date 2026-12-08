using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace OctopusPLM.Api.Tests;

/// <summary>
/// PLM 内部/匿名端点的鉴权回归。
///
/// 这里锁住的都是历史上真实敞开过的口子：
/// - <c>POST /api/product/import/1688</c> 同时标了 Policy 与 <c>[AllowAnonymous]</c>，
///   后者覆盖前者 → 匿名可批量建商品；
/// - <c>GET /api/product/stats</c> / <c>GET /api/product/{id}/reviews</c> 匿名可读；
/// - <c>GET /api/manufacturing/products/{p}/versions/{v}</c> 匿名返回 BOM + 工艺路线；
/// - <c>POST /api/vector/scan/start</c> 匿名可拉起全库向量重建。
/// </summary>
public class PlmInternalAuthTests : IClassFixture<PlmTestFactory>
{
    private readonly HttpClient _anon;
    private const string PlmSecret = "plm-shared-secret-dev";

    public PlmInternalAuthTests(PlmTestFactory factory)
    {
        // 不带 X-Test-UserId → TestAuthHandler 返回 NoResult（未认证）
        _anon = factory.CreateClient();
    }

    private static string Sign(string canonical)
    {
        var hex = Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(PlmSecret), Encoding.UTF8.GetBytes(canonical)));
        return "sha256=" + hex.ToLowerInvariant();
    }

    [Fact]
    public async Task Import1688_Anonymous_IsRejected()
    {
        var res = await _anon.PostAsJsonAsync("/api/product/import/1688",
            new { productJsonList = new[] { "{}" } });

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProductStats_Anonymous_IsRejected()
    {
        var res = await _anon.GetAsync("/api/product/stats");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReviewHistory_Anonymous_IsRejected()
    {
        var res = await _anon.GetAsync("/api/product/1/reviews");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task VectorScanStart_Anonymous_IsRejected()
    {
        var res = await _anon.PostAsync("/api/vector/scan/start", null);
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ManufacturingSnapshot_WithoutSignature_IsRejected()
    {
        var res = await _anon.GetAsync("/api/manufacturing/products/1/versions/1");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ManufacturingSnapshot_BadSignature_IsRejected()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/manufacturing/products/1/versions/1");
        req.Headers.Add("X-Plm-Signature", "sha256=" + new string('0', 64));

        var res = await _anon.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ManufacturingSnapshot_ValidSignature_IsAccepted()
    {
        var path = "/api/manufacturing/products/1/versions/1";
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add("X-Plm-Signature", Sign($"GET\n{path}"));

        var res = await _anon.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        // 通过验签后进入业务逻辑：该版本不存在时返回 code=404（而不是 401）
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("code").GetInt32().Should().Be(404);
    }
}

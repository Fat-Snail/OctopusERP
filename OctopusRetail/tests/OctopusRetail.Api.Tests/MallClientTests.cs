using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusRetail.Api.Services;
using System.Net;
using System.Text;

namespace OctopusRetail.Api.Tests;

/// <summary>PlmClient / WmsClient 跨系统调用契约测试（假 HttpMessageHandler）。</summary>
public class MallClientTests
{
    private sealed record Call(string Method, string Path, string? PlmSig, string? InternalSecret, string? Body);

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Call> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            Calls.Add(new Call(req.Method.Method, req.RequestUri!.AbsolutePath,
                req.Headers.TryGetValues("X-Plm-Signature", out var p) ? p.First() : null,
                req.Headers.TryGetValues("X-Internal-Secret", out var s) ? s.First() : null,
                body));
            return responder(req);
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler) { Timeout = TimeSpan.FromSeconds(5) };
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (PlmClient Plm, WmsClient Wms) Build(RecordingHandler handler)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Retail:PlmBaseUrl"] = "http://fake-plm",
            ["Retail:WmsBaseUrl"] = "http://fake-wms",
            ["Webhooks:PlmSecret"] = "plm-shared-secret-dev",
            ["InternalApi:SharedSecret"] = "retail-internal-secret-dev",
        }).Build();
        var env = new HostingEnvironment { EnvironmentName = "Test" };
        var factory = new FakeFactory(handler);
        return (new PlmClient(factory, cfg, env, NullLogger<PlmClient>.Instance),
                new WmsClient(factory, cfg, env, NullLogger<WmsClient>.Instance));
    }

    [Fact]
    public async Task PlmClient_SignsBatchRequest_AndParsesProduct()
    {
        var handler = new RecordingHandler(_ => Json(
            """{"code":200,"msg":"ok","data":[{"productId":5,"productName":"测试品","skus":[{"skuId":7,"skuCode":"S7","price":10}]}]}"""));
        var (plm, _) = Build(handler);

        var dto = await plm.GetProductAsync(5);

        dto.Should().NotBeNull();
        dto!.ProductId.Should().Be(5);
        dto.Skus.Should().ContainSingle().Which.SkuCode.Should().Be("S7");

        var call = handler.Calls.Single();
        call.Method.Should().Be("POST");
        call.Path.Should().EndWith("/api/product/internal/batch");
        call.PlmSig.Should().StartWith("sha256=");
        call.Body.Should().Contain("\"ProductIds\":[5]");
    }

    [Fact]
    public async Task WmsClient_SendsInternalSecret_AndParsesRows()
    {
        var handler = new RecordingHandler(_ => Json(
            """{"code":200,"msg":"ok","data":[{"inventoryId":11,"productCode":"S7","quantity":100,"lockedQuantity":0,"availableQuantity":100,"warehouseId":1}]}"""));
        var (_, wms) = Build(handler);

        var rows = await wms.GetRowsByProductAsync(5);

        rows.Should().ContainSingle();
        rows[0].InventoryId.Should().Be(11);
        rows[0].AvailableQuantity.Should().Be(100);
        handler.Calls.Single().InternalSecret.Should().Be("retail-internal-secret-dev");
    }

    [Fact]
    public async Task WmsClient_FreezeDelta_ReturnsUpdatedRow()
    {
        var handler = new RecordingHandler(_ => Json(
            """{"code":200,"msg":"ok","data":{"inventoryId":11,"productCode":"S7","quantity":100,"lockedQuantity":5,"availableQuantity":95,"warehouseId":1}}"""));
        var (_, wms) = Build(handler);

        var row = await wms.FreezeDeltaAsync(11, 5);

        row.Should().NotBeNull();
        row!.LockedQuantity.Should().Be(5);
        var call = handler.Calls.Single();
        call.Path.Should().EndWith("/api/inventory/internal/11/freeze-delta");
        call.Body.Should().Contain("\"delta\":5");
    }

    [Fact]
    public async Task PlmClient_Search_ReturnsRows_AndSigns()
    {
        var handler = new RecordingHandler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/product/internal/search")
            ? Json("""{"code":200,"msg":"ok","data":{"rows":[{"productId":5,"productName":"测试品"}],"total":1}}""")
            : Json("""{"code":404,"data":null}"""));
        var (plm, _) = Build(handler);

        var result = await plm.SearchProductsAsync("测试", 1, 20);

        result.Rows.Should().ContainSingle().Which.ProductId.Should().Be(5);
        result.Total.Should().Be(1);
        var call = handler.Calls.Single();
        call.Path.Should().EndWith("/api/product/internal/search");
        call.PlmSig.Should().StartWith("sha256=");
    }
}
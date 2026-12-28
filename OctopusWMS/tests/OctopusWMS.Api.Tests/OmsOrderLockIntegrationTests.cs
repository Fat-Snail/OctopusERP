using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace OctopusWMS.Api.Tests;

/// <summary>WMS 库存查询展示 OMS 订单锁库数量，并可下钻订单/归属公司/销售人员。</summary>
public class OmsOrderLockIntegrationTests : IClassFixture<OmsLockWmsFactory>
{
    private readonly HttpClient _client;
    public OmsOrderLockIntegrationTests(OmsLockWmsFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task InventoryList_AnnotatesOrderLockQtyFromOms()
    {
        var resp = await _client.GetAsync("/api/inventory?keyword=MC-FRXX-LM-054-A&pageNum=1&pageSize=20");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        var row = rows[0];
        row.GetProperty("warehouseCode").GetString().Should().Be("WH-YIWU-01");
        row.GetProperty("orderLockQty").GetInt32().Should().Be(8);
    }

    [Fact]
    public async Task Detail_ReturnsOrderCompanyAndSalesperson()
    {
        var resp = await _client.GetAsync("/api/oms-order-locks/detail?sku=MC-FRXX-LM-054-A&warehouseCode=WH-YIWU-01");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("totalQuantity").GetInt32().Should().Be(8);
        var first = data.GetProperty("rows")[0];
        first.GetProperty("orderNo").GetString().Should().Be("OMS-DEMO-LOCK-HELD");
        first.GetProperty("ownerCompany").GetString().Should().Be("章鱼科技有限公司");
        first.GetProperty("salesName").GetString().Should().Be("李四");
    }

    private async Task<List<JsonElement>> GetRowsAsync(string? orderDir, int pageSize = 50, int pageNum = 1)
    {
        var qs = $"?orderBy=orderLockQty&orderDir={orderDir}&pageSize={pageSize}&pageNum={pageNum}";
        var resp = await _client.GetAsync("/api/inventory" + qs);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Select(r => r.Clone()).ToList();
    }

    [Fact]
    public async Task InventoryList_OrderByOrderLockQty_SortsAcrossAllMatchingRows()
    {
        var desc = (await GetRowsAsync("desc"))
            .Select(r => r.GetProperty("orderLockQty").GetInt32()).ToList();
        desc.Should().BeInDescendingOrder();
        desc.Take(3).Should().Equal(12, 8, 3);

        var asc = (await GetRowsAsync("asc"))
            .Select(r => r.GetProperty("orderLockQty").GetInt32()).ToList();
        asc.Should().BeInAscendingOrder();
        asc.TakeLast(3).Should().Equal(3, 8, 12);
    }

    [Fact]
    public async Task InventoryList_OrderByOrderLockQty_PaginatesAfterSorting()
    {
        var p1 = (await GetRowsAsync("desc", 2, 1))
            .Select(r => r.GetProperty("orderLockQty").GetInt32()).ToList();
        var p2 = (await GetRowsAsync("desc", 2, 2))
            .Select(r => r.GetProperty("orderLockQty").GetInt32()).ToList();
        p1.Should().Equal(12, 8);
        p2.Should().Equal(3, 0);
    }
}

/// <summary>以确定性 OMS 契约桩验证 WMS 的跨系统锁库反查与签名。</summary>
public sealed class OmsLockWmsFactory : WmsTestFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Webhooks:OmsBaseUrl"] = "http://oms.test",
            ["Webhooks:OmsSecret"] = "oms-webhook-secret-dev",
        }));
        builder.ConfigureServices(services =>
        {
            foreach (var d in services.Where(s => s.ServiceType == typeof(IHttpClientFactory)).ToList())
                services.Remove(d);
            services.AddSingleton<IHttpClientFactory>(new OmsLockStubHttpClientFactory());
        });
    }
}

public sealed class OmsLockStubHttpClientFactory : IHttpClientFactory
{
    private const string Secret = "oms-webhook-secret-dev";
    public HttpClient CreateClient(string name) => new(new OmsLockStubHandler(), disposeHandler: false);

    private sealed class OmsLockStubHandler : HttpMessageHandler
    {
        private static readonly Dictionary<string, int> StockedLocks = new()
        {
            ["MC-FRXX-LM-054-A|WH-YIWU-01"] = 8,
            ["TQ-ETWJ-QC-044-1|WH-YIWU-01"] = 3,
            ["TQ-ETWJ-WO-014-1|WH-YIWU-01"] = 12,
        };

        private static string BuildSummary(string body)
        {
            using var doc = JsonDocument.Parse(body);
            var data = new Dictionary<string, int>();
            if (doc.RootElement.TryGetProperty("keys", out var keys) && keys.ValueKind == JsonValueKind.Array)
            {
                foreach (var key in keys.EnumerateArray())
                {
                    var sku = key.GetProperty("sku").GetString();
                    var wh = key.GetProperty("warehouseCode").GetString();
                    var composite = $"{sku}|{wh}";
                    data[composite] = StockedLocks.GetValueOrDefault(composite);
                }
            }
            return JsonSerializer.Serialize(new { code = 200, msg = "ok", data });
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
            var expected = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
            if (request.Headers.TryGetValues("X-Oms-Signature", out var sigs) && sigs.FirstOrDefault() == expected)
            {
                var path = request.RequestUri?.AbsolutePath ?? "";
                var payload = path.EndsWith("/summary", StringComparison.Ordinal)
                    ? BuildSummary(body)
                    : """
                      {"code":200,"msg":"ok","data":{"sku":"MC-FRXX-LM-054-A","warehouseCode":"WH-YIWU-01","totalQuantity":8,
                      "rows":[{"lockId":1,"orderId":9733,"orderNo":"OMS-DEMO-LOCK-HELD","customerName":"锁库演示买家","shopName":"易潮玩阿里店01",
                      "channelSkuCode":"MC-FRXX-LM-054-A","warehouseCode":"WH-YIWU-01","quantity":2,"lockedAt":"2026-12-27T09:08:55Z",
                      "expiresAt":"2026-12-27T09:38:55Z","orderStatus":"created","salesName":"李四","ownerCompany":"章鱼科技有限公司",
                      "ownerDept":"技术部","groupNo":null}]}}
                      """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":401,"msg":"签名验证失败","data":null}""", Encoding.UTF8, "application/json"),
            };
        }
    }
}

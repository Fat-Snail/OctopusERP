using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Text;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>租户管理员不再按 admin 通配看全量订单，而是按 UMC DataScope 用户集合过滤。</summary>
public class OrderTenantScopeTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task YiYouAdmin_SeesOnlyUsersInUmcDataScope()
    {
        using var baseFactory = new OmsTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Webhooks:UmcBaseUrl", "http://umc.scope.test");
            builder.UseSetting("InternalApi:SharedSecret", "retail-internal-secret-dev");
            builder.ConfigureServices(s =>
            {
                s.RemoveAll<IHttpClientFactory>();
                s.AddSingleton<IHttpClientFactory>(new ScopeFactory());
            });
        });
        using var client = factory.CreateClient();

        var req = new HttpRequestMessage(HttpMethod.Get, "/api/order?pageSize=100");
        req.Headers.Add("X-Test-Role", "yiyi_admin");
        req.Headers.Add("X-Test-UserId", "510");
        var resp = await client.SendAsync(req);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.ToString());
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty("UMC 数据范围包含 CreatedBy=3 的易尤订单");
        rows.Should().OnlyContain(x => x.GetProperty("createdBy").GetInt64() == 3);

        var other = rows[0].GetProperty("orderId").GetInt64();
        var own = await client.SendAsync(reqFor($"/api/order/{other}", "yiyi_admin", "510"));
        using var detail = JsonDocument.Parse(await own.Content.ReadAsStringAsync());
        detail.RootElement.GetProperty("code").GetInt32().Should().Be(200, "范围内部订单可读");
        var otherId = (await FindOrderCreatedByAsync(client, 1));
        var denied = await client.SendAsync(reqFor($"/api/order/{otherId}", "yiyi_admin", "510"));
        using var deniedDoc = JsonDocument.Parse(await denied.Content.ReadAsStringAsync());
        deniedDoc.RootElement.GetProperty("code").GetInt32().Should().Be(404, "范围外订单不能被详情接口越权读取");
    }

    private static async Task<long> FindOrderCreatedByAsync(HttpClient client, long creator)
    {
        var req = reqFor("/api/order?pageSize=100", "admin", "1");
        using var doc = JsonDocument.Parse(await (await client.SendAsync(req)).Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .First(x => x.GetProperty("createdBy").GetInt64() == creator).GetProperty("orderId").GetInt64();
    }

    private static HttpRequestMessage reqFor(string url, string role, string user)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-Test-Role", role);
        req.Headers.Add("X-Test-UserId", user);
        return req;
    }

    private sealed class ScopeFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(), disposeHandler: false);
    }

    private sealed class Handler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            string body;
            if (path == "/api/internal/users/scoped-user-ids")
                body = """{"code":200,"msg":"ok","data":{"userId":510,"all":false,"userIds":[3]}}""";
            else if (path == "/api/internal/users/batch")
                body = """{"code":200,"msg":"ok","data":[]}""";
            else
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}

using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Text;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

/// <summary>易尤租户管理员只能看本集团部门树/成员归属的客户，不能把 CRM 全量当管理后台。</summary>
public class CustomerTenantScopeTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task YiYouAdmin_CustomerListAndDetail_AreLimitedToUmcDepartmentTree()
    {
        using var baseFactory = new CrmTestFactory();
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

        var list = await client.SendAsync(Request("/api/customer?size=100", "yiyi_admin", 510));
        using var listDoc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        listDoc.RootElement.GetProperty("code").GetInt32().Should().Be(200, listDoc.RootElement.ToString());
        var rows = listDoc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Select(x => x.GetProperty("customerId").GetInt64()).Should().BeSubsetOf([30L, 31L, 32L]);

        var ownDetail = await client.SendAsync(Request("/api/customer/30", "yiyi_admin", 510));
        using var ownDoc = JsonDocument.Parse(await ownDetail.Content.ReadAsStringAsync());
        ownDoc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var otherDetail = await client.SendAsync(Request("/api/customer/1", "yiyi_admin", 510));
        using var otherDoc = JsonDocument.Parse(await otherDetail.Content.ReadAsStringAsync());
        otherDoc.RootElement.GetProperty("code").GetInt32().Should().Be(404, "公海客户不属于易尤租户范围");

        var adminList = await client.SendAsync(Request("/api/customer?size=100", "admin", 1));
        using var adminDoc = JsonDocument.Parse(await adminList.Content.ReadAsStringAsync());
        adminDoc.RootElement.GetProperty("data").GetProperty("rows").GetArrayLength().Should().BeGreaterThan(rows.Count);
    }

    private static HttpRequestMessage Request(string url, string role, long userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Test-Role", role);
        request.Headers.Add("X-Test-UserId", userId.ToString());
        return request;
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
            if (path != "/api/internal/users/scoped-user-ids")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                });
            const string payload = """
                {"code":200,"msg":"ok","data":{"userId":510,"all":false,"scope":2,
                 "deptIds":[500,501,502,503,504,505,506,507],"userIds":[510,511,512]}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            });
        }
    }
}

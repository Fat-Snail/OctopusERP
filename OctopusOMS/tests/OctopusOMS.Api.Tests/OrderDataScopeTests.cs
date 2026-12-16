using FluentAssertions;
using OctopusCommon.Seeding;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// OMS 订单数据范围（行级权限）回归。
///
/// 修复前：OrderController.List 直接透传前端 createdBy，任何登录用户都能看全公司订单；
/// 李四（易尤业务员）登录 OMS 看到全部订单，数据权限没分清。
/// 修复后：服务端按当前用户角色强制范围——yiyi_sales 仅本人（CreatedBy=sub），
/// admin/租户管理员全量；列表、详情、履约聚合、写操作统一收紧，前端传参不可绕过。
/// </summary>
public class OrderDataScopeTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OrderDataScopeTests(OmsTestFactory factory) => _client = factory.CreateClient();

    private static HttpRequestMessage Req(HttpMethod m, string url, string? role, string? userId, object? body = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static JsonDocument Doc(HttpResponseMessage r) =>
        JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());

    private static List<JsonElement> Rows(JsonDocument doc) =>
        doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();

    private static long Code(JsonDocument doc) =>
        doc.RootElement.GetProperty("code").GetInt64();

    [Fact]
    public async Task SalesUser_List_OnlySeesOwnOrders()
    {
        // 李四 = yiyi_sales + sub=3；其订单 CreatedBy=3（种子 9601~9603）
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/order?pageSize=100", "yiyi_sales", "3"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        var rows = Rows(doc);
        rows.Should().NotBeEmpty("李四应有自己的成交订单");
        rows.Should().OnlyContain(r => r.GetProperty("createdBy").GetInt64() == DemoCompanyProfile.SalesRepLiSiUserId);
    }

    [Fact]
    public async Task SalesUser_CannotBypassScopeViaCreatedByParam()
    {
        // 前端传他人的 createdBy=1，服务端范围应覆盖，仍只见本人订单
        var resp = await _client.SendAsync(
            Req(HttpMethod.Get, "/api/order?pageSize=100&createdBy=1", "yiyi_sales", "3"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        Rows(doc).Should().OnlyContain(r => r.GetProperty("createdBy").GetInt64() == DemoCompanyProfile.SalesRepLiSiUserId);
    }

    [Fact]
    public async Task Admin_List_SeesAllIncludingOthers()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/order?pageSize=100", "admin", "1"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        var rows = Rows(doc);
        rows.Should().Contain(r => r.GetProperty("createdBy").GetInt64() == DemoCompanyProfile.SalesRepLiSiUserId,
            "admin 应能看到李四订单");
        rows.Should().Contain(r => r.GetProperty("createdBy").GetInt64() != DemoCompanyProfile.SalesRepLiSiUserId,
            "admin 应能看到其他业务员的订单");
    }

    [Fact]
    public async Task SalesUser_Detail_OfOthersOrder_Is404()
    {
        // 找一张非李四订单（admin 视角），业务员直接按 ID 访问应被拒
        long otherId;
        using (var adminDoc = Doc(await _client.SendAsync(Req(HttpMethod.Get, "/api/order?pageSize=100", "admin", "1"))))
        {
            var other = Rows(adminDoc).First(r => r.GetProperty("createdBy").GetInt64() != DemoCompanyProfile.SalesRepLiSiUserId);
            otherId = other.GetProperty("orderId").GetInt64();
        }

        var resp = await _client.SendAsync(
            Req(HttpMethod.Get, $"/api/order/{otherId}", "yiyi_sales", "3"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        Code(doc).Should().Be(404, "业务员不应看到他人订单详情");
    }

    [Fact]
    public async Task SalesUser_Detail_OfOwnOrder_IsOk()
    {
        var ownId = DemoCompanyProfile.OrderIdFor(DemoCompanyProfile.LiSiOrders[0].ExternalOrderNo);
        var resp = await _client.SendAsync(
            Req(HttpMethod.Get, $"/api/order/{ownId}", "yiyi_sales", "3"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        Code(doc).Should().Be(200);
        doc.RootElement.GetProperty("data").GetProperty("orderId").GetInt64().Should().Be(ownId);
    }

    [Fact]
    public async Task SalesUser_Fulfillment_OfOthersOrder_Is404()
    {
        long otherId;
        using (var adminDoc = Doc(await _client.SendAsync(Req(HttpMethod.Get, "/api/order?pageSize=100", "admin", "1"))))
        {
            var other = Rows(adminDoc).First(r => r.GetProperty("createdBy").GetInt64() != DemoCompanyProfile.SalesRepLiSiUserId);
            otherId = other.GetProperty("orderId").GetInt64();
        }

        var resp = await _client.SendAsync(
            Req(HttpMethod.Get, $"/api/order/{otherId}/fulfillment", "yiyi_sales", "3"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        Code(doc).Should().Be(404);
    }

    [Fact]
    public async Task SalesUser_Write_OnOthersOrder_Is404()
    {
        long otherId;
        using (var adminDoc = Doc(await _client.SendAsync(Req(HttpMethod.Get, "/api/order?pageSize=100", "admin", "1"))))
        {
            var other = Rows(adminDoc).First(r => r.GetProperty("createdBy").GetInt64() != DemoCompanyProfile.SalesRepLiSiUserId);
            otherId = other.GetProperty("orderId").GetInt64();
        }

        // 真实李四 = editor（有 OrderManage 权限码）+ yiyi_sales（仅本人范围）
        var resp = await _client.SendAsync(
            Req(HttpMethod.Put, $"/api/order/{otherId}/cancel", "editor,yiyi_sales", "3", new { reason = "越权测试" }));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        Code(doc).Should().Be(404, "业务员不应能操作他人订单");
    }
}

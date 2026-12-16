using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;
using OctopusFIN.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// FIN 凭证服务端数据范围回归（与 OMS 订单范围同一类问题）。
///
/// 背景：李四本地角色 sales（业务员视角），但 UMC 平台角色 editor 带 VoucherRead 权限码，
/// 此前 VoucherController.List 只校验权限码、无服务端数据范围，导致李四看到全公司凭证。
/// 本组锁定：业务员仅见本人 SalesRepId 凭证；总裁/会计全量；越权详情/写操作 404。
/// 口径与 BiService 销售看板一致（分录 SalesRepId），不信任前端传参。
/// </summary>
public class VoucherDataScopeTests : IClassFixture<FinTestFactory>
{
    private readonly FinTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public VoucherDataScopeTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static HttpRequestMessage Req(HttpMethod m, string url, string role, string userId) =>
        new(m, url)
        {
            Headers = { { "X-Test-Role", role }, { "X-Test-UserId", userId } }
        };

    private static async Task<JsonElement> DataAsync(HttpResponseMessage resp)
    {
        using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        return doc!.RootElement.GetProperty("data").Clone();
    }

    private FinDbContext NewDb() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<FinDbContext>();

    // ── 服务层：数据范围判定 ──────────────────────────────

    [Fact]
    public async Task Scope_SalesUser_RestrictedToSelf()
    {
        using var scope = _factory.Services.CreateScope();
        var perm = scope.ServiceProvider.GetRequiredService<FinPermissionService>();

        var lisiScope = await perm.GetScopedSalesRepIdAsync(DemoCompanyProfile.SalesRepLiSiUserId);
        lisiScope.Should().Be(DemoCompanyProfile.SalesRepLiSiUserId);

        // 总裁(admin/zhangsan)、会计(editor=5)均不收紧
        (await perm.GetScopedSalesRepIdAsync(1)).Should().BeNull();
        (await perm.GetScopedSalesRepIdAsync(2)).Should().BeNull();
        (await perm.GetScopedSalesRepIdAsync(5)).Should().BeNull();
    }

    [Fact]
    public async Task ScopedList_Sales_SeesOnlyOwnVouchers()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<VoucherService>();
        var me = DemoCompanyProfile.SalesRepLiSiUserId;

        var (all, allTotal) = await svc.GetListAsync(null, null, null, 1, 1000);
        var (mine, mineTotal) = await svc.GetListAsync(null, null, null, 1, 1000, me);

        mineTotal.Should().BeGreaterThan(0);
        mineTotal.Should().BeLessThan(allTotal);
        mine.Should().OnlyContain(v =>
            v.Entries.Any(e => e.SalesRepId == me) || (v.Source == "manual" && v.CreatedBy == me));
        // 期初凭证(CreatedBy=1, manual)不可见
        mine.Should().NotContain(v => v.VoucherId == 1);
    }

    // ── HTTP 层：列表 / 详情 / 越权 ────────────────────────

    [Fact]
    public async Task Http_Sales_List_Restricted_Admin_Full()
    {
        var me = DemoCompanyProfile.SalesRepLiSiUserId.ToString();

        var adminData = await DataAsync(await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher", "admin", "1")));
        var lisiData = await DataAsync(await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher", "editor", me)));

        var adminTotal = adminData.GetProperty("total").GetInt32();
        var lisiTotal = lisiData.GetProperty("total").GetInt32();
        lisiTotal.Should().BeGreaterThan(0);
        lisiTotal.Should().BeLessThan(adminTotal);

        foreach (var row in lisiData.GetProperty("rows").EnumerateArray())
        {
            var entries = row.GetProperty("entries").EnumerateArray();
            var hasOwn = entries.Any(e => e.TryGetProperty("salesRepId", out var s)
                                          && s.ValueKind == JsonValueKind.Number
                                          && s.GetInt64() == DemoCompanyProfile.SalesRepLiSiUserId);
            var source = row.GetProperty("source").GetString();
            var createdBy = row.GetProperty("createdBy").GetInt64();
            (hasOwn || (source == "manual" && createdBy == DemoCompanyProfile.SalesRepLiSiUserId)).Should().BeTrue();
        }
    }

    [Fact]
    public async Task Http_Sales_OthersVoucher_DetailAndSource_404()
    {
        // 期初凭证：Source=manual 但 CreatedBy=1，业务员不可见
        var detail = await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher/1", "editor",
            DemoCompanyProfile.SalesRepLiSiUserId.ToString()));
        using var d1 = await detail.Content.ReadFromJsonAsync<JsonDocument>(Json);
        d1!.RootElement.GetProperty("code").GetInt32().Should().Be(404);

        var source = await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher/1/source", "editor",
            DemoCompanyProfile.SalesRepLiSiUserId.ToString()));
        using var d2 = await source.Content.ReadFromJsonAsync<JsonDocument>(Json);
        d2!.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task Http_Sales_OthersVoucher_PostIs404()
    {
        // 期初凭证已过账，正常 Post 会返回 400（状态不允许）；
        // 数据范围收紧后应先被 404 拦截，证明越权写操作被拒。
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/voucher/1/post", "editor",
            DemoCompanyProfile.SalesRepLiSiUserId.ToString()));
        using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task Http_Admin_OthersVoucher_Detail200()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher/1", "admin", "1"));
        using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusCommon.Security;
using OctopusCommon.Services;
using OctopusUMC.Api.DTOs;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// V2 P0：UMC 批量用户读接口 + 各系统共用的只读客户端。
///
/// 这里是「操作人从数字 ID 变成姓名（部门）」的前置：
/// 原内部控制器只有建号/认领两个写端点，下游拿不到任何用户主数据。
/// </summary>
public class InternalUserBatchTests : IClassFixture<InternalUserApiFactory>
{
    private const string Secret = "retail-internal-secret-dev";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _client;

    public InternalUserBatchTests(InternalUserApiFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostBatchAsync(
        HttpClient client, object body, string? secret)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/users/batch")
        {
            Content = JsonContent.Create(body),
        };
        if (secret is not null) req.Headers.Add("X-Internal-Secret", secret);
        var resp = await client.SendAsync(req);
        return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task WithSecret_ReturnsDisplayFields_AndPrimaryDeptOnly()
    {
        var (status, json) = await PostBatchAsync(
            _client, new { userIds = new long[] { 2, 999 } }, Secret);

        status.Should().Be(HttpStatusCode.OK);
        var response = JsonSerializer.Deserialize<ApiResponse<List<InternalUserDto>>>(json, JsonOpts)!;
        response.Code.Should().Be(200, response.Msg);

        var rows = response.Data!;
        rows.Should().ContainSingle();
        var zhangsan = rows[0];
        zhangsan.UserId.Should().Be(2);
        zhangsan.UserName.Should().Be("zhangsan");
        zhangsan.NickName.Should().Be("张三");
        // 张三跨公司兼任，取 IsPrimary=true 的章鱼科技技术部，而非海星技术部
        zhangsan.DeptName.Should().Be("技术部");
        zhangsan.CompanyName.Should().Be("章鱼科技有限公司");
        zhangsan.Status.Should().Be(1);
        zhangsan.UserType.Should().Be("employee");

        json.Should().NotContain("PasswordHash", "不能泄露密码哈希");
        json.Should().NotContain("KcSub", "不能泄露 Keycloak sub");
        json.Should().NotContain("PhoneNumber", "不能泄露手机号");
        json.Should().NotContain("Email", "不能泄露邮箱");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-the-right-secret")]
    public async Task WithoutValidSecret_IsRejectedWith401(string? secret)
    {
        var (status, json) = await PostBatchAsync(_client, new { userIds = new long[] { 1 } }, secret);

        status.Should().Be(HttpStatusCode.OK, "内部接口沿用 200 + code 的响应包装");
        var response = JsonSerializer.Deserialize<ApiResponse<List<InternalUserDto>>>(json, JsonOpts)!;
        response.Code.Should().Be(401);
        response.Data.Should().BeNull();
    }

    [Fact]
    public async Task EmptyAndInvalidIds_ReturnEmptyList()
    {
        var (_, json) = await PostBatchAsync(
            _client, new { userIds = new long[] { 0, -1 } }, Secret);
        var response = JsonSerializer.Deserialize<ApiResponse<List<InternalUserDto>>>(json, JsonOpts)!;

        response.Code.Should().Be(200);
        response.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task SharedClient_SendsSecret_AndParsesSnapshot()
    {
        string? seenHeader = null;
        string? seenPath = null;
        var handler = new StubHandler(req =>
        {
            seenHeader = req.Headers.GetValues("X-Internal-Secret").FirstOrDefault();
            seenPath = req.RequestUri?.AbsolutePath;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"code":200,"msg":"ok","data":[{"userId":3,"userName":"lisi","nickName":"李四","deptId":3,"deptName":"技术部","status":1,"userType":"employee"}]}""",
                    Encoding.UTF8, "application/json"),
            };
        });

        var service = new UmcUserService(
            new StubFactory(handler), Config("http://umc.test:5001"),
            NullLogger<UmcUserService>.Instance, "BATCH-OK-TEST");

        var rows = await service.GetBatchAsync([3]);

        rows.Should().ContainSingle();
        rows[0].NickName.Should().Be("李四");
        rows[0].DeptName.Should().Be("技术部");
        seenHeader.Should().Be(Secret);
        seenPath.Should().Be("/api/internal/users/batch");
        CrossSystemStatus.Snapshot("BATCH-OK-TEST")
            .Should().ContainSingle(x => x.Target == "UMC" && x.LastError == null);
    }

    [Fact]
    public async Task SharedClient_WhenUmcFails_ReturnsEmptyAndRecordsStatus()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("UMC down"));
        var service = new UmcUserService(
            new StubFactory(handler), Config("http://umc.test:5001"),
            NullLogger<UmcUserService>.Instance, "BATCH-FAIL-TEST");

        var rows = await service.GetBatchAsync([1]);

        rows.Should().BeEmpty("UMC 不可达时必须降级，不能阻塞业务列表");
        CrossSystemStatus.Snapshot("BATCH-FAIL-TEST")
            .Should().ContainSingle(x => x.Target == "UMC" && x.LastError!.Contains("UMC down"));
    }

    [Fact]
    public async Task SharedClient_WithoutSecret_FailsClosedWithoutHttpCall()
    {
        var called = false;
        var handler = new StubHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Webhooks:UmcBaseUrl"] = "http://umc.test:5001",
            }!)
            .Build();
        var service = new UmcUserService(
            new StubFactory(handler), config,
            NullLogger<UmcUserService>.Instance, "BATCH-NOSECRET-TEST");

        var rows = await service.GetBatchAsync([1]);

        rows.Should().BeEmpty();
        called.Should().BeFalse("没有内部密钥时不能带着默认值去调 UMC");
    }

    // ── 权限策略对外暴露（WMS 等下游替换只读诊断） ──────────

    private static async Task<(HttpStatusCode Status, string Body)> PostPolicyAsync(
        HttpClient client, object body, string? secret)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/users/effective-policy")
        {
            Content = JsonContent.Create(body),
        };
        if (secret is not null) req.Headers.Add("X-Internal-Secret", secret);
        var resp = await client.SendAsync(req);
        return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Policy_Admin_IsAll_WithSensitiveView()
    {
        var (status, json) = await PostPolicyAsync(_client, new { userId = 1L }, Secret);
        status.Should().Be(HttpStatusCode.OK);
        var response = JsonSerializer.Deserialize<ApiResponse<InternalEffectivePolicyDto>>(json, JsonOpts)!;
        response.Code.Should().Be(200, response.Msg);
        response.Data!.All.Should().BeTrue();
        response.Data.CanViewSensitive.Should().BeTrue();
        response.Data.FieldsMode.Should().Be("full");
    }

    [Fact]
    public async Task Policy_Editor_IsDeptScope_WithoutSensitiveView()
    {
        var (_, json) = await PostPolicyAsync(_client, new { userId = 5L }, Secret);
        var response = JsonSerializer.Deserialize<ApiResponse<InternalEffectivePolicyDto>>(json, JsonOpts)!;
        response.Code.Should().Be(200, response.Msg);
        response.Data!.Scope.Should().Be(3);
        response.Data.All.Should().BeFalse();
        response.Data.DeptIds.Should().Contain(5L);
        response.Data.CanViewSensitive.Should().BeFalse();
        response.Data.FieldsMode.Should().Be("masked");
    }

    [Fact]
    public async Task ScopedUserIds_TenantAdmin_IsLimitedToOwnDepartmentTree()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/users/scoped-user-ids")
        {
            Content = JsonContent.Create(new { userId = 510L }),
        };
        req.Headers.Add("X-Internal-Secret", Secret);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadAsStringAsync();
        var parsed = JsonSerializer.Deserialize<ApiResponse<InternalScopedUsersDto>>(body, JsonOpts)!;
        parsed.Code.Should().Be(200, parsed.Msg);
        parsed.Data!.All.Should().BeFalse();
        parsed.Data.UserIds.Should().Contain([510L, 511L, 512L]);
        parsed.Data.UserIds.Should().NotContain(1L, "其他公司的管理员不属于易尤集团范围");
        parsed.Data.UserIds.Should().NotContain(3L, "李四没有易尤部门归属，不能仅凭业务员角色进入租户可见用户集合");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-the-right-secret")]
    public async Task Policy_WithoutValidSecret_IsRejected(string? secret)
    {
        var (status, json) = await PostPolicyAsync(_client, new { userId = 1L }, secret);
        status.Should().Be(HttpStatusCode.OK, "内部接口沿用 200 + code 的响应包装");
        var response = JsonSerializer.Deserialize<ApiResponse<InternalEffectivePolicyDto>>(json, JsonOpts)!;
        response.Code.Should().Be(401);
    }

    [Fact]
    public async Task SharedClient_ParsesPolicy_AndSendsSecret()
    {
        string? seenHeader = null;
        string? seenPath = null;
        var handler = new StubHandler(req =>
        {
            seenHeader = req.Headers.GetValues("X-Internal-Secret").FirstOrDefault();
            seenPath = req.RequestUri?.AbsolutePath;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"code":200,"msg":"ok","data":{"userId":5,"scope":3,"all":false,"onlySelf":false,"deptIds":[5],"canViewSensitive":false,"fieldsMode":"masked"}}""",
                    Encoding.UTF8, "application/json"),
            };
        });
        var service = new UmcUserService(
            new StubFactory(handler), Config("http://umc.test:5001"),
            NullLogger<UmcUserService>.Instance, "POLICY-TEST");

        var policy = await service.GetEffectivePolicyAsync(5);

        policy.Should().NotBeNull();
        policy!.Scope.Should().Be(3);
        policy.CanViewSensitive.Should().BeFalse();
        seenHeader.Should().Be(Secret);
        seenPath.Should().Be("/api/internal/users/effective-policy");
        CrossSystemStatus.Snapshot("POLICY-TEST")
            .Should().ContainSingle(x => x.Target == "UMC" && x.LastError == null);
    }

    private static IConfiguration Config(string baseUrl) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Webhooks:UmcBaseUrl"] = baseUrl,
                [InternalApiSecret.ConfigKey] = Secret,
            }!)
            .Build();

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handle(request));
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}

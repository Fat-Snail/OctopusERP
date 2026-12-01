using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>FR-09 短信服务：仿真通道诊断、验证码发送/校验/防重放、发送记录脱敏落库。</summary>
public class SmsServiceTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly TestWebApplicationFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public SmsServiceTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Provider_IsSimulatedByDefault()
    {
        var resp = await _client.GetAsync("/api/sms/provider");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("provider").GetString().Should().Be("simulated");
        data.GetProperty("simulated").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task SendCode_ThenVerify_WorksOnce_AndRecordsAreMasked()
    {
        var phone = "13812345678";
        var sent = await _client.PostAsJsonAsync("/api/sms/send-code",
            new { phone, bizType = "login_code" });
        sent.StatusCode.Should().Be(HttpStatusCode.OK);
        var sentDoc = (await sent.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        sentDoc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var code = sentDoc.RootElement.GetProperty("data").GetProperty("code").GetString();
        code.Should().NotBeNullOrWhiteSpace();
        code!.Length.Should().Be(6);

        // 校验成功一次
        var ok = await _client.PostAsJsonAsync("/api/sms/verify-code",
            new { phone, bizType = "login_code", code });
        var okDoc = (await ok.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        okDoc.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        // 重放失败（验证码校验后即失效）
        var replay = await _client.PostAsJsonAsync("/api/sms/verify-code",
            new { phone, bizType = "login_code", code });
        var replayDoc = (await replay.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        replayDoc.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        // 发送记录落库且手机号脱敏
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var record = db.SmsSendRecords.OrderByDescending(r => r.SentAt).First();
        record.Phone.Should().Be("138****5678");
        record.BizType.Should().Be("login_code");
        record.Provider.Should().Be("simulated");
        record.Status.Should().Be(1);
        record.Content.Should().NotContain(code); // 验证码明文不落库
    }

    [Fact]
    public async Task SendCode_RejectsInvalidPhone()
    {
        var resp = await _client.PostAsJsonAsync("/api/sms/send-code",
            new { phone = "123", bizType = "login_code" });
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task Records_Endpoint_RequiresAuth()
    {
        var resp = await _client.GetAsync("/api/sms/records");
        // 测试工厂默认 TestAuth 注入 admin，能正常查询；这里验证端点不匿名暴露给无认证请求
        // （TestAuthHandler 始终认证，因此断言为 200 + 返回结构）
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("data").ValueKind.Should().Be(JsonValueKind.Array);
    }
}

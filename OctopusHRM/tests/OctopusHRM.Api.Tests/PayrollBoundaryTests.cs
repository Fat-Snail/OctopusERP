using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusHRM.Api.Tests;

/// <summary>FR-15：算薪公式与状态机高风险边界补强（税基、离职排除、重复计算、审批守卫）。</summary>
public class PayrollBoundaryTests : IClassFixture<HrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public PayrollBoundaryTests(HrmTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<long> StartRunAsync(int year, int month)
    {
        var resp = await _client.PostAsJsonAsync("/api/payroll/start", new { year, month });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data").GetProperty("payrollRunId").GetInt64();
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(2026, -1)]
    public async Task StartRun_InvalidMonth_Returns400(int year, int month)
    {
        var resp = await _client.PostAsJsonAsync("/api/payroll/start", new { year, month });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("月份");
    }

    [Fact]
    public async Task CalculateRun_SalaryFormula_MatchesExpectedTaxAndNet()
    {
        // 用独立期间，避免与其他测试共享批次
        var runId = await StartRunAsync(2031, 5);
        var calcResp = await _client.PutAsync($"/api/payroll/{runId}/calculate", null);
        var calcDoc = await calcResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        calcDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        // 张三 EMP-002：base=18000；meal=600；traffic=400
        // SI=18000*0.105=1890；HF=18000*0.08=1440；taxable=18000-1890-1440-5000=9670；tax=9670*0.05=483.5
        // gross=19000；deductions=1890+1440+483.5=3813.5；net=19000-3813.5=15186.5
        var getResp = await _client.GetAsync($"/api/payroll/{runId}");
        var getDoc = await getResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var details = getDoc!.RootElement.GetProperty("data").GetProperty("details").EnumerateArray();
        var zhang = details.Single(d => d.GetProperty("employeeNo").GetString() == "EMP-002");
        zhang.GetProperty("grossPay").GetDecimal().Should().Be(19000m);
        zhang.GetProperty("deductions").GetDecimal().Should().Be(3813.5m);
        zhang.GetProperty("netPay").GetDecimal().Should().Be(15186.5m);

        var items = JsonDocument.Parse(zhang.GetProperty("itemsJson").GetString()!).RootElement;
        items.EnumerateArray().Single(i => i.GetProperty("code").GetString() == "TAX")
            .GetProperty("amount").GetDecimal().Should().Be(483.5m);
    }

    [Fact]
    public async Task CalculateRun_ExcludesResignedEmployees()
    {
        // 新建临时员工并离职
        var createResp = await _client.PostAsJsonAsync("/api/employee", new
        {
            fullName = "算薪排除-离职", baseSalary = 9999m, employeeNo = "EMP-RESIGN-FR15"
        });
        var createDoc = await createResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        createDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var empId = createDoc.RootElement.GetProperty("data").GetProperty("employeeId").GetInt64();
        await _client.PutAsJsonAsync($"/api/employee/{empId}/resign", new { resignedAt = DateTime.UtcNow });

        var runId = await StartRunAsync(2032, 6);
        await _client.PutAsync($"/api/payroll/{runId}/calculate", null);

        var getResp = await _client.GetAsync($"/api/payroll/{runId}");
        var getDoc = await getResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var details = getDoc!.RootElement.GetProperty("data").GetProperty("details").EnumerateArray();
        details.Any(d => d.GetProperty("employeeNo").GetString() == "EMP-RESIGN-FR15").Should().BeFalse();
    }

    [Fact]
    public async Task ApprovePay_OnDraftRun_Returns400()
    {
        var runId = await StartRunAsync(2033, 7); // draft 状态
        var resp = await _client.PutAsync($"/api/payroll/{runId}/approve-pay", null);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("不能审批发薪");
    }

    [Fact]
    public async Task ApprovePay_Twice_Returns400()
    {
        var runId = await StartRunAsync(2034, 8);
        await _client.PutAsync($"/api/payroll/{runId}/calculate", null);
        var first = await _client.PutAsync($"/api/payroll/{runId}/approve-pay", null);
        (await first.Content.ReadFromJsonAsync<JsonDocument>(_json))!
            .RootElement.GetProperty("code").GetInt32().Should().Be(200);

        var second = await _client.PutAsync($"/api/payroll/{runId}/approve-pay", null);
        var doc = await second.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Theory]
    [InlineData(95, "S")]
    [InlineData(85, "A")]
    [InlineData(75, "B")]
    [InlineData(65, "C")]
    [InlineData(55, "D")]
    public async Task KpiSubmit_GradeBoundaries(int score, string expectedGrade)
    {
        var createResp = await _client.PostAsJsonAsync("/api/kpi", new
        {
            employeeId = 2L, period = $"FR15-{score}", title = "等级边界测试"
        });
        var createDoc = await createResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var kpiId = createDoc!.RootElement.GetProperty("data").GetProperty("kpiId").GetInt64();

        var submitResp = await _client.PutAsJsonAsync($"/api/kpi/{kpiId}/submit", new { score, comment = "边界" });
        var doc = await submitResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("grade").GetString().Should().Be(expectedGrade);
    }

    [Fact]
    public async Task CalculateRun_MissingRun_Returns400()
    {
        var resp = await _client.PutAsync("/api/payroll/999999/calculate", null);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("不存在");
    }
}

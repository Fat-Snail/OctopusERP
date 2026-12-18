using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace OctopusMES.Api.Tests;

/// <summary>
/// YE-28 链路可查性补齐：
/// - 工单列表按关键字搜索（WO-EY-001 可直接搜到）
/// - 工单详情返回 4 道工序报工
/// - 排产看板种子：潮玩已发布排程计划可被 /api/scheduling/plans 日期窗口查到
/// </summary>
public class SchedulingSeedAndWorkOrderSearchTests : IClassFixture<MesTestFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _client;

    public SchedulingSeedAndWorkOrderSearchTests(MesTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task WorkOrderList_Keyword_FindsWoEy001()
    {
        var doc = await _client.GetFromJsonAsync<JsonDocument>("/api/workorder?keyword=WO-EY-001", Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("total").GetInt32().Should().Be(1);
        var row = data.GetProperty("rows")[0];
        row.GetProperty("workOrderCode").GetString().Should().Be("WO-EY-001");
    }

    [Fact]
    public async Task WorkOrderDetail_ShowsScheduledStatusAndPlannedProcesses()
    {
        var doc = await _client.GetFromJsonAsync<JsonDocument>("/api/workorder/9801", Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        // 今天 2026-12-18 尚未到计划开工日 2026-12-28：已排产待开工，无实际起止 / 无完工数
        data.GetProperty("status").GetString().Should().Be("scheduled");
        data.GetProperty("completedQty").GetDecimal().Should().Be(0);
        data.GetProperty("actualStart").ValueKind.Should().Be(JsonValueKind.Null);
        data.GetProperty("actualEnd").ValueKind.Should().Be(JsonValueKind.Null);
        var processes = data.GetProperty("processes");
        processes.GetArrayLength().Should().Be(4);
        processes[0].GetProperty("processName").GetString().Should().Be("注塑成型");
        processes[0].GetProperty("status").GetString().Should().Be("pending");
        processes[0].GetProperty("qualifiedQty").GetDecimal().Should().Be(0);
        processes[0].GetProperty("startedAt").ValueKind.Should().Be(JsonValueKind.Null);
        processes[0].GetProperty("operatorName").GetString().Should().Be("王建国");
    }

    [Fact]
    public async Task SchedulingPlans_SeedProvidesDemoTimelineOnPlannedDate()
    {
        var from = Uri.EscapeDataString("2026-12-28T00:00:00");
        var to = Uri.EscapeDataString("2026-12-29T00:00:00");
        var doc = await _client.GetFromJsonAsync<JsonDocument>(
            $"/api/scheduling/plans?from={from}&to={to}", Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var plans = doc.RootElement.GetProperty("data");
        plans.GetArrayLength().Should().BeGreaterThanOrEqualTo(3);
        var planCodes = plans.EnumerateArray().Select(p => p.GetProperty("planCode").GetString()).ToList();
        planCodes.Should().Contain("SP-WO-EY-001").And.Contain("SP-WO-EY-002").And.Contain("SP-WO-EY-003");

        var first = plans.EnumerateArray().First(p => p.GetProperty("planCode").GetString() == "SP-WO-EY-001");
        first.GetProperty("status").GetString().Should().Be("published");
        var slots = first.GetProperty("slots");
        slots.GetArrayLength().Should().Be(4);
        slots[0].GetProperty("resourceCode").GetString().Should().StartWith("RES-EY-");
        slots[0].GetProperty("taskCode").GetString().Should().Be("OP-EY-MOLD");
    }
}

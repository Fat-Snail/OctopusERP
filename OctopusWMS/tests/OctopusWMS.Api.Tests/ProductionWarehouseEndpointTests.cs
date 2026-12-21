using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// YE-35 生产仓端点测试：权限门禁（读开放 / 写需 wms:production:manage）+
/// 仓库主管蔡明全天五大环节端到端链路（HTTP 驱动，role=yiyi_warehouse）。
/// </summary>
public class ProductionWarehouseEndpointTests
{
    private static HttpClient Client(out WmsTestFactory factory)
    {
        factory = new WmsTestFactory();
        return factory.CreateClient();
    }

    private static T WithDb<T>(WmsTestFactory factory, Func<WmsDbContext, T> f)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        return f(db);
    }

    private static HttpRequestMessage Req(HttpMethod m, string url, string? role = null,
        string? userId = null, bool anon = false, object? body = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (anon) req.Headers.Add("X-Test-Anonymous", "1");
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static async Task<(int code, JsonElement data)> JsonAsync(HttpResponseMessage resp)
    {
        var text = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        var code = doc.RootElement.GetProperty("code").GetInt32();
        var data = doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : default;
        return (code, data);
    }

    // ── 权限门禁 ─────────────────────────────────────────────

    [Fact]
    public async Task Anonymous_Board_Is401()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.SendAsync(Req(HttpMethod.Get, "/api/production-board", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CommonUser_CanReadBoard()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.SendAsync(Req(HttpMethod.Get, "/api/production-board", role: "common"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(resp)).code.Should().Be(200);
    }

    [Theory]
    [InlineData("POST", "/api/putaway")]
    [InlineData("POST", "/api/production-picking/waves/release")]
    [InlineData("POST", "/api/line-side/jit/manual")]
    [InlineData("POST", "/api/material-return")]
    [InlineData("POST", "/api/cycle-count/generate")]
    public async Task CommonUser_Write_IsDenied(string method, string url)
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.SendAsync(Req(new HttpMethod(method), url, role: "common", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WarehouseRole_HasProductionManagePermission()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.SendAsync(Req(HttpMethod.Get, "/api/wms/my-perms", role: "yiyi_warehouse", userId: "513"));
        var perms = (await resp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();
        perms.Should().Contain("wms:production:manage");
    }

    [Fact]
    public async Task WarehouseRole_CanReachPutawayWrite()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.SendAsync(Req(HttpMethod.Post, "/api/putaway", role: "yiyi_warehouse", userId: "513",
            body: new { warehouseId = 3, productCode = "MAT-EY-006", productName = "童趣系列贴纸", quantity = 1m }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    // ── 蔡明全天端到端 ───────────────────────────────────────

    [Fact]
    public async Task CaiMing_FullDay_FiveStages_EndToEnd()
    {
        var client = Client(out var factory);
        using var _ = factory;
        const string role = "yiyi_warehouse";
        const string uid = "513";
        var mainWh = WithDb(factory, db => db.Warehouses.First(w => w.WarehouseCode == "WH-003").WarehouseId);

        async Task<(int code, JsonElement data)> Call(HttpMethod m, string url, object? body = null)
        {
            var resp = await client.SendAsync(Req(m, url, role: role, userId: uid, body: body));
            resp.StatusCode.Should().Be(HttpStatusCode.OK, $"{m} {url} 应被仓库主管放行");
            return await JsonAsync(resp);
        }

        // ① 看板总览：五大环节齐全。
        var (boardCode, board) = await Call(HttpMethod.Get, "/api/production-board");
        boardCode.Should().Be(200);
        board.GetProperty("steps").GetArrayLength().Should().Be(5);

        // ② 上架：先扫错库位被拦截，再扫对放行（退料回库转可用）。
        var putawayId = WithDb(factory, db => db.PutawayTasks.First(x => x.TaskNo == "PT-CM-001").PutawayId);
        var (wrongCode, _) = await Call(HttpMethod.Post, $"/api/putaway/{putawayId}/scan",
            new { locationCode = "A-01-01", productCode = "MAT-EY-006" });
        wrongCode.Should().Be(400);
        var (okCode, putaway) = await Call(HttpMethod.Post, $"/api/putaway/{putawayId}/scan",
            new { locationCode = "A-01-03", productCode = "MAT-EY-006" });
        okCode.Should().Be(200);
        putaway.GetProperty("status").GetString().Should().Be("done");

        // ③ 齐套发料：WO-EY-003 释放波次 → 逐件扫码 → 扫投料单交接（所有权转车间）。
        var (relCode, wave) = await Call(HttpMethod.Post, "/api/production-picking/waves/release",
            new { warehouseId = mainWh, workOrderCode = "WO-EY-003" });
        relCode.Should().Be(200);
        var waveId = wave.GetProperty("waveId").GetInt64();
        foreach (var item in wave.GetProperty("items").EnumerateArray())
        {
            var (pickCode, _) = await Call(HttpMethod.Post, $"/api/production-picking/waves/{waveId}/scan-pick",
                new { materialCode = item.GetProperty("materialCode").GetString(), quantity = item.GetProperty("requiredQty").GetDecimal() });
            pickCode.Should().Be(200);
        }
        var (handCode, handed) = await Call(HttpMethod.Post, $"/api/production-picking/waves/{waveId}/handover",
            new { feedDocNo = "TL-E2E-003" });
        handCode.Should().Be(200);
        handed.GetProperty("status").GetString().Should().Be("handed_over");

        // ④ 线边补料：配送 JIT-CM-001（扫线边位码 + 物料码，主库扣线边增）。
        var jitId = WithDb(factory, db => db.JitReplenishments.First(x => x.JitNo == "JIT-CM-001").JitId);
        var (jitCode, jit) = await Call(HttpMethod.Post, $"/api/line-side/jit/{jitId}/deliver",
            new { locationCode = "LS-01", materialCode = "MAT-EY-001" });
        jitCode.Should().Be(200);
        jit.GetProperty("status").GetString().Should().Be("done");

        // ⑤ 退料：WO-EY-003 完工 90 建单 → 逐件接收 → 超耗无原因被拦 → 补原因闭环（余料赋码）。
        var (retCode, ret) = await Call(HttpMethod.Post, "/api/material-return",
            new { warehouseId = mainWh, workOrderCode = "WO-EY-003", completedQty = 90m });
        retCode.Should().Be(200);
        var returnId = ret.GetProperty("returnId").GetInt64();
        await Call(HttpMethod.Post, $"/api/material-return/{returnId}/scan-receive", new { materialCode = "MAT-EY-007", quantity = 5m });
        await Call(HttpMethod.Post, $"/api/material-return/{returnId}/scan-receive", new { materialCode = "MAT-EY-008", quantity = 10.2m });
        await Call(HttpMethod.Post, $"/api/material-return/{returnId}/scan-receive", new { materialCode = "MAT-EY-006", quantity = 10.1m });
        var (blockedCode, _) = await Call(HttpMethod.Post, $"/api/material-return/{returnId}/close", new { items = Array.Empty<object>() });
        blockedCode.Should().Be(400);
        var (closeCode, closed) = await Call(HttpMethod.Post, $"/api/material-return/{returnId}/close", new
        {
            items = new object[]
            {
                new { materialCode = "MAT-EY-007", overConsumptionReason = "试模额外消耗，车间已说明" },
                new { materialCode = "MAT-EY-008", remnantQty = 2m, remnantSpec = "吸塑裁切余料" },
                new { materialCode = "MAT-EY-006" },
            },
        });
        closeCode.Should().Be(200);
        closed.GetProperty("return").GetProperty("status").GetString().Should().Be("closed");

        // ⑥ 循环盘点：生成 A 类 → 录入实盘（造差异）→ 选原因确认 → 调整单过账当日闭环。
        var (genCode, count) = await Call(HttpMethod.Post, "/api/cycle-count/generate", new { warehouseId = mainWh, abcClass = "A" });
        genCode.Should().Be(200);
        var countId = count.GetProperty("countId").GetInt64();
        var countItems = count.GetProperty("items").EnumerateArray().ToList();
        var submitItems = countItems.Select(x => new { itemId = x.GetProperty("itemId").GetInt64(), actualQty = x.GetProperty("bookQty").GetDecimal() }).ToList();
        // 给第一条造 -1 差异。
        submitItems[0] = new { itemId = submitItems[0].itemId, actualQty = submitItems[0].actualQty - 1m };
        var (subCode, submitted) = await Call(HttpMethod.Post, $"/api/cycle-count/{countId}/submit", new { items = submitItems });
        subCode.Should().Be(200);
        submitted.GetProperty("status").GetString().Should().Be("diff_pending");
        var diffItem = submitted.GetProperty("items").EnumerateArray().First(x => x.GetProperty("diffQty").GetDecimal() != 0);
        var (confCode, confirmed) = await Call(HttpMethod.Post, $"/api/cycle-count/{countId}/confirm-diff",
            new { items = new[] { new { itemId = diffItem.GetProperty("itemId").GetInt64(), diffReason = "missed_outbound", refDocNo = "OUT-LS-001" } } });
        confCode.Should().Be(200);
        var adjustId = confirmed.GetProperty("adjust").GetProperty("adjustId").GetInt64();
        var (applyCode, applied) = await Call(HttpMethod.Post, $"/api/cycle-count/adjusts/{adjustId}/apply");
        applyCode.Should().Be(200);
        applied.GetProperty("status").GetString().Should().Be("applied");

        // 收尾：看板异常区仍能看到今日未闭环盘点差异（CC-CM-001）与超耗预警。
        var (_, finalBoard) = await Call(HttpMethod.Get, "/api/production-board");
        var exTypes = finalBoard.GetProperty("exceptions").EnumerateArray()
            .Select(x => x.GetProperty("type").GetString()).ToList();
        exTypes.Should().Contain("over_consumption");
    }
}
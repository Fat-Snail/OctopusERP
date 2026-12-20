using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusMES.Api.Tests;

/// <summary>
/// YE-34 盲盒采购询价（RFQ）回归：
/// 演示种子（3 家分项阶梯报价 / 模具 / 里程碑 / IQC）幂等、阶梯取价与比价口径、
/// 定标转采购单（规格快照带入 + 金额按首单量）、模具台账、里程碑逾期计算、
/// IQC 校验与异常口径、供应商绩效、采购/MC 工作台聚合、采购员/物控角色权限边界。
/// </summary>
public class RfqProcurementTests : IClassFixture<MesTestFactory>
{
    private readonly MesTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public RfqProcurementTests(MesTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, string? role = null,
        string? userId = null, bool anon = false, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (anon) req.Headers.Add("X-Test-Anonymous", "1");
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static async Task<JsonElement> Envelope(HttpResponseMessage resp, int expectedCode = 200)
    {
        var root = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        root.GetProperty("code").GetInt32().Should().Be(expectedCode, root.GetProperty("msg").GetString());
        return root.GetProperty("data");
    }

    private T WithDb<T>(Func<MesDbContext, T> f)
    {
        using var scope = _factory.Services.CreateScope();
        return f(scope.ServiceProvider.GetRequiredService<MesDbContext>());
    }

    private long SupplierId(string code) => WithDb(db => db.Suppliers.Where(s => s.SupplierCode == code).Select(s => s.SupplierId).First());
    private long PurchaseId(string code) => WithDb(db => db.PurchaseOrders.Where(p => p.PurchaseCode == code).Select(p => p.PurchaseId).First());

    // ── 1. 演示种子 ──────────────────────────────────────────────────────────

    [Fact]
    public void SeedRfqDemo_IsComplete_And_Idempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();

        var rfq = db.Rfqs.AsNoTracking().Include(x => x.Items).Include(x => x.Quotes).ThenInclude(q => q.Lines).ThenInclude(l => l.Tiers)
            .Single(x => x.RfqCode == DemoCompanyProfile.RfqDemo.RfqCode);
        rfq.BuyerId.Should().Be(DemoCompanyProfile.BuyerLiMeiUserId);
        rfq.EstFirstBatchQty.Should().Be(5000m);
        rfq.EstAnnualQty.Should().Be(30000m);
        rfq.Status.Should().Be("quoted");
        rfq.Items.Should().HaveCount(2);
        rfq.Items.Select(i => i.MaterialCode).Should().BeEquivalentTo(["MAT-EY-009", "MAT-EY-010"]);
        rfq.Quotes.Should().HaveCount(3);

        // 首单 5000 套口径：A=14.2 / B=14.0 / C=15.0（×5000 = 71000 / 70000 / 75000）
        decimal PerSet(string supplierCode, decimal qty)
        {
            var sid = db.Suppliers.Where(s => s.SupplierCode == supplierCode).Select(s => s.SupplierId).First();
            var quote = rfq.Quotes.Single(q => q.SupplierId == sid);
            return RfqService.PerSetPrice(quote, qty);
        }
        PerSet("SUP-EY-006", 5000m).Should().Be(14.2m);
        PerSet("SUP-EY-007", 5000m).Should().Be(14.0m);
        PerSet("SUP-EY-008", 5000m).Should().Be(15.0m);
        // 年返 3 万套：C 厂 12.4 反超（长期成本低于 B 12.5 / A 12.6）
        PerSet("SUP-EY-008", 30000m).Should().Be(12.4m);
        PerSet("SUP-EY-007", 30000m).Should().Be(12.5m);
        PerSet("SUP-EY-006", 30000m).Should().Be(12.6m);
        rfq.Quotes.Sum(q => q.TotalAmount).Should().Be(71000m + 70000m + 75000m);
        rfq.Quotes.SelectMany(q => q.Lines).Should().OnlyContain(l => l.Tiers.Count == 4);

        // 模具 3 条（含隐藏款独立模）
        var toolings = db.Toolings.AsNoTracking().Where(t => t.ToolingCode.StartsWith("TL-20261220-")).ToList();
        toolings.Should().HaveCount(3);
        toolings.Should().Contain(t => t.ToolingType == "hidden_variant" && t.AmortizeMode == "separate");
        toolings.Should().Contain(t => t.ToolingType == "blister" && t.Ownership == "supplier");

        // 里程碑：PO-EY-003 六道工序 + PO-EY-002 三道（全部完成）
        var po3 = PurchaseId("PO-EY-003");
        db.PurchaseMilestones.Count(m => m.PurchaseId == po3).Should().Be(6);
        db.PurchaseMilestones.Where(m => m.PurchaseId == po3).Select(m => m.Name)
            .Should().BeEquivalentTo(["开模", "泥样确认", "注塑", "上色", "组装", "包装"]);
        var po2 = PurchaseId("PO-EY-002");
        db.PurchaseMilestones.Where(m => m.PurchaseId == po2).Should().OnlyContain(m => m.Status == "done" && m.ActualDate != null);

        // IQC：一条刮花→补货异常（补货交期）+ 一条合格接收
        var iqc = db.IqcInspections.AsNoTracking().Single(i => i.InspectionCode == "IQC-20261220-001");
        iqc.DefectType.Should().Be("scratch");
        iqc.Disposition.Should().Be("replace");
        iqc.ReplacementDueDate.Should().NotBeNull();
        db.IqcInspections.AsNoTracking().Count(i => i.InspectionCode == "IQC-20261218-001" && i.Disposition == "accept").Should().Be(1);

        // 幂等：重复调用不新增
        var before = (db.Rfqs.Count(), db.RfqItems.Count(), db.RfqQuotes.Count(), db.RfqQuoteLines.Count(),
            db.RfqQuoteTiers.Count(), db.Toolings.Count(), db.PurchaseMilestones.Count(), db.IqcInspections.Count());
        MesDbSeeder.SeedChiChaoWanRfq(db);
        var after = (db.Rfqs.Count(), db.RfqItems.Count(), db.RfqQuotes.Count(), db.RfqQuoteLines.Count(),
            db.RfqQuoteTiers.Count(), db.Toolings.Count(), db.PurchaseMilestones.Count(), db.IqcInspections.Count());
        after.Should().Be(before);
    }

    // ── 2. 阶梯取价纯函数 ────────────────────────────────────────────────────

    [Fact]
    public void TierPrice_ResolvesByQuantityBand_AndFallsBackWhenNoTierMatches()
    {
        var tiers = new List<MesRfqQuoteTier>
        {
            new() { MinQty = 0, MaxQty = 500, UnitPrice = 11.5m },
            new() { MinQty = 501, MaxQty = 2000, UnitPrice = 10.2m },
            new() { MinQty = 2001, MaxQty = 5000, UnitPrice = 8.5m },
            new() { MinQty = 5001, MaxQty = null, UnitPrice = 7.9m },
        };

        RfqService.ResolveUnitPrice(tiers, 99m, 100m).Should().Be(11.5m);
        RfqService.ResolveUnitPrice(tiers, 99m, 500m).Should().Be(11.5m);
        RfqService.ResolveUnitPrice(tiers, 99m, 501m).Should().Be(10.2m);
        RfqService.ResolveUnitPrice(tiers, 99m, 2000m).Should().Be(10.2m);
        RfqService.ResolveUnitPrice(tiers, 99m, 2001m).Should().Be(8.5m);
        RfqService.ResolveUnitPrice(tiers, 99m, 5000m).Should().Be(8.5m);
        RfqService.ResolveUnitPrice(tiers, 99m, 5001m).Should().Be(7.9m);
        RfqService.ResolveUnitPrice(tiers, 99m, 100000m).Should().Be(7.9m);
        // 未命中任何档位 → 回退基准单价
        RfqService.ResolveUnitPrice([new MesRfqQuoteTier { MinQty = 1000, MaxQty = 2000, UnitPrice = 5m }], 9.9m, 10m)
            .Should().Be(9.9m);
    }

    [Fact]
    public void BuildSpecText_JoinsSpecJson_IntoReadableSpec()
    {
        RfqService.BuildSpecText("""{"材质":"PVC/ABS","尺寸":"6cm"}""", "fallback").Should().Be("材质：PVC/ABS；尺寸：6cm");
        RfqService.BuildSpecText("{}", "回退备注").Should().Be("回退备注");
        RfqService.BuildSpecText("纯文本规格", null).Should().Be("纯文本规格");
    }

    // ── 3. 询价比价定标转采购单 全链路 ─────────────────────────────────────

    [Fact]
    public async Task Rfq_Lifecycle_Create_Send_Quote_Compare_Award_ConvertToPo()
    {
        var supA = SupplierId("SUP-EY-006");
        var supB = SupplierId("SUP-EY-007");

        // 3.1 采购员创建草稿
        var createResp = await _client.SendAsync(Req(HttpMethod.Post, "/api/rfq", role: "yiyi_buyer", userId: "511", body: new
        {
            title = "集成测试·生肖盲盒询价",
            estFirstBatchQty = 5000,
            estAnnualQty = 30000,
            remark = "测试用",
            items = new[]
            {
                new { materialCode = "MAT-EY-009", materialName = "生肖盲盒·公仔白模", unit = "只", quantity = 5000, specJson = """{"材质":"PVC/ABS"}""", remark = "含磁吸" },
            },
        }));
        var created = await Envelope(createResp);
        var rfqId = created.GetProperty("rfqId").GetInt64();
        var itemId = created.GetProperty("items")[0].GetProperty("rfqItemId").GetInt64();
        created.GetProperty("status").GetString().Should().Be("draft");
        created.GetProperty("buyerId").GetInt64().Should().Be(DemoCompanyProfile.BuyerLiMeiUserId);

        // 3.2 发出询价（邀 A / B 两家）
        var sendResp = await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/send", role: "yiyi_buyer", userId: "511",
            body: new { supplierIds = new[] { supA, supB } }));
        var sent = await Envelope(sendResp);
        sent.GetProperty("status").GetString().Should().Be("sent");
        sent.GetProperty("quotes").GetArrayLength().Should().Be(2);
        sent.GetProperty("quotes").EnumerateArray().Should().OnlyContain(q => q.GetProperty("status").GetString() == "invited");

        // 3.3 非法成本类型被拒
        var badResp = await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/quotes", role: "yiyi_buyer", userId: "511", body: new
        {
            supplierId = supA,
            lines = new[]
            {
                new { rfqItemId = itemId, costType = "bogus", itemName = "x", unitPrice = 1m, quantity = 1m },
            },
        }));
        var badRoot = await badResp.Content.ReadFromJsonAsync<JsonElement>(Json);
        badRoot.GetProperty("code").GetInt32().Should().Be(400);
        badRoot.GetProperty("msg").GetString().Should().Contain("未知成本类型");

        // 3.4 录入 A 厂分项阶梯报价：素体 10（2001-5000 档）+ 模具摊销 2 = 12 元/套；年返 3 万套 9+2=11
        await Envelope(await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/quotes", role: "yiyi_buyer", userId: "511", body: new
        {
            supplierId = supA,
            taxIncluded = true,
            freightIncluded = true,
            quoteRemark = "A 厂测试报价",
            deliveryDays = 30,
            validUntil = "2027-01-15",
            lines = new object[]
            {
                new
                {
                    rfqItemId = itemId, costType = "material", itemName = "PVC 公仔素体（含喷漆）",
                    specText = "PVC 素体 6cm 含磁吸", unitPrice = 9.5m, quantity = 1m, unit = "套", note = "含喷漆",
                    tiers = new object[]
                    {
                        new { minQty = 0, maxQty = (decimal?)500, unitPrice = 12m },
                        new { minQty = 501, maxQty = (decimal?)2000, unitPrice = 11m },
                        new { minQty = 2001, maxQty = (decimal?)5000, unitPrice = 10m },
                        new { minQty = 5001, maxQty = (decimal?)null, unitPrice = 9m },
                    },
                },
                new
                {
                    rfqItemId = itemId, costType = "tooling", itemName = "注塑模具摊销", unitPrice = 2m, quantity = 1m, unit = "套",
                    tiers = new object[] { new { minQty = 0, maxQty = (decimal?)null, unitPrice = 2m } },
                },
            },
        })));

        // 3.5 录入 B 厂报价 12.5 元/套（无阶梯）
        await Envelope(await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/quotes", role: "yiyi_buyer", userId: "511", body: new
        {
            supplierId = supB,
            lines = new object[]
            {
                new
                {
                    rfqItemId = itemId, costType = "material", itemName = "B 厂整包", unitPrice = 12.5m, quantity = 1m,
                    tiers = new object[] { new { minQty = 0, maxQty = (decimal?)null, unitPrice = 12.5m } },
                },
            },
        })));

        // 3.6 比价看板
        var compare = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, $"/api/rfq/{rfqId}/compare", role: "yiyi_buyer", userId: "511")));
        compare.GetProperty("firstBatchQty").GetDecimal().Should().Be(5000m);
        var suppliers = compare.GetProperty("suppliers").EnumerateArray().ToList();
        suppliers.Should().HaveCount(2);
        var a = suppliers.Single(s => s.GetProperty("supplierId").GetInt64() == supA);
        var b = suppliers.Single(s => s.GetProperty("supplierId").GetInt64() == supB);
        a.GetProperty("perSetPrice").GetDecimal().Should().Be(12m);
        a.GetProperty("firstBatchTotal").GetDecimal().Should().Be(60000m);
        a.GetProperty("annualPerSetPrice").GetDecimal().Should().Be(11m);
        a.GetProperty("annualTotal").GetDecimal().Should().Be(330000m);
        a.GetProperty("isLowest").GetBoolean().Should().BeTrue();   // 12 < 12.5
        b.GetProperty("isLowest").GetBoolean().Should().BeFalse();
        // 矩阵：A 厂 2 行（material + tooling）+ B 厂 1 行（material）
        compare.GetProperty("rows").GetArrayLength().Should().Be(2);
        var aQuoteId = a.GetProperty("quoteId").GetInt64();

        // 3.7 定标 A 厂
        var awarded = await Envelope(await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/award",
            role: "yiyi_buyer", userId: "511", body: new { quoteId = aQuoteId })));
        awarded.GetProperty("status").GetString().Should().Be("awarded");
        awarded.GetProperty("awardSupplierId").GetInt64().Should().Be(supA);
        var quoteStatuses = awarded.GetProperty("quotes").EnumerateArray()
            .ToDictionary(q => q.GetProperty("supplierId").GetInt64(), q => q.GetProperty("status").GetString());
        quoteStatuses[supA].Should().Be("selected");
        quoteStatuses[supB].Should().Be("rejected");

        // 3.8 转采购单：按首单量取阶梯价，金额 12×5000=60000，规格快照带入 PO 明细
        var converted = await Envelope(await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/convert-to-po",
            role: "yiyi_buyer", userId: "511", body: new { })));
        var poId = converted.GetProperty("purchaseId").GetInt64();
        converted.GetProperty("purchaseCode").GetString().Should().StartWith("PO-");
        converted.GetProperty("totalAmount").GetDecimal().Should().Be(60000m);

        var detail = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, $"/api/rfq/{rfqId}", role: "yiyi_buyer", userId: "511")));
        detail.GetProperty("status").GetString().Should().Be("converted");
        detail.GetProperty("convertedPurchaseOrderId").GetInt64().Should().Be(poId);

        var po = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, $"/api/purchase/{poId}", role: "yiyi_buyer", userId: "511")));
        po.GetProperty("supplierId").GetInt64().Should().Be(supA);
        po.GetProperty("totalAmount").GetDecimal().Should().Be(60000m);
        var poItems = po.GetProperty("items").EnumerateArray().ToList();
        poItems.Should().HaveCount(1);
        poItems[0].GetProperty("productName").GetString().Should().Be("生肖盲盒·公仔白模");
        poItems[0].GetProperty("spec").GetString().Should().Contain("材质：PVC/ABS");
        poItems[0].GetProperty("unitPrice").GetDecimal().Should().Be(12m); // 素体 10 + 模具摊销 2
        poItems[0].GetProperty("quantity").GetDecimal().Should().Be(5000m);
        poItems[0].GetProperty("amount").GetDecimal().Should().Be(60000m);

        // 3.9 已转采购单后不可再取消 / 再转
        var cancelRoot = await (await _client.SendAsync(Req(HttpMethod.Post, $"/api/rfq/{rfqId}/cancel",
            role: "yiyi_buyer", userId: "511", body: new { }))).Content.ReadFromJsonAsync<JsonElement>(Json);
        cancelRoot.GetProperty("code").GetInt32().Should().Be(400);
    }

    // ── 4. 演示 RFQ 比价口径（只读） ────────────────────────────────────────

    [Fact]
    public async Task SeededRfq_Compare_ShowsThreeFactories_WithAnnualCostInsight()
    {
        var rfqId = WithDb(db => db.Rfqs.Where(x => x.RfqCode == DemoCompanyProfile.RfqDemo.RfqCode).Select(x => x.RfqId).First());
        var compare = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, $"/api/rfq/{rfqId}/compare", role: "common")));

        var suppliers = compare.GetProperty("suppliers").EnumerateArray().ToList();
        suppliers.Should().HaveCount(3);
        suppliers.Select(s => s.GetProperty("perSetPrice").GetDecimal()).Should().BeEquivalentTo([14.2m, 14.0m, 15.0m]);
        suppliers.Single(s => s.GetProperty("perSetPrice").GetDecimal() == 14.0m).GetProperty("isLowest").GetBoolean().Should().BeTrue();
        suppliers.Select(s => s.GetProperty("firstBatchTotal").GetDecimal()).Should().BeEquivalentTo([71000m, 70000m, 75000m]);
        // 长期成本：年返 3 万套时 C 厂最低（12.4 × 3 万 = 372000）
        var minAnnual = suppliers.Min(s => s.GetProperty("annualTotal").GetDecimal());
        minAnnual.Should().Be(372000m);
        suppliers.Single(s => s.GetProperty("annualTotal").GetDecimal() == minAnnual)
            .GetProperty("supplierName").GetString().Should().Be("揭阳榕城盲盒三厂");

        // 分项矩阵：公仔白模（素体 + 模具）+ 包装套件 = 3 行
        var rows = compare.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().HaveCount(3);
    }

    // ── 5. 模具台账 ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Tooling_Crud_Validation_And_LifeRemaining()
    {
        var list = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/tooling", role: "yiyi_buyer", userId: "511")));
        var seeded = list.EnumerateArray().ToList();
        seeded.Should().Contain(t => t.GetProperty("toolingCode").GetString() == "TL-20261220-001");
        var main = seeded.Single(t => t.GetProperty("toolingCode").GetString() == "TL-20261220-001");
        main.GetProperty("lifeShots").GetInt32().Should().Be(30000);
        main.GetProperty("usedShots").GetInt32().Should().Be(1200);
        main.GetProperty("lifeRemainingPct").GetInt32().Should().Be(96); // (1 - 1200/30000) × 100

        // 非法类型 → 400
        var badRoot = await (await _client.SendAsync(Req(HttpMethod.Post, "/api/tooling", role: "yiyi_buyer", userId: "511", body: new
        {
            name = "非法模具", toolingType = "laser", cost = 1000m, amortizedQty = 0m,
        }))).Content.ReadFromJsonAsync<JsonElement>(Json);
        badRoot.GetProperty("code").GetInt32().Should().Be(400);

        // 创建 + 更新
        var created = await Envelope(await _client.SendAsync(Req(HttpMethod.Post, "/api/tooling", role: "yiyi_buyer", userId: "511", body: new
        {
            name = "集成测试·包装烫金模", toolingType = "injection", materialCode = "MAT-EY-010",
            supplierId = SupplierId("SUP-EY-008"), ownership = "shared", amortizeMode = "one_time",
            cost = 12000m, amortizedQty = 0m, lifeShots = 20000, usedShots = 0, status = "pending", remark = "测试",
        })));
        var toolingId = created.GetProperty("toolingId").GetInt64();
        created.GetProperty("toolingCode").GetString().Should().StartWith("TL-");
        created.GetProperty("lifeRemainingPct").GetInt32().Should().Be(100);

        var updated = await Envelope(await _client.SendAsync(Req(HttpMethod.Put, $"/api/tooling/{toolingId}", role: "yiyi_buyer", userId: "511", body: new
        {
            name = "集成测试·包装烫金模", toolingType = "injection", materialCode = "MAT-EY-010",
            supplierId = SupplierId("SUP-EY-008"), ownership = "company", amortizeMode = "unit_price",
            cost = 12000m, amortizedQty = 30000m, lifeShots = 20000, usedShots = 5000, status = "trial", remark = "已更新",
        })));
        updated.GetProperty("status").GetString().Should().Be("trial");
        updated.GetProperty("ownership").GetString().Should().Be("company");
        updated.GetProperty("lifeRemainingPct").GetInt32().Should().Be(75); // 1 - 5000/20000
    }

    // ── 6. 里程碑逾期（读时计算） ────────────────────────────────────────────

    [Fact]
    public async Task Milestone_Overdue_IsComputedAtReadTime_AndClearsWhenDone()
    {
        // 纯函数口径
        var today = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        MilestoneService.ResolveStatus(new MesPurchaseMilestone { PlannedDate = new DateTime(2026, 12, 18), Status = "in_progress" }, today)
            .Should().Be(("delayed", true));
        MilestoneService.ResolveStatus(new MesPurchaseMilestone { PlannedDate = new DateTime(2026, 12, 18), ActualDate = new DateTime(2026, 12, 19), Status = "done" }, today)
            .Should().Be(("done", false));
        MilestoneService.ResolveStatus(new MesPurchaseMilestone { PlannedDate = new DateTime(2026, 12, 25), Status = "pending" }, today)
            .Should().Be(("pending", false));

        var purchaseId = PurchaseId("PO-EY-004");
        var past = DateTime.UtcNow.Date.AddDays(-3).ToString("yyyy-MM-dd");
        var rows = await Envelope(await _client.SendAsync(Req(HttpMethod.Post, $"/api/milestone?purchaseId={purchaseId}",
            role: "yiyi_mc", userId: "512", body: new { name = "集成测试·开模", plannedDate = past, status = "in_progress", note = "逾期测试" })));
        var row = rows.EnumerateArray().Single(m => m.GetProperty("name").GetString() == "集成测试·开模");
        row.GetProperty("isOverdue").GetBoolean().Should().BeTrue();
        row.GetProperty("status").GetString().Should().Be("delayed");
        var mid = row.GetProperty("milestoneId").GetInt64();

        var overdue = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/milestone/overdue", role: "yiyi_buyer", userId: "511")));
        overdue.EnumerateArray().Should().Contain(m => m.GetProperty("milestoneId").GetInt64() == mid);

        // 填实际完成日 → done，不再逾期
        var updated = await Envelope(await _client.SendAsync(Req(HttpMethod.Put, $"/api/milestone/{mid}",
            role: "yiyi_mc", userId: "512", body: new { name = "集成测试·开模", actualDate = DateTime.UtcNow.Date.ToString("yyyy-MM-dd"), note = "已完成" })));
        updated.EnumerateArray().Single(m => m.GetProperty("milestoneId").GetInt64() == mid)
            .GetProperty("status").GetString().Should().Be("done");
        var overdueAfter = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/milestone/overdue", role: "yiyi_buyer", userId: "511")));
        overdueAfter.EnumerateArray().Should().NotContain(m => m.GetProperty("milestoneId").GetInt64() == mid);
    }

    // ── 7. IQC 来料检验 ──────────────────────────────────────────────────────

    [Fact]
    public async Task Iqc_ExceptionQueue_Validation_And_DispositionUpdate()
    {
        var list = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/iqc", role: "yiyi_buyer", userId: "511")));
        var seeded = list.EnumerateArray().Single(i => i.GetProperty("inspectionCode").GetString() == "IQC-20261220-001");
        seeded.GetProperty("hasException").GetBoolean().Should().BeTrue();
        seeded.GetProperty("defectType").GetString().Should().Be("scratch");
        seeded.GetProperty("disposition").GetString().Should().Be("replace");
        seeded.GetProperty("supplierName").GetString().Should().Be("深圳潮玩半成品");
        seeded.GetProperty("purchaseCode").GetString().Should().Be("PO-EY-003");

        var exceptions = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/iqc/exceptions", role: "yiyi_buyer", userId: "511")));
        exceptions.EnumerateArray().Select(i => i.GetProperty("inspectionCode").GetString())
            .Should().Contain("IQC-20261220-001");

        var purchaseId = PurchaseId("PO-EY-004");
        var supplierId = SupplierId("SUP-EY-004");

        // 合格数 + 不良数 > 抽检数 → 400
        var badRoot = await (await _client.SendAsync(Req(HttpMethod.Post, "/api/iqc", role: "yiyi_buyer", userId: "511", body: new
        {
            purchaseId, supplierId, inspectedQty = 10m, qualifiedQty = 8m, defectQty = 5m, defectType = "color", disposition = "rework",
        }))).Content.ReadFromJsonAsync<JsonElement>(Json);
        badRoot.GetProperty("code").GetInt32().Should().Be(400);
        badRoot.GetProperty("msg").GetString().Should().Contain("不能超过抽检数");

        // 登记色差→返工，带补货交期
        var created = await Envelope(await _client.SendAsync(Req(HttpMethod.Post, "/api/iqc", role: "yiyi_buyer", userId: "511", body: new
        {
            purchaseId, supplierId, inspectedQty = 20m, qualifiedQty = 17m, defectQty = 3m,
            defectType = "color", disposition = "rework", replacementDueDate = "2026-12-28", remark = "集成测试色差 3 只",
            inspectedAt = "2026-12-20T00:00:00Z",
        })));
        var iqcId = created.GetProperty("inspectionId").GetInt64();
        created.GetProperty("inspectionCode").GetString().Should().StartWith("IQC-");
        created.GetProperty("hasException").GetBoolean().Should().BeTrue();
        created.GetProperty("supplierName").GetString().Should().Be("义乌潮玩配件");

        // 更新处置为让步接收 → 仍算异常；改为接收 → 移出异常队列
        await Envelope(await _client.SendAsync(Req(HttpMethod.Put, $"/api/iqc/{iqcId}", role: "yiyi_buyer", userId: "511", body: new
        {
            purchaseId, supplierId, inspectedQty = 20m, qualifiedQty = 17m, defectQty = 3m,
            defectType = "color", disposition = "concession", remark = "让步接收",
        })));
        var exceptions2 = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/iqc/exceptions", role: "yiyi_buyer", userId: "511")));
        exceptions2.EnumerateArray().Should().Contain(i => i.GetProperty("inspectionId").GetInt64() == iqcId);

        var accepted = await Envelope(await _client.SendAsync(Req(HttpMethod.Put, $"/api/iqc/{iqcId}", role: "yiyi_buyer", userId: "511", body: new
        {
            purchaseId, supplierId, inspectedQty = 20m, qualifiedQty = 20m, defectQty = 0m,
            defectType = "color", disposition = "accept", remark = "复检合格",
        })));
        accepted.GetProperty("hasException").GetBoolean().Should().BeFalse();
    }

    // ── 8. 供应商绩效 ────────────────────────────────────────────────────────

    [Fact]
    public async Task SupplierScorecard_AggregatesDelivery_Quality_AndExceptions()
    {
        var result = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/supplier/scorecard", role: "yiyi_buyer", userId: "511")));
        var rows = result.GetProperty("rows").EnumerateArray().ToList();

        // 广州礼盒制品（SUP-EY-002）：里程碑全部按期完成 → 交期达成 100%，IQC 全部合格
        var s2 = rows.Single(r => r.GetProperty("supplierCode").GetString() == "SUP-EY-002");
        s2.GetProperty("poCount").GetInt32().Should().Be(1);
        s2.GetProperty("deliveredCount").GetInt32().Should().Be(1);
        s2.GetProperty("onTimeCount").GetInt32().Should().Be(1);
        s2.GetProperty("onTimeRate").GetDecimal().Should().Be(1m);
        s2.GetProperty("qualityRate").GetDecimal().Should().Be(1m);
        s2.GetProperty("exceptionCount").GetInt32().Should().Be(0);

        // 深圳潮玩半成品（SUP-EY-003）：PO-EY-003 里程碑未全完成 → 未交付，onTimeRate=null；
        // IQC 抽检 50 / 合格 45 / 不良 5（刮花→补货）→ 合格率 0.9、异常 1 次
        var s3 = rows.Single(r => r.GetProperty("supplierCode").GetString() == "SUP-EY-003");
        s3.GetProperty("poCount").GetInt32().Should().Be(1);
        s3.GetProperty("totalAmount").GetDecimal().Should().Be(9600m); // 600×8 + 400×12
        s3.GetProperty("deliveredCount").GetInt32().Should().Be(0);
        s3.GetProperty("onTimeRate").ValueKind.Should().Be(JsonValueKind.Null);
        s3.GetProperty("inspectionCount").GetInt32().Should().Be(1);
        s3.GetProperty("inspectedQty").GetDecimal().Should().Be(50m);
        s3.GetProperty("defectQty").GetDecimal().Should().Be(5m);
        s3.GetProperty("qualityRate").GetDecimal().Should().Be(0.9m);
        s3.GetProperty("defectRate").GetDecimal().Should().Be(0.1m);
        s3.GetProperty("exceptionCount").GetInt32().Should().Be(1);

        // 盲盒三厂（仅 RFQ 报价、无 PO 无 IQC）不进绩效台账
        rows.Should().NotContain(r => r.GetProperty("supplierCode").GetString() == "SUP-EY-008");
        var amounts = rows.Select(r => r.GetProperty("totalAmount").GetDecimal()).ToList();
        amounts.Should().BeInDescendingOrder();
    }

    // ── 9. 工作台聚合 ────────────────────────────────────────────────────────

    [Fact]
    public async Task BuyerWorkbench_ShowsRfqTodo_Due_Overdue_Iqc_Tooling_Suppliers_AndDegradesMatching()
    {
        var data = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/buyer-workbench", role: "yiyi_buyer", userId: "511")));
        data.GetProperty("scopeAll").GetBoolean().Should().BeFalse();
        data.GetProperty("rfqs").EnumerateArray().Should().Contain(r => r.GetProperty("rfqCode").GetString() == DemoCompanyProfile.RfqDemo.RfqCode);
        data.GetProperty("toolings").GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(3);
        data.GetProperty("toolings").GetProperty("hiddenVariantCount").GetInt32().Should().BeGreaterThanOrEqualTo(1);
        data.GetProperty("suppliers").EnumerateArray().Should().NotBeEmpty();
        data.GetProperty("pendingIqc").EnumerateArray().Should().Contain(i => i.GetProperty("inspectionCode").GetString() == "IQC-20261220-001");
        // FIN 不可达时三单匹配降级，不影响工作台其它数据
        var matching = data.GetProperty("matching");
        matching.GetProperty("ok").GetBoolean().Should().BeFalse();
        matching.GetProperty("error").GetString().Should().NotBeNullOrWhiteSpace();

        // 管理员视角 scopeAll=true
        var adminData = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/buyer-workbench", role: "admin", userId: "1")));
        adminData.GetProperty("scopeAll").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task McWorkbench_ShowsMrpRequisitions_InTransit_AndWorkorderCount()
    {
        var data = await Envelope(await _client.SendAsync(Req(HttpMethod.Get, "/api/mc-workbench", role: "yiyi_mc", userId: "512")));
        data.GetProperty("mrp").GetProperty("runCode").GetString().Should().NotBeNullOrEmpty();
        data.GetProperty("inTransit").EnumerateArray().Should().NotBeEmpty();
        data.GetProperty("inTransit").EnumerateArray().Select(p => p.GetProperty("purchaseCode").GetString())
            .Should().Contain("PO-EY-003");
        data.GetProperty("pendingWorkOrders").GetInt32().Should().BeGreaterThan(0);
        data.GetProperty("requisitions").ValueKind.Should().Be(JsonValueKind.Array);
        data.GetProperty("requisitionRisks").ValueKind.Should().Be(JsonValueKind.Array);
        data.GetProperty("overdueMilestones").ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task Workbench_IsProtectedByRoleSpecificViewPermissions()
    {
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/buyer-workbench", role: "common"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/mc-workbench", role: "common"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/buyer-workbench", role: "editor,yiyi_sales", userId: "3"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "销售李四不能进入采购工作台");
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/mc-workbench", role: "editor,yiyi_sales", userId: "3"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "销售李四不能进入 MC 物控看板");
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/mc-workbench", role: "yiyi_buyer", userId: "511"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "采购员不能看物控看板");
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/buyer-workbench", role: "yiyi_mc", userId: "512"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "物控不能看采购员看板");
    }

    // ── 10. 采购员 / 物控角色权限边界 ────────────────────────────────────────

    [Fact]
    public async Task Permissions_BuyerAndMc_AreScoped_ToTheirOwnWriteActions()
    {
        // 匿名读 → 401
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/rfq", anon: true))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 读端点登录即可（普通员工可读）
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/rfq", role: "common"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/tooling", role: "common"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/iqc", role: "common"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.SendAsync(Req(HttpMethod.Get, "/api/supplier/scorecard", role: "common"))).StatusCode.Should().Be(HttpStatusCode.OK);

        // my-perms 与后端映射同源
        var buyerPerms = (await (await _client.SendAsync(Req(HttpMethod.Get, "/api/mes/my-perms", role: "yiyi_buyer", userId: "511")))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();
        buyerPerms.Should().Contain(["mes:rfq:manage", "mes:tooling:manage", "mes:iqc:manage", "mes:milestone:manage", "mes:purchase:manage", "mes:supplier:manage"]);
        buyerPerms.Should().NotContain("mes:workorder:manage");
        buyerPerms.Should().NotContain("mes:mrp:manage");

        var mcPerms = (await (await _client.SendAsync(Req(HttpMethod.Get, "/api/mes/my-perms", role: "yiyi_mc", userId: "512")))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();
        mcPerms.Should().Contain(["mes:mrp:manage", "mes:workorder:manage", "mes:milestone:manage"]);
        mcPerms.Should().NotContain("mes:rfq:manage");
        mcPerms.Should().NotContain("mes:purchase:manage");

        // 采购员可写询价 / 模具 / IQC / 里程碑；不可派工 / 跑 MRP / 排产
        var buyerBad = new (HttpMethod Method, string Url)[]
        {
            (HttpMethod.Post, "/api/workorder"),
            (HttpMethod.Post, "/api/mrp/runs"),
            (HttpMethod.Post, "/api/scheduling/plans"),
        };
        foreach (var (method, url) in buyerBad)
        {
            var resp = await _client.SendAsync(Req(method, url, role: "yiyi_buyer", userId: "511", body: new { }));
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"采购员不应能调用 {method} {url}");
        }

        // 物控 MC 可跟催里程碑 / 跑 MRP / 建工单；不可写询价 / 模具 / IQC / 采购单 / 供应商
        var mcBad = new (HttpMethod Method, string Url)[]
        {
            (HttpMethod.Post, "/api/rfq"),
            (HttpMethod.Post, "/api/tooling"),
            (HttpMethod.Post, "/api/iqc"),
            (HttpMethod.Post, "/api/purchase"),
            (HttpMethod.Post, "/api/supplier"),
        };
        foreach (var (method, url) in mcBad)
        {
            var resp = await _client.SendAsync(Req(method, url, role: "yiyi_mc", userId: "512", body: new { }));
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"物控 MC 不应能调用 {method} {url}");
        }
        // 物控可发起 MRP 运算（不被 403 拦截）
        var mrpResp = await _client.SendAsync(Req(HttpMethod.Post, "/api/mrp/runs", role: "yiyi_mc", userId: "512", body: new { }));
        mrpResp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
        // 采购员可登记模具（空 body 仅业务校验失败，不被 403 拦截）
        var toolingResp = await _client.SendAsync(Req(HttpMethod.Post, "/api/tooling", role: "yiyi_buyer", userId: "511", body: new { }));
        toolingResp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }
}

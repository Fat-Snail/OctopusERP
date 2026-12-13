using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 0.3：规则覆盖值优先于 FulfillmentDefaults 兜底。
/// 单个确定性用例：先确认兜底 → 设覆盖值验证生效 → 走 API 验证持久化。
/// </summary>
public class FulfillmentOverrideTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public FulfillmentOverrideTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<JsonElement> Data(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }

    private async Task<JsonElement> FirstCandidate(string orderNo)
    {
        var resp = await _client.PostAsJsonAsync("/api/fulfillment/route",
            new { orderNo, destinationCountry = "US", requiredQty = 1m });
        var data = await Data(resp);
        var candidates = data.GetProperty("candidates").EnumerateArray().ToList();
        candidates.Should().NotBeEmpty();
        return candidates[0];
    }

    [Fact]
    public async Task OverrideLifecycle_DefaultsThenOverrideThenApiPersist()
    {
        // 1) 未配置覆盖值 → 走兜底（维度统一为仓型 × 目的国）
        var c1 = await FirstCandidate("CB19-OVR-0001");
        var type = c1.GetProperty("warehouseType").GetString()!;
        type.Should().Be(WarehouseTypes.Overseas);
        c1.GetProperty("leadTimeDays").GetInt32().Should().Be(FulfillmentDefaults.LeadTimeDays(type, "US"));
        c1.GetProperty("shippingCost").GetDecimal().Should().Be(FulfillmentDefaults.ShippingCost(type, "US"));
        c1.GetProperty("taxRate").GetDecimal().Should().Be(FulfillmentDefaults.TaxRate(type, "US"));

        long ruleId;
        string ruleName;
        int priority;
        int wLead, wCost, wTax;
        decimal minQty;
        string? remark;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var rule = db.FulfillmentRules.AsNoTracking()
                .First(x => x.DestinationCountry == "US" && x.WarehouseType == WarehouseTypes.Overseas);
            rule.LeadTimeDaysOverride.Should().BeNull();
            ruleId = rule.RuleId; ruleName = rule.RuleName; priority = rule.Priority;
            wLead = rule.WeightLeadTime; wCost = rule.WeightShippingCost; wTax = rule.WeightTax;
            minQty = rule.MinAvailableQty; remark = rule.Remark;

            // 2) 直接改库设覆盖值 → 路由应优先用覆盖值
            rule.LeadTimeDaysOverride = 9;
            rule.ShippingCostOverride = 3m;
            rule.TaxRateOverride = 1m;
            db.FulfillmentRules.Update(rule);
            await db.SaveChangesAsync();
        }
        var c2 = await FirstCandidate("CB19-OVR-0002");
        c2.GetProperty("leadTimeDays").GetInt32().Should().Be(9);
        c2.GetProperty("shippingCost").GetDecimal().Should().Be(3m);
        c2.GetProperty("taxRate").GetDecimal().Should().Be(1m);

        // 3) 走 PUT 接口改覆盖值 → 验证 Controller 映射 + 路由口径
        var putResp = await _client.PutAsJsonAsync($"/api/fulfillment/rules/{ruleId}", new
        {
            ruleName, destinationCountry = "US", warehouseType = WarehouseTypes.Overseas,
            priority, weightLeadTime = wLead, weightShippingCost = wCost, weightTax = wTax,
            leadTimeDaysOverride = 4, shippingCostOverride = 6m, taxRateOverride = 7m,
            minAvailableQty = minQty, isActive = "1", remark,
        });
        var putData = await Data(putResp);
        putData.GetProperty("leadTimeDaysOverride").GetInt32().Should().Be(4);
        putData.GetProperty("shippingCostOverride").GetDecimal().Should().Be(6m);
        putData.GetProperty("taxRateOverride").GetDecimal().Should().Be(7m);

        var c3 = await FirstCandidate("CB19-OVR-0003");
        c3.GetProperty("leadTimeDays").GetInt32().Should().Be(4);
        c3.GetProperty("shippingCost").GetDecimal().Should().Be(6m);
        c3.GetProperty("taxRate").GetDecimal().Should().Be(7m);
    }
}

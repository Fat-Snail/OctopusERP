using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Tests;

/// <summary>CRM 合同明细 → PLM 商品主数据聚合：未配置链路时降级为本地快照 + 跳转链接。</summary>
public class PlmProductLinkTests(CrmTestFactory factory) : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Health_CrossSystem_ExposesPlmLinkWithoutSecret()
    {
        var json = await _client.GetFromJsonAsync<JsonDocument>("/health/cross-system");
        var links = json!.RootElement.GetProperty("data").EnumerateArray().ToList();
        var plm = links.FirstOrDefault(x => x.GetProperty("target").GetString() == "PLM");
        plm.Should().NotBe(default);
        plm.GetProperty("source").GetString().Should().Be("CRM");
        plm.GetProperty("configured").GetBoolean().Should().BeFalse();
        json.RootElement.GetRawText().Should().NotContain("secret");
    }

    [Fact]
    public async Task Contract_PlmProducts_DegradesWithLocalItemsAndLinks()
    {
        long contractId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var customer = await db.Customers.FirstAsync();
            var quote = await db.Quotes.FirstAsync();
            var now = DateTime.UtcNow;
            var contract = new CrmContract
            {
                ContractCode = $"TEST-{Guid.NewGuid():N}"[..16],
                QuoteId = quote.QuoteId,
                CustomerId = customer.CustomerId,
                Title = "PLM 关联测试合同",
                TotalAmount = 100m,
                Currency = "CNY",
                Status = "active",
                CreatedBy = 1,
                CreatedAt = now,
                UpdatedAt = now,
            };
            contract.Items.Add(new CrmContractItem
            {
                PlmProductId = 4, ProductName = "TS-RED-M", Quantity = 2m,
                Unit = "件", UnitPrice = 50m, Amount = 100m,
            });
            db.Contracts.Add(contract);
            await db.SaveChangesAsync();
            contractId = contract.ContractId;
        }

        var json = await _client.GetFromJsonAsync<JsonDocument>($"/api/contract/{contractId}/plm-products");
        json!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("plmAvailable").GetBoolean().Should().BeFalse();

        var items = data.GetProperty("items").EnumerateArray().ToList();
        items.Should().NotBeEmpty();
        var linked = items.First(x => x.GetProperty("plmProductId").ValueKind == System.Text.Json.JsonValueKind.Number);
        linked.GetProperty("product").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
        var itemLinks = linked.GetProperty("links").EnumerateArray().ToList();
        itemLinks.Should().ContainSingle();
        itemLinks[0].GetProperty("url").GetString().Should().Contain("5175");
    }

    [Fact]
    public async Task Contract_PlmProducts_UnknownId_Returns404()
    {
        var json = await _client.GetFromJsonAsync<JsonDocument>("/api/contract/99999999/plm-products");
        json!.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }
}

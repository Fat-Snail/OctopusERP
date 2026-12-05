using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusPLM.Api.Tests;

/// <summary>P0：跨系统链路配置必须可见，配置缺失不能再无声失败。</summary>
public class CrossSystemStatusTests(PlmTestFactory factory) : IClassFixture<PlmTestFactory>
{
    [Fact]
    public async Task HealthCrossSystem_ExposesConfiguredFlagsWithoutSecrets()
    {
        var client = factory.CreateClient();

        var resp = await client.GetAsync("/health/cross-system");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        json.Should().NotBeNull();
        var data = json!.RootElement.GetProperty("data");
        var links = data.EnumerateArray().ToList();

        links.Should().Contain(x =>
            x.GetProperty("source").GetString() == "PLM" &&
            x.GetProperty("target").GetString() == "WMS" &&
            x.GetProperty("configKey").GetString() == "Webhooks:WmsBaseUrl");
        links.Should().Contain(x =>
            x.GetProperty("source").GetString() == "PLM" &&
            x.GetProperty("target").GetString() == "CRM");

        var raw = await resp.Content.ReadAsStringAsync();
        raw.Should().NotContain("secret", "诊断端点不得泄露密钥");
    }
}

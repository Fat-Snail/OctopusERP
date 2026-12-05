using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-38 单据文档中心：统一归档、幂等、检索、下载。</summary>
public class DocumentCenterTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public DocumentCenterTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    [Fact]
    public async Task Seed_HasArchivedDocuments()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.Documents.Count().Should().BeGreaterThan(0);
        db.Documents.Should().OnlyContain(x => x.Status == "archived" && x.FileUrl.StartsWith("sim://"));
    }

    [Fact]
    public async Task Search_ReturnsRows_AndFiltersByDocType()
    {
        var (code, data) = await Read(await _client.GetAsync("/api/documents"));
        code.Should().Be(200);
        data.GetProperty("rows").EnumerateArray().Should().NotBeEmpty();

        var (_, filtered) = await Read(await _client.GetAsync("/api/documents?docType=label"));
        filtered.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("docType").GetString() == "label");
    }

    [Fact]
    public async Task ArchiveFromLabel_IsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var label = db.ShippingLabels.First();

        var (code1, _) = await Read(await _client.PostAsync($"/api/documents/archive/label/{label.LabelId}", null));
        var (code2, _) = await Read(await _client.PostAsync($"/api/documents/archive/label/{label.LabelId}", null));
        code1.Should().Be(200);
        code2.Should().Be(200);

        var count = db.Documents.Count(x => x.RefType == "SHIPPING_LABEL" && x.RefNo == label.LabelNo);
        count.Should().Be(1);
    }

    [Fact]
    public async Task Download_ReturnsSimUrl()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var doc = db.Documents.First();

        var (code, data) = await Read(await _client.GetAsync($"/api/documents/{doc.DocumentId}/download"));
        code.Should().Be(200);
        data.GetProperty("fileUrl").GetString().Should().StartWith("sim://");
    }

    [Fact]
    public async Task ArchiveCustomsDoc_RejectsUnarchivedDoc()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var draft = db.CustomsDocuments.FirstOrDefault(x => x.Status != "archived");
        if (draft is null) return; // 全部已归档时跳过
        var (code, _) = await Read(await _client.PostAsync($"/api/documents/archive/customs-doc/{draft.DocId}", null));
        code.Should().Be(400);
    }
}

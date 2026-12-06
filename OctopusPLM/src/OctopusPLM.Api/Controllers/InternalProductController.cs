using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusPLM.Api.Services;
using OctopusPLM.Infrastructure.Persistence;

namespace OctopusPLM.Api.Controllers;

/// <summary>
/// 供 WMS / MES / CRM / Retail 等内部系统拉取商品主数据的免 JWT 端点。
/// 鉴权：X-Plm-Signature: sha256={HMAC-SHA256(body, Webhooks:PlmSecret)}，恒定时间比较。
/// 只返回展示用快照字段，不返回任何可写属性。
/// </summary>
[ApiController]
public class InternalProductController(
    PlmDbContext db,
    ProductService service,
    IConfiguration config,
    IHostEnvironment env) : ControllerBase
{
    private const string DevelopmentDefaultSecret = "plm-shared-secret-dev";

    /// <summary>读取请求体并校验 HMAC。失败返回错误结果；成功返回原始 body。</summary>
    private async Task<(IActionResult? Error, string Body)> ReadAndVerifyAsync()
    {
        var configuredSecret = config["Webhooks:PlmSecret"];
        var secret = !string.IsNullOrWhiteSpace(configuredSecret)
            ? configuredSecret
            : env.IsDevelopment() || env.IsEnvironment("Test") ? DevelopmentDefaultSecret : null;
        if (secret is null)
            return (StatusCode(503, new { code = 503, msg = "内部接口密钥未配置" }), string.Empty);

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var signature = Request.Headers["X-Plm-Signature"].FirstOrDefault();
        if (string.IsNullOrEmpty(signature) || !signature.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return (Unauthorized(new { code = 401, msg = "缺少签名" }), string.Empty);

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));
        var provided = signature["sha256=".Length..];
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided)))
            return (Unauthorized(new { code = 401, msg = "签名验证失败" }), string.Empty);

        return (null, body);
    }

    /// <summary>按 ID 批量取商品快照（含 SKU）。</summary>
    [HttpPost("/api/product/internal/batch")]
    [AllowAnonymous]
    public async Task<IActionResult> Batch()
    {
        var (error, body) = await ReadAndVerifyAsync();
        if (error != null) return error;

        var payload = JsonSerializer.Deserialize<InternalBatchRequest>(body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var ids = (payload?.ProductIds ?? []).Where(x => x > 0).Distinct().Take(200).ToList();
        if (ids.Count == 0) return Ok(new { code = 200, msg = "ok", data = Array.Empty<InternalProductDto>() });

        var products = await db.Products
            .Where(x => ids.Contains(x.ProductId))
            .Include(x => x.Category)
            .Include(x => x.Skus)
            .ToListAsync();

        var rows = products.OrderBy(x => ids.IndexOf(x.ProductId)).Select(p => new InternalProductDto
        {
            ProductId = p.ProductId,
            ProductName = p.ProductName,
            CategoryName = p.Category?.Name ?? string.Empty,
            MainImage = p.MainImage,
            Description = p.Description,
            Attributes = p.GetAttributes(),
            Status = p.Status,
            StyleCode = p.StyleCode,
            SeasonCode = p.SeasonCode,
            Series = p.Series,
            SourceChannel = p.SourceChannel,
            Skus = p.Skus.Select(s => new InternalSkuDto
            {
                SkuId = s.SkuId,
                SkuCode = s.SkuCode,
                Barcode = s.Barcode,
                Price = s.Price,
                CostPrice = s.CostPrice,
                Stock = s.Stock,
                Status = s.Status,
                SaleAttributes = s.GetSaleAttributes(),
            }).ToList(),
        }).ToList();

        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    /// <summary>按关键字搜索商品（供零售商城选品），返回商品概要（不含 SKU）。</summary>
    [HttpPost("/api/product/internal/search")]
    [AllowAnonymous]
    public async Task<IActionResult> Search()
    {
        var (error, body) = await ReadAndVerifyAsync();
        if (error != null) return error;

        var payload = JsonSerializer.Deserialize<InternalSearchRequest>(body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var page = Math.Max(1, payload?.Page ?? 1);
        var size = Math.Clamp(payload?.Size ?? 20, 1, 50);

        var (rows, total) = await service.GetListAsync(page, size, null, payload?.Keyword, null);
        var data = rows.Select(r => new InternalProductSummary
        {
            ProductId = r.ProductId,
            ProductName = r.ProductName,
            MainImage = r.MainImage,
            Status = r.Status,
            StatusLabel = r.StatusLabel,
            MinPrice = r.MinPrice,
            MaxPrice = r.MaxPrice,
            SkuCount = r.SkuCount,
        }).ToList();

        return Ok(new { code = 200, msg = "ok", data = new { rows = data, total } });
    }
}

public sealed class InternalBatchRequest
{
    public long[]? ProductIds { get; set; }
}

public sealed class InternalSearchRequest
{
    public string? Keyword { get; set; }
    public int Page { get; set; } = 1;
    public int Size { get; set; } = 20;
}

public sealed class InternalProductSummary
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? MainImage { get; set; }
    public string Status { get; set; } = string.Empty;
    public string StatusLabel { get; set; } = string.Empty;
    public decimal MinPrice { get; set; }
    public decimal MaxPrice { get; set; }
    public int SkuCount { get; set; }
}

public sealed class InternalProductDto
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string? MainImage { get; set; }
    public string? Description { get; set; }
    public Dictionary<string, string> Attributes { get; set; } = new();
    public string Status { get; set; } = string.Empty;
    public string? StyleCode { get; set; }
    public string? SeasonCode { get; set; }
    public string? Series { get; set; }
    public string? SourceChannel { get; set; }
    public List<InternalSkuDto> Skus { get; set; } = new();
}

public sealed class InternalSkuDto
{
    public long SkuId { get; set; }
    public string SkuCode { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public decimal Price { get; set; }
    public decimal? CostPrice { get; set; }
    public int Stock { get; set; }
    public int Status { get; set; }
    public Dictionary<string, string> SaleAttributes { get; set; } = new();
}
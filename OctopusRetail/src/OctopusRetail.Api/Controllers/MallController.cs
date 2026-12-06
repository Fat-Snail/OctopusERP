using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusRetail.Api.Dtos;
using OctopusRetail.Api.Multitenancy;
using OctopusRetail.Api.Services;

namespace OctopusRetail.Api.Controllers;

/// <summary>
/// To-C 商城接口。店主侧（owner/manager）管理商品/上架/库存；
/// 租户内任意有效成员可浏览在售商品（catalog）。
/// </summary>
[ApiController]
[Authorize]
[Route("api/retail/mall")]
public class MallController(
    MallService svc,
    TenantAuthorization auth,
    ITenantContext tenant,
    CurrentUser currentUser) : ControllerBase
{
    private async Task<bool> CanManageAsync(CancellationToken ct)
    {
        var role = await auth.GetRoleAsync(currentUser.Sub, tenant.TenantId!, ct);
        return role is TenantAuthorization.RoleOwner or TenantAuthorization.RoleManager;
    }

    private Task<bool> IsMemberAsync(CancellationToken ct) =>
        auth.IsMemberAsync(currentUser.Sub, tenant.TenantId!, ct);

    // ── 店主侧 ────────────────────────────────────────────
    [HttpGet("products")]
    public async Task<ApiResponse<List<MallProductResponse>>> ListProducts(CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<List<MallProductResponse>>.Fail("无权访问", 403);
        return ApiResponse<List<MallProductResponse>>.Success(await svc.ListProductsAsync(ct));
    }

    [HttpPost("products")]
    public async Task<ApiResponse<MallProductResponse>> AddSelf(
        [FromBody] CreateSelfProductRequest req, CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<MallProductResponse>.Fail("无权访问", 403);
        try
        {
            var p = await svc.AddSelfAsync(req, ct);
            return await LoadAsync(p.Id, listedOnly: false, ct);
        }
        catch (MallException ex) { return ApiResponse<MallProductResponse>.Fail(ex.Message, 400); }
    }

    [HttpPost("products/from-plm")]
    public async Task<ApiResponse<MallProductResponse>> FromPlm(
        [FromBody] ListFromPlmRequest req, CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<MallProductResponse>.Fail("无权访问", 403);
        try
        {
            var p = await svc.ListFromPlmAsync(req, ct);
            return await LoadAsync(p.Id, listedOnly: false, ct);
        }
        catch (MallException ex) { return ApiResponse<MallProductResponse>.Fail(ex.Message, 400); }
    }

    [HttpPut("products/{id:long}")]
    public async Task<ApiResponse<MallProductResponse>> Update(
        long id, [FromBody] UpdateProductRequest req, CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<MallProductResponse>.Fail("无权访问", 403);
        try
        {
            await svc.UpdateProductAsync(id, req, ct);
            return await LoadAsync(id, listedOnly: false, ct);
        }
        catch (MallException ex) { return ApiResponse<MallProductResponse>.Fail(ex.Message, 400); }
    }

    [HttpPut("products/{id:long}/stock")]
    public async Task<ApiResponse<MallProductResponse>> UpdateStock(
        long id, [FromBody] UpdateStockRequest req, CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<MallProductResponse>.Fail("无权访问", 403);
        try
        {
            await svc.UpdateStockAsync(id, req, ct);
            return await LoadAsync(id, listedOnly: false, ct);
        }
        catch (MallException ex) { return ApiResponse<MallProductResponse>.Fail(ex.Message, 400); }
    }

    [HttpPost("products/{id:long}/offline")]
    public async Task<ApiResponse<MallProductResponse>> Offline(long id, CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<MallProductResponse>.Fail("无权访问", 403);
        try
        {
            await svc.OfflineAsync(id, ct);
            return await LoadAsync(id, listedOnly: false, ct);
        }
        catch (MallException ex) { return ApiResponse<MallProductResponse>.Fail(ex.Message, 400); }
    }

    // ── 顾客侧（任意有效成员）────────────────────────────
    [HttpGet("catalog")]
    public async Task<ApiResponse<List<MallProductResponse>>> Catalog(CancellationToken ct)
    {
        if (!await IsMemberAsync(ct)) return ApiResponse<List<MallProductResponse>>.Fail("无权访问", 403);
        return ApiResponse<List<MallProductResponse>>.Success(await svc.ListCatalogAsync(ct));
    }

    [HttpGet("products/{id:long}")]
    public async Task<ApiResponse<MallProductResponse>> GetOne(long id, CancellationToken ct)
    {
        if (!await IsMemberAsync(ct)) return ApiResponse<MallProductResponse>.Fail("无权访问", 403);
        var manage = await CanManageAsync(ct);
        return await LoadAsync(id, listedOnly: !manage, ct);
    }

    // ── PLM 选品（店主侧搜索/看 SKU 与可用量）──────────
    [HttpGet("plm/products")]
    public async Task<ApiResponse<PlmSearchData>> SearchPlm(
        [FromQuery] string? keyword, [FromQuery] int page = 1, [FromQuery] int size = 20, CancellationToken ct = default)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<PlmSearchData>.Fail("无权访问", 403);
        return ApiResponse<PlmSearchData>.Success(await svc.SearchPlmAsync(keyword, page, size, ct));
    }

    [HttpGet("plm/products/{id:long}")]
    public async Task<ApiResponse<PlmSelectionResponse>> PlmProduct(long id, CancellationToken ct)
    {
        if (!await CanManageAsync(ct)) return ApiResponse<PlmSelectionResponse>.Fail("无权访问", 403);
        var r = await svc.GetPlmSelectionAsync(id, ct);
        return r is null
            ? ApiResponse<PlmSelectionResponse>.Fail("PLM 商品不存在或不可达", 404)
            : ApiResponse<PlmSelectionResponse>.Success(r);
    }

    private async Task<ApiResponse<MallProductResponse>> LoadAsync(long id, bool listedOnly, CancellationToken ct)
    {
        var dto = await svc.GetProductAsync(id, listedOnly, ct);
        return dto is null
            ? ApiResponse<MallProductResponse>.Fail("商品不存在", 404)
            : ApiResponse<MallProductResponse>.Success(dto);
    }
}
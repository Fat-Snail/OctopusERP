namespace OctopusRetail.Api.Dtos;

// ── 前端请求 ─────────────────────────────────────────────
public class CreateSelfProductRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? MainImage { get; set; }
    public decimal Price { get; set; }
    public decimal AvailableQty { get; set; }
}

public class ListFromPlmRequest
{
    public long PlmProductId { get; set; }
    public long PlmSkuId { get; set; }
    public string? Name { get; set; }
    public decimal Price { get; set; }
    public decimal LockQty { get; set; }
}

public class UpdateProductRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? MainImage { get; set; }
    public decimal? Price { get; set; }
}

public class UpdateStockRequest
{
    public decimal AvailableQty { get; set; }
}

// ── 响应 ─────────────────────────────────────────────────
public class MallProductResponse
{
    public long Id { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? MainImage { get; set; }
    public decimal Price { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal AvailableQty { get; set; }
    public decimal LockedQty { get; set; }
    public string? PlmSkuCode { get; set; }
}

// ── 跨系统客户端 DTO ─────────────────────────────────────
public class ApiWrapper<T>
{
    public int Code { get; set; }
    public string Msg { get; set; } = string.Empty;
    public T? Data { get; set; }
}

public class PlmBatchRequest
{
    public long[] ProductIds { get; set; } = System.Array.Empty<long>();
}

public class PlmProductDto
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? MainImage { get; set; }
    public List<PlmSkuDto> Skus { get; set; } = new();
}

public class PlmSkuDto
{
    public long SkuId { get; set; }
    public string SkuCode { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public decimal Price { get; set; }
    public decimal? CostPrice { get; set; }
}

public class WmsInventoryRow
{
    public long InventoryId { get; set; }
    public string? ProductCode { get; set; }
    public decimal Quantity { get; set; }
    public decimal LockedQuantity { get; set; }
    public decimal AvailableQuantity { get; set; }
    public long WarehouseId { get; set; }
}
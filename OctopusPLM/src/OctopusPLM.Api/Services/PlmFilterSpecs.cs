using OctopusPLM.Core.Entities;

namespace OctopusPLM.Api.Services;

/// <summary>
/// PLM 列表自定义筛选白名单：仅允许下列字段与运算符参与表达式树构建，
/// 不拼接 SQL；非法规则一律忽略，前后端空值/日期语义一致。
/// </summary>
public static class PlmFilterSpecs
{
    public static readonly IReadOnlyList<FilterFieldSpec> ProductFields =
    [
        new("productId", FilterValueKind.Long, nameof(Product.ProductId)),
        new("productName", FilterValueKind.String, nameof(Product.ProductName)),
        new("categoryId", FilterValueKind.Long, nameof(Product.CategoryId)),
        new("status", FilterValueKind.String, nameof(Product.Status)),
        new("itemType", FilterValueKind.String, nameof(Product.ItemType)),
        new("sourceChannel", FilterValueKind.String, nameof(Product.SourceChannel)),
        new("sourceId", FilterValueKind.String, nameof(Product.SourceId)),
        new("sourceCategoryName", FilterValueKind.String, nameof(Product.SourceCategoryName)),
        new("seasonCode", FilterValueKind.String, nameof(Product.SeasonCode)),
        new("styleCode", FilterValueKind.String, nameof(Product.StyleCode)),
        new("series", FilterValueKind.String, nameof(Product.Series)),
        new("createdBy", FilterValueKind.Long, nameof(Product.CreatedBy)),
        new("createdAt", FilterValueKind.Date, nameof(Product.CreatedAt)),
        new("updatedAt", FilterValueKind.Date, nameof(Product.UpdatedAt)),
    ];

    public static readonly IReadOnlyList<FilterFieldSpec> MaterialFields =
    [
        new("materialId", FilterValueKind.Long, nameof(Material.MaterialId)),
        new("materialCode", FilterValueKind.String, nameof(Material.MaterialCode)),
        new("materialName", FilterValueKind.String, nameof(Material.MaterialName)),
        new("specification", FilterValueKind.String, nameof(Material.Specification)),
        new("baseUnit", FilterValueKind.String, nameof(Material.BaseUnit)),
        new("materialType", FilterValueKind.String, nameof(Material.MaterialType)),
        new("status", FilterValueKind.String, nameof(Material.Status)),
        new("createdBy", FilterValueKind.Long, nameof(Material.CreatedBy)),
        new("createdAt", FilterValueKind.Date, nameof(Material.CreatedAt)),
        new("updatedAt", FilterValueKind.Date, nameof(Material.UpdatedAt)),
    ];

    public static IQueryable<Product> ApplyProducts(IQueryable<Product> query, string? rules)
    {
        var expr = DynamicFilterBuilder.Build<Product>(DynamicFilterBuilder.Parse(rules), ProductFields);
        return expr is null ? query : query.Where(expr);
    }

    public static IQueryable<Material> ApplyMaterials(IQueryable<Material> query, string? rules)
    {
        var expr = DynamicFilterBuilder.Build<Material>(DynamicFilterBuilder.Parse(rules), MaterialFields);
        return expr is null ? query : query.Where(expr);
    }
}

using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-06 计费重计算请求；长度单位为厘米，实重单位千克。</summary>
public record ChargeableWeightRequest(
    decimal ActualWeightKg,
    decimal LengthCm,
    decimal WidthCm,
    decimal HeightCm,
    decimal? Divisor = null);

/// <summary>
/// CB-06 计量与材积换算：重量/长度/体积互转 + 材积重（长宽高/除数）+ 计费重取大。
/// 头程与尾程共用，除数默认 6000（可在 Measurement:VolumetricDivisor 配置）。
/// </summary>
public class MeasurementService(WmsDbContext db, Microsoft.Extensions.Configuration.IConfiguration config)
{
    private static readonly Dictionary<string, decimal> Factors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["kg"] = 1m, ["g"] = 0.001m, ["lb"] = 0.45359237m, ["oz"] = 0.028349523m,
        ["t"] = 1000m,
        ["cm"] = 0.01m, ["m"] = 1m, ["mm"] = 0.001m, ["inch"] = 0.0254m, ["in"] = 0.0254m, ["ft"] = 0.3048m,
        ["cbm"] = 1m, ["m3"] = 1m, ["l"] = 0.001m, ["ml"] = 0.000001m, ["ft3"] = 0.028316846592m,
    };

    public static readonly string[] Categories = ["weight", "length", "volume"];

    public decimal DefaultDivisor
    {
        get
        {
            var raw = config["Measurement:VolumetricDivisor"];
            return decimal.TryParse(raw, out var d) && d > 0 ? d : 6000m;
        }
    }

    public (decimal Value, string? Error) Convert(decimal value, string from, string to)
    {
        if (!Factors.TryGetValue(from ?? "", out var fFrom)) return (0, $"不支持的源单位：{from}");
        if (!Factors.TryGetValue(to ?? "", out var fTo)) return (0, $"不支持的目标单位：{to}");
        if (CategoryOf(from) != CategoryOf(to)) return (0, $"单位类别不一致：{from} → {to}");
        return (value * fFrom / fTo, null);
    }

    private static string CategoryOf(string? unit)
    {
        unit ??= "";
        if (unit.Equals("kg", StringComparison.OrdinalIgnoreCase) || unit.Equals("g", StringComparison.OrdinalIgnoreCase)
            || unit.Equals("lb", StringComparison.OrdinalIgnoreCase) || unit.Equals("oz", StringComparison.OrdinalIgnoreCase)
            || unit.Equals("t", StringComparison.OrdinalIgnoreCase)) return "weight";
        if (unit.Equals("cm", StringComparison.OrdinalIgnoreCase) || unit.Equals("m", StringComparison.OrdinalIgnoreCase)
            || unit.Equals("mm", StringComparison.OrdinalIgnoreCase) || unit.Equals("inch", StringComparison.OrdinalIgnoreCase)
            || unit.Equals("in", StringComparison.OrdinalIgnoreCase) || unit.Equals("ft", StringComparison.OrdinalIgnoreCase)) return "length";
        return "volume";
    }

    public (decimal VolumetricKg, decimal ChargeableKg, string? Error) Calculate(ChargeableWeightRequest req)
    {
        if (req.LengthCm < 0 || req.WidthCm < 0 || req.HeightCm < 0) return (0, 0, "长宽高不能为负数");
        if (req.ActualWeightKg < 0) return (0, 0, "实重不能为负数");
        var divisor = req.Divisor ?? DefaultDivisor;
        if (divisor <= 0) return (0, 0, "材积除数必须大于 0");
        var volumetric = req.LengthCm * req.WidthCm * req.HeightCm / divisor;
        return (volumetric, Math.Max(req.ActualWeightKg, volumetric), null);
    }

    /// <summary>按 PLM 商品跨境档案的尺寸/毛重计算材积重与计费重。</summary>
    public async Task<object?> CalculateForProductAsync(long plmProductId)
    {
        var p = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == plmProductId);
        if (p is null) return null;
        var result = Calculate(new ChargeableWeightRequest(
            p.GrossWeight, p.Length, p.Width, p.Height));
        return new
        {
            plmProductId,
            p.ProductName,
            actualWeightKg = p.GrossWeight,
            lengthCm = p.Length, widthCm = p.Width, heightCm = p.Height,
            volumetricWeightKg = result.VolumetricKg,
            chargeableWeightKg = result.ChargeableKg,
            divisor = DefaultDivisor,
        };
    }
}

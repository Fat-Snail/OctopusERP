using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// 阶段 2：出库单跨境字段的**统一读取入口**（外挂优先、核心回退）。
///
/// 写入侧由 WmsDbContext.SaveChanges 自动双写（核心字段 + 外挂表），
/// 本服务负责读取：先读外挂表；外挂记录缺失的历史数据回退到主表字段。
/// 所有跨境字段读取点已迁到本服务（阶段 2 收尾），主表字段仅作为回退与写入镜像保留，
/// 待前端契约切换后可移除。
/// </summary>
public class OutboundCustomsInfoService(WmsDbContext db)
{
    /// <summary>读取出库单的跨境信息：外挂表优先，缺失时回退主表字段。</summary>
    public async Task<WmsOutboundCustomsInfo?> GetAsync(long outboundId)
    {
        var info = await db.OutboundCustomsInfos
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.OutboundId == outboundId);
        if (info is not null) return info;

        // 回退：外挂表无记录（历史库/迁移间隙），从主表字段构造快照
        var order = await db.OutboundOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.OutboundId == outboundId);
        return order is null ? null : FromOrder(order);
    }

    /// <summary>
    /// 读取已加载出库单的跨境信息：外挂表优先，缺失时用传入的 order 构造回退。
    /// 供已通过 EF 加载 order 的服务使用，省掉回退时的一次主表查询。
    /// </summary>
    public async Task<WmsOutboundCustomsInfo> GetForOrderAsync(WmsOutboundOrder order)
    {
        var info = await db.OutboundCustomsInfos
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.OutboundId == order.OutboundId);
        return info ?? FromOrder(order);
    }

    /// <summary>
    /// 批量读取：一次查询取回所有外挂记录，缺失的用传入的 order 回退。
    /// 供合单等多单场景使用，避免 N+1 查询。
    /// </summary>
    public async Task<Dictionary<long, WmsOutboundCustomsInfo>> GetForOrdersAsync(IEnumerable<WmsOutboundOrder> orders)
    {
        var list = orders.ToList();
        if (list.Count == 0) return [];
        var ids = list.Select(x => x.OutboundId).ToList();
        var infos = await db.OutboundCustomsInfos
            .AsNoTracking()
            .Where(x => ids.Contains(x.OutboundId))
            .ToListAsync();
        var map = infos.ToDictionary(x => x.OutboundId);
        foreach (var order in list)
            if (!map.ContainsKey(order.OutboundId))
                map[order.OutboundId] = FromOrder(order);
        return map;
    }

    /// <summary>是否为跨境单（按外挂表目的国判定，回退主表）。</summary>
    public async Task<bool> IsCrossBorderAsync(long outboundId)
    {
        var info = await GetAsync(outboundId);
        return info is not null && !string.IsNullOrWhiteSpace(info.DestinationCountry);
    }

    /// <summary>从主表字段构造外挂快照（回退路径唯一实现）。</summary>
    private static WmsOutboundCustomsInfo FromOrder(WmsOutboundOrder order) => new()
    {
        OutboundId = order.OutboundId,
        DeclareInfoJson = order.DeclareInfoJson,
        PackageWeight = order.PackageWeight,
        PackageVolume = order.PackageVolume,
        ParcelCount = order.ParcelCount,
        DestinationCountry = order.DestinationCountry,
        Incoterm = order.Incoterm,
        CurrencyCode = order.CurrencyCode,
        EstimatedTaxAmount = order.EstimatedTaxAmount,
        TaxQuoteJson = order.TaxQuoteJson,
    };
}
using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// 阶段 2：出库单跨境字段的**统一读取入口**（外挂优先、核心回退）。
///
/// 写入侧由 WmsDbContext.SaveChanges 自动双写（核心字段 + 外挂表），
/// 本服务负责读取：先读外挂表；外挂记录缺失的历史数据回退到主表字段。
/// 现有流程仍直接读主表字段（零破坏），后续可逐点迁到本服务，
/// 待全部读取点迁移后即可移除主表跨境字段，完成外挂收尾。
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
        if (order is null) return null;
        return new WmsOutboundCustomsInfo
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

    /// <summary>是否为跨境单（按外挂表目的国判定，回退主表）。</summary>
    public async Task<bool> IsCrossBorderAsync(long outboundId)
    {
        var info = await GetAsync(outboundId);
        return info is not null && !string.IsNullOrWhiteSpace(info.DestinationCountry);
    }
}

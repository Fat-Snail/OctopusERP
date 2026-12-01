using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

public class CatalogService(OmsDbContext db)
{
    public async Task<List<OmsChannel>> GetChannelsAsync() =>
        await db.Channels.OrderBy(x => x.ChannelId).ToListAsync();

    public async Task<List<OmsShop>> GetShopsAsync(long? channelId = null)
    {
        var q = db.Shops.AsQueryable();
        if (channelId.HasValue) q = q.Where(x => x.ChannelId == channelId.Value);
        return await q.OrderBy(x => x.ShopId).ToListAsync();
    }

    public async Task<List<OmsSkuMapping>> GetMappingsAsync(long? channelId = null) =>
        await db.SkuMappings
            .Where(x => !channelId.HasValue || x.ChannelId == channelId.Value)
            .OrderBy(x => x.MappingId).ToListAsync();

    public async Task<(OmsSkuMapping? mapping, string? error)> CreateMappingAsync(long channelId, string channelSkuCode, long plmProductId, string? note)
    {
        if (string.IsNullOrEmpty(channelSkuCode)) return (null, "渠道 SKU 编码必填");
        if (await db.SkuMappings.AnyAsync(x => x.ChannelId == channelId && x.ChannelSkuCode == channelSkuCode))
            return (null, "该渠道下此 SKU 已映射");
        var m = new OmsSkuMapping
        {
            ChannelId = channelId, ChannelSkuCode = channelSkuCode,
            PlmProductId = plmProductId, Note = note, CreatedAt = DateTime.UtcNow,
        };
        db.SkuMappings.Add(m);
        await db.SaveChangesAsync();
        return (m, null);
    }
}

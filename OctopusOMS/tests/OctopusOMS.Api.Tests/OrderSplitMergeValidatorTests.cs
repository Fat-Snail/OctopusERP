using OctopusOMS.Api.Persistence;
using OctopusOMS.Api.Services;
using Xunit;

namespace OctopusOMS.Api.Tests;

public class OrderSplitMergeValidatorTests
{
    private static OmsOrder Order(string no, string status = "created", decimal paid = 0,
        long shopId = 1, long warehouse = 0, string? currency = "CNY")
    {
        var o = new OmsOrder
        {
            OrderNo = no,
            ShopId = shopId,
            Status = status,
            PaidAmount = paid,
            Currency = currency ?? "CNY",
            CustomerName = "同一买家",
            ShipAddress = "上海市浦东新区芳甸路 1099 号",
            WarehouseCode = warehouse == 0 ? "WH-SH-01" : $"WH-{warehouse}",
            OrderDate = DateTime.UtcNow,
        };
        return o;
    }

    private static OmsOrderItem Item(long id, string sku, decimal qty, decimal price, bool gift = false)
        => new() { ItemId = id, ChannelSkuCode = sku, ProductName = sku, Quantity = qty, UnitPrice = price, Amount = gift ? 0 : qty * price, IsGift = gift };

    [Fact]
    public void Merge_Rejects_Processing_And_WmsPushed()
    {
        var a = Order("A", "processing");
        var b = Order("B", "processing");
        Assert.Contains("仅支持 created/paid", OrderSplitMergeValidator.ValidateMerge([a, b])!);

        a.Status = "paid"; a.WmsOutboundOrderId = 99;
        Assert.Contains("已下推 WMS", OrderSplitMergeValidator.ValidateMerge([a, b])!);
    }

    [Fact]
    public void Merge_Rejects_CrossWarehouse_CrossShop_CrossCurrency()
    {
        var a = Order("A");
        var b = Order("B", warehouse: 2);
        Assert.Contains("同一分配仓库", OrderSplitMergeValidator.ValidateMerge([a, b])!);

        b.WarehouseCode = a.WarehouseCode; b.ShopId = 2;
        Assert.Contains("同一店铺", OrderSplitMergeValidator.ValidateMerge([a, b])!);

        b.ShopId = a.ShopId; b.Currency = "USD";
        Assert.Contains("同一币种", OrderSplitMergeValidator.ValidateMerge([a, b])!);
    }

    [Fact]
    public void Merge_Rejects_MixedPaidStatus()
    {
        var a = Order("A", "created");
        var b = Order("B", "paid", paid: 100);
        Assert.Contains("支付状态不一致", OrderSplitMergeValidator.ValidateMerge([a, b])!);
    }

    [Fact]
    public void Merge_Accepts_SameContext()
    {
        var a = Order("A", "paid", 100);
        var b = Order("B", "paid", 200);
        Assert.Null(OrderSplitMergeValidator.ValidateMerge([a, b]));
    }

    [Fact]
    public void Split_Requires_Full_Coverage_Without_Duplication()
    {
        var o = Order("A");
        o.Items.AddRange([Item(1, "SKU-1", 2, 10), Item(2, "SKU-2", 1, 20), Item(3, "GIFT", 1, 0, true)]);

        Assert.Contains("至少需要 2 个分组", OrderSplitMergeValidator.ValidateSplit(o, [[1, 2, 3]])!);
        Assert.Contains("重复分配", OrderSplitMergeValidator.ValidateSplit(o, [[1, 2], [2, 3]])!);
        Assert.Contains("全部明细", OrderSplitMergeValidator.ValidateSplit(o, [[1], [2]])!);
        Assert.Contains("不属于该订单", OrderSplitMergeValidator.ValidateSplit(o, [[1, 99], [2, 3]])!);
        Assert.Null(OrderSplitMergeValidator.ValidateSplit(o, [[1, 3], [2]]));
    }

    [Fact]
    public void Conservation_Checks_Sku_Amount_And_Paid()
    {
        var before = new List<OmsOrderItem> { Item(1, "SKU-1", 2, 10), Item(2, "GIFT", 1, 0, true) };
        var after = new List<OmsOrderItem> { Item(3, "SKU-1", 1, 10), Item(4, "SKU-1", 1, 10), Item(5, "GIFT", 1, 0, true) };
        Assert.Null(OrderSplitMergeValidator.AssertConservation(before, after, 20, 20, 15, 15));

        var shortQty = new List<OmsOrderItem> { Item(6, "SKU-1", 1, 10), Item(7, "GIFT", 1, 0, true) };
        Assert.Contains("SKU SKU-1 数量不守恒", OrderSplitMergeValidator.AssertConservation(before, shortQty, 20, 20, 15, 15)!);
        Assert.Contains("SKU 种类不守恒", OrderSplitMergeValidator.AssertConservation(before, after.Take(2).ToList(), 20, 20, 15, 15)!);
        Assert.Contains("订单金额不守恒", OrderSplitMergeValidator.AssertConservation(before, after, 20, 19, 15, 15)!);
        Assert.Contains("已付金额不守恒", OrderSplitMergeValidator.AssertConservation(before, after, 20, 20, 15, 14)!);
    }

    [Fact]
    public void AllocatePaidAmount_Assigns_Remainder_To_Last()
    {
        var parts = OrderSplitMergeValidator.AllocatePaidAmount(100m, [33.33m, 33.33m, 33.34m]);
        Assert.Equal(100m, parts.Sum());
        Assert.Equal(33.33m, parts[0]);
        Assert.Equal(33.34m, parts[2]);
    }
}

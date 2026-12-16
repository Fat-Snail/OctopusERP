using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Tests;

/// <summary>易潮玩采购单 + MES 侧 BOM 快照种子：跨库固定 ID、供应商关联、幂等校验。</summary>
public class ChiChaoWanPurchaseSeedTests
{
    private static SqliteConnection NewDb(out MesDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<MesDbContext>().UseSqlite(conn).Options;
        db = new MesDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    private static void PlantSuppliers(MesDbContext db) => MesDbSeeder.SeedCompanyProfileSuppliers(db);

    [Fact]
    public void SeedPurchases_PlantsOrders_LinksSuppliersAndInboundIds()
    {
        using var conn = NewDb(out var db);
        PlantSuppliers(db);
        MesDbSeeder.SeedChiChaoWanPurchases(db);

        foreach (var po in DemoCompanyProfile.Purchases)
        {
            var order = db.PurchaseOrders.Single(p => p.PurchaseCode == po.Code);
            order.PurchaseId.Should().Be(DemoCompanyProfile.PurchaseIdFor(po.Code));
            order.Status.Should().Be("approved");
            order.TotalAmount.Should().Be(DemoCompanyProfile.PurchaseAmount(po));
            order.WmsInboundOrderId.Should().Be(DemoCompanyProfile.InboundIdFor(po.Code));

            var supplier = db.Suppliers.Single(s => s.SupplierCode == po.SupplierCode);
            order.SupplierId.Should().Be(supplier.SupplierId);
            supplier.Category.Should().NotBeNullOrEmpty();

            order.Items.Should().HaveCount(po.Lines.Length);
            order.Items.Sum(i => i.Amount).Should().Be(order.TotalAmount);
        }

        // MES 侧 BOM 快照（按 SkuCode + V1.0 建键，与 PLM 同步同键）
        foreach (var mfg in DemoCompanyProfile.Manufacturing)
        {
            var product = db.Products.Single(p => p.ProductCode == mfg.SkuCode && p.Version == mfg.Version);
            var bom = db.Boms.Single(b => b.ProductId == product.ProductId && b.Version == mfg.Version);
            bom.Items.Should().HaveCount(mfg.Lines.Length);
        }
    }

    [Fact]
    public void SeedChiChaoWanPurchases_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantSuppliers(db);
        MesDbSeeder.SeedChiChaoWanPurchases(db);
        MesDbSeeder.SeedChiChaoWanPurchases(db);

        db.PurchaseOrders.Count(p => p.PurchaseCode.StartsWith("PO-EY-")).Should().Be(DemoCompanyProfile.Purchases.Length);
        db.Boms.Count().Should().Be(DemoCompanyProfile.Manufacturing.Length);
    }
}

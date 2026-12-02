using Microsoft.EntityFrameworkCore;

namespace OctopusWMS.Api.Persistence;

public class WmsDbContext : DbContext
{
    public WmsDbContext(DbContextOptions<WmsDbContext> options) : base(options) { }

    public DbSet<WmsSyncUser> SyncUsers => Set<WmsSyncUser>();
    public DbSet<WmsWarehouse> Warehouses => Set<WmsWarehouse>();
    public DbSet<WmsCustomsProduct> CustomsProducts => Set<WmsCustomsProduct>();
    public DbSet<WmsSkuMapping> SkuMappings => Set<WmsSkuMapping>();
    public DbSet<WmsHeadwayShipment> HeadwayShipments => Set<WmsHeadwayShipment>();
    public DbSet<WmsHeadwayItem> HeadwayItems => Set<WmsHeadwayItem>();
    public DbSet<WmsAsn> Asns => Set<WmsAsn>();
    public DbSet<WmsAsnItem> AsnItems => Set<WmsAsnItem>();
    public DbSet<WmsReceivingDiff> ReceivingDiffs => Set<WmsReceivingDiff>();
    public DbSet<WmsBondedLedger> BondedLedgers => Set<WmsBondedLedger>();
    // CB-19 履约路由 / CB-21 国际面单
    public DbSet<WmsFulfillmentRule> FulfillmentRules => Set<WmsFulfillmentRule>();
    public DbSet<WmsFulfillmentAudit> FulfillmentAudits => Set<WmsFulfillmentAudit>();
    public DbSet<WmsShippingLabel> ShippingLabels => Set<WmsShippingLabel>();
    public DbSet<WmsLocation> Locations => Set<WmsLocation>();
    public DbSet<WmsInventory> Inventories => Set<WmsInventory>();
    public DbSet<WmsInboundOrder> InboundOrders => Set<WmsInboundOrder>();
    public DbSet<WmsInboundItem> InboundItems => Set<WmsInboundItem>();
    public DbSet<WmsOutboundOrder> OutboundOrders => Set<WmsOutboundOrder>();
    public DbSet<WmsOutboundItem> OutboundItems => Set<WmsOutboundItem>();
    public DbSet<WmsStocktake> Stocktakes => Set<WmsStocktake>();
    public DbSet<WmsStocktakeItem> StocktakeItems => Set<WmsStocktakeItem>();
    // P11
    public DbSet<WmsOwner> Owners => Set<WmsOwner>();
    public DbSet<WmsZone> Zones => Set<WmsZone>();
    public DbSet<WmsBatch> Batches => Set<WmsBatch>();
    public DbSet<WmsTransfer> Transfers => Set<WmsTransfer>();
    // 服装行业
    public DbSet<WmsFabricInventory> FabricInventories => Set<WmsFabricInventory>();
    public DbSet<WmsFabricArrival> FabricArrivals => Set<WmsFabricArrival>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<WmsSyncUser>().ToTable("wms_sync_user");
        b.Entity<WmsWarehouse>().ToTable("wms_warehouse");
        b.Entity<WmsLocation>().ToTable("wms_location");
        b.Entity<WmsInventory>().ToTable("wms_inventory");
        b.Entity<WmsInboundOrder>().ToTable("wms_inbound_order");
        b.Entity<WmsInboundItem>().ToTable("wms_inbound_item");
        b.Entity<WmsOutboundOrder>().ToTable("wms_outbound_order");
        b.Entity<WmsOutboundItem>().ToTable("wms_outbound_item");
        b.Entity<WmsStocktake>().ToTable("wms_stocktake");
        b.Entity<WmsStocktakeItem>().ToTable("wms_stocktake_item");

        b.Entity<WmsSyncUser>().HasKey(x => x.Id);
        b.Entity<WmsSyncUser>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<WmsSyncUser>().HasIndex(x => x.UmcUserId).IsUnique();

        b.Entity<WmsWarehouse>().HasKey(x => x.WarehouseId);
        b.Entity<WmsWarehouse>().Property(x => x.WarehouseId).ValueGeneratedOnAdd();

        // CB-02 商品跨境档案
        b.Entity<WmsCustomsProduct>().ToTable("wms_customs_product");
        b.Entity<WmsCustomsProduct>().HasKey(x => x.CustomsProductId);
        b.Entity<WmsCustomsProduct>().Property(x => x.CustomsProductId).ValueGeneratedOnAdd();
        b.Entity<WmsCustomsProduct>().HasIndex(x => x.PlmProductId).IsUnique();
        b.Entity<WmsCustomsProduct>().Property(x => x.DeclareValue).HasColumnType("decimal(18,4)");
        b.Entity<WmsCustomsProduct>().Property(x => x.GrossWeight).HasColumnType("decimal(18,4)");
        b.Entity<WmsCustomsProduct>().Property(x => x.NetWeight).HasColumnType("decimal(18,4)");

        // CB-03 平台 SKU 映射
        b.Entity<WmsSkuMapping>().ToTable("wms_sku_mapping");
        b.Entity<WmsSkuMapping>().HasKey(x => x.MappingId);
        b.Entity<WmsSkuMapping>().Property(x => x.MappingId).ValueGeneratedOnAdd();
        b.Entity<WmsSkuMapping>().HasIndex(x => new { x.Platform, x.ShopId, x.PlatformSku }).IsUnique();

        // CB-07 头程运输单
        b.Entity<WmsHeadwayShipment>().ToTable("wms_headway_shipment");
        b.Entity<WmsHeadwayShipment>().HasKey(x => x.ShipmentId);
        b.Entity<WmsHeadwayShipment>().Property(x => x.ShipmentId).ValueGeneratedOnAdd();
        b.Entity<WmsHeadwayShipment>().HasIndex(x => x.ShipmentNo).IsUnique();
        b.Entity<WmsHeadwayShipment>().Property(x => x.GrossWeight).HasColumnType("decimal(18,4)");
        b.Entity<WmsHeadwayShipment>()
            .HasMany(x => x.Items).WithOne(x => x.Shipment)
            .HasForeignKey(x => x.ShipmentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsHeadwayItem>().ToTable("wms_headway_item");
        b.Entity<WmsHeadwayItem>().HasKey(x => x.ItemId);
        b.Entity<WmsHeadwayItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsHeadwayItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");

        // CB-10 ASN 与差异收货
        b.Entity<WmsAsn>().ToTable("wms_asn");
        b.Entity<WmsAsn>().HasKey(x => x.AsnId);
        b.Entity<WmsAsn>().Property(x => x.AsnId).ValueGeneratedOnAdd();
        b.Entity<WmsAsn>().HasIndex(x => x.AsnNo).IsUnique();
        b.Entity<WmsAsn>()
            .HasMany(x => x.Items).WithOne(x => x.Asn)
            .HasForeignKey(x => x.AsnId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsAsnItem>().ToTable("wms_asn_item");
        b.Entity<WmsAsnItem>().HasKey(x => x.ItemId);
        b.Entity<WmsAsnItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsAsnItem>().Property(x => x.ExpectedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsAsnItem>().Property(x => x.ReceivedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsAsnItem>().Property(x => x.DamageQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsReceivingDiff>().ToTable("wms_receiving_diff");
        b.Entity<WmsReceivingDiff>().HasKey(x => x.DiffId);
        b.Entity<WmsReceivingDiff>().Property(x => x.DiffId).ValueGeneratedOnAdd();
        b.Entity<WmsReceivingDiff>().Property(x => x.DiffQty).HasColumnType("decimal(18,4)");

        // CB-11 库存属性分账与流水账
        b.Entity<WmsInventory>().HasIndex(x => new { x.WarehouseId, x.PlmProductId, x.StockType });
        b.Entity<WmsBondedLedger>().ToTable("wms_bonded_ledger");
        b.Entity<WmsBondedLedger>().HasKey(x => x.LedgerId);
        b.Entity<WmsBondedLedger>().Property(x => x.LedgerId).ValueGeneratedOnAdd();
        b.Entity<WmsBondedLedger>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsBondedLedger>().Property(x => x.BalanceAfter).HasColumnType("decimal(18,4)");
        b.Entity<WmsBondedLedger>().HasIndex(x => new { x.WarehouseId, x.StockType, x.PlmProductId });
        b.Entity<WmsBondedLedger>()
            .HasOne(x => x.Inventory).WithMany()
            .HasForeignKey(x => x.InventoryId).OnDelete(DeleteBehavior.Cascade);

        // CB-19 履约路由规则与选仓审计
        b.Entity<WmsFulfillmentRule>().ToTable("wms_fulfillment_rule");
        b.Entity<WmsFulfillmentRule>().HasKey(x => x.RuleId);
        b.Entity<WmsFulfillmentRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<WmsFulfillmentRule>().HasIndex(x => new { x.DestinationCountry, x.IsActive, x.Priority });
        b.Entity<WmsFulfillmentRule>().Property(x => x.MinAvailableQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsFulfillmentAudit>().ToTable("wms_fulfillment_audit");
        b.Entity<WmsFulfillmentAudit>().HasKey(x => x.AuditId);
        b.Entity<WmsFulfillmentAudit>().Property(x => x.AuditId).ValueGeneratedOnAdd();
        b.Entity<WmsFulfillmentAudit>().HasIndex(x => x.OrderNo);

        // CB-21 国际面单
        b.Entity<WmsShippingLabel>().ToTable("wms_shipping_label");
        b.Entity<WmsShippingLabel>().HasKey(x => x.LabelId);
        b.Entity<WmsShippingLabel>().Property(x => x.LabelId).ValueGeneratedOnAdd();
        b.Entity<WmsShippingLabel>().HasIndex(x => x.OutboundId).IsUnique();

        b.Entity<WmsLocation>().HasKey(x => x.LocationId);
        b.Entity<WmsLocation>().Property(x => x.LocationId).ValueGeneratedOnAdd();
        b.Entity<WmsLocation>().Property(x => x.Capacity).HasColumnType("decimal(18,4)");

        b.Entity<WmsInventory>().HasKey(x => x.InventoryId);
        b.Entity<WmsInventory>().Property(x => x.InventoryId).ValueGeneratedOnAdd();
        b.Entity<WmsInventory>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsInventory>().Property(x => x.LockedQuantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsInventory>().Property(x => x.SafetyStock).HasColumnType("decimal(18,4)");
        b.Entity<WmsInventory>().HasIndex(x => new { x.WarehouseId, x.PlmProductId });

        b.Entity<WmsInboundOrder>().HasKey(x => x.InboundId);
        b.Entity<WmsInboundOrder>().Property(x => x.InboundId).ValueGeneratedOnAdd();

        b.Entity<WmsInboundItem>().HasKey(x => x.ItemId);
        b.Entity<WmsInboundItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsInboundItem>().Property(x => x.ExpectedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsInboundItem>().Property(x => x.ReceivedQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsOutboundOrder>().HasKey(x => x.OutboundId);
        b.Entity<WmsOutboundOrder>().Property(x => x.OutboundId).ValueGeneratedOnAdd();

        b.Entity<WmsOutboundItem>().HasKey(x => x.ItemId);
        b.Entity<WmsOutboundItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsOutboundItem>().Property(x => x.RequestedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsOutboundItem>().Property(x => x.ShippedQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsStocktake>().HasIndex(x => new { x.WarehouseId, x.StockType });
        b.Entity<WmsStocktake>().HasKey(x => x.StocktakeId);
        b.Entity<WmsStocktake>().Property(x => x.StocktakeId).ValueGeneratedOnAdd();

        b.Entity<WmsStocktakeItem>().HasKey(x => x.ItemId);
        b.Entity<WmsStocktakeItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsStocktakeItem>().Property(x => x.BookQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsStocktakeItem>().Property(x => x.ActualQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsStocktakeItem>().Property(x => x.DiffQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsWarehouse>()
            .HasMany(x => x.Locations)
            .WithOne(x => x.Warehouse)
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<WmsInboundOrder>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Inbound)
            .HasForeignKey(x => x.InboundId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<WmsOutboundOrder>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Outbound)
            .HasForeignKey(x => x.OutboundId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<WmsStocktake>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Stocktake)
            .HasForeignKey(x => x.StocktakeId)
            .OnDelete(DeleteBehavior.Cascade);

        // P11：货主 / 库区 / 批次 / 跨仓调拨
        b.Entity<WmsOwner>().ToTable("wms_owner");
        b.Entity<WmsOwner>().HasKey(x => x.OwnerId);
        b.Entity<WmsOwner>().Property(x => x.OwnerId).ValueGeneratedOnAdd();
        b.Entity<WmsOwner>().HasIndex(x => x.OwnerCode).IsUnique();

        b.Entity<WmsZone>().ToTable("wms_zone");
        b.Entity<WmsZone>().HasKey(x => x.ZoneId);
        b.Entity<WmsZone>().Property(x => x.ZoneId).ValueGeneratedOnAdd();
        b.Entity<WmsZone>().HasIndex(x => new { x.WarehouseId, x.ZoneCode }).IsUnique();

        b.Entity<WmsBatch>().ToTable("wms_batch");
        b.Entity<WmsBatch>().HasKey(x => x.BatchId);
        b.Entity<WmsBatch>().Property(x => x.BatchId).ValueGeneratedOnAdd();
        b.Entity<WmsBatch>().HasIndex(x => x.BatchNo).IsUnique();

        b.Entity<WmsTransfer>().ToTable("wms_transfer");
        b.Entity<WmsTransfer>().HasKey(x => x.TransferId);
        b.Entity<WmsTransfer>().Property(x => x.TransferId).ValueGeneratedOnAdd();
        b.Entity<WmsTransfer>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsTransfer>().HasIndex(x => x.TransferCode).IsUnique();

        b.Entity<WmsWarehouse>()
            .HasMany(x => x.Zones)
            .WithOne(x => x.Warehouse)
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<WmsInventory>()
            .HasOne(x => x.Batch)
            .WithMany()
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.SetNull);

        b.Entity<WmsFabricInventory>().ToTable("wms_fabric_inventory");
        b.Entity<WmsFabricInventory>().HasKey(x => x.FabricInventoryId);
        b.Entity<WmsFabricInventory>().Property(x => x.FabricInventoryId).ValueGeneratedOnAdd();
        b.Entity<WmsFabricInventory>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsFabricInventory>().Property(x => x.LockedQuantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsFabricInventory>().HasIndex(x => new { x.WarehouseId, x.FabricCode, x.ColorCode, x.BatchCode }).IsUnique();

        b.Entity<WmsFabricArrival>().ToTable("wms_fabric_arrival");
        b.Entity<WmsFabricArrival>().HasKey(x => x.ArrivalId);
        b.Entity<WmsFabricArrival>().Property(x => x.ArrivalId).ValueGeneratedOnAdd();
        b.Entity<WmsFabricArrival>().Property(x => x.ExpectedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsFabricArrival>().Property(x => x.ReceivedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsFabricArrival>().HasIndex(x => x.ArrivalCode).IsUnique();
        b.Entity<WmsFabricArrival>().HasIndex(x => x.MesScheduleId);
        b.Entity<WmsFabricArrival>().HasIndex(x => x.MesOrderId);
    }
}

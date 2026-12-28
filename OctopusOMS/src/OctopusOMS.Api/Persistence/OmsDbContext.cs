using Microsoft.EntityFrameworkCore;

namespace OctopusOMS.Api.Persistence;

public class OmsDbContext : DbContext
{
    public OmsDbContext(DbContextOptions<OmsDbContext> options) : base(options) { }

    public DbSet<OmsChannel> Channels => Set<OmsChannel>();
    public DbSet<OmsShop> Shops => Set<OmsShop>();
    public DbSet<OmsOrder> Orders => Set<OmsOrder>();
    public DbSet<OmsOrderItem> OrderItems => Set<OmsOrderItem>();
    public DbSet<OmsSkuMapping> SkuMappings => Set<OmsSkuMapping>();
    public DbSet<OmsAfterSale> AfterSales => Set<OmsAfterSale>();
    public DbSet<OmsAfterSaleItem> AfterSaleItems => Set<OmsAfterSaleItem>();
    public DbSet<OmsAfterSaleAudit> AfterSaleAudits => Set<OmsAfterSaleAudit>();
    public DbSet<OmsOrderRule> OrderRules => Set<OmsOrderRule>();
    public DbSet<OmsInventorySyncRule> InventorySyncRules => Set<OmsInventorySyncRule>();
    public DbSet<OmsInventoryRuleAudit> InventoryRuleAudits => Set<OmsInventoryRuleAudit>();
    public DbSet<OmsInventoryStock> InventoryStocks => Set<OmsInventoryStock>();
    public DbSet<OmsInventorySyncEvent> InventorySyncEvents => Set<OmsInventorySyncEvent>();
    public DbSet<OmsRiskBlacklist> RiskBlacklists => Set<OmsRiskBlacklist>();
    public DbSet<OmsRiskRule> RiskRules => Set<OmsRiskRule>();
    public DbSet<OmsRiskReview> RiskReviews => Set<OmsRiskReview>();
    public DbSet<OmsSyncUser> SyncUsers => Set<OmsSyncUser>();
    // CB-22 物流轨迹回执
    public DbSet<OmsTrackingEvent> TrackingEvents => Set<OmsTrackingEvent>();
    public DbSet<OmsAfterSaleWebhook> AfterSaleWebhooks => Set<OmsAfterSaleWebhook>();
    public DbSet<OmsOrderLineage> OrderLineages => Set<OmsOrderLineage>();
    public DbSet<OmsOrderLock> OrderLocks => Set<OmsOrderLock>();
    public DbSet<OmsOrderLockEvent> OrderLockEvents => Set<OmsOrderLockEvent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<OmsChannel>().ToTable("oms_channel");
        b.Entity<OmsChannel>().HasKey(x => x.ChannelId);
        b.Entity<OmsChannel>().Property(x => x.ChannelId).ValueGeneratedOnAdd();
        b.Entity<OmsChannel>().HasIndex(x => x.ChannelCode).IsUnique();

        b.Entity<OmsShop>().ToTable("oms_shop");
        b.Entity<OmsShop>().HasKey(x => x.ShopId);
        b.Entity<OmsShop>().Property(x => x.ShopId).ValueGeneratedOnAdd();
        b.Entity<OmsShop>().HasIndex(x => new { x.ChannelId, x.ShopCode }).IsUnique();

        b.Entity<OmsOrder>().ToTable("oms_order");
        b.Entity<OmsOrder>().HasKey(x => x.OrderId);
        b.Entity<OmsOrder>().Property(x => x.OrderId).ValueGeneratedOnAdd();
        b.Entity<OmsOrder>().HasIndex(x => x.OrderNo).IsUnique();
        b.Entity<OmsOrder>().HasIndex(x => new { x.ShopId, x.ExternalOrderNo }).IsUnique();
        b.Entity<OmsOrder>().Property(x => x.TotalAmount).HasColumnType("decimal(18,2)");
        b.Entity<OmsOrder>().Property(x => x.PaidAmount).HasColumnType("decimal(18,2)");

        b.Entity<OmsOrderItem>().ToTable("oms_order_item");
        b.Entity<OmsOrderItem>().HasKey(x => x.ItemId);
        b.Entity<OmsOrderItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<OmsOrderItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<OmsOrderItem>().Property(x => x.UnitPrice).HasColumnType("decimal(18,2)");
        b.Entity<OmsOrderItem>().Property(x => x.Amount).HasColumnType("decimal(18,2)");

        b.Entity<OmsSkuMapping>().ToTable("oms_sku_mapping");
        b.Entity<OmsSkuMapping>().HasKey(x => x.MappingId);
        b.Entity<OmsSkuMapping>().Property(x => x.MappingId).ValueGeneratedOnAdd();
        b.Entity<OmsSkuMapping>().HasIndex(x => new { x.ChannelId, x.ChannelSkuCode }).IsUnique();

        b.Entity<OmsOrderRule>().ToTable("oms_order_rule");
        b.Entity<OmsOrderRule>().HasKey(x => x.RuleId);
        b.Entity<OmsOrderRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<OmsOrderRule>().HasIndex(x => new { x.RuleType, x.IsActive, x.Priority });

        b.Entity<OmsInventorySyncRule>().ToTable("oms_inventory_sync_rule");
        b.Entity<OmsInventorySyncRule>().HasKey(x => x.RuleId);
        b.Entity<OmsInventorySyncRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<OmsInventorySyncRule>().HasIndex(x => new { x.RuleType, x.IsActive, x.Priority });

        b.Entity<OmsInventoryRuleAudit>().ToTable("oms_inventory_rule_audit");
        b.Entity<OmsInventoryRuleAudit>().HasKey(x => x.AuditId);
        b.Entity<OmsInventoryRuleAudit>().Property(x => x.AuditId).ValueGeneratedOnAdd();
        b.Entity<OmsInventoryRuleAudit>().HasIndex(x => x.RuleId);

        b.Entity<OmsInventoryStock>().ToTable("oms_inventory_stock");
        b.Entity<OmsInventoryStock>().HasKey(x => x.StockId);
        b.Entity<OmsInventoryStock>().Property(x => x.StockId).ValueGeneratedOnAdd();
        b.Entity<OmsInventoryStock>().HasIndex(x => new { x.ChannelSkuCode, x.WarehouseCode }).IsUnique();

        b.Entity<OmsInventorySyncEvent>().ToTable("oms_inventory_sync_event");
        b.Entity<OmsInventorySyncEvent>().HasKey(x => x.EventId);
        b.Entity<OmsInventorySyncEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<OmsInventorySyncEvent>().HasIndex(x => new { x.Status, x.NextRetryAt, x.LeaseUntil });

        b.Entity<OmsRiskBlacklist>().ToTable("oms_risk_blacklist");
        b.Entity<OmsRiskBlacklist>().HasKey(x => x.BlacklistId);
        b.Entity<OmsRiskBlacklist>().Property(x => x.BlacklistId).ValueGeneratedOnAdd();
        b.Entity<OmsRiskBlacklist>().HasIndex(x => new { x.MatchType, x.MatchValue });

        b.Entity<OmsRiskRule>().ToTable("oms_risk_rule");
        b.Entity<OmsRiskRule>().HasKey(x => x.RuleId);
        b.Entity<OmsRiskRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<OmsRiskRule>().HasIndex(x => new { x.RuleType, x.IsActive, x.Priority });

        b.Entity<OmsRiskReview>().ToTable("oms_risk_review");
        b.Entity<OmsRiskReview>().HasKey(x => x.ReviewId);
        b.Entity<OmsRiskReview>().Property(x => x.ReviewId).ValueGeneratedOnAdd();
        b.Entity<OmsRiskReview>().HasIndex(x => new { x.Status, x.CreatedAt });

        b.Entity<OmsAfterSale>().ToTable("oms_after_sale");
        b.Entity<OmsAfterSale>().HasKey(x => x.AfterSaleId);
        b.Entity<OmsAfterSale>().Property(x => x.AfterSaleId).ValueGeneratedOnAdd();
        b.Entity<OmsAfterSale>().HasIndex(x => x.AfterSaleNo).IsUnique();
        b.Entity<OmsAfterSale>().Property(x => x.Amount).HasColumnType("decimal(18,2)");

        b.Entity<OmsAfterSaleItem>().ToTable("oms_after_sale_item");
        b.Entity<OmsAfterSaleItem>().HasKey(x => x.ItemId);
        b.Entity<OmsAfterSaleItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<OmsAfterSaleItem>().HasIndex(x => x.AfterSaleId);
        b.Entity<OmsAfterSaleItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<OmsAfterSaleItem>().Property(x => x.Amount).HasColumnType("decimal(18,2)");

        b.Entity<OmsAfterSaleAudit>().ToTable("oms_after_sale_audit");
        b.Entity<OmsAfterSaleAudit>().HasKey(x => x.AuditId);
        b.Entity<OmsAfterSaleAudit>().Property(x => x.AuditId).ValueGeneratedOnAdd();
        b.Entity<OmsAfterSaleAudit>().HasIndex(x => x.AfterSaleId);

        b.Entity<OmsSyncUser>().ToTable("oms_sync_user");
        b.Entity<OmsSyncUser>().HasKey(x => x.Id);
        b.Entity<OmsSyncUser>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<OmsSyncUser>().HasIndex(x => x.UmcUserId).IsUnique();

        b.Entity<OmsTrackingEvent>().ToTable("oms_tracking_event");
        b.Entity<OmsTrackingEvent>().HasKey(x => x.EventId);
        b.Entity<OmsTrackingEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<OmsTrackingEvent>().HasIndex(x => new { x.WmsLabelId, x.Status, x.EventAt }).IsUnique();
        b.Entity<OmsAfterSaleWebhook>().ToTable("oms_after_sale_webhook");
        b.Entity<OmsAfterSaleWebhook>().HasKey(x => x.EventId);
        b.Entity<OmsAfterSaleWebhook>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<OmsAfterSaleWebhook>().HasIndex(x => x.AfterSaleNo);

        b.Entity<OmsOrderLineage>().ToTable("oms_order_lineage");
        b.Entity<OmsOrderLineage>().HasKey(x => x.LineageId);
        b.Entity<OmsOrderLineage>().Property(x => x.LineageId).ValueGeneratedOnAdd();
        b.Entity<OmsOrderLineage>().HasIndex(x => x.OperationId).IsUnique();
        b.Entity<OmsOrderLineage>().HasIndex(x => x.GroupNo);

        b.Entity<OmsOrderLock>().ToTable("oms_order_lock");
        b.Entity<OmsOrderLock>().HasKey(x => x.LockId);
        b.Entity<OmsOrderLock>().Property(x => x.LockId).ValueGeneratedOnAdd();
        b.Entity<OmsOrderLock>().HasIndex(x => new { x.OrderId, x.Status });
        b.Entity<OmsOrderLock>().HasIndex(x => new { x.Status, x.ExpiresAt });
        b.Entity<OmsOrderLock>().HasIndex(x => x.SourceOperationId);

        b.Entity<OmsOrderLockEvent>().ToTable("oms_order_lock_event");
        b.Entity<OmsOrderLockEvent>().HasKey(x => x.EventId);
        b.Entity<OmsOrderLockEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<OmsOrderLockEvent>().HasIndex(x => x.LockId);
        b.Entity<OmsOrderLockEvent>().HasIndex(x => x.OrderId);

        b.Entity<OmsShop>()
            .HasOne(x => x.Channel)
            .WithMany()
            .HasForeignKey(x => x.ChannelId)
            .OnDelete(DeleteBehavior.Restrict);

        b.Entity<OmsOrder>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Order)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<OmsAfterSale>()
            .HasMany(x => x.Items)
            .WithOne(x => x.AfterSale)
            .HasForeignKey(x => x.AfterSaleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

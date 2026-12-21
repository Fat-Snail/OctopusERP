using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Services;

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
    // CB-27 清关状态与异常
    public DbSet<WmsCustomsClearance> Clearances => Set<WmsCustomsClearance>();
    public DbSet<WmsClearanceException> ClearanceExceptions => Set<WmsClearanceException>();
    // CB-26 申报要素与禁限运规则
    public DbSet<WmsComplianceRule> ComplianceRules => Set<WmsComplianceRule>();
    // CB-25 关税与增值税
    public DbSet<WmsTaxRate> TaxRates => Set<WmsTaxRate>();
    // CB-09 报关报检单据
    public DbSet<WmsCustomsDocument> CustomsDocuments => Set<WmsCustomsDocument>();
    // CB-12 序列号与贴标换标
    public DbSet<WmsSerialNumber> SerialNumbers => Set<WmsSerialNumber>();
    public DbSet<WmsLabelingOrder> LabelingOrders => Set<WmsLabelingOrder>();
    // CB-08 装箱单与提单
    public DbSet<WmsPackingList> PackingLists => Set<WmsPackingList>();
    public DbSet<WmsPackingItem> PackingItems => Set<WmsPackingItem>();
    public DbSet<WmsBillOfLading> BillOfLadings => Set<WmsBillOfLading>();
    // CB-04 多币种与汇率
    public DbSet<WmsExchangeRate> ExchangeRates => Set<WmsExchangeRate>();
    public DbSet<WmsCurrencyAmount> CurrencyAmounts => Set<WmsCurrencyAmount>();
    // CB-22 轨迹追踪与异常告警
    public DbSet<WmsTrackingEvent> TrackingEvents => Set<WmsTrackingEvent>();
    public DbSet<WmsTrackingAlert> TrackingAlerts => Set<WmsTrackingAlert>();
    public DbSet<WmsLocation> Locations => Set<WmsLocation>();
    public DbSet<WmsInventory> Inventories => Set<WmsInventory>();
    public DbSet<WmsInboundOrder> InboundOrders => Set<WmsInboundOrder>();
    public DbSet<WmsInboundItem> InboundItems => Set<WmsInboundItem>();
    public DbSet<WmsOutboundOrder> OutboundOrders => Set<WmsOutboundOrder>();
    public DbSet<WmsOutboundItem> OutboundItems => Set<WmsOutboundItem>();
    // 阶段 2：出库单跨境字段外挂（一对一，SaveChanges 自动镜像）
    public DbSet<WmsOutboundCustomsInfo> OutboundCustomsInfos => Set<WmsOutboundCustomsInfo>();
    public DbSet<WmsStocktake> Stocktakes => Set<WmsStocktake>();
    public DbSet<WmsStocktakeItem> StocktakeItems => Set<WmsStocktakeItem>();
    // P11
    public DbSet<WmsOwner> Owners => Set<WmsOwner>();
    public DbSet<WmsZone> Zones => Set<WmsZone>();
    public DbSet<WmsBatch> Batches => Set<WmsBatch>();
    public DbSet<WmsTransfer> Transfers => Set<WmsTransfer>();
    // CB-38 单据文档中心
    public DbSet<WmsDocument> Documents => Set<WmsDocument>();
    // CB-39 审计与域事件
    public DbSet<WmsAuditEvent> AuditEvents => Set<WmsAuditEvent>();
    public DbSet<WmsDomainEvent> DomainEvents => Set<WmsDomainEvent>();
    public DbSet<WmsOutboxMessage> OutboxMessages => Set<WmsOutboxMessage>();
    public DbSet<WmsStockReservation> StockReservations => Set<WmsStockReservation>();
    // CB-33 仓储计费引擎
    public DbSet<WmsBillingRule> BillingRules => Set<WmsBillingRule>();
    public DbSet<WmsBillingBill> BillingBills => Set<WmsBillingBill>();
    public DbSet<WmsBillingBillItem> BillingBillItems => Set<WmsBillingBillItem>();
    public DbSet<WmsChargeEvent> ChargeEvents => Set<WmsChargeEvent>();
    // CB-40 数据权限范围
    public DbSet<WmsUserScope> UserScopes => Set<WmsUserScope>();
    // CB-30 退货质检分级
    public DbSet<WmsQcOrder> QcOrders => Set<WmsQcOrder>();
    public DbSet<WmsQcOrderItem> QcOrderItems => Set<WmsQcOrderItem>();
    // CB-24 出库拦截
    public DbSet<WmsOutboundIntercept> OutboundIntercepts => Set<WmsOutboundIntercept>();
    // CB-15 补货建议
    public DbSet<WmsReplenishmentSuggestion> ReplenishmentSuggestions => Set<WmsReplenishmentSuggestion>();
    // CB-29 跨境退货授权 RMA
    public DbSet<WmsRma> Rmas => Set<WmsRma>();
    // CB-32 OMS 售后联动回执
    public DbSet<WmsAfterSaleSync> AfterSaleSyncs => Set<WmsAfterSaleSync>();
    // 服装行业
    public DbSet<WmsFabricInventory> FabricInventories => Set<WmsFabricInventory>();
    public DbSet<WmsFabricArrival> FabricArrivals => Set<WmsFabricArrival>();
    // YE-35 生产仓域（蔡明）：上架 / 齐套拣选 / 线边补料 / 退料余料 / 循环盘点
    public DbSet<WmsPutawayTask> PutawayTasks => Set<WmsPutawayTask>();
    public DbSet<WmsPickWave> PickWaves => Set<WmsPickWave>();
    public DbSet<WmsPickWaveItem> PickWaveItems => Set<WmsPickWaveItem>();
    public DbSet<WmsLineSideRule> LineSideRules => Set<WmsLineSideRule>();
    public DbSet<WmsJitReplenishment> JitReplenishments => Set<WmsJitReplenishment>();
    public DbSet<WmsMaterialReturn> MaterialReturns => Set<WmsMaterialReturn>();
    public DbSet<WmsMaterialReturnItem> MaterialReturnItems => Set<WmsMaterialReturnItem>();
    public DbSet<WmsRemnant> Remnants => Set<WmsRemnant>();
    public DbSet<WmsCycleCount> CycleCounts => Set<WmsCycleCount>();
    public DbSet<WmsCycleCountItem> CycleCountItems => Set<WmsCycleCountItem>();
    public DbSet<WmsStockAdjust> StockAdjusts => Set<WmsStockAdjust>();
    public DbSet<WmsStockAdjustItem> StockAdjustItems => Set<WmsStockAdjustItem>();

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

        // 阶段 3.4：库存分账索引改用双维度（StockType 已降级为计算属性，不可入索引）
        b.Entity<WmsInventory>().HasIndex(x => new { x.WarehouseId, x.PlmProductId, x.StockStatus, x.CustomsStatus });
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

        // CB-38 单据文档中心
        b.Entity<WmsDocument>().ToTable("wms_document");
        b.Entity<WmsDocument>().HasKey(x => x.DocumentId);
        b.Entity<WmsDocument>().Property(x => x.DocumentId).ValueGeneratedOnAdd();
        b.Entity<WmsDocument>().HasIndex(x => x.DocNo).IsUnique();
        b.Entity<WmsDocument>().HasIndex(x => new { x.DocType, x.RefNo });

        // CB-39 审计与域事件
        b.Entity<WmsAuditEvent>().ToTable("wms_audit_event");
        b.Entity<WmsAuditEvent>().HasKey(x => x.EventId);
        b.Entity<WmsAuditEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<WmsAuditEvent>().HasIndex(x => new { x.OccurredAt, x.UserId });
        b.Entity<WmsDomainEvent>().ToTable("wms_domain_event");
        b.Entity<WmsDomainEvent>().HasKey(x => x.EventId);
        b.Entity<WmsDomainEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<WmsDomainEvent>().HasIndex(x => new { x.EventType, x.Status });
        b.Entity<WmsOutboxMessage>().ToTable("wms_outbox_message");
        b.Entity<WmsOutboxMessage>().HasKey(x => x.Id);
        b.Entity<WmsOutboxMessage>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<WmsOutboxMessage>().HasIndex(x => new { x.Status, x.NextAttemptAtUtc });
        b.Entity<WmsStockReservation>().ToTable("wms_stock_reservation");
        b.Entity<WmsStockReservation>().HasKey(x => x.CrmContractId);
        b.Entity<WmsStockReservation>().Property(x => x.CrmContractId).ValueGeneratedNever();

        // CB-33 仓储计费引擎
        b.Entity<WmsBillingRule>().ToTable("wms_billing_rule");
        b.Entity<WmsBillingRule>().HasKey(x => x.RuleId);
        b.Entity<WmsBillingRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<WmsBillingRule>().HasIndex(x => new { x.FeeType, x.OwnerId, x.IsActive });
        b.Entity<WmsBillingBill>().ToTable("wms_billing_bill");
        b.Entity<WmsBillingBill>().HasKey(x => x.BillId);
        b.Entity<WmsBillingBill>().Property(x => x.BillId).ValueGeneratedOnAdd();
        b.Entity<WmsBillingBill>().HasIndex(x => x.BillNo).IsUnique();
        b.Entity<WmsBillingBillItem>().ToTable("wms_billing_bill_item");
        b.Entity<WmsBillingBillItem>().HasKey(x => x.ItemId);
        b.Entity<WmsBillingBillItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsBillingBillItem>()
            .HasOne(x => x.Bill).WithMany(x => x.Items)
            .HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsChargeEvent>().ToTable("wms_charge_event");
        b.Entity<WmsChargeEvent>().HasKey(x => x.EventId);
        b.Entity<WmsChargeEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<WmsChargeEvent>().HasIndex(x => new { x.FeeType, x.RefNo });

        // CB-40 数据权限范围
        b.Entity<WmsUserScope>().ToTable("wms_user_scope");
        b.Entity<WmsUserScope>().HasKey(x => x.ScopeId);
        b.Entity<WmsUserScope>().Property(x => x.ScopeId).ValueGeneratedOnAdd();
        b.Entity<WmsUserScope>().HasIndex(x => x.UmcUserId);

        // CB-30 退货质检分级
        b.Entity<WmsQcOrder>().ToTable("wms_qc_order");
        b.Entity<WmsQcOrder>().HasKey(x => x.QcOrderId);
        b.Entity<WmsQcOrder>().Property(x => x.QcOrderId).ValueGeneratedOnAdd();
        b.Entity<WmsQcOrder>().HasIndex(x => x.QcNo).IsUnique();
        b.Entity<WmsQcOrderItem>().ToTable("wms_qc_order_item");
        b.Entity<WmsQcOrderItem>().HasKey(x => x.ItemId);
        b.Entity<WmsQcOrderItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsQcOrderItem>()
            .HasOne(x => x.Order).WithMany(x => x.Items)
            .HasForeignKey(x => x.QcOrderId).OnDelete(DeleteBehavior.Cascade);

        // CB-24 出库拦截流水
        b.Entity<WmsOutboundIntercept>().ToTable("wms_outbound_intercept");
        b.Entity<WmsOutboundIntercept>().HasKey(x => x.InterceptId);
        b.Entity<WmsOutboundIntercept>().Property(x => x.InterceptId).ValueGeneratedOnAdd();
        b.Entity<WmsOutboundIntercept>().HasIndex(x => x.OutboundId);

        // CB-15 补货建议
        b.Entity<WmsReplenishmentSuggestion>().ToTable("wms_replenishment_suggestion");
        b.Entity<WmsReplenishmentSuggestion>().HasKey(x => x.SuggestionId);
        b.Entity<WmsReplenishmentSuggestion>().Property(x => x.SuggestionId).ValueGeneratedOnAdd();
        b.Entity<WmsReplenishmentSuggestion>().HasIndex(x => x.SuggestionNo).IsUnique();
        b.Entity<WmsRma>().ToTable("wms_rma");
        b.Entity<WmsRma>().HasKey(x => x.RmaId);
        b.Entity<WmsRma>().Property(x => x.RmaId).ValueGeneratedOnAdd();
        b.Entity<WmsRma>().HasIndex(x => x.RmaNo).IsUnique();
        b.Entity<WmsRma>().HasIndex(x => x.AfterSaleNo);
        b.Entity<WmsAfterSaleSync>().ToTable("wms_after_sale_sync");
        b.Entity<WmsAfterSaleSync>().HasKey(x => x.SyncId);
        b.Entity<WmsAfterSaleSync>().Property(x => x.SyncId).ValueGeneratedOnAdd();
        b.Entity<WmsAfterSaleSync>().HasIndex(x => x.AfterSaleNo).IsUnique();

        // CB-21 国际面单
        b.Entity<WmsShippingLabel>().ToTable("wms_shipping_label");
        b.Entity<WmsShippingLabel>().HasKey(x => x.LabelId);
        b.Entity<WmsShippingLabel>().Property(x => x.LabelId).ValueGeneratedOnAdd();
        b.Entity<WmsShippingLabel>().HasIndex(x => x.OutboundId).IsUnique();

        // CB-27 清关单 / 异常单
        b.Entity<WmsCustomsClearance>().ToTable("wms_customs_clearance");
        b.Entity<WmsCustomsClearance>().HasKey(x => x.ClearanceId);
        b.Entity<WmsCustomsClearance>().Property(x => x.ClearanceId).ValueGeneratedOnAdd();
        b.Entity<WmsCustomsClearance>().HasIndex(x => x.ClearanceNo).IsUnique();
        b.Entity<WmsClearanceException>().ToTable("wms_clearance_exception");
        b.Entity<WmsClearanceException>().HasKey(x => x.ExceptionId);
        b.Entity<WmsClearanceException>().Property(x => x.ExceptionId).ValueGeneratedOnAdd();
        b.Entity<WmsClearanceException>().HasIndex(x => new { x.ClearanceId, x.Status });

        // CB-26 禁限运规则
        b.Entity<WmsComplianceRule>().ToTable("wms_compliance_rule");
        b.Entity<WmsComplianceRule>().HasKey(x => x.RuleId);
        b.Entity<WmsComplianceRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<WmsComplianceRule>().HasIndex(x => x.RuleCode).IsUnique();

        // CB-25 税率表
        b.Entity<WmsTaxRate>().ToTable("wms_tax_rate");
        b.Entity<WmsTaxRate>().HasKey(x => x.TaxRateId);
        b.Entity<WmsTaxRate>().Property(x => x.TaxRateId).ValueGeneratedOnAdd();
        b.Entity<WmsTaxRate>().Property(x => x.Rate).HasColumnType("decimal(18,6)");
        b.Entity<WmsTaxRate>().HasIndex(x => new { x.CountryCode, x.HsCode, x.TaxType, x.EffectiveFrom }).IsUnique();

        // CB-09 报关单据
        b.Entity<WmsCustomsDocument>().ToTable("wms_customs_document");
        b.Entity<WmsCustomsDocument>().HasKey(x => x.DocId);
        b.Entity<WmsCustomsDocument>().Property(x => x.DocId).ValueGeneratedOnAdd();
        b.Entity<WmsCustomsDocument>().HasIndex(x => x.DocNo).IsUnique();
        b.Entity<WmsCustomsDocument>().HasIndex(x => new { x.DocType, x.Status });

        // CB-12 序列号 / 贴标换标
        b.Entity<WmsSerialNumber>().ToTable("wms_serial_number");
        b.Entity<WmsSerialNumber>().HasKey(x => x.SerialId);
        b.Entity<WmsSerialNumber>().Property(x => x.SerialId).ValueGeneratedOnAdd();
        b.Entity<WmsSerialNumber>().HasIndex(x => x.SerialNo).IsUnique();
        b.Entity<WmsLabelingOrder>().ToTable("wms_labeling_order");
        b.Entity<WmsLabelingOrder>().HasKey(x => x.LabelOrderId);
        b.Entity<WmsLabelingOrder>().Property(x => x.LabelOrderId).ValueGeneratedOnAdd();
        b.Entity<WmsLabelingOrder>().HasIndex(x => x.LabelOrderNo).IsUnique();

        // CB-08 装箱单 / 提单
        b.Entity<WmsPackingList>().ToTable("wms_packing_list");
        b.Entity<WmsPackingList>().HasKey(x => x.PackingListId);
        b.Entity<WmsPackingList>().Property(x => x.PackingListId).ValueGeneratedOnAdd();
        b.Entity<WmsPackingList>().HasIndex(x => x.PackingListNo).IsUnique();
        b.Entity<WmsPackingList>().HasMany(x => x.Items).WithOne().HasForeignKey(x => x.PackingListId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsPackingItem>().ToTable("wms_packing_item");
        b.Entity<WmsPackingItem>().HasKey(x => x.ItemId);
        b.Entity<WmsPackingItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsBillOfLading>().ToTable("wms_bill_of_lading");
        b.Entity<WmsBillOfLading>().HasKey(x => x.BillId);
        b.Entity<WmsBillOfLading>().Property(x => x.BillId).ValueGeneratedOnAdd();
        b.Entity<WmsBillOfLading>().HasIndex(x => x.BlNo).IsUnique();

        // CB-04 汇率 / 双金额
        b.Entity<WmsExchangeRate>().ToTable("wms_exchange_rate");
        b.Entity<WmsExchangeRate>().HasKey(x => x.RateId);
        b.Entity<WmsExchangeRate>().Property(x => x.RateId).ValueGeneratedOnAdd();
        b.Entity<WmsExchangeRate>().Property(x => x.Rate).HasColumnType("decimal(18,6)");
        b.Entity<WmsExchangeRate>().HasIndex(x => new { x.BaseCurrency, x.CurrencyCode, x.RateDate }).IsUnique();
        b.Entity<WmsCurrencyAmount>().ToTable("wms_currency_amount");
        b.Entity<WmsCurrencyAmount>().HasKey(x => x.AmountId);
        b.Entity<WmsCurrencyAmount>().Property(x => x.AmountId).ValueGeneratedOnAdd();
        b.Entity<WmsCurrencyAmount>().HasIndex(x => new { x.RefType, x.RefNo });
        b.Entity<WmsCurrencyAmount>().Property(x => x.OriginalAmount).HasColumnType("decimal(18,4)");
        b.Entity<WmsCurrencyAmount>().Property(x => x.BaseAmount).HasColumnType("decimal(18,4)");

        // CB-22 轨迹事件 / 异常告警
        b.Entity<WmsTrackingEvent>().ToTable("wms_tracking_event");
        b.Entity<WmsTrackingEvent>().HasKey(x => x.EventId);
        b.Entity<WmsTrackingEvent>().Property(x => x.EventId).ValueGeneratedOnAdd();
        b.Entity<WmsTrackingEvent>().HasIndex(x => new { x.LabelId, x.EventAt });
        b.Entity<WmsTrackingAlert>().ToTable("wms_tracking_alert");
        b.Entity<WmsTrackingAlert>().HasKey(x => x.AlertId);
        b.Entity<WmsTrackingAlert>().Property(x => x.AlertId).ValueGeneratedOnAdd();
        b.Entity<WmsTrackingAlert>().HasIndex(x => new { x.Status, x.AlertType });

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

        // 阶段 2：跨境字段外挂表，OutboundId 既主键又外键（一对一）
        b.Entity<WmsOutboundCustomsInfo>().ToTable("wms_outbound_customs_info");
        b.Entity<WmsOutboundCustomsInfo>().HasKey(x => x.OutboundId);
        b.Entity<WmsOutboundCustomsInfo>().Property(x => x.OutboundId).ValueGeneratedNever();
        b.Entity<WmsOutboundCustomsInfo>().Property(x => x.PackageWeight).HasColumnType("decimal(18,4)");
        b.Entity<WmsOutboundCustomsInfo>().Property(x => x.PackageVolume).HasColumnType("decimal(18,4)");
        b.Entity<WmsOutboundCustomsInfo>().Property(x => x.EstimatedTaxAmount).HasColumnType("decimal(18,4)");
        b.Entity<WmsOutboundCustomsInfo>()
            .HasOne(x => x.Outbound)
            .WithOne()
            .HasForeignKey<WmsOutboundCustomsInfo>(x => x.OutboundId)
            .OnDelete(DeleteBehavior.Cascade);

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

        // ── YE-35 生产仓域 ─────────────────────────────────────────────
        b.Entity<WmsPutawayTask>().ToTable("wms_putaway_task");
        b.Entity<WmsPutawayTask>().HasKey(x => x.PutawayId);
        b.Entity<WmsPutawayTask>().Property(x => x.PutawayId).ValueGeneratedOnAdd();
        b.Entity<WmsPutawayTask>().HasIndex(x => x.TaskNo).IsUnique();
        b.Entity<WmsPutawayTask>().HasIndex(x => new { x.WarehouseId, x.Status });
        b.Entity<WmsPutawayTask>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");

        b.Entity<WmsPickWave>().ToTable("wms_pick_wave");
        b.Entity<WmsPickWave>().HasKey(x => x.WaveId);
        b.Entity<WmsPickWave>().Property(x => x.WaveId).ValueGeneratedOnAdd();
        b.Entity<WmsPickWave>().HasIndex(x => x.WaveNo).IsUnique();
        b.Entity<WmsPickWave>().HasIndex(x => new { x.WorkOrderCode, x.Status });
        b.Entity<WmsPickWave>().Property(x => x.PlannedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsPickWave>()
            .HasMany(x => x.Items).WithOne(x => x.Wave)
            .HasForeignKey(x => x.WaveId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsPickWaveItem>().ToTable("wms_pick_wave_item");
        b.Entity<WmsPickWaveItem>().HasKey(x => x.ItemId);
        b.Entity<WmsPickWaveItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsPickWaveItem>().Property(x => x.RequiredQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsPickWaveItem>().Property(x => x.PickedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsPickWaveItem>().Property(x => x.RemnantQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsPickWaveItem>().Property(x => x.LockedQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsLineSideRule>().ToTable("wms_line_side_rule");
        b.Entity<WmsLineSideRule>().HasKey(x => x.RuleId);
        b.Entity<WmsLineSideRule>().Property(x => x.RuleId).ValueGeneratedOnAdd();
        b.Entity<WmsLineSideRule>().HasIndex(x => new { x.LocationId, x.MaterialCode }).IsUnique();
        b.Entity<WmsLineSideRule>().Property(x => x.MinQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsLineSideRule>().Property(x => x.MaxQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsJitReplenishment>().ToTable("wms_jit_replenishment");
        b.Entity<WmsJitReplenishment>().HasKey(x => x.JitId);
        b.Entity<WmsJitReplenishment>().Property(x => x.JitId).ValueGeneratedOnAdd();
        b.Entity<WmsJitReplenishment>().HasIndex(x => x.JitNo).IsUnique();
        b.Entity<WmsJitReplenishment>().HasIndex(x => new { x.TargetWarehouseId, x.Status });
        b.Entity<WmsJitReplenishment>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");

        b.Entity<WmsMaterialReturn>().ToTable("wms_material_return");
        b.Entity<WmsMaterialReturn>().HasKey(x => x.ReturnId);
        b.Entity<WmsMaterialReturn>().Property(x => x.ReturnId).ValueGeneratedOnAdd();
        b.Entity<WmsMaterialReturn>().HasIndex(x => x.ReturnNo).IsUnique();
        b.Entity<WmsMaterialReturn>().HasIndex(x => new { x.WorkOrderCode, x.Status });
        b.Entity<WmsMaterialReturn>().Property(x => x.CompletedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsMaterialReturn>()
            .HasMany(x => x.Items).WithOne(x => x.Return)
            .HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsMaterialReturnItem>().ToTable("wms_material_return_item");
        b.Entity<WmsMaterialReturnItem>().HasKey(x => x.ItemId);
        b.Entity<WmsMaterialReturnItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsMaterialReturnItem>().Property(x => x.IssuedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsMaterialReturnItem>().Property(x => x.ConsumedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsMaterialReturnItem>().Property(x => x.ExpectedRemnantQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsMaterialReturnItem>().Property(x => x.ReturnedQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsMaterialReturnItem>().Property(x => x.DiffQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsMaterialReturnItem>().Property(x => x.RemnantQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsRemnant>().ToTable("wms_remnant");
        b.Entity<WmsRemnant>().HasKey(x => x.RemnantId);
        b.Entity<WmsRemnant>().Property(x => x.RemnantId).ValueGeneratedOnAdd();
        b.Entity<WmsRemnant>().HasIndex(x => x.RemnantCode).IsUnique();
        b.Entity<WmsRemnant>().HasIndex(x => new { x.MaterialCode, x.Status });
        b.Entity<WmsRemnant>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<WmsRemnant>().Property(x => x.ReservedQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsCycleCount>().ToTable("wms_cycle_count");
        b.Entity<WmsCycleCount>().HasKey(x => x.CountId);
        b.Entity<WmsCycleCount>().Property(x => x.CountId).ValueGeneratedOnAdd();
        b.Entity<WmsCycleCount>().HasIndex(x => x.CountNo).IsUnique();
        b.Entity<WmsCycleCount>().HasIndex(x => new { x.WarehouseId, x.Status, x.DueDate });
        b.Entity<WmsCycleCount>()
            .HasMany(x => x.Items).WithOne(x => x.Count)
            .HasForeignKey(x => x.CountId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsCycleCountItem>().ToTable("wms_cycle_count_item");
        b.Entity<WmsCycleCountItem>().HasKey(x => x.ItemId);
        b.Entity<WmsCycleCountItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<WmsCycleCountItem>().Property(x => x.BookQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsCycleCountItem>().Property(x => x.ActualQty).HasColumnType("decimal(18,4)");
        b.Entity<WmsCycleCountItem>().Property(x => x.DiffQty).HasColumnType("decimal(18,4)");

        b.Entity<WmsStockAdjust>().ToTable("wms_stock_adjust");
        b.Entity<WmsStockAdjust>().HasKey(x => x.AdjustId);
        b.Entity<WmsStockAdjust>().Property(x => x.AdjustId).ValueGeneratedOnAdd();
        b.Entity<WmsStockAdjust>().HasIndex(x => x.AdjustNo).IsUnique();
        b.Entity<WmsStockAdjust>().HasIndex(x => new { x.WarehouseId, x.Status });
        b.Entity<WmsStockAdjust>()
            .HasMany(x => x.Items).WithOne(x => x.Adjust)
            .HasForeignKey(x => x.AdjustId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WmsStockAdjustItem>().ToTable("wms_stock_adjust_item");
        b.Entity<WmsStockAdjustItem>().HasKey(x => x.AdjustItemId);
        b.Entity<WmsStockAdjustItem>().Property(x => x.AdjustItemId).ValueGeneratedOnAdd();
        b.Entity<WmsStockAdjustItem>().Property(x => x.DiffQty).HasColumnType("decimal(18,4)");

        // 库位编码查询索引：PDA 扫库位码按 (WarehouseId, LocationCode) 定位（唯一性由作业校验保证）
        b.Entity<WmsLocation>().HasIndex(x => new { x.WarehouseId, x.LocationCode });
    }

    // ── 阶段 2：跨境字段外挂双写 ─────────────────────────────────────────────
    // 出库单的跨境字段在 SaveChanges 时自动镜像到 wms_outbound_customs_info，
    // 一处生效覆盖所有写入路径（服务/种子/合拆单/未来新服务），避免逐个写入点遗漏。
    // 核心字段保留不动，读取与前端契约零破坏；外挂表是过渡期的权威副本。
    private bool _mirroringCustoms;

    public override int SaveChanges()
    {
        MirrorOutboundCustoms();
        DeriveStockDimensions();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        MirrorOutboundCustoms();
        DeriveStockDimensions();
        return base.SaveChangesAsync(cancellationToken);
    }

    // ── 阶段 3.4：双维度是唯一权威存储，StockType 降级为兼容计算列 ──────────────
    // StockType 已从 EF 映射移除（[NotMapped]），双维度列成为唯一写入/分账权威。
    // 派生链不再从 StockType 重派生（属性已不映射，IsModified 也无法再检测）。
    // 唯一职责：新增的质量类库存（inspect/defect/return）若 customs 仍为 none，
    // 按仓库 CustomsRegime 修正为 bonded（D3）——保持与 3.1 存量回填、FindAsync 新建同源，
    // 避免保税仓新建质量类库存落 none、与回填 bonded 在复合键下分裂成两条账。
    // 显式双维度（StockDimensionsPinned）与已回填存量不受影响。
    private bool _derivingDimensions;

    private void DeriveStockDimensions()
    {
        if (_derivingDimensions) return;
        var entries = ChangeTracker.Entries<WmsInventory>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity)
            .Where(inv => !inv.StockDimensionsPinned
                && inv.StockStatus is StockStatuses.Inspect or StockStatuses.Defect or StockStatuses.Return
                && inv.CustomsStatus == CustomsStatuses.None
                && inv.WarehouseId > 0)
            .ToList();
        if (entries.Count == 0) return;

        _derivingDimensions = true;
        try
        {
            var regimeCache = new Dictionary<long, string>();
            foreach (var inv in entries)
            {
                if (!regimeCache.TryGetValue(inv.WarehouseId, out var regime))
                {
                    regime = Warehouses.AsNoTracking()
                        .Where(w => w.WarehouseId == inv.WarehouseId)
                        .Select(w => w.CustomsRegime ?? "").FirstOrDefault() ?? "";
                    regimeCache[inv.WarehouseId] = regime;
                }
                if (CustomsStatuses.IsBondedRegime(regime))
                    inv.CustomsStatus = CustomsStatuses.Bonded;
            }
        }
        finally
        {
            _derivingDimensions = false;
        }
    }

    private void MirrorOutboundCustoms()
    {
        if (_mirroringCustoms) return;
        var changed = ChangeTracker.Entries<WmsOutboundOrder>()
            .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified)
            .Select(e => e.Entity)
            .ToList();
        if (changed.Count == 0) return;

        _mirroringCustoms = true;
        try
        {
            foreach (var order in changed)
            {
                // Added 单的 OutboundId 尚未生成，用导航属性让 EF 传播键；
                // 已存在的外挂记录按 OutboundId 查（Local 优先，避免多余往返）。
                var info = OutboundCustomsInfos.Local.FirstOrDefault(x => x.Outbound == order)
                    ?? (order.OutboundId > 0
                        ? OutboundCustomsInfos.Local.FirstOrDefault(x => x.OutboundId == order.OutboundId)
                          ?? OutboundCustomsInfos.Find(order.OutboundId)
                        : null);
                if (info is null)
                {
                    info = new WmsOutboundCustomsInfo { Outbound = order };
                    OutboundCustomsInfos.Add(info);
                }
                info.DeclareInfoJson = order.DeclareInfoJson;
                info.PackageWeight = order.PackageWeight;
                info.PackageVolume = order.PackageVolume;
                info.ParcelCount = order.ParcelCount;
                info.DestinationCountry = order.DestinationCountry;
                info.Incoterm = order.Incoterm;
                info.CurrencyCode = order.CurrencyCode;
                info.EstimatedTaxAmount = order.EstimatedTaxAmount;
                info.TaxQuoteJson = order.TaxQuoteJson;
                info.UpdatedAt = DateTime.UtcNow;
            }
        }
        finally
        {
            _mirroringCustoms = false;
        }
    }
}

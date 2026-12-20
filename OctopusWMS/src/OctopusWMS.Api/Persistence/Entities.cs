using System.ComponentModel.DataAnnotations.Schema;
using OctopusCommon.Services;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Persistence;

public class WmsSyncUser
{
    public long Id { get; set; }
    public long UmcUserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? NickName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Avatar { get; set; }
    public int Status { get; set; } = 1;
    public DateTime LastSyncAt { get; set; }
}

// P11：货主（多租户多货主，如电商代发场景）
public class WmsOwner
{
    public long OwnerId { get; set; }
    public string OwnerCode { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string? Contact { get; set; }
    public string? Phone { get; set; }
    public string Status { get; set; } = "active";
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// CB-02 商品跨境档案：按 PlmProductId 关联 PLM 主数据，独立库存储报关申报要素。
/// 跨库无法做外键事务，故以 PlmProductId 逻辑关联，唯一约束保证一品一档。
/// </summary>
public class WmsCustomsProduct
{
    public long CustomsProductId { get; set; }
    public long PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string HsCode { get; set; } = string.Empty;
    public string DeclareNameZh { get; set; } = string.Empty;
    public string DeclareNameEn { get; set; } = string.Empty;
    public string? Material { get; set; }
    public string? Usage { get; set; }
    public string OriginCountry { get; set; } = "CN";
    public decimal DeclareValue { get; set; }
    public decimal GrossWeight { get; set; }
    public decimal NetWeight { get; set; }
    public decimal Length { get; set; }
    public decimal Width { get; set; }
    public decimal Height { get; set; }
    public bool BatteryFlag { get; set; }
    public bool HazardousFlag { get; set; }
    public string? CertificationJson { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>CB-11 库存流水账：每笔库存增减都留痕，保税变动逐笔可追溯。</summary>
public class WmsBondedLedger
{
    public long LedgerId { get; set; }
    public long WarehouseId { get; set; }
    public long InventoryId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string StockType { get; set; } = StockTypes.DutyPaid;
    public string CustomsRegime { get; set; } = string.Empty; // 1210 / 9610 / 一般贸易
    public string ChangeType { get; set; } = "in";            // in / out / transfer / writeoff
    public decimal Quantity { get; set; }                    // 有符号：入库 + / 出库 -
    public decimal BalanceAfter { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }
    public string RefType { get; set; } = string.Empty;      // ASN / INBOUND / OUTBOUND / ADJUST / MOVE
    public string RefNo { get; set; } = string.Empty;
    public long? OperatorId { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }

    public WmsInventory? Inventory { get; set; }

    // 阶段 3.2：台账为历史快照，无独立双维度列。读取时按 StockType + 仓库监管方式派生，
    // 与 D3 回填口径一致；[NotMapped] 不落库、不参与 SaveChanges 派生，写入侧零改动。
    [NotMapped]
    public string StockStatus => StockDimensionMapper.FromStockType(StockType, CustomsRegime).StockStatus;
    [NotMapped]
    public string CustomsStatus => StockDimensionMapper.FromStockType(StockType, CustomsRegime).CustomsStatus;
}

/// <summary>CB-10 ASN 预约到货单：到港预约 → 生成入库 → 差异核对 → 确认后过账。</summary>
public class WmsAsn
{
    public long AsnId { get; set; }
    public string AsnNo { get; set; } = string.Empty;
    public long? HeadwayShipmentId { get; set; }
    public long WarehouseId { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid; // CB-11 库存属性：duty_paid / bonded...
    public DateTime ExpectedArrivalAt { get; set; }
    public string Status { get; set; } = "scheduled";    // scheduled/arrived/receiving/completed/cancelled
    public long? InboundOrderId { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }

    public List<WmsAsnItem> Items { get; set; } = new();
}

public class WmsAsnItem
{
    public long ItemId { get; set; }
    public long AsnId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductCode { get; set; }
    public decimal ExpectedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal DamageQty { get; set; }

    public WmsAsn? Asn { get; set; }
}

/// <summary>短装 / 溢装 / 破损差异，确认前不得写入库存。</summary>
public class WmsReceivingDiff
{
    public long DiffId { get; set; }
    public long AsnId { get; set; }
    public long AsnItemId { get; set; }
    public string DiffType { get; set; } = "short";      // short / over / damage
    public decimal DiffQty { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = "pending";      // pending / confirmed / rejected
    public long? ConfirmedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>CB-07 头程运输单：国内仓 → 海外仓/保税仓的海空铁卡运输与状态机。</summary>
public class WmsHeadwayShipment
{
    public long ShipmentId { get; set; }
    public string ShipmentNo { get; set; } = string.Empty;
    public string TransportMode { get; set; } = "sea";   // sea / air / rail / truck
    public long OriginWarehouseId { get; set; }
    public long DestinationWarehouseId { get; set; }
    public string? Carrier { get; set; }
    public string? VesselOrFlight { get; set; }
    public string? BlNo { get; set; }                    // 提单号
    public string? PackingListNo { get; set; }           // 装箱单号
    public int PackageCount { get; set; }
    public decimal GrossWeight { get; set; }
    public DateTime? DepartureAt { get; set; }
    public DateTime? Eta { get; set; }
    public string Status { get; set; } = "planned";      // planned/departed/in_transit/arrived/customs/closed/cancelled
    /// <summary>FIX-07 贸易术语：DDP / DDU，头程运输的完税责任归属。</summary>
    public string Incoterm { get; set; } = "DDP";
    /// <summary>
    /// FIX-09 头程在途库存属性权威来源。空/unknown 表示未指定，在途视图不会误标为完税。
    /// 收货 ASN 的属性仅作一致性校验，不再反推本字段。
    /// </summary>
    public string StockType { get; set; } = "unknown";
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }

    public List<WmsHeadwayItem> Items { get; set; } = new();
}

public class WmsHeadwayItem
{
    public long ItemId { get; set; }
    public long ShipmentId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public int PackageCount { get; set; }

    public WmsHeadwayShipment? Shipment { get; set; }
}

/// <summary>CB-03 平台 SKU 映射：平台编码 ↔ 本库 SKU，支持 FBA 多码与套装展开。</summary>
public class WmsSkuMapping
{
    public long MappingId { get; set; }
    public string Platform { get; set; } = string.Empty;   // AMAZON / SHOPIFY / ...
    public string ShopId { get; set; } = string.Empty;     // 空串表示全店通用映射
    public string PlatformSku { get; set; } = string.Empty; // 平台 SKU / MSKU / ASIN
    public string? Msku { get; set; }
    public string? Fnsku { get; set; }
    public string? Asin { get; set; }
    public string Sku { get; set; } = string.Empty;        // 本库 SKU（wms_inventory.ProductCode）
    public string BarcodeType { get; set; } = "EAN13";
    public string? Barcode { get; set; }
    public int BundleQty { get; set; } = 1;                // 套装：1 平台 SKU 拆成 N 件本库 SKU
    public DateTime UpdatedAt { get; set; }
}

public class WmsWarehouse
{
    public long WarehouseId { get; set; }
    public string WarehouseCode { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;
    public long? OwnerId { get; set; }   // P11：所属货主
    public string? Address { get; set; }
    public string? Manager { get; set; }
    public string? Phone { get; set; }
    public string Status { get; set; } = "active";
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }

    // CB-01 跨境仓域：仓类型（domestic/bonded/overseas/fba/3pl）+ 国家/币种/时区/监管属性
    public string WarehouseType { get; set; } = "domestic";
    public string CountryCode { get; set; } = "CN";
    public string CurrencyCode { get; set; } = "CNY";
    public string? TimeZone { get; set; }
    public string? CustomsRegime { get; set; }   // 海关监管方式，如 1210 / 9610 / 9810
    public string? EoriNo { get; set; }
    public string? VatNo { get; set; }

    public List<WmsLocation> Locations { get; set; } = new();
    public List<WmsZone> Zones { get; set; } = new();
}

// P11：库区（拣货/存储/退货/质检/不良品）
public class WmsZone
{
    public long ZoneId { get; set; }
    public long WarehouseId { get; set; }
    public string ZoneCode { get; set; } = string.Empty;
    public string ZoneName { get; set; } = string.Empty;
    /// <summary>picking / storage / returns / qc / defect</summary>
    public string ZoneType { get; set; } = "storage";
    public string Status { get; set; } = "active";

    public WmsWarehouse? Warehouse { get; set; }
}

public class WmsLocation
{
    public long LocationId { get; set; }
    public long WarehouseId { get; set; }
    public long? ZoneId { get; set; }     // P11：所属库区
    public string LocationCode { get; set; } = string.Empty;
    public string? Zone { get; set; }
    public string? Aisle { get; set; }
    public string? Shelf { get; set; }
    public decimal Capacity { get; set; }
    public string Status { get; set; } = "available";
    /// <summary>P11：ABC 分类（A=高频 B=中频 C=低频）按 30 天出库频次自动计算</summary>
    public string? AbcClass { get; set; }
    /// <summary>P11：是否锁定（盘点/检修期间临时禁用）</summary>
    public bool IsLocked { get; set; }

    public WmsWarehouse? Warehouse { get; set; }
}

// P11：批次/有效期管理（FEFO 出库依据）
public class WmsBatch
{
    public long BatchId { get; set; }
    public string BatchNo { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public DateTime? ProductionDate { get; set; }
    public DateTime? ExpireDate { get; set; }
    public string QcStatus { get; set; } = "passed";
    public DateTime CreatedAt { get; set; }
}

public class WmsInventory : OctopusWMS.Api.Services.IStockTyped
{
    public long InventoryId { get; set; }
    public long WarehouseId { get; set; }
    public long? LocationId { get; set; }
    public long? PlmProductId { get; set; }
    public long? BatchId { get; set; }            // P11：批次（可为空，无批次管理时不填）
    public long? OwnerId { get; set; }            // P11：货主（多货主场景）
    public string ProductName { get; set; } = string.Empty;
    public string? ProductCode { get; set; }
    public string? Spec { get; set; }
    public string? Unit { get; set; }
    // 阶段 3.4：StockType 物理列已移除，降级为 [NotMapped] 兼容计算属性（双维度为唯一权威存储）。
    // getter 用 ToCompatStockType 保证 unknown ↔ (available,none) 无损往返（FIX-09）；
    // setter 从单值派生双维度，兼容仍写单值的历史调用方；SaveChanges 再按仓库 regime 修正监管维度。
    [NotMapped]
    public string StockType
    {
        get => StockDimensionMapper.ToCompatStockType(StockStatus, CustomsStatus);
        set { var (quality, customs) = StockDimensionMapper.FromStockType(value); StockStatus = quality; CustomsStatus = customs; }
    }
    public string StockStatus { get; set; } = StockStatuses.Available;
    public string CustomsStatus { get; set; } = CustomsStatuses.DutyPaid;
    // 阶段 3.4：显式写入双维度（如清关精确入口）时置位，SaveChanges 不再按仓库 regime 修正；
    // 经 StockType setter 写单值派生出的维度保持 false，由 SaveChanges 按 regime 修正监管维度（D3）。
    [NotMapped]
    public bool StockDimensionsPinned { get; set; }
    public decimal Quantity { get; set; }
    public decimal LockedQuantity { get; set; }
    public decimal SafetyStock { get; set; }
    /// <summary>移动加权平均单位成本；采购入库按实际采购价滚动，出库按当前均价结转。</summary>
    public decimal AverageCost { get; set; }
    public DateTime UpdatedAt { get; set; }
    // CB-36 库龄分桶：首次/最近上架与最近移动时间（旧库为 null，按 UpdatedAt 兜底）
    public DateTime? FirstReceivedAt { get; set; }
    public DateTime? LastReceivedAt { get; set; }
    public DateTime? LastMoveAt { get; set; }

    public WmsWarehouse? Warehouse { get; set; }
    public WmsBatch? Batch { get; set; }
}

// P11：跨仓调拨单（三段式：出库 → 在途 → 入库）
public class WmsTransfer : IOperatorStamped
{
    public long TransferId { get; set; }
    public string TransferCode { get; set; } = string.Empty;
    public long FromWarehouseId { get; set; }
    public long ToWarehouseId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid; // CB-11：调拨不得跨库存属性
    public decimal UnitCost { get; set; }
    /// <summary>pending / in_transit / received / cancelled</summary>
    public string Status { get; set; } = "pending";
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ShippedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
}

public class WmsInboundOrder : IOperatorStamped
{
    public long InboundId { get; set; }
    public string InboundCode { get; set; } = string.Empty;
    public string InboundType { get; set; } = "purchase";
    public long WarehouseId { get; set; }
    public long? MesPurchaseOrderId { get; set; }
    /// <summary>采购审批来源：MES 采购单号/供应商/金额，用于收货完成后生成财务应付。</summary>
    public string? MesPurchaseCode { get; set; }
    public long? MesSupplierId { get; set; }
    public decimal? PurchaseAmount { get; set; }
    public long? MesWorkOrderId { get; set; }
    public long? AsnId { get; set; }              // CB-10：由 ASN 差异收货生成
    public string StockType { get; set; } = StockTypes.DutyPaid; // CB-11：过账到哪一类库存
    public string Status { get; set; } = "pending";
    public string? Supplier { get; set; }
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }

    public WmsWarehouse? Warehouse { get; set; }
    public List<WmsInboundItem> Items { get; set; } = new();
}

public class WmsInboundItem
{
    public long ItemId { get; set; }
    public long InboundId { get; set; }
    public long? PlmProductId { get; set; }
    /// <summary>采购单行 ID，与 MES 采购明细逐行对账。</summary>
    public long? MesPurchaseItemId { get; set; }
    /// <summary>采购订单单价快照，供 FIN 三单匹配复核。</summary>
    public decimal? PurchaseUnitPrice { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public string? Unit { get; set; }
    public decimal ExpectedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public long? LocationId { get; set; }

    public WmsInboundOrder? Inbound { get; set; }
}

public class WmsOutboundOrder : IOperatorStamped
{
    public long OutboundId { get; set; }
    public string OutboundCode { get; set; } = string.Empty;
    public string OutboundType { get; set; } = "sales";
    public long WarehouseId { get; set; }
    /// <summary>CB-40 货主维度：出库单归属货主（多货主数据隔离 + 按货主计费）。</summary>
    public long? OwnerId { get; set; }
    public long? CrmContractId { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid; // CB-11：只能消耗同类库存
    public string Status { get; set; } = "pending";
    public string? Recipient { get; set; }
    public string? ShipAddress { get; set; }
    public string? Remark { get; set; }
    // CB-20 跨境出库扩展
    /// <summary>申报要素快照 JSON（HS Code / 中英文申报名 / 申报价值 / 重量）</summary>
    public string? DeclareInfoJson { get; set; }
    /// <summary>实重（kg），打包称重后写入</summary>
    public decimal PackageWeight { get; set; }
    /// <summary>体积（m³），打包称重后写入</summary>
    public decimal PackageVolume { get; set; }
    /// <summary>包裹件数（多包裹拆包数量）</summary>
    public int ParcelCount { get; set; } = 1;
    /// <summary>目的国 ISO 两位码（CB-21 面单/报关使用）</summary>
    public string? DestinationCountry { get; set; }
    /// <summary>FIX-07 贸易术语：DDP（完税交货，卖方承担税费）/ DDU（未完税交货，买方承担税费）。</summary>
    public string Incoterm { get; set; } = "DDP";
    // CB-25 税费预估
    public string? CurrencyCode { get; set; }
    public decimal EstimatedTaxAmount { get; set; }
    public string? TaxQuoteJson { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ShippedAt { get; set; }
    // CB-36 履约时效：承诺天数 + 妥投时间（由面单回写），用于看板时效对比
    public int PromiseDays { get; set; } = 7;
    public DateTime? DeliveredAt { get; set; }
    // CB-24 出库拦截 / 合拆单
    public long? OmsOrderId { get; set; }
    public string? PlatformOrderNo { get; set; }
    /// <summary>none / held / cancelled</summary>
    public string HoldStatus { get; set; } = "none";
    public string? HoldReason { get; set; }
    public DateTime? HoldAt { get; set; }
    public string? AddressChangeJson { get; set; }
    public string? OriginalShipAddress { get; set; }
    public long? MergedFromOutboundId { get; set; }
    public string? SplitGroup { get; set; }

    public WmsWarehouse? Warehouse { get; set; }
    public List<WmsOutboundItem> Items { get; set; } = new();
}

/// <summary>
/// 阶段 2：出库单跨境字段外挂（一对一，仅跨境单才有）。
///
/// 设计：跨境字段从 WmsOutboundOrder 外挂到独立实体，核心单据回归通用字段。
/// 当前处于双写过渡期——核心字段保留以兼容现有读取/前端契约/存量数据，
/// WmsDbContext.SaveChanges 会把出库单的跨境字段自动镜像到本表；
/// 读取统一走 OutboundCustomsInfoService（外挂优先、核心回退），
/// 待所有读取点迁移后再删除核心字段。
/// OutboundId 既是主键也是外键，天然一对一，避免额外代理键。
/// </summary>
public class WmsOutboundCustomsInfo
{
    public long OutboundId { get; set; }
    /// <summary>申报要素快照 JSON（HS Code / 中英文申报名 / 申报价值 / 重量）</summary>
    public string? DeclareInfoJson { get; set; }
    /// <summary>实重（kg）</summary>
    public decimal PackageWeight { get; set; }
    /// <summary>体积（m³）</summary>
    public decimal PackageVolume { get; set; }
    /// <summary>包裹件数</summary>
    public int ParcelCount { get; set; } = 1;
    /// <summary>目的国 ISO 两位码</summary>
    public string? DestinationCountry { get; set; }
    /// <summary>贸易术语 DDP / DDU</summary>
    public string Incoterm { get; set; } = "DDP";
    /// <summary>税费原币</summary>
    public string? CurrencyCode { get; set; }
    /// <summary>预估税费</summary>
    public decimal EstimatedTaxAmount { get; set; }
    /// <summary>税费报价快照 JSON</summary>
    public string? TaxQuoteJson { get; set; }
    public DateTime UpdatedAt { get; set; }

    public WmsOutboundOrder? Outbound { get; set; }
}

public class WmsOutboundItem
{
    public long ItemId { get; set; }
    public long OutboundId { get; set; }
    public long? PlmProductId { get; set; }
    /// <summary>P1c：PLM SKU 业务键，明细精确到 SKU 而非仅商品级（与 DemoScenarioCatalog.Lines 对齐）。</summary>
    public string? SkuCode { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public string? Unit { get; set; }
    public decimal RequestedQty { get; set; }
    public decimal ShippedQty { get; set; }
    public long? LocationId { get; set; }

    public WmsOutboundOrder? Outbound { get; set; }
}

public class WmsStocktake : IOperatorStamped
{
    public long StocktakeId { get; set; }
    public string StocktakeCode { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid; // CB-14：盘点只覆盖同一库存属性
    public string Status { get; set; } = "draft";
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public WmsWarehouse? Warehouse { get; set; }
    public List<WmsStocktakeItem> Items { get; set; } = new();
}

public class WmsStocktakeItem
{
    public long ItemId { get; set; }
    public long StocktakeId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Spec { get; set; }
    public string? Unit { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid;
    public decimal BookQty { get; set; }
    public decimal ActualQty { get; set; }
    public decimal DiffQty { get; set; }

    public WmsStocktake? Stocktake { get; set; }
}

// 服装行业：面料库存（按面料编号 + 色号 + 批次维度）
public class WmsFabricInventory
{
    public long FabricInventoryId { get; set; }
    public long WarehouseId { get; set; }
    /// <summary>面料编号(梭织/针织等通用编码)</summary>
    public string FabricCode { get; set; } = string.Empty;
    public string? FabricName { get; set; }
    /// <summary>色号</summary>
    public string? ColorCode { get; set; }
    /// <summary>批次号</summary>
    public string? BatchCode { get; set; }
    /// <summary>单位: 米/码/公斤</summary>
    public string Unit { get; set; } = "米";
    public decimal Quantity { get; set; }
    public decimal LockedQuantity { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// 服装行业：回布登记（关联 MES 排程）
public class WmsFabricArrival : IOperatorStamped
{
    public long ArrivalId { get; set; }
    public string ArrivalCode { get; set; } = string.Empty;
    /// <summary>关联 MES 排程 ID</summary>
    public long? MesScheduleId { get; set; }
    /// <summary>关联 MES 订单池 ID</summary>
    public long? MesOrderId { get; set; }
    public string FabricCode { get; set; } = string.Empty;
    public string? ColorCode { get; set; }
    public string? BatchCode { get; set; }
    public decimal ExpectedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public DateTime? ExpectedDate { get; set; }
    public DateTime? ActualArrivalDate { get; set; }
    /// <summary>状态: pending(待到) / partial(部分到货) / ok(已到齐) / late(逾期未到)</summary>
    public string Status { get; set; } = "pending";
    public string? Remark { get; set; }
    public long CreatedBy { get; set; }
    [NotMapped] public string? CreatedByName { get; set; }
    [NotMapped] public string? CreatedByDept { get; set; }
    [NotMapped] public string? CreatedByDisplay { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// ── CB-19 履约路由规则与选仓审计 ──────────────────────────────────────
/// <summary>
/// CB-19 履约路由规则：按目的国/订单类型匹配，候选仓按可售库存+时效+运费+税费权重打分选优。
/// </summary>
public class WmsFulfillmentRule
{
    public long RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    /// <summary>目的国 ISO 两位码；* 表示通配</summary>
    public string DestinationCountry { get; set; } = "*";
    /// <summary>适用仓型（overseas / bonded / domestic / *）</summary>
    public string WarehouseType { get; set; } = "*";
    public int Priority { get; set; }
    /// <summary>时效 / 运费 / 税费权重（0-100）</summary>
    public int WeightLeadTime { get; set; } = 40;
    public int WeightShippingCost { get; set; } = 30;
    public int WeightTax { get; set; } = 30;
    /// <summary>
    /// 阶段 0.3：时效/运费/税费的覆盖值，维度为「本规则的仓型 × 目的国」。
    /// null = 未配置，打分时回退到 FulfillmentDefaults（演示兜底值）。
    /// 业务真实口径通过这三个字段配置，不写死在代码里。
    /// </summary>
    public int? LeadTimeDaysOverride { get; set; }
    public decimal? ShippingCostOverride { get; set; }
    public decimal? TaxRateOverride { get; set; }
    /// <summary>命中该仓需要的可售库存下限</summary>
    public decimal MinAvailableQty { get; set; }
    public string IsActive { get; set; } = "1";
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>CB-19 选仓审计：记录规则命中、候选仓打分与落选原因，可追溯。</summary>
public class WmsFulfillmentAudit
{
    public long AuditId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public string DestinationCountry { get; set; } = string.Empty;
    public long? RuleId { get; set; }
    public string? RuleName { get; set; }
    /// <summary>选中的仓库 ID；无候选仓时为 null</summary>
    public long? SelectedWarehouseId { get; set; }
    public string? SelectedWarehouseName { get; set; }
    /// <summary>候选仓打分明细 JSON</summary>
    public string CandidatesJson { get; set; } = "[]";
    /// <summary>matched / no_candidate / no_rule</summary>
    public string Result { get; set; } = "matched";
    public string? Reason { get; set; }
    public long OperatorId { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── CB-21 国际面单 ────────────────────────────────────────────────────
/// <summary>CB-21 国际面单：与出库单一一对应，走仿真物流商生成 tracking 与报关信息快照。</summary>
public class WmsShippingLabel
{
    public long LabelId { get; set; }
    public string LabelNo { get; set; } = string.Empty;
    public long OutboundId { get; set; }
    public string OutboundCode { get; set; } = string.Empty;
    public string TrackingNo { get; set; } = string.Empty;
    public string Carrier { get; set; } = string.Empty;
    public string LabelUrl { get; set; } = string.Empty;
    /// <summary>报关信息快照 JSON（申报要素/HS Code/价值）</summary>
    public string CustomsDocsJson { get; set; } = "{}";
    /// <summary>目的国 ISO 两位码</summary>
    public string DestinationCountry { get; set; } = string.Empty;
    /// <summary>created / in_transit / delivered / exception</summary>
    public string Status { get; set; } = "created";
    public DateTime? ShippedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── CB-22 轨迹追踪与异常告警 ──────────────────────────────────────────
/// <summary>CB-22 物流轨迹事件：一条面单多事件，按时间顺序留存，驱动面单状态。</summary>
public class WmsTrackingEvent
{
    public long EventId { get; set; }
    public long LabelId { get; set; }
    public string TrackingNo { get; set; } = string.Empty;
    /// <summary>picked_up / in_transit / customs_clearance / out_for_delivery / delivered / exception</summary>
    public string Status { get; set; } = string.Empty;
    /// <summary>delay / lost / refused / damage / customs_hold；仅 exception 时有值</summary>
    public string? ExceptionType { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }
    /// <summary>物流商原始回执快照 JSON</summary>
    public string RawJson { get; set; } = "{}";
    public DateTime EventAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>CB-22 跨境异常件告警：延误/丢件/拒收等，可登记处理并关闭。</summary>
public class WmsTrackingAlert
{
    public long AlertId { get; set; }
    public long LabelId { get; set; }
    public string TrackingNo { get; set; } = string.Empty;
    /// <summary>delay / lost / refused / damage / customs_hold</summary>
    public string AlertType { get; set; } = string.Empty;
    /// <summary>warning / critical</summary>
    public string Severity { get; set; } = "warning";
    public string Message { get; set; } = string.Empty;
    /// <summary>open / closed</summary>
    public string Status { get; set; } = "open";
    public DateTime? ClosedAt { get; set; }
    public string? CloseNote { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── CB-04 多币种与汇率 ────────────────────────────────────────────────
/// <summary>CB-04 日汇率表：基准币种默认为 CNY，按 (基准币, 币种, 日期) 唯一。</summary>
public class WmsExchangeRate
{
    public long RateId { get; set; }
    public string BaseCurrency { get; set; } = "CNY";
    public string CurrencyCode { get; set; } = string.Empty;
    public DateTime RateDate { get; set; }
    /// <summary>1 基准币可兑换的目标币数量</summary>
    public decimal Rate { get; set; }
    public string? Source { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>CB-04 双金额台账：原币金额 + 本位币金额，供订单/费用/成本与 FIN 凭证联动。</summary>
public class WmsCurrencyAmount
{
    public long AmountId { get; set; }
    /// <summary>INBOUND / OUTBOUND / HEADWAY / TAX / FEE</summary>
    public string RefType { get; set; } = string.Empty;
    public string RefNo { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal OriginalAmount { get; set; }
    public string BaseCurrency { get; set; } = "CNY";
    public decimal BaseAmount { get; set; }
    public decimal Rate { get; set; }
    public DateTime RateDate { get; set; }
    /// <summary>draft / posted</summary>
    public string Status { get; set; } = "draft";
    public string? FinVoucherNo { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── CB-08 装箱单与提单 ────────────────────────────────────────────────
/// <summary>CB-08 装箱单：关联头程单，记录箱号/柜号与逐箱 SKU。</summary>
public class WmsPackingList
{
    public long PackingListId { get; set; }
    public string PackingListNo { get; set; } = string.Empty;
    public long? HeadwayShipmentId { get; set; }
    public long WarehouseId { get; set; }
    public string? ContainerNo { get; set; }
    public int PackageCount { get; set; }
    public decimal GrossWeight { get; set; }
    public decimal Volume { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<WmsPackingItem> Items { get; set; } = new();
}

/// <summary>装箱明细：一箱一条 SKU，ReceivedQty 支持按箱收货。</summary>
public class WmsPackingItem
{
    public long ItemId { get; set; }
    public long PackingListId { get; set; }
    public string BoxNo { get; set; } = string.Empty;
    public long PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal GrossWeight { get; set; }
    public decimal NetWeight { get; set; }
}

/// <summary>CB-08 提单：MBL / HBL / AWB 统一归档，关联头程单。</summary>
public class WmsBillOfLading
{
    public long BillId { get; set; }
    public string BlNo { get; set; } = string.Empty;
    /// <summary>MBL / HBL / AWB</summary>
    public string BlType { get; set; } = "MBL";
    public long? HeadwayShipmentId { get; set; }
    public string? Carrier { get; set; }
    public string? Shipper { get; set; }
    public string? Consignee { get; set; }
    public DateTime? IssueAt { get; set; }
    /// <summary>issued / surrendered / archived</summary>
    public string Status { get; set; } = "issued";
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── CB-12 序列号 / 贴标换标 ───────────────────────────────────────────
/// <summary>CB-12 序列号/IMEI 追溯：一件一码，记录 FNSKU 贴标状态。</summary>
public class WmsSerialNumber
{
    public long SerialId { get; set; }
    public string SerialNo { get; set; } = string.Empty;
    public long PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid;
    public string? BatchNo { get; set; }
    public DateTime? ExpiryDate { get; set; }
    /// <summary>当前 FNSKU / 条码</summary>
    public string? Fnsku { get; set; }
    /// <summary>unlabeled / labeled / relabeled / shipped / returned</summary>
    public string Status { get; set; } = "unlabeled";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>CB-12 贴标/换标作业单：把指定数量的商品序列号贴上目标 FNSKU。</summary>
public class WmsLabelingOrder
{
    public long LabelOrderId { get; set; }
    public string LabelOrderNo { get; set; } = string.Empty;
    /// <summary>label / relabel</summary>
    public string LabelType { get; set; } = "label";
    public long WarehouseId { get; set; }
    public long PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? FromFnsku { get; set; }
    public string ToFnsku { get; set; } = string.Empty;
    public int Quantity { get; set; }
    /// <summary>draft / processing / done / cancelled</summary>
    public string Status { get; set; } = "draft";
    public int ProcessedQty { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

// ── CB-09 报关报检单据 ────────────────────────────────────────────────
/// <summary>CB-09 报关单据：报关单 / 商业发票 / 装箱单 / 原产地证，含申报要素快照。</summary>
public class WmsCustomsDocument
{
    public long DocId { get; set; }
    public string DocNo { get; set; } = string.Empty;
    /// <summary>customs_declaration / commercial_invoice / packing_list / certificate_of_origin</summary>
    public string DocType { get; set; } = string.Empty;
    public long? HeadwayShipmentId { get; set; }
    public long? OutboundId { get; set; }
    /// <summary>9610 / 9710 / 9810 / 1210</summary>
    public string CustomsRegime { get; set; } = "9610";
    public string DestinationCountry { get; set; } = string.Empty;
    /// <summary>申报明细快照 JSON（HS Code / 中英文品名 / 数量 / 价值 / 重量）</summary>
    public string DeclareJson { get; set; } = "{}";
    /// <summary>draft / submitted / archived</summary>
    public string Status { get; set; } = "draft";
    public string? FileUrl { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

// ── CB-25 关税与增值税 ────────────────────────────────────────────────
/// <summary>CB-25 HS 税率表：按目的国 + HS Code（支持前缀通配）+ 税种 + 生效日命中。</summary>
public class WmsTaxRate
{
    public long TaxRateId { get; set; }
    public string CountryCode { get; set; } = string.Empty;
    /// <summary>HS Code 或前缀（如 61 表示服装类）</summary>
    public string HsCode { get; set; } = string.Empty;
    /// <summary>duty / vat / sales_tax / ioss / oss</summary>
    public string TaxType { get; set; } = "duty";
    public decimal Rate { get; set; }
    /// <summary>起征点（申报价值低于此值免征，如美国 800 美元）</summary>
    public decimal MinValue { get; set; }
    public string Currency { get; set; } = "USD";
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>CB-25 税费预估结果快照（写入出库单 TaxQuoteJson）。</summary>
public record TaxQuote(
    string DestinationCountry, string HsCode, string Currency, string Incoterm,
    decimal DeclareValue, decimal DutyAmount, decimal VatAmount, decimal TotalTax,
    decimal? BaseTotal, string? BaseCurrency, IReadOnlyList<string> MatchedRates);

// ── CB-26 禁限运规则 ──────────────────────────────────────────────────
/// <summary>
/// CB-26 禁限运规则：battery / liquid / powder / brand / origin；
/// Keyword 匹配商品名或材质用途，DestinationCountry 为空表示全球生效。
/// </summary>
public class WmsComplianceRule
{
    public long RuleId { get; set; }
    public string RuleCode { get; set; } = string.Empty;
    public string RuleType { get; set; } = "brand";
    public string? Keyword { get; set; }
    public string? DestinationCountry { get; set; }
    /// <summary>block / warn</summary>
    public string Action { get; set; } = "block";
    public string Message { get; set; } = string.Empty;
    public string IsActive { get; set; } = "1";
    public DateTime CreatedAt { get; set; }
}

// ── CB-27 清关状态与异常 ──────────────────────────────────────────────
/// <summary>CB-27 清关单：申报→查验→放行→扣关/退运/销毁状态机。</summary>
public class WmsCustomsClearance
{
    public long ClearanceId { get; set; }
    public string ClearanceNo { get; set; } = string.Empty;
    public long? CustomsDocumentId { get; set; }
    public long? HeadwayShipmentId { get; set; }
    public long? OutboundId { get; set; }
    public string DestinationCountry { get; set; } = string.Empty;
    public string CustomsRegime { get; set; } = "9610";
    /// <summary>declared / inspection / released / detained / returned / destroyed</summary>
    public string Status { get; set; } = "declared";
    public string? Remark { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>CB-27 清关异常单：查验异常/扣关等，登记处理记录并关闭。</summary>
public class WmsClearanceException
{
    public long ExceptionId { get; set; }
    public long ClearanceId { get; set; }
    public string ExceptionType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>warning / critical</summary>
    public string Severity { get; set; } = "warning";
    /// <summary>open / closed</summary>
    public string Status { get; set; } = "open";
    public string? Handler { get; set; }
    public string? Resolution { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}

/// <summary>CB-38 统一文档中心：发票/装箱单/报关单/面单/质检报告归档与检索。</summary>
public class WmsDocument
{
    public long DocumentId { get; set; }
    public string DocNo { get; set; } = string.Empty;
    /// <summary>invoice / packing_list / customs_declaration / label / qc_report / other</summary>
    public string DocType { get; set; } = "other";
    /// <summary>来源实体类型：CUSTOMS_DOC / SHIPPING_LABEL / BILL_OF_LADING / QC_ORDER / MANUAL</summary>
    public string RefType { get; set; } = "MANUAL";
    public string? RefNo { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public string? MimeType { get; set; }
    public long? FileSize { get; set; }
    public long? OwnerId { get; set; }
    public long? WarehouseId { get; set; }
    public string? CountryCode { get; set; }
    /// <summary>archived</summary>
    public string Status { get; set; } = "archived";
    public string? TagsJson { get; set; }
    public string? UploadedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

/// <summary>CB-39 统一审计事件：对齐 Gateway AuditEvent 模型，追加写不可篡改。</summary>
public class WmsAuditEvent
{
    public long EventId { get; set; }
    public string Tenant { get; set; } = "octopus";
    public string System { get; set; } = "octopus-wms";
    public string UserId { get; set; } = "anonymous";
    public string Operation { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Params { get; set; } = "{}";
    public string Result { get; set; } = string.Empty;
    public int Status { get; set; }
    public string? Error { get; set; }
    public long? OwnerId { get; set; }
    public string? CountryCode { get; set; }
    public long? WarehouseId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public long CostMs { get; set; }
    public string TraceId { get; set; } = string.Empty;
}

/// <summary>CB-39 统一域事件：跨境异常（扣关/超卖/库存负/轨迹异常）统一落库并可推送告警。</summary>
public class WmsDomainEvent
{
    public long EventId { get; set; }
    /// <summary>customs_detained / oversell / stock_negative / tracking_exception / fulfillment_delay</summary>
    public string EventType { get; set; } = string.Empty;
    public string Severity { get; set; } = "warning"; // warning / critical
    public string RefType { get; set; } = string.Empty;
    public string RefNo { get; set; } = string.Empty;
    public long? OwnerId { get; set; }
    public string? PayloadJson { get; set; }
    /// <summary>open / notified / closed</summary>
    public string Status { get; set; } = "open";
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}

/// <summary>
/// 跨系统回调的持久发件箱。业务状态与待发事件同库提交；发送失败由后台任务重试，
/// 避免“本地已成功、下游没收到”永久丢失。
/// </summary>
public class WmsOutboxMessage
{
    public long Id { get; set; }
    /// <summary>OMS / FIN</summary>
    public string Target { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    /// <summary>pending / delivered / dead</summary>
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
}

/// <summary>CB-33 仓储计费规则：按货主 + 费用类型 + 计费基准定价，有效期可配置。</summary>
public class WmsBillingRule
{
    public long RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    /// <summary>storage / inbound / outbound / labeling / first_mile / duty / last_mile</summary>
    public string FeeType { get; set; } = "storage";
    /// <summary>volume / pallet / piece / weight / day</summary>
    public string ChargeBasis { get; set; } = "volume";
    public decimal UnitPrice { get; set; }
    public string CurrencyCode { get; set; } = "CNY";
    public decimal MinQty { get; set; }
    public long? OwnerId { get; set; }
    public DateTime? EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>CB-33 货主账单：期间 + 原币合计 + 本位币合计，可过账 FIN。</summary>
public class WmsBillingBill
{
    public long BillId { get; set; }
    public string BillNo { get; set; } = string.Empty;
    public long? OwnerId { get; set; }
    public string CurrencyCode { get; set; } = "CNY";
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    public decimal TotalOriginalAmount { get; set; }
    public decimal TotalBaseAmount { get; set; }
    /// <summary>draft / confirmed / posted</summary>
    public string Status { get; set; } = "draft";
    public string? FinVoucherNo { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<WmsBillingBillItem> Items { get; set; } = new();
}

/// <summary>CB-33 账单明细行：逐笔费用（原币 + 本位币 + 费率 + 规则来源）。</summary>
public class WmsBillingBillItem
{
    public long ItemId { get; set; }
    public long BillId { get; set; }
    public string FeeType { get; set; } = string.Empty;
    public string RefType { get; set; } = string.Empty;
    public string RefNo { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public decimal OriginalAmount { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Rate { get; set; }
    public long? RuleId { get; set; }

    public WmsBillingBill? Bill { get; set; }
}

/// <summary>CB-33 计费事件：逐笔待计费事件，生成账单后回写 BillId。</summary>
public class WmsChargeEvent
{
    public long EventId { get; set; }
    public string FeeType { get; set; } = string.Empty;
    public string RefType { get; set; } = string.Empty;
    public string RefNo { get; set; } = string.Empty;
    public long? OwnerId { get; set; }
    public decimal Qty { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "CNY";
    public DateTime OccurredAt { get; set; }
    public long? BilledBillId { get; set; }
}

/// <summary>CB-40 数据权限范围：按用户授予货主/国家/仓/店铺维度的 allow/deny。</summary>
public class WmsUserScope
{
    public long ScopeId { get; set; }
    public long UmcUserId { get; set; }
    /// <summary>allow / deny</summary>
    public string ScopeType { get; set; } = "allow";
    public long? OwnerId { get; set; }
    public string? CountryCode { get; set; }
    public long? WarehouseId { get; set; }
    public string? ShopId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>CB-30 退货质检单：分级（可再售/换标/维修/报废）后回写对应库存状态。</summary>
public class WmsQcOrder
{
    public long QcOrderId { get; set; }
    public string QcNo { get; set; } = string.Empty;
    /// <summary>关联 RMA 单号（CB-29）或退货入库单号</summary>
    public string? RmaNo { get; set; }
    /// <summary>return（退货质检）/ incoming（采购来料质检）</summary>
    public string SourceType { get; set; } = "return";
    public long? SourceInboundId { get; set; }
    public long? SourceInboundItemId { get; set; }
    /// <summary>来料合格后转入的库存属性快照</summary>
    public string? TargetStockType { get; set; }
    public long WarehouseId { get; set; }
    public long? LocationId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductCode { get; set; }
    public decimal Quantity { get; set; }
    public decimal AcceptedQty { get; set; }
    public decimal RejectedQty { get; set; }
    /// <summary>resalable / relabel / repair / scrap</summary>
    public string? Grade { get; set; }
    public string? DefectJson { get; set; }
    /// <summary>pending / graded / relisted</summary>
    public string Status { get; set; } = "pending";
    public string? Inspector { get; set; }
    public long? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? GradedAt { get; set; }
    public DateTime? RelistedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public List<WmsQcOrderItem> Items { get; set; } = new();
}

/// <summary>CB-30 质检明细：按序列号/批次逐件记录分级结果。</summary>
public class WmsQcOrderItem
{
    public long ItemId { get; set; }
    public long QcOrderId { get; set; }
    public string? SerialNo { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Grade { get; set; }
    public string? DefectNote { get; set; }

    public WmsQcOrder? Order { get; set; }
}

/// <summary>CB-24 出库拦截流水：取消 / 改址 / 拦截的每一次操作留痕。</summary>
public class WmsOutboundIntercept
{
    public long InterceptId { get; set; }
    public long OutboundId { get; set; }
    /// <summary>cancel / address_change / hold / release</summary>
    public string Type { get; set; } = string.Empty;
    public string? PayloadJson { get; set; }
    /// <summary>applied / rejected</summary>
    public string Status { get; set; } = "applied";
    public long OperatorId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>CB-15 补货建议：按销量 / 安全库存 / 在途生成，可一键转调拨。</summary>
public class WmsReplenishmentSuggestion
{
    public long SuggestionId { get; set; }
    public string SuggestionNo { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public long SourceWarehouseId { get; set; }
    public long TargetWarehouseId { get; set; }
    public decimal AvgDailySales { get; set; }
    public int LeadTimeDays { get; set; }
    public decimal SafetyStock { get; set; }
    public decimal AvailableQty { get; set; }
    public decimal InTransitQty { get; set; }
    public decimal SuggestedQty { get; set; }
    public string? ReasonJson { get; set; }
    /// <summary>draft / converted / ignored</summary>
    public string Status { get; set; } = "draft";
    public long? OwnerId { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid;
    public long? TransferId { get; set; }
    public DateTime GeneratedAt { get; set; }
}

/// <summary>
/// CB-29 跨境退货授权（RMA）：关联 OMS 售后单与原出库单，含海外仓本地退货地址与预约。
/// </summary>
public class WmsRma
{
    public long RmaId { get; set; }
    public string RmaNo { get; set; } = string.Empty;
    /// <summary>OMS 售后单号（AfterSaleNo），原单关联键</summary>
    public string? AfterSaleNo { get; set; }
    public string? PlatformOrderNo { get; set; }
    public string? OriginalOutboundCode { get; set; }
    public long WarehouseId { get; set; }
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? SkuCode { get; set; }
    public decimal Quantity { get; set; }
    public string Reason { get; set; } = string.Empty;
    /// <summary>海外仓本地退货地址</summary>
    public string? ReturnAddress { get; set; }
    public string? ReturnCountryCode { get; set; }
    /// <summary>estimated / appointed / shipped / receiving / received / closed</summary>
    public string Status { get; set; } = "estimated";
    public DateTime? AppointmentAt { get; set; }
    public string? Carrier { get; set; }
    public string? ReturnTrackingNo { get; set; }
    /// <summary>退货入库生成的入库单（复用 InboundService）</summary>
    public string? InboundCode { get; set; }
    public long? InboundId { get; set; }
    // FIX-08 逆向跨境退货：四类退货模型 + 进口报关 + 退税/免税处理 + 返修再入境
    /// <summary>退货方式：local_return(本地退货) / refund_only(仅退款) / reexport(退运出境) / repair_return(返修再入境)</summary>
    public string ReturnMode { get; set; } = "local_return";
    /// <summary>税务处理：none(不计退税) / refund(退税) / exempt(免税) / domestic(转内销)</summary>
    public string TaxHandling { get; set; } = "none";
    /// <summary>申报价值（退货进口报关使用）</summary>
    public decimal? DeclaredValue { get; set; }
    /// <summary>申报币种</summary>
    public string? Currency { get; set; }
    /// <summary>退货商品 HS Code</summary>
    public string? HsCode { get; set; }
    /// <summary>监管方式：9610 / 9710 / 9810 / 1210；退运常用 9610</summary>
    public string CustomsRegime { get; set; } = "9610";
    /// <summary>关联的进口报关单 DocId（退货进口报关单据，draft）</summary>
    public long? ImportCustomsDocId { get; set; }
    /// <summary>返修后再出境的单号（repair_return 使用）</summary>
    public string? RepairOutboundCode { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}

/// <summary>CB-32 OMS 售后联动回执：按 AfterSaleNo 幂等，记录库存调整方向与数量。</summary>
public class WmsAfterSaleSync
{
    public long SyncId { get; set; }
    public string AfterSaleNo { get; set; } = string.Empty;
    /// <summary>refund / return / exchange / supplement</summary>
    public string AfterSaleType { get; set; } = string.Empty;
    public string? SkuCode { get; set; }
    public long? PlmProductId { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>库存调整方向：in（退货回补）/ out（补发换货扣减）/ none（纯退款）</summary>
    public string Direction { get; set; } = "none";
    public decimal? AdjustedQty { get; set; }
    public string Status { get; set; } = "applied";
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
}

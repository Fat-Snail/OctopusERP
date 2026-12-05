using System.Data;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;

namespace OctopusWMS.Api.Persistence;

public static class WmsDbSeeder
{
    public static void Seed(WmsDbContext db)
    {
        // ADR-007：列级自愈必须在早退之前执行，存量库也要补齐新列。
        EnsureSchema(db);
        // 基础种子只在新库执行一次，且必须单独落库：它带固定业务 ID，与新种子自增主键同批保存会撞 EF IdentityMap。
        if (!db.SyncUsers.Any())
        {
            SeedBaseline(db);
            db.SaveChanges();
        }
        // 存量库升级：把旧版自造商品标识就地迁移为真实 PLM 主数据引用（保留主键，避免关联断裂）。
        MigrateLegacyDemoProductRefs(db);
        db.SaveChanges();
        // 演示数据按唯一键幂等补种，存量库重启后也能看到各栏目案例。
        SeedCrossBorderDemo(db);
        db.SaveChanges();
        // E2E-DEMO：PLM→OMS→WMS→FIN 端到端履约链 + 库存状态多样化（与 OMS/FIN 共享契约）。
        SeedLinkedScenarioDemo(db);
        db.SaveChanges();
    }

    /// <summary>
    /// 存量库升级：旧演示数据用自造商品名（智能手表/充电宝）配 PLM 4/5，与主数据不符。
    /// 按旧业务键定位、就地更新为 DemoPlmCatalog 契约值；保留主键避免流水账/ASN 关联断裂；重复执行无操作。
    /// </summary>
    private static void MigrateLegacyDemoProductRefs(WmsDbContext db)
    {
        var tshirt = DemoPlmCatalog.Tshirt;
        var dress = DemoPlmCatalog.Dress;

        var oldWatch = db.Inventories.FirstOrDefault(x => x.ProductCode == "SKU-WATCH-S2");
        if (oldWatch != null)
        {
            oldWatch.ProductCode = tshirt.SkuCode;
            oldWatch.ProductName = tshirt.ProductName;
            oldWatch.PlmProductId = tshirt.ProductId;
            oldWatch.Spec = "红色 M 码";
            oldWatch.Unit = "件";
        }
        var oldPower = db.Inventories.FirstOrDefault(x => x.ProductCode == "SKU-POWERBANK-01");
        if (oldPower != null)
        {
            oldPower.ProductCode = dress.SkuCode;
            oldPower.ProductName = dress.ProductName;
            oldPower.PlmProductId = dress.ProductId;
            oldPower.Spec = "白色 S 码";
            oldPower.Unit = "件";
        }

        var customs4 = db.CustomsProducts.FirstOrDefault(x => x.PlmProductId == tshirt.ProductId);
        if (customs4 != null)
        {
            customs4.ProductName = tshirt.ProductName; customs4.HsCode = tshirt.HsCode;
            customs4.DeclareNameZh = tshirt.DeclareNameZh; customs4.DeclareNameEn = tshirt.DeclareNameEn;
            customs4.Material = tshirt.Material; customs4.Usage = tshirt.Usage;
            customs4.DeclareValue = tshirt.DeclareValue; customs4.GrossWeight = tshirt.GrossWeight;
            customs4.NetWeight = tshirt.NetWeight; customs4.Length = tshirt.Length;
            customs4.Width = tshirt.Width; customs4.Height = tshirt.Height;
            customs4.BatteryFlag = false; customs4.HazardousFlag = false;
            customs4.CertificationJson = tshirt.CertificationJson;
        }
        var customs5 = db.CustomsProducts.FirstOrDefault(x => x.PlmProductId == dress.ProductId);
        if (customs5 != null)
        {
            customs5.ProductName = dress.ProductName; customs5.HsCode = dress.HsCode;
            customs5.DeclareNameZh = dress.DeclareNameZh; customs5.DeclareNameEn = dress.DeclareNameEn;
            customs5.Material = dress.Material; customs5.Usage = dress.Usage;
            customs5.DeclareValue = dress.DeclareValue; customs5.GrossWeight = dress.GrossWeight;
            customs5.NetWeight = dress.NetWeight; customs5.Length = dress.Length;
            customs5.Width = dress.Width; customs5.Height = dress.Height;
            customs5.BatteryFlag = false; customs5.HazardousFlag = false;
            customs5.CertificationJson = dress.CertificationJson;
        }

        var mapWatch = db.SkuMappings.FirstOrDefault(x => x.PlatformSku == "ASIN-WATCH-S2");
        if (mapWatch != null)
        {
            mapWatch.PlatformSku = $"ASIN-{tshirt.SkuCode}"; mapWatch.Asin = "B0DETSRED";
            mapWatch.Msku = $"MSKU-{tshirt.SkuCode}"; mapWatch.Sku = tshirt.SkuCode;
        }
        var mapPower = db.SkuMappings.FirstOrDefault(x => x.PlatformSku == "SHOPIFY-PB-20K");
        if (mapPower != null)
        {
            mapPower.PlatformSku = $"SHOPIFY-{dress.SkuCode}"; mapPower.Sku = dress.SkuCode;
        }

        foreach (var item in db.HeadwayItems.Where(x => x.ProductName == "便携充电宝"))
            item.ProductName = dress.ProductName;
        foreach (var item in db.AsnItems.Where(x => x.ProductName == "便携充电宝"))
        {
            item.ProductName = dress.ProductName;
            item.ProductCode = dress.SkuCode;
        }
        foreach (var row in db.BondedLedgers.Where(x => x.ProductName == "便携充电宝" || x.ProductName == "智能手表 S2"))
            row.ProductName = row.PlmProductId == tshirt.ProductId ? tshirt.ProductName : dress.ProductName;
    }

    /// <summary>新库基准种子：原有业务数据，保持不依赖演示数据。</summary>
    private static void SeedBaseline(WmsDbContext db)
    {
        db.SyncUsers.AddRange(
            new WmsSyncUser { Id = 1, UmcUserId = 1, UserName = "admin", NickName = "超级管理员", Email = "admin@octopus.com", Status = 1, LastSyncAt = DateTime.UtcNow },
            new WmsSyncUser { Id = 2, UmcUserId = 2, UserName = "zhangsan", NickName = "张三", Email = "zhangsan@octopus.com", Status = 1, LastSyncAt = DateTime.UtcNow },
            new WmsSyncUser { Id = 3, UmcUserId = 3, UserName = "lisi", NickName = "李四", Email = "lisi@octopus.com", Status = 1, LastSyncAt = DateTime.UtcNow }
        );

        db.Warehouses.AddRange(
            new WmsWarehouse { WarehouseId = 1, WarehouseCode = "WH-001", WarehouseName = "华南主仓", Address = "广东省深圳市宝安区工业路1号", Manager = "张三", Phone = "13800138001", Status = "active", Remark = "主要存储成品", CreatedAt = DateTime.UtcNow },
            new WmsWarehouse { WarehouseId = 2, WarehouseCode = "WH-002", WarehouseName = "华东备货仓", Address = "上海市嘉定区仓储路2号", Manager = "李四", Phone = "13800138002", Status = "active", Remark = "备货仓库", CreatedAt = DateTime.UtcNow },
            new WmsWarehouse { WarehouseId = 3, WarehouseCode = "WH-003", WarehouseName = "原材料仓", Address = "广东省深圳市宝安区材料路3号", Manager = "admin", Phone = "13800138000", Status = "active", Remark = "存储原材料", CreatedAt = DateTime.UtcNow },
            // CB-01：跨境仓种子（美国海外仓 + 保税仓），用于演示仓域筛选与后续履约路由
            new WmsWarehouse { WarehouseId = 4, WarehouseCode = "WH-US01", WarehouseName = "美西海外仓", Address = "California, USA", Manager = "admin", Phone = "13800138000", Status = "active", Remark = "跨境 B2C 直发", CreatedAt = DateTime.UtcNow, WarehouseType = "overseas", CountryCode = "US", CurrencyCode = "USD", TimeZone = "America/Los_Angeles", CustomsRegime = "9610", VatNo = "US-EIN-001" },
            new WmsWarehouse { WarehouseId = 5, WarehouseCode = "WH-CN-BOND", WarehouseName = "深圳保税仓", Address = "广东省深圳市福田区保税区", Manager = "admin", Phone = "13800138000", Status = "active", Remark = "1210 保税跨境电商", CreatedAt = DateTime.UtcNow, WarehouseType = "bonded", CountryCode = "CN", CurrencyCode = "CNY", TimeZone = "Asia/Shanghai", CustomsRegime = "1210", EoriNo = "CN-EORI-001" }
        );

        db.Locations.AddRange(
            new WmsLocation { LocationId = 1, WarehouseId = 1, LocationCode = "A-01-01", Zone = "A区", Aisle = "01", Shelf = "01", Capacity = 1000, Status = "available" },
            new WmsLocation { LocationId = 2, WarehouseId = 1, LocationCode = "A-01-02", Zone = "A区", Aisle = "01", Shelf = "02", Capacity = 1000, Status = "available" },
            new WmsLocation { LocationId = 3, WarehouseId = 1, LocationCode = "B-01-01", Zone = "B区", Aisle = "01", Shelf = "01", Capacity = 2000, Status = "available" },
            new WmsLocation { LocationId = 4, WarehouseId = 2, LocationCode = "A-01-01", Zone = "A区", Aisle = "01", Shelf = "01", Capacity = 500, Status = "available" },
            new WmsLocation { LocationId = 5, WarehouseId = 3, LocationCode = "R-01-01", Zone = "原料区", Aisle = "01", Shelf = "01", Capacity = 5000, Status = "available" }
        );

        var now = DateTime.UtcNow;

        db.Inventories.AddRange(
            new WmsInventory { InventoryId = 1, WarehouseId = 1, LocationId = 1, PlmProductId = 1, ProductName = "iPhone 15 Pro", ProductCode = "SKU-IPHONE15PRO-001", Spec = "256GB 钛金色", Unit = "台", Quantity = 500, LockedQuantity = 100, SafetyStock = 50, UpdatedAt = now },
            new WmsInventory { InventoryId = 2, WarehouseId = 1, LocationId = 2, PlmProductId = 2, ProductName = "小米 14", ProductCode = "SKU-MI14-001", Spec = "256GB 黑色", Unit = "台", Quantity = 800, LockedQuantity = 200, SafetyStock = 100, UpdatedAt = now },
            new WmsInventory { InventoryId = 3, WarehouseId = 2, LocationId = 4, PlmProductId = 1, ProductName = "iPhone 15 Pro", ProductCode = "SKU-IPHONE15PRO-001", Spec = "128GB 黑色", Unit = "台", Quantity = 200, LockedQuantity = 0, SafetyStock = 30, UpdatedAt = now },
            new WmsInventory { InventoryId = 4, WarehouseId = 3, LocationId = 5, PlmProductId = null, ProductName = "铝合金外壳", ProductCode = "MAT-ALU-001", Spec = "6061-T6", Unit = "kg", Quantity = 10000, LockedQuantity = 2000, SafetyStock = 1000, UpdatedAt = now }
        );

        db.InboundOrders.AddRange(
            new WmsInboundOrder { InboundId = 1, InboundCode = "IN-2024-0001", InboundType = "purchase", WarehouseId = 1, MesPurchaseOrderId = 1, Status = "completed", Supplier = "示例供应商1", CreatedBy = 2, CreatedAt = now.AddDays(-10), ReceivedAt = now.AddDays(-8) },
            new WmsInboundOrder { InboundId = 2, InboundCode = "IN-2024-0002", InboundType = "purchase", WarehouseId = 1, MesPurchaseOrderId = 2, Status = "receiving", Supplier = "示例供应商2", CreatedBy = 2, CreatedAt = now.AddDays(-3) },
            new WmsInboundOrder { InboundId = 3, InboundCode = "IN-2024-0003", InboundType = "return", WarehouseId = 2, Status = "pending", Remark = "客户退货", CreatedBy = 3, CreatedAt = now.AddDays(-1) }
        );

        db.InboundItems.AddRange(
            new WmsInboundItem { ItemId = 1, InboundId = 1, PlmProductId = 1, ProductName = "iPhone 15 Pro", Spec = "256GB 钛金色", Unit = "台", ExpectedQty = 600, ReceivedQty = 600, LocationId = 1 },
            new WmsInboundItem { ItemId = 2, InboundId = 2, PlmProductId = 2, ProductName = "小米 14", Spec = "256GB 黑色", Unit = "台", ExpectedQty = 1000, ReceivedQty = 500, LocationId = 2 },
            new WmsInboundItem { ItemId = 3, InboundId = 3, PlmProductId = 1, ProductName = "iPhone 15 Pro", Spec = "128GB 黑色", Unit = "台", ExpectedQty = 50, ReceivedQty = 0, LocationId = null }
        );

        db.OutboundOrders.AddRange(
            new WmsOutboundOrder { OutboundId = 1, OutboundCode = "OUT-2024-0001", OutboundType = "sales", WarehouseId = 1, CrmContractId = 1, Status = "shipped", Recipient = "示例客户1", ShipAddress = "示例省示例市示例区", CreatedBy = 2, CreatedAt = now.AddDays(-7), ShippedAt = now.AddDays(-5) },
            new WmsOutboundOrder { OutboundId = 2, OutboundCode = "OUT-2024-0002", OutboundType = "sales", WarehouseId = 1, CrmContractId = 2, Status = "pending", Recipient = "示例客户2", ShipAddress = "示例省示例市示例区", CreatedBy = 3, CreatedAt = now.AddDays(-2) }
        );

        db.OutboundItems.AddRange(
            new WmsOutboundItem { ItemId = 1, OutboundId = 1, PlmProductId = 1, ProductName = "iPhone 15 Pro", Spec = "256GB 钛金色", Unit = "台", RequestedQty = 100, ShippedQty = 100, LocationId = 1 },
            new WmsOutboundItem { ItemId = 2, OutboundId = 2, PlmProductId = 2, ProductName = "小米 14", Spec = "256GB 黑色", Unit = "台", RequestedQty = 200, ShippedQty = 0, LocationId = 2 }
        );

        db.Stocktakes.AddRange(
            new WmsStocktake { StocktakeId = 1, StocktakeCode = "ST-2024-0001", WarehouseId = 1, Status = "completed", CreatedBy = 1, CreatedAt = now.AddDays(-30), CompletedAt = now.AddDays(-28) },
            new WmsStocktake { StocktakeId = 2, StocktakeCode = "ST-2024-0002", WarehouseId = 1, Status = "in_progress", CreatedBy = 1, CreatedAt = now.AddDays(-1) }
        );

        db.StocktakeItems.AddRange(
            new WmsStocktakeItem { ItemId = 1, StocktakeId = 1, PlmProductId = 1, ProductName = "iPhone 15 Pro", Spec = "256GB 钛金色", Unit = "台", BookQty = 500, ActualQty = 498, DiffQty = -2 },
            new WmsStocktakeItem { ItemId = 2, StocktakeId = 1, PlmProductId = 2, ProductName = "小米 14", Spec = "256GB 黑色", Unit = "台", BookQty = 800, ActualQty = 800, DiffQty = 0 },
            new WmsStocktakeItem { ItemId = 3, StocktakeId = 2, PlmProductId = 1, ProductName = "iPhone 15 Pro", Spec = "256GB 钛金色", Unit = "台", BookQty = 500, ActualQty = 0, DiffQty = 0 }
        );

        // P11：货主（默认货主 + 一家代发）
        db.Owners.AddRange(
            new WmsOwner { OwnerId = 1, OwnerCode = "OWN-SELF", OwnerName = "自营业务", Contact = "admin", Phone = "13800138000", Status = "active", CreatedAt = now },
            new WmsOwner { OwnerId = 2, OwnerCode = "OWN-3PL01", OwnerName = "深圳代发客户A", Contact = "王经理", Phone = "13800138888", Status = "active", CreatedAt = now }
        );

        // P11：库区（华南主仓 5 类 + 备货仓 2 类）
        db.Zones.AddRange(
            new WmsZone { ZoneId = 1, WarehouseId = 1, ZoneCode = "PICK", ZoneName = "拣货区", ZoneType = "picking", Status = "active" },
            new WmsZone { ZoneId = 2, WarehouseId = 1, ZoneCode = "STORAGE", ZoneName = "存储区", ZoneType = "storage", Status = "active" },
            new WmsZone { ZoneId = 3, WarehouseId = 1, ZoneCode = "RETURNS", ZoneName = "退货区", ZoneType = "returns", Status = "active" },
            new WmsZone { ZoneId = 4, WarehouseId = 1, ZoneCode = "QC", ZoneName = "质检区", ZoneType = "qc", Status = "active" },
            new WmsZone { ZoneId = 5, WarehouseId = 1, ZoneCode = "DEFECT", ZoneName = "不良品区", ZoneType = "defect", Status = "active" },
            new WmsZone { ZoneId = 6, WarehouseId = 2, ZoneCode = "PICK", ZoneName = "拣货区", ZoneType = "picking", Status = "active" },
            new WmsZone { ZoneId = 7, WarehouseId = 2, ZoneCode = "STORAGE", ZoneName = "存储区", ZoneType = "storage", Status = "active" }
        );

        // P11：批次（含有效期，FEFO 出库依据）
        db.Batches.AddRange(
            new WmsBatch { BatchId = 1, BatchNo = "BATCH-IPH-202604", PlmProductId = 1, ProductName = "iPhone 15 Pro", ProductionDate = now.AddDays(-90), ExpireDate = now.AddDays(640), QcStatus = "passed", CreatedAt = now.AddDays(-90) },
            new WmsBatch { BatchNo = "BATCH-IPH-202602", BatchId = 2, PlmProductId = 1, ProductName = "iPhone 15 Pro", ProductionDate = now.AddDays(-180), ExpireDate = now.AddDays(550), QcStatus = "passed", CreatedAt = now.AddDays(-180) },
            new WmsBatch { BatchId = 3, BatchNo = "BATCH-MI14-202605", PlmProductId = 2, ProductName = "小米 14", ProductionDate = now.AddDays(-60), ExpireDate = now.AddDays(670), QcStatus = "passed", CreatedAt = now.AddDays(-60) }
        );

        // CB-02：商品跨境档案（PLM 商品 1/2 建档，商品 3 无档案用于验证拦截）
        if (!db.CustomsProducts.Any())
        {
            db.CustomsProducts.AddRange(
                new WmsCustomsProduct
                {
                    PlmProductId = 1, ProductName = "iPhone 15 Pro", HsCode = "8517130000",
                    DeclareNameZh = "智能手机", DeclareNameEn = "Smartphone", Material = "金属/玻璃",
                    Usage = "移动通信", OriginCountry = "CN", DeclareValue = 5000m,
                    GrossWeight = 0.25m, NetWeight = 0.2m, Length = 15m, Width = 7m, Height = 0.8m,
                    BatteryFlag = true, HazardousFlag = true,
                    CertificationJson = "{\"CE\":true,\"FCC\":true}", UpdatedAt = now,
                },
                new WmsCustomsProduct
                {
                    PlmProductId = 2, ProductName = "小米 14", HsCode = "8517130000",
                    DeclareNameZh = "智能手机", DeclareNameEn = "Smartphone", Material = "金属/玻璃",
                    Usage = "移动通信", OriginCountry = "CN", DeclareValue = 3000m,
                    GrossWeight = 0.22m, NetWeight = 0.18m, Length = 15m, Width = 7m, Height = 0.8m,
                    BatteryFlag = true, HazardousFlag = true, UpdatedAt = now,
                }
            );
        }

        // CB-03：平台 SKU 映射（同一本库 SKU 绑多平台 + 套装示例）
        if (!db.SkuMappings.Any())
        {
            db.SkuMappings.AddRange(
                new WmsSkuMapping { Platform = "AMAZON", ShopId = "", PlatformSku = "ASIN-B0CQ-TEST1", Asin = "B0CQTEST1", Msku = "MSKU-IPH-256", Fnsku = "FNSKU-001", Sku = "SKU-IPHONE15PRO-001", BarcodeType = "FNSKU", Barcode = "X001234567", BundleQty = 1, UpdatedAt = now },
                new WmsSkuMapping { Platform = "SHOPIFY", ShopId = "", PlatformSku = "SHOPIFY-IPH-256", Sku = "SKU-IPHONE15PRO-001", BarcodeType = "EAN13", Barcode = "6901234567890", BundleQty = 1, UpdatedAt = now },
                new WmsSkuMapping { Platform = "AMAZON", ShopId = "", PlatformSku = "ASIN-BUNDLE-2", Asin = "B0CQBUNDLE", Sku = "SKU-IPHONE15PRO-001", BarcodeType = "FNSKU", Barcode = "X009999999", BundleQty = 2, UpdatedAt = now }
            );
        }

        // CB-07：头程运输单种子（海运在途 + 空运已到货）
        if (!db.HeadwayShipments.Any())
        {
            db.HeadwayShipments.AddRange(
                new WmsHeadwayShipment
                {
                    ShipmentId = 1,
                    ShipmentNo = "HW-DEMO-0001", TransportMode = "sea", OriginWarehouseId = 1, DestinationWarehouseId = 4,
                    Carrier = "SIM-Ocean", VesselOrFlight = "SIM-VOYAGE-01", BlNo = "BL-SIM-001", PackingListNo = "PL-SIM-001",
                    PackageCount = 120, GrossWeight = 2400m, DepartureAt = now.AddDays(-3), Eta = now.AddDays(7),
                    Status = "in_transit", Remark = "美西海外仓补货", CreatedAt = now.AddDays(-5),
                    Items = new List<WmsHeadwayItem>
                    {
                        new() { PlmProductId = 1, ProductName = "iPhone 15 Pro", Quantity = 500, PackageCount = 80 },
                        new() { PlmProductId = 2, ProductName = "小米 14", Quantity = 300, PackageCount = 40 },
                    },
                },
                new WmsHeadwayShipment
                {
                    ShipmentId = 2,
                    ShipmentNo = "HW-DEMO-0002", TransportMode = "air", OriginWarehouseId = 1, DestinationWarehouseId = 5,
                    Carrier = "SIM-Air", VesselOrFlight = "SIM-FLIGHT-02", BlNo = "AWB-SIM-002", PackingListNo = "PL-SIM-002",
                    PackageCount = 10, GrossWeight = 95m, DepartureAt = now.AddDays(-10), Eta = now.AddDays(-9),
                    Status = "arrived", Remark = "保税仓首批入区", CreatedAt = now.AddDays(-12),
                    Items = new List<WmsHeadwayItem>
                    {
                        new() { PlmProductId = 1, ProductName = "iPhone 15 Pro", Quantity = 100, PackageCount = 10 },
                    },
                }
            );
        }

        // CB-10：ASN 预约到货（一票空运已到港待收、一票海运在途预约）
        if (!db.Asns.Any())
        {
            db.Asns.AddRange(
                new WmsAsn
                {
                    AsnId = 1,
                    AsnNo = "ASN-DEMO-0001", HeadwayShipmentId = 2, WarehouseId = 5, StockType = "bonded",
                    ExpectedArrivalAt = now.AddDays(-9), Status = "arrived", Remark = "保税仓首批入区", CreatedAt = now.AddDays(-10),
                    Items = new List<WmsAsnItem>
                    {
                        new() { ItemId = 9001, PlmProductId = 1, ProductName = "iPhone 15 Pro", ProductCode = "SKU-IPHONE15PRO-001", ExpectedQty = 100 },
                    },
                },
                new WmsAsn
                {
                    AsnId = 2,
                    AsnNo = "ASN-DEMO-0002", HeadwayShipmentId = 1, WarehouseId = 4, StockType = "duty_paid",
                    ExpectedArrivalAt = now.AddDays(7), Status = "scheduled", Remark = "美西海外仓补货", CreatedAt = now.AddDays(-2),
                    Items = new List<WmsAsnItem>
                    {
                        new() { PlmProductId = 1, ProductName = "iPhone 15 Pro", ProductCode = "SKU-IPHONE15PRO-001", ExpectedQty = 500 },
                        new() { PlmProductId = 2, ProductName = "小米 14", ProductCode = "SKU-MI14-001", ExpectedQty = 300 },
                    },
                }
            );
        }

    }

    /// <summary>
    /// CB-DEMO：各栏目案例数据的幂等补种。
    /// 必须在 Seed 的早退之前执行，保证存量库重启后也能看到案例；每项按唯一业务键判断，重复执行不重复插入。
    /// 演示仓号独立（WH-DE01 / WH-CN-NINGBO），商品引用 PLM 真实主数据（见 DemoPlmCatalog），
    /// 不触碰 PLM 1/2 的库存汇总断言。跨系统引用一律按业务键 SkuCode 从契约表取，不自造商品名。
    /// </summary>
    private static void SeedCrossBorderDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        var tshirt = DemoPlmCatalog.Tshirt;      // PLM 4：纯棉圆领 T 恤 / TS-RED-M
        var dress = DemoPlmCatalog.Dress;        // PLM 5：法式碎花连衣裙 / DR-WHT-S

        // 栏目：仓库管理 / 跨境库存总览 —— 欧洲海外仓 + 宁波保税仓
        // 主键一律交给数据库自增：存量库可能已占用 6/7，硬编码会撞主键并让整批种子回滚。
        var deWarehouse = db.Warehouses.FirstOrDefault(x => x.WarehouseCode == "WH-DE01");
        if (deWarehouse == null)
        {
            deWarehouse = new WmsWarehouse
            {
                WarehouseCode = "WH-DE01", WarehouseName = "德国海外仓", Address = "Düsseldorf, Germany",
                Manager = "admin", Phone = "13800138000", Status = "active", Remark = "欧盟 B2C 海外仓（演示）", CreatedAt = now,
                WarehouseType = "overseas", CountryCode = "DE", CurrencyCode = "EUR", TimeZone = "Europe/Berlin",
                CustomsRegime = "9610", VatNo = "DE-VAT-DEMO01",
            };
            db.Warehouses.Add(deWarehouse);
        }
        var bondedWarehouse = db.Warehouses.FirstOrDefault(x => x.WarehouseCode == "WH-CN-NINGBO");
        if (bondedWarehouse == null)
        {
            bondedWarehouse = new WmsWarehouse
            {
                WarehouseCode = "WH-CN-NINGBO", WarehouseName = "宁波保税仓", Address = "浙江省宁波市保税区",
                Manager = "admin", Phone = "13800138000", Status = "active", Remark = "1210 保税备货（演示）", CreatedAt = now,
                WarehouseType = "bonded", CountryCode = "CN", CurrencyCode = "CNY", TimeZone = "Asia/Shanghai",
                CustomsRegime = "1210", EoriNo = "CN-EORI-DEMO07",
            };
            db.Warehouses.Add(bondedWarehouse);
        }
        db.SaveChanges(); // 先拿到真实 WarehouseId，供库存/头程/ASN 引用

        // 栏目：库存查询 / 跨境库存总览 —— 完税 + 保税两类库存各一条（主键自增，仓库引用真实 ID）
        var tshirtInventory = db.Inventories.FirstOrDefault(x => x.ProductCode == tshirt.SkuCode);
        if (tshirtInventory == null)
        {
            tshirtInventory = new WmsInventory
            {
                WarehouseId = deWarehouse.WarehouseId, PlmProductId = tshirt.ProductId, ProductName = tshirt.ProductName,
                ProductCode = tshirt.SkuCode, Spec = "红色 M 码", Unit = "件", StockType = "duty_paid",
                Quantity = 320, LockedQuantity = 20, SafetyStock = 50, UpdatedAt = now,
            };
            db.Inventories.Add(tshirtInventory);
        }
        var dressInventory = db.Inventories.FirstOrDefault(x => x.ProductCode == dress.SkuCode);
        if (dressInventory == null)
        {
            dressInventory = new WmsInventory
            {
                WarehouseId = bondedWarehouse.WarehouseId, PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                ProductCode = dress.SkuCode, Spec = "白色 S 码", Unit = "件", StockType = "bonded",
                Quantity = 200, LockedQuantity = 0, SafetyStock = 30, UpdatedAt = now,
            };
            db.Inventories.Add(dressInventory);
        }

        // 栏目：商品跨境档案 —— PLM 4/5 建档，要素与_PLM 主数据一致（见 DemoPlmCatalog）；PLM 3 刻意不建档做拦截演示
        if (!db.CustomsProducts.Any(x => x.PlmProductId == tshirt.ProductId))
            db.CustomsProducts.Add(new WmsCustomsProduct
            {
                PlmProductId = tshirt.ProductId, ProductName = tshirt.ProductName, HsCode = tshirt.HsCode,
                DeclareNameZh = tshirt.DeclareNameZh, DeclareNameEn = tshirt.DeclareNameEn, Material = tshirt.Material,
                Usage = tshirt.Usage, OriginCountry = "CN", DeclareValue = tshirt.DeclareValue,
                GrossWeight = tshirt.GrossWeight, NetWeight = tshirt.NetWeight, Length = tshirt.Length,
                Width = tshirt.Width, Height = tshirt.Height,
                BatteryFlag = false, HazardousFlag = false,
                CertificationJson = tshirt.CertificationJson, UpdatedAt = now,
            });
        if (!db.CustomsProducts.Any(x => x.PlmProductId == dress.ProductId))
            db.CustomsProducts.Add(new WmsCustomsProduct
            {
                PlmProductId = dress.ProductId, ProductName = dress.ProductName, HsCode = dress.HsCode,
                DeclareNameZh = dress.DeclareNameZh, DeclareNameEn = dress.DeclareNameEn, Material = dress.Material,
                Usage = dress.Usage, OriginCountry = "CN", DeclareValue = dress.DeclareValue,
                GrossWeight = dress.GrossWeight, NetWeight = dress.NetWeight, Length = dress.Length,
                Width = dress.Width, Height = dress.Height,
                BatteryFlag = false, HazardousFlag = false,
                CertificationJson = dress.CertificationJson, UpdatedAt = now,
            });

        // 栏目：平台 SKU 映射 —— 平台 SKU 锚定 PLM SkuCode（跨系统引用按业务键，不自造编码）
        if (!db.SkuMappings.Any(x => x.PlatformSku == $"ASIN-{tshirt.SkuCode}"))
            db.SkuMappings.Add(new WmsSkuMapping
            {
                Platform = "AMAZON", ShopId = "DE-STORE", PlatformSku = $"ASIN-{tshirt.SkuCode}", Asin = "B0DETSRED",
                Msku = $"MSKU-{tshirt.SkuCode}", Fnsku = "FNSKU-TSRED01", Sku = tshirt.SkuCode,
                BarcodeType = "FNSKU", Barcode = "X002022001", BundleQty = 1, UpdatedAt = now,
            });
        if (!db.SkuMappings.Any(x => x.PlatformSku == $"SHOPIFY-{dress.SkuCode}"))
            db.SkuMappings.Add(new WmsSkuMapping
            {
                Platform = "SHOPIFY", ShopId = "EU-SHOP", PlatformSku = $"SHOPIFY-{dress.SkuCode}",
                Sku = dress.SkuCode, BarcodeType = "EAN13", Barcode = "6902222222222",
                BundleQty = 1, UpdatedAt = now,
            });

        // 栏目：头程运输单 —— 中欧班列在途（为跨境库存总览提供在途案例）
        var headway = db.HeadwayShipments.FirstOrDefault(x => x.ShipmentNo == "HW-DEMO-0003");
        if (headway == null)
        {
            headway = new WmsHeadwayShipment
            {
                ShipmentNo = "HW-DEMO-0003", TransportMode = "rail",
                OriginWarehouseId = 2, DestinationWarehouseId = bondedWarehouse.WarehouseId,
                Carrier = "SIM-Rail", VesselOrFlight = "SIM-RAIL-03",
                BlNo = "RB-SIM-003", PackingListNo = "PL-SIM-003", PackageCount = 30, GrossWeight = 620m,
                DepartureAt = now.AddDays(-2), Eta = now.AddDays(12), Status = "in_transit",
                Remark = "中欧班列保税补货（演示）", CreatedAt = now.AddDays(-4),
                Items = new List<WmsHeadwayItem>
                {
                    new() { PlmProductId = dress.ProductId, ProductName = dress.ProductName, Quantity = 150, PackageCount = 30 },
                },
            };
            db.HeadwayShipments.Add(headway);
        }

        // 栏目：ASN 预约到货 —— 在途预约 + 带差异的已到港单（自包含，不依赖基础 ASN）
        var asnScheduled = db.Asns.FirstOrDefault(x => x.AsnNo == "ASN-DEMO-0003");
        if (asnScheduled == null)
        {
            asnScheduled = new WmsAsn
            {
                AsnNo = "ASN-DEMO-0003", HeadwayShipmentId = headway.ShipmentId,
                WarehouseId = bondedWarehouse.WarehouseId,
                StockType = "bonded", ExpectedArrivalAt = now.AddDays(12), Status = "scheduled",
                Remark = "中欧班列保税到货预约（演示）", CreatedAt = now.AddDays(-3),
                Items = new List<WmsAsnItem>
                {
                    new() { PlmProductId = dress.ProductId, ProductName = dress.ProductName, ProductCode = dress.SkuCode, ExpectedQty = 150 },
                },
            };
            db.Asns.Add(asnScheduled);
        }
        var asnReceiving = db.Asns.FirstOrDefault(x => x.AsnNo == "ASN-DEMO-0004");
        if (asnReceiving == null)
        {
            asnReceiving = new WmsAsn
            {
                AsnNo = "ASN-DEMO-0004", WarehouseId = bondedWarehouse.WarehouseId, StockType = "bonded",
                ExpectedArrivalAt = now.AddDays(-6), Status = "receiving",
                Remark = "保税到货短装待确认（演示）", CreatedAt = now.AddDays(-8),
                Items = new List<WmsAsnItem>
                {
                    new() { PlmProductId = dress.ProductId, ProductName = dress.ProductName, ProductCode = dress.SkuCode, ExpectedQty = 100, ReceivedQty = 98 },
                },
            };
            db.Asns.Add(asnReceiving);
        }
        db.SaveChanges(); // 拿到真实 InventoryId / ShipmentId / AsnId / AsnItemId 后再写关联单据

        // 栏目：ASN 差异收货 —— 短装 2 件待确认（引用本单真实 item ID）
        if (!db.ReceivingDiffs.Any(x => x.Reason == "承运商装卸短装（演示）"))
        {
            var diffItem = db.AsnItems.First(x => x.AsnId == asnReceiving.AsnId);
            db.ReceivingDiffs.Add(new WmsReceivingDiff
            {
                AsnId = asnReceiving.AsnId, AsnItemId = diffItem.ItemId, DiffType = "short", DiffQty = 2m,
                Reason = "承运商装卸短装（演示）", Status = "pending", CreatedAt = now.AddDays(-6),
            });
        }

        // 栏目：库存流水账 —— 保税 3 笔 + 完税 2 笔，余额与示例库存一致
        if (!db.BondedLedgers.Any(x => x.RefNo == "ASN-DEMO-0005"))
        {
            db.BondedLedgers.AddRange(
                new WmsBondedLedger
                {
                    WarehouseId = bondedWarehouse.WarehouseId, InventoryId = dressInventory.InventoryId, PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                    StockType = "bonded", CustomsRegime = "1210", ChangeType = "in", Quantity = 150m, BalanceAfter = 150m,
                    RefType = "ASN", RefNo = "ASN-DEMO-0005", OperatorId = 1, Remark = "保税首批入区（演示）", CreatedAt = now.AddDays(-6),
                },
                new WmsBondedLedger
                {
                    WarehouseId = bondedWarehouse.WarehouseId, InventoryId = dressInventory.InventoryId, PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                    StockType = "bonded", CustomsRegime = "1210", ChangeType = "transfer", Quantity = 80m, BalanceAfter = 230m,
                    RefType = "MOVE", RefNo = "MV-DEMO-0001", OperatorId = 1, Remark = "仓内移库转入（演示）", CreatedAt = now.AddDays(-4),
                },
                new WmsBondedLedger
                {
                    WarehouseId = bondedWarehouse.WarehouseId, InventoryId = dressInventory.InventoryId, PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                    StockType = "bonded", CustomsRegime = "1210", ChangeType = "out", Quantity = -30m, BalanceAfter = 200m,
                    RefType = "OUTBOUND", RefNo = "OUT-DEMO-0001", OperatorId = 2, Remark = "保税出库核销（演示）", CreatedAt = now.AddDays(-2),
                },
                new WmsBondedLedger
                {
                    WarehouseId = deWarehouse.WarehouseId, InventoryId = tshirtInventory.InventoryId, PlmProductId = tshirt.ProductId, ProductName = tshirt.ProductName,
                    StockType = "duty_paid", CustomsRegime = "9610", ChangeType = "in", Quantity = 400m, BalanceAfter = 400m,
                    RefType = "INBOUND", RefNo = "IN-DEMO-0001", OperatorId = 2, Remark = "海外仓首批到货（演示）", CreatedAt = now.AddDays(-7),
                },
                new WmsBondedLedger
                {
                    WarehouseId = deWarehouse.WarehouseId, InventoryId = tshirtInventory.InventoryId, PlmProductId = tshirt.ProductId, ProductName = tshirt.ProductName,
                    StockType = "duty_paid", CustomsRegime = "9610", ChangeType = "out", Quantity = -80m, BalanceAfter = 320m,
                    RefType = "OUTBOUND", RefNo = "OUT-DEMO-0002", OperatorId = 2, Remark = "渠道销售出库（演示）", CreatedAt = now.AddDays(-1),
                }
            );
        }

        // 栏目：履约路由规则 —— 美国订单优先海外仓、德国订单优先保税仓（权重/下限演示）
        if (!db.FulfillmentRules.Any(x => x.RuleName == "美国订单优先海外仓（演示）"))
        {
            db.FulfillmentRules.AddRange(
                new WmsFulfillmentRule
                {
                    RuleName = "美国订单优先海外仓（演示）", DestinationCountry = "US", WarehouseType = "overseas",
                    Priority = 100, WeightLeadTime = 50, WeightShippingCost = 30, WeightTax = 20, MinAvailableQty = 1,
                    IsActive = "1", Remark = "US 订单命中海外仓；时效优先", CreatedAt = now, UpdatedAt = now,
                },
                new WmsFulfillmentRule
                {
                    RuleName = "德国订单优先保税仓（演示）", DestinationCountry = "DE", WarehouseType = "bonded",
                    Priority = 100, WeightLeadTime = 30, WeightShippingCost = 20, WeightTax = 50, MinAvailableQty = 1,
                    IsActive = "1", Remark = "DE 订单命中保税仓；税费优先", CreatedAt = now, UpdatedAt = now,
                });
        }

        // 栏目：序列号 / 贴标换标 —— 按 SerialNo 与 LabelOrderNo 幂等
        if (!db.SerialNumbers.Any(x => x.SerialNo == "SN-DEMO-0001"))
            db.SerialNumbers.AddRange(
                new WmsSerialNumber
                {
                    SerialNo = "SN-DEMO-0001", PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                    ProductCode = dress.SkuCode, WarehouseId = bondedWarehouse.WarehouseId, StockType = "bonded",
                    BatchNo = "BATCH-DEMO-01", ExpiryDate = now.AddMonths(6), Status = "unlabeled",
                    CreatedAt = now, UpdatedAt = now,
                },
                new WmsSerialNumber
                {
                    SerialNo = "SN-DEMO-0002", PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                    ProductCode = dress.SkuCode, WarehouseId = bondedWarehouse.WarehouseId, StockType = "bonded",
                    BatchNo = "BATCH-DEMO-01", ExpiryDate = now.AddMonths(3), Status = "labeled",
                    Fnsku = "X002025DRESS", CreatedAt = now, UpdatedAt = now,
                });
        if (!db.LabelingOrders.Any(x => x.LabelOrderNo == "LB-DEMO-0001"))
            db.LabelingOrders.Add(new WmsLabelingOrder
            {
                LabelOrderNo = "LB-DEMO-0001", LabelType = "label", WarehouseId = bondedWarehouse.WarehouseId,
                PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                ToFnsku = "X002025DRESS", Quantity = 1, Status = "draft", CreatedAt = now,
            });

        // 栏目：装箱单 / 提单 —— 关联演示头程与 ASN，按箱号幂等
        if (!db.PackingLists.Any(x => x.PackingListNo == "PL-DEMO-0001"))
            db.PackingLists.Add(new WmsPackingList
            {
                PackingListNo = "PL-DEMO-0001", HeadwayShipmentId = headway?.ShipmentId,
                WarehouseId = bondedWarehouse.WarehouseId, ContainerNo = "CSNU-DEMO-0001",
                PackageCount = 2, GrossWeight = 620m, Volume = 3.6m,
                Remark = "中欧班列装箱演示", CreatedAt = now,
                Items = new List<WmsPackingItem>
                {
                    new() { BoxNo = "BOX-DEMO-01", PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                        ProductCode = dress.SkuCode, Quantity = 100, GrossWeight = 400m, NetWeight = 380m },
                    new() { BoxNo = "BOX-DEMO-02", PlmProductId = dress.ProductId, ProductName = dress.ProductName,
                        ProductCode = dress.SkuCode, Quantity = 50, GrossWeight = 220m, NetWeight = 205m },
                },
            });
        if (!db.BillOfLadings.Any(x => x.BlNo == "MBL-DEMO-0001"))
            db.BillOfLadings.Add(new WmsBillOfLading
            {
                BlNo = "MBL-DEMO-0001", BlType = "MBL", HeadwayShipmentId = headway?.ShipmentId,
                Carrier = "SIM-Rail", Shipper = "Ningbo Bonded Warehouse", Consignee = "Düsseldorf Hub",
                IssueAt = now.AddDays(-3), Status = "issued", Remark = "中欧班列提单演示", CreatedAt = now,
            });

        // 栏目：多币种汇率 / 双金额台账 —— 按 (基准币, 币种, 日期) 与 (RefType, RefNo, 币种) 幂等
        var rateDate = new DateTime(2026, 1, 1);
        foreach (var (currency, rate) in new[] { ("USD", 0.14m), ("EUR", 0.13m) })
        {
            if (!db.ExchangeRates.Any(x => x.BaseCurrency == "CNY" && x.CurrencyCode == currency && x.RateDate == rateDate))
                db.ExchangeRates.Add(new WmsExchangeRate
                {
                    BaseCurrency = "CNY", CurrencyCode = currency, RateDate = rateDate,
                    Rate = rate, Source = "SIM-FX（演示）", CreatedAt = now, UpdatedAt = now,
                });
        }
        if (!db.CurrencyAmounts.Any(x => x.RefType == "OUTBOUND" && x.RefNo == "OUT-DEMO-CB04" && x.CurrencyCode == "USD"))
            db.CurrencyAmounts.Add(new WmsCurrencyAmount
            {
                RefType = "OUTBOUND", RefNo = "OUT-DEMO-CB04", CurrencyCode = "USD",
                OriginalAmount = 100m, BaseCurrency = "CNY", BaseAmount = 100m / 0.14m,
                Rate = 0.14m, RateDate = rateDate, Status = "draft", CreatedAt = now,
            });

        // 栏目：国际面单 / 轨迹追踪 / 异常告警 —— 面单按 LabelNo 幂等，事件按 TrackingNo+Status 幂等
        var demoOutbound = db.OutboundOrders.FirstOrDefault(x => x.OutboundCode == "OUT-2024-0001")
            ?? db.OutboundOrders.FirstOrDefault(x => x.Status == "shipped");
        if (demoOutbound != null && !db.ShippingLabels.Any(x => x.LabelNo == "LBL-DEMO-0001"))
        {
            var demoLabel = new WmsShippingLabel
            {
                LabelNo = "LBL-DEMO-0001", OutboundId = demoOutbound.OutboundId,
                OutboundCode = demoOutbound.OutboundCode, TrackingNo = "SIM-DEMO-TRACK-0001",
                Carrier = "SIM-DHL", LabelUrl = "sim://label/LBL-DEMO-0001", CustomsDocsJson = "{}",
                DestinationCountry = "DE", Status = "in_transit", ShippedAt = now.AddDays(-2), CreatedAt = now.AddDays(-3),
            };
            db.ShippingLabels.Add(demoLabel);
            db.SaveChanges();
        }
        var label = db.ShippingLabels.FirstOrDefault(x => x.LabelNo == "LBL-DEMO-0001");
        if (label != null)
        {
            foreach (var (status, location, description, daysAgo) in new[]
            {
                ("picked_up", "宁波保税仓", "承运商揽收（演示）", 2d),
                ("in_transit", "法兰克福转运中心", "干线运输中（演示）", 1d),
                ("customs_clearance", "法兰克福海关", "进口清关中（演示）", 0.5d),
            })
            {
                if (db.TrackingEvents.Any(x => x.LabelId == label.LabelId && x.Status == status)) continue;
                db.TrackingEvents.Add(new WmsTrackingEvent
                {
                    LabelId = label.LabelId, TrackingNo = label.TrackingNo, Status = status,
                    Location = location, Description = description, RawJson = "{}",
                    EventAt = now.AddDays(-daysAgo), CreatedAt = now,
                });
            }
            if (!db.TrackingAlerts.Any(x => x.LabelId == label.LabelId && x.AlertType == "delay"))
                db.TrackingAlerts.Add(new WmsTrackingAlert
                {
                    LabelId = label.LabelId, TrackingNo = label.TrackingNo, AlertType = "delay",
                    Severity = "warning", Message = "清关超时预警，已联系承运商（演示）",
                    Status = "open", CreatedAt = now.AddHours(-6),
                });
        }

        // 栏目：清关单与异常 —— 按 ClearanceNo 幂等；异常按 (ClearanceId, ExceptionType) 幂等
        var clearance = db.Clearances.FirstOrDefault(x => x.ClearanceNo == "CLR-DEMO-0001");
        if (clearance is null)
        {
            clearance = new WmsCustomsClearance
            {
                ClearanceNo = "CLR-DEMO-0001", HeadwayShipmentId = headway?.ShipmentId,
                DestinationCountry = "DE", CustomsRegime = "1210", Status = "detained",
                Remark = "德国海关查验待处理（演示）", CreatedAt = now, UpdatedAt = now,
            };
            db.Clearances.Add(clearance);
            db.SaveChanges();
        }
        if (!db.ClearanceExceptions.Any(x => x.ClearanceId == clearance.ClearanceId && x.ExceptionType == "detained"))
            db.ClearanceExceptions.Add(new WmsClearanceException
            {
                ClearanceId = clearance.ClearanceId, ExceptionType = "detained",
                Description = "申报要素与实物不符，海关扣关待补充资料（演示）",
                Severity = "critical", Status = "open", CreatedAt = now.AddHours(-8),
            });

        // 栏目：禁限运规则 —— 按 RuleCode 幂等
        foreach (var (code, type, keyword, country, message) in new[]
        {
            ("BATTERY-ALL", "battery", (string?)null, (string?)null, "含电池商品禁止空运（演示规则）"),
            ("LIQUID-DE", "liquid", (string?)null, (string?)"DE", "液体类商品德国禁运（演示规则）"),
            ("BRAND-DEMO", "brand", (string?)"NIKE", (string?)null, "品牌侵权：NIKE（演示规则）"),
        })
        {
            if (!db.ComplianceRules.Any(x => x.RuleCode == code))
                db.ComplianceRules.Add(new WmsComplianceRule
                {
                    RuleCode = code, RuleType = type, Keyword = keyword, DestinationCountry = country,
                    Action = "block", Message = message, IsActive = "1", CreatedAt = now,
                });
        }

        // 栏目：关税与增值税税率 —— 按 (目的国, HS, 税种, 生效日) 幂等
        var taxFrom = new DateTime(2026, 1, 1);
        foreach (var (country, hs, type, rate, minValue) in new[]
        {
            ("DE", dress.HsCode, "duty", 0.12m, 0m),
            ("DE", dress.HsCode, "vat", 0.19m, 0m),
            ("US", tshirt.HsCode, "duty", 0.16m, 800m),
            ("US", tshirt.HsCode, "sales_tax", 0.07m, 800m),
        })
        {
            if (!db.TaxRates.Any(x => x.CountryCode == country && x.HsCode == hs && x.TaxType == type && x.EffectiveFrom == taxFrom))
                db.TaxRates.Add(new WmsTaxRate
                {
                    CountryCode = country, HsCode = hs, TaxType = type, Rate = rate,
                    MinValue = minValue, Currency = "USD", EffectiveFrom = taxFrom,
                    Remark = "演示税率", CreatedAt = now,
                });
        }

        // 栏目：报关报检单据 —— 按单号幂等，申报要素来自 PLM 真实商品档案
        if (!db.CustomsDocuments.Any(x => x.DocNo == "DEC-DEMO-0001"))
        {
            var declareJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                docType = "customs_declaration", regime = "1210", destinationCountry = "DE",
                lines = new[] { new { dress.ProductId, dress.ProductName, Quantity = 150, dress.HsCode,
                    dress.DeclareNameEn, dress.DeclareValue, dress.GrossWeight } },
            });
            db.CustomsDocuments.AddRange(
                new WmsCustomsDocument
                {
                    DocNo = "DEC-DEMO-0001", DocType = "customs_declaration",
                    HeadwayShipmentId = headway?.ShipmentId, CustomsRegime = "1210", DestinationCountry = "DE",
                    DeclareJson = declareJson, Status = "archived", FileUrl = "sim://docs/DEC-DEMO-0001",
                    Remark = "中欧班列报关单演示", CreatedAt = now, ArchivedAt = now.AddDays(-1),
                },
                new WmsCustomsDocument
                {
                    DocNo = "INV-DEMO-0001", DocType = "commercial_invoice", OutboundId = demoOutbound?.OutboundId,
                    CustomsRegime = "9610", DestinationCountry = "DE", DeclareJson = declareJson,
                    Status = "draft", FileUrl = "sim://docs", Remark = "商业发票演示", CreatedAt = now,
                });
        }

        db.SaveChanges();
    }

    /// <summary>
    /// E2E-DEMO：PLM→OMS→WMS→FIN 端到端履约链 + 库存状态多样化。
    /// 与 OMS/FIN 共享 OctopusCommon.Seeding.DemoScenarioCatalog 契约，按业务键幂等：
    /// - 出库单按 OutboundCode（= OUT-{ChainKey}）判重；
    /// - 面单按 LabelNo、轨迹按 (LabelId, Status, EventAt)、清关按 ClearanceNo、报关按 DocNo；
    /// - 流水按 RefNo、双金额台账按 (RefType, RefNo, CurrencyCode) 判重。
    /// 库存只用契约 SKU（TS-RED-M / DR-WHT-S）与演示仓，避开仓 4 与 PLM 1/2 的精确断言。
    /// </summary>
    private static void SeedLinkedScenarioDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        var tshirt = DemoPlmCatalog.Tshirt;
        var dress = DemoPlmCatalog.Dress;

        // ── 阶段 1：补仓（含新增美西仓 WH-US-LAX）→ SaveChanges 拿真实 WarehouseId ──
        foreach (var s in DemoScenarioCatalog.StockStates.Select(x => x.WarehouseCode).Distinct())
        {
            if (db.Warehouses.Any(x => x.WarehouseCode == s)) continue;
            var (name, type, country, currency, regime) = s switch
            {
                "WH-DE01" => ("德国海外仓", "overseas", "DE", "EUR", (string?)"9610"),
                "WH-CN-NINGBO" => ("宁波保税仓", "bonded", "CN", "CNY", (string?)"1210"),
                "WH-US-LAX" => ("美西海外仓", "overseas", "US", "USD", (string?)"9810"),
                _ => (s, "overseas", "US", "USD", (string?)"9610"),
            };
            db.Warehouses.Add(new WmsWarehouse
            {
                WarehouseCode = s, WarehouseName = name, WarehouseType = type,
                CountryCode = country, CurrencyCode = currency, CustomsRegime = regime,
                Status = "active", Remark = "E2E-DEMO 端到端场景仓", CreatedAt = now.AddDays(-30),
            });
        }
        db.SaveChanges();

        // ── 阶段 2：补库存状态矩阵 → SaveChanges 拿真实 InventoryId ──
        // 已有相同 (仓, SKU, StockType) 的行不重复插入；只用业务键判重，不硬编码主键。
        foreach (var st in DemoScenarioCatalog.StockStates)
        {
            var wh = db.Warehouses.First(x => x.WarehouseCode == st.WarehouseCode);
            var product = DemoPlmCatalog.RequireSku(st.SkuCode);
            if (db.Inventories.Any(x => x.WarehouseId == wh.WarehouseId && x.ProductCode == st.SkuCode && x.StockType == st.StockType)) continue;
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = wh.WarehouseId, PlmProductId = product.ProductId,
                ProductName = product.ProductName, ProductCode = st.SkuCode,
                Spec = st.SkuCode == "TS-RED-M" ? "红色 M 码" : "白色 S 码", Unit = "件",
                StockType = st.StockType, Quantity = st.Quantity,
                LockedQuantity = st.LockedQuantity, SafetyStock = st.SafetyStock,
                UpdatedAt = now,
            });
        }
        db.SaveChanges();

        // ── 阶段 3：每条链路建出库单 + 明细 + 面单 + 轨迹 + 清关 + 报关 + 流水 + 双金额台账 ──
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var outboundCode = DemoScenarioCatalog.OutboundCode(chain);
            var product = DemoPlmCatalog.RequireSku(chain.SkuCode);
            var warehouseCode = chain.ChainKey == DemoScenarioCatalog.Detained.ChainKey ? "WH-CN-NINGBO"
                : chain.ChainKey == DemoScenarioCatalog.InTransit.ChainKey ? "WH-US-LAX" : "WH-DE01";
            var wh = db.Warehouses.First(x => x.WarehouseCode == warehouseCode);
            var qty = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? 2m : 1m;

            var outbound = db.OutboundOrders.FirstOrDefault(x => x.OutboundCode == outboundCode);
            if (outbound == null)
            {
                outbound = new WmsOutboundOrder
                {
                    OutboundCode = outboundCode, OutboundType = "sales",
                    WarehouseId = wh.WarehouseId,
                    StockType = warehouseCode == "WH-CN-NINGBO" ? "bonded" : "duty_paid",
                    Status = chain.OutboundStatus, Recipient = $"E2E-{chain.DestinationCountry} 买家",
                    ShipAddress = $"{chain.DestinationCountry} 演示地址",
                    DestinationCountry = chain.DestinationCountry, CurrencyCode = chain.Currency,
                    ParcelCount = 1, PackageWeight = product.GrossWeight * qty, PackageVolume = product.Length * product.Width * product.Height / 1_000_000m * qty,
                    EstimatedTaxAmount = chain.AmountCny * 0.19m,
                    DeclareInfoJson = $"{{\"hsCode\":\"{product.HsCode}\",\"declareNameEn\":\"{product.DeclareNameEn}\",\"declareValue\":{product.DeclareValue},\"quantity\":{qty}}}",
                    TaxQuoteJson = $"{{\"country\":\"{chain.DestinationCountry}\",\"incoterm\":\"DDP\",\"amountCny\":{chain.AmountCny}}}",
                    Remark = chain.Remark, CreatedBy = 1, CreatedAt = now.AddDays(-6),
                    ShippedAt = now.AddDays(-4),
                };
                db.OutboundOrders.Add(outbound);
                db.SaveChanges(); // 拿真实 OutboundId
                db.OutboundItems.Add(new WmsOutboundItem
                {
                    OutboundId = outbound.OutboundId, PlmProductId = product.ProductId,
                    ProductName = product.ProductName, Spec = "演示规格", Unit = "件",
                    RequestedQty = qty, ShippedQty = qty,
                });
                db.SaveChanges();
            }

            // 面单：一个出库单一张（OutboundId 唯一索引）
            if (!db.ShippingLabels.Any(x => x.OutboundId == outbound.OutboundId))
            {
                var label = new WmsShippingLabel
                {
                    LabelNo = DemoScenarioCatalog.LabelNo(chain), OutboundId = outbound.OutboundId,
                    OutboundCode = outboundCode, TrackingNo = DemoScenarioCatalog.TrackingNo(chain),
                    Carrier = "SIM-DHL", LabelUrl = $"sim://labels/{DemoScenarioCatalog.LabelNo(chain)}",
                    CustomsDocsJson = $"{{\"declareNo\":\"{DemoScenarioCatalog.CustomsDocNo(chain)}\",\"hsCode\":\"{product.HsCode}\"}}",
                    DestinationCountry = chain.DestinationCountry, Status = chain.LabelStatus,
                    ShippedAt = now.AddDays(-4),
                    DeliveredAt = chain.LabelStatus == "delivered" ? now.AddDays(-1) : null,
                    CreatedAt = now.AddDays(-5),
                };
                db.ShippingLabels.Add(label);
                db.SaveChanges(); // 拿真实 LabelId

                // 轨迹：按链路状态铺完整/部分事件；异常链路带 customs_hold
                var events = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey
                    ? new[] { "picked_up", "in_transit", "customs_clearance", "out_for_delivery", "delivered" }
                    : chain.ChainKey == DemoScenarioCatalog.Detained.ChainKey
                        ? new[] { "picked_up", "in_transit", "customs_clearance", "exception" }
                        : new[] { "picked_up", "in_transit" };
                for (var i = 0; i < events.Length; i++)
                {
                    var ev = events[i];
                    db.TrackingEvents.Add(new WmsTrackingEvent
                    {
                        LabelId = label.LabelId, TrackingNo = label.TrackingNo, Status = ev,
                        ExceptionType = ev == "exception" ? "customs_hold" : null,
                        Location = $"{chain.DestinationCountry} 节点 {i + 1}",
                        Description = $"E2E 演示轨迹：{ev}",
                        EventAt = now.AddDays(-5 + i), CreatedAt = now.AddDays(-5 + i),
                    });
                }
                db.SaveChanges();
            }

            // 报关单（报关报检栏目）+ 清关单（清关栏目），按 DocNo / ClearanceNo 幂等
            var declareDocNo = DemoScenarioCatalog.CustomsDocNo(chain);
            if (!db.CustomsDocuments.Any(x => x.DocNo == declareDocNo))
            {
                db.CustomsDocuments.Add(new WmsCustomsDocument
                {
                    DocNo = declareDocNo, DocType = "customs_declaration", OutboundId = outbound.OutboundId,
                    CustomsRegime = warehouseCode == "WH-CN-NINGBO" ? "1210" : "9610",
                    DestinationCountry = chain.DestinationCountry,
                    DeclareJson = $"{{\"hsCode\":\"{product.HsCode}\",\"name\":\"{product.DeclareNameEn}\",\"qty\":{qty},\"value\":{product.DeclareValue}}}",
                    Status = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? "archived" : "submitted",
                    FileUrl = $"sim://docs/{declareDocNo}", Remark = chain.Remark,
                    CreatedAt = now.AddDays(-5), ArchivedAt = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? now.AddDays(-3) : null,
                });
                db.SaveChanges();
            }
            var declareDoc = db.CustomsDocuments.First(x => x.DocNo == declareDocNo);
            var clearanceNo = DemoScenarioCatalog.ClearanceNo(chain);
            if (!db.Clearances.Any(x => x.ClearanceNo == clearanceNo))
            {
                db.Clearances.Add(new WmsCustomsClearance
                {
                    ClearanceNo = clearanceNo, CustomsDocumentId = declareDoc.DocId, OutboundId = outbound.OutboundId,
                    DestinationCountry = chain.DestinationCountry,
                    CustomsRegime = warehouseCode == "WH-CN-NINGBO" ? "1210" : "9610",
                    Status = chain.ClearanceStatus, Remark = chain.Remark,
                    CreatedAt = now.AddDays(-5), UpdatedAt = now.AddDays(-3),
                });
                db.SaveChanges();
                if (chain.ClearanceStatus == "detained")
                {
                    var clearance = db.Clearances.First(x => x.ClearanceNo == clearanceNo);
                    db.ClearanceExceptions.Add(new WmsClearanceException
                    {
                        ClearanceId = clearance.ClearanceId, ExceptionType = "customs_hold",
                        Severity = "critical", Status = "open",
                        Description = "申报要素与实物不符，海关扣关待补充资料（E2E 演示）",
                        CreatedAt = now.AddDays(-4),
                    });
                    db.SaveChanges();
                }
            }

            // 库存流水：出库扣减，余额与库存自洽（BalanceAfter = 当前行数量）
            var inv = db.Inventories.First(x => x.WarehouseId == wh.WarehouseId && x.ProductCode == chain.SkuCode && x.StockType == (warehouseCode == "WH-CN-NINGBO" ? "bonded" : "duty_paid"));
            var ledgerRef = outboundCode;
            if (!db.BondedLedgers.Any(x => x.RefType == "OUTBOUND" && x.RefNo == ledgerRef))
            {
                db.BondedLedgers.Add(new WmsBondedLedger
                {
                    WarehouseId = wh.WarehouseId, InventoryId = inv.InventoryId,
                    PlmProductId = product.ProductId, ProductName = product.ProductName,
                    StockType = inv.StockType, CustomsRegime = warehouseCode == "WH-CN-NINGBO" ? "1210" : "9610",
                    ChangeType = "out", Quantity = -qty, BalanceAfter = inv.Quantity,
                    RefType = "OUTBOUND", RefNo = ledgerRef, Remark = "E2E 出库扣减",
                    CreatedAt = now.AddDays(-4),
                });
            }

            // 双金额台账：FIN 凭证号回写可追溯（在途链路未过账，FinVoucherNo 留空）
            var rate = chain.Currency == "EUR" ? 0.13m : 0.14m;
            if (!db.CurrencyAmounts.Any(x => x.RefType == "OUTBOUND" && x.RefNo == ledgerRef && x.CurrencyCode == chain.Currency))
            {
                var original = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? 178m : chain.Currency == "EUR" ? 299m : 89m;
                db.CurrencyAmounts.Add(new WmsCurrencyAmount
                {
                    RefType = "OUTBOUND", RefNo = ledgerRef, CurrencyCode = chain.Currency,
                    OriginalAmount = original, BaseCurrency = "CNY", BaseAmount = chain.AmountCny == 0 ? original / rate : chain.AmountCny,
                    Rate = rate, RateDate = now.AddDays(-5).Date,
                    Status = chain.FinVoucherNo == null ? "draft" : "posted", FinVoucherNo = chain.FinVoucherNo,
                    CreatedAt = now.AddDays(-5),
                });
            }
            db.SaveChanges();
        }
    }

    /// <summary>
    /// CB-01 跨境仓域列级自愈（ADR-007）：EnsureCreated 只对新库建全列，存量库需补齐仓库表跨境字段。
    /// </summary>
    private static void EnsureSchema(WmsDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            // CB-02：存量库新建商品跨境档案表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_customs_product (
    CustomsProductId INTEGER PRIMARY KEY AUTOINCREMENT,
    PlmProductId INTEGER NOT NULL,
    ProductName TEXT NOT NULL,
    HsCode TEXT NOT NULL,
    DeclareNameZh TEXT NOT NULL,
    DeclareNameEn TEXT NOT NULL,
    Material TEXT NULL,
    Usage TEXT NULL,
    OriginCountry TEXT NOT NULL DEFAULT 'CN',
    DeclareValue DECIMAL(18,4) NOT NULL DEFAULT 0,
    GrossWeight DECIMAL(18,4) NOT NULL DEFAULT 0,
    NetWeight DECIMAL(18,4) NOT NULL DEFAULT 0,
    Length DECIMAL(18,4) NOT NULL DEFAULT 0,
    Width DECIMAL(18,4) NOT NULL DEFAULT 0,
    Height DECIMAL(18,4) NOT NULL DEFAULT 0,
    BatteryFlag INTEGER NOT NULL DEFAULT 0,
    HazardousFlag INTEGER NOT NULL DEFAULT 0,
    CertificationJson TEXT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_customs_product_plm ON wms_customs_product(PlmProductId);";
                cmd.ExecuteNonQuery();
            }

            // CB-03：存量库新建平台 SKU 映射表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_sku_mapping (
    MappingId INTEGER PRIMARY KEY AUTOINCREMENT,
    Platform TEXT NOT NULL,
    ShopId TEXT NOT NULL DEFAULT '',
    PlatformSku TEXT NOT NULL,
    Msku TEXT NULL,
    Fnsku TEXT NULL,
    Asin TEXT NULL,
    Sku TEXT NOT NULL,
    BarcodeType TEXT NOT NULL DEFAULT 'EAN13',
    Barcode TEXT NULL,
    BundleQty INTEGER NOT NULL DEFAULT 1,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_sku_mapping_key ON wms_sku_mapping(Platform, ShopId, PlatformSku);";
                cmd.ExecuteNonQuery();
            }

            // CB-07：存量库新建头程运输单与明细表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_headway_shipment (
    ShipmentId INTEGER PRIMARY KEY AUTOINCREMENT,
    ShipmentNo TEXT NOT NULL,
    TransportMode TEXT NOT NULL DEFAULT 'sea',
    OriginWarehouseId INTEGER NOT NULL,
    DestinationWarehouseId INTEGER NOT NULL,
    Carrier TEXT NULL,
    VesselOrFlight TEXT NULL,
    BlNo TEXT NULL,
    PackingListNo TEXT NULL,
    PackageCount INTEGER NOT NULL DEFAULT 0,
    GrossWeight DECIMAL(18,4) NOT NULL DEFAULT 0,
    DepartureAt TEXT NULL,
    Eta TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'planned',
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_headway_shipment_no ON wms_headway_shipment(ShipmentNo);
CREATE TABLE IF NOT EXISTS wms_headway_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    ShipmentId INTEGER NOT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    PackageCount INTEGER NOT NULL DEFAULT 0
);";
                cmd.ExecuteNonQuery();
            }

            // CB-10：存量库新建 ASN / 差异表，并补齐入库单的 AsnId 列
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_asn (
    AsnId INTEGER PRIMARY KEY AUTOINCREMENT,
    AsnNo TEXT NOT NULL,
    HeadwayShipmentId INTEGER NULL,
    WarehouseId INTEGER NOT NULL,
    StockType TEXT NOT NULL DEFAULT 'duty_paid',
    ExpectedArrivalAt TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'scheduled',
    InboundOrderId INTEGER NULL,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_asn_no ON wms_asn(AsnNo);
CREATE TABLE IF NOT EXISTS wms_asn_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    AsnId INTEGER NOT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL,
    ProductCode TEXT NULL,
    ExpectedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ReceivedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    DamageQty DECIMAL(18,4) NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS wms_receiving_diff (
    DiffId INTEGER PRIMARY KEY AUTOINCREMENT,
    AsnId INTEGER NOT NULL,
    AsnItemId INTEGER NOT NULL,
    DiffType TEXT NOT NULL DEFAULT 'short',
    DiffQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    Reason TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    ConfirmedBy INTEGER NULL,
    ConfirmedAt TEXT NULL,
    CreatedAt TEXT NOT NULL
);";
                cmd.ExecuteNonQuery();
            }

            // CB-11：存量库新建库存流水账（保税/完税共用一张账，按 StockType 区分）
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_bonded_ledger (
    LedgerId INTEGER PRIMARY KEY AUTOINCREMENT,
    WarehouseId INTEGER NOT NULL,
    InventoryId INTEGER NOT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL,
    StockType TEXT NOT NULL DEFAULT 'duty_paid',
    CustomsRegime TEXT NOT NULL DEFAULT '',
    ChangeType TEXT NOT NULL DEFAULT 'in',
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    BalanceAfter DECIMAL(18,4) NOT NULL DEFAULT 0,
    RefType TEXT NOT NULL,
    RefNo TEXT NOT NULL,
    OperatorId INTEGER NULL,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_bonded_ledger_scope ON wms_bonded_ledger(WarehouseId, StockType, PlmProductId);";
                cmd.ExecuteNonQuery();
            }

            // CB-19：存量库新建履约路由规则表与选仓审计表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_fulfillment_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleName TEXT NOT NULL,
    DestinationCountry TEXT NOT NULL DEFAULT '*',
    WarehouseType TEXT NOT NULL DEFAULT '*',
    Priority INTEGER NOT NULL DEFAULT 0,
    WeightLeadTime INTEGER NOT NULL DEFAULT 40,
    WeightShippingCost INTEGER NOT NULL DEFAULT 30,
    WeightTax INTEGER NOT NULL DEFAULT 30,
    MinAvailableQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    IsActive TEXT NOT NULL DEFAULT '1',
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_fulfillment_rule_match ON wms_fulfillment_rule(DestinationCountry, IsActive, Priority);

CREATE TABLE IF NOT EXISTS wms_fulfillment_audit (
    AuditId INTEGER PRIMARY KEY AUTOINCREMENT,
    OrderNo TEXT NOT NULL,
    DestinationCountry TEXT NOT NULL,
    RuleId INTEGER NULL,
    RuleName TEXT NULL,
    SelectedWarehouseId INTEGER NULL,
    SelectedWarehouseName TEXT NULL,
    CandidatesJson TEXT NOT NULL DEFAULT '[]',
    Result TEXT NOT NULL DEFAULT 'matched',
    Reason TEXT NULL,
    OperatorId INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_fulfillment_audit_order ON wms_fulfillment_audit(OrderNo);";
                cmd.ExecuteNonQuery();
            }

            // CB-21：存量库新建国际面单表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_shipping_label (
    LabelId INTEGER PRIMARY KEY AUTOINCREMENT,
    LabelNo TEXT NOT NULL,
    OutboundId INTEGER NOT NULL,
    OutboundCode TEXT NOT NULL,
    TrackingNo TEXT NOT NULL,
    Carrier TEXT NOT NULL,
    LabelUrl TEXT NOT NULL,
    CustomsDocsJson TEXT NOT NULL DEFAULT '{}',
    DestinationCountry TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'created',
    ShippedAt TEXT NULL,
    DeliveredAt TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_shipping_label_outbound ON wms_shipping_label(OutboundId);";
                cmd.ExecuteNonQuery();
            }

            // CB-27：存量库新建清关单与异常单表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_customs_clearance (
    ClearanceId INTEGER PRIMARY KEY AUTOINCREMENT,
    ClearanceNo TEXT NOT NULL,
    CustomsDocumentId INTEGER NULL,
    HeadwayShipmentId INTEGER NULL,
    OutboundId INTEGER NULL,
    DestinationCountry TEXT NOT NULL,
    CustomsRegime TEXT NOT NULL DEFAULT '9610',
    Status TEXT NOT NULL DEFAULT 'declared',
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_customs_clearance_no ON wms_customs_clearance(ClearanceNo);
CREATE TABLE IF NOT EXISTS wms_clearance_exception (
    ExceptionId INTEGER PRIMARY KEY AUTOINCREMENT,
    ClearanceId INTEGER NOT NULL,
    ExceptionType TEXT NOT NULL,
    Description TEXT NOT NULL,
    Severity TEXT NOT NULL DEFAULT 'warning',
    Status TEXT NOT NULL DEFAULT 'open',
    Handler TEXT NULL,
    Resolution TEXT NULL,
    CreatedAt TEXT NOT NULL,
    ClosedAt TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_clearance_exception_status ON wms_clearance_exception(ClearanceId, Status);";
                cmd.ExecuteNonQuery();
            }

            // CB-26：存量库新建禁限运规则表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_compliance_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleCode TEXT NOT NULL,
    RuleType TEXT NOT NULL,
    Keyword TEXT NULL,
    DestinationCountry TEXT NULL,
    Action TEXT NOT NULL DEFAULT 'block',
    Message TEXT NOT NULL,
    IsActive TEXT NOT NULL DEFAULT '1',
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_compliance_rule_code ON wms_compliance_rule(RuleCode);";
                cmd.ExecuteNonQuery();
            }

            // CB-25：存量库新建税率表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_tax_rate (
    TaxRateId INTEGER PRIMARY KEY AUTOINCREMENT,
    CountryCode TEXT NOT NULL,
    HsCode TEXT NOT NULL,
    TaxType TEXT NOT NULL,
    Rate DECIMAL(18,6) NOT NULL,
    MinValue DECIMAL(18,4) NOT NULL DEFAULT 0,
    Currency TEXT NOT NULL DEFAULT 'USD',
    EffectiveFrom TEXT NOT NULL,
    EffectiveTo TEXT NULL,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_tax_rate_unique ON wms_tax_rate(CountryCode, HsCode, TaxType, EffectiveFrom);";
                cmd.ExecuteNonQuery();
            }

            // CB-09：存量库新建报关单据表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_customs_document (
    DocId INTEGER PRIMARY KEY AUTOINCREMENT,
    DocNo TEXT NOT NULL,
    DocType TEXT NOT NULL,
    HeadwayShipmentId INTEGER NULL,
    OutboundId INTEGER NULL,
    CustomsRegime TEXT NOT NULL DEFAULT '9610',
    DestinationCountry TEXT NOT NULL,
    DeclareJson TEXT NOT NULL DEFAULT '{}',
    Status TEXT NOT NULL DEFAULT 'draft',
    FileUrl TEXT NULL,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL,
    ArchivedAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_customs_document_no ON wms_customs_document(DocNo);
CREATE INDEX IF NOT EXISTS IX_wms_customs_document_type_status ON wms_customs_document(DocType, Status);";
                cmd.ExecuteNonQuery();
            }

            // CB-12：存量库新建序列号与贴标换标表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_serial_number (
    SerialId INTEGER PRIMARY KEY AUTOINCREMENT,
    SerialNo TEXT NOT NULL,
    PlmProductId INTEGER NOT NULL,
    ProductName TEXT NOT NULL,
    ProductCode TEXT NOT NULL,
    WarehouseId INTEGER NOT NULL,
    StockType TEXT NOT NULL DEFAULT 'duty_paid',
    BatchNo TEXT NULL,
    ExpiryDate TEXT NULL,
    Fnsku TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'unlabeled',
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_serial_number_no ON wms_serial_number(SerialNo);
CREATE TABLE IF NOT EXISTS wms_labeling_order (
    LabelOrderId INTEGER PRIMARY KEY AUTOINCREMENT,
    LabelOrderNo TEXT NOT NULL,
    LabelType TEXT NOT NULL DEFAULT 'label',
    WarehouseId INTEGER NOT NULL,
    PlmProductId INTEGER NOT NULL,
    ProductName TEXT NOT NULL,
    FromFnsku TEXT NULL,
    ToFnsku TEXT NOT NULL,
    Quantity INTEGER NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'draft',
    ProcessedQty INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    CompletedAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_labeling_order_no ON wms_labeling_order(LabelOrderNo);";
                cmd.ExecuteNonQuery();
            }

            // CB-08：存量库新建装箱单/明细/提单表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_packing_list (
    PackingListId INTEGER PRIMARY KEY AUTOINCREMENT,
    PackingListNo TEXT NOT NULL,
    HeadwayShipmentId INTEGER NULL,
    WarehouseId INTEGER NOT NULL,
    ContainerNo TEXT NULL,
    PackageCount INTEGER NOT NULL DEFAULT 0,
    GrossWeight DECIMAL(18,4) NOT NULL DEFAULT 0,
    Volume DECIMAL(18,4) NOT NULL DEFAULT 0,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_packing_list_no ON wms_packing_list(PackingListNo);
CREATE TABLE IF NOT EXISTS wms_packing_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    PackingListId INTEGER NOT NULL,
    BoxNo TEXT NOT NULL,
    PlmProductId INTEGER NOT NULL,
    ProductName TEXT NOT NULL,
    ProductCode TEXT NOT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    ReceivedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    GrossWeight DECIMAL(18,4) NOT NULL DEFAULT 0,
    NetWeight DECIMAL(18,4) NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS IX_wms_packing_item_list ON wms_packing_item(PackingListId, BoxNo);
CREATE TABLE IF NOT EXISTS wms_bill_of_lading (
    BillId INTEGER PRIMARY KEY AUTOINCREMENT,
    BlNo TEXT NOT NULL,
    BlType TEXT NOT NULL DEFAULT 'MBL',
    HeadwayShipmentId INTEGER NULL,
    Carrier TEXT NULL,
    Shipper TEXT NULL,
    Consignee TEXT NULL,
    IssueAt TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'issued',
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_bill_of_lading_no ON wms_bill_of_lading(BlNo);";
                cmd.ExecuteNonQuery();
            }

            // CB-04：存量库新建汇率与双金额台账表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_exchange_rate (
    RateId INTEGER PRIMARY KEY AUTOINCREMENT,
    BaseCurrency TEXT NOT NULL DEFAULT 'CNY',
    CurrencyCode TEXT NOT NULL,
    RateDate TEXT NOT NULL,
    Rate DECIMAL(18,6) NOT NULL,
    Source TEXT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_exchange_rate_unique ON wms_exchange_rate(BaseCurrency, CurrencyCode, RateDate);
CREATE TABLE IF NOT EXISTS wms_currency_amount (
    AmountId INTEGER PRIMARY KEY AUTOINCREMENT,
    RefType TEXT NOT NULL,
    RefNo TEXT NOT NULL,
    CurrencyCode TEXT NOT NULL,
    OriginalAmount DECIMAL(18,4) NOT NULL,
    BaseCurrency TEXT NOT NULL DEFAULT 'CNY',
    BaseAmount DECIMAL(18,4) NOT NULL,
    Rate DECIMAL(18,6) NOT NULL,
    RateDate TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'draft',
    FinVoucherNo TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_currency_amount_ref ON wms_currency_amount(RefType, RefNo);";
                cmd.ExecuteNonQuery();
            }

            // CB-22：存量库新建轨迹事件与异常告警表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_tracking_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    LabelId INTEGER NOT NULL,
    TrackingNo TEXT NOT NULL,
    Status TEXT NOT NULL,
    ExceptionType TEXT NULL,
    Location TEXT NULL,
    Description TEXT NULL,
    RawJson TEXT NOT NULL DEFAULT '{}',
    EventAt TEXT NOT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_tracking_event_label ON wms_tracking_event(LabelId, EventAt);
CREATE TABLE IF NOT EXISTS wms_tracking_alert (
    AlertId INTEGER PRIMARY KEY AUTOINCREMENT,
    LabelId INTEGER NOT NULL,
    TrackingNo TEXT NOT NULL,
    AlertType TEXT NOT NULL,
    Severity TEXT NOT NULL DEFAULT 'warning',
    Message TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'open',
    ClosedAt TEXT NULL,
    CloseNote TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_tracking_alert_status ON wms_tracking_alert(Status, AlertType);";
                cmd.ExecuteNonQuery();
            }

            foreach (var (table, col, def) in new[]
            {
                ("wms_warehouse", "WarehouseType", "TEXT NOT NULL DEFAULT 'domestic'"),
                ("wms_warehouse", "CountryCode", "TEXT NOT NULL DEFAULT 'CN'"),
                ("wms_warehouse", "CurrencyCode", "TEXT NOT NULL DEFAULT 'CNY'"),
                ("wms_warehouse", "TimeZone", "TEXT NULL"),
                ("wms_warehouse", "CustomsRegime", "TEXT NULL"),
                ("wms_warehouse", "EoriNo", "TEXT NULL"),
                ("wms_warehouse", "VatNo", "TEXT NULL"),
                ("wms_inbound_order", "AsnId", "INTEGER NULL"),
                ("wms_asn_item", "DamageQty", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_inventory", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("wms_inbound_order", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("wms_outbound_order", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("wms_transfer", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("wms_stocktake", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("wms_stocktake_item", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                // CB-20 跨境出库：申报快照 / 打包称重 / 多包裹 / 目的国
                ("wms_outbound_order", "DeclareInfoJson", "TEXT NULL"),
                ("wms_outbound_order", "PackageWeight", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_outbound_order", "PackageVolume", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_outbound_order", "ParcelCount", "INTEGER NOT NULL DEFAULT 1"),
                ("wms_outbound_order", "DestinationCountry", "TEXT NULL"),
                // CB-25 税费预估：原币 + 预估值 + 快照
                ("wms_outbound_order", "CurrencyCode", "TEXT NULL"),
                ("wms_outbound_order", "EstimatedTaxAmount", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_outbound_order", "TaxQuoteJson", "TEXT NULL"),
            })
            {
                if (!TableExists(conn, table) || ColumnExists(conn, table, col)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {col} {def}";
                cmd.ExecuteNonQuery();
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    private static bool TableExists(IDbConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
        var p = cmd.CreateParameter(); p.ParameterName = "$name"; p.Value = table; cmd.Parameters.Add(p);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static bool ColumnExists(IDbConnection conn, string table, string column)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (string.Equals(r["name"]?.ToString(), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

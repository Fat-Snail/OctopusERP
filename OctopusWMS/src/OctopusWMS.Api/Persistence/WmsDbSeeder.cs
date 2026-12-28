using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Services;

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
        // 存量库升级：给旧版链路单据补齐新维度（平台单号/货主）与多商品明细，保留主键。
        MigrateChainEnrichment(db);
        db.SaveChanges();
        // 演示数据按唯一键幂等补种，存量库重启后也能看到各栏目案例。
        SeedCrossBorderDemo(db);
        db.SaveChanges();
        // E2E-DEMO：PLM→OMS→WMS→FIN 端到端履约链 + 库存状态多样化（与 OMS/FIN 共享契约）。
        SeedLinkedScenarioDemo(db);
        db.SaveChanges();
        // CB-36 看板演示值：库龄分桶 + 履约时效，按业务键补空（存量库重启也能看到分桶）。
        SeedDashboardDemo(db);
        db.SaveChanges();
        // CB-38 单据文档中心：把已归档报关单/面单/提单汇总进统一文档表。
        SeedDocumentDemo(db);
        db.SaveChanges();
        // CB-39 审计与统一域事件：演示审计轨迹 + 跨境异常事件。
        SeedAuditDemo(db);
        db.SaveChanges();
        // CB-33 仓储计费：7 类费率 + 一张已出账账单。
        SeedBillingDemo(db);
        db.SaveChanges();
        // CB-40 数据权限：给非管理员用户授予货主范围，admin(1) 不配置 = 全量可见。
        SeedDataScopeDemo(db);
        db.SaveChanges();
        // CB-30 退货质检：待分级质检单 + 退货库存（幂等）。
        SeedQcDemo(db);
        db.SaveChanges();
        // CB-24 出库拦截：一条被拦截的演示出库单。
        SeedInterceptDemo(db);
        db.SaveChanges();
        // CB-15 补货建议：海外仓补货案例。
        SeedReplenishmentDemo(db);
        db.SaveChanges();
        // CB-29 退货授权 RMA：关联 OMS 售后单的海外仓退货案例。
        SeedRmaDemo(db);
        db.SaveChanges();
        // 易潮玩采购入库：5 张 IN-EY-*，MesPurchaseOrderId 回链 MES 采购单（幂等）。
        SeedChiChaoWanInbound(db);
        db.SaveChanges();
        // YE-28：物料齐套底座——把采购物料落成可用库存（ProductCode=MAT-EY-xxx），并回填存量行编码。
        SeedMaterialInventoryForKitting(db);
        db.SaveChanges();
        // 李四销售出库：OUT-LS-001/002/003，回链 OMS 订单 + CRM 合同（幂等）。
        SeedLiSiOutbound(db);
        db.SaveChanges();
        // 易潮玩完工入库：IN-PRD-EY-*，MesWorkOrderId 回链 MES 生产工单（幂等）。
        SeedChiChaoWanProductionInbound(db);
        db.SaveChanges();
        // YE-35 生产仓（蔡明）：仓/库位/线边规则 + 五大环节演示单据快照（幂等，不减少主仓可用库存）。
        SeedCaiMingProductionWarehouse(db);
        db.SaveChanges();
        // OMS 订单锁库跨系统演示：义乌成品仓 + 三款在售潮玩，供库存查询展示锁库数量并下钻订单归属。
        SeedOmsOrderLockDemoStocks(db);
        db.SaveChanges();
        // 阶段 2：存量库回填——把主表已有的跨境字段补进外挂表（幂等，不覆盖已镜像记录）。
        BackfillOutboundCustomsInfo(db);
        // 阶段 3.1：库存双维度回填——存量库存按 StockType 派生，质量类按仓库监管方式推断（D3）。
        BackfillStockDimensions(db);
    }

    /// <summary>
    /// 易潮玩采购入库（契约 Purchases）：每张 approved 采购单一张入库单。
    /// 幂等：以 InboundCode（IN-EY-）判定；固定 InboundId 9501+，MesPurchaseOrderId 9401+ 与 MES 跨库对齐。
    /// 仓库复用 WH-003 原材料仓；明细=采购物料与数量，ReceivedQty=ExpectedQty（已收讫）。
    /// </summary>
    public static void SeedChiChaoWanInbound(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        var warehouse = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == "WH-003")
                        ?? db.Warehouses.FirstOrDefault();
        if (warehouse == null) return; // 仓库种子未落地，跳过（下次启动补种）

        foreach (var po in DemoCompanyProfile.Purchases)
        {
            if (po.Status != "approved") continue;
            var inboundCode = DemoCompanyProfile.InboundCodeFor(po.Code);
            if (db.InboundOrders.Any(i => i.InboundCode == inboundCode)) continue;

            var inboundId = DemoCompanyProfile.InboundIdFor(po.Code);
            if (inboundId != 0 && db.InboundOrders.Any(i => i.InboundId == inboundId)) inboundId = 0;

            var supplier = DemoCompanyProfile.RequireMaterial(po.Lines[0].MaterialCode).SupplierCode;
            var supplierName = DemoCompanyProfile.Suppliers
                .FirstOrDefault(s => s.Code == supplier).Name ?? supplier;

            var inbound = new WmsInboundOrder
            {
                InboundId = inboundId,
                InboundCode = inboundCode,
                InboundType = "purchase",
                WarehouseId = warehouse.WarehouseId,
                MesPurchaseOrderId = DemoCompanyProfile.PurchaseIdFor(po.Code),
                Status = "completed",
                Supplier = supplierName,
                Remark = $"易潮玩备料采购入库·对应 {po.Code}",
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = now,
                ReceivedAt = now,
            };
            foreach (var line in po.Lines)
            {
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                inbound.Items.Add(new WmsInboundItem
                {
                    ProductName = mat.Name,
                    Spec = $"{line.MaterialCode} · {mat.Spec}",
                    Unit = mat.Unit,
                    ExpectedQty = line.Quantity,
                    ReceivedQty = line.Quantity,
                    LocationId = null,
                });
            }
            db.InboundOrders.Add(inbound);
        }
        db.SaveChanges();
        Console.WriteLine($"[WmsDbSeeder] 易潮玩采购入库种子完成：{DemoCompanyProfile.Purchases.Length} 张（幂等）");
    }

    /// <summary>
    /// YE-28 齐套底座：按契约采购量给每种 MAT-EY-xxx 物料建可用库存行（WH-003 原材料仓，
    /// StockStatus=available / CustomsStatus=none，ProductCode=物料编码），使 KittingService 有真实库存可比对。
    /// 幂等：按 (WarehouseId, ProductCode, StockStatus) 判重，已存在则累加到采购量，绝不重复建行。
    /// 同时回填存量行：Spec 前缀是 "MAT-EY-xxx · " 且 ProductCode 为空的库存行补上编码（方案 A 数据自愈）。
    /// </summary>
    public static void SeedMaterialInventoryForKitting(WmsDbContext db)
    {
        var warehouse = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == "WH-003")
                        ?? db.Warehouses.FirstOrDefault();
        if (warehouse == null) return;

        // 1) 存量自愈：把 Spec 前缀里的物料编码回填到 ProductCode（不覆盖已有编码）。
        foreach (var inv in db.Inventories.Where(x => x.ProductCode == null && x.Spec != null).ToList())
        {
            var spec = inv.Spec!;
            var idx = spec.IndexOf(" · ", StringComparison.Ordinal);
            var code = (idx > 0 ? spec[..idx] : spec).Trim();
            if (code.StartsWith("MAT-EY-", StringComparison.OrdinalIgnoreCase))
                inv.ProductCode = code;
        }

        // 2) 按采购量播种物料可用库存（每种物料取累计采购量，与 BOM 毛需求比对）。
        var totals = new Dictionary<string, (string Name, string Unit, decimal Qty)>();
        foreach (var po in DemoCompanyProfile.Purchases)
        {
            if (po.Status != "approved") continue;
            foreach (var line in po.Lines)
            {
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                if (!totals.TryGetValue(line.MaterialCode, out var acc))
                    acc = (mat.Name, mat.Unit, 0m);
                acc.Qty += line.Quantity;
                totals[line.MaterialCode] = acc;
            }
        }

        var now = DateTime.UtcNow;
        foreach (var (code, item) in totals)
        {
            var exists = db.Inventories.FirstOrDefault(x =>
                x.WarehouseId == warehouse.WarehouseId && x.ProductCode == code
                && x.StockStatus == "available" && x.CustomsStatus == "none");
            if (exists is null)
            {
                db.Inventories.Add(new WmsInventory
                {
                    WarehouseId = warehouse.WarehouseId,
                    ProductName = item.Name,
                    ProductCode = code,
                    Spec = code,
                    Unit = item.Unit,
                    StockStatus = "available",
                    CustomsStatus = "none",
                    StockDimensionsPinned = true,
                    Quantity = item.Qty,
                    LockedQuantity = 0,
                    SafetyStock = 0,
                    UpdatedAt = now,
                });
            }
            else if (exists.Quantity < item.Qty)
            {
                // 幂等补差：采购量增加时只补足差额，不重复建行、不覆盖人工调整后的更高库存。
                exists.Quantity = item.Qty;
                exists.UpdatedAt = now;
            }
        }
    }

    /// <summary>
    /// 李四三张成交订单的销售出库单（契约 SalesOutbounds）：
    /// 郭志业定制盲盒 500 只（2027-01-21）、李百诚月度霹雳赛车/艾莎玩偶各 100 只（2027-01-16）。
    /// 幂等：按 OutboundCode（OUT-LS-）判定；固定 OutboundId 9701+，被占用时回退自增。
    /// 跨库关联：OmsOrderId = OrderIdFor(平台单号)、CrmContractId = CrmContractIdFor(合同号)。
    /// 状态 pending + ShippedAt 为空，表示尚未发货（与完工入库后的 2027-01 发货计划一致）。
    /// </summary>
    public static void SeedLiSiOutbound(WmsDbContext db)
    {
        var warehouse = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == DemoCompanyProfile.LiSiOutboundWarehouseCode)
                        ?? db.Warehouses.FirstOrDefault();
        if (warehouse == null) return; // 仓库种子未落地，跳过（下次启动补种）

        foreach (var ob in DemoCompanyProfile.SalesOutbounds)
        {
            if (db.OutboundOrders.Any(o => o.OutboundCode == ob.Code)) continue;

            var orderSpec = DemoCompanyProfile.LiSiOrders.FirstOrDefault(o => o.ExternalOrderNo == ob.ExternalOrderNo);
            if (orderSpec == null) continue; // 契约缺订单定义，跳过

            var outboundId = ob.Id;
            if (db.OutboundOrders.Any(o => o.OutboundId == outboundId)) outboundId = 0;

            var prod = DemoCompanyProfile.RequireProduct(orderSpec.SkuCode);
            var outbound = new WmsOutboundOrder
            {
                OutboundId = outboundId,
                OutboundCode = ob.Code,
                OutboundType = "sales",
                WarehouseId = warehouse.WarehouseId,
                CrmContractId = DemoCompanyProfile.CrmContractIdFor(orderSpec.ContractCode),
                OmsOrderId = DemoCompanyProfile.OrderIdFor(orderSpec.ExternalOrderNo),
                PlatformOrderNo = orderSpec.ExternalOrderNo,
                Status = "pending",
                Recipient = ob.Recipient,
                ShipAddress = ob.ShipAddress,
                Remark = $"{orderSpec.Remark}；计划 {ob.PlanDate} 出库",
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = DateTime.UtcNow,
            };
            outbound.Items.Add(new WmsOutboundItem
            {
                PlmProductId = DemoCompanyProfile.ProductIdFor(orderSpec.SkuCode),
                SkuCode = orderSpec.SkuCode,
                ProductName = prod.ProductName,
                Spec = prod.Series,
                Unit = DemoCompanyProfile.ProductUnitFor(orderSpec.SkuCode),
                RequestedQty = orderSpec.Quantity,
                ShippedQty = 0m,
            });
            db.OutboundOrders.Add(outbound);
        }
        db.SaveChanges();
        Console.WriteLine($"[WmsDbSeeder] 李四销售出库种子完成：{DemoCompanyProfile.SalesOutbounds.Length} 张（幂等）");
    }

    /// <summary>
    /// 易潮玩完工入库（契约 ProductionOrders）：每张 completed 工单一张生产入库单。
    /// 幂等：以 InboundCode（IN-PRD-EY-）判定；固定 InboundId 9901+，MesWorkOrderId 9801+ 与 MES 跨库对齐。
    /// 仓库用成品仓 WH-001；ReceivedQty = 工单完工数，入库时间取工单实际完工日。
    /// </summary>
    public static void SeedChiChaoWanProductionInbound(WmsDbContext db)
    {
        var warehouse = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == DemoCompanyProfile.FinishedGoodsWarehouseCode)
                        ?? db.Warehouses.FirstOrDefault();
        if (warehouse == null) return; // 仓库种子未落地，跳过（下次启动补种）

        foreach (var wo in DemoCompanyProfile.ProductionOrders)
        {
            if (wo.Status != "completed") continue;
            var inboundCode = DemoCompanyProfile.ProductionInboundCodeFor(wo.Code);
            if (db.InboundOrders.Any(i => i.InboundCode == inboundCode)) continue;

            var inboundId = DemoCompanyProfile.ProductionInboundIdFor(wo.Code);
            if (inboundId != 0 && db.InboundOrders.Any(i => i.InboundId == inboundId)) inboundId = 0;

            var product = DemoCompanyProfile.RequireProduct(wo.SkuCode);
            var completedAt = DateTime.Parse(wo.ActualEnd, CultureInfo.InvariantCulture);

            var inbound = new WmsInboundOrder
            {
                InboundId = inboundId,
                InboundCode = inboundCode,
                InboundType = "production",
                WarehouseId = warehouse.WarehouseId,
                MesWorkOrderId = DemoCompanyProfile.WorkOrderIdFor(wo.Code),
                Status = "completed",
                Supplier = wo.Workshop,
                Remark = $"易潮玩完工入库·对应工单 {wo.Code}",
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = completedAt,
                ReceivedAt = completedAt,
            };
            inbound.Items.Add(new WmsInboundItem
            {
                PlmProductId = DemoCompanyProfile.ProductIdFor(wo.SkuCode),
                ProductName = product.ProductName,
                Spec = $"{wo.SkuCode} · {product.Series}",
                Unit = DemoCompanyProfile.ProductUnitFor(wo.SkuCode),
                ExpectedQty = wo.PlannedQty,
                ReceivedQty = wo.CompletedQty,
                LocationId = null,
            });
            db.InboundOrders.Add(inbound);
        }
        db.SaveChanges();
        Console.WriteLine($"[WmsDbSeeder] 易潮玩完工入库种子完成：{DemoCompanyProfile.ProductionOrders.Length} 张（幂等）");
    }

    /// <summary>
    /// 阶段 2 存量回填：外包表缺失的记录，从出库单主表镜像一份跨境字段。
    /// WHERE NOT EXISTS 保证幂等：新库数据已由 SaveChanges 双写入表，不会被覆盖。
    /// </summary>
    public static void BackfillOutboundCustomsInfo(WmsDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO wms_outbound_customs_info
    (OutboundId, DeclareInfoJson, PackageWeight, PackageVolume, ParcelCount,
     DestinationCountry, Incoterm, CurrencyCode, EstimatedTaxAmount, TaxQuoteJson, UpdatedAt)
SELECT o.OutboundId, o.DeclareInfoJson, o.PackageWeight, o.PackageVolume, o.ParcelCount,
       o.DestinationCountry, o.Incoterm, o.CurrencyCode, o.EstimatedTaxAmount, o.TaxQuoteJson, o.CreatedAt
FROM wms_outbound_order o
WHERE NOT EXISTS (SELECT 1 FROM wms_outbound_customs_info c WHERE c.OutboundId = o.OutboundId);";
            cmd.ExecuteNonQuery();
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    /// <summary>
    /// 阶段 3.1 存量回填：按 StockType 派生双维度。只填 StockStatus/CustomsStatus 为空的存量行，
    /// 不覆盖新数据或已回填记录（幂等）。质量类（inspect/defect/return）本身不含监管信息，
    /// 按 D3 口径用仓库 CustomsRegime 推断：1210 保税仓 → bonded，其余 → none。
    /// 注意：本方法产出使所有被推断为 bonded 的质量类库存可被复核清单查询（见 InventoryController.review）。
    /// </summary>
    public static void BackfillStockDimensions(WmsDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
UPDATE wms_inventory
SET StockStatus = CASE StockType
        WHEN 'duty_paid' THEN 'available'
        WHEN 'bonded' THEN 'available'
        WHEN 'inspect' THEN 'inspect'
        WHEN 'defect' THEN 'defect'
        WHEN 'return' THEN 'return'
        ELSE 'available' END,
    CustomsStatus = CASE
        WHEN StockType = 'duty_paid' THEN 'duty_paid'
        WHEN StockType = 'bonded' THEN 'bonded'
        WHEN StockType IN ('inspect','defect','return') THEN
            CASE WHEN COALESCE((SELECT w.CustomsRegime FROM wms_warehouse w
                                WHERE w.WarehouseId = wms_inventory.WarehouseId), '') = '1210'
                 THEN 'bonded' ELSE 'none' END
        ELSE 'none' END
WHERE StockStatus IS NULL OR StockStatus = '' OR CustomsStatus IS NULL OR CustomsStatus = '';";
            cmd.ExecuteNonQuery();
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    /// <summary>
    /// CB-36：为现有库存/出库单补库龄与时效演示值。只填空不覆盖，按确定性偏移铺满 4 个库龄桶。
    /// </summary>
    private static void SeedDashboardDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        // 库龄：按 InventoryId 确定性分到 0/15/45/75/120 天，覆盖 0-30/31-60/61-90/90+ 四桶
        var ageDays = new[] { 8, 22, 45, 72, 120 };
        var inventories = db.Inventories.ToList();
        for (var i = 0; i < inventories.Count; i++)
        {
            var inv = inventories[i];
            if (inv.FirstReceivedAt.HasValue) continue;
            var start = now.AddDays(-ageDays[i % ageDays.Length]);
            inv.FirstReceivedAt = start;
            inv.LastReceivedAt = start;
            inv.LastMoveAt = start.AddDays(1);
        }

        // 履约时效：已发运出库单补承诺天数；已妥投链路（E2E completed）出库单补 DeliveredAt 与面单一致
        foreach (var o in db.OutboundOrders.Where(x => x.ShippedAt.HasValue).ToList())
        {
            if (o.PromiseDays <= 0) o.PromiseDays = 7;
            if (o.DeliveredAt.HasValue) continue;
            var label = db.ShippingLabels.FirstOrDefault(x => x.OutboundId == o.OutboundId);
            if (label?.DeliveredAt is { } delivered) o.DeliveredAt = delivered;
        }
    }

    /// <summary>CB-38：把已归档的报关单/面单/提单汇总进统一文档中心，按 (RefType, RefNo) 幂等。</summary>
    private static void SeedDocumentDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        void Ensure(string docNo, string docType, string refType, string refNo, string fileUrl, string? country)
        {
            if (db.Documents.Any(x => x.RefType == refType && x.RefNo == refNo)) return;
            if (db.Documents.Any(x => x.DocNo == docNo)) return;
            db.Documents.Add(new WmsDocument
            {
                DocNo = docNo, DocType = docType, RefType = refType, RefNo = refNo,
                FileName = $"{docNo}.pdf", FileUrl = fileUrl, MimeType = "application/pdf",
                CountryCode = country, Status = "archived", ArchivedAt = now, CreatedAt = now,
            });
        }

        foreach (var d in db.CustomsDocuments.Where(x => x.Status == "archived").ToList())
        {
            var type = d.DocType == "commercial_invoice" ? "invoice"
                : d.DocType == "packing_list" ? "packing_list"
                : d.DocType == "certificate_of_origin" ? "other" : "customs_declaration";
            Ensure(d.DocNo, type, "CUSTOMS_DOC", d.DocNo, d.FileUrl ?? $"sim://docs/{d.DocNo}", d.DestinationCountry);
        }
        foreach (var l in db.ShippingLabels.ToList())
            Ensure(l.LabelNo, "label", "SHIPPING_LABEL", l.LabelNo, l.LabelUrl, l.DestinationCountry);
        foreach (var bl in db.BillOfLadings.ToList())
            Ensure(bl.BlNo, "bill_of_lading", "BILL_OF_LADING", bl.BlNo, $"sim://docs/{bl.BlNo}", null);
        // CB-38：退货质检报告归档，RefNo 指向质检单，按 QC_ORDER+RefNo 幂等。
        foreach (var qc in db.QcOrders.ToList())
        {
            if (db.Documents.Any(x => x.RefType == "QC_ORDER" && x.RefNo == qc.QcNo)) continue;
            db.Documents.Add(new WmsDocument
            {
                DocNo = $"QC-RPT-{qc.QcNo}", DocType = "qc_report", RefType = "QC_ORDER", RefNo = qc.QcNo,
                FileName = $"{qc.QcNo}-report.pdf", FileUrl = $"sim://docs/qc/{qc.QcNo}", MimeType = "application/pdf",
                OwnerId = qc.OwnerId, Status = "archived", ArchivedAt = now, CreatedAt = now,
            });
        }
    }

    /// <summary>
    /// CB-39：审计事件 + 统一域事件挂到端到端链路——每条链路的出库复核审计 TraceId 用链路派生键，
    /// 域事件 RefNo 指向真实出库/面单/清关单，异常链路（扣关）产生 critical/warning 事件。
    /// 保留 Operation="演示-出库复核" 兼容既有脱敏测试，按 (Operation, Path) 幂等。
    /// </summary>
    private static void SeedAuditDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var traceId = DemoScenarioCatalog.AuditTraceId(chain);
            var path = $"/api/outbound/{DemoScenarioCatalog.OutboundCode(chain)}/pack";
            if (!db.AuditEvents.Any(x => x.Operation == "演示-出库复核" && x.Path == path))
            {
                db.AuditEvents.Add(new WmsAuditEvent
                {
                    Operation = "演示-出库复核", System = "octopus-wms", UserId = "demo",
                    Method = "POST", Path = path,
                    Params = $"{{\"chainKey\":\"{chain.ChainKey}\",\"password\":\"***\"}}",
                    Status = 200, CostMs = 42, OccurredAt = now.AddHours(-3), TraceId = traceId,
                });
            }
        }
        void EnsureEvent(string type, string refNo, string severity, string payload, string chainKey)
        {
            if (db.DomainEvents.Any(x => x.EventType == type && x.RefNo == refNo)) return;
            db.DomainEvents.Add(new WmsDomainEvent
            {
                EventType = type, Severity = severity, RefType = "OUTBOUND", RefNo = refNo,
                PayloadJson = payload, Status = "open", TraceId = DemoScenarioCatalog.AuditTraceId(
                    DemoScenarioCatalog.Require(chainKey)),
                CreatedAt = now.AddHours(-2),
            });
        }
        var detained = DemoScenarioCatalog.Detained;
        EnsureEvent("customs_detained", DemoScenarioCatalog.ClearanceNo(detained), "critical",
            "{\"reason\":\"申报要素与实物不符\",\"country\":\"" + detained.DestinationCountry + "\"}", detained.ChainKey);
        EnsureEvent("tracking_exception", DemoScenarioCatalog.TrackingNo(detained), "warning",
            "{\"type\":\"customs_hold\"}", detained.ChainKey);
    }

    /// <summary>CB-33：7 类计费规则 + 一张已出账账单，按业务键幂等。</summary>
    private static void SeedBillingDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        (string Fee, string Basis, decimal Price, string Unit)[] rules =
        [
            ("storage", "volume", 2.5m, "cbm*day"),
            ("inbound", "piece", 1.2m, "piece"),
            ("outbound", "parcel", 3m, "parcel"),
            ("labeling", "piece", 0.8m, "piece"),
            ("first_mile", "weight", 12m, "kg"),
            ("duty", "weight", 5m, "kg"),
            ("last_mile", "weight", 18m, "kg"),
        ];
        foreach (var (fee, basis, price, _) in rules)
        {
            if (db.BillingRules.Any(x => x.FeeType == fee && x.OwnerId == null && x.IsActive)) continue;
            db.BillingRules.Add(new WmsBillingRule
            {
                RuleName = $"演示-{fee}费率", FeeType = fee, ChargeBasis = basis,
                UnitPrice = price, CurrencyCode = "CNY", MinQty = 0, IsActive = true,
                EffectiveFrom = now.AddDays(-30), CreatedAt = now,
            });
        }
        if (!db.BillingBills.Any(x => x.BillNo == "BILL-DEMO-0001"))
        {
            var bill = new WmsBillingBill
            {
                BillNo = "BILL-DEMO-0001", CurrencyCode = "CNY",
                PeriodFrom = now.AddDays(-30), PeriodTo = now,
                Status = "draft", CreatedAt = now,
                Items =
                [
                    // 账单行 RefNo 指向真实链路业务单号，可逐笔追溯（不再用 storage:3 这类凭空聚合）。
                    new WmsBillingBillItem
                    {
                        FeeType = "storage", RefType = "INVENTORY",
                        RefNo = $"STORAGE-{DemoScenarioCatalog.WarehouseCode(DemoScenarioCatalog.Completed)}-{DemoScenarioCatalog.Completed.ChainKey}",
                        Qty = 120m, Unit = "cbm*day", UnitPrice = 2.5m,
                        OriginalAmount = 300m, BaseAmount = 300m, Rate = 1m,
                    },
                    new WmsBillingBillItem
                    {
                        FeeType = "outbound", RefType = "OUTBOUND",
                        RefNo = DemoScenarioCatalog.OutboundCode(DemoScenarioCatalog.Completed),
                        Qty = 4m, Unit = "parcel", UnitPrice = 3m,
                        OriginalAmount = 12m, BaseAmount = 12m, Rate = 1m,
                    },
                ],
            };
            bill.TotalOriginalAmount = 312m;
            bill.TotalBaseAmount = 312m;
            db.BillingBills.Add(bill);
        }
    }

    /// <summary>CB-40：演示用户数据范围（用户2→货主1，用户3→货主2），按 (用户,货主) 幂等。</summary>
    private static void SeedDataScopeDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        (long UserId, long OwnerId)[] grants = [(2, 1), (3, 2)];
        foreach (var (userId, ownerId) in grants)
        {
            if (db.UserScopes.Any(x => x.UmcUserId == userId && x.OwnerId == ownerId)) continue;
            db.UserScopes.Add(new WmsUserScope
            {
                UmcUserId = userId, ScopeType = "allow", OwnerId = ownerId,
                CreatedAt = now,
            });
        }
    }

    /// <summary>
    /// CB-30：退货质检单挂到端到端链路的 RMA（RmaNo=RMA-{ChainKey}，与 SeedRmaDemo 完全一致）。
    /// 链路 B 扣关退货 → RMA 退货入库 → 待分级质检单 →（API 分级）→ 换标/二次上架，形成闭环。
    /// 兼容旧 QC-DEMO-0001/0002 别名，供既有测试引用；两条链各一张，按 QcNo 幂等。
    /// </summary>
    private static void SeedQcDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;
        var chains = new[] { DemoScenarioCatalog.Detained, DemoScenarioCatalog.Completed };
        for (var i = 0; i < chains.Length; i++)
        {
            var chain = chains[i];
            var p = DemoPlmCatalog.RequireSku(chain.SkuCode);
            var wh = db.Warehouses.First(x => x.WarehouseCode == DemoScenarioCatalog.WarehouseCode(chain));
            // QcNo 由链路业务键派生，与 RMA/出库/面单同一把钥匙。
            var qcNo = DemoScenarioCatalog.QcNo(chain);
            if (!db.QcOrders.Any(x => x.QcNo == qcNo))
            {
                db.QcOrders.Add(new WmsQcOrder
                {
                    QcNo = qcNo, RmaNo = DemoScenarioCatalog.RmaNo(chain), WarehouseId = wh.WarehouseId,
                    PlmProductId = p.ProductId, ProductName = p.ProductName, ProductCode = p.SkuCode,
                    Quantity = 2m, Status = "pending", Inspector = "demo-qc", OwnerId = DemoScenarioCatalog.OwnerId(chain),
                    CreatedAt = now.AddDays(-1),
                });
            }
            // 退货库存供分级使用：按仓+商品+return 判重（与 RMA 入库共享同一池）
            // 阶段 3.4：StockType 已是计算属性，判重改按双维度（return → (return, none)）。
            if (!db.Inventories.Any(x => x.WarehouseId == wh.WarehouseId && x.PlmProductId == p.ProductId && x.StockStatus == "return"))
            {
                db.Inventories.Add(new WmsInventory
                {
                    WarehouseId = wh.WarehouseId, PlmProductId = p.ProductId,
                    ProductName = p.ProductName, ProductCode = p.SkuCode,
                    StockType = "return", Quantity = 2m, LockedQuantity = 0, SafetyStock = 0,
                    UpdatedAt = now, FirstReceivedAt = now.AddDays(-1),
                });
            }
        }
    }

    /// <summary>
    /// CB-24：被拦截的演示出库单——作为链路 A 的拆单子单（SplitGroup/MergedFromOutboundId 指向主单），
    /// 平台订单号与链路 A 同源，但用明确的拆单关系表达「一平台单多出库单」，不再是无主 DEMO 单。
    /// 保留 OUT-DEMO-HOLD-0001 编号兼容既有测试（按 OutboundCode 幂等）。
    /// </summary>
    private static void SeedInterceptDemo(WmsDbContext db)
    {
        var code = "OUT-DEMO-HOLD-0001";
        var chain = DemoScenarioCatalog.Completed;
        var main = db.OutboundOrders.FirstOrDefault(x => x.OutboundCode == DemoScenarioCatalog.OutboundCode(chain));
        if (db.OutboundOrders.Any(x => x.OutboundCode == code) || main is null) return;
        var wh = db.Warehouses.First(x => x.WarehouseCode == DemoScenarioCatalog.WarehouseCode(chain));
        db.OutboundOrders.Add(new WmsOutboundOrder
        {
            OutboundCode = code, OutboundType = "split", WarehouseId = wh.WarehouseId,
            OwnerId = DemoScenarioCatalog.OwnerId(chain),
            Status = "pending", HoldStatus = "held", HoldReason = "买家申请改址，等待客服确认（链路拆单）",
            HoldAt = DateTime.UtcNow.AddHours(-2),
            PlatformOrderNo = chain.ChainKey, MergedFromOutboundId = main.OutboundId,
            SplitGroup = $"SPLIT-{chain.ChainKey}",
            Recipient = "拦截演示买家", ShipAddress = "DE 演示地址（待改）",
            DestinationCountry = chain.DestinationCountry, CurrencyCode = chain.Currency, ParcelCount = 1,
            CreatedBy = 1, CreatedAt = DateTime.UtcNow.AddDays(-1),
        });
        db.SaveChanges();
        var order = db.OutboundOrders.First(x => x.OutboundCode == code);
        db.OutboundIntercepts.Add(new WmsOutboundIntercept
        {
            OutboundId = order.OutboundId, Type = "hold",
            PayloadJson = $"{{\"reason\":\"买家申请改址，等待客服确认\",\"chainKey\":\"{chain.ChainKey}\",\"splitGroup\":\"SPLIT-{chain.ChainKey}\"}}",
            Status = "applied", OperatorId = 1, CreatedAt = DateTime.UtcNow.AddHours(-2),
        });
    }

    /// <summary>
    /// CB-15：补货建议挂到端到端链路——目标仓/商品/在途均读真实种子数据，按公式算建议量（非硬编码）。
    /// AvailableQty 取目标仓该 SKU 可售库存，InTransitQty 取指向目标仓的头程在途，SuggestionNo=RPL-{ChainKey}。
    /// </summary>
    private static void SeedReplenishmentDemo(WmsDbContext db)
    {
        var source = db.Warehouses.FirstOrDefault(x => x.WarehouseCode == "WH-CN-NINGBO")
            ?? db.Warehouses.FirstOrDefault(x => x.CountryCode == "CN");
        if (source is null) return;
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var no = DemoScenarioCatalog.SuggestionNo(chain);
            if (db.ReplenishmentSuggestions.Any(x => x.SuggestionNo == no)) continue;
            var p = DemoPlmCatalog.RequireSku(chain.SkuCode);
            var target = db.Warehouses.First(x => x.WarehouseCode == DemoScenarioCatalog.WarehouseCode(chain));
            // 真实可售库存（目标仓 + 该 SKU + duty_paid/bonded）
            // 阶段 3.4：StockType → 双维度（两者都是 available，按监管状态区分）。
            var available = db.Inventories.Where(x => x.WarehouseId == target.WarehouseId
                    && x.ProductCode == p.SkuCode && x.StockStatus == "available"
                    && (x.CustomsStatus == "duty_paid" || x.CustomsStatus == "bonded"))
                .Sum(x => x.Quantity - x.LockedQuantity);
            // 真实在途头程（指向目标仓）
            var inTransit = db.HeadwayShipments.Where(x => x.DestinationWarehouseId == target.WarehouseId
                    && x.Status != "closed" && x.Status != "cancelled")
                .Sum(x => (decimal)x.PackageCount);
            const decimal avgDailySales = 5m, leadTime = 14m, safetyStock = 20m;
            var suggested = Math.Max(0, Math.Round(avgDailySales * leadTime + safetyStock - available - inTransit, 2));
            db.ReplenishmentSuggestions.Add(new WmsReplenishmentSuggestion
            {
                SuggestionNo = no, PlmProductId = p.ProductId, Sku = p.SkuCode,
                ProductName = p.ProductName, SourceWarehouseId = source.WarehouseId,
                TargetWarehouseId = target.WarehouseId, AvgDailySales = avgDailySales,
                LeadTimeDays = (int)leadTime, SafetyStock = safetyStock,
                AvailableQty = available, InTransitQty = inTransit, SuggestedQty = suggested,
                ReasonJson = $"{{\"formula\":\"avgDailySales*leadTimeDays+safetyStock-available-inTransit\",\"chainKey\":\"{chain.ChainKey}\",\"available\":{available},\"inTransit\":{inTransit}}}",
                Status = "draft", StockType = target.WarehouseCode == "WH-CN-NINGBO" ? "bonded" : "duty_paid",
                GeneratedAt = DateTime.UtcNow.AddHours(-1),
            });
        }
    }

    /// <summary>
    /// CB-29：退货授权 RMA 挂到端到端链路（RmaNo=RMA-{ChainKey}），与 OMS 售后单、质检单用同一业务键串联。
    /// 链路 B 扣关退货 → 已入库；链路 A 尺码不符 → 预约中。RmaNo 与 SeedQcDemo 的 RmaNo 完全一致。
    /// </summary>
    private static void SeedRmaDemo(WmsDbContext db)
    {
        var now = DateTime.UtcNow;

        // ── 链路 B：扣关退货，已入库（AfterSaleNo 与 OMS 售后单、FIN 红冲凭证同源）──
        var detained = DemoScenarioCatalog.Detained;
        var dWh = db.Warehouses.First(x => x.WarehouseCode == DemoScenarioCatalog.WarehouseCode(detained));
        var dProduct = DemoPlmCatalog.RequireSku(detained.SkuCode);
        var dRmaNo = DemoScenarioCatalog.RmaNo(detained);
        if (!db.Rmas.Any(x => x.RmaNo == dRmaNo))
        {
            var inbound = new WmsInboundOrder
            {
                InboundCode = DemoScenarioCatalog.InboundNo(detained), InboundType = "return",
                WarehouseId = dWh.WarehouseId, StockType = "return", Status = "completed",
                Supplier = "DHL", Remark = $"{dRmaNo} 退货入库（链路 {detained.ChainKey}）",
                CreatedBy = 1, CreatedAt = now.AddDays(-4), ReceivedAt = now.AddDays(-3),
            };
            inbound.Items.Add(new WmsInboundItem
            {
                PlmProductId = dProduct.ProductId, ProductName = dProduct.ProductName,
                Spec = dProduct.SkuCode, ExpectedQty = 2, ReceivedQty = 2,
            });
            db.InboundOrders.Add(inbound);
            db.SaveChanges();
            var ret = db.Inventories.FirstOrDefault(x => x.WarehouseId == dWh.WarehouseId
                && x.ProductCode == dProduct.SkuCode && x.StockStatus == "return");
            if (ret is null)
                db.Inventories.Add(new WmsInventory
                {
                    WarehouseId = dWh.WarehouseId, PlmProductId = dProduct.ProductId,
                    ProductCode = dProduct.SkuCode, ProductName = dProduct.ProductName,
                    StockType = "return", Quantity = 2, UpdatedAt = now, FirstReceivedAt = now.AddDays(-3),
                });
            else ret.Quantity += 2;
            db.Rmas.Add(new WmsRma
            {
                RmaNo = dRmaNo, AfterSaleNo = DemoScenarioCatalog.AfterSaleNo(detained),
                PlatformOrderNo = detained.ChainKey, OriginalOutboundCode = DemoScenarioCatalog.OutboundCode(detained),
                WarehouseId = dWh.WarehouseId, PlmProductId = dProduct.ProductId, SkuCode = dProduct.SkuCode,
                ProductName = dProduct.ProductName, Quantity = 2, Reason = "清关扣关，买家拒收退货",
                ReturnAddress = $"{dWh.WarehouseName}, {dWh.CountryCode}", ReturnCountryCode = dWh.CountryCode,
                Status = "received", Carrier = "DHL", ReturnTrackingNo = $"RM-{detained.ChainKey}",
                InboundId = inbound.InboundId, InboundCode = inbound.InboundCode,
                CreatedAt = now.AddDays(-5), ClosedAt = null,
            });
            db.SaveChanges();
        }

        // ── 链路 A：尺码不符，预约中 ──
        var completed = DemoScenarioCatalog.Completed;
        var cWh = db.Warehouses.First(x => x.WarehouseCode == DemoScenarioCatalog.WarehouseCode(completed));
        var cProduct = DemoPlmCatalog.RequireSku(completed.SkuCode);
        var cRmaNo = DemoScenarioCatalog.RmaNo(completed);
        if (!db.Rmas.Any(x => x.RmaNo == cRmaNo))
        {
            db.Rmas.Add(new WmsRma
            {
                RmaNo = cRmaNo, PlatformOrderNo = completed.ChainKey,
                OriginalOutboundCode = DemoScenarioCatalog.OutboundCode(completed),
                WarehouseId = cWh.WarehouseId, PlmProductId = cProduct.ProductId, SkuCode = cProduct.SkuCode,
                ProductName = cProduct.ProductName, Quantity = 1, Reason = "尺码不符，申请换标再售",
                ReturnAddress = $"{cWh.WarehouseName}, {cWh.CountryCode}", ReturnCountryCode = cWh.CountryCode,
                Status = "appointed", AppointmentAt = now.AddDays(2), Carrier = "UPS",
                ReturnTrackingNo = $"RM-{completed.ChainKey}", CreatedAt = now.AddDays(-1),
            });
            db.SaveChanges();
        }
    }

    /// <summary>
    /// 存量库升级：旧演示数据用自造商品名（智能手表/充电宝）配 PLM 4/5，与主数据不符。
    /// 按旧业务键定位、就地更新为 DemoPlmCatalog 契约值；保留主键避免流水账/ASN 关联断裂；重复执行无操作。
    /// </summary>
    private static void MigrateLegacyDemoProductRefs(WmsDbContext db)
    {
        var tshirt = DemoPlmCatalog.Tshirt;
        var dress = DemoPlmCatalog.Dress;

        // 基础种子的 iPhone/小米用的是自造编码（SKU-IPHONE15PRO-001 / SKU-MI14-001），
        // 与 PLM 真实 SKU 不一致 → 商品跨境档案、SKU 映射、跨系统查询全都对不上。
        // 就地迁移为 PLM 真实 SKU（保留主键，不新增库存行，不影响库存汇总断言）。
        var iphone = DemoPlmCatalog.Iphone;
        var mi14 = DemoPlmCatalog.Mi14;
        foreach (var inv in db.Inventories.Where(x => x.ProductCode == "SKU-IPHONE15PRO-001").ToList())
        {
            inv.ProductCode = iphone.SkuCode;
            inv.ProductName = iphone.ProductName;
            inv.PlmProductId = iphone.ProductId;
            inv.Spec = "256GB 钛金色";
            inv.Unit = "台";
        }
        foreach (var inv in db.Inventories.Where(x => x.ProductCode == "SKU-MI14-001").ToList())
        {
            inv.ProductCode = mi14.SkuCode;
            inv.ProductName = mi14.ProductName;
            inv.PlmProductId = mi14.ProductId;
            inv.Spec = "256GB 黑色";
            inv.Unit = "台";
        }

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
            new WmsOutboundItem { ItemId = 1, OutboundId = 1, PlmProductId = 1, SkuCode = "IP15P-256-8", ProductName = "iPhone 15 Pro", Spec = "256GB 钛金色", Unit = "台", RequestedQty = 100, ShippedQty = 100, LocationId = 1 },
            new WmsOutboundItem { ItemId = 2, OutboundId = 2, PlmProductId = 2, SkuCode = "MI14-256-12", ProductName = "小米 14", Spec = "256GB 黑色", Unit = "台", RequestedQty = 200, ShippedQty = 0, LocationId = 2 }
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
                    StockType = "duty_paid", // FIX-09：在途归属权威来源，与 ASN-DEMO-0002 一致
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
                    StockType = "bonded", // FIX-09：保税头程，与 ASN-DEMO-0001 一致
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
    /// 存量库升级：给旧版链路出库单补齐平台订单号/货主字段，并按契约 Lines 补多商品明细。
    /// 只填空、不覆盖、不删除，保留主键避免关联断裂；新库首次 Seed 时出库单尚未创建，此处自然跳过。
    /// </summary>
    private static void MigrateChainEnrichment(WmsDbContext db)
    {
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var outbound = db.OutboundOrders.Include(x => x.Items)
                .FirstOrDefault(x => x.OutboundCode == DemoScenarioCatalog.OutboundCode(chain));
            if (outbound is null) continue;
            // 补维度字段（旧库这些列为 null/默认）
            if (string.IsNullOrWhiteSpace(outbound.PlatformOrderNo)) outbound.PlatformOrderNo = chain.ChainKey;
            if (!outbound.OwnerId.HasValue) outbound.OwnerId = DemoScenarioCatalog.OwnerId(chain);
            // 旧质检单编号别名就地迁移为链路派生号（保留主键）
            foreach (var qc in db.QcOrders.Where(x => x.RmaNo == DemoScenarioCatalog.RmaNo(chain) && x.QcNo.StartsWith("QC-DEMO-")))
                qc.QcNo = DemoScenarioCatalog.QcNo(chain);
            // 明细归一：把该出库单的明细收敛到契约 Lines —— 每个 SKU 恰好一行、数量为契约值。
            // 旧版"演示规格"行就地改为主 SKU（保留主键），多余重复行删除（演示数据无外部引用），缺行补建。
            var lines = DemoScenarioCatalog.Lines(chain);
            var items = outbound.Items.ToList();
            foreach (var line in lines)
            {
                var plm = DemoPlmCatalog.RequireSku(line.SkuCode);
                var matches = items.Where(x => x.Spec == line.SkuCode).ToList();
                var keeper = matches.FirstOrDefault()
                    ?? items.FirstOrDefault(x => x.Spec == "演示规格" || x.Spec == null);
                if (keeper is null)
                {
                    keeper = new WmsOutboundItem { OutboundId = outbound.OutboundId };
                    db.OutboundItems.Add(keeper);
                    items.Add(keeper);
                }
                keeper.Spec = line.SkuCode; keeper.SkuCode = line.SkuCode; keeper.PlmProductId = plm.ProductId;
                keeper.ProductName = plm.ProductName; keeper.Unit = "件";
                keeper.RequestedQty = line.Qty; keeper.ShippedQty = line.Qty;
                // 同 SKU 多余行删除
                foreach (var dup in matches.Where(x => x != keeper)) db.OutboundItems.Remove(dup);
            }
            // 契约未声明的遗留行（如旧自造 SKU）统一删除，保证明细与契约一致
            var allowed = lines.Select(x => x.SkuCode).ToHashSet();
            foreach (var stale in items.Where(x => !allowed.Contains(x.Spec ?? "")))
                db.OutboundItems.Remove(stale);
        }

        // 被拦截的拆单子单补货主（旧库该单无 SplitGroup/货主）
        var held = db.OutboundOrders.FirstOrDefault(x => x.OutboundCode == "OUT-DEMO-HOLD-0001");
        if (held is not null)
        {
            var heldChain = DemoScenarioCatalog.Completed;
            if (string.IsNullOrWhiteSpace(held.PlatformOrderNo)) held.PlatformOrderNo = heldChain.ChainKey;
            if (held.SplitGroup is null) held.SplitGroup = $"SPLIT-{heldChain.ChainKey}";
            if (!held.OwnerId.HasValue) held.OwnerId = DemoScenarioCatalog.OwnerId(heldChain);
        }

        // P1c：存量出库明细回填 SkuCode。
        // 优先按 PLM 商品 ID 从库存表取真实 SKU；回退按 Spec（旧版直接存 SKU）；
        // 基础种子（iPhone/小米）则从 DemoPlmCatalog 对齐已知 SKU，避免遗留空值。
        var skuByProduct = db.Inventories
            .Where(x => x.PlmProductId.HasValue && x.ProductCode != null)
            .GroupBy(x => x.PlmProductId!.Value)
            .ToDictionary(g => g.Key, g => g.First().ProductCode!);
        foreach (var item in db.OutboundItems.Where(x => x.SkuCode == null || x.SkuCode == ""))
        {
            if (!string.IsNullOrWhiteSpace(item.Spec) && DemoPlmCatalog.All.Any(x => x.SkuCode == item.Spec))
                item.SkuCode = item.Spec;
            else if (item.PlmProductId.HasValue && skuByProduct.TryGetValue(item.PlmProductId.Value, out var sku))
                item.SkuCode = sku;
            else if (item.PlmProductId == 1) item.SkuCode = "IP15P-256-8";
            else if (item.PlmProductId == 2) item.SkuCode = "MI14-256-12";
        }

        // 存量库升级：演示 ASN 的 HeadwayShipmentId 可能是脏值 0 或 NULL（早期种子未挂头程），
        // 导致「预约到货」看不出货从哪条头程来。按目的仓匹配演示头程单补挂，只填空不覆盖。
        var demoHeadway = db.HeadwayShipments.FirstOrDefault(x => x.ShipmentNo == "HW-DEMO-0003");
        if (demoHeadway is not null)
        {
            foreach (var asn in db.Asns.Where(x => x.AsnNo == "ASN-DEMO-0003" || x.AsnNo == "ASN-DEMO-0004").ToList())
            {
                // 0 是早期种子写入的脏值而非合法外键，与 NULL 一并视为未挂接
                if (asn.HeadwayShipmentId is null or 0) asn.HeadwayShipmentId = demoHeadway.ShipmentId;
            }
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

        // 存量库升级：库存里已存在但从未建档的 PLM 商品补跨境档案（iPhone/小米/麻辣条/柠檬酸）。
        // 之前这些 SKU 在库存与单据里可见、点进商品跨境档案却查不到，属于典型孤立数据。
        // 按 PlmProductId 幂等；只补档案不动库存，避免破坏库存汇总精确断言（MovementAndCrossSystemTests 700/600）。
        // PLM 3 刻意不建档（跨境申报拦截样例，见 CrossBorderOutboundTests）。
        // 注意：上面 T 恤/连衣裙的 Add 尚未 SaveChanges，PlmProductId 有唯一索引，
        // 故此处必须连同 EF 已跟踪的未保存实体一起判断，否则会重复插入撞 UNIQUE。
        var pendingPlmIds = db.ChangeTracker.Entries<WmsCustomsProduct>()
            .Where(x => x.State == EntityState.Added)
            .Select(x => x.Entity.PlmProductId)
            .ToHashSet();
        foreach (var plm in DemoPlmCatalog.All)
        {
            if (pendingPlmIds.Contains(plm.ProductId)) continue;
            if (db.CustomsProducts.Any(x => x.PlmProductId == plm.ProductId)) continue;
            db.CustomsProducts.Add(new WmsCustomsProduct
            {
                PlmProductId = plm.ProductId, ProductName = plm.ProductName, HsCode = plm.HsCode,
                DeclareNameZh = plm.DeclareNameZh, DeclareNameEn = plm.DeclareNameEn, Material = plm.Material,
                Usage = plm.Usage, OriginCountry = "CN", DeclareValue = plm.DeclareValue,
                GrossWeight = plm.GrossWeight, NetWeight = plm.NetWeight, Length = plm.Length,
                Width = plm.Width, Height = plm.Height,
                // 含锂电池的机型必须打电池标识，禁限运规则与清关申报都依赖它
                BatteryFlag = plm.CertificationJson.Contains("UN38.3"),
                HazardousFlag = false,
                CertificationJson = plm.CertificationJson, UpdatedAt = now,
            });
        }

        // 存量库升级：麻辣条 / 柠檬酸在 PLM 真实存在但 WMS 从无库存行，
        // 补演示库存让「商品 → 跨境档案 → 库存」三点可互查（此前只有档案没有货）。
        // 放 bondedWarehouse 且用 duty_paid 之外的状态，避免干扰仓 4 的 800 在途断言
        // 与 PLM 1/2 的 700/600 汇总断言（这两个商品无任何精确断言）。
        foreach (var plm in new[] { DemoPlmCatalog.Snack, DemoPlmCatalog.CitricAcid })
        {
            if (db.Inventories.Any(x => x.ProductCode == plm.SkuCode)) continue;
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = bondedWarehouse.WarehouseId, PlmProductId = plm.ProductId,
                ProductName = plm.ProductName, ProductCode = plm.SkuCode,
                Spec = plm.ProductId == DemoPlmCatalog.Snack.ProductId ? "100g 袋装" : "25kg 桶装",
                Unit = plm.ProductId == DemoPlmCatalog.Snack.ProductId ? "袋" : "桶",
                StockType = "inspect", Quantity = 120, LockedQuantity = 0, SafetyStock = 20,
                UpdatedAt = now,
            });
        }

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
                StockType = "bonded", // FIX-09：保税头程，与 ASN-DEMO-0003 一致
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
            // 阶段 3.4：StockType 计算属性不可入 EF 查询；按单值派生的双维度判重（st 为旧单值数据）。
            // 必须传入仓库 regime——与 SaveChanges 派生链同源，否则保税仓质量类会派生 none、
            // 与写入后被修正的 bonded 不一致，导致重复 Seed 误插入（幂等性被破坏）。
            var (stQuality, stCustoms) = Services.StockDimensionMapper.FromStockType(st.StockType, wh.CustomsRegime);
            if (db.Inventories.Any(x => x.WarehouseId == wh.WarehouseId && x.ProductCode == st.SkuCode
                && x.StockStatus == stQuality && x.CustomsStatus == stCustoms)) continue;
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
                    OwnerId = DemoScenarioCatalog.OwnerId(chain),
                    PlatformOrderNo = chain.ChainKey,
                    OmsOrderId = chain.ChainKey.GetHashCode(),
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
                // 一单多 SKU：按契约 Lines 展开真实 PLM 商品明细（混装链路 >1 行）。
                foreach (var line in DemoScenarioCatalog.Lines(chain))
                {
                    var lineProduct = DemoPlmCatalog.RequireSku(line.SkuCode);
                    db.OutboundItems.Add(new WmsOutboundItem
                    {
                        OutboundId = outbound.OutboundId, PlmProductId = lineProduct.ProductId,
                        SkuCode = line.SkuCode,
                        ProductName = lineProduct.ProductName, Spec = line.SkuCode, Unit = "件",
                        RequestedQty = line.Qty, ShippedQty = line.Qty,
                    });
                }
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
            // 阶段 3.4：stockType 改为双维度判重（两者都是 available，按监管状态区分）。
            var invCustoms = warehouseCode == "WH-CN-NINGBO" ? "bonded" : "duty_paid";
            var inv = db.Inventories.First(x => x.WarehouseId == wh.WarehouseId && x.ProductCode == chain.SkuCode
                && x.StockStatus == "available" && x.CustomsStatus == invCustoms);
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

            // B5 关联数据：头程/贴标/计费事件/账单全部按链路业务键派生，金额可逐笔追溯到真实业务单号。
            SeedChainOpsAndBilling(db, chain, wh, now);
        }
    }

    /// <summary>
    /// B5 全功能关联：为一条端到端链路生成头程单、贴标作业单、计费事件与账单。
    /// 所有单号由 ChainKey 派生，账单行 RefNo 指向真实出库单/头程单/库存键，金额=事件之和（自洽可追溯）。
    /// </summary>
    private static void SeedChainOpsAndBilling(WmsDbContext db, DemoScenarioCatalog.ScenarioChain chain,
        WmsWarehouse destWh, DateTime now)
    {
        var ownerId = DemoScenarioCatalog.OwnerId(chain);
        // ── 头程单：国内集货仓 → 链路目的海外仓，提单号与链路关联 ──
        var headwayNo = DemoScenarioCatalog.HeadwayNo(chain);
        if (!db.HeadwayShipments.Any(x => x.ShipmentNo == headwayNo))
        {
            var origin = db.Warehouses.FirstOrDefault(x => x.CountryCode == "CN" && x.WarehouseId != destWh.WarehouseId)
                ?? db.Warehouses.First();
            db.HeadwayShipments.Add(new WmsHeadwayShipment
            {
                ShipmentNo = headwayNo, TransportMode = chain.ChainKey == DemoScenarioCatalog.InTransit.ChainKey ? "air" : "sea",
                OriginWarehouseId = origin.WarehouseId, DestinationWarehouseId = destWh.WarehouseId,
                // FIX-09：与链路 ASN 库存属性一致（扣关链路保税，其余完税），作为在途权威来源。
                StockType = chain.ChainKey == DemoScenarioCatalog.Detained.ChainKey ? "bonded" : "duty_paid",
                Carrier = "SIM-MAERSK", VesselOrFlight = $"E2E-{chain.ChainKey}",
                BlNo = $"BL-{chain.ChainKey}", PackingListNo = $"PL-{chain.ChainKey}",
                PackageCount = 2, GrossWeight = 2.5m,
                DepartureAt = now.AddDays(-5), Eta = now.AddDays(10),
                Status = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? "closed" : "in_transit",
                Remark = $"E2E 头程 {chain.ChainKey}", CreatedAt = now.AddDays(-5),
            });
            db.SaveChanges();
        }

        // ── 头程单据链：货品明细 / 装箱单 / 提单 / ASN 全部挂到该头程单 ──
        // 之前只建了头程主单，点进去看不到装了什么、也没有对应装箱单与提单，属于典型孤立数据。
        // 全部按链路派生单号幂等，存量库重启也能补齐；数量取契约 Lines，与出库/订单明细同源。
        var headway = db.HeadwayShipments.FirstOrDefault(x => x.ShipmentNo == headwayNo);
        if (headway is not null)
        {
            var lines = DemoScenarioCatalog.Lines(chain);
            var packingListNo = $"PL-{chain.ChainKey}";
            var blNo = $"BL-{chain.ChainKey}";

            // 头程货品明细：每个 SKU 一行，箱数按数量折算
            if (!db.HeadwayItems.Any(x => x.ShipmentId == headway.ShipmentId))
            {
                foreach (var line in lines)
                {
                    var plm = DemoPlmCatalog.RequireSku(line.SkuCode);
                    db.HeadwayItems.Add(new WmsHeadwayItem
                    {
                        ShipmentId = headway.ShipmentId, PlmProductId = plm.ProductId,
                        ProductName = plm.ProductName, Quantity = line.Qty, PackageCount = 1,
                    });
                }
                db.SaveChanges();
            }

            // 装箱单 + 箱明细：每个 SKU 一箱，重量按商品档案毛/净重 × 数量自洽
            if (!db.PackingLists.Any(x => x.PackingListNo == packingListNo))
            {
                var packing = new WmsPackingList
                {
                    PackingListNo = packingListNo, HeadwayShipmentId = headway.ShipmentId,
                    WarehouseId = headway.OriginWarehouseId,
                    ContainerNo = $"CNTR-{chain.ChainKey}", PackageCount = lines.Count,
                    GrossWeight = 0m, Volume = 0m, Remark = $"E2E 装箱 {chain.ChainKey}",
                    CreatedAt = now.AddDays(-5),
                };
                var boxIndex = 1;
                foreach (var line in lines)
                {
                    var plm = DemoPlmCatalog.RequireSku(line.SkuCode);
                    var gross = Math.Round(plm.GrossWeight * line.Qty, 3);
                    var net = Math.Round(plm.NetWeight * line.Qty, 3);
                    packing.Items.Add(new WmsPackingItem
                    {
                        BoxNo = $"BOX-{chain.ChainKey}-{boxIndex:D2}", PlmProductId = plm.ProductId,
                        ProductName = plm.ProductName, ProductCode = plm.SkuCode,
                        Quantity = line.Qty, ReceivedQty = 0, GrossWeight = gross, NetWeight = net,
                    });
                    packing.GrossWeight += gross;
                    // 体积按外箱长宽高估算（cm³ → m³），保留 3 位
                    packing.Volume += Math.Round(plm.Length * plm.Width * plm.Height * line.Qty / 1_000_000m, 3);
                    boxIndex++;
                }
                db.PackingLists.Add(packing);
                db.SaveChanges();
            }

            // 提单：单号与头程单 BlNo 一致，空运链路用 AWB
            if (!db.BillOfLadings.Any(x => x.BlNo == blNo))
            {
                var isAir = headway.TransportMode == "air";
                db.BillOfLadings.Add(new WmsBillOfLading
                {
                    BlNo = blNo, BlType = isAir ? "AWB" : "MBL", HeadwayShipmentId = headway.ShipmentId,
                    Carrier = headway.Carrier, Shipper = "Octopus 集货仓",
                    Consignee = destWh.WarehouseName, IssueAt = now.AddDays(-5),
                    Status = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? "surrendered" : "issued",
                    Remark = $"E2E 提单 {chain.ChainKey}", CreatedAt = now.AddDays(-5),
                });
                db.SaveChanges();
            }

            // ASN：预约到货挂回该头程单，完结链路已完成收货、在途链路仍在预约
            var asnNo = $"ASN-{chain.ChainKey}";
            if (!db.Asns.Any(x => x.AsnNo == asnNo))
            {
                var asn = new WmsAsn
                {
                    AsnNo = asnNo, HeadwayShipmentId = headway.ShipmentId,
                    WarehouseId = destWh.WarehouseId,
                    StockType = chain.ChainKey == DemoScenarioCatalog.Detained.ChainKey ? "bonded" : "duty_paid",
                    ExpectedArrivalAt = headway.Eta ?? now.AddDays(10),
                    Status = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey ? "completed" : "scheduled",
                    Remark = $"E2E 预约到货 {chain.ChainKey}", CreatedAt = now.AddDays(-5),
                };
                var received = chain.ChainKey == DemoScenarioCatalog.Completed.ChainKey;
                foreach (var line in lines)
                {
                    var plm = DemoPlmCatalog.RequireSku(line.SkuCode);
                    asn.Items.Add(new WmsAsnItem
                    {
                        PlmProductId = plm.ProductId, ProductName = plm.ProductName, ProductCode = plm.SkuCode,
                        ExpectedQty = line.Qty, ReceivedQty = received ? line.Qty : 0m, DamageQty = 0m,
                    });
                }
                db.Asns.Add(asn);
                db.SaveChanges();
            }
        }

        // ── 贴标作业单：完结链路正常贴标，扣关链路退货换标（relabel）──
        var labelOrderNo = DemoScenarioCatalog.LabelOrderNo(chain);
        if (!db.LabelingOrders.Any(x => x.LabelOrderNo == labelOrderNo))
        {
            var plm = DemoPlmCatalog.RequireSku(chain.SkuCode);
            var isRelabel = chain.ChainKey == DemoScenarioCatalog.Detained.ChainKey;
            db.LabelingOrders.Add(new WmsLabelingOrder
            {
                LabelOrderNo = labelOrderNo, LabelType = isRelabel ? "relabel" : "label",
                WarehouseId = destWh.WarehouseId, PlmProductId = plm.ProductId, ProductName = plm.ProductName,
                FromFnsku = isRelabel ? $"OLD-{plm.SkuCode}" : null, ToFnsku = $"FNSKU-{plm.SkuCode}",
                Quantity = 2, Status = "done", ProcessedQty = 2,
                CreatedAt = now.AddDays(-4), CompletedAt = now.AddDays(-3),
            });
            db.SaveChanges();
        }

        // ── 计费事件：按契约 Charges 逐笔登记，RefNo 指向真实业务单号（幂等：fee+refType+refNo）──
        foreach (var ch in DemoScenarioCatalog.Charges(chain))
        {
            if (db.ChargeEvents.Any(x => x.FeeType == ch.FeeType && x.RefType == ch.RefType && x.RefNo == ch.RefNo)) continue;
            db.ChargeEvents.Add(new WmsChargeEvent
            {
                FeeType = ch.FeeType, RefType = ch.RefType, RefNo = ch.RefNo, OwnerId = ownerId,
                Qty = ch.Qty, Unit = ch.Unit, Amount = Math.Round(ch.Qty * ch.UnitPrice, 4),
                CurrencyCode = "CNY", OccurredAt = now.AddDays(-3),
            });
        }
        db.SaveChanges();

        // ── 账单：归集该链路的全部计费事件，金额=事件之和，账单行直达业务单号 ──
        var billNo = DemoScenarioCatalog.BillNo(chain);
        if (!db.BillingBills.Any(x => x.BillNo == billNo))
        {
            var evs = db.ChargeEvents.Where(x => x.OwnerId == ownerId
                && DemoScenarioCatalog.Charges(chain).Select(c => c.RefNo).Contains(x.RefNo)).ToList();
            if (evs.Count > 0)
            {
                var bill = new WmsBillingBill
                {
                    BillNo = billNo, OwnerId = ownerId, CurrencyCode = "CNY",
                    PeriodFrom = now.AddDays(-30), PeriodTo = now,
                    Status = chain.FinVoucherNo == null ? "draft" : "posted",
                    FinVoucherNo = chain.FinVoucherNo == null ? null : $"CBV-BILL-{chain.ChainKey}",
                    CreatedAt = now,
                };
                foreach (var ev in evs)
                {
                    bill.Items.Add(new WmsBillingBillItem
                    {
                        FeeType = ev.FeeType, RefType = ev.RefType, RefNo = ev.RefNo,
                        Qty = ev.Qty, Unit = ev.Unit, UnitPrice = ev.Qty == 0 ? 0 : Math.Round(ev.Amount / ev.Qty, 4),
                        OriginalAmount = ev.Amount, BaseAmount = ev.Amount, Rate = 1m,
                    });
                    ev.BilledBillId = -1; // 占位，账单落库后回填真实 BillId
                }
                bill.TotalOriginalAmount = Math.Round(bill.Items.Sum(x => x.OriginalAmount), 4);
                bill.TotalBaseAmount = bill.TotalOriginalAmount;
                db.BillingBills.Add(bill);
                db.SaveChanges();
                foreach (var ev in evs) ev.BilledBillId = bill.BillId;
                db.SaveChanges();
            }
        }
    }

    /// <summary>
    /// CB-01 跨境仓域列级自愈（ADR-007）：EnsureCreated 只对新库建全列，存量库需补齐仓库表跨境字段。
    /// </summary>
    /// <summary>
    /// YE-35 生产仓（仓库主管蔡明）：在原材料仓 WH-003 上补收货/质检/存储/退料/余料库位，
    /// 新建线边仓 WH-EY-LS（line_side）与工位库位、min/max 规则，并按五大环节落演示单据快照。
    ///
    /// 关键约束（保护既有齐套断言 rate=1 / complete=true）：
    /// - 绝不减少主仓 available 物料库存，只给主物料行分配存储库位（LocationId）；
    /// - 线边库存用 in_production（齐套排除）、收货待检用 inspect、退料用 return，均不计齐套；
    /// - 余料走独立台账（不占可用库存）；单据均为独立 CM- 段快照，不碰既有链路。
    /// 幂等：仓/库位/规则/库存按存在性判重，单据按业务键（单号）判重。
    /// </summary>
    public static void SeedCaiMingProductionWarehouse(WmsDbContext db)
    {
        var mainWh = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == DemoCompanyProfile.ProductionWarehouse.MainWarehouseCode);
        if (mainWh is null) return; // 基线仓未落地，跳过（下次启动补种）
        var now = DateTime.UtcNow;
        var cm = DemoCompanyProfile.WarehouseCaiMingUserId;

        // ── 1. 主仓库区 + 库位（收货/质检/存储 ABC/余料/退料/不良）──────────────
        long ZoneId(string code, string name, string type)
        {
            var z = db.Zones.FirstOrDefault(x => x.WarehouseId == mainWh.WarehouseId && x.ZoneCode == code);
            if (z is not null) return z.ZoneId;
            z = new WmsZone { WarehouseId = mainWh.WarehouseId, ZoneCode = code, ZoneName = name, ZoneType = type, Status = "active" };
            db.Zones.Add(z);
            db.SaveChanges();
            return z.ZoneId;
        }
        long LocId(string code, long zoneId, string? abc, decimal capacity)
        {
            var l = db.Locations.FirstOrDefault(x => x.WarehouseId == mainWh.WarehouseId && x.LocationCode == code);
            if (l is not null) return l.LocationId;
            l = new WmsLocation
            {
                WarehouseId = mainWh.WarehouseId, LocationCode = code, ZoneId = zoneId,
                Zone = code, Aisle = "01", Shelf = "01", Capacity = capacity, Status = "available", AbcClass = abc,
            };
            db.Locations.Add(l);
            db.SaveChanges();
            return l.LocationId;
        }

        var zReceive = ZoneId("CM-RECEIVE", "收货暂存区", "picking");
        var zQc = ZoneId("CM-QC", "质检区", "qc");
        var zStorage = ZoneId("CM-STORAGE", "存储区", "storage");
        var zRemnant = ZoneId("CM-REMNANT", "余料专属区", "storage");
        var zReturn = ZoneId("CM-RETURN", "待退料区", "returns");
        var zDefect = ZoneId("CM-DEFECT", "不良品区", "defect");

        var locRcv = LocId(DemoCompanyProfile.ProductionWarehouse.ReceivingLocation, zReceive, null, 5000);
        var locQc = LocId(DemoCompanyProfile.ProductionWarehouse.QcLocation, zQc, null, 3000);
        var locA = LocId(DemoCompanyProfile.ProductionWarehouse.StorageA, zStorage, "A", 8000);
        var locB = LocId(DemoCompanyProfile.ProductionWarehouse.StorageB, zStorage, "B", 6000);
        var locC = LocId(DemoCompanyProfile.ProductionWarehouse.StorageC, zStorage, "C", 6000);
        var locRemnant = LocId(DemoCompanyProfile.ProductionWarehouse.RemnantLocation, zRemnant, null, 2000);
        var locReturn = LocId(DemoCompanyProfile.ProductionWarehouse.ReturnLocation, zReturn, null, 3000);
        var locDefect = LocId(DemoCompanyProfile.ProductionWarehouse.DefectLocation, zDefect, null, 1000);

        // ── 2. 线边仓（line_side）+ 工位库位 ──────────────────────────────────
        var lineWh = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == DemoCompanyProfile.ProductionWarehouse.LineSideWarehouseCode);
        if (lineWh is null)
        {
            lineWh = new WmsWarehouse
            {
                WarehouseCode = DemoCompanyProfile.ProductionWarehouse.LineSideWarehouseCode,
                WarehouseName = DemoCompanyProfile.ProductionWarehouse.LineSideWarehouseName,
                Address = "易潮玩生产车间工位旁", Manager = DemoCompanyProfile.WarehouseCaiMingDisplayName,
                Status = "active", Remark = "产线线边仓，触发式拉动补料", CreatedAt = now,
                WarehouseType = "line_side", CountryCode = "CN", CurrencyCode = "CNY", TimeZone = "Asia/Shanghai",
            };
            db.Warehouses.Add(lineWh);
            db.SaveChanges();
        }
        long LineLocId(string code, string name)
        {
            var l = db.Locations.FirstOrDefault(x => x.WarehouseId == lineWh.WarehouseId && x.LocationCode == code);
            if (l is not null) return l.LocationId;
            l = new WmsLocation { WarehouseId = lineWh.WarehouseId, LocationCode = code, Zone = name, Aisle = "01", Shelf = "01", Capacity = 1000, Status = "available" };
            db.Locations.Add(l);
            db.SaveChanges();
            return l.LocationId;
        }
        var locLsIn = LineLocId(DemoCompanyProfile.ProductionWarehouse.LineInLocation, "车间接收位");
        var lineLocByCode = new Dictionary<string, long>
        {
            [DemoCompanyProfile.ProductionWarehouse.LineStation1] = LineLocId(DemoCompanyProfile.ProductionWarehouse.LineStation1, "注塑工位"),
            [DemoCompanyProfile.ProductionWarehouse.LineStation2] = LineLocId(DemoCompanyProfile.ProductionWarehouse.LineStation2, "组装工位"),
            [DemoCompanyProfile.ProductionWarehouse.LineStation3] = LineLocId(DemoCompanyProfile.ProductionWarehouse.LineStation3, "包装工位"),
        };

        // ── 3. 主物料行分配存储库位（只改 LocationId，不改数量，保护齐套）────────
        var storageByMaterial = new Dictionary<string, long>
        {
            ["MAT-EY-001"] = locA, ["MAT-EY-004"] = locA, ["MAT-EY-007"] = locA, // A 类快动（半成品白胚）
            ["MAT-EY-002"] = locB, ["MAT-EY-005"] = locB, ["MAT-EY-008"] = locB, // B 类中动（包装）
            ["MAT-EY-003"] = locC, ["MAT-EY-006"] = locC,                        // C 类慢动（贴纸）
        };
        foreach (var (code, locId) in storageByMaterial)
        {
            var inv = db.Inventories.FirstOrDefault(x => x.WarehouseId == mainWh.WarehouseId
                && x.ProductCode == code && x.StockStatus == "available" && x.CustomsStatus == "none");
            if (inv is not null && inv.LocationId is null)
            {
                inv.LocationId = locId;
                inv.UpdatedAt = now;
            }
        }
        db.SaveChanges();

        // 库存行幂等助手：按 (仓, 库位, 物料, 质量态) 判重，存在则跳过。
        void EnsureInv(long warehouseId, long? locationId, string code, string status, decimal qty)
        {
            var exists = db.Inventories.Any(x => x.WarehouseId == warehouseId && x.LocationId == locationId
                && x.ProductCode == code && x.StockStatus == status);
            if (exists) return;
            var mat = DemoCompanyProfile.RequireMaterial(code);
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = warehouseId, LocationId = locationId, PlmProductId = null,
                ProductName = mat.Name, ProductCode = code, Spec = $"{code} · {mat.Spec}", Unit = mat.Unit,
                StockStatus = status, CustomsStatus = "none", StockDimensionsPinned = true,
                Quantity = qty, LockedQuantity = 0, SafetyStock = 0, UpdatedAt = now,
            });
        }

        // ── 4. 线边 min/max 规则 + 线边在制库存 ───────────────────────────────
        foreach (var (locCode, matCode, min, max, mode) in DemoCompanyProfile.ProductionWarehouse.LineSideRules)
        {
            var locId = lineLocByCode[locCode];
            if (!db.LineSideRules.Any(x => x.LocationId == locId && x.MaterialCode == matCode))
            {
                var mat = DemoCompanyProfile.RequireMaterial(matCode);
                db.LineSideRules.Add(new WmsLineSideRule
                {
                    WarehouseId = lineWh.WarehouseId, LocationId = locId, MaterialCode = matCode,
                    MaterialName = mat.Name, Unit = mat.Unit, MinQty = min, MaxQty = max,
                    TriggerMode = mode, IsActive = true, CreatedAt = now, UpdatedAt = now,
                });
            }
        }
        foreach (var (locCode, matCode, qty) in DemoCompanyProfile.ProductionWarehouse.LineSideStock)
            EnsureInv(lineWh.WarehouseId, lineLocByCode[locCode], matCode, "in_production", qty);
        db.SaveChanges();

        // ── 5. 环节①：到货收货与上架（ASN / 差异收货 / 来料质检 / 待检库存）────
        if (!db.Asns.Any(x => x.AsnNo == DemoCompanyProfile.ProductionWarehouse.AsnNo))
        {
            var asn = new WmsAsn
            {
                AsnNo = DemoCompanyProfile.ProductionWarehouse.AsnNo, WarehouseId = mainWh.WarehouseId,
                StockType = "duty_paid", ExpectedArrivalAt = now.AddHours(-6), Status = "completed",
                Remark = "蔡明·到货收货（MAT-EY-001 短装 / MAT-EY-002 全收）", CreatedAt = now.AddHours(-8),
                Items =
                [
                    new() { ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-001").Name, ProductCode = "MAT-EY-001", ExpectedQty = 200, ReceivedQty = 180 },
                    new() { ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-002").Name, ProductCode = "MAT-EY-002", ExpectedQty = 150, ReceivedQty = 150 },
                ],
            };
            db.Asns.Add(asn);
            db.SaveChanges();

            // 短装差异（拍照留证在 Remark）：确认前不写可用库存。
            var asnItem1 = asn.Items[0];
            db.ReceivingDiffs.Add(new WmsReceivingDiff
            {
                AsnId = asn.AsnId, AsnItemId = asnItem1.ItemId, DiffType = "short", DiffQty = 20,
                Reason = "供应商短装，已拍照留证并通知采购索赔", Status = "confirmed",
                ConfirmedBy = cm, ConfirmedAt = now.AddHours(-5), CreatedAt = now.AddHours(-5),
            });

            // 两张收货入库单（收讫，待检）。
            var in1 = new WmsInboundOrder
            {
                InboundCode = DemoCompanyProfile.ProductionWarehouse.InboundNo1, InboundType = "purchase",
                WarehouseId = mainWh.WarehouseId, AsnId = asn.AsnId, StockType = "inspect", Status = "completed",
                Supplier = DemoCompanyProfile.RequireMaterial("MAT-EY-001").SupplierCode,
                Remark = "MAT-EY-001 短装收货 180/200", CreatedBy = cm, CreatedAt = now.AddHours(-6), ReceivedAt = now.AddHours(-5),
                Items = [new() { ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-001").Name, Spec = "MAT-EY-001", Unit = "只", ExpectedQty = 200, ReceivedQty = 180, LocationId = locQc }],
            };
            var in2 = new WmsInboundOrder
            {
                InboundCode = DemoCompanyProfile.ProductionWarehouse.InboundNo2, InboundType = "purchase",
                WarehouseId = mainWh.WarehouseId, AsnId = asn.AsnId, StockType = "inspect", Status = "completed",
                Supplier = DemoCompanyProfile.RequireMaterial("MAT-EY-002").SupplierCode,
                Remark = "MAT-EY-002 全收待检 150/150", CreatedBy = cm, CreatedAt = now.AddHours(-6), ReceivedAt = now.AddHours(-5),
                Items = [new() { ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-002").Name, Spec = "MAT-EY-002", Unit = "个", ExpectedQty = 150, ReceivedQty = 150, LocationId = locQc }],
            };
            db.InboundOrders.AddRange(in1, in2);
            db.SaveChanges();

            // 来料质检单（待检）：合格后由质检放行转可用并生成上架任务。
            db.QcOrders.AddRange(
                new WmsQcOrder
                {
                    QcNo = DemoCompanyProfile.ProductionWarehouse.IqcNo1, SourceType = "incoming",
                    SourceInboundId = in1.InboundId, WarehouseId = mainWh.WarehouseId, LocationId = locQc,
                    ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-001").Name, ProductCode = "MAT-EY-001",
                    Quantity = 180, AcceptedQty = 0, RejectedQty = 0, Status = "pending",
                    Inspector = DemoCompanyProfile.WarehouseCaiMingDisplayName, CreatedAt = now.AddHours(-4),
                },
                new WmsQcOrder
                {
                    QcNo = DemoCompanyProfile.ProductionWarehouse.IqcNo2, SourceType = "incoming",
                    SourceInboundId = in2.InboundId, WarehouseId = mainWh.WarehouseId, LocationId = locQc,
                    ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-002").Name, ProductCode = "MAT-EY-002",
                    Quantity = 150, AcceptedQty = 0, RejectedQty = 0, Status = "pending",
                    Inspector = DemoCompanyProfile.WarehouseCaiMingDisplayName, CreatedAt = now.AddHours(-4),
                });
            db.SaveChanges();
        }
        // 待检库存（inspect，不计齐套）。
        EnsureInv(mainWh.WarehouseId, locQc, "MAT-EY-001", "inspect", 180);
        EnsureInv(mainWh.WarehouseId, locQc, "MAT-EY-002", "inspect", 150);
        db.SaveChanges();

        // ── 6. 环节②：齐套发料波次 WV-CM-001（WO-EY-002 已交接快照）────────────
        if (!db.PickWaves.Any(x => x.WaveNo == DemoCompanyProfile.ProductionWarehouse.WaveNo))
        {
            var wo = DemoCompanyProfile.FindProductionOrder(DemoCompanyProfile.ProductionWarehouse.ReturnWorkOrderCode)!;
            var wave = new WmsPickWave
            {
                WaveNo = DemoCompanyProfile.ProductionWarehouse.WaveNo, WarehouseId = mainWh.WarehouseId,
                MesWorkOrderId = DemoCompanyProfile.WorkOrderIdFor(wo.Code), WorkOrderCode = wo.Code,
                SkuCode = wo.SkuCode, ProductName = "童趣系列·霹雳赛车", PlannedQty = wo.PlannedQty,
                Status = "handed_over", FeedDocNo = DemoCompanyProfile.ProductionWarehouse.FeedDocNo,
                CreatedBy = cm, CreatedAt = now.AddHours(-3), HandoverAt = now.AddHours(-2),
                Remark = "配套拣选波次·交接区扫投料单逐件确认，单料量一致放行",
            };
            foreach (var line in DemoCompanyProfile.Manufacturing.First(m => m.SkuCode == wo.SkuCode).Lines)
            {
                var required = DemoCompanyProfile.MaterialRequirementFor(wo.SkuCode, line.MaterialCode, wo.PlannedQty);
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                wave.Items.Add(new WmsPickWaveItem
                {
                    MaterialCode = line.MaterialCode, MaterialName = mat.Name, Unit = mat.Unit,
                    RequiredQty = required, PickedQty = required, LockedQty = 0, RemnantQty = 0,
                    SourceLocationId = storageByMaterial.GetValueOrDefault(line.MaterialCode), ScannedAt = now.AddHours(-2),
                });
            }
            db.PickWaves.Add(wave);
            db.SaveChanges();
        }
        // 车间接收位 LS-IN：WO-EY-002 超耗未退的 5.3 辆白胚仍在制待查（in_production，不计齐套）。
        EnsureInv(lineWh.WarehouseId, locLsIn, "MAT-EY-004", "in_production", 5.3m);
        db.SaveChanges();

        // ── 7. 环节④：退料 RT-CM-001（超耗待原因）+ 余料赋码 + 待退料区库存 ────
        if (!db.MaterialReturns.Any(x => x.ReturnNo == DemoCompanyProfile.ProductionWarehouse.ReturnNo))
        {
            var wo = DemoCompanyProfile.FindProductionOrder(DemoCompanyProfile.ProductionWarehouse.ReturnWorkOrderCode)!;
            var completed = DemoCompanyProfile.ProductionWarehouse.ReturnCompletedQty;
            var ret = new WmsMaterialReturn
            {
                ReturnNo = DemoCompanyProfile.ProductionWarehouse.ReturnNo, WarehouseId = mainWh.WarehouseId,
                MesWorkOrderId = DemoCompanyProfile.WorkOrderIdFor(wo.Code), WorkOrderCode = wo.Code,
                Workshop = wo.Workshop, CompletedQty = completed, Status = "receiving",
                CreatedBy = cm, CreatedAt = now.AddHours(-1),
                Remark = "WO-EY-002 完工 90 辆退料·MAT-EY-004 超耗待车间说明原因",
            };
            foreach (var line in DemoCompanyProfile.Manufacturing.First(m => m.SkuCode == wo.SkuCode).Lines)
            {
                var issued = DemoCompanyProfile.MaterialRequirementFor(wo.SkuCode, line.MaterialCode, wo.PlannedQty);
                var consumed = DemoCompanyProfile.MaterialRequirementFor(wo.SkuCode, line.MaterialCode, completed);
                var expected = Math.Max(0, issued - consumed);
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                // 演示实退：MAT-EY-004 只退 5（超耗 5.3）；MAT-EY-005 退 10.2（其中余料 2）；MAT-EY-006 退 10.1。
                var returned = line.MaterialCode == "MAT-EY-004" ? 5m : expected;
                var remnantQty = line.MaterialCode == "MAT-EY-005" ? 2m : 0m;
                var diff = returned - expected;
                ret.Items.Add(new WmsMaterialReturnItem
                {
                    MaterialCode = line.MaterialCode, MaterialName = mat.Name, Unit = mat.Unit,
                    IssuedQty = issued, ConsumedQty = consumed, ExpectedRemnantQty = expected,
                    ReturnedQty = returned, DiffQty = diff, OverConsumption = diff < 0,
                    OverConsumptionReason = null, RemnantQty = remnantQty,
                    RemnantCode = remnantQty > 0 ? DemoCompanyProfile.ProductionWarehouse.RemnantCode : null,
                    ReceivedAt = now.AddMinutes(-40),
                });
            }
            db.MaterialReturns.Add(ret);
            db.SaveChanges();
        }
        // 余料台账：MAT-EY-005 边角余料 2 套已赋码入专属货位（独立台账，不占可用库存）。
        if (!db.Remnants.Any(x => x.RemnantCode == DemoCompanyProfile.ProductionWarehouse.RemnantCode))
        {
            var mat = DemoCompanyProfile.RequireMaterial("MAT-EY-005");
            db.Remnants.Add(new WmsRemnant
            {
                RemnantCode = DemoCompanyProfile.ProductionWarehouse.RemnantCode, MaterialCode = "MAT-EY-005",
                MaterialName = mat.Name, Spec = "吸塑裁切余料·可再利用", Unit = mat.Unit,
                Quantity = 2, ReservedQty = 0, WarehouseId = mainWh.WarehouseId, LocationId = locRemnant,
                SourceReturnNo = DemoCompanyProfile.ProductionWarehouse.ReturnNo, Status = "in_stock",
                CreatedAt = now.AddMinutes(-30), UpdatedAt = now.AddMinutes(-30),
            });
            db.SaveChanges();
        }
        // 待退料区 return 态库存（实物快照，不计齐套）：MAT-EY-004=5 / MAT-EY-005=8.2 / MAT-EY-006=10.1。
        EnsureInv(mainWh.WarehouseId, locReturn, "MAT-EY-004", "return", 5m);
        EnsureInv(mainWh.WarehouseId, locReturn, "MAT-EY-005", "return", 8.2m);
        EnsureInv(mainWh.WarehouseId, locReturn, "MAT-EY-006", "return", 10.1m);
        db.SaveChanges();

        // 上架任务 PT-CM-001：退料回库（MAT-EY-006 从待退料区回存储 C 位，转可用）。
        if (!db.PutawayTasks.Any(x => x.TaskNo == DemoCompanyProfile.ProductionWarehouse.PutawayNo))
        {
            var mat = DemoCompanyProfile.RequireMaterial("MAT-EY-006");
            db.PutawayTasks.Add(new WmsPutawayTask
            {
                TaskNo = DemoCompanyProfile.ProductionWarehouse.PutawayNo, WarehouseId = mainWh.WarehouseId,
                SourceType = "return", SourceRefNo = DemoCompanyProfile.ProductionWarehouse.ReturnNo,
                ProductCode = "MAT-EY-006", ProductName = mat.Name, Spec = $"{mat.Code} · {mat.Spec}", Unit = mat.Unit,
                Quantity = 10.1m, FromLocationId = locReturn, RecommendedLocationId = locC,
                Status = "pending", Remark = "退料回库·先扫库位码再扫物料码", CreatedAt = now.AddMinutes(-20),
            });
            db.SaveChanges();
        }

        // ── 8. 环节③：线边 JIT 补料工单（LS-01 低于触发线已生成）──────────────
        if (!db.JitReplenishments.Any(x => x.JitNo == DemoCompanyProfile.ProductionWarehouse.JitNo))
        {
            var rule = db.LineSideRules.First(x => x.MaterialCode == "MAT-EY-001"
                && x.LocationId == lineLocByCode[DemoCompanyProfile.ProductionWarehouse.LineStation1]);
            db.JitReplenishments.Add(new WmsJitReplenishment
            {
                JitNo = DemoCompanyProfile.ProductionWarehouse.JitNo, SourceWarehouseId = mainWh.WarehouseId,
                TargetWarehouseId = lineWh.WarehouseId, TargetLocationId = rule.LocationId,
                MaterialCode = "MAT-EY-001", MaterialName = rule.MaterialName, Unit = rule.Unit,
                Quantity = rule.MaxQty - 30m, TriggerType = "min_max", TriggerRefNo = $"RULE-{rule.RuleId}",
                Status = "pending", CreatedAt = now.AddMinutes(-15),
                Remark = "线边存量 30 低于触发线 50，补至 200",
            });
            db.SaveChanges();
        }

        // ── 9. 环节⑤：ABC 循环盘点（昨日已闭环 + 今日差异待确认）+ 调整单 ──────
        // 昨日调整单 ADJ-CM-000（已应用快照；为保护齐套与幂等，种子不实际扣减主仓可用）。
        if (!db.StockAdjusts.Any(x => x.AdjustNo == DemoCompanyProfile.ProductionWarehouse.AdjustNoHistory))
        {
            var adj = new WmsStockAdjust
            {
                AdjustNo = DemoCompanyProfile.ProductionWarehouse.AdjustNoHistory, WarehouseId = mainWh.WarehouseId,
                SourceType = "cycle_count", SourceRefNo = DemoCompanyProfile.ProductionWarehouse.CountNoHistory,
                Status = "applied", CreatedBy = cm, CreatedAt = now.AddDays(-1), AppliedBy = cm, AppliedAt = now.AddDays(-1),
                Remark = "昨日 A 类盘点差异调整（MAT-EY-004 漏出库 -1）",
                Items =
                [
                    new() { LocationId = locA, ProductCode = "MAT-EY-004", ProductName = DemoCompanyProfile.RequireMaterial("MAT-EY-004").Name, Unit = "辆", DiffQty = -1, Reason = "missed_outbound", RefDocNo = "OUT-LS-001" },
                ],
            };
            db.StockAdjusts.Add(adj);
            db.SaveChanges();
        }
        var adjHistory = db.StockAdjusts.First(x => x.AdjustNo == DemoCompanyProfile.ProductionWarehouse.AdjustNoHistory);

        // A 类库位上的物料（循环盘点对象）。
        var aClassMaterials = new[] { "MAT-EY-001", "MAT-EY-004", "MAT-EY-007" };
        void SeedCount(string countNo, DateTime due, string status, decimal diffMat004, string? reason, long? adjustId, DateTime createdAt)
        {
            if (db.CycleCounts.Any(x => x.CountNo == countNo)) return;
            var count = new WmsCycleCount
            {
                CountNo = countNo, WarehouseId = mainWh.WarehouseId, AbcClass = "A",
                FrequencyDays = DemoCompanyProfile.ProductionWarehouse.CycleFrequencyDays("A"),
                DueDate = due, Status = status, CreatedBy = cm, CreatedAt = createdAt,
                ClosedAt = status == "closed" ? createdAt.AddHours(2) : null,
                Remark = "A 类快动品每日循环盘点",
            };
            foreach (var code in aClassMaterials)
            {
                var book = DemoCompanyProfile.TotalMaterialPurchased(code);
                var diff = code == "MAT-EY-004" ? diffMat004 : 0m;
                var mat = DemoCompanyProfile.RequireMaterial(code);
                count.Items.Add(new WmsCycleCountItem
                {
                    LocationId = locA, LocationCode = DemoCompanyProfile.ProductionWarehouse.StorageA,
                    ProductCode = code, ProductName = mat.Name, Unit = mat.Unit,
                    BookQty = book, ActualQty = book + diff, DiffQty = diff,
                    DiffReason = diff != 0 ? reason : null,
                    RefDocNo = diff != 0 && reason is not null ? "OUT-LS-001" : null,
                    CountedBy = cm, CountedAt = createdAt.AddHours(1),
                    AdjustId = diff != 0 ? adjustId : null,
                });
            }
            db.CycleCounts.Add(count);
            db.SaveChanges();
        }
        SeedCount(DemoCompanyProfile.ProductionWarehouse.CountNoHistory, now.AddDays(-1).Date, "closed", -1m, "missed_outbound", adjHistory.AdjustId, now.AddDays(-1));
        SeedCount(DemoCompanyProfile.ProductionWarehouse.CountNoToday, now.Date, "diff_pending", -2m, null, null, now.AddHours(-1));

        Console.WriteLine("[WmsDbSeeder] YE-35 生产仓（蔡明）种子完成：仓/库位/线边规则 + 五大环节单据快照（幂等）");
    }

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
    LeadTimeDaysOverride INTEGER NULL,
    ShippingCostOverride DECIMAL(18,4) NULL,
    TaxRateOverride DECIMAL(18,4) NULL,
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

            // CB-38：单据文档中心统一归档表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_document (
    DocumentId INTEGER PRIMARY KEY AUTOINCREMENT,
    DocNo TEXT NOT NULL,
    DocType TEXT NOT NULL DEFAULT 'other',
    RefType TEXT NOT NULL DEFAULT 'MANUAL',
    RefNo TEXT NULL,
    FileName TEXT NOT NULL DEFAULT '',
    FileUrl TEXT NOT NULL DEFAULT '',
    MimeType TEXT NULL,
    FileSize INTEGER NULL,
    OwnerId INTEGER NULL,
    WarehouseId INTEGER NULL,
    CountryCode TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'archived',
    TagsJson TEXT NULL,
    UploadedBy TEXT NULL,
    CreatedAt TEXT NOT NULL,
    ArchivedAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_document_no ON wms_document(DocNo);
CREATE INDEX IF NOT EXISTS IX_wms_document_type_ref ON wms_document(DocType, RefNo);";
                cmd.ExecuteNonQuery();
            }

            // CB-39：审计事件与统一域事件表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_audit_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    Tenant TEXT NOT NULL DEFAULT 'octopus',
    System TEXT NOT NULL DEFAULT 'octopus-wms',
    UserId TEXT NOT NULL DEFAULT 'anonymous',
    Operation TEXT NOT NULL DEFAULT '',
    Method TEXT NOT NULL DEFAULT '',
    Path TEXT NOT NULL DEFAULT '',
    Params TEXT NOT NULL DEFAULT '{}',
    Result TEXT NOT NULL DEFAULT '',
    Status INTEGER NOT NULL DEFAULT 200,
    Error TEXT NULL,
    OwnerId INTEGER NULL,
    CountryCode TEXT NULL,
    WarehouseId INTEGER NULL,
    OccurredAt TEXT NOT NULL,
    CostMs INTEGER NOT NULL DEFAULT 0,
    TraceId TEXT NOT NULL DEFAULT ''
);
CREATE INDEX IF NOT EXISTS IX_wms_audit_time_user ON wms_audit_event(OccurredAt, UserId);
CREATE TABLE IF NOT EXISTS wms_domain_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    EventType TEXT NOT NULL,
    Severity TEXT NOT NULL DEFAULT 'warning',
    RefType TEXT NOT NULL DEFAULT '',
    RefNo TEXT NOT NULL DEFAULT '',
    OwnerId INTEGER NULL,
    PayloadJson TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'open',
    TraceId TEXT NOT NULL DEFAULT '',
    CreatedAt TEXT NOT NULL,
    ClosedAt TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_domain_event_type_status ON wms_domain_event(EventType, Status);";
                cmd.ExecuteNonQuery();
            }

            // 跨系统回调持久发件箱
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_outbox_message (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Target TEXT NOT NULL,
    Path TEXT NOT NULL,
    PayloadJson TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    Attempts INTEGER NOT NULL DEFAULT 0,
    NextAttemptAtUtc TEXT NOT NULL,
    LastError TEXT NULL,
    CreatedAt TEXT NOT NULL,
    DeliveredAt TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_outbox_status_next ON wms_outbox_message(Status, NextAttemptAtUtc);";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_stock_reservation (
    CrmContractId INTEGER NOT NULL CONSTRAINT PK_wms_stock_reservation PRIMARY KEY,
    ReservedAt TEXT NOT NULL
);";
                cmd.ExecuteNonQuery();
            }

            // CB-33：仓储计费引擎（规则/账单/账单行/计费事件）
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_billing_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleName TEXT NOT NULL DEFAULT '',
    FeeType TEXT NOT NULL DEFAULT 'storage',
    ChargeBasis TEXT NOT NULL DEFAULT 'volume',
    UnitPrice DECIMAL(18,4) NOT NULL DEFAULT 0,
    CurrencyCode TEXT NOT NULL DEFAULT 'CNY',
    MinQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    OwnerId INTEGER NULL,
    EffectiveFrom TEXT NULL,
    EffectiveTo TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_billing_rule_type_owner ON wms_billing_rule(FeeType, OwnerId, IsActive);
CREATE TABLE IF NOT EXISTS wms_billing_bill (
    BillId INTEGER PRIMARY KEY AUTOINCREMENT,
    BillNo TEXT NOT NULL,
    OwnerId INTEGER NULL,
    CurrencyCode TEXT NOT NULL DEFAULT 'CNY',
    PeriodFrom TEXT NOT NULL,
    PeriodTo TEXT NOT NULL,
    TotalOriginalAmount DECIMAL(18,4) NOT NULL DEFAULT 0,
    TotalBaseAmount DECIMAL(18,4) NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'draft',
    FinVoucherNo TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_billing_bill_no ON wms_billing_bill(BillNo);
CREATE TABLE IF NOT EXISTS wms_billing_bill_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    BillId INTEGER NOT NULL,
    FeeType TEXT NOT NULL DEFAULT '',
    RefType TEXT NOT NULL DEFAULT '',
    RefNo TEXT NOT NULL DEFAULT '',
    Qty DECIMAL(18,4) NOT NULL DEFAULT 0,
    Unit TEXT NOT NULL DEFAULT '',
    UnitPrice DECIMAL(18,4) NOT NULL DEFAULT 0,
    OriginalAmount DECIMAL(18,4) NOT NULL DEFAULT 0,
    BaseAmount DECIMAL(18,4) NOT NULL DEFAULT 0,
    Rate DECIMAL(18,6) NOT NULL DEFAULT 1,
    RuleId INTEGER NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_billing_item_bill ON wms_billing_bill_item(BillId);
CREATE TABLE IF NOT EXISTS wms_charge_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    FeeType TEXT NOT NULL DEFAULT '',
    RefType TEXT NOT NULL DEFAULT '',
    RefNo TEXT NOT NULL DEFAULT '',
    OwnerId INTEGER NULL,
    Qty DECIMAL(18,4) NOT NULL DEFAULT 0,
    Unit TEXT NOT NULL DEFAULT '',
    Amount DECIMAL(18,4) NOT NULL DEFAULT 0,
    CurrencyCode TEXT NOT NULL DEFAULT 'CNY',
    OccurredAt TEXT NOT NULL,
    BilledBillId INTEGER NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_charge_event_type_ref ON wms_charge_event(FeeType, RefNo);";
                cmd.ExecuteNonQuery();
            }

            // CB-40：用户数据权限范围
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_user_scope (
    ScopeId INTEGER PRIMARY KEY AUTOINCREMENT,
    UmcUserId INTEGER NOT NULL,
    ScopeType TEXT NOT NULL DEFAULT 'allow',
    OwnerId INTEGER NULL,
    CountryCode TEXT NULL,
    WarehouseId INTEGER NULL,
    ShopId TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_user_scope_user ON wms_user_scope(UmcUserId);";
                cmd.ExecuteNonQuery();
            }

            // CB-30：退货质检单与明细
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_qc_order (
    QcOrderId INTEGER PRIMARY KEY AUTOINCREMENT,
    QcNo TEXT NOT NULL,
    RmaNo TEXT NULL,
    WarehouseId INTEGER NOT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL DEFAULT '',
    ProductCode TEXT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    Grade TEXT NULL,
    DefectJson TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    Inspector TEXT NULL,
    OwnerId INTEGER NULL,
    CreatedAt TEXT NOT NULL,
    GradedAt TEXT NULL,
    RelistedAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_qc_order_no ON wms_qc_order(QcNo);
CREATE TABLE IF NOT EXISTS wms_qc_order_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    QcOrderId INTEGER NOT NULL,
    SerialNo TEXT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL DEFAULT '',
    Grade TEXT NULL,
    DefectNote TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_qc_item_order ON wms_qc_order_item(QcOrderId);";
                cmd.ExecuteNonQuery();
            }

            // CB-24：出库拦截流水
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_outbound_intercept (
    InterceptId INTEGER PRIMARY KEY AUTOINCREMENT,
    OutboundId INTEGER NOT NULL,
    Type TEXT NOT NULL DEFAULT '',
    PayloadJson TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'applied',
    OperatorId INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_outbound_intercept_outbound ON wms_outbound_intercept(OutboundId);";
                cmd.ExecuteNonQuery();
            }

            // CB-15：补货建议表
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_replenishment_suggestion (
    SuggestionId INTEGER PRIMARY KEY AUTOINCREMENT,
    SuggestionNo TEXT NOT NULL,
    PlmProductId INTEGER NULL,
    Sku TEXT NOT NULL DEFAULT '',
    ProductName TEXT NOT NULL DEFAULT '',
    SourceWarehouseId INTEGER NOT NULL,
    TargetWarehouseId INTEGER NOT NULL,
    AvgDailySales DECIMAL(18,4) NOT NULL DEFAULT 0,
    LeadTimeDays INTEGER NOT NULL DEFAULT 7,
    SafetyStock DECIMAL(18,4) NOT NULL DEFAULT 0,
    AvailableQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    InTransitQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    SuggestedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ReasonJson TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'draft',
    OwnerId INTEGER NULL,
    StockType TEXT NOT NULL DEFAULT 'duty_paid',
    TransferId INTEGER NULL,
    GeneratedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_replenishment_no ON wms_replenishment_suggestion(SuggestionNo);
CREATE TABLE IF NOT EXISTS wms_rma (
    RmaId INTEGER PRIMARY KEY AUTOINCREMENT,
    RmaNo TEXT NOT NULL,
    AfterSaleNo TEXT NULL,
    PlatformOrderNo TEXT NULL,
    OriginalOutboundCode TEXT NULL,
    WarehouseId INTEGER NOT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL DEFAULT '',
    SkuCode TEXT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    Reason TEXT NOT NULL DEFAULT '',
    ReturnAddress TEXT NULL,
    ReturnCountryCode TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'estimated',
    AppointmentAt TEXT NULL,
    Carrier TEXT NULL,
    ReturnTrackingNo TEXT NULL,
    InboundCode TEXT NULL,
    InboundId INTEGER NULL,
    Note TEXT NULL,
    CreatedAt TEXT NOT NULL,
    ClosedAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_rma_no ON wms_rma(RmaNo);
CREATE INDEX IF NOT EXISTS IX_wms_rma_after_sale ON wms_rma(AfterSaleNo);
CREATE TABLE IF NOT EXISTS wms_after_sale_sync (
    SyncId INTEGER PRIMARY KEY AUTOINCREMENT,
    AfterSaleNo TEXT NOT NULL,
    AfterSaleType TEXT NOT NULL DEFAULT '',
    SkuCode TEXT NULL,
    PlmProductId INTEGER NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    Direction TEXT NOT NULL DEFAULT 'none',
    AdjustedQty DECIMAL(18,4) NULL,
    Status TEXT NOT NULL DEFAULT 'applied',
    Error TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_after_sale_sync_no ON wms_after_sale_sync(AfterSaleNo);";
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

            // 阶段 2：出库单跨境字段外挂表（存量库补建；新库 EnsureCreated 已按模型建表）
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_outbound_customs_info (
    OutboundId INTEGER PRIMARY KEY,
    DeclareInfoJson TEXT NULL,
    PackageWeight DECIMAL(18,4) NOT NULL DEFAULT 0,
    PackageVolume DECIMAL(18,4) NOT NULL DEFAULT 0,
    ParcelCount INTEGER NOT NULL DEFAULT 1,
    DestinationCountry TEXT NULL,
    Incoterm TEXT NOT NULL DEFAULT 'DDP',
    CurrencyCode TEXT NULL,
    EstimatedTaxAmount DECIMAL(18,4) NOT NULL DEFAULT 0,
    TaxQuoteJson TEXT NULL,
    UpdatedAt TEXT NULL,
    FOREIGN KEY (OutboundId) REFERENCES wms_outbound_order(OutboundId) ON DELETE CASCADE
);";
                cmd.ExecuteNonQuery();
            }

            // YE-35 生产仓域（蔡明）：上架 / 拣选波次 / 线边规则 / JIT / 退料 / 余料 / 循环盘点 / 调整单
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS wms_putaway_task (
    PutawayId INTEGER PRIMARY KEY AUTOINCREMENT,
    TaskNo TEXT NOT NULL,
    WarehouseId INTEGER NOT NULL,
    SourceType TEXT NOT NULL DEFAULT 'qc',
    SourceRefNo TEXT NULL,
    PlmProductId INTEGER NULL,
    ProductCode TEXT NOT NULL,
    ProductName TEXT NOT NULL,
    Spec TEXT NULL,
    Unit TEXT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    FromLocationId INTEGER NULL,
    RecommendedLocationId INTEGER NOT NULL,
    ActualLocationId INTEGER NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    OperatorId INTEGER NULL,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL,
    CompletedAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_putaway_task_no ON wms_putaway_task(TaskNo);
CREATE INDEX IF NOT EXISTS IX_wms_putaway_task_wh_status ON wms_putaway_task(WarehouseId, Status);
CREATE TABLE IF NOT EXISTS wms_pick_wave (
    WaveId INTEGER PRIMARY KEY AUTOINCREMENT,
    WaveNo TEXT NOT NULL,
    WarehouseId INTEGER NOT NULL,
    MesWorkOrderId INTEGER NULL,
    WorkOrderCode TEXT NOT NULL,
    SkuCode TEXT NOT NULL,
    ProductName TEXT NOT NULL,
    PlannedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'released',
    FeedDocNo TEXT NULL,
    CreatedBy INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    HandoverAt TEXT NULL,
    Remark TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_pick_wave_no ON wms_pick_wave(WaveNo);
CREATE INDEX IF NOT EXISTS IX_wms_pick_wave_wo_status ON wms_pick_wave(WorkOrderCode, Status);
CREATE TABLE IF NOT EXISTS wms_pick_wave_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    WaveId INTEGER NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Unit TEXT NULL,
    RequiredQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    PickedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    SourceLocationId INTEGER NULL,
    RemnantQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    RemnantId INTEGER NULL,
    LockedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ScannedAt TEXT NULL
);
CREATE TABLE IF NOT EXISTS wms_line_side_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    WarehouseId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Unit TEXT NULL,
    MinQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    MaxQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    TriggerMode TEXT NOT NULL DEFAULT 'two_bin',
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_line_side_rule_loc_mat ON wms_line_side_rule(LocationId, MaterialCode);
CREATE TABLE IF NOT EXISTS wms_jit_replenishment (
    JitId INTEGER PRIMARY KEY AUTOINCREMENT,
    JitNo TEXT NOT NULL,
    SourceWarehouseId INTEGER NOT NULL,
    TargetWarehouseId INTEGER NOT NULL,
    TargetLocationId INTEGER NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Unit TEXT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    TriggerType TEXT NOT NULL DEFAULT 'min_max',
    TriggerRefNo TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    OperatorId INTEGER NULL,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL,
    DeliveredAt TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_jit_replenishment_no ON wms_jit_replenishment(JitNo);
CREATE INDEX IF NOT EXISTS IX_wms_jit_replenishment_wh_status ON wms_jit_replenishment(TargetWarehouseId, Status);
CREATE TABLE IF NOT EXISTS wms_material_return (
    ReturnId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnNo TEXT NOT NULL,
    WarehouseId INTEGER NOT NULL,
    MesWorkOrderId INTEGER NULL,
    WorkOrderCode TEXT NOT NULL,
    Workshop TEXT NOT NULL,
    CompletedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'requested',
    CreatedBy INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    ClosedAt TEXT NULL,
    Remark TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_material_return_no ON wms_material_return(ReturnNo);
CREATE INDEX IF NOT EXISTS IX_wms_material_return_wo_status ON wms_material_return(WorkOrderCode, Status);
CREATE TABLE IF NOT EXISTS wms_material_return_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReturnId INTEGER NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Unit TEXT NULL,
    IssuedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ConsumedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ExpectedRemnantQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ReturnedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    DiffQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    OverConsumption INTEGER NOT NULL DEFAULT 0,
    OverConsumptionReason TEXT NULL,
    RemnantQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    RemnantCode TEXT NULL,
    ReceivedAt TEXT NULL
);
CREATE TABLE IF NOT EXISTS wms_remnant (
    RemnantId INTEGER PRIMARY KEY AUTOINCREMENT,
    RemnantCode TEXT NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Spec TEXT NULL,
    Unit TEXT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    ReservedQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    WarehouseId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    SourceReturnNo TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'in_stock',
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_remnant_code ON wms_remnant(RemnantCode);
CREATE INDEX IF NOT EXISTS IX_wms_remnant_mat_status ON wms_remnant(MaterialCode, Status);
CREATE TABLE IF NOT EXISTS wms_cycle_count (
    CountId INTEGER PRIMARY KEY AUTOINCREMENT,
    CountNo TEXT NOT NULL,
    WarehouseId INTEGER NOT NULL,
    AbcClass TEXT NOT NULL DEFAULT 'A',
    FrequencyDays INTEGER NOT NULL DEFAULT 1,
    DueDate TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'open',
    CreatedBy INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    ClosedAt TEXT NULL,
    Remark TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_cycle_count_no ON wms_cycle_count(CountNo);
CREATE INDEX IF NOT EXISTS IX_wms_cycle_count_wh_status_due ON wms_cycle_count(WarehouseId, Status, DueDate);
CREATE TABLE IF NOT EXISTS wms_cycle_count_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    CountId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    LocationCode TEXT NOT NULL,
    PlmProductId INTEGER NULL,
    ProductCode TEXT NULL,
    ProductName TEXT NOT NULL,
    Unit TEXT NULL,
    BookQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    ActualQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    DiffQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    DiffReason TEXT NULL,
    RefDocNo TEXT NULL,
    CountedBy INTEGER NULL,
    CountedAt TEXT NULL,
    AdjustId INTEGER NULL
);
CREATE TABLE IF NOT EXISTS wms_stock_adjust (
    AdjustId INTEGER PRIMARY KEY AUTOINCREMENT,
    AdjustNo TEXT NOT NULL,
    WarehouseId INTEGER NOT NULL,
    SourceType TEXT NOT NULL DEFAULT 'cycle_count',
    SourceRefNo TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    CreatedBy INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    AppliedBy INTEGER NULL,
    AppliedAt TEXT NULL,
    Remark TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_wms_stock_adjust_no ON wms_stock_adjust(AdjustNo);
CREATE INDEX IF NOT EXISTS IX_wms_stock_adjust_wh_status ON wms_stock_adjust(WarehouseId, Status);
CREATE TABLE IF NOT EXISTS wms_stock_adjust_item (
    AdjustItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    AdjustId INTEGER NOT NULL,
    LocationId INTEGER NULL,
    PlmProductId INTEGER NULL,
    ProductCode TEXT NULL,
    ProductName TEXT NOT NULL,
    Unit TEXT NULL,
    DiffQty DECIMAL(18,4) NOT NULL DEFAULT 0,
    Reason TEXT NULL,
    RefDocNo TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_wms_location_wh_code ON wms_location(WarehouseId, LocationCode);";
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
                // 阶段 3：库存双维度。存量库默认空串，便于回填 WHERE 命中；新库由实体初始化器+SaveChanges 派生填值。
                ("wms_inventory", "StockStatus", "TEXT NOT NULL DEFAULT ''"),
                ("wms_inventory", "CustomsStatus", "TEXT NOT NULL DEFAULT ''"),
                ("wms_inbound_order", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("wms_inbound_order", "MesPurchaseCode", "TEXT NULL"),
                ("wms_inbound_order", "MesSupplierId", "INTEGER NULL"),
                ("wms_inbound_order", "PurchaseAmount", "DECIMAL(18,4) NULL"),
                ("wms_inbound_item", "MesPurchaseItemId", "INTEGER NULL"),
                ("wms_inbound_item", "PurchaseUnitPrice", "DECIMAL(18,4) NULL"),
                ("wms_qc_order", "SourceType", "TEXT NOT NULL DEFAULT 'return'"),
                ("wms_qc_order", "SourceInboundId", "INTEGER NULL"),
                ("wms_qc_order", "SourceInboundItemId", "INTEGER NULL"),
                ("wms_qc_order", "TargetStockType", "TEXT NULL"),
                ("wms_qc_order", "AcceptedQty", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_qc_order", "RejectedQty", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_qc_order", "CompletedAt", "TEXT NULL"),
                ("wms_qc_order", "LocationId", "INTEGER NULL"),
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
                // FIX-07 贸易术语：DDP / DDU，存量单据补列后按 DDP 兼容既有口径
                ("wms_outbound_order", "Incoterm", "TEXT NOT NULL DEFAULT 'DDP'"),
                ("wms_headway_shipment", "Incoterm", "TEXT NOT NULL DEFAULT 'DDP'"),
                // FIX-09 头程在途库存属性权威来源：默认 unknown，不臆断为完税
                ("wms_headway_shipment", "StockType", "TEXT NOT NULL DEFAULT 'unknown'"),
                // FIX-08 逆向跨境退货：四类退货模型 + 进口报关 + 退税处理，保守默认 local_return / 不计退税
                ("wms_rma", "ReturnMode", "TEXT NOT NULL DEFAULT 'local_return'"),
                ("wms_rma", "TaxHandling", "TEXT NOT NULL DEFAULT 'none'"),
                ("wms_rma", "DeclaredValue", "DECIMAL(18,4) NULL"),
                ("wms_rma", "Currency", "TEXT NULL"),
                ("wms_rma", "HsCode", "TEXT NULL"),
                ("wms_rma", "CustomsRegime", "TEXT NOT NULL DEFAULT '9610'"),
                ("wms_rma", "ImportCustomsDocId", "INTEGER NULL"),
                ("wms_rma", "RepairOutboundCode", "TEXT NULL"),
                // CB-25 税费预估：原币 + 预估值 + 快照
                ("wms_outbound_order", "CurrencyCode", "TEXT NULL"),
                ("wms_outbound_order", "EstimatedTaxAmount", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_outbound_order", "TaxQuoteJson", "TEXT NULL"),
                // CB-36 跨境看板：库龄分桶 + 履约时效
                ("wms_inventory", "FirstReceivedAt", "TEXT NULL"),
                ("wms_inventory", "LastReceivedAt", "TEXT NULL"),
                ("wms_inventory", "LastMoveAt", "TEXT NULL"),
                ("wms_inventory", "AverageCost", "DECIMAL(18,6) NOT NULL DEFAULT 0"),
                ("wms_bonded_ledger", "UnitCost", "DECIMAL(18,6) NOT NULL DEFAULT 0"),
                ("wms_bonded_ledger", "Amount", "DECIMAL(18,4) NOT NULL DEFAULT 0"),
                ("wms_transfer", "UnitCost", "DECIMAL(18,6) NOT NULL DEFAULT 0"),
                ("wms_outbound_order", "PromiseDays", "INTEGER NOT NULL DEFAULT 7"),
                ("wms_outbound_order", "DeliveredAt", "TEXT NULL"),
                // CB-24 出库拦截 / 合拆单
                ("wms_outbound_order", "OmsOrderId", "INTEGER NULL"),
                ("wms_outbound_order", "PlatformOrderNo", "TEXT NULL"),
                ("wms_outbound_order", "HoldStatus", "TEXT NOT NULL DEFAULT 'none'"),
                ("wms_outbound_order", "HoldReason", "TEXT NULL"),
                ("wms_outbound_order", "HoldAt", "TEXT NULL"),
                ("wms_outbound_order", "AddressChangeJson", "TEXT NULL"),
                ("wms_outbound_order", "OriginalShipAddress", "TEXT NULL"),
                ("wms_outbound_order", "MergedFromOutboundId", "INTEGER NULL"),
                ("wms_outbound_order", "SplitGroup", "TEXT NULL"),
                ("wms_outbound_order", "OwnerId", "INTEGER NULL"),
                // P1c：出库明细精确到 PLM SKU
                ("wms_outbound_item", "SkuCode", "TEXT NULL"),
                // 阶段 0.3：履约打分口径可配置，存量规则表补三列（null = 走 FulfillmentDefaults 兜底）
                ("wms_fulfillment_rule", "LeadTimeDaysOverride", "INTEGER NULL"),
                ("wms_fulfillment_rule", "ShippingCostOverride", "DECIMAL(18,4) NULL"),
                ("wms_fulfillment_rule", "TaxRateOverride", "DECIMAL(18,4) NULL"),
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

    /// <summary>
    /// 与 OMS 锁库演示单据对齐的 WMS 成品库存（幂等业务键 WH-YIWU-01 + SKU）。
    /// 库存量给足、WMS 自身冻结量为 0，锁库数量完全来自 OMS 订单锁库凭证，便于验证跨系统下钻。
    /// </summary>
    public static void SeedOmsOrderLockDemoStocks(WmsDbContext db)
    {
        const string whCode = "WH-YIWU-01";
        var wh = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == whCode);
        if (wh == null)
        {
            wh = new WmsWarehouse
            {
                WarehouseCode = whCode,
                WarehouseName = "义乌成品仓",
                WarehouseType = "domestic",
                CountryCode = "CN",
                CurrencyCode = "CNY",
                Status = "active",
                Remark = "OMS 订单模拟锁库演示仓（易潮玩成品）",
                CreatedAt = DateTime.UtcNow,
            };
            db.Warehouses.Add(wh);
            db.SaveChanges();
        }
        var now = DateTime.UtcNow;
        foreach (var (sku, name, series, _, cost) in DemoCompanyProfile.Products)
        {
            if (db.Inventories.Any(i => i.WarehouseId == wh.WarehouseId && i.ProductCode == sku)) continue;
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = wh.WarehouseId,
                ProductCode = sku,
                ProductName = name,
                Spec = series,
                Unit = "件",
                StockStatus = StockStatuses.Available,
                CustomsStatus = CustomsStatuses.DutyPaid,
                Quantity = 100,
                LockedQuantity = 0,
                SafetyStock = 10,
                AverageCost = cost,
                UpdatedAt = now,
                FirstReceivedAt = now,
                LastReceivedAt = now,
            });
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

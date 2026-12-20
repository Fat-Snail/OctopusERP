using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using OctopusCommon.Seeding;
using OctopusMES.Api.Services;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OctopusMES.Api.Persistence;

public static class MesDbSeeder
{
    public static void Seed(MesDbContext db)
    {
        // P12 后新增 mes_garment_team / mes_garment_schedule 表。
        // 旧 octopus_mes.db 文件下 EnsureCreated 不会增量加表，此处补齐避免崩溃。
        EnsureGarmentTablesExist(db);

        // 列级自愈：B/C/D/E 阶段新增字段(LeaderUmcUserId, OrderId, CustomerId 等)
        // 在已存在的旧表上做 ALTER TABLE ADD COLUMN
        EnsureCompatibleSchema(db);

        // 服装排程种子在 SyncUsers 检查之前调用 — 即使主种子已存在也会幂等补充
        TrySeedGarmentScheduleSafe(db);

        // 主种子 gate：检测 admin (UmcUserId=1) 是否存在；不存在才走下面的全量主种子。
        // 注意：服装组长用 UmcUserId 100-105，不会与 admin/zhangsan/lisi(1/2/3) 冲突
        var hasMainSeed = db.SyncUsers.Any(u => u.UmcUserId == 1);
        if (!hasMainSeed)
        {
            SeedMainData(db);
        }

        // 服装组长 SyncUser 缓存(幂等：以 UmcUserId=100 为 marker) — 主种子后再补
        TrySeedGarmentLeadersSafe(db);

        // 通用离散制造主数据演示种子（幂等）
        EnsureDiscreteManufacturingCapabilities(db);
        TryExtendResourceCalendarsSafe(db);

        // P16：幂等绑定演示供应商到 UMC 用户（sub 2/3），供供应商门户"仅本人"过滤
        BindPortalSuppliers(db);
        // P16：供应商门户报价/资质演示种子（幂等）
        SeedPortalContent(db);
        // 易潮玩演示：带品类标签的上游供应商（幂等，从共享契约取值）
        SeedCompanyProfileSuppliers(db);
        // 易潮玩采购链：采购单(关联供应商) + 镜像 BOM 快照（幂等）
        SeedChiChaoWanPurchases(db);
        // YE-34：盲盒采购询价（RFQ 分项阶梯报价）+ 模具台账 + 交期里程碑 + IQC（幂等）
        SeedChiChaoWanRfq(db);
        // 易潮玩生产链：生产工单 + 工序报工（幂等，完工后由 WMS 完工入库回链）
        SeedChiChaoWanProduction(db);
        // YE-28 补齐：易潮玩通用排程（资源/日历/生产订单/工序任务/已发布排程计划/时段），供 /scheduling 看板展示
        SeedChiChaoWanScheduling(db);
        // 存量库自愈：早期种子把三张 WO-EY 写成「已完成」，按契约纠正为「已排产待开工」
        ReconcileChiChaoWanWorkOrderState(db);
        // MRP 页面演示快照：引用当前 MES 产品 + BOM 物料，不依赖外部系统即时在线
        SeedMrpDemo(db);
    }

    /// <summary>
    /// MRP 页面可浏览的种子快照。固定 RunCode 幂等；只引用当前 MES 产品/BOM 的物料，
    /// 不代表 OMS/WMS 实时库存，但结构与真实 MrpRunResult 一致，可查看、可释放。
    /// </summary>
    public static void SeedMrpDemo(MesDbContext db)
    {
        var now = DateTime.UtcNow;
        if (!db.MrpRuns.Any(x => x.RunCode == "MRP-DEMO-001"))
        {
            var product = db.Products.Include(x => x.Boms).ThenInclude(x => x.Items)
                .FirstOrDefault(x => x.ProductCode == "MC-FRXX-LM-054-A" && x.Status == "active");
            var bom = product?.Boms.Where(x => x.Status == "active").OrderByDescending(x => x.BomId).FirstOrDefault();
            if (product is not null && bom is not null)
            {
                var due = now.Date.AddDays(20);
                var suggestions = DemoMrpSuggestions(product, bom, 2000m, 0m, 500m, 1500m, due,
                    new Dictionary<string, decimal> { ["MAT-EY-001"] = 600m, ["MAT-EY-002"] = 600m, ["MAT-EY-003"] = 1200m },
                    "演示：销售需求 2000，可用 0，在制 500");
                AddMrpDemoRun(db, "MRP-DEMO-001", now.AddDays(-2), "completed", 1, suggestions, [], 1);
            }
        }
        if (!db.MrpRuns.Any(x => x.RunCode == "MRP-DEMO-002"))
        {
            var product = db.Products.Include(x => x.Boms).ThenInclude(x => x.Items)
                .FirstOrDefault(x => x.ProductCode == "TQ-ETWJ-QC-044-1" && x.Status == "active");
            var bom = product?.Boms.Where(x => x.Status == "active").OrderByDescending(x => x.BomId).FirstOrDefault();
            if (product is not null && bom is not null)
            {
                var due = now.Date.AddDays(12);
                var suggestions = DemoMrpSuggestions(product, bom, 300m, 50m, 100m, 150m, due,
                    new Dictionary<string, decimal> { ["MAT-EY-004"] = 40m, ["MAT-EY-005"] = 40m, ["MAT-EY-006"] = 200m },
                    "演示：销售需求 300，可用 50，在制 100");
                AddMrpDemoRun(db, "MRP-DEMO-002", now.AddDays(-1), "partial", 2, suggestions,
                    ["演示：销售需求行 SO-DEMO-UNMAPPED / SKU-NOT-FOUND 未匹配到 MES 产品，未参与净算"], 1);
            }
        }
    }

    private static List<MrpSuggestion> DemoMrpSuggestions(
        MesProduct product, MesBom bom, decimal demandQty, decimal onHand, decimal openSupply,
        decimal netMake, DateTime due, Dictionary<string, decimal> materialStock, string reason)
    {
        var suggestions = new List<MrpSuggestion>
        {
            new("make", product.ProductCode, product.ProductName, "件", demandQty, onHand, openSupply,
                netMake, due, reason),
        };
        foreach (var line in bom.Items.OrderBy(x => x.LineNo))
        {
            var required = line.Quantity * (1m + line.LossRate) * netMake;
            var stock = materialStock.GetValueOrDefault(line.MaterialCode, 0m);
            var shortage = Math.Ceiling(Math.Max(0m, required - stock));
            if (shortage > 0)
                suggestions.Add(new MrpSuggestion("buy", line.MaterialCode, line.MaterialName, null,
                    required, stock, 0m, shortage, null,
                    $"演示：BOM 展开需求 {required:0.##}，可用库存 {stock:0.##} 后的采购缺口"));
        }
        return suggestions;
    }

    private static void AddMrpDemoRun(
        MesDbContext db, string runCode, DateTime asOf, string status, int demandLineCount,
        List<MrpSuggestion> suggestions, List<string> warnings, long createdBy)
    {
        var run = new MesMrpRun
        {
            RunCode = runCode, AsOfUtc = asOf, Status = status, DemandLineCount = demandLineCount,
            SuggestionCount = suggestions.Count, WarningsJson = JsonSerializer.Serialize(warnings),
            CreatedBy = createdBy, CreatedAt = asOf,
        };
        db.MrpRuns.Add(run);
        db.SaveChanges();
        run.ResultJson = JsonSerializer.Serialize(new MrpRunResult(run.RunId, run.RunCode, run.AsOfUtc,
            run.Status, run.DemandLineCount, suggestions, warnings));
        db.SaveChanges();
    }

    /// <summary>
    /// 存量库自愈：契约把 WO-EY 工单修正为 scheduled（已排产待开工、完工数 0、无实际起止、
    /// 工序报工为 0）后，把旧库里仍为 completed 的这几张演示工单及其排产生产订单/工序任务
    /// 对齐契约口径（只动仍处于旧 completed 状态的演示记录，幂等，不动人工单据与时段）。
    /// </summary>
    public static void ReconcileChiChaoWanWorkOrderState(MesDbContext db)
    {
        var now = DateTime.UtcNow;
        var changed = 0;

        foreach (var spec in DemoCompanyProfile.ProductionOrders)
        {
            if (spec.Status == "completed") continue; // 契约本身就是已完成 → 无需纠正

            var wo = db.WorkOrders.Include(w => w.Processes)
                .FirstOrDefault(w => w.WorkOrderCode == spec.Code);
            if (wo is not null && wo.Status == "completed")
            {
                wo.Status = spec.Status;
                wo.CompletedQty = spec.CompletedQty;
                wo.PlannedStart = DateTime.Parse(spec.PlannedStart, CultureInfo.InvariantCulture);
                wo.PlannedEnd = DateTime.Parse(spec.PlannedEnd, CultureInfo.InvariantCulture);
                wo.ActualStart = null;
                wo.ActualEnd = null;
                wo.LeadTimeHr = null;
                wo.ScheduleVarianceHr = null;
                wo.UpdatedAt = now;

                foreach (var proc in wo.Processes)
                {
                    proc.Status = "pending";
                    proc.StartedAt = null;
                    proc.FinishedAt = null;
                    proc.ActualCycleSec = 0;
                    proc.QualifiedQty = 0;
                    proc.DefectQty = 0;
                    proc.ReworkQty = 0;
                    proc.DowntimeMinutes = 0;
                    proc.DowntimeReason = null;
                    proc.Remark = $"计划工序：标准节拍 {proc.StandardCycleSec}s，待开工";
                }
                changed++;
            }

            var orderCode = $"PRD-{spec.Code}";
            var order = db.ProductionOrders.Include(o => o.Tasks)
                .FirstOrDefault(o => o.ProductionOrderCode == orderCode);
            if (order is not null && order.Status == "completed")
            {
                order.Status = "released";
                order.CompletedQty = 0;
                order.UpdatedAt = now;
                foreach (var task in order.Tasks)
                {
                    task.Status = "pending";
                    task.CompletedQty = 0;
                    task.ActualStart = null;
                    task.ActualEnd = null;
                }
                changed++;
            }
        }

        if (changed > 0)
        {
            db.SaveChanges();
            Console.WriteLine($"[MesDbSeeder] 易潮玩工单状态自愈：{changed} 条已从 completed 纠正为 scheduled/released（待开工）");
        }
    }

    /// <summary>
    /// 易潮玩上游供应商（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）：包装/半成品/贴纸三类。
    /// 幂等：以 SupplierCode（SUP-EY-）判定，存在即跳过；独立编号段不碰 SUP-001~004 断言。
    /// </summary>
    public static void SeedCompanyProfileSuppliers(MesDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = false;
        foreach (var (code, name, category) in DemoCompanyProfile.Suppliers)
        {
            if (db.Suppliers.Any(s => s.SupplierCode == code)) continue;
            db.Suppliers.Add(new MesSupplier
            {
                SupplierCode = code,
                SupplierName = name,
                Category = category,
                ContactName = "业务联系人",
                Status = "active",
                Level = 3,
                Remark = $"易潮玩上游供应商·{DemoCompanyProfile.SupplierCategories.Normalize(category)}",
                CreatedAt = now,
            });
            added = true;
        }
        if (added) db.SaveChanges();
    }

    /// <summary>
    /// 易潮玩采购单（契约 Purchases）：5 张 PO 对应 5 家供应商，审批通过后生成 WMS 入库单。
    /// 幂等：以 PurchaseCode（PO-EY-）判定；固定 PurchaseId 9401+，WmsInboundOrderId 9501+ 与 WMS 跨库对齐。
    /// 同时按契约 ManufacturingSpec 落地 MES 侧 BOM 快照（MesProduct + MesBom + MesBomItem），
    /// 使 MES 本地即可按 BOM 领料，不必等待 PLM 同步；键 ProductCode=SkuCode、Version=BOM 版本。
    /// </summary>
    public static void SeedChiChaoWanPurchases(MesDbContext db)
    {
        var now = DateTime.UtcNow;

        // 1) MES 侧 BOM 快照：ProductCode=SkuCode，Version=制造版本（与 PLM 同步写入同键，避免重复）
        foreach (var mfg in DemoCompanyProfile.Manufacturing)
        {
            var product = db.Products.FirstOrDefault(p => p.ProductCode == mfg.SkuCode && p.Version == mfg.Version);
            if (product == null)
            {
                product = new MesProduct
                {
                    ProductCode = mfg.SkuCode,
                    ProductName = DemoCompanyProfile.RequireProduct(mfg.SkuCode).ProductName,
                    Version = mfg.Version,
                    Status = "active",
                    CreatedAt = now,
                };
                db.Products.Add(product);
                db.SaveChanges();
            }
            if (db.Boms.Any(b => b.ProductId == product.ProductId && b.Version == mfg.Version)) continue;

            var bom = new MesBom
            {
                ProductId = product.ProductId,
                BomCode = $"BOM-EY-{mfg.SkuCode}-{mfg.Version}",
                Version = mfg.Version,
                Status = "active",
                CreatedAt = now,
            };
            var lineNo = 1;
            foreach (var line in mfg.Lines)
            {
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                bom.Items.Add(new MesBomItem
                {
                    LineNo = lineNo++,
                    MaterialCode = line.MaterialCode,
                    MaterialName = mat.Name,
                    Quantity = line.Quantity,
                    LossRate = line.LossRate,
                });
            }
            db.Boms.Add(bom);
        }
        db.SaveChanges();

        // 2) 采购单 + 明细
        foreach (var po in DemoCompanyProfile.Purchases)
        {
            if (db.PurchaseOrders.Any(p => p.PurchaseCode == po.Code)) continue;

            var supplier = db.Suppliers.FirstOrDefault(s => s.SupplierCode == po.SupplierCode);
            if (supplier == null) continue; // 供应商种子未落地，跳过（下次启动补种）

            var purchaseId = DemoCompanyProfile.PurchaseIdFor(po.Code);
            if (purchaseId != 0 && db.PurchaseOrders.Any(p => p.PurchaseId == purchaseId)) purchaseId = 0;
            var delivery = DateTime.Parse(po.ExpectedDelivery, CultureInfo.InvariantCulture);
            var order = new MesPurchaseOrder
            {
                PurchaseId = purchaseId,
                PurchaseCode = po.Code,
                SupplierId = supplier.SupplierId,
                Status = po.Status,
                TotalAmount = DemoCompanyProfile.PurchaseAmount(po),
                Currency = "CNY",
                ExpectedDelivery = delivery,
                OaApprovalId = null,
                WmsInboundOrderId = po.Status == "approved" ? DemoCompanyProfile.InboundIdFor(po.Code) : null,
                Remark = $"易潮玩备料采购·{supplier.SupplierName}",
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            foreach (var line in po.Lines)
            {
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                order.Items.Add(new MesPurchaseItem
                {
                    ProductName = mat.Name,
                    Spec = $"{line.MaterialCode} · {mat.Spec}",
                    Unit = mat.Unit,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    Amount = Math.Round(line.Quantity * line.UnitPrice, 2),
                    Remark = $"品类 {mat.Category}",
                });
            }
            db.PurchaseOrders.Add(order);
        }
        db.SaveChanges();
        Console.WriteLine($"[MesDbSeeder] 易潮玩采购种子完成：{DemoCompanyProfile.Purchases.Length} 张 PO + {DemoCompanyProfile.Manufacturing.Length} 份 BOM 快照（幂等）");
    }

    /// <summary>
    /// YE-34 盲盒采购询价演示种子（契约 RfqDemo）：
    /// RFQ 单头 + 2 条询价行（公仔白模 / 包装套件）→ A/B/C 三家盲盒综合厂分项报价（每家 3 行 × 4 档阶梯价）
    /// → 模具台账 3 条（含隐藏款独立模）→ PO-EY-003/002 交期里程碑 → IQC 检验 2 条（含刮花补货异常）。
    /// 幂等：RFQ 按 RfqCode、报价按 (RfqId, SupplierId)、模具按 ToolingCode、里程碑按 (PurchaseId, Sequence)、
    /// IQC 按 InspectionCode 判重。
    /// </summary>
    public static void SeedChiChaoWanRfq(MesDbContext db)
    {
        var now = DateTime.UtcNow;

        // 1) RFQ 单头 + 询价行
        var rfq = db.Rfqs.Include(x => x.Items).FirstOrDefault(x => x.RfqCode == DemoCompanyProfile.RfqDemo.RfqCode);
        if (rfq == null)
        {
            var required = DateTime.Parse(DemoCompanyProfile.RfqDemo.RequiredDate, CultureInfo.InvariantCulture);
            rfq = new MesRfq
            {
                RfqCode = DemoCompanyProfile.RfqDemo.RfqCode,
                Title = DemoCompanyProfile.RfqDemo.Title,
                BuyerId = DemoCompanyProfile.BuyerLiMeiUserId,
                RequiredDate = required,
                EstFirstBatchQty = DemoCompanyProfile.RfqDemo.EstFirstBatchQty,
                EstAnnualQty = DemoCompanyProfile.RfqDemo.EstAnnualQty,
                Status = DemoCompanyProfile.RfqDemo.Status,
                Remark = DemoCompanyProfile.RfqDemo.Remark,
                CreatedBy = DemoCompanyProfile.BuyerLiMeiUserId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            var lineNo = 1;
            foreach (var item in DemoCompanyProfile.RfqDemo.Items)
            {
                var mat = DemoCompanyProfile.RequireMaterial(item.MaterialCode);
                rfq.Items.Add(new MesRfqItem
                {
                    LineNo = lineNo++,
                    MaterialCode = item.MaterialCode,
                    MaterialName = mat.Name,
                    Unit = item.Unit,
                    Quantity = item.Quantity,
                    SpecJson = item.SpecJson,
                    RequiredDate = required,
                    Remark = item.Remark,
                });
            }
            db.Rfqs.Add(rfq);
            db.SaveChanges();
        }

        // 2) 供应商分项报价（含 4 档阶梯价）
        var itemByMaterial = rfq.Items.ToDictionary(i => i.MaterialCode, i => i.RfqItemId);
        foreach (var sq in DemoCompanyProfile.RfqDemo.Quotes)
        {
            var supplier = db.Suppliers.FirstOrDefault(s => s.SupplierCode == sq.SupplierCode);
            if (supplier == null) continue; // 供应商种子未落地，跳过（下次启动补种）
            if (db.RfqQuotes.Any(q => q.RfqId == rfq.RfqId && q.SupplierId == supplier.SupplierId)) continue;

            var quote = new MesRfqQuote
            {
                RfqId = rfq.RfqId,
                SupplierId = supplier.SupplierId,
                Status = "submitted",
                TaxIncluded = sq.TaxIncluded,
                FreightIncluded = sq.FreightIncluded,
                QuoteRemark = sq.QuoteRemark,
                InvitedAt = now.AddDays(-3),
                QuotedAt = now.AddDays(-2),
                ValidUntil = DateTime.Parse(sq.ValidUntil, CultureInfo.InvariantCulture),
                DeliveryDays = sq.DeliveryDays,
            };
            foreach (var line in sq.Lines)
            {
                if (!itemByMaterial.TryGetValue(line.MaterialCode, out var itemId)) continue;
                // 基准单价取首单量（5000 套）命中的档位，作为无阶梯命中时的回退
                var basePrice = line.Tiers
                    .FirstOrDefault(t => t.MinQty <= DemoCompanyProfile.RfqDemo.EstFirstBatchQty && (t.MaxQty == null || DemoCompanyProfile.RfqDemo.EstFirstBatchQty <= t.MaxQty))?.UnitPrice
                    ?? line.Tiers[^1].UnitPrice;
                quote.Lines.Add(new MesRfqQuoteLine
                {
                    RfqItemId = itemId,
                    CostType = line.CostType,
                    ItemName = line.ItemName,
                    SpecText = line.SpecText,
                    UnitPrice = basePrice,
                    Quantity = 1m, // 报价行数量为单套用量
                    Unit = "套",
                    TaxIncluded = line.TaxIncluded,
                    FreightIncluded = line.FreightIncluded,
                    Note = line.Note,
                    Amount = basePrice,
                    Tiers = line.Tiers.Select(t => new MesRfqQuoteTier
                    {
                        MinQty = t.MinQty,
                        MaxQty = t.MaxQty,
                        UnitPrice = t.UnitPrice,
                    }).ToList(),
                });
            }
            var perSet = quote.Lines.Sum(l =>
                RfqService.ResolveUnitPrice(l.Tiers, l.UnitPrice, DemoCompanyProfile.RfqDemo.EstFirstBatchQty) * Math.Max(0.0001m, l.Quantity));
            quote.TotalAmount = Math.Round(perSet * DemoCompanyProfile.RfqDemo.EstFirstBatchQty, 4, MidpointRounding.AwayFromZero);
            db.RfqQuotes.Add(quote);
        }
        db.SaveChanges();

        // 3) 模具台账（含隐藏款独立模）
        foreach (var t in DemoCompanyProfile.RfqDemo.Toolings)
        {
            if (db.Toolings.Any(x => x.ToolingCode == t.Code)) continue;
            var supplierId = t.SupplierCode == null
                ? (long?)null
                : db.Suppliers.Where(s => s.SupplierCode == t.SupplierCode).Select(s => (long?)s.SupplierId).FirstOrDefault();
            db.Toolings.Add(new MesTooling
            {
                ToolingCode = t.Code,
                Name = t.Name,
                ToolingType = t.ToolingType,
                MaterialCode = t.MaterialCode,
                SupplierId = supplierId,
                Ownership = t.Ownership,
                AmortizeMode = t.AmortizeMode,
                Cost = t.Cost,
                AmortizedQty = t.AmortizedQty,
                LifeShots = t.LifeShots,
                UsedShots = t.UsedShots,
                Status = t.Status,
                Remark = t.Remark,
                CreatedBy = DemoCompanyProfile.BuyerLiMeiUserId,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        db.SaveChanges();

        // 4) 采购单交期里程碑（按 PurchaseCode 挂 PO）
        foreach (var m in DemoCompanyProfile.RfqDemo.Milestones)
        {
            var purchase = db.PurchaseOrders.FirstOrDefault(p => p.PurchaseCode == m.PurchaseCode);
            if (purchase == null) continue;
            if (db.PurchaseMilestones.Any(x => x.PurchaseId == purchase.PurchaseId && x.Sequence == m.Sequence)) continue;
            db.PurchaseMilestones.Add(new MesPurchaseMilestone
            {
                PurchaseId = purchase.PurchaseId,
                Sequence = m.Sequence,
                Name = m.Name,
                PlannedDate = DateTime.Parse(m.PlannedDate, CultureInfo.InvariantCulture),
                ActualDate = m.ActualDate == null ? null : DateTime.Parse(m.ActualDate, CultureInfo.InvariantCulture),
                Status = m.Status,
                Note = m.Note,
                UpdatedAt = now,
            });
        }
        db.SaveChanges();

        // 5) IQC 来料检验（含刮花→补货异常）
        foreach (var i in DemoCompanyProfile.RfqDemo.Inspections)
        {
            if (db.IqcInspections.Any(x => x.InspectionCode == i.Code)) continue;
            var purchase = db.PurchaseOrders.FirstOrDefault(p => p.PurchaseCode == i.PurchaseCode);
            var supplier = db.Suppliers.FirstOrDefault(s => s.SupplierCode == i.SupplierCode);
            if (purchase == null || supplier == null) continue;
            db.IqcInspections.Add(new MesIqcInspection
            {
                InspectionCode = i.Code,
                PurchaseId = purchase.PurchaseId,
                SupplierId = supplier.SupplierId,
                InboundId = purchase.WmsInboundOrderId,
                InspectedAt = DateTime.Parse(i.InspectedAt, CultureInfo.InvariantCulture),
                InspectedQty = i.InspectedQty,
                QualifiedQty = i.QualifiedQty,
                DefectQty = i.DefectQty,
                DefectType = i.DefectType,
                Disposition = i.Disposition,
                ReplacementDueDate = i.ReplacementDueDate == null
                    ? null
                    : DateTime.Parse(i.ReplacementDueDate, CultureInfo.InvariantCulture),
                PhotoUrl = null,
                Remark = i.Remark,
                InspectedBy = DemoCompanyProfile.BuyerLiMeiUserId,
                CreatedAt = now,
            });
        }
        db.SaveChanges();
        Console.WriteLine($"[MesDbSeeder] YE-34 盲盒询价种子完成：{DemoCompanyProfile.RfqDemo.Quotes.Length} 家分项报价 / {DemoCompanyProfile.RfqDemo.Toolings.Length} 条模具 / {DemoCompanyProfile.RfqDemo.Milestones.Length} 道里程碑 / {DemoCompanyProfile.RfqDemo.Inspections.Length} 条 IQC（幂等）");
    }

    /// <summary>
    /// 易潮玩生产工单 + 工序报工（契约 ProductionOrders）：3 张 WO 对应三款成品，
    /// 计划数量与 OMS 已成交订单一致（盲盒 500 只、霹雳赛车/艾莎玩偶各 100）。
    /// 工序按契约 Manufacturing 的工艺路线展开，并写入报工结果（合格/不良/返工/停机/操作工）。
    /// 幂等：以 WorkOrderCode（WO-EY-）判定；固定 WorkOrderId 9801+，WMS 完工入库单据此回链 MesWorkOrderId。
    /// 各工序的起止时间按标准工时占比在工单实际周期内分摊，便于看板上观察工序推进。
    /// </summary>
    public static void SeedChiChaoWanProduction(MesDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = 0;

        foreach (var spec in DemoCompanyProfile.ProductionOrders)
        {
            if (db.WorkOrders.Any(w => w.WorkOrderCode == spec.Code)) continue;

            var mfg = Array.Find(DemoCompanyProfile.Manufacturing, m => m.SkuCode == spec.SkuCode);
            if (mfg == null) continue; // 契约缺制造版本，跳过（下次启动补种）
            var product = DemoCompanyProfile.RequireProduct(spec.SkuCode);

            var workOrderId = DemoCompanyProfile.WorkOrderIdFor(spec.Code);
            if (workOrderId != 0 && db.WorkOrders.Any(w => w.WorkOrderId == workOrderId)) workOrderId = 0;

            var plannedStart = DateTime.Parse(spec.PlannedStart, CultureInfo.InvariantCulture);
            var plannedEnd = DateTime.Parse(spec.PlannedEnd, CultureInfo.InvariantCulture);
            // 已排产待开工：无实际起止（实际日期为空串），完工数 0，时效指标为空
            DateTime? actualStart = string.IsNullOrWhiteSpace(spec.ActualStart)
                ? null : DateTime.Parse(spec.ActualStart, CultureInfo.InvariantCulture);
            DateTime? actualEnd = string.IsNullOrWhiteSpace(spec.ActualEnd)
                ? null : DateTime.Parse(spec.ActualEnd, CultureInfo.InvariantCulture);

            var workOrder = new MesWorkOrder
            {
                WorkOrderId = workOrderId,
                WorkOrderCode = spec.Code,
                PlmProductId = DemoCompanyProfile.ProductIdFor(spec.SkuCode),
                ProductName = product.ProductName,
                Spec = $"{spec.SkuCode} · 制造版本 {mfg.Version}",
                PlannedQty = spec.PlannedQty,
                CompletedQty = spec.CompletedQty,
                Unit = DemoCompanyProfile.ProductUnitFor(spec.SkuCode),
                Status = spec.Status,
                PlannedStart = plannedStart,
                PlannedEnd = plannedEnd,
                ActualStart = actualStart,
                ActualEnd = actualEnd,
                WorkshopName = spec.Workshop,
                Remark = spec.Remark,
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = now,
                UpdatedAt = now,
                // P12 时效指标：仅完工后才有实际周期与排程偏差（待开工为空）
                LeadTimeHr = actualStart.HasValue && actualEnd.HasValue
                    ? Math.Round((actualEnd.Value - actualStart.Value).TotalHours, 2) : null,
                ScheduleVarianceHr = actualEnd.HasValue
                    ? Math.Round((actualEnd.Value - plannedEnd).TotalHours, 2) : null,
            };

            // 工序按工艺路线展开：待开工时 StartedAt/FinishedAt 为空、报工数为 0（保持可查的工序路线）
            var step = 1;
            foreach (var op in mfg.Operations)
            {
                var report = spec.Reports.FirstOrDefault(r => r.OperationCode == op.Code);
                if (report == null) continue;

                var started = report.QualifiedQty > 0 || report.DefectQty > 0 || report.ReworkQty > 0;
                workOrder.Processes.Add(new MesWorkOrderProcess
                {
                    StepOrder = step++,
                    ProcessName = op.Name,
                    WorkCenter = DemoCompanyProfile.WorkCenterFor(op.Capability),
                    Status = started ? "completed" : "pending",
                    StartedAt = started ? actualStart : null,
                    FinishedAt = started ? actualEnd : null,
                    StandardCycleSec = op.CycleSec,
                    ActualCycleSec = report.ActualCycleSec,
                    QualifiedQty = report.QualifiedQty,
                    DefectQty = report.DefectQty,
                    ReworkQty = report.ReworkQty,
                    OperatorName = report.OperatorName,
                    DowntimeMinutes = report.DowntimeMinutes,
                    DowntimeReason = report.DowntimeReason,
                    Remark = started
                        ? $"报工：合格 {report.QualifiedQty} / 不良 {report.DefectQty} / 返工 {report.ReworkQty}"
                        : $"计划工序：标准节拍 {op.CycleSec}s，待开工",
                });
            }

            db.WorkOrders.Add(workOrder);
            added++;
        }

        if (added > 0) db.SaveChanges();
        Console.WriteLine($"[MesDbSeeder] 易潮玩生产种子完成：{DemoCompanyProfile.ProductionOrders.Length} 张工单 + 工序报工（幂等）");
    }

    /// <summary>
    /// 易潮玩通用生产排程种子（YE-28 补齐）：为三张 WO-EY 工单对齐落地
    /// 资源（注塑/表面处理/组装缝制/包装）、产能日历、生产订单 + 工序任务 + 已发布排程计划 + 排程时段，
    /// 让 /scheduling 排产看板能看到真实时间轴（此前排程相关表全空）。
    /// 幂等：资源按 ResourceCode、订单按 ProductionOrderCode、计划按 PlanCode、日历按 ResourceId+WorkDate 判重。
    /// </summary>
    public static void SeedChiChaoWanScheduling(MesDbContext db)
    {
        var now = DateTime.UtcNow;

        // 1) 潮玩加工资源（能力编码对应契约 Manufacturing Operations.Capability）
        var resourceDefs = new (string Code, string Name, string Capabilities)[]
        {
            ("RES-EY-MOLD-01", "易潮玩注塑成型机", "MOLDING"),
            ("RES-EY-PAINT-01", "易潮玩表面处理线", "PAINTING"),
            ("RES-EY-ASSY-01", "易潮玩组装缝制线", "ASSEMBLY,SEWING,CUTTING"),
            ("RES-EY-PACK-01", "易潮玩包装线", "PACKAGING"),
        };
        var resAdded = false;
        foreach (var (code, name, caps) in resourceDefs)
        {
            if (db.Resources.Any(x => x.ResourceCode == code)) continue;
            db.Resources.Add(new MesResource
            {
                ResourceCode = code,
                ResourceName = name,
                ResourceKind = "equipment",
                CapabilityCodes = caps,
                Status = "available",
            });
            resAdded = true;
        }
        if (resAdded) db.SaveChanges();

        var resources = db.Resources.Where(x => x.ResourceCode.StartsWith("RES-EY-")).ToList();
        if (resources.Count == 0) return;

        var resByCap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in resources)
            foreach (var cap in (resource.CapabilityCodes ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                resByCap[cap] = resource.ResourceId;

        var specs = DemoCompanyProfile.ProductionOrders
            .Select(s => (Spec: s,
                Start: DateTime.Parse(s.PlannedStart, CultureInfo.InvariantCulture),
                End: DateTime.Parse(s.PlannedEnd, CultureInfo.InvariantCulture)))
            .ToList();
        if (specs.Count == 0) return;

        // 2) 潮玩资源产能日历（覆盖计划区间并留出缓冲；幂等按 资源+日期 判重）
        var calStart = specs.Min(x => x.Start).Date.AddDays(-7);
        var calEnd = specs.Max(x => x.End).Date.AddDays(14);
        var existingCal = db.ResourceCalendars
            .Where(c => c.WorkDate >= calStart && c.WorkDate <= calEnd)
            .Select(c => new { c.ResourceId, c.WorkDate })
            .ToList()
            .Select(x => (x.ResourceId, x.WorkDate.Date))
            .ToHashSet();
        var calAdded = false;
        foreach (var resource in resources)
        {
            for (var date = calStart; date <= calEnd; date = date.AddDays(1))
            {
                if (!existingCal.Add((resource.ResourceId, date))) continue;
                db.ResourceCalendars.Add(new MesResourceCalendar
                {
                    ResourceId = resource.ResourceId,
                    WorkDate = date,
                    IsAvailable = true,
                    AvailableFrom = TimeSpan.FromHours(8),
                    AvailableTo = TimeSpan.FromHours(18),
                    IsMaintenance = false,
                    Reason = "易潮玩排产日历",
                });
                calAdded = true;
            }
        }
        if (calAdded) db.SaveChanges();

        // 3) 生产订单 + 工序任务 + 已发布排程计划 + 排程时段（与 WO-EY 计划起止一致）
        foreach (var (spec, start, end) in specs)
        {
            var planCode = $"SP-{spec.Code}";
            if (db.SchedulePlans.Any(p => p.PlanCode == planCode)) continue;

            var mfg = Array.Find(DemoCompanyProfile.Manufacturing, m => m.SkuCode == spec.SkuCode);
            if (mfg is null) continue;

            var orderCode = $"PRD-{spec.Code}";
            var order = db.ProductionOrders.FirstOrDefault(o => o.ProductionOrderCode == orderCode);
            if (order is null)
            {
                var product = db.Products.FirstOrDefault(p => p.ProductCode == spec.SkuCode);
                order = new MesProductionOrder
                {
                    ProductionOrderCode = orderCode,
                    ProductId = product?.ProductId,
                    PlannedQty = spec.PlannedQty,
                    CompletedQty = spec.CompletedQty,
                    DueDate = end,
                    Priority = 0,
                    Status = "released",
                    CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.ProductionOrders.Add(order);
                db.SaveChanges();
            }

            var tasks = db.OperationTasks
                .Where(t => t.ProductionOrderId == order.ProductionOrderId)
                .OrderBy(t => t.Sequence).ToList();
            if (tasks.Count == 0)
            {
                var span = end - start;
                var totalCycleSec = Math.Max(1, mfg.Operations.Sum(o => o.CycleSec));
                var elapsedSec = 0;
                var seq = 1;
                foreach (var op in mfg.Operations)
                {
                    var stepStart = start + TimeSpan.FromSeconds(span.TotalSeconds * elapsedSec / totalCycleSec);
                    elapsedSec += op.CycleSec;
                    var stepEnd = start + TimeSpan.FromSeconds(span.TotalSeconds * elapsedSec / totalCycleSec);
                    tasks.Add(new MesOperationTask
                    {
                        ProductionOrderId = order.ProductionOrderId,
                        Sequence = seq++,
                        OperationCode = op.Code,
                        OperationName = op.Name,
                        RequiredCapability = op.Capability,
                        PlannedQty = spec.PlannedQty,
                        CompletedQty = spec.CompletedQty,
                        StandardCycleSec = op.CycleSec,
                        Status = "pending",
                        PlannedStart = stepStart,
                        PlannedEnd = stepEnd,
                        // 待开工：无实际开工/完工时间（排产时段见 MesScheduleSlot）
                    });
                }
                db.OperationTasks.AddRange(tasks);
                db.SaveChanges();
                for (var i = 1; i < tasks.Count; i++)
                    tasks[i].PredecessorTaskId = tasks[i - 1].OperationTaskId;
                db.SaveChanges();
            }

            var plan = new MesSchedulePlan
            {
                PlanCode = planCode,
                ProductionOrderId = order.ProductionOrderId,
                Status = "published",
                Strategy = "due_date_first",
                CreatedAt = now,
                PublishedAt = now,
            };
            db.SchedulePlans.Add(plan);
            db.SaveChanges();

            foreach (var task in tasks)
            {
                var resourceId = resByCap.TryGetValue(task.RequiredCapability ?? "", out var rid)
                    ? rid : resources[0].ResourceId;
                db.ScheduleSlots.Add(new MesScheduleSlot
                {
                    SchedulePlanId = plan.SchedulePlanId,
                    OperationTaskId = task.OperationTaskId,
                    ResourceId = resourceId,
                    StartAt = task.PlannedStart ?? start,
                    EndAt = task.PlannedEnd ?? end,
                    Status = "planned",
                });
            }
            db.SaveChanges();
        }

        Console.WriteLine($"[MesDbSeeder] 易潮玩排产种子完成：{specs.Count} 张排程计划 + 资源 {resources.Count} 台（幂等）");
    }

    /// <summary>供应商门户询价/资质种子（幂等，以各表 Count==0 为 gate）。</summary>
    private static void SeedPortalContent(MesDbContext db)
    {
        var now = DateTime.UtcNow;
        var bound = db.Suppliers.Where(s => s.UmcUserId.HasValue)
            .Select(s => s.SupplierId).ToList();

        if (!db.SupplierQuotes.Any())
        {
            foreach (var sid in bound)
            {
                db.SupplierQuotes.AddRange(
                    new MesSupplierQuote
                    {
                        SupplierId = sid, Code = $"RFQ-P{sid}-001", ProductName = "涤纶尼龙面料（210T）",
                        Sku = "SKU-FT210-BLK", Quantity = 12000, Unit = "米",
                        Deadline = now.AddDays(3), Status = "pending",
                    },
                    new MesSupplierQuote
                    {
                        SupplierId = sid, Code = $"RFQ-P{sid}-002", ProductName = "针织罗纹袖口（2×2）",
                        Sku = "SKU-RB202-WHT", Quantity = 8000, Unit = "对",
                        Deadline = now.AddDays(1), Status = "responded",
                        UnitPrice = 2.98m, DeliveryDays = 10, QuoteRemark = "含 13% 增值税，50% 预付款",
                        QuotedAt = now.AddDays(-2), QuoteStatus = "under_review",
                    });
            }
        }
        if (!db.SupplierQualifications.Any())
        {
            foreach (var sid in bound)
            {
                db.SupplierQualifications.AddRange(
                    new MesSupplierQualification
                    {
                        SupplierId = sid, Title = "营业执照", Category = "基础资质",
                        FileName = $"license-{sid}.pdf", FileSize = "1.2 MB",
                        Status = "approved", UploadedAt = now.AddDays(-100), ValidUntil = now.AddYears(3),
                    },
                    new MesSupplierQualification
                    {
                        SupplierId = sid, Title = "ISO 9001 质量体系认证", Category = "质量认证",
                        FileName = $"iso9001-{sid}.pdf", FileSize = "0.8 MB",
                        Status = "pending", UploadedAt = now.AddDays(-5),
                    });
            }
        }
        db.SaveChanges();
    }

    /// <summary>
    /// 幂等绑定：将演示供应商绑定到已有 UMC 用户，供供应商门户以各自 sub 只看本人数据。
    /// 已绑定的不覆盖。
    /// </summary>
    private static void BindPortalSuppliers(MesDbContext db)
    {
        var bindings = new (string Code, long UmcUserId)[]
        {
            ("SUP-001", 2),
            ("SUP-002", 3),
        };
        var changed = false;
        foreach (var (code, umcId) in bindings)
        {
            var supplier = db.Suppliers.FirstOrDefault(s => s.SupplierCode == code);
            if (supplier == null || supplier.UmcUserId.HasValue) continue;
            supplier.UmcUserId = umcId;
            changed = true;
        }
        if (changed) db.SaveChanges();
    }

    public static int EnsureDiscreteManufacturingCapabilities(MesDbContext db)
    {
        var capabilitiesByResource = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["RES-PHONE-ASSY-01"] = ["SMT_LINE", "PHONE_ASSEMBLY"],
            ["RES-PHONE-TEST-01"] = ["SOFTWARE_FLASH", "PHONE_TEST", "AGING_TEST", "PACKAGING"]
        };
        var resources = db.Resources.Where(x => capabilitiesByResource.Keys.Contains(x.ResourceCode)).ToList();
        var changed = 0;
        foreach (var resource in resources)
        {
            var codes = (resource.CapabilityCodes ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!capabilitiesByResource[resource.ResourceCode].Aggregate(false, (added, code) => codes.Add(code) || added)) continue;
            resource.CapabilityCodes = string.Join(',', codes.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
            changed++;
        }
        if (changed > 0) db.SaveChanges();
        return changed;
    }

    public static int EnsureRollingResourceCalendars(MesDbContext db, DateTime today, int horizonDays = 30)
    {
        var start = today.Date;
        var end = start.AddDays(horizonDays);
        var calendars = db.ResourceCalendars.OrderBy(x => x.WorkDate).ToList();
        var added = 0;

        foreach (var resourceGroup in calendars.GroupBy(x => x.ResourceId))
        {
            var template = resourceGroup.LastOrDefault(x => x.IsAvailable && !x.IsMaintenance);
            if (template is null) continue;

            var existingDates = resourceGroup.Select(x => x.WorkDate.Date).ToHashSet();
            for (var date = start; date <= end; date = date.AddDays(1))
            {
                if (!existingDates.Add(date)) continue;
                db.ResourceCalendars.Add(new MesResourceCalendar
                {
                    ResourceId = template.ResourceId,
                    WorkDate = date,
                    ShiftId = template.ShiftId,
                    IsAvailable = true,
                    AvailableFrom = template.AvailableFrom,
                    AvailableTo = template.AvailableTo,
                    IsMaintenance = false,
                    Reason = "滚动产能日历"
                });
                added++;
            }
        }

        if (added > 0) db.SaveChanges();
        return added;
    }

    private static void SeedMainData(MesDbContext db)
    {

        db.SyncUsers.AddRange(
            new MesSyncUser { Id = 1, UmcUserId = 1, UserName = "admin", NickName = "超级管理员", Email = "admin@octopus.com", Status = 1, LastSyncAt = DateTime.UtcNow },
            new MesSyncUser { Id = 2, UmcUserId = 2, UserName = "zhangsan", NickName = "张三", Email = "zhangsan@octopus.com", Status = 1, LastSyncAt = DateTime.UtcNow },
            new MesSyncUser { Id = 3, UmcUserId = 3, UserName = "lisi", NickName = "李四", Email = "lisi@octopus.com", Status = 1, LastSyncAt = DateTime.UtcNow }
        );

        db.Suppliers.AddRange(
            new MesSupplier { SupplierId = 1, SupplierCode = "SUP-001", SupplierName = "示例供应商1", ContactName = "联系人1", Phone = "13800138001", Email = "supplier1@example.invalid", Address = "示例省示例市示例区", TaxNumber = "91330100MA00000001", Status = "active", Level = 1, Remark = "A级战略供应商", CreatedAt = DateTime.UtcNow.AddDays(-365) },
            new MesSupplier { SupplierId = 2, SupplierCode = "SUP-002", SupplierName = "示例供应商2", ContactName = "联系人2", Phone = "13800138002", Email = "supplier2@example.invalid", Address = "示例省示例市示例区", TaxNumber = "91330100MA00000002", Status = "active", Level = 2, Remark = "B级供应商", CreatedAt = DateTime.UtcNow.AddDays(-180) },
            new MesSupplier { SupplierId = 3, SupplierCode = "SUP-003", SupplierName = "示例供应商3", ContactName = "联系人3", Phone = "13800138003", Email = "supplier3@example.invalid", Address = "示例省示例市示例区", TaxNumber = "91330100MA00000003", Status = "active", Level = 1, Remark = "A级战略供应商", CreatedAt = DateTime.UtcNow.AddDays(-200) },
            new MesSupplier { SupplierId = 4, SupplierCode = "SUP-004", SupplierName = "示例供应商4", ContactName = "联系人4", Phone = "13800138004", Email = "supplier4@example.invalid", Address = "示例省示例市示例区", TaxNumber = "91330100MA00000004", Status = "active", Level = 2, Remark = "屏幕玻璃供应商", CreatedAt = DateTime.UtcNow.AddDays(-90) }
        );

        var now = DateTime.UtcNow;

        db.PurchaseOrders.AddRange(
            new MesPurchaseOrder { PurchaseId = 1, PurchaseCode = "PO-2024-0001", SupplierId = 1, Status = "approved", TotalAmount = 5000000, Currency = "CNY", ExpectedDelivery = now.AddDays(7), OaApprovalId = 3, WmsInboundOrderId = 1, CreatedBy = 2, CreatedAt = now.AddDays(-12), UpdatedAt = now.AddDays(-10) },
            new MesPurchaseOrder { PurchaseId = 2, PurchaseCode = "PO-2024-0002", SupplierId = 2, Status = "submitted", TotalAmount = 2000000, Currency = "CNY", ExpectedDelivery = now.AddDays(14), OaApprovalId = null, WmsInboundOrderId = 2, CreatedBy = 2, CreatedAt = now.AddDays(-5), UpdatedAt = now.AddDays(-4) },
            new MesPurchaseOrder { PurchaseId = 3, PurchaseCode = "PO-2024-0003", SupplierId = 3, Status = "draft", TotalAmount = 800000, Currency = "CNY", ExpectedDelivery = now.AddDays(21), OaApprovalId = null, WmsInboundOrderId = null, CreatedBy = 3, CreatedAt = now.AddDays(-1), UpdatedAt = now.AddDays(-1) }
        );

        db.PurchaseItems.AddRange(
            new MesPurchaseItem { ItemId = 1, PurchaseId = 1, PlmProductId = 1, ProductName = "iPhone 15 Pro 组件套装", Spec = "256GB 版本", Unit = "套", Quantity = 2000, UnitPrice = 2000, Amount = 4000000 },
            new MesPurchaseItem { ItemId = 2, PurchaseId = 1, PlmProductId = null, ProductName = "铝合金外壳", Spec = "6061-T6", Unit = "kg", Quantity = 5000, UnitPrice = 200, Amount = 1000000 },
            new MesPurchaseItem { ItemId = 3, PurchaseId = 2, PlmProductId = 2, ProductName = "小米 14 组件套装", Spec = "256GB 版本", Unit = "套", Quantity = 2000, UnitPrice = 800, Amount = 1600000 },
            new MesPurchaseItem { ItemId = 4, PurchaseId = 2, PlmProductId = null, ProductName = "屏幕玻璃", Spec = "6.36寸 AMOLED", Unit = "片", Quantity = 2500, UnitPrice = 160, Amount = 400000 },
            new MesPurchaseItem { ItemId = 5, PurchaseId = 3, PlmProductId = null, ProductName = "蓝宝石玻璃", Spec = "高硬度防划伤", Unit = "片", Quantity = 4000, UnitPrice = 200, Amount = 800000 }
        );

        db.WorkOrders.AddRange(
            new MesWorkOrder { WorkOrderId = 1, WorkOrderCode = "WO-2024-0001", PlmProductId = 1, ProductName = "iPhone 15 Pro 整机装配", Spec = "256GB 钛金色", PlannedQty = 1000, CompletedQty = 850, Unit = "台", Status = "in_progress", PlannedStart = now.AddDays(-15), PlannedEnd = now.AddDays(5), ActualStart = now.AddDays(-14), WorkshopName = "华南装配车间A", CreatedBy = 2, CreatedAt = now.AddDays(-20), UpdatedAt = now },
            new MesWorkOrder { WorkOrderId = 2, WorkOrderCode = "WO-2024-0002", PlmProductId = 2, ProductName = "小米 14 整机装配", Spec = "256GB 黑色", PlannedQty = 2000, CompletedQty = 2000, Unit = "台", Status = "completed", PlannedStart = now.AddDays(-30), PlannedEnd = now.AddDays(-10), ActualStart = now.AddDays(-29), ActualEnd = now.AddDays(-11), LeadTimeHr = 18 * 24, ScheduleVarianceHr = -1 * 24, WorkshopName = "华南装配车间B", CreatedBy = 2, CreatedAt = now.AddDays(-35), UpdatedAt = now.AddDays(-11) },
            new MesWorkOrder { WorkOrderId = 3, WorkOrderCode = "WO-2024-0003", PlmProductId = 1, ProductName = "iPhone 15 Pro 整机装配", Spec = "128GB 黑色", PlannedQty = 500, CompletedQty = 0, Unit = "台", Status = "draft", PlannedStart = now.AddDays(10), PlannedEnd = now.AddDays(25), WorkshopName = "华南装配车间A", CreatedBy = 3, CreatedAt = now.AddDays(-2), UpdatedAt = now.AddDays(-2) }
        );

        db.Equipments.AddRange(
            new MesEquipment { EquipmentId = 1, EquipmentCode = "EQ-SMT-01", EquipmentName = "SMT 贴片机 A", Model = "DEK Horizon iX", WorkCenter = "SMT车间", Status = "running", CreatedAt = now },
            new MesEquipment { EquipmentId = 2, EquipmentCode = "EQ-SMT-02", EquipmentName = "SMT 贴片机 B", Model = "ASM Siplace SX", WorkCenter = "SMT车间", Status = "idle", CreatedAt = now },
            new MesEquipment { EquipmentId = 3, EquipmentCode = "EQ-ASS-01", EquipmentName = "整机装配线", Model = "FANUC R-2000iC", WorkCenter = "装配车间", Status = "running", CreatedAt = now },
            new MesEquipment { EquipmentId = 4, EquipmentCode = "EQ-TST-01", EquipmentName = "整机测试台", Model = "Keysight U3811", WorkCenter = "测试中心", Status = "running", CreatedAt = now }
        );

        db.WorkOrderProcesses.AddRange(
            new MesWorkOrderProcess { ProcessId = 1, WorkOrderId = 1, StepOrder = 1, ProcessName = "来料检验", WorkCenter = "QC中心", Status = "completed", StartedAt = now.AddDays(-14), FinishedAt = now.AddDays(-13), QualifiedQty = 1000, DefectQty = 0 },
            new MesWorkOrderProcess { ProcessId = 2, WorkOrderId = 1, StepOrder = 2, ProcessName = "SMT贴片", WorkCenter = "SMT车间", Status = "completed", StartedAt = now.AddDays(-13), FinishedAt = now.AddDays(-8), EquipmentId = 1, OperatorId = 2, OperatorName = "zhangsan", QualifiedQty = 990, DefectQty = 10, StandardCycleSec = 30, ActualCycleSec = 32 },
            new MesWorkOrderProcess { ProcessId = 3, WorkOrderId = 1, StepOrder = 3, ProcessName = "整机装配", WorkCenter = "装配车间", Status = "in_progress", StartedAt = now.AddDays(-8), EquipmentId = 3, OperatorId = 3, OperatorName = "lisi", QualifiedQty = 850, DefectQty = 5, StandardCycleSec = 60, ActualCycleSec = 75, DowntimeMinutes = 30, DowntimeReason = "设备调试" },
            new MesWorkOrderProcess { ProcessId = 4, WorkOrderId = 1, StepOrder = 4, ProcessName = "整机测试", WorkCenter = "测试中心", Status = "pending", EquipmentId = 4 },
            new MesWorkOrderProcess { ProcessId = 5, WorkOrderId = 2, StepOrder = 1, ProcessName = "来料检验", WorkCenter = "QC中心", Status = "completed", StartedAt = now.AddDays(-29), FinishedAt = now.AddDays(-28), QualifiedQty = 2000, DefectQty = 0 },
            new MesWorkOrderProcess { ProcessId = 6, WorkOrderId = 2, StepOrder = 2, ProcessName = "SMT贴片", WorkCenter = "SMT车间", Status = "completed", StartedAt = now.AddDays(-28), FinishedAt = now.AddDays(-20), EquipmentId = 2, OperatorId = 2, OperatorName = "zhangsan", QualifiedQty = 1980, DefectQty = 20, StandardCycleSec = 30, ActualCycleSec = 28 },
            new MesWorkOrderProcess { ProcessId = 7, WorkOrderId = 2, StepOrder = 3, ProcessName = "整机装配", WorkCenter = "装配车间", Status = "completed", StartedAt = now.AddDays(-20), FinishedAt = now.AddDays(-12), EquipmentId = 3, OperatorId = 3, OperatorName = "lisi", QualifiedQty = 2000, DefectQty = 0, StandardCycleSec = 60, ActualCycleSec = 60 },
            new MesWorkOrderProcess { ProcessId = 8, WorkOrderId = 2, StepOrder = 4, ProcessName = "整机测试", WorkCenter = "测试中心", Status = "completed", StartedAt = now.AddDays(-12), FinishedAt = now.AddDays(-11), EquipmentId = 4, OperatorId = 2, OperatorName = "zhangsan", QualifiedQty = 1995, DefectQty = 5, StandardCycleSec = 45, ActualCycleSec = 45 }
        );

        db.SaveChanges();
    }

    // 服装春夏季度排程：装载 22春夏 真实数据 + 演示种子（幂等）
    private static void SeedGarmentSchedule(MesDbContext db)
    {
        if (db.GarmentTeams.Any()) return;

        var jsonPath = Path.Combine(AppContext.BaseDirectory, "Persistence", "seed_garment_22ss.json");
        GarmentSeedPayload? payload = null;
        if (File.Exists(jsonPath))
        {
            try
            {
                var raw = File.ReadAllText(jsonPath);
                payload = JsonSerializer.Deserialize<GarmentSeedPayload>(raw, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MesDbSeeder] 解析 seed_garment_22ss.json 失败：{ex.Message}");
            }
        }

        // 组长名 → UMC UserId 映射(A1 任务在 UMC seed 时已植入 UserId 100-105)
        var leaderToUmcUserId = new Dictionary<string, long>
        {
            ["员工100"] = 100, ["员工101"] = 101, ["员工102"] = 102,
            ["员工103"] = 103, ["员工104"] = 104, ["员工105"] = 105,
        };
        // 团队代码 → UMC 部门 ID(A1 任务植入)
        var codeToDeptId = new Dictionary<string, long>
        {
            ["A"] = 101, ["B"] = 102, ["C"] = 103, ["D"] = 104,
            ["L-104"] = 106, ["L-105"] = 107,
        };
        // 外发组按「非员工工号」识别：匿名化之后不再用具体人名判断
        var outsourceLeaders = new HashSet<string> { "外协01", "外协02", "外协03" };

        var teams = new List<MesGarmentTeam>();
        if (payload?.Teams is { Count: > 0 })
        {
            int order = 0;
            foreach (var t in payload.Teams)
            {
                var isOutsource = outsourceLeaders.Contains(t.Leader);
                teams.Add(new MesGarmentTeam
                {
                    TeamCode = t.Code,
                    TeamName = t.Name,
                    GroupLabel = t.GroupLabel,
                    Leader = t.Leader,
                    LeaderUmcUserId = leaderToUmcUserId.TryGetValue(t.Leader, out var uid) ? uid : null,
                    UmcDeptId = codeToDeptId.TryGetValue(t.Code, out var did) ? did : null,
                    IsOutsource = isOutsource,
                    OutsourcePartnerName = isOutsource ? t.Leader : null,
                    Status = "active",
                    SortOrder = ++order,
                    CreatedAt = DateTime.UtcNow.AddDays(-365),
                });
            }
        }
        else
        {
            // 演示种子（无 JSON 时回退）
            teams.AddRange(new[]
            {
                new MesGarmentTeam { TeamCode = "A", TeamName = "A组-员工100", GroupLabel = "A组", Leader = "员工100", LeaderUmcUserId = 100, UmcDeptId = 101, Status = "active", SortOrder = 1, CreatedAt = DateTime.UtcNow.AddDays(-365) },
                new MesGarmentTeam { TeamCode = "B", TeamName = "B组-员工101", GroupLabel = "B组", Leader = "员工101", LeaderUmcUserId = 101, UmcDeptId = 102, Status = "active", SortOrder = 2, CreatedAt = DateTime.UtcNow.AddDays(-365) },
                new MesGarmentTeam { TeamCode = "C", TeamName = "C组-员工102", GroupLabel = "C组", Leader = "员工102", LeaderUmcUserId = 102, UmcDeptId = 103, Status = "active", SortOrder = 3, CreatedAt = DateTime.UtcNow.AddDays(-365) },
            });
        }
        db.GarmentTeams.AddRange(teams);
        db.SaveChanges();

        var teamIdByCode = db.GarmentTeams.ToDictionary(t => t.TeamCode, t => t.TeamId);
        var schedules = new List<MesGarmentSchedule>();
        var season = payload?.Season ?? "22春夏";
        var now = DateTime.UtcNow;

        if (payload?.Schedules is { Count: > 0 })
        {
            foreach (var s in payload.Schedules)
            {
                if (!teamIdByCode.TryGetValue(s.TeamCode, out var teamId)) continue;
                if (!DateTime.TryParse(s.ScheduleDate, out var date)) continue;
                DateTime? due = null;
                if (!string.IsNullOrWhiteSpace(s.DueDate) && DateTime.TryParse(s.DueDate, out var d)) due = d;

                schedules.Add(new MesGarmentSchedule
                {
                    TeamId = teamId,
                    ScheduleDate = date,
                    Season = season,
                    Customer = string.IsNullOrWhiteSpace(s.Customer) ? null : s.Customer,
                    OrderNo = string.IsNullOrWhiteSpace(s.OrderNo) ? null : s.OrderNo,
                    StyleCode = string.IsNullOrWhiteSpace(s.StyleCode) ? null : s.StyleCode,
                    DueDate = due,
                    PlannedQty = s.PlannedQty,
                    SewingQty = s.SewingQty,
                    CuttingQty = s.CuttingQty,
                    TotalHours = s.TotalHours,
                    Headcount = s.Headcount,
                    AvgWage = s.AvgWage,
                    FabricStatus = string.IsNullOrWhiteSpace(s.FabricStatus) ? null : s.FabricStatus,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
        }
        else
        {
            // 演示种子：未来 5 天的小批量数据
            var demoStart = DateTime.Today;
            var aId = teamIdByCode.GetValueOrDefault("A", 0);
            var bId = teamIdByCode.GetValueOrDefault("B", 0);
            for (int i = 0; i < 5 && aId > 0; i++)
                schedules.Add(new MesGarmentSchedule
                {
                    TeamId = aId, ScheduleDate = demoStart.AddDays(i), Season = season,
                    Customer = "客户001", OrderNo = "SO00001", StyleCode = "SYN00001",
                    DueDate = demoStart.AddDays(20),
                    PlannedQty = 500, SewingQty = 320 + i * 20, CuttingQty = 400 + i * 30,
                    TotalHours = 10, Headcount = 12, AvgWage = 150.00m, FabricStatus = "ok",
                    CreatedAt = now, UpdatedAt = now,
                });
            for (int i = 0; i < 5 && bId > 0; i++)
                schedules.Add(new MesGarmentSchedule
                {
                    TeamId = bId, ScheduleDate = demoStart.AddDays(i), Season = season,
                    Customer = "客户002", OrderNo = "SO00002", StyleCode = "SYN00002",
                    DueDate = demoStart.AddDays(25),
                    PlannedQty = 600, SewingQty = 380 + i * 25, CuttingQty = 500 + i * 30,
                    TotalHours = 10, Headcount = 14, AvgWage = 160.00m, FabricStatus = "ok",
                    CreatedAt = now, UpdatedAt = now,
                });
        }

        if (schedules.Count > 0)
        {
            db.GarmentSchedules.AddRange(schedules);
            db.SaveChanges();
        }
    }

    private class GarmentSeedPayload
    {
        [JsonPropertyName("season")] public string Season { get; set; } = "";
        [JsonPropertyName("teams")] public List<TeamDto> Teams { get; set; } = new();
        [JsonPropertyName("schedules")] public List<ScheduleDto> Schedules { get; set; } = new();
    }

    private class TeamDto
    {
        [JsonPropertyName("code")] public string Code { get; set; } = "";
        [JsonPropertyName("groupLabel")] public string GroupLabel { get; set; } = "";
        [JsonPropertyName("leader")] public string Leader { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }

    private class ScheduleDto
    {
        [JsonPropertyName("teamCode")] public string TeamCode { get; set; } = "";
        [JsonPropertyName("scheduleDate")] public string ScheduleDate { get; set; } = "";
        [JsonPropertyName("customer")] public string? Customer { get; set; }
        [JsonPropertyName("orderNo")] public string? OrderNo { get; set; }
        [JsonPropertyName("styleCode")] public string? StyleCode { get; set; }
        [JsonPropertyName("dueDate")] public string? DueDate { get; set; }
        [JsonPropertyName("plannedQty")] public decimal? PlannedQty { get; set; }
        [JsonPropertyName("sewingQty")] public decimal? SewingQty { get; set; }
        [JsonPropertyName("cuttingQty")] public decimal? CuttingQty { get; set; }
        [JsonPropertyName("totalHours")] public decimal? TotalHours { get; set; }
        [JsonPropertyName("headcount")] public int? Headcount { get; set; }
        [JsonPropertyName("avgWage")] public decimal? AvgWage { get; set; }
        [JsonPropertyName("fabricStatus")] public string? FabricStatus { get; set; }
    }

    // ── Schema 自愈 ───────────────────────────────────────────────────
    // EnsureCreated 仅在数据库不存在时建表。对于已存在的旧 db 文件，新增的实体表会缺失。
    // 这里显式检测并按 EF Core 模型补建缺失的表，避免阻塞 Seed 流程。

    private static void EnsureGarmentTablesExist(MesDbContext db)
    {
        if (db.Database.IsRelational() == false) return;

        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            var requiredTables = new[]
            {
                "mes_garment_team", "mes_garment_schedule", "mes_product", "mes_bom",
                "mes_bom_item", "mes_routing", "mes_routing_operation", "mes_work_center",
                "mes_resource", "mes_shift", "mes_resource_calendar", "mes_production_order",
                "mes_operation_task", "mes_schedule_plan", "mes_schedule_slot", "mes_plm_product_sync_record", "mes_plm_sync_event",
                "mes_outbox_message",
                // YE-34：盲盒采购询价 / 模具台账 / 交期里程碑 / 来料检验（存量库自愈建表）
                "mes_rfq", "mes_rfq_item", "mes_rfq_quote", "mes_rfq_quote_line", "mes_rfq_quote_tier",
                "mes_tooling", "mes_purchase_milestone", "mes_iqc_inspection"
            };
            if (requiredTables.Any(table => !TableExists(conn, table)))
            {
                // 用 EF Core 内置 IRelationalDatabaseCreator 重新生成全部 CREATE TABLE 脚本，
                // 然后只对当前不存在的表执行（其它表 IF NOT EXISTS 等价跳过）。
                var creator = (IRelationalDatabaseCreator)db.GetService<IDatabaseCreator>();
                var script = creator.GenerateCreateScript();

                // SQLite 的 GenerateCreateScript 输出形如 "CREATE TABLE \"xxx\" (...);"
                // 我们逐条拆分并加 IF NOT EXISTS 防御
                foreach (var raw in script.Split(';'))
                {
                    var stmt = raw.Trim();
                    if (stmt.Length == 0) continue;
                    if (!stmt.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase) &&
                        !stmt.StartsWith("CREATE INDEX", StringComparison.OrdinalIgnoreCase) &&
                        !stmt.StartsWith("CREATE UNIQUE INDEX", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var safe = stmt
                        .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase)
                        .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase)
                        .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase);

                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = safe;
                    try { cmd.ExecuteNonQuery(); }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MesDbSeeder] 自愈建表跳过：{ex.Message}");
                    }
                }
                Console.WriteLine("[MesDbSeeder] Schema 自愈完成（已补齐缺失的表/索引）");
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    private static bool TableExists(System.Data.Common.DbConnection conn, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name=@n LIMIT 1";
        var p = cmd.CreateParameter();
        p.ParameterName = "@n";
        p.Value = tableName;
        cmd.Parameters.Add(p);
        return cmd.ExecuteScalar() != null;
    }

    // 列级自愈：检查旧数据库是否缺少后续版本新增列，缺则 ALTER TABLE ADD COLUMN。
    public static void EnsureCompatibleSchema(MesDbContext db)
    {
        if (!db.Database.IsRelational()) return;

        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            // (TableName, ColumnName, ColumnDef)
            var expectedColumns = new (string Table, string Col, string Def)[]
            {
                // P16 门户身份绑定：供应商档案绑定 UMC 用户 sub
                ("mes_supplier", "UmcUserId",                "INTEGER NULL"),
                // 易潮玩演示：供应品类（docs/requirements/DEMO_COMPANY_PROFILE.md）
                ("mes_supplier", "Category",                 "TEXT NULL"),

                // mes_garment_team 新增列
                ("mes_garment_team", "LeaderUmcUserId",      "INTEGER NULL"),
                ("mes_garment_team", "UmcDeptId",            "INTEGER NULL"),
                ("mes_garment_team", "IsOutsource",          "INTEGER NOT NULL DEFAULT 0"),
                ("mes_garment_team", "OutsourcePartnerName", "TEXT NULL"),

                // mes_garment_schedule 新增列
                ("mes_garment_schedule", "OrderId",        "INTEGER NULL"),
                ("mes_garment_schedule", "CustomerId",     "INTEGER NULL"),
                ("mes_garment_schedule", "ContractId",     "INTEGER NULL"),
                ("mes_garment_schedule", "OaApprovalId",   "INTEGER NULL"),
                ("mes_garment_schedule", "WorkOrderId",    "INTEGER NULL"),
                ("mes_garment_schedule", "ScheduleStatus", "TEXT NOT NULL DEFAULT 'draft'"),

                // PLM 制造快照接入后，生产订单需要保留创建时使用的同步记录。
                ("mes_production_order", "PlmSyncRecordId", "INTEGER NULL"),
                ("mes_production_order", "ManufacturingSnapshotId", "INTEGER NULL"),
                ("mes_plm_product_sync_record", "ManufacturingSnapshotId", "INTEGER NULL"),
                ("mes_plm_product_sync_record", "NextRetryAt", "TEXT NULL"),
                ("mes_plm_product_sync_record", "LeaseUntil", "TEXT NULL"),
                ("mes_plm_product_sync_record", "LastAttemptAt", "TEXT NULL"),
                ("mes_plm_product_sync_record", "RequiresManualAction", "INTEGER NOT NULL DEFAULT 0"),
                ("mes_purchase_requisition", "ConvertedPurchaseOrderId", "INTEGER NULL"),
            };

            var addedAny = false;
            foreach (var (table, col, def) in expectedColumns)
            {
                if (!TableExists(conn, table)) continue;       // 表不存在前面会建; 此处跳过
                if (ColumnExists(conn, table, col)) continue;
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {col} {def}";
                    cmd.ExecuteNonQuery();
                    addedAny = true;
                    Console.WriteLine($"[MesDbSeeder] 列级自愈：{table}.{col} 已补齐 ({def})");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[MesDbSeeder] ALTER TABLE 失败 {table}.{col}：{ex.Message}");
                }
            }

            // P16 供应商门户新表（旧库 EnsureCreated 不会增量建表）
            if (!TableExists(conn, "mes_supplier_quote"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS mes_supplier_quote (
    QuoteId INTEGER PRIMARY KEY AUTOINCREMENT,
    SupplierId INTEGER NOT NULL,
    Code TEXT NOT NULL,
    ProductName TEXT NOT NULL,
    Sku TEXT NOT NULL,
    Quantity REAL NOT NULL,
    Unit TEXT NOT NULL,
    Deadline TEXT NOT NULL,
    Status TEXT NOT NULL,
    UnitPrice REAL NULL,
    DeliveryDays INTEGER NULL,
    QuoteRemark TEXT NULL,
    QuotedAt TEXT NULL,
    QuoteStatus TEXT NULL
);
CREATE TABLE IF NOT EXISTS mes_supplier_shipment (
    ShipmentId INTEGER PRIMARY KEY AUTOINCREMENT,
    SupplierId INTEGER NOT NULL,
    PurchaseId INTEGER NOT NULL,
    OrderCode TEXT NOT NULL,
    TrackingNo TEXT NOT NULL,
    Carrier TEXT NOT NULL,
    ShippedAt TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS mes_supplier_qualification (
    QualificationId INTEGER PRIMARY KEY AUTOINCREMENT,
    SupplierId INTEGER NOT NULL,
    Title TEXT NOT NULL,
    Category TEXT NOT NULL,
    FileName TEXT NOT NULL,
    FileSize TEXT NOT NULL,
    Status TEXT NOT NULL,
    UploadedAt TEXT NOT NULL,
    ValidUntil TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_mes_supplier_quote_supplier ON mes_supplier_quote(SupplierId);
CREATE INDEX IF NOT EXISTS IX_mes_supplier_shipment_supplier ON mes_supplier_shipment(SupplierId);
CREATE INDEX IF NOT EXISTS IX_mes_supplier_qualification_supplier ON mes_supplier_qualification(SupplierId);";
                cmd.ExecuteNonQuery();
                Console.WriteLine("[MesDbSeeder] P16 供应商门户表已补齐");
            }

            if (!TableExists(conn, "mes_manufacturing_snapshot"))
            {
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS mes_manufacturing_snapshot (
    ManufacturingSnapshotId INTEGER PRIMARY KEY AUTOINCREMENT,
    PlmProductId INTEGER NOT NULL,
    PlmManufacturingVersionId INTEGER NOT NULL,
    ProductCode TEXT NOT NULL,
    ProductName TEXT NOT NULL,
    ProductVersion TEXT NOT NULL,
    BomVersion TEXT NOT NULL,
    RoutingVersion TEXT NOT NULL,
    PayloadHash TEXT NOT NULL,
    Status TEXT NOT NULL,
    SyncedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_manufacturing_snapshot_source ON mes_manufacturing_snapshot(PlmProductId, PlmManufacturingVersionId, PayloadHash);
CREATE INDEX IF NOT EXISTS IX_mes_manufacturing_snapshot_product_status ON mes_manufacturing_snapshot(ProductCode, Status);
CREATE TABLE IF NOT EXISTS mes_snapshot_bom_item (
    SnapshotBomItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    ManufacturingSnapshotId INTEGER NOT NULL,
    LineNo INTEGER NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Quantity decimal(18,4) NOT NULL,
    LossRate decimal(9,6) NOT NULL,
    FOREIGN KEY(ManufacturingSnapshotId) REFERENCES mes_manufacturing_snapshot(ManufacturingSnapshotId) ON DELETE CASCADE
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_snapshot_bom_item_line ON mes_snapshot_bom_item(ManufacturingSnapshotId, LineNo);
CREATE TABLE IF NOT EXISTS mes_snapshot_operation (
    SnapshotOperationId INTEGER PRIMARY KEY AUTOINCREMENT,
    ManufacturingSnapshotId INTEGER NOT NULL,
    Sequence INTEGER NOT NULL,
    OperationCode TEXT NOT NULL,
    OperationName TEXT NOT NULL,
    RequiredCapability TEXT NOT NULL,
    StandardCycleSec INTEGER NOT NULL,
    SetupMinutes INTEGER NOT NULL,
    IsSplittable INTEGER NOT NULL,
    FOREIGN KEY(ManufacturingSnapshotId) REFERENCES mes_manufacturing_snapshot(ManufacturingSnapshotId) ON DELETE CASCADE
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_snapshot_operation_sequence ON mes_snapshot_operation(ManufacturingSnapshotId, Sequence);
CREATE TABLE IF NOT EXISTS mes_plm_sync_attempt (
    SyncAttemptId INTEGER PRIMARY KEY AUTOINCREMENT,
    SyncRecordId INTEGER NOT NULL,
    AttemptNumber INTEGER NOT NULL,
    Status TEXT NOT NULL,
    ErrorCode TEXT NULL,
    ErrorMessage TEXT NULL,
    ValidationIssuesJson TEXT NULL,
    Retryable INTEGER NOT NULL,
    StartedAt TEXT NOT NULL,
    FinishedAt TEXT NOT NULL,
    FOREIGN KEY(SyncRecordId) REFERENCES mes_plm_product_sync_record(SyncRecordId) ON DELETE CASCADE
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_plm_sync_attempt_number ON mes_plm_sync_attempt(SyncRecordId, AttemptNumber);
CREATE TABLE IF NOT EXISTS mes_production_order_version_audit (
    VersionAuditId INTEGER PRIMARY KEY AUTOINCREMENT,
    ProductionOrderId INTEGER NOT NULL,
    OldSnapshotId INTEGER NOT NULL,
    NewSnapshotId INTEGER NOT NULL,
    Reason TEXT NOT NULL,
    ChangedBy INTEGER NOT NULL,
    ChangedAt TEXT NOT NULL
);";
                    cmd.ExecuteNonQuery();
                    addedAny = true;
                    Console.WriteLine("[MesDbSeeder] PLM 制造快照与重试表已补齐");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[MesDbSeeder] CREATE PLM 制造快照表失败：{ex.Message}");
                }
            }

            // 同时确保 mes_garment_order 表存在(C 阶段加的)
            if (!TableExists(conn, "mes_garment_order"))
            {
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS mes_garment_order (
    OrderId            INTEGER PRIMARY KEY AUTOINCREMENT,
    ContractId         INTEGER NOT NULL,
    CustomerId         INTEGER NOT NULL,
    CustomerName       TEXT NOT NULL,
    OrderNo            TEXT NOT NULL,
    PlmProductId       INTEGER NULL,
    StyleCode          TEXT NULL,
    Quantity           decimal(18,4) NOT NULL,
    ScheduledQty       decimal(18,4) NOT NULL,
    Season             TEXT NULL,
    DueDate            TEXT NULL,
    IsAdditional       INTEGER NOT NULL DEFAULT 0,
    OriginalContractId INTEGER NULL,
    Status             TEXT NOT NULL,
    Remark             TEXT NULL,
    CreatedAt          TEXT NOT NULL,
    UpdatedAt          TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_garment_order_ContractId ON mes_garment_order(ContractId);
CREATE INDEX IF NOT EXISTS IX_mes_garment_order_CustomerId_OrderNo ON mes_garment_order(CustomerId, OrderNo);
CREATE INDEX IF NOT EXISTS IX_mes_garment_order_Status ON mes_garment_order(Status);";
                    cmd.ExecuteNonQuery();
                    addedAny = true;
                    Console.WriteLine("[MesDbSeeder] 列级自愈：mes_garment_order 表已补齐");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[MesDbSeeder] CREATE mes_garment_order 失败：{ex.Message}");
                }
            }

            if (!TableExists(conn, "mes_mrp_run"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS mes_mrp_run (
    RunId INTEGER PRIMARY KEY AUTOINCREMENT,
    RunCode TEXT NOT NULL,
    AsOfUtc TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'completed',
    DemandLineCount INTEGER NOT NULL DEFAULT 0,
    SuggestionCount INTEGER NOT NULL DEFAULT 0,
    WarningsJson TEXT NOT NULL DEFAULT '[]',
    ResultJson TEXT NOT NULL DEFAULT '{}',
    CreatedBy INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_mrp_run_Code ON mes_mrp_run(RunCode);
CREATE INDEX IF NOT EXISTS IX_mes_mrp_run_CreatedAt ON mes_mrp_run(CreatedAt);";
                cmd.ExecuteNonQuery();
                addedAny = true;
                Console.WriteLine("[MesDbSeeder] 列级自愈：mes_mrp_run 表已补齐");
            }

            if (!TableExists(conn, "mes_mrp_release"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS mes_mrp_release (
    ReleaseId INTEGER PRIMARY KEY AUTOINCREMENT,
    RunId INTEGER NOT NULL,
    ReleaseCode TEXT NOT NULL,
    ResultJson TEXT NOT NULL DEFAULT '{}',
    ReleasedBy INTEGER NOT NULL DEFAULT 0,
    ReleasedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_mrp_release_RunId ON mes_mrp_release(RunId);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_mrp_release_Code ON mes_mrp_release(ReleaseCode);
CREATE TABLE IF NOT EXISTS mes_purchase_requisition (
    RequisitionId INTEGER PRIMARY KEY AUTOINCREMENT,
    RequisitionCode TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'draft',
    SourceType TEXT NOT NULL DEFAULT 'manual',
    SourceRunId INTEGER NULL,
    Remark TEXT NULL,
    RequestedBy INTEGER NOT NULL DEFAULT 0,
    RequestedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_mes_pr_Code ON mes_purchase_requisition(RequisitionCode);
CREATE INDEX IF NOT EXISTS IX_mes_pr_Status_RequestedAt ON mes_purchase_requisition(Status, RequestedAt);
ALTER TABLE mes_purchase_requisition ADD COLUMN ConvertedPurchaseOrderId INTEGER NULL;
CREATE TABLE IF NOT EXISTS mes_purchase_requisition_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    RequisitionId INTEGER NOT NULL,
    MaterialCode TEXT NOT NULL,
    MaterialName TEXT NOT NULL,
    Unit TEXT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    RequiredDate TEXT NULL,
    Remark TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_mes_pr_item_Requisition ON mes_purchase_requisition_item(RequisitionId);";
                cmd.ExecuteNonQuery();
                addedAny = true;
                Console.WriteLine("[MesDbSeeder] 列级自愈：MRP释放与采购申请表已补齐");
            }

            if (addedAny)
            {
                Console.WriteLine("[MesDbSeeder] 列级自愈完成，建议重启 API 让 EF Core 重建模型缓存");
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    private static bool ColumnExists(System.Data.Common.DbConnection conn, string tableName, string columnName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tableName})";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            // PRAGMA table_info 第 2 列是列名(index=1)
            var name = reader.GetString(1);
            if (string.Equals(name, columnName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static void TrySeedGarmentScheduleSafe(MesDbContext db)
    {
        try { SeedGarmentSchedule(db); }
        catch (Exception ex)
        {
            Console.WriteLine($"[MesDbSeeder] SeedGarmentSchedule 失败已跳过：{ex.Message}");
        }
    }

    // 服装组长用户缓存（与 UMC seed 中的 UserId 100-105 一致）
    private static void TrySeedGarmentLeadersSafe(MesDbContext db)
    {
        try
        {
            if (db.SyncUsers.Any(u => u.UmcUserId == 100)) return;
            var now = DateTime.UtcNow;
            db.SyncUsers.AddRange(
                new MesSyncUser { UmcUserId = 100, UserName = "worker100", NickName = "员工100", Email = "worker100@example.invalid", Status = 1, LastSyncAt = now },
                new MesSyncUser { UmcUserId = 101, UserName = "worker101", NickName = "员工101", Email = "worker101@example.invalid",  Status = 1, LastSyncAt = now },
                new MesSyncUser { UmcUserId = 102, UserName = "worker102", NickName = "员工102", Email = "worker102@example.invalid", Status = 1, LastSyncAt = now },
                new MesSyncUser { UmcUserId = 103, UserName = "worker103", NickName = "员工103", Email = "worker103@example.invalid",  Status = 1, LastSyncAt = now },
                new MesSyncUser { UmcUserId = 104, UserName = "worker104", NickName = "员工104", Email = "worker104@example.invalid",     Status = 1, LastSyncAt = now },
                new MesSyncUser { UmcUserId = 105, UserName = "worker105", NickName = "员工105", Email = "worker105@example.invalid",   Status = 1, LastSyncAt = now }
            );
            db.SaveChanges();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MesDbSeeder] SeedGarmentLeaders 失败已跳过：{ex.Message}");
        }
    }

    private static void TryExtendResourceCalendarsSafe(MesDbContext db)
    {
        try { EnsureRollingResourceCalendars(db, DateTime.Today); }
        catch (Exception ex)
        {
            Console.WriteLine($"[MesDbSeeder] 滚动产能日历补齐失败已跳过：{ex.Message}");
        }
    }
}

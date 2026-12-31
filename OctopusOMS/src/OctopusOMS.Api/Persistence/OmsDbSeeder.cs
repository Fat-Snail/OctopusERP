using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using System.Data;
using System.Text.Json;

namespace OctopusOMS.Api.Persistence;

public static class OmsDbSeeder
{
    public static void Seed(OmsDbContext db)
    {
        // FR-04/FR-05：旧库增量建表/补列（ADR-007），必须在任何查询新字段之前
        EnsureSchema(db);
        SeedOrderRules(db);
        SeedInventoryRules(db);

        if (!db.Channels.Any())
        {
        var now = DateTime.UtcNow;

        db.Channels.AddRange(
            new OmsChannel { ChannelId = 1, ChannelCode = "TAOBAO",  ChannelName = "淘宝/天猫",   ChannelType = "marketplace", Status = "active", CreatedAt = now },
            new OmsChannel { ChannelId = 2, ChannelCode = "JD",      ChannelName = "京东 JD",     ChannelType = "marketplace", Status = "active", CreatedAt = now },
            new OmsChannel { ChannelId = 3, ChannelCode = "PDD",     ChannelName = "拼多多",       ChannelType = "marketplace", Status = "active", CreatedAt = now },
            new OmsChannel { ChannelId = 4, ChannelCode = "DOUYIN",  ChannelName = "抖音小店",     ChannelType = "marketplace", Status = "active", CreatedAt = now },
            new OmsChannel { ChannelId = 5, ChannelCode = "SHOPIFY", ChannelName = "Shopify 独立站", ChannelType = "self_built",  Status = "active", CreatedAt = now },
            new OmsChannel { ChannelId = 6, ChannelCode = "AMAZON",  ChannelName = "Amazon 跨境",  ChannelType = "marketplace", Status = "active", CreatedAt = now },
            new OmsChannel { ChannelId = 7, ChannelCode = "MOCK",    ChannelName = "Mock 沙箱渠道", ChannelType = "marketplace", Status = "active", CreatedAt = now, Remark = "P2 渠道适配层沙箱（MockChannelAdapter）" }
        );

        db.Shops.AddRange(
            new OmsShop { ShopId = 1, ChannelId = 1, ShopCode = "TB-FLAGSHIP", ShopName = "章鱼旗舰店",     Region = "国内",   Currency = "CNY", Status = "active", CreatedAt = now },
            new OmsShop { ShopId = 2, ChannelId = 1, ShopCode = "TM-OFFICIAL", ShopName = "章鱼天猫官方",   Region = "国内",   Currency = "CNY", Status = "active", CreatedAt = now },
            new OmsShop { ShopId = 3, ChannelId = 2, ShopCode = "JD-FLAGSHIP", ShopName = "章鱼京东自营",   Region = "国内",   Currency = "CNY", Status = "active", CreatedAt = now },
            new OmsShop { ShopId = 4, ChannelId = 4, ShopCode = "DY-OFFICIAL", ShopName = "章鱼抖音官方",   Region = "国内",   Currency = "CNY", Status = "active", CreatedAt = now },
            new OmsShop { ShopId = 5, ChannelId = 6, ShopCode = "AMZ-US",      ShopName = "Octopus Amazon US", Region = "海外", Currency = "USD", Status = "active", CreatedAt = now },
            new OmsShop { ShopId = 6, ChannelId = 7, ShopCode = "MOCK-SANDBOX", ShopName = "Mock 沙箱店铺",     Region = "国内", Currency = "CNY", Status = "active", CreatedAt = now }
        );

        db.SkuMappings.AddRange(
            new OmsSkuMapping { MappingId = 1, ChannelId = 1, ChannelSkuCode = "TB-IPH15PRO-256", PlmProductId = 1, Note = "iPhone 15 Pro 256GB", CreatedAt = now },
            new OmsSkuMapping { MappingId = 2, ChannelId = 1, ChannelSkuCode = "TB-MI14-256",     PlmProductId = 2, Note = "小米 14 256GB",       CreatedAt = now },
            new OmsSkuMapping { MappingId = 3, ChannelId = 2, ChannelSkuCode = "JD-IPH15PRO",     PlmProductId = 1, Note = "iPhone 15 Pro 京东", CreatedAt = now },
            new OmsSkuMapping { MappingId = 4, ChannelId = 4, ChannelSkuCode = "DY-IPH15PRO",     PlmProductId = 1, Note = "iPhone 15 Pro 抖音", CreatedAt = now }
        );

        db.SyncUsers.AddRange(
            new OmsSyncUser { Id = 1, UmcUserId = 1, UserName = "admin", NickName = "超级管理员", Email = "admin@octopus.com", LastSyncAt = now },
            new OmsSyncUser { Id = 2, UmcUserId = 2, UserName = "zhangsan", NickName = "张三", Email = "zhangsan@octopus.com", LastSyncAt = now }
        );

        // 一条种子订单（淘宝旗舰店，已支付）
        var seedOrder = new OmsOrder
        {
            OrderId = 1,
            OrderNo = $"OMS-{now:yyyyMMdd}-0001",
            ShopId = 1, ChannelId = 1,
            ExternalOrderNo = "TB202611200001",
            CustomerName = "测试买家",
            CustomerPhone = "138****8888",
            ShipAddress = "上海市浦东新区芳甸路 1099 号",
            TotalAmount = 9999m, PaidAmount = 9999m,
            Currency = "CNY",
            Status = "paid",
            OrderDate = now.AddHours(-2),
            PaidAt = now.AddHours(-1),
            CreatedBy = 2,
            CreatedAt = now.AddHours(-2),
            UpdatedAt = now.AddHours(-1),
        };
        seedOrder.Items.Add(new OmsOrderItem
        {
            ChannelSkuCode = "TB-IPH15PRO-256",
            PlmProductId = 1,
            ProductName = "iPhone 15 Pro",
            Spec = "256GB 钛金色",
            Quantity = 1, UnitPrice = 9999m, Amount = 9999m,
        });
        db.Orders.Add(seedOrder);

        db.SaveChanges();
        }

        // CB-18 跨境平台案例数据：按业务键幂等补种，存量库重启也能看到新渠道。
        SeedCrossBorderDemo(db);
        // E2E-DEMO：PLM→OMS→WMS→FIN 端到端场景订单，按 ExternalOrderNo 业务键幂等。
        SeedLinkedScenarioDemo(db);
        // 易潮玩演示：电商渠道与店铺（docs/requirements/DEMO_COMPANY_PROFILE.md 契约，按业务键幂等）。
        SeedCompanyProfileShops(db);
        // 李四两笔成交业务：3 张订单进 oms_order，订单管理页可见（依赖上一步店铺已落地）。
        SeedLiSiOrders(db);
        // 订单层人工拆合单演示：待合单/待拆单候选 + 已合单/已拆单血缘结果，按业务键幂等。
        SeedOrderSplitMergeDemo(db);
        // 订单模拟锁库演示：持有/即将到期/作废占用/已兑现/已释放 + 拆合单凭证转移链，按业务键幂等。
        SeedOrderLockDemo(db);
    }

    /// <summary>
    /// 易潮玩电商渠道与店铺（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）。
    /// 幂等：渠道按 ChannelCode、店铺按 ShopCode 判定；独立 EY- 编号段，复用既有 DOUYIN/AMAZON/SHOPIFY。
    /// 存量库也能补种（在 if(!Channels.Any()) 块之外调用）。
    /// </summary>
    public static void SeedCompanyProfileShops(OmsDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = false;

        foreach (var (code, name, type) in DemoCompanyProfile.Channels)
        {
            if (db.Channels.Any(c => c.ChannelCode == code)) continue;
            db.Channels.Add(new OmsChannel
            {
                ChannelCode = code, ChannelName = name, ChannelType = type,
                Status = "active", CreatedAt = now,
                Remark = type == DemoCompanyProfile.ChannelTypePromotion ? "易潮玩内容推广渠道（不直接产生订单）" : null,
            });
            added = true;
        }
        if (added) db.SaveChanges();

        foreach (var (shopCode, channelCode, shopName, region, currency) in DemoCompanyProfile.Shops)
        {
            if (db.Shops.Any(s => s.ShopCode == shopCode)) continue;
            var channel = db.Channels.First(c => c.ChannelCode == channelCode);
            db.Shops.Add(new OmsShop
            {
                ChannelId = channel.ChannelId, ShopCode = shopCode, ShopName = shopName,
                Region = region, Currency = currency, Status = "active", CreatedAt = now,
            });
            added = true;
        }
        if (added) db.SaveChanges();
    }

    /// <summary>
    /// 李四两笔成交业务的订单（郭志业定制 1 张 + 李百诚月度订购 2 张）。
    /// 幂等：按 ExternalOrderNo（EY-LS-*）判定；固定 OrderId 9601+，被占用时回退自增。
    /// 跨库关联：CrmContractId 用契约固定值（CRM 是独立库，无法本地查询）；
    /// PlmProductId 用 DemoCompanyProfile.ProductIdFor（PLM 独立库）。
    /// </summary>
    public static void SeedLiSiOrders(OmsDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = false;

        foreach (var spec in DemoCompanyProfile.LiSiOrders)
        {
            if (db.Orders.Any(o => o.ExternalOrderNo == spec.ExternalOrderNo)) continue;
            var shop = db.Shops.FirstOrDefault(s => s.ShopCode == spec.ShopCode);
            if (shop == null) continue; // 店铺种子尚未落地，下次启动补种

            var orderId = DemoCompanyProfile.OrderIdFor(spec.ExternalOrderNo);
            if (orderId != 0 && db.Orders.Any(o => o.OrderId == orderId)) orderId = 0;

            var prod = DemoCompanyProfile.RequireProduct(spec.SkuCode);
            var amount = Math.Round(spec.Quantity * spec.UnitPrice, 2);
            var orderDate = DateTime.Parse(spec.OrderDate);
            var isCustom = spec.ExternalOrderNo == DemoCompanyProfile.LiSiOrders[0].ExternalOrderNo;

            var order = new OmsOrder
            {
                OrderId = orderId,
                OrderNo = $"OMS-{spec.ExternalOrderNo}",
                ShopId = shop.ShopId,
                ChannelId = shop.ChannelId,
                ExternalOrderNo = spec.ExternalOrderNo,
                PlatformOrderNo = spec.ExternalOrderNo,
                CustomerName = spec.CustomerName,
                CustomerPhone = spec.Phone,
                ShipAddress = isCustom
                    ? "浙江省金华市义乌市福田街道国际商贸城 2 区"
                    : "福建省福州市鼓楼区五四路 88 号",
                TotalAmount = amount,
                PaidAmount = spec.Status == "paid" ? amount : 0m,
                Currency = "CNY",
                Status = spec.Status,
                OrderDate = orderDate,
                PaidAt = spec.Status == "paid" ? orderDate.AddHours(1) : null,
                CrmContractId = DemoCompanyProfile.CrmContractIdFor(spec.ContractCode),
                Remark = spec.Remark,
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            order.Items.Add(new OmsOrderItem
            {
                ChannelSkuCode = spec.SkuCode,
                PlmProductId = DemoCompanyProfile.ProductIdFor(spec.SkuCode),
                ProductName = prod.ProductName,
                Spec = prod.Series,
                Quantity = spec.Quantity,
                UnitPrice = spec.UnitPrice,
                Amount = amount,
            });
            db.Orders.Add(order);
            added = true;
        }

        if (added) db.SaveChanges();
        Console.WriteLine($"[OmsDbSeeder] 李四订单种子完成：{DemoCompanyProfile.LiSiOrders.Length} 张（幂等）");
    }

    /// <summary>
    /// 订单层人工拆合单演示数据（P3），按 ExternalOrderNo / OperationId 业务键幂等，存量库重启可补种。
    /// 覆盖四类可直接在订单管理页操作的场景：
    /// 1) 待合单候选（2 张 created，勾选后点「合单」即可现场体验）；
    /// 2) 已合单结果（主单 merged + 2 张作废源单 + 血缘审计）；
    /// 3) 待拆单候选（1 张 created 多明细含赠品，点「拆单」即可现场体验）；
    /// 4) 已拆单结果（原单 cancelled + 2 张 paid 子单 + 已付分摊血缘）。
    /// </summary>
    public static void SeedOrderSplitMergeDemo(OmsDbContext db)
    {
        var shop = db.Shops.FirstOrDefault(s => s.ShopCode == "EY-ALI-01");
        if (shop == null) return;

        var now = DateTime.UtcNow;
        const string wh = "WH-YIWU-01";
        const string customer = "拆合单演示买家";
        const string address = "浙江省金华市义乌市福田街道国际商贸城 2 区 12 号";
        var catalog = DemoCompanyProfile.Products; // 0=鸣潮盲盒 68 / 1=霹雳赛车 45 / 2=艾莎玩偶 52
        var added = false;

        OmsOrder? MakeOrder(string ext, string status, decimal paid, double daysAgo, long preferredId,
            string orderType, string? groupNo, long? parentOrderId, string? remark,
            params (int skuIdx, decimal qty, bool gift)[] lines)
        {
            if (db.Orders.Any(o => o.ExternalOrderNo == ext)) return null;
            var orderDate = now.AddDays(-daysAgo);
            var orderId = db.Orders.Any(o => o.OrderId == preferredId) ? 0 : preferredId;
            var o = new OmsOrder
            {
                OrderId = orderId,
                OrderNo = $"OMS-{ext}",
                ShopId = shop.ShopId,
                ChannelId = shop.ChannelId,
                ExternalOrderNo = ext,
                PlatformOrderNo = ext,
                CustomerName = customer,
                CustomerPhone = "13900008888",
                ShipAddress = address,
                Currency = "CNY",
                Status = status,
                PaidAmount = paid,
                OrderType = orderType,
                ParentOrderId = parentOrderId,
                SplitGroup = groupNo,
                WarehouseCode = wh,
                OrderDate = orderDate,
                PaidAt = status == "paid" ? orderDate.AddHours(1) : null,
                CreatedBy = 1,
                Remark = remark,
                CreatedAt = orderDate,
                UpdatedAt = orderDate,
            };
            decimal total = 0;
            foreach (var (skuIdx, qty, gift) in lines)
            {
                var p = catalog[skuIdx];
                var amount = gift ? 0m : Math.Round(qty * p.Price, 2);
                o.Items.Add(new OmsOrderItem
                {
                    ChannelSkuCode = p.SkuCode,
                    PlmProductId = DemoCompanyProfile.ProductIdFor(p.SkuCode),
                    ProductName = p.ProductName,
                    Spec = p.Series,
                    Quantity = qty,
                    UnitPrice = gift ? 0m : p.Price,
                    Amount = amount,
                    IsGift = gift,
                });
                total += amount;
            }
            o.TotalAmount = total;
            db.Orders.Add(o);
            added = true;
            return o;
        }

        // 1) 待合单候选：同买家、同地址、同仓、同币种、同 created 状态
        MakeOrder("DEMO-SM-MERGE-READY-1", "created", 0, 0.8, 9701, "normal", null, null,
            "拆合单演示：待合单候选 A", (0, 2, false));
        MakeOrder("DEMO-SM-MERGE-READY-2", "created", 0, 0.6, 9702, "normal", null, null,
            "拆合单演示：待合单候选 B", (1, 1, false), (2, 1, false));

        // 2) 已合单结果：源单作废并指向主单，主单保留合并后的全部明细与已付金额
        const string mergeGroup = "MERGE-DEMO-0001";
        MakeOrder("DEMO-SM-MERGED-SRC-1", "cancelled", 68m, 2.4, 9711, "merged", mergeGroup, 9710,
            $"合单至:OMS-DEMO-SM-MERGED-MAIN | 操作:{mergeGroup}", (0, 1, false));
        MakeOrder("DEMO-SM-MERGED-SRC-2", "cancelled", 52m, 2.3, 9712, "merged", mergeGroup, 9710,
            $"合单至:OMS-DEMO-SM-MERGED-MAIN | 操作:{mergeGroup}", (2, 1, false));
        MakeOrder("DEMO-SM-MERGED-MAIN", "paid", 120m, 2.3, 9710, "merged", mergeGroup, null,
            "合并来源:OMS-DEMO-SM-MERGED-SRC-1,OMS-DEMO-SM-MERGED-SRC-2 | 操作:" + mergeGroup,
            (0, 1, false), (2, 1, false));

        // 3) 待拆单候选：多明细 + 赠品行，可在页面按整条明细归组
        MakeOrder("DEMO-SM-SPLIT-READY", "created", 0, 0.4, 9721, "normal", null, null,
            "拆合单演示：待拆单候选", (0, 2, false), (1, 1, false), (2, 1, false), (1, 1, true));

        // 4) 已拆单结果：原单 paid 113，子单按金额分摊 68 + 45，赠品随子单 1
        const string splitGroup = "SPLIT-DEMO-0001";
        MakeOrder("DEMO-SM-SPLIT-PARENT", "cancelled", 113m, 3.2, 9730, "split", splitGroup, null,
            "拆单生成:OMS-DEMO-SM-SPLIT-CHILD-1,OMS-DEMO-SM-SPLIT-CHILD-2 | 操作:" + splitGroup,
            (0, 1, false), (1, 1, false), (2, 1, true));
        MakeOrder("DEMO-SM-SPLIT-CHILD-1", "paid", 68m, 3.2, 9731, "split", splitGroup, 9730,
            $"来源单号:OMS-DEMO-SM-SPLIT-PARENT | 操作:{splitGroup}", (0, 1, false), (2, 1, true));
        MakeOrder("DEMO-SM-SPLIT-CHILD-2", "paid", 45m, 3.2, 9732, "split", splitGroup, 9730,
            $"来源单号:OMS-DEMO-SM-SPLIT-PARENT | 操作:{splitGroup}", (1, 1, false));

        if (added) db.SaveChanges();

        if (!db.OrderLineages.Any(l => l.OperationId == "DEMO-LINEAGE-MERGE-1"))
        {
            db.OrderLineages.Add(new OmsOrderLineage
            {
                OperationId = "DEMO-LINEAGE-MERGE-1",
                Action = "merge",
                GroupNo = mergeGroup,
                SourceOrderIds = JsonSerializer.Serialize(new List<long> { 9711, 9712 }),
                ResultOrderIds = JsonSerializer.Serialize(new List<long> { 9710 }),
                Reason = "同买家同地址合并发货",
                OperatorId = 1,
                OperatorName = "admin",
                SnapshotJson = JsonSerializer.Serialize(new
                {
                    beforeTotal = 120m, afterTotal = 120m, beforePaid = 120m, afterPaid = 120m,
                    skuQuantities = new Dictionary<string, decimal>
                    {
                        [catalog[0].SkuCode] = 1m, [catalog[2].SkuCode] = 1m,
                    },
                }),
                CreatedAt = now.AddDays(-2.3),
            });
            added = true;
        }
        if (!db.OrderLineages.Any(l => l.OperationId == "DEMO-LINEAGE-SPLIT-1"))
        {
            db.OrderLineages.Add(new OmsOrderLineage
            {
                OperationId = "DEMO-LINEAGE-SPLIT-1",
                Action = "split",
                GroupNo = splitGroup,
                SourceOrderIds = JsonSerializer.Serialize(new List<long> { 9730 }),
                ResultOrderIds = JsonSerializer.Serialize(new List<long> { 9731, 9732 }),
                Reason = "按仓库/包裹拆分",
                OperatorId = 1,
                OperatorName = "admin",
                SnapshotJson = JsonSerializer.Serialize(new
                {
                    beforeTotal = 113m, afterTotal = 113m, beforePaid = 113m, afterPaid = 113m,
                    paidAllocation = new[] { 68m, 45m },
                    skuQuantities = new Dictionary<string, decimal>
                    {
                        [catalog[0].SkuCode] = 1m, [catalog[1].SkuCode] = 1m,
                        ["GIFT:" + catalog[2].SkuCode] = 1m,
                    },
                }),
                CreatedAt = now.AddDays(-3.2),
            });
            added = true;
        }
        if (added)
        {
            db.SaveChanges();
            Console.WriteLine("[OmsDbSeeder] 拆合单演示种子完成（待合单/待拆单/已合单/已拆单，幂等）");
        }
    }

    /// <summary>
    /// 订单模拟锁库演示：持有/即将到期/作废占用/已兑现/已释放 + 拆合单凭证转移链，按业务键幂等。
    /// </summary>
    public static void SeedOrderLockDemo(OmsDbContext db)
    {
        var shop = db.Shops.FirstOrDefault(s => s.ShopCode == "EY-ALI-01");
        if (shop == null) return;
        var now = DateTime.UtcNow;
        const string wh = "WH-YIWU-01";
        var catalog = DemoCompanyProfile.Products;
        var changed = false;
        var pendingEvents = new List<(OmsOrderLock row, string action, string? from, string reason, string? sourceOp, object? snapshot)>();

        OmsOrder? EnsureOrder(string ext, string status, decimal paid, double daysAgo,
            string remark, params (int idx, decimal qty)[] lines)
        {
            var existing = db.Orders.Include(x => x.Items).FirstOrDefault(o => o.ExternalOrderNo == ext);
            if (existing != null) return existing;
            var dt = now.AddDays(-daysAgo);
            var o = new OmsOrder
            {
                OrderNo = $"OMS-{ext}",
                ShopId = shop.ShopId, ChannelId = shop.ChannelId, ExternalOrderNo = ext,
                PlatformOrderNo = ext, CustomerName = "锁库演示买家", CustomerPhone = "13900009999",
                ShipAddress = "浙江省金华市义乌市福田街道国际商贸城 2 区 12 号",
                Currency = "CNY", Status = status, PaidAmount = paid, OrderType = "normal",
                WarehouseCode = wh, OrderDate = dt, PaidAt = status == "paid" || status == "processing" ? dt.AddHours(1) : null,
                CreatedBy = 1, Remark = remark, CreatedAt = dt, UpdatedAt = dt,
            };
            foreach (var (idx, qty) in lines)
            {
                var p = catalog[idx];
                o.Items.Add(new OmsOrderItem
                {
                    ChannelSkuCode = p.SkuCode, PlmProductId = DemoCompanyProfile.ProductIdFor(p.SkuCode),
                    ProductName = p.ProductName, Spec = p.Series, Quantity = qty,
                    UnitPrice = p.Price, Amount = Math.Round(qty * p.Price, 2),
                });
            }
            o.TotalAmount = o.Items.Sum(i => i.Amount);
            db.Orders.Add(o);
            changed = true;
            return o;
        }

        void EnsureLock(OmsOrder order, string sku, int qty, string status, DateTime? expiresAt,
            string reason, string? sourceOp, string action, string? fromStatus = null, object? snapshot = null)
        {
            if (db.OrderLocks.Any(l => l.OrderId == order.OrderId && l.ChannelSkuCode == sku && l.Status == status)) return;
            var items = order.Items.Count > 0
                ? order.Items
                : db.OrderItems.Where(i => i.OrderId == order.OrderId).ToList();
            var item = items.FirstOrDefault(i => !i.IsGift && i.ChannelSkuCode == sku)
                ?? items.FirstOrDefault(i => !i.IsGift) ?? items.FirstOrDefault();
            if (item == null) return;
            var row = new OmsOrderLock
            {
                OrderId = order.OrderId, OrderItemId = item.ItemId, OrderNo = order.OrderNo,
                ChannelSkuCode = sku, WarehouseCode = wh, Quantity = qty, Status = status,
                LockedAt = now.AddMinutes(-5), ExpiresAt = expiresAt,
                ClosedAt = status == "held" ? null : now.AddMinutes(-1),
                ReleaseReason = status == "held" ? null : reason,
                SourceOperationId = sourceOp, OperatorName = "demo-seed",
            };
            db.OrderLocks.Add(row);
            pendingEvents.Add((row, action, fromStatus, reason, sourceOp, snapshot));
            changed = true;
        }

        void EnsureStock(string sku, int locked)
        {
            if (db.InventoryStocks.Any(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh)) return;
            db.InventoryStocks.Add(new OmsInventoryStock
            {
                ChannelSkuCode = sku, WarehouseCode = wh, AvailableQty = 100,
                LockedQty = locked, UpdatedAt = now, StockType = "duty_paid",
            });
            changed = true;
        }

        var held = EnsureOrder("DEMO-LOCK-HELD", "created", 0, 0.1, "锁库演示：正常持有（25 分钟到期）", (0, 2));
        var soon = EnsureOrder("DEMO-LOCK-SOON", "created", 0, 0.05, "锁库演示：5 分钟后到期，可观察倒计时与自动释放", (1, 1));
        var cancelledHeld = EnsureOrder("DEMO-LOCK-CANCELLED-HELD", "cancelled", 0, 0.2,
            "锁库演示：作废单异常占用，点击「作废/异常对账」修复", (2, 3));
        var consumed = EnsureOrder("DEMO-LOCK-CONSUMED", "processing", 136m, 0.4, "锁库演示：下推兑现", (0, 2));
        var released = EnsureOrder("DEMO-LOCK-RELEASED", "cancelled", 0, 0.5, "锁库演示：未付款超时释放", (1, 1));

        // 演示库重启时刷新已过期的 demo held 凭证，避免隔几小时后 TTL 扫描把全部演示锁库释放掉。
        foreach (var lockRow in db.OrderLocks.Where(l => l.Status == "held" && l.OperatorName == "demo-seed"
            && l.ExpiresAt != null && l.ExpiresAt < now))
        {
            lockRow.ExpiresAt = now.AddMinutes(25);
            lockRow.LockedAt = now.AddMinutes(-5);
            changed = true;
        }

        if (changed) db.SaveChanges();

        if (held != null) EnsureLock(held, catalog[0].SkuCode, 2, "held", now.AddMinutes(25), "", "LOCK-DEMO-HELD", "lock", null, new { demo = "正常持有" });
        if (soon != null) EnsureLock(soon, catalog[1].SkuCode, 1, "held", now.AddMinutes(5), "", "LOCK-DEMO-SOON", "lock", null, new { demo = "即将到期" });
        // 作废单异常占用：ExpiresAt 为 null，后台超时任务不会清理，专供对账修复演示
        if (cancelledHeld != null) EnsureLock(cancelledHeld, catalog[2].SkuCode, 3, "held", null, "", "LOCK-DEMO-ANOMALY", "lock", null, new { demo = "作废单占用" });
        if (consumed != null) EnsureLock(consumed, catalog[0].SkuCode, 2, "consumed", null, "wms_consumed", "LOCK-DEMO-CONSUMED", "consume", "held", new { demo = "兑现" });
        if (released != null) EnsureLock(released, catalog[1].SkuCode, 1, "released", null, "payment_timeout", "LOCK-DEMO-RELEASED", "expire", "held", new { demo = "超时释放" });

        // 拆合单演示订单补齐凭证，使页面执行拆/合单时能看到锁库凭证随血缘转移
        var smCases = new (string ext, string status, string? sourceOp, string action, string reason)[]
        {
            ("DEMO-SM-MERGE-READY-1", "held", null, "lock", ""),
            ("DEMO-SM-MERGE-READY-2", "held", null, "lock", ""),
            ("DEMO-SM-MERGED-MAIN", "held", "DEMO-LINEAGE-MERGE-1", "lock", "order_merged"),
            ("DEMO-SM-SPLIT-READY", "held", null, "lock", ""),
            ("DEMO-SM-SPLIT-CHILD-1", "held", "DEMO-LINEAGE-SPLIT-1", "lock", "order_split"),
            ("DEMO-SM-SPLIT-CHILD-2", "held", "DEMO-LINEAGE-SPLIT-1", "lock", "order_split"),
            ("DEMO-SM-MERGED-SRC-1", "transferred", "DEMO-LINEAGE-MERGE-1", "transfer", "order_merged"),
            ("DEMO-SM-MERGED-SRC-2", "transferred", "DEMO-LINEAGE-MERGE-1", "transfer", "order_merged"),
            ("DEMO-SM-SPLIT-PARENT", "transferred", "DEMO-LINEAGE-SPLIT-1", "transfer", "order_split"),
        };
        foreach (var (ext, status, sourceOp, action, reason) in smCases)
        {
            var o = db.Orders.Include(x => x.Items).FirstOrDefault(x => x.ExternalOrderNo == ext);
            if (o == null) continue;
            foreach (var line in o.Items.Where(i => !i.IsGift))
            {
                var qty = (int)Math.Ceiling(line.Quantity);
                EnsureLock(o, line.ChannelSkuCode, qty, status,
                    status == "held" ? (o.Status == "paid" ? null : now.AddMinutes(30)) : null,
                    reason, sourceOp, action, status == "transferred" ? "held" : null);
            }
        }

        if (changed) db.SaveChanges();
        if (pendingEvents.Count > 0)
        {
            foreach (var (row, action, from, reason, sourceOp, snapshot) in pendingEvents)
                db.OrderLockEvents.Add(new OmsOrderLockEvent
                {
                    LockId = row.LockId, OrderId = row.OrderId, OrderNo = row.OrderNo,
                    Action = action, FromStatus = from, ToStatus = row.Status,
                    ChannelSkuCode = row.ChannelSkuCode, WarehouseCode = row.WarehouseCode,
                    Quantity = row.Quantity, Reason = reason, SourceOperationId = sourceOp,
                    OperatorName = "demo-seed", SnapshotJson = snapshot is null ? null : JsonSerializer.Serialize(snapshot),
                    CreatedAt = row.LockedAt,
                });
            db.SaveChanges();
        }

        foreach (var (sku, locked) in new[]
        {
            (catalog[0].SkuCode, 2 + 2), (catalog[1].SkuCode, 1), (catalog[2].SkuCode, 3),
        }) EnsureStock(sku, locked);

        if (changed) Console.WriteLine("[OmsDbSeeder] 订单模拟锁库演示种子完成（幂等）");
    }

    /// <summary>
    /// 端到端演示订单：与 WMS/FIN 共享 DemoScenarioCatalog 契约，按平台订单号（ExternalOrderNo）幂等。
    /// 商品按真实 PLM 主数据：TS-RED-M（PLM 4 纯棉圆领 T 恤）、DR-WHT-S（PLM 5 法式碎花连衣裙）。
    /// 订单状态覆盖 completed / refunded / shipped 三条完整链路，另补 paid/risk_hold/presale/cancelled 展示状态分布。
    /// </summary>
    private static void SeedLinkedScenarioDemo(OmsDbContext db)
    {
        var now = DateTime.UtcNow;

        // 阶段 0：端到端链路需要的渠道/店铺/真实 SKU 映射（按业务键幂等）
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var channel = db.Channels.FirstOrDefault(x => x.ChannelCode == chain.Platform);
            if (channel == null)
            {
                channel = new OmsChannel { ChannelCode = chain.Platform, ChannelName = $"{chain.Platform} 跨境", ChannelType = "marketplace", Status = "active", CreatedAt = now };
                db.Channels.Add(channel);
                db.SaveChanges();
            }
            // 链路 A 用 TS-RED-M，链路 B 用 DR-WHT-S —— 均为 PLM 真实 SKU，不自造编码
            if (!db.Shops.Any(x => x.ShopCode == chain.ShopCode))
                db.Shops.Add(new OmsShop { ChannelId = channel.ChannelId, ShopCode = chain.ShopCode, ShopName = $"Octopus {chain.ShopCode}", Region = "海外", Currency = chain.Currency, Status = "active", CreatedAt = now });
            // 一单多 SKU：为链路所有明细 SKU 建立真实 PLM 渠道映射（混装链路需多个映射）
            foreach (var line in DemoScenarioCatalog.Lines(chain))
            {
                if (db.SkuMappings.Any(x => x.ChannelId == channel.ChannelId && x.ChannelSkuCode == line.SkuCode)) continue;
                db.SkuMappings.Add(new OmsSkuMapping
                {
                    ChannelId = channel.ChannelId, ChannelSkuCode = line.SkuCode,
                    PlmProductId = line.SkuCode == "TS-RED-M" ? 4 : 5,
                    Note = $"E2E-DEMO 锚定 PLM 真实 SKU {line.SkuCode}", CreatedAt = now,
                });
            }
        }
        db.SaveChanges();

        // 阶段 0.5：存量库升级——旧版链路订单只有单商品明细，按契约 Lines 补多商品并重算金额（保留主键）。
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var existing = db.Orders.Include(x => x.Items).FirstOrDefault(x => x.ExternalOrderNo == chain.ChainKey);
            if (existing is null) continue;
            foreach (var line in DemoScenarioCatalog.Lines(chain))
            {
                if (existing.Items.Any(x => x.ChannelSkuCode == line.SkuCode)) continue;
                existing.Items.Add(new OmsOrderItem
                {
                    ChannelSkuCode = line.SkuCode, PlmProductId = line.SkuCode == "TS-RED-M" ? 4 : 5,
                    ProductName = line.SkuCode == "TS-RED-M" ? "纯棉圆领 T 恤" : "法式碎花连衣裙",
                    Spec = line.SkuCode == "TS-RED-M" ? "红色 M 码" : "白色 S 码",
                    Quantity = line.Qty, UnitPrice = line.UnitPrice, Amount = line.Qty * line.UnitPrice,
                });
            }
            existing.TotalAmount = DemoScenarioCatalog.OrderAmount(chain);
            if (existing.PaidAmount < existing.TotalAmount && existing.Status != "cancelled")
                existing.PaidAmount = existing.TotalAmount;
        }
        db.SaveChanges();

        // 阶段 1：三条端到端订单（状态与契约一致），主键自增，按 ExternalOrderNo 判重
        foreach (var chain in DemoScenarioCatalog.All)
        {
            if (db.Orders.Any(x => x.ExternalOrderNo == chain.ChainKey)) continue;
            var shop = db.Shops.First(x => x.ShopCode == chain.ShopCode);
            var channel = db.Channels.First(x => x.ChannelCode == chain.Platform);
            // 订单金额 = 多商品明细之和（契约单一真相来源，与 WMS/FIN 对齐）
            var amount = DemoScenarioCatalog.OrderAmount(chain);
            var order = new OmsOrder
            {
                OrderNo = DemoScenarioCatalog.OmsOrderNo(chain),
                ShopId = shop.ShopId, ChannelId = channel.ChannelId,
                ExternalOrderNo = chain.ChainKey, PlatformOrderNo = chain.ChainKey,
                CustomerName = $"E2E-{chain.DestinationCountry} 买家", CustomerPhone = "138****0000",
                ShipAddress = $"{chain.DestinationCountry} 演示收货地址",
                TotalAmount = amount, PaidAmount = amount, Currency = chain.Currency, CurrencyCode = chain.Currency,
                Status = chain.OrderStatus, DestinationCountry = chain.DestinationCountry,
                Carrier = "SIM-DHL", TrackingNo = DemoScenarioCatalog.TrackingNo(chain),
                TrackingStatus = chain.LabelStatus,
                OrderDate = now.AddDays(-6), PaidAt = now.AddDays(-6).AddHours(1),
                ShippedAt = now.AddDays(-4), CompletedAt = chain.OrderStatus == "completed" ? now.AddDays(-1) : null,
                CreatedBy = 1, CreatedAt = now.AddDays(-6), UpdatedAt = now.AddDays(-1),
            };
            // 一单多 SKU 明细（真实 PLM 商品，混装链路 >1 行）
            foreach (var line in DemoScenarioCatalog.Lines(chain))
            {
                order.Items.Add(new OmsOrderItem
                {
                    ChannelSkuCode = line.SkuCode, PlmProductId = line.SkuCode == "TS-RED-M" ? 4 : 5,
                    ProductName = line.SkuCode == "TS-RED-M" ? "纯棉圆领 T 恤" : "法式碎花连衣裙",
                    Spec = line.SkuCode == "TS-RED-M" ? "红色 M 码" : "白色 S 码",
                    Quantity = line.Qty, UnitPrice = line.UnitPrice, Amount = line.Qty * line.UnitPrice,
                });
            }
            db.Orders.Add(order);
        }
        db.SaveChanges();

        // 阶段 2：售后退款单（链路 B），与订单、FIN 红冲凭证用 AfterSaleNo 串联
        var detained = DemoScenarioCatalog.Detained;
        var refundedOrder = db.Orders.First(x => x.ExternalOrderNo == detained.ChainKey);
        if (!db.AfterSales.Any(x => x.AfterSaleNo == DemoScenarioCatalog.AfterSaleNo(detained)))
        {
            var afterSale = new OmsAfterSale
            {
                AfterSaleNo = DemoScenarioCatalog.AfterSaleNo(detained),
                OrderId = refundedOrder.OrderId, AfterSaleType = "refund",
                Amount = DemoScenarioCatalog.OrderAmount(detained), Reason = "清关扣关无法交付，平台退款（E2E 演示）",
                Status = "completed", FinanceVoucherNo = detained.FinVoucherNo,
                CustomerNote = "买家申请全额退款", OperatorNote = "海关扣关确认后同意退款",
                CreatedBy = 1, CreatedAt = now.AddDays(-3), ApprovedAt = now.AddDays(-3), CompletedAt = now.AddDays(-2),
            };
            var orderItems = db.OrderItems.Where(x => x.OrderId == refundedOrder.OrderId).ToList();
            foreach (var line in DemoScenarioCatalog.Lines(detained))
            {
                var oi = orderItems.First(x => x.ChannelSkuCode == line.SkuCode);
                afterSale.Items.Add(new OmsAfterSaleItem
                {
                    OrderItemId = oi.ItemId, ChannelSkuCode = line.SkuCode,
                    PlmProductId = line.SkuCode == "TS-RED-M" ? 4 : 5,
                    ProductName = line.SkuCode == "TS-RED-M" ? "纯棉圆领 T 恤" : "法式碎花连衣裙",
                    Quantity = line.Qty, Amount = line.Qty * line.UnitPrice,
                });
            }
            db.AfterSales.Add(afterSale);
            db.SaveChanges(); // 先落库拿到真实 AfterSaleId，再写审计
            db.AfterSaleAudits.Add(new OmsAfterSaleAudit
            {
                AfterSaleId = afterSale.AfterSaleId, FromStatus = "approved", ToStatus = "completed",
                Action = "refund_completed", Operator = "system", Note = "FIN 红冲凭证已登记", CreatedAt = now.AddDays(-2),
            });
        }
        db.SaveChanges();

        // 阶段 3：订单状态多样化补充（只展示渠道订单状态分布，不生成履约链）
        foreach (var (chainKey, status, orderType) in DemoScenarioCatalog.ExtraOrderStates)
        {
            if (db.Orders.Any(x => x.ExternalOrderNo == chainKey)) continue;
            var shop = db.Shops.First(x => x.ShopCode == "AMZ-DE");
            var channel = db.Channels.First(x => x.ChannelCode == "AMAZON");
            var order = new OmsOrder
            {
                OrderNo = $"OMS-{chainKey}", ShopId = shop.ShopId, ChannelId = channel.ChannelId,
                ExternalOrderNo = chainKey, PlatformOrderNo = chainKey,
                CustomerName = $"状态演示-{status}", ShipAddress = "DE 演示地址",
                TotalAmount = 89m, PaidAmount = status == "paid" || status == "presale" ? 89m : 0m,
                Currency = "EUR", CurrencyCode = "EUR", Status = status,
                DestinationCountry = "DE", OrderType = orderType,
                OrderDate = now.AddDays(-2), CreatedBy = 1, CreatedAt = now.AddDays(-2), UpdatedAt = now.AddDays(-1),
            };
            order.Items.Add(new OmsOrderItem
            {
                ChannelSkuCode = "TS-RED-M", PlmProductId = 4, ProductName = "纯棉圆领 T 恤",
                Spec = "红色 M 码", Quantity = 1, UnitPrice = 89m, Amount = 89m,
            });
            db.Orders.Add(order);
        }
        db.SaveChanges();

        // 阶段 4（CB-17）：多渠道库存共享样本——按链路 SKU + 目的仓 + StockType 落库，
        // 可售口径 = AvailableQty - LockedQty 且仅 duty_paid；在途单独记录不进可售（防超卖）。
        foreach (var chain in DemoScenarioCatalog.All)
        {
            foreach (var line in DemoScenarioCatalog.Lines(chain))
            {
                var whCode = DemoScenarioCatalog.WarehouseCode(chain);
                var stockType = whCode == "WH-CN-NINGBO" ? "bonded" : "duty_paid";
                if (db.InventoryStocks.Any(x => x.ChannelSkuCode == line.SkuCode && x.WarehouseCode == whCode
                        && x.StockType == stockType)) continue;
                db.InventoryStocks.Add(new OmsInventoryStock
                {
                    ChannelSkuCode = line.SkuCode, PlmProductId = line.SkuCode == "TS-RED-M" ? 4 : 5,
                    WarehouseCode = whCode, StockType = stockType,
                    CountryCode = chain.DestinationCountry,
                    AvailableQty = (int)(50 * line.Qty), LockedQty = (int)(5 * line.Qty),
                    InTransitQty = chain.ChainKey == DemoScenarioCatalog.InTransit.ChainKey ? 20 : 0,
                    UpdatedAt = now,
                });
            }
        }
        db.SaveChanges();
    }

    /// <summary>
    /// CB-18：跨境平台渠道/店铺/SKU 映射演示数据，按唯一业务键幂等补种。
    /// 必须在基准种子之后单独执行；主键交给数据库自增，不硬编码。
    /// </summary>
    private static void SeedCrossBorderDemo(OmsDbContext db)
    {
        var now = DateTime.UtcNow;
        foreach (var (code, name, type) in new[]
        {
            ("TIKTOK", "TikTok Shop 跨境", "marketplace"),
            ("TEMU", "Temu 跨境", "marketplace"),
        })
        {
            if (!db.Channels.Any(x => x.ChannelCode == code))
                db.Channels.Add(new OmsChannel { ChannelCode = code, ChannelName = name, ChannelType = type, Status = "active", CreatedAt = now });
        }
        db.SaveChanges();

        var crossBorderShops = new[]
        {
            ("AMZ-US", "AMAZON", "Octopus Amazon US", "USD"),
            ("SHP-EU", "SHOPIFY", "Octopus Shopify EU", "EUR"),
            ("TT-US", "TIKTOK", "Octopus TikTok US", "USD"),
            ("TEMU-EU", "TEMU", "Octopus Temu EU", "EUR"),
        };
        foreach (var (shopCode, channelCode, shopName, currency) in crossBorderShops)
        {
            var channel = db.Channels.First(x => x.ChannelCode == channelCode);
            if (!db.Shops.Any(x => x.ShopCode == shopCode))
                db.Shops.Add(new OmsShop { ChannelId = channel.ChannelId, ShopCode = shopCode, ShopName = shopName, Region = "海外", Currency = currency, Status = "active", CreatedAt = now });
        }
        db.SaveChanges();

        // 每个跨境店铺一个已映射 SKU；未映射 SKU 由 adapter 样本提供，用于「未映射落异常单」演示。
        foreach (var (shopCode, channelCode) in crossBorderShops.Select(x => (x.Item1, x.Item2)))
        {
            var channel = db.Channels.First(x => x.ChannelCode == channelCode);
            var mappedSku = $"{channelCode}-SKU-MAPPED";
            if (!db.SkuMappings.Any(x => x.ChannelId == channel.ChannelId && x.ChannelSkuCode == mappedSku))
                db.SkuMappings.Add(new OmsSkuMapping { ChannelId = channel.ChannelId, ChannelSkuCode = mappedSku, PlmProductId = 4, Note = $"CB-18 跨境演示映射（{shopCode}）", CreatedAt = now });
        }
        db.SaveChanges();
    }

    /// <summary>FR-04：订单规则模板（默认关闭，避免影响既有测试与演示数据）</summary>
    private static void SeedOrderRules(OmsDbContext db)
    {
        var now = DateTime.UtcNow;
        if (!db.OrderRules.Any())
        {
            db.OrderRules.AddRange(
                new OmsOrderRule
                {
                    RuleName = "同买家同地址 30 分钟内合单",
                    RuleType = "merge", Priority = 100, IsActive = false,
                    ConditionsJson = "{\"sameCustomerAddress\":true,\"timeWindowMinutes\":30}",
                    ActionsJson = "{}", CreatedAt = now, UpdatedAt = now
                },
                new OmsOrderRule
                {
                    RuleName = "满 500 元赠品演示",
                    RuleType = "gift", Priority = 50, IsActive = false,
                    ConditionsJson = "{\"minAmount\":500}",
                    ActionsJson = "{\"giftSkuCode\":\"GIFT-PEN\",\"giftProductName\":\"章鱼定制签字笔\",\"giftSpec\":\"黑色\",\"giftQuantity\":1}",
                    CreatedAt = now, UpdatedAt = now
                });
            db.SaveChanges();
        }
    }

    /// <summary>FR-05 库存分配模板（默认停用，避免影响既有测试与演示数据）</summary>
    private static void SeedInventoryRules(OmsDbContext db)
    {
        var now = DateTime.UtcNow;
        if (!db.InventorySyncRules.Any())
        {
            db.InventorySyncRules.Add(new OmsInventorySyncRule
            {
                RuleName = "默认多仓分配（库存不足转预售）",
                RuleType = "allocate",
                Priority = 100,
                IsActive = false,
                ConditionsJson = "{\"skuCodes\":[],\"minAvailableQty\":1}",
                ActionsJson = "{\"warehousePriority\":[\"WH-HZ\",\"WH-SH\"],\"allowMultiWarehouse\":true,\"shortageStrategy\":\"presale\"}",
                Remark = "启用后按仓库优先级分配可售库存；不足时转预售（可改 block 拦截）",
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        if (!db.InventoryStocks.Any())
        {
            db.InventoryStocks.AddRange(
                new OmsInventoryStock { ChannelSkuCode = "TB-IPH15PRO-256", PlmProductId = 1, WarehouseCode = "WH-HZ", AvailableQty = 50, LockedQty = 0, UpdatedAt = now },
                new OmsInventoryStock { ChannelSkuCode = "TB-IPH15PRO-256", PlmProductId = 1, WarehouseCode = "WH-SH", AvailableQty = 30, LockedQty = 0, UpdatedAt = now },
                new OmsInventoryStock { ChannelSkuCode = "TB-MI14-256", PlmProductId = 2, WarehouseCode = "WH-HZ", AvailableQty = 100, LockedQty = 0, UpdatedAt = now });
        }
        db.SaveChanges();
    }

    /// <summary>
    /// FR-04/FR-05 列级自愈：EnsureCreated 只对新库建全表/全列，存量库需补齐规则表与订单 lineage、库存字段（ADR-007）。
    /// </summary>
    private static void EnsureSchema(OmsDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS oms_order_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleName TEXT NOT NULL,
    RuleType TEXT NOT NULL,
    ShopId INTEGER NULL,
    ChannelId INTEGER NULL,
    Priority INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    ConditionsJson TEXT NOT NULL DEFAULT '{}',
    ActionsJson TEXT NOT NULL DEFAULT '{}',
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_order_rule_type_active ON oms_order_rule(RuleType, IsActive, Priority);

CREATE TABLE IF NOT EXISTS oms_inventory_sync_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleName TEXT NOT NULL,
    RuleType TEXT NOT NULL DEFAULT 'allocate',
    ShopId INTEGER NULL,
    ChannelId INTEGER NULL,
    Priority INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    ConditionsJson TEXT NOT NULL DEFAULT '{}',
    ActionsJson TEXT NOT NULL DEFAULT '{}',
    Version INTEGER NOT NULL DEFAULT 1,
    Remark TEXT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_inv_rule_type_active ON oms_inventory_sync_rule(RuleType, IsActive, Priority);

CREATE TABLE IF NOT EXISTS oms_inventory_rule_audit (
    AuditId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleId INTEGER NOT NULL,
    Action TEXT NOT NULL,
    Version INTEGER NOT NULL,
    SnapshotJson TEXT NOT NULL DEFAULT '{}',
    Operator TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_inv_rule_audit_rule ON oms_inventory_rule_audit(RuleId);

CREATE TABLE IF NOT EXISTS oms_inventory_stock (
    StockId INTEGER PRIMARY KEY AUTOINCREMENT,
    ChannelSkuCode TEXT NOT NULL,
    PlmProductId INTEGER NULL,
    WarehouseCode TEXT NOT NULL,
    AvailableQty INTEGER NOT NULL DEFAULT 0,
    LockedQty INTEGER NOT NULL DEFAULT 0,
    UpdatedAt TEXT NOT NULL,
    StockType TEXT NOT NULL DEFAULT 'duty_paid',
    InTransitQty INTEGER NOT NULL DEFAULT 0,
    CountryCode TEXT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_oms_inv_stock_sku_wh ON oms_inventory_stock(ChannelSkuCode, WarehouseCode);

CREATE TABLE IF NOT EXISTS oms_inventory_sync_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    ShopId INTEGER NOT NULL,
    ChannelSkuCode TEXT NOT NULL,
    Quantity INTEGER NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'pending',
    RetryCount INTEGER NOT NULL DEFAULT 0,
    NextRetryAt TEXT NULL,
    LeaseUntil TEXT NULL,
    ErrorMessage TEXT NULL,
    RuleId INTEGER NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_inv_sync_event_queue ON oms_inventory_sync_event(Status, NextRetryAt, LeaseUntil);

CREATE TABLE IF NOT EXISTS oms_after_sale_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    AfterSaleId INTEGER NOT NULL,
    OrderItemId INTEGER NULL,
    ChannelSkuCode TEXT NOT NULL,
    PlmProductId INTEGER NULL,
    ProductName TEXT NOT NULL,
    Quantity DECIMAL(18,4) NOT NULL DEFAULT 0,
    Amount DECIMAL(18,2) NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS IX_oms_after_sale_item_as ON oms_after_sale_item(AfterSaleId);

CREATE TABLE IF NOT EXISTS oms_after_sale_audit (
    AuditId INTEGER PRIMARY KEY AUTOINCREMENT,
    AfterSaleId INTEGER NOT NULL,
    FromStatus TEXT NOT NULL,
    ToStatus TEXT NOT NULL,
    Action TEXT NOT NULL,
    Operator TEXT NULL,
    Note TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_after_sale_audit_as ON oms_after_sale_audit(AfterSaleId);

CREATE TABLE IF NOT EXISTS oms_risk_blacklist (
    BlacklistId INTEGER PRIMARY KEY AUTOINCREMENT,
    MatchType TEXT NOT NULL DEFAULT 'buyer',
    MatchValue TEXT NOT NULL,
    Reason TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1,
    ExpiresAt TEXT NULL,
    CreatedBy TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_risk_blacklist_match ON oms_risk_blacklist(MatchType, MatchValue);

CREATE TABLE IF NOT EXISTS oms_risk_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleName TEXT NOT NULL,
    RuleType TEXT NOT NULL DEFAULT 'high_frequency',
    ShopId INTEGER NULL,
    Priority INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    Action TEXT NOT NULL DEFAULT 'review',
    ConditionsJson TEXT NOT NULL DEFAULT '{}',
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_risk_rule_type_active ON oms_risk_rule(RuleType, IsActive, Priority);

CREATE TABLE IF NOT EXISTS oms_risk_review (
    ReviewId INTEGER PRIMARY KEY AUTOINCREMENT,
    OrderId INTEGER NOT NULL,
    Source TEXT NOT NULL,
    Reason TEXT NOT NULL,
    Status TEXT NOT NULL DEFAULT 'pending',
    Operator TEXT NULL,
    OperatorNote TEXT NULL,
    CreatedAt TEXT NOT NULL,
    ReviewedAt TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_risk_review_status ON oms_risk_review(Status, CreatedAt);

CREATE TABLE IF NOT EXISTS oms_tracking_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    WmsLabelId INTEGER NOT NULL,
    TrackingNo TEXT NOT NULL,
    Carrier TEXT NULL,
    DestinationCountry TEXT NULL,
    Status TEXT NOT NULL,
    ExceptionType TEXT NULL,
    EventAt TEXT NOT NULL,
    MatchStatus TEXT NOT NULL DEFAULT 'unmatched',
    PlatformPushStatus TEXT NOT NULL DEFAULT 'skipped',
    OrderId INTEGER NULL,
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_oms_tracking_event_dedup ON oms_tracking_event(WmsLabelId, Status, EventAt);
CREATE TABLE IF NOT EXISTS oms_after_sale_webhook (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    AfterSaleNo TEXT NOT NULL,
    AfterSaleType TEXT NOT NULL DEFAULT '',
    Status TEXT NOT NULL DEFAULT 'skipped',
    PayloadJson TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_after_sale_webhook_no ON oms_after_sale_webhook(AfterSaleNo);

CREATE TABLE IF NOT EXISTS oms_order_lineage (
    LineageId INTEGER PRIMARY KEY AUTOINCREMENT,
    OperationId TEXT NOT NULL,
    Action TEXT NOT NULL,
    GroupNo TEXT NOT NULL,
    SourceOrderIds TEXT NOT NULL DEFAULT '[]',
    ResultOrderIds TEXT NOT NULL DEFAULT '[]',
    Reason TEXT NULL,
    OperatorId INTEGER NOT NULL DEFAULT 0,
    OperatorName TEXT NULL,
    SnapshotJson TEXT NOT NULL DEFAULT '{}',
    CreatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_oms_order_lineage_operation ON oms_order_lineage(OperationId);
CREATE INDEX IF NOT EXISTS IX_oms_order_lineage_group ON oms_order_lineage(GroupNo);

CREATE TABLE IF NOT EXISTS oms_order_lock (
    LockId INTEGER PRIMARY KEY AUTOINCREMENT,
    OrderId INTEGER NOT NULL,
    OrderItemId INTEGER NOT NULL DEFAULT 0,
    OrderNo TEXT NOT NULL,
    ChannelSkuCode TEXT NOT NULL,
    WarehouseCode TEXT NOT NULL,
    Quantity INTEGER NOT NULL DEFAULT 0,
    Status TEXT NOT NULL DEFAULT 'held',
    LockedAt TEXT NOT NULL,
    ExpiresAt TEXT NULL,
    ClosedAt TEXT NULL,
    ParentLockId INTEGER NULL,
    SourceOperationId TEXT NULL,
    ReleaseReason TEXT NULL,
    OperatorName TEXT NULL,
    AllocationRuleId INTEGER NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_order_lock_order ON oms_order_lock(OrderId, Status);
CREATE INDEX IF NOT EXISTS IX_oms_order_lock_expiry ON oms_order_lock(Status, ExpiresAt);
CREATE INDEX IF NOT EXISTS IX_oms_order_lock_source ON oms_order_lock(SourceOperationId);

CREATE TABLE IF NOT EXISTS oms_order_lock_event (
    EventId INTEGER PRIMARY KEY AUTOINCREMENT,
    LockId INTEGER NOT NULL,
    OrderId INTEGER NOT NULL,
    OrderNo TEXT NOT NULL,
    Action TEXT NOT NULL,
    FromStatus TEXT NULL,
    ToStatus TEXT NOT NULL,
    ChannelSkuCode TEXT NOT NULL,
    WarehouseCode TEXT NOT NULL,
    Quantity INTEGER NOT NULL DEFAULT 0,
    Reason TEXT NULL,
    SourceOperationId TEXT NULL,
    OperatorName TEXT NULL,
    SnapshotJson TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_oms_order_lock_event_lock ON oms_order_lock_event(LockId);
CREATE INDEX IF NOT EXISTS IX_oms_order_lock_event_order ON oms_order_lock_event(OrderId);";
                cmd.ExecuteNonQuery();
            }

            foreach (var (table, col, def) in new[]
            {
                ("oms_order", "OrderType", "TEXT NOT NULL DEFAULT 'normal'"),
                ("oms_order", "ParentOrderId", "INTEGER NULL"),
                ("oms_order", "SplitGroup", "TEXT NULL"),
                ("oms_order", "PresaleActivatedAt", "TEXT NULL"),
                ("oms_order", "WarehouseCode", "TEXT NULL"),
                ("oms_order", "AllocationRuleId", "INTEGER NULL"),
                // CB-18 跨境订单：目的国 / 币种 / 平台原始订单号（ADR-007 存量库补列）
                ("oms_order", "DestinationCountry", "TEXT NULL"),
                ("oms_order", "CurrencyCode", "TEXT NULL"),
                ("oms_order", "PlatformOrderNo", "TEXT NULL"),
                // CB-22 轨迹回执：承运商 / 运单号 / 最新状态
                ("oms_order", "Carrier", "TEXT NULL"),
                ("oms_order", "TrackingNo", "TEXT NULL"),
                ("oms_order", "TrackingStatus", "TEXT NULL"),
                // 履约截止时间：默认下单 + 履约时效，支持人工调整与「最近/最晚到期」组合排序
                ("oms_order", "FulfillmentDueAt", "TEXT NULL"),
                ("oms_after_sale", "FinanceVoucherNo", "TEXT NULL"),
                ("oms_after_sale", "WmsOutboundOrderId", "INTEGER NULL"),
                ("oms_after_sale", "ApprovedAt", "TEXT NULL"),
                ("oms_after_sale", "WmsRmaNo", "TEXT NULL"),
                ("oms_order_item", "IsGift", "INTEGER NOT NULL DEFAULT 0"),
                ("oms_order_item", "SourceRuleId", "INTEGER NULL"),
                // CB-17 多渠道库存共享：库存属性 / 在途 / 目的国（ADR-007 存量库补列）
                ("oms_inventory_stock", "StockType", "TEXT NOT NULL DEFAULT 'duty_paid'"),
                ("oms_inventory_stock", "InTransitQty", "INTEGER NOT NULL DEFAULT 0"),
                ("oms_inventory_stock", "CountryCode", "TEXT NULL"),
            })
            {
                if (!TableExists(conn, table) || ColumnExists(conn, table, col)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {col} {def}";
                cmd.ExecuteNonQuery();
                Console.WriteLine($"[OmsDbSeeder] 列级自愈：{table}.{col} 已补齐");
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }

        // 存量订单履约截止时间回填：默认下单时间 + 48 小时（与新建订单默认时效一致）
        var missingDue = db.Orders.Where(x => x.FulfillmentDueAt == null).ToList();
        if (missingDue.Count > 0)
        {
            foreach (var o in missingDue) o.FulfillmentDueAt = o.OrderDate.AddHours(48);
            db.SaveChanges();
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

using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-33 仓储计费引擎：按货主 + 费用类型 + 计费基准定价，逐笔登记计费事件，按期间出账。
/// 复用 CB-04 双金额台账（CurrencyService）与 CB-06 计量（计费重）。</summary>
public class BillingService(WmsDbContext db, CurrencyService currency, OutboundCustomsInfoService customsInfo)
{
    public static readonly string[] FeeTypes =
        ["storage", "inbound", "outbound", "labeling", "first_mile", "duty", "last_mile"];

    public async Task<object> GetRulesAsync(long? ownerId, string? feeType)
    {
        var q = db.BillingRules.AsQueryable();
        if (ownerId.HasValue) q = q.Where(x => x.OwnerId == ownerId || x.OwnerId == null);
        if (!string.IsNullOrWhiteSpace(feeType)) q = q.Where(x => x.FeeType == feeType);
        var rows = await q.OrderByDescending(x => x.RuleId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsBillingRule? Rule, string? Error)> UpsertRuleAsync(WmsBillingRule req)
    {
        if (!FeeTypes.Contains(req.FeeType)) return (null, $"费用类型必须是 {string.Join("/", FeeTypes)}");
        if (req.UnitPrice < 0) return (null, "单价不能为负数");
        if (req.RuleId > 0)
        {
            var existing = await db.BillingRules.FindAsync(req.RuleId);
            if (existing is null) return (null, "规则不存在");
            existing.RuleName = req.RuleName; existing.FeeType = req.FeeType;
            existing.ChargeBasis = req.ChargeBasis; existing.UnitPrice = req.UnitPrice;
            existing.CurrencyCode = req.CurrencyCode; existing.MinQty = req.MinQty;
            existing.OwnerId = req.OwnerId; existing.EffectiveFrom = req.EffectiveFrom;
            existing.EffectiveTo = req.EffectiveTo; existing.IsActive = req.IsActive;
            await db.SaveChangesAsync();
            return (existing, null);
        }
        req.CreatedAt = DateTime.UtcNow;
        db.BillingRules.Add(req);
        await db.SaveChangesAsync();
        return (req, null);
    }

    private async Task<WmsBillingRule?> MatchRuleAsync(string feeType, long? ownerId, DateTime at)
    {
        var rules = await db.BillingRules
            .Where(x => x.IsActive && x.FeeType == feeType && (x.OwnerId == ownerId || x.OwnerId == null))
            .ToListAsync();
        return rules.Where(x => (x.EffectiveFrom == null || x.EffectiveFrom <= at)
                             && (x.EffectiveTo == null || x.EffectiveTo >= at))
            .OrderByDescending(x => x.OwnerId.HasValue).ThenByDescending(x => x.RuleId)
            .FirstOrDefault();
    }

    /// <summary>仓租：按库存占仓天数 × 体积（无体积时按件）计费。同一库存+期间幂等。</summary>
    public async Task<(WmsChargeEvent? Ev, string? Error)> CalculateStorageAsync(long? ownerId, DateTime from, DateTime to)
    {
        var rule = await MatchRuleAsync("storage", ownerId, to);
        if (rule is null) return (null, "缺少有效的仓租计费规则");
        var invs = await db.Inventories
            .Where(x => !ownerId.HasValue || x.OwnerId == ownerId)
            .Include(x => x.Warehouse).ToListAsync();
        var totalDays = Math.Max(1, (to - from).Days);
        decimal totalQty = 0;
        foreach (var inv in invs)
        {
            var start = inv.FirstReceivedAt ?? inv.UpdatedAt;
            var days = Math.Max(0, (to - start).TotalDays);
            var qty = rule.ChargeBasis == "volume" ? inv.Quantity : 1m;
            totalQty += qty * (decimal)days;
        }
        if (totalQty < rule.MinQty) totalQty = 0;
        return await RecordEventAsync(rule, "INVENTORY", $"STORAGE-{ownerId ?? 0}-{from:yyyyMMdd}-{to:yyyyMMdd}",
            totalQty, rule.ChargeBasis == "volume" ? "cbm*day" : "piece*day", to);
    }

    /// <summary>出库操作费：按出库单包裹计费重。</summary>
    public async Task<(WmsChargeEvent? Ev, string? Error)> CalculateOutboundAsync(long outboundId)
    {
        var order = await db.OutboundOrders.FindAsync(outboundId);
        if (order is null) return (null, "出库单不存在");
        var wh = await db.Warehouses.FindAsync(order.WarehouseId);
        var rule = await MatchRuleAsync("outbound", wh?.OwnerId, DateTime.UtcNow);
        if (rule is null) return (null, "缺少有效的出库操作费规则");
        // 阶段 2 收尾：计费重 / 体积 / 件数统一走外挂服务读取（外挂优先、回退主表）
        var customs = await customsInfo.GetForOrderAsync(order);
        var qty = rule.ChargeBasis == "weight" ? Math.Max(customs.PackageWeight, 1m)
            : rule.ChargeBasis == "volume" ? Math.Max(customs.PackageVolume, 0.001m) : customs.ParcelCount;
        return await RecordEventAsync(rule, "OUTBOUND", order.OutboundCode, qty,
            rule.ChargeBasis switch { "weight" => "kg", "volume" => "cbm", _ => "parcel" }, DateTime.UtcNow);
    }

    /// <summary>贴标费：按贴标作业单件数。</summary>
    public async Task<(WmsChargeEvent? Ev, string? Error)> CalculateLabelingAsync(long labelOrderId)
    {
        var order = await db.LabelingOrders.FindAsync(labelOrderId);
        if (order is null) return (null, "贴标作业单不存在");
        var rule = await MatchRuleAsync("labeling", null, DateTime.UtcNow);
        if (rule is null) return (null, "缺少有效的贴标费规则");
        return await RecordEventAsync(rule, "LABEL_ORDER", order.LabelOrderNo, 1m, "order", DateTime.UtcNow);
    }

    /// <summary>头程运费：按头程单毛重。</summary>
    public async Task<(WmsChargeEvent? Ev, string? Error)> CalculateFirstMileAsync(long shipmentId)
    {
        var shipment = await db.HeadwayShipments.FindAsync(shipmentId);
        if (shipment is null) return (null, "头程单不存在");
        var rule = await MatchRuleAsync("first_mile", null, DateTime.UtcNow);
        if (rule is null) return (null, "缺少有效的头程运费规则");
        var qty = rule.ChargeBasis == "weight" ? Math.Max(shipment.GrossWeight, 1m) : shipment.PackageCount;
        return await RecordEventAsync(rule, "HEADWAY", shipment.ShipmentNo, qty,
            rule.ChargeBasis == "weight" ? "kg" : "package", DateTime.UtcNow);
    }

    private async Task<(WmsChargeEvent? Ev, string? Error)> RecordEventAsync(
        WmsBillingRule rule, string refType, string refNo, decimal qty, string unit, DateTime at)
    {
        var existing = await db.ChargeEvents.FirstOrDefaultAsync(
            x => x.FeeType == rule.FeeType && x.RefType == refType && x.RefNo == refNo);
        if (existing is not null) return (existing, null);
        var amount = Math.Round(qty * rule.UnitPrice, 4);
        var ev = new WmsChargeEvent
        {
            FeeType = rule.FeeType, RefType = refType, RefNo = refNo, OwnerId = rule.OwnerId,
            Qty = qty, Unit = unit, Amount = amount, CurrencyCode = rule.CurrencyCode,
            OccurredAt = at,
        };
        db.ChargeEvents.Add(ev);
        await db.SaveChangesAsync();
        // 双金额台账：FEE 类型，原币 + 本位币（汇率缺失时仅保留事件，不影响主业务）。
        await currency.RecordAsync(new RecordAmountRequest("FEE", $"{refType}:{refNo}", rule.CurrencyCode, amount, at));
        return (ev, null);
    }

    public async Task<object> GetUnbilledAsync(string? feeType)
    {
        var q = db.ChargeEvents.Where(x => x.BilledBillId == null);
        if (!string.IsNullOrWhiteSpace(feeType)) q = q.Where(x => x.FeeType == feeType);
        var rows = await q.OrderBy(x => x.OccurredAt).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>按货主 + 期间生成账单：归集未出账事件，按费用类型合并为账单行。</summary>
    public async Task<(WmsBillingBill? Bill, string? Error)> GenerateBillAsync(long? ownerId, string billNo, DateTime from, DateTime to)
    {
        if (await db.BillingBills.AnyAsync(x => x.BillNo == billNo)) return (null, $"账单号 {billNo} 已存在");
        var events = await db.ChargeEvents
            .Where(x => x.BilledBillId == null && (!ownerId.HasValue || x.OwnerId == ownerId || x.OwnerId == null)
                        && x.OccurredAt >= from && x.OccurredAt <= to)
            .ToListAsync();
        if (events.Count == 0) return (null, "期间内无待计费事件");
        var bill = new WmsBillingBill
        {
            BillNo = billNo, OwnerId = ownerId, CurrencyCode = "CNY",
            PeriodFrom = from, PeriodTo = to, CreatedAt = DateTime.UtcNow,
        };
        foreach (var g in events.GroupBy(x => x.FeeType))
        {
            var list = g.ToList();
            var original = Math.Round(list.Sum(x => x.Amount), 4);
            var rate = await currency.ConvertAsync(new ConvertRequest(original, list[0].CurrencyCode, "CNY", to));
            var baseAmount = rate.Error is null ? Math.Round(rate.Amount, 4) : original;
            bill.Items.Add(new WmsBillingBillItem
            {
                FeeType = g.Key, RefType = "AGGREGATE", RefNo = $"{g.Key}:{list.Count}",
                Qty = Math.Round(list.Sum(x => x.Qty), 4), Unit = list[0].Unit,
                UnitPrice = list[0].Amount / Math.Max(list[0].Qty, 1m),
                OriginalAmount = original, BaseAmount = baseAmount,
                Rate = rate.Error is null ? rate.Rate : 1m,
            });
        }
        bill.TotalOriginalAmount = Math.Round(bill.Items.Sum(x => x.OriginalAmount), 4);
        bill.TotalBaseAmount = Math.Round(bill.Items.Sum(x => x.BaseAmount), 4);
        db.BillingBills.Add(bill);
        await db.SaveChangesAsync();
        foreach (var ev in events) ev.BilledBillId = bill.BillId;
        await db.SaveChangesAsync();
        return (bill, null);
    }

    public async Task<object> GetBillsAsync(long? ownerId, string? status)
    {
        var q = db.BillingBills.Include(x => x.Items).AsQueryable();
        if (ownerId.HasValue) q = q.Where(x => x.OwnerId == ownerId);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.BillId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>账单过账：登记双金额记录，FIN 确认凭证存在且已过账后才标记账单 posted。</summary>
    public async Task<(WmsBillingBill? Bill, string? Error)> PostBillAsync(long billId, string voucherNo)
    {
        var bill = await db.BillingBills.FindAsync(billId);
        if (bill is null) return (null, "账单不存在");
        if (bill.Status == "posted") return (null, "账单已过账");
        if (string.IsNullOrWhiteSpace(voucherNo)) return (null, "FIN 凭证号不能为空");

        var (amount, recordError) = await currency.RecordAsync(
            new RecordAmountRequest("FEE", bill.BillNo, bill.CurrencyCode, bill.TotalOriginalAmount));
        if (amount is null) return (null, recordError ?? "双金额登记失败");
        if (amount.Status == "posted")
        {
            if (amount.FinVoucherNo != voucherNo)
                return (null, $"该账单双金额已关联 FIN 凭证 {amount.FinVoucherNo}，不能改绑 {voucherNo}");
        }
        else
        {
            var (_, postError) = await currency.PostToFinAsync(amount.AmountId, voucherNo);
            if (postError is not null) return (null, postError);
        }

        bill.Status = "posted";
        bill.FinVoucherNo = voucherNo;
        await db.SaveChangesAsync();
        return (bill, null);
    }
}

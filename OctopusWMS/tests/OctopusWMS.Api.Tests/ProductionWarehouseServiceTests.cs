using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// YE-35 生产仓（蔡明）服务层测试：在隔离库上跑全量种子，验证五大环节的作业逻辑、
/// 拦截门禁、库存过账与流水留痕，以及种子快照的正确性与幂等性。
/// 核心不变量：种子与作业不得把主仓可用库存降到破坏三款工单齐套（rate=1）。
/// </summary>
public class ProductionWarehouseServiceTests
{
    private static SqliteConnection NewSeededDb(out WmsDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
        db = new WmsDbContext(options);
        db.Database.EnsureCreated();
        WmsDbSeeder.Seed(db);
        return conn;
    }

    private static long WhId(WmsDbContext db, string code) =>
        db.Warehouses.First(w => w.WarehouseCode == code).WarehouseId;
    private static long LocId(WmsDbContext db, long whId, string code) =>
        db.Locations.First(l => l.WarehouseId == whId && l.LocationCode == code).LocationId;

    private static StockLedgerService Ledger(WmsDbContext db) => new(db);
    private static PutawayService Putaway(WmsDbContext db) => new(db, Ledger(db));
    private static ProductionPickingService Picking(WmsDbContext db) => new(db, Ledger(db), new KittingService(db));
    private static LineSideService LineSide(WmsDbContext db) => new(db, Ledger(db));
    private static MaterialReturnService Returns(WmsDbContext db) => new(db, Ledger(db), Putaway(db));
    private static CycleCountService Counts(WmsDbContext db) => new(db, Ledger(db));

    private const long Cm = 513;

    // ── 种子快照 ─────────────────────────────────────────────

    [Fact]
    public void Seed_CreatesLineSideWarehouse_Rules_AndStock()
    {
        using var conn = NewSeededDb(out var db);
        var lineWh = db.Warehouses.FirstOrDefault(w => w.WarehouseCode == "WH-EY-LS");
        lineWh.Should().NotBeNull();
        lineWh!.WarehouseType.Should().Be("line_side");
        db.LineSideRules.Count().Should().Be(3);
        // LS-01 低于触发线（30 < 50）。
        var ls01 = LocId(db, lineWh.WarehouseId, "LS-01");
        var stock = db.Inventories.First(x => x.WarehouseId == lineWh.WarehouseId
            && x.LocationId == ls01 && x.ProductCode == "MAT-EY-001");
        stock.Quantity.Should().Be(30m);
        stock.StockStatus.Should().Be("in_production");
    }

    [Fact]
    public async Task Seed_MainMaterialRows_GetLocations_WithoutReducingKitting()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        // 主物料行已分配存储库位，但数量未减——三款工单仍齐套。
        foreach (var code in new[] { "MAT-EY-001", "MAT-EY-004", "MAT-EY-006" })
        {
            var inv = db.Inventories.First(x => x.WarehouseId == mainWh && x.ProductCode == code
                && x.StockStatus == "available" && x.CustomsStatus == "none");
            inv.LocationId.Should().NotBeNull();
            inv.Quantity.Should().Be(DemoCompanyProfile.TotalMaterialPurchased(code));
        }
        var kitting = new KittingService(db);
        foreach (var wo in DemoCompanyProfile.ProductionOrders)
        {
            var r = await kitting.ComputeAsync(wo.SkuCode, wo.PlannedQty);
            r.Complete.Should().BeTrue();
            r.Rate.Should().Be(1m);
        }
    }

    [Fact]
    public void Seed_CreatesAllFiveStageDocuments()
    {
        using var conn = NewSeededDb(out var db);
        db.PutawayTasks.Should().Contain(x => x.TaskNo == "PT-CM-001" && x.Status == "pending");
        var wave = db.PickWaves.Include(x => x.Items).First(x => x.WaveNo == "WV-CM-001");
        wave.Status.Should().Be("handed_over");
        wave.Items.Should().HaveCount(3);
        wave.Items.Sum(x => x.RequiredQty).Should().Be(103m + 102m + 101m);
        var ret = db.MaterialReturns.Include(x => x.Items).First(x => x.ReturnNo == "RT-CM-001");
        ret.Status.Should().Be("receiving");
        ret.Items.First(x => x.MaterialCode == "MAT-EY-004").OverConsumption.Should().BeTrue();
        db.Remnants.Should().Contain(x => x.RemnantCode == "RM-EY-000001" && x.Quantity == 2m);
        db.JitReplenishments.Should().Contain(x => x.JitNo == "JIT-CM-001" && x.Quantity == 170m && x.Status == "pending");
        db.CycleCounts.Should().Contain(x => x.CountNo == "CC-CM-001" && x.Status == "diff_pending");
        db.CycleCounts.Should().Contain(x => x.CountNo == "CC-CM-000" && x.Status == "closed");
        db.StockAdjusts.Should().Contain(x => x.AdjustNo == "ADJ-CM-000" && x.Status == "applied");
    }

    [Fact]
    public void Seed_IsIdempotent()
    {
        using var conn = NewSeededDb(out var db);
        var before = (
            waves: db.PickWaves.Count(), returns: db.MaterialReturns.Count(),
            remnants: db.Remnants.Count(), jits: db.JitReplenishments.Count(),
            counts: db.CycleCounts.Count(), adjusts: db.StockAdjusts.Count(),
            putaways: db.PutawayTasks.Count(), rules: db.LineSideRules.Count(),
            locations: db.Locations.Count(), warehouses: db.Warehouses.Count());
        WmsDbSeeder.SeedCaiMingProductionWarehouse(db);
        db.SaveChanges();
        var after = (
            waves: db.PickWaves.Count(), returns: db.MaterialReturns.Count(),
            remnants: db.Remnants.Count(), jits: db.JitReplenishments.Count(),
            counts: db.CycleCounts.Count(), adjusts: db.StockAdjusts.Count(),
            putaways: db.PutawayTasks.Count(), rules: db.LineSideRules.Count(),
            locations: db.Locations.Count(), warehouses: db.Warehouses.Count());
        after.Should().BeEquivalentTo(before);
    }

    // ── 环节①：上架（扫错库位/物料拦截 + 退料回库转可用）────────

    [Fact]
    public async Task Putaway_ScanWrongLocation_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var task = db.PutawayTasks.First(x => x.TaskNo == "PT-CM-001");
        var (t, err) = await Putaway(db).ScanConfirmAsync(task.PutawayId, "A-01-01", "MAT-EY-006", Cm);
        t.Should().BeNull();
        err.Should().Contain("库位不符");
        db.PutawayTasks.First(x => x.PutawayId == task.PutawayId).Status.Should().Be("pending");
    }

    [Fact]
    public async Task Putaway_ScanWrongMaterial_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var task = db.PutawayTasks.First(x => x.TaskNo == "PT-CM-001");
        var (t, err) = await Putaway(db).ScanConfirmAsync(task.PutawayId, "A-01-03", "MAT-EY-001", Cm);
        t.Should().BeNull();
        err.Should().Contain("物料条码不符");
    }

    [Fact]
    public async Task Putaway_CorrectScan_ConvertsReturnToAvailable_AndLedgers()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var task = db.PutawayTasks.First(x => x.TaskNo == "PT-CM-001");
        var availBefore = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-006"
            && x.StockStatus == "available").Sum(x => x.Quantity);

        var (t, err) = await Putaway(db).ScanConfirmAsync(task.PutawayId, "A-01-03", "MAT-EY-006", Cm);
        err.Should().BeNull();
        t!.Status.Should().Be("done");
        t.ActualLocationId.Should().Be(LocId(db, mainWh, "A-01-03"));

        // return 态减少 10.1，available 增加 10.1（退料回库转可用）。
        var returnQty = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-006"
            && x.StockStatus == "return").Sum(x => x.Quantity);
        returnQty.Should().Be(0m);
        var availAfter = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-006"
            && x.StockStatus == "available").Sum(x => x.Quantity);
        availAfter.Should().Be(availBefore + 10.1m);
        db.BondedLedgers.Should().Contain(x => x.RefType == "PUTAWAY" && x.RefNo == "PT-CM-001");
    }

    // ── 环节②：齐套发料（看板 / 余料优先 / 漏扫拦截 / 所有权转移）──

    [Fact]
    public async Task KittingBoard_AllOrdersGreen()
    {
        using var conn = NewSeededDb(out var db);
        var board = await Picking(db).KittingBoardAsync(null);
        var rows = (System.Collections.IEnumerable)board.GetType().GetProperty("rows")!.GetValue(board)!;
        foreach (var row in rows)
        {
            var light = (string)row.GetType().GetProperty("light")!.GetValue(row)!;
            light.Should().Be("green");
        }
    }

    [Fact]
    public async Task ReleaseWave_ReservesRemnantFirst_AndLocksMain()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var (wave, err) = await Picking(db).ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        err.Should().BeNull();
        wave!.Status.Should().Be("released");
        // MAT-EY-005 余料 2 优先预占，主库锁定 = 102 - 2 = 100。
        var item005 = wave.Items.First(x => x.MaterialCode == "MAT-EY-005");
        item005.RemnantQty.Should().Be(2m);
        item005.LockedQty.Should().Be(100m);
        db.Remnants.First(x => x.RemnantCode == "RM-EY-000001").ReservedQty.Should().Be(2m);
        // 主库 MAT-EY-004 锁定 103。
        var locked004 = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-004"
            && x.StockStatus == "available").Sum(x => x.LockedQuantity);
        locked004.Should().Be(103m);
    }

    [Fact]
    public async Task ReleaseWave_DuplicateActive_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var svc = Picking(db);
        var (_, err1) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        err1.Should().BeNull();
        var (_, err2) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        err2.Should().Contain("已有活跃波次");
    }

    [Fact]
    public async Task ReleaseWave_InsufficientKitting_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var (_, err) = await Picking(db).ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-001", 5000m), Cm);
        err.Should().Contain("齐套不足");
    }

    [Fact]
    public async Task Handover_MissingScan_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        // 只扫部分物料，交接应被拦截（漏扫不放行）。
        await svc.ScanPickAsync(wave!.WaveId, "MAT-EY-004", 103m, Cm);
        var (_, err) = await svc.HandoverAsync(wave.WaveId, "TL-TEST", Cm);
        err.Should().Contain("漏扫不放行");
        db.PickWaves.First(x => x.WaveId == wave.WaveId).Status.Should().NotBe("handed_over");
    }

    [Fact]
    public async Task Handover_FullScan_TransfersOwnership_ToLineSide()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var lineWh = WhId(db, "WH-EY-LS");
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        foreach (var item in wave!.Items)
            await svc.ScanPickAsync(wave.WaveId, item.MaterialCode, item.RequiredQty, Cm);

        var mainBefore = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-004"
            && x.StockStatus == "available").Sum(x => x.Quantity);
        var (handed, err) = await svc.HandoverAsync(wave.WaveId, "TL-TEST", Cm);
        err.Should().BeNull();
        handed!.Status.Should().Be("handed_over");
        handed.FeedDocNo.Should().Be("TL-TEST");

        // 主库扣减锁定量，线边 LS-IN 以 in_production 增加全量需求。
        var mainAfter = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-004"
            && x.StockStatus == "available").Sum(x => x.Quantity);
        mainAfter.Should().Be(mainBefore - 103m);
        var lsIn = LocId(db, lineWh, "LS-IN");
        var lineQty = db.Inventories.Where(x => x.WarehouseId == lineWh && x.LocationId == lsIn
            && x.ProductCode == "MAT-EY-004" && x.StockStatus == "in_production").Sum(x => x.Quantity);
        lineQty.Should().Be(5.3m + 103m); // 种子已有 5.3 + 本次交接 103
        // 余料台账扣减。
        db.Remnants.First(x => x.RemnantCode == "RM-EY-000001").Quantity.Should().Be(0m);
        db.BondedLedgers.Should().Contain(x => x.RefType == "PROD_ISSUE" && x.RefNo == wave.WaveNo);
    }

    [Fact]
    public async Task ScanPick_OverRequired_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        var (_, err) = await svc.ScanPickAsync(wave!.WaveId, "MAT-EY-004", 200m, Cm);
        err.Should().Contain("超出需求");
    }

    [Fact]
    public async Task CancelWave_ReleasesLockAndRemnantReservation()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-002"), Cm);
        var (_, err) = await svc.CancelWaveAsync(wave!.WaveId);
        err.Should().BeNull();
        db.PickWaves.First(x => x.WaveId == wave.WaveId).Status.Should().Be("cancelled");
        db.Remnants.First(x => x.RemnantCode == "RM-EY-000001").ReservedQty.Should().Be(0m);
        var locked = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-004"
            && x.StockStatus == "available").Sum(x => x.LockedQuantity);
        locked.Should().Be(0m);
    }

    // ── 环节③：线边补料（触发 + 扫错拦截 + 主库扣线边增）────────

    [Fact]
    public async Task LineSide_DeliverWrongLocation_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var jit = db.JitReplenishments.First(x => x.JitNo == "JIT-CM-001");
        var (_, err) = await LineSide(db).DeliverAsync(jit.JitId, "LS-02", "MAT-EY-001", Cm);
        err.Should().Contain("库位不符");
    }

    [Fact]
    public async Task LineSide_DeliverCorrect_DeductsMainAddsLineSide()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var lineWh = WhId(db, "WH-EY-LS");
        var jit = db.JitReplenishments.First(x => x.JitNo == "JIT-CM-001");
        var mainBefore = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-001"
            && x.StockStatus == "available").Sum(x => x.Quantity);
        var (done, err) = await LineSide(db).DeliverAsync(jit.JitId, "LS-01", "MAT-EY-001", Cm);
        err.Should().BeNull();
        done!.Status.Should().Be("done");
        var mainAfter = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == "MAT-EY-001"
            && x.StockStatus == "available").Sum(x => x.Quantity);
        mainAfter.Should().Be(mainBefore - 170m);
        var ls01 = LocId(db, lineWh, "LS-01");
        var lineQty = db.Inventories.Where(x => x.WarehouseId == lineWh && x.LocationId == ls01
            && x.ProductCode == "MAT-EY-001" && x.StockStatus == "in_production").Sum(x => x.Quantity);
        lineQty.Should().Be(30m + 170m);
        db.BondedLedgers.Should().Contain(x => x.RefType == "JIT_REPLEN" && x.RefNo == "JIT-CM-001");
    }

    [Fact]
    public async Task LineSide_CheckTriggers_NoDuplicateWhenPendingExists()
    {
        using var conn = NewSeededDb(out var db);
        var result = await LineSide(db).CheckTriggersAsync(null);
        var created = (System.Collections.ICollection)result.GetType().GetProperty("created")!.GetValue(result)!;
        created.Count.Should().Be(0, "JIT-CM-001 已在途，不应重复生成");
    }

    // ── 环节④：退料（核算 / 超耗门禁 / 余料赋码 / 回库上架）────────

    [Fact]
    public async Task Return_Create_ComputesExpectedRemnantFromBom()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        // 用 WO-EY-003 新建发料波次并交接，再建退料单（避免碰种子 RT-CM-001）。
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-003"), Cm);
        foreach (var item in wave!.Items) await svc.ScanPickAsync(wave.WaveId, item.MaterialCode, item.RequiredQty, Cm);
        await svc.HandoverAsync(wave.WaveId, "TL-003", Cm);

        var (ret, err) = await Returns(db).CreateAsync(new CreateReturnRequest(mainWh, "WO-EY-003", 90m), Cm);
        err.Should().BeNull();
        var item007 = ret!.Items.First(x => x.MaterialCode == "MAT-EY-007");
        item007.IssuedQty.Should().Be(104m);
        item007.ConsumedQty.Should().Be(93.6m);
        item007.ExpectedRemnantQty.Should().Be(10.4m);
    }

    [Fact]
    public async Task Return_CloseWithoutOverConsumptionReason_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-003"), Cm);
        foreach (var item in wave!.Items) await svc.ScanPickAsync(wave.WaveId, item.MaterialCode, item.RequiredQty, Cm);
        await svc.HandoverAsync(wave.WaveId, "TL-003", Cm);
        var (ret, _) = await Returns(db).CreateAsync(new CreateReturnRequest(mainWh, "WO-EY-003", 90m), Cm);
        // MAT-EY-007 只退 5（应退 10.4）→ 超耗。
        await Returns(db).ScanReceiveAsync(ret!.ReturnId, "MAT-EY-007", 5m, Cm);
        await Returns(db).ScanReceiveAsync(ret.ReturnId, "MAT-EY-008", 10.2m, Cm);
        await Returns(db).ScanReceiveAsync(ret.ReturnId, "MAT-EY-006", 10.1m, Cm);
        var (_, err, _) = await Returns(db).CloseAsync(ret.ReturnId, [], Cm);
        err.Should().Contain("超耗");
        db.MaterialReturns.First(x => x.ReturnId == ret.ReturnId).Status.Should().NotBe("closed");
    }

    [Fact]
    public async Task Return_CloseWithReason_PostsReturnStock_CodesRemnant_CreatesPutaway()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var svc = Picking(db);
        var (wave, _) = await svc.ReleaseWaveAsync(new ReleaseWaveRequest(mainWh, "WO-EY-003"), Cm);
        foreach (var item in wave!.Items) await svc.ScanPickAsync(wave.WaveId, item.MaterialCode, item.RequiredQty, Cm);
        await svc.HandoverAsync(wave.WaveId, "TL-003", Cm);
        var (ret, _) = await Returns(db).CreateAsync(new CreateReturnRequest(mainWh, "WO-EY-003", 90m), Cm);
        await Returns(db).ScanReceiveAsync(ret!.ReturnId, "MAT-EY-007", 5m, Cm);
        await Returns(db).ScanReceiveAsync(ret.ReturnId, "MAT-EY-008", 10.2m, Cm);
        await Returns(db).ScanReceiveAsync(ret.ReturnId, "MAT-EY-006", 10.1m, Cm);

        var inputs = new List<CloseReturnItemInput>
        {
            new("MAT-EY-007", OverConsumptionReason: "试模额外消耗，车间已说明"),
            new("MAT-EY-008", RemnantQty: 2m, RemnantSpec: "吸塑裁切余料"),
            new("MAT-EY-006"),
        };
        var (closed, err, warnings) = await Returns(db).CloseAsync(ret.ReturnId, inputs, Cm);
        err.Should().BeNull();
        closed!.Status.Should().Be("closed");
        // 超耗原因已记录。
        db.MaterialReturnItems.First(x => x.ReturnId == ret.ReturnId && x.MaterialCode == "MAT-EY-007")
            .OverConsumptionReason.Should().NotBeNullOrEmpty();
        // 余料赋码（MAT-EY-008 其中 2）。
        var item008 = db.MaterialReturnItems.First(x => x.ReturnId == ret.ReturnId && x.MaterialCode == "MAT-EY-008");
        item008.RemnantCode.Should().NotBeNullOrEmpty();
        db.Remnants.Should().Contain(x => x.RemnantCode == item008.RemnantCode && x.Quantity == 2m);
        // 合格退料入 return 态 + 生成上架任务。
        db.BondedLedgers.Should().Contain(x => x.RefType == "MAT_RETURN" && x.RefNo == ret.ReturnNo);
        db.PutawayTasks.Should().Contain(x => x.SourceRefNo == ret.ReturnNo && x.SourceType == "return");
    }

    // ── 环节⑤：循环盘点（差异原因门禁 / 调整单过账 / 连续差异预警）──

    [Fact]
    public async Task CycleCount_ConfirmDiffWithoutReason_IsBlocked()
    {
        using var conn = NewSeededDb(out var db);
        var count = db.CycleCounts.First(x => x.CountNo == "CC-CM-001");
        var (_, _, err) = await Counts(db).ConfirmDiffAsync(count.CountId, [], Cm);
        err.Should().Contain("必须选择有效原因");
    }

    [Fact]
    public async Task CycleCount_ConfirmDiffAndApply_ClosesCount_AndLedgers()
    {
        using var conn = NewSeededDb(out var db);
        var mainWh = WhId(db, "WH-003");
        var count = db.CycleCounts.Include(x => x.Items).First(x => x.CountNo == "CC-CM-001");
        var diffItem = count.Items.First(x => x.DiffQty != 0);
        var bookBefore = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == diffItem.ProductCode
            && x.StockStatus == "available").Sum(x => x.Quantity);

        var inputs = new List<DiffReasonInput> { new(diffItem.ItemId, "missed_outbound", "OUT-LS-001") };
        var (c, adjust, err) = await Counts(db).ConfirmDiffAsync(count.CountId, inputs, Cm);
        err.Should().BeNull();
        adjust!.Status.Should().Be("pending");
        var (applied, applyErr) = await Counts(db).ApplyAdjustAsync(adjust.AdjustId, Cm);
        applyErr.Should().BeNull();
        applied!.Status.Should().Be("applied");
        db.CycleCounts.First(x => x.CountId == count.CountId).Status.Should().Be("closed");
        // 盘亏 -2 过账，主库可用减少 2。
        var bookAfter = db.Inventories.Where(x => x.WarehouseId == mainWh && x.ProductCode == diffItem.ProductCode
            && x.StockStatus == "available").Sum(x => x.Quantity);
        bookAfter.Should().Be(bookBefore + diffItem.DiffQty);
        db.BondedLedgers.Should().Contain(x => x.RefType == "STOCK_ADJUST" && x.RefNo == adjust.AdjustNo);
    }

    [Fact]
    public async Task CycleCount_RepeatDiffAlert_FlagsMat004()
    {
        using var conn = NewSeededDb(out var db);
        var result = await Counts(db).RepeatDiffAlertsAsync(null);
        var rows = (System.Collections.IEnumerable)result.GetType().GetProperty("rows")!.GetValue(result)!;
        var codes = rows.Cast<object>().Select(x => (string)x.GetType().GetProperty("productCode")!.GetValue(x)!).ToList();
        codes.Should().Contain("MAT-EY-004", "昨日与今日盘点均出现差异");
    }

    // ── 看板聚合 ─────────────────────────────────────────────

    [Fact]
    public async Task Board_AggregatesFiveSteps_AndExceptions()
    {
        using var conn = NewSeededDb(out var db);
        var board = new ProductionBoardService(db, Picking(db), LineSide(db), Counts(db));
        var data = await board.GetBoardAsync(null);
        var steps = (System.Collections.ICollection)data.GetType().GetProperty("steps")!.GetValue(data)!;
        steps.Count.Should().Be(5);
        var exceptions = (System.Collections.IEnumerable)data.GetType().GetProperty("exceptions")!.GetValue(data)!;
        var types = exceptions.Cast<object>().Select(x => (string)x.GetType().GetProperty("type")!.GetValue(x)!).ToList();
        types.Should().Contain("over_consumption");
        types.Should().Contain("line_side_below_min");
        types.Should().Contain("count_diff_pending");
        types.Should().Contain("repeat_diff");
    }
}
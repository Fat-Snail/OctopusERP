using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using OctopusCommon.Seeding;
using D = OctopusCommon.Seeding.DemoCompanyProfile.FinanceDocs;

namespace OctopusFIN.Api.Persistence;

public static class FinDbSeeder
{
    public static void Seed(FinDbContext db)
    {
        // 存量库自愈：EnsureCreated 仅在库不存在时建表，旧 octopus_fin.db 不会增量加表/加列。
        EnsureTablesExist(db);
        EnsureCompatibleSchema(db);

        SeedBaseIfEmpty(db);
        EnsureFixedAssetAccounts(db);
        SeedSimulatedBusiness(db); // 幂等：已有 SIM- 凭证则跳过
        SeedLinkedScenarioVouchers(db); // E2E-DEMO：按业务键与 OMS/WMS 串联的跨境凭证
        SeedLiSiFinance(db); // 易潮玩李四销售应收 + 5 张采购应付（幂等）
        BackfillReceiptPaymentTypes(db); // 存量库收款类型自愈：郭志业定金标 deposit，其余默认 full（幂等）
        SeedChiChaoWanCost(db); // 产品标准成本卷积（幂等）
        SeedFinUserRoles(db); // FIN 角色镜像（幂等）
        SeedDimensionBackfill(db); // 存量易潮玩凭证补业务维度（幂等）
        db.SaveChanges();
    }

    /// <summary>
    /// 易潮玩演示记账：把李四两笔成交业务（CRM 合同）与 5 张采购单（MES）落到 FIN。
    /// 幂等键：期间=PeriodCode；应收/应付发票=InvoiceNo；收付款=BankReference；凭证=SourceRef。
    /// 凭证口径与 ArService/ApService 一致（AR 借应收贷收入、收款借银行贷应收、AP 借库存贷应付）；
    /// 付款服务本身不生成凭证，这里补记借应付贷银行以保证复式记账完整。
    /// </summary>
    public static void SeedLiSiFinance(FinDbContext db)
    {
        if (!db.Accounts.Any()) return;

        var accounts = db.Accounts.ToDictionary(a => a.AccountCode);
        FinAccount A(string code) => accounts[code];
        var now = DateTime.UtcNow;

        // ---- 补会计期间（按 PeriodCode 幂等；open 允许记账）----
        foreach (var (code, year, month) in DemoCompanyProfile.FinancePeriods)
        {
            if (db.Periods.Any(p => p.PeriodCode == code)) continue;
            db.Periods.Add(new FinPeriod { PeriodCode = code, Year = year, Month = month, Status = "open" });
        }
        db.SaveChanges();
        FinPeriod P(int year, int month) =>
            db.Periods.First(p => p.Year == year && p.Month == month);

        var hq = db.Organizations.First(o => o.OrgCode == "HQ").OrganizationId;
        var pcSales = db.ProfitCenters.First(p => p.CenterCode == "PC-SALES").ProfitCenterId;
        var pcProd = db.ProfitCenters.First(p => p.CenterCode == "PC-PROD").ProfitCenterId;

        // ---- 凭证 helper：按 SourceRef 幂等，借贷分录一次落库 ----
        long AddVoucher(string sourceRef, string source, int year, int month, DateTime date,
            string summary, long orgId, params (string code, decimal debit, decimal credit, long? pc)[] lines)
        {
            var existing = db.Vouchers.FirstOrDefault(v => v.SourceRef == sourceRef);
            if (existing != null) return existing.VoucherId;

            var period = P(year, month);
            var v = new FinVoucher
            {
                VoucherNo = sourceRef,
                PeriodId = period.PeriodId,
                VoucherDate = date,
                VoucherType = "normal",
                Summary = summary,
                TotalDebit = lines.Sum(l => l.debit),
                TotalCredit = lines.Sum(l => l.credit),
                Status = "posted",
                Source = source,
                SourceRef = sourceRef,
                OrganizationId = orgId,
                CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId,
                CreatedAt = now,
                PostedAt = now,
            };
            db.Vouchers.Add(v);
            db.SaveChanges();
            var lineNo = 0;
            foreach (var l in lines)
            {
                var acct = A(l.code);
                db.VoucherEntries.Add(new FinVoucherEntry
                {
                    VoucherId = v.VoucherId, LineOrder = ++lineNo,
                    AccountId = acct.AccountId, AccountCode = acct.AccountCode, AccountName = acct.AccountName,
                    Summary = summary, DebitAmount = l.debit, CreditAmount = l.credit,
                    Currency = "CNY", ProfitCenterId = l.pc,
                });
            }
            db.SaveChanges();
            return v.VoucherId;
        }

        DateTime ParseDate(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);

        // ================= 销售应收（李四两笔成交业务）=================
        // ① 郭志业定制单：合同 34,000（500×68）；2026-12-16 收定金 3 万；2027-01-21 出库确认收入
        var guoAmt = DemoCompanyProfile.LiSiAmount(DemoCompanyProfile.GuoOrderNo);
        var guoDeposit = new DemoCompanyProfile.CustomOrderSpec().DepositAmount;
        var guoContractDate = ParseDate("2026-12-16");
        var guoShipDate = ParseDate(DemoCompanyProfile.LiSiOutboundPlanDate);
        if (!db.ArInvoices.Any(i => i.InvoiceNo == D.GuoArInvoice))
        {
            var revVoucherId = AddVoucher(D.GuoArInvoice, D.SourceAr, 2027, 1, guoShipDate,
                $"销售确认收入：郭志业 - 合同 {DemoCompanyProfile.BizDocs.CustomContractCode}", hq,
                ("1122", guoAmt, 0m, pcSales), ("6001", 0m, guoAmt, pcSales));
            var ar = new FinArInvoice
            {
                InvoiceNo = D.GuoArInvoice,
                CrmContractId = DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.CustomContractCode),
                CustomerName = "淘乐乐淘宝店铺 / 郭志业", Amount = guoAmt, ReceivedAmount = guoDeposit,
                Currency = "CNY", InvoiceDate = guoContractDate, DueDate = guoShipDate.AddDays(30),
                Status = "partial", VoucherId = revVoucherId, CreatedAt = now,
            };
            db.ArInvoices.Add(ar);
            db.SaveChanges();
            if (!db.ArReceipts.Any(r => r.BankReference == D.GuoDepositReceipt))
            {
                var depVoucherId = AddVoucher(D.GuoDepositReceipt, D.SourceReceipt, 2026, 12, guoContractDate,
                    $"收定制定金：郭志业 - {DemoCompanyProfile.BizDocs.DepositCode}", hq,
                    ("1002", guoDeposit, 0m, pcSales), ("1122", 0m, guoDeposit, pcSales));
                db.ArReceipts.Add(new FinArReceipt
                {
                    ReceiptNo = D.GuoDepositReceipt, InvoiceId = ar.InvoiceId, Amount = guoDeposit,
                    ReceiptDate = guoContractDate, PaymentMethod = "bank", BankReference = D.GuoDepositReceipt,
                    PaymentType = DemoCompanyProfile.PaymentTypes.Deposit,
                    VoucherId = depVoucherId, CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId, CreatedAt = now,
                });
            }
        }

        // ② 李百诚月度订购：两款 SKU 共 9,700（4,500+5,200）；OMS 订单 paid，2026-12-01 确认收入并全额收款
        var liAmt = DemoCompanyProfile.LiSiAmount(DemoCompanyProfile.LiQcOrderNo)
                  + DemoCompanyProfile.LiSiAmount(DemoCompanyProfile.LiWoOrderNo);
        var liDate = ParseDate("2026-12-01");
        if (!db.ArInvoices.Any(i => i.InvoiceNo == D.LiArInvoice))
        {
            var revVoucherId = AddVoucher(D.LiArInvoice, D.SourceAr, 2026, 12, liDate,
                $"销售确认收入：李百诚 - 合同 {DemoCompanyProfile.BizDocs.SubscriptionContractCode}", hq,
                ("1122", liAmt, 0m, pcSales), ("6001", 0m, liAmt, pcSales));
            var ar = new FinArInvoice
            {
                InvoiceNo = D.LiArInvoice,
                CrmContractId = DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.SubscriptionContractCode),
                CustomerName = "福州天成超市 / 李百诚", Amount = liAmt, ReceivedAmount = liAmt,
                Currency = "CNY", InvoiceDate = liDate, DueDate = liDate.AddDays(30),
                Status = "closed", VoucherId = revVoucherId, CreatedAt = now,
            };
            db.ArInvoices.Add(ar);
            db.SaveChanges();
            if (!db.ArReceipts.Any(r => r.BankReference == D.LiReceipt))
            {
                var rcptVoucherId = AddVoucher(D.LiReceipt, D.SourceReceipt, 2026, 12, liDate,
                    $"收回应收账款：李百诚 - 发票 {D.LiArInvoice}", hq,
                    ("1002", liAmt, 0m, pcSales), ("1122", 0m, liAmt, pcSales));
                db.ArReceipts.Add(new FinArReceipt
                {
                    ReceiptNo = D.LiReceipt, InvoiceId = ar.InvoiceId, Amount = liAmt,
                    ReceiptDate = liDate, PaymentMethod = "bank", BankReference = D.LiReceipt,
                    PaymentType = DemoCompanyProfile.PaymentTypes.Full,
                    VoucherId = rcptVoucherId, CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId, CreatedAt = now,
                });
            }
        }

        // ================= 采购应付（5 张 PO，回链 MES 采购单）=================
        foreach (var po in DemoCompanyProfile.Purchases)
        {
            var apNo = DemoCompanyProfile.ApInvoiceNoFor(po.Code);
            var apAmt = DemoCompanyProfile.PurchaseAmount(po);
            var supplierName = Array.Find(DemoCompanyProfile.Suppliers, s => s.Code == po.SupplierCode).Name;
            var poDate = ParseDate(po.ExpectedDelivery);
            if (db.ApInvoices.Any(i => i.InvoiceNo == apNo)) continue;

            var apVoucherId = AddVoucher(apNo, D.SourceAp, 2026, 12, poDate,
                $"采购入库：{supplierName} - 采购单 {po.Code}", hq,
                ("1405", apAmt, 0m, pcProd), ("2202", 0m, apAmt, pcProd));
            var ap = new FinApInvoice
            {
                InvoiceNo = apNo,
                MesPurchaseOrderId = DemoCompanyProfile.PurchaseIdFor(po.Code),
                SupplierName = supplierName, Amount = apAmt, PaidAmount = 0m,
                Currency = "CNY", InvoiceDate = poDate, DueDate = poDate.AddDays(30),
                Status = "open", VoucherId = apVoucherId, CreatedAt = now,
            };
            db.ApInvoices.Add(ap);
            db.SaveChanges();

            // 合理 Mock：3 张全额付款 + 2 张部分付款，演示 closed / partial 两种状态。
            // 付款服务不生成凭证，这里补记 借应付 / 贷银行，保证复式记账平衡。
            var payAmt = po.Code switch
            {
                "PO-EY-003" => Math.Round(apAmt * 0.5m, 2),
                "PO-EY-005" => Math.Round(apAmt * 0.5m, 2),
                _ => apAmt,
            };
            var payRef = $"PAY-{apNo}";
            var payDate = poDate.AddDays(3);
            var payVoucherId = AddVoucher(payRef, D.SourceApPayment, 2026, 12, payDate,
                $"支付应付账款：{supplierName} - 采购单 {po.Code}", hq,
                ("2202", payAmt, 0m, pcProd), ("1002", 0m, payAmt, pcProd));
            db.ApPayments.Add(new FinApPayment
            {
                PaymentNo = payRef, InvoiceId = ap.InvoiceId, Amount = payAmt,
                PaymentDate = payDate, PaymentMethod = "bank", BankReference = payRef,
                VoucherId = payVoucherId, CreatedBy = DemoCompanyProfile.SalesRepLiSiUserId, CreatedAt = now,
            });
            ap.PaidAmount = payAmt;
            ap.Status = payAmt >= apAmt ? "closed" : "partial";
        }
        db.SaveChanges();
        Console.WriteLine($"[FinDbSeeder] 易潮玩财务种子完成：应收 2 + 应付 {DemoCompanyProfile.Purchases.Length}（幂等）");
    }

    /// <summary>
    /// 收款类型自愈（YE-31）：旧库存量收款默认 full，郭志业定金（RCP-LS-001）回填 deposit；
    /// 其余空值归 full。幂等，可重复执行，不覆盖用户后续手工改过的非空类型。
    /// </summary>
    public static void BackfillReceiptPaymentTypes(FinDbContext db)
    {
        var changed = false;
        foreach (var r in db.ArReceipts.ToList())
        {
            var current = r.PaymentType;
            string target;
            if (r.BankReference == D.GuoDepositReceipt)
                target = DemoCompanyProfile.PaymentTypes.Deposit; // 定金收款：即使旧列默认 full 也纠正
            else
                target = string.IsNullOrWhiteSpace(current)
                    ? DemoCompanyProfile.PaymentTypes.Full
                    : DemoCompanyProfile.PaymentTypes.Normalize(current);
            if (string.Equals(current, target, StringComparison.Ordinal)) continue;
            r.PaymentType = target;
            changed = true;
        }
        if (changed) db.SaveChanges();
    }

    /// <summary>
    /// E2E-DEMO：为端到端链路生成财务凭证，按 Source + SourceRef 幂等。
    /// - 链路 A（妥投完结）：来源 oms-order，SourceRef=平台订单号，确认收入并计提关税；
    /// - 链路 B（扣关退款）：来源 oms-aftersale，SourceRef=售后单号，红冲收入并退回关税计提；
    /// - 链路 C（在途）：无已过账凭证，只在 WMS 双金额台账保留 draft，体现"未过账"状态。
    /// 凭证号使用 CBV- 前缀，避开 FinDbSeeder 的 SIM- 跳过 marker。
    /// </summary>
    private static void SeedLinkedScenarioVouchers(FinDbContext db)
    {
        if (!db.Accounts.Any()) return;
        var period = db.Periods.FirstOrDefault(p => p.Status == "open") ?? db.Periods.OrderByDescending(p => p.PeriodId).FirstOrDefault();
        if (period == null) return;
        var accounts = db.Accounts.ToDictionary(a => a.AccountCode);
        var now = DateTime.UtcNow;

        void AddVoucher(string voucherNo, DemoScenarioCatalog.ScenarioChain chain, string sourceRef, string summary,
            params (string code, decimal debit, decimal credit)[] lines)
        {
            if (db.Vouchers.Any(v => v.SourceRef == sourceRef)) return;
            var voucher = new FinVoucher
            {
                VoucherNo = voucherNo, PeriodId = period.PeriodId,
                VoucherDate = new DateTime(period.Year, period.Month, 18, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "normal", Summary = summary,
                TotalDebit = lines.Sum(l => l.debit), TotalCredit = lines.Sum(l => l.credit),
                Status = "posted", Source = chain.FinSource, SourceRef = sourceRef,
                CreatedBy = 1, CreatedAt = now, PostedAt = now,
            };
            db.Vouchers.Add(voucher);
            db.SaveChanges(); // 先落库拿 VoucherId
            var lineNo = 0;
            foreach (var l in lines)
            {
                var acct = accounts[l.code];
                db.VoucherEntries.Add(new FinVoucherEntry
                {
                    VoucherId = voucher.VoucherId, LineOrder = ++lineNo,
                    AccountId = acct.AccountId, AccountCode = acct.AccountCode, AccountName = acct.AccountName,
                    Summary = summary, DebitAmount = l.debit, CreditAmount = l.credit,
                    Currency = "CNY",
                });
            }
            db.SaveChanges();
        }

        // 链路 A：收入确认（应收 1122 / 收入 6001）+ 关税计提费用（销售费用 6601 / 应交税费 2221）
        var completed = DemoScenarioCatalog.Completed;
        AddVoucher(completed.FinVoucherNo!, completed, completed.ChainKey, $"跨境收入确认 {completed.ChainKey}（已妥投）",
            ("1122", completed.AmountCny, 0m), ("6001", 0m, completed.AmountCny));
        AddVoucher($"{completed.FinVoucherNo!}-TAX", completed, $"{completed.ChainKey}-TAX", $"跨境关税计提 {completed.ChainKey}",
            ("6601", completed.AmountCny * 0.19m, 0m), ("2221", 0m, completed.AmountCny * 0.19m));

        // 链路 B：退款红冲（收入 6001 借记红冲 / 应收 1122 贷记红冲）
        var detained = DemoScenarioCatalog.Detained;
        AddVoucher(detained.FinVoucherNo!, detained, DemoScenarioCatalog.AfterSaleNo(detained), $"跨境退款红冲 {detained.ChainKey}（扣关退款）",
            ("6001", detained.AmountCny, 0m), ("1122", 0m, detained.AmountCny));
    }

    // ============ 基础数据（仅首次建库）============
    private static void SeedBaseIfEmpty(FinDbContext db)
    {
        if (db.Accounts.Any()) return;

        var now = DateTime.UtcNow;

        // 标准 COA 科目表（精简版 — 一级 5 类 + 二级常用科目）
        db.Accounts.AddRange(
            new FinAccount { AccountId = 1, AccountCode = "1001", AccountName = "库存现金",     AccountType = "asset",     Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 2, AccountCode = "1002", AccountName = "银行存款",     AccountType = "asset",     Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 3, AccountCode = "1122", AccountName = "应收账款",     AccountType = "asset",     Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 4, AccountCode = "1405", AccountName = "库存商品",     AccountType = "asset",     Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 5, AccountCode = "1601", AccountName = "固定资产",     AccountType = "asset",     Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 6, AccountCode = "2202", AccountName = "应付账款",     AccountType = "liability", Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 7, AccountCode = "2211", AccountName = "应付职工薪酬", AccountType = "liability", Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 8, AccountCode = "2221", AccountName = "应交税费",     AccountType = "liability", Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 9, AccountCode = "4001", AccountName = "实收资本",     AccountType = "equity",    Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 10, AccountCode = "4103", AccountName = "本年利润",    AccountType = "equity",    Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 11, AccountCode = "6001", AccountName = "主营业务收入", AccountType = "revenue",   Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 12, AccountCode = "6051", AccountName = "其他业务收入", AccountType = "revenue",   Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 13, AccountCode = "6401", AccountName = "主营业务成本", AccountType = "expense",   Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 14, AccountCode = "6601", AccountName = "销售费用",     AccountType = "expense",   Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 15, AccountCode = "6602", AccountName = "管理费用",     AccountType = "expense",   Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now },
            new FinAccount { AccountId = 16, AccountCode = "6603", AccountName = "财务费用",     AccountType = "expense",   Direction = "debit",  Level = 1, IsLeaf = true, Status = "active", CreatedAt = now }
        );

        var thisYear = now.Year;
        var thisMonth = now.Month;
        var prevDate = now.AddMonths(-1);
        // 固定演示期间（2026-12 / 2027-01）由 SeedLiSiFinance 以 open 状态补建，
        // 基础种子不能把其中一个抢建为 closed：否则跨年后新库会与李四演示凭证冲突。
        while (DemoCompanyProfile.FinancePeriods.Any(p => p.Year == prevDate.Year && p.Month == prevDate.Month))
            prevDate = prevDate.AddMonths(-1);
        db.Periods.AddRange(
            new FinPeriod { PeriodId = 1, PeriodCode = $"{prevDate.Year}-{prevDate.Month:D2}", Year = prevDate.Year, Month = prevDate.Month, Status = "closed", ClosedAt = now.AddDays(-3), ClosedBy = 1 },
            new FinPeriod { PeriodId = 2, PeriodCode = $"{thisYear}-{thisMonth:D2}", Year = thisYear, Month = thisMonth, Status = "open" }
        );

        db.SyncUsers.AddRange(
            new FinSyncUser { Id = 1, UmcUserId = 1, UserName = "admin", NickName = "超级管理员", Email = "admin@octopus.com", LastSyncAt = now },
            new FinSyncUser { Id = 2, UmcUserId = 2, UserName = "zhangsan", NickName = "张三", Email = "zhangsan@octopus.com", LastSyncAt = now },
            new FinSyncUser { Id = 3, UmcUserId = 3, UserName = "lisi", NickName = "李四", Email = "lisi@octopus.com", LastSyncAt = now }
        );

        db.Organizations.AddRange(
            new FinOrganization { OrganizationId = 1, OrgCode = "HQ", OrgName = "总部", UmcDeptId = 1, Status = "active", IsPrimary = true, CreatedAt = now },
            new FinOrganization { OrganizationId = 2, OrgCode = "SOUTH", OrgName = "华南分公司", UmcDeptId = 10, Status = "active", IsPrimary = false, CreatedAt = now }
        );

        db.ProfitCenters.AddRange(
            new FinProfitCenter { ProfitCenterId = 1, CenterCode = "PC-SALES", CenterName = "销售部", OrganizationId = 1, Status = "active", CreatedAt = now },
            new FinProfitCenter { ProfitCenterId = 2, CenterCode = "PC-PROD", CenterName = "生产部", OrganizationId = 1, Status = "active", CreatedAt = now },
            new FinProfitCenter { ProfitCenterId = 3, CenterCode = "PC-RND", CenterName = "研发部", OrganizationId = 1, Status = "active", CreatedAt = now }
        );

        // 期初凭证：实收资本 100 万
        var openingVoucher = new FinVoucher
        {
            VoucherId = 1,
            VoucherNo = $"V-{prevDate:yyyyMM}-0001",
            PeriodId = 1,
            VoucherDate = new DateTime(prevDate.Year, prevDate.Month, 1, 0, 0, 0, DateTimeKind.Utc),
            VoucherType = "opening",
            Summary = "实收资本（开账）",
            TotalDebit = 1000000m,
            TotalCredit = 1000000m,
            Status = "posted",
            Source = "manual",
            CreatedBy = 1,
            CreatedAt = now.AddDays(-30),
            PostedAt = now.AddDays(-30),
        };
        db.Vouchers.Add(openingVoucher);
        db.SaveChanges();

        db.VoucherEntries.AddRange(
            new FinVoucherEntry { VoucherId = openingVoucher.VoucherId, LineOrder = 1, AccountId = 2, AccountCode = "1002", AccountName = "银行存款", Summary = "开账", DebitAmount = 1000000m, CreditAmount = 0m },
            new FinVoucherEntry { VoucherId = openingVoucher.VoucherId, LineOrder = 2, AccountId = 9, AccountCode = "4001", AccountName = "实收资本", Summary = "开账", DebitAmount = 0m, CreditAmount = 1000000m }
        );

        db.SaveChanges();
    }

    /// <summary>固定资产累计折旧和处置损益科目；旧库启动时幂等补齐。</summary>
    public static void EnsureFixedAssetAccounts(FinDbContext db)
    {
        if (!db.Accounts.Any()) return;
        var changed = false;
        if (!db.Accounts.Any(a => a.AccountCode == "1602"))
        {
            db.Accounts.Add(new FinAccount
            {
                AccountCode = "1602", AccountName = "累计折旧", AccountType = "asset",
                Direction = "credit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = DateTime.UtcNow,
            });
            changed = true;
        }
        if (!db.Accounts.Any(a => a.AccountCode == "6115"))
        {
            db.Accounts.Add(new FinAccount
            {
                AccountCode = "6115", AccountName = "资产处置损益", AccountType = "expense",
                Direction = "debit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = DateTime.UtcNow,
            });
            changed = true;
        }
        if (changed) db.SaveChanges();
    }

    // ============ 模拟业务数据（幂等，供财务报表演示）============
    public static void SeedSimulatedBusiness(FinDbContext db)
    {
        if (db.Vouchers.Any(v => v.VoucherNo.StartsWith("SIM-"))) return;
        if (!db.Accounts.Any()) return;

        // 确保组织/利润中心存在（兼容旧库）
        if (!db.Organizations.Any())
        {
            db.Organizations.AddRange(
                new FinOrganization { OrgCode = "HQ", OrgName = "总部", Status = "active", IsPrimary = true, CreatedAt = DateTime.UtcNow },
                new FinOrganization { OrgCode = "SOUTH", OrgName = "华南分公司", Status = "active", IsPrimary = false, CreatedAt = DateTime.UtcNow });
            db.SaveChanges();
        }
        if (!db.ProfitCenters.Any())
        {
            var hqId = db.Organizations.First(o => o.OrgCode == "HQ").OrganizationId;
            db.ProfitCenters.AddRange(
                new FinProfitCenter { CenterCode = "PC-SALES", CenterName = "销售部", OrganizationId = hqId, Status = "active", CreatedAt = DateTime.UtcNow },
                new FinProfitCenter { CenterCode = "PC-PROD", CenterName = "生产部", OrganizationId = hqId, Status = "active", CreatedAt = DateTime.UtcNow },
                new FinProfitCenter { CenterCode = "PC-RND", CenterName = "研发部", OrganizationId = hqId, Status = "active", CreatedAt = DateTime.UtcNow });
            db.SaveChanges();
        }

        var periods = db.Periods.OrderBy(p => p.PeriodId).ToList();
        if (periods.Count == 0) return;
        var pPrev = periods[0];
        var pCur = periods.FirstOrDefault(p => p.Status == "open") ?? periods[^1];

        var accounts = db.Accounts.ToDictionary(a => a.AccountCode);
        FinAccount A(string code) => accounts[code];

        long hq = db.Organizations.First(o => o.OrgCode == "HQ").OrganizationId;
        long south = db.Organizations.First(o => o.OrgCode == "SOUTH").OrganizationId;
        long pcSales = db.ProfitCenters.First(p => p.CenterCode == "PC-SALES").ProfitCenterId;
        long pcProd = db.ProfitCenters.First(p => p.CenterCode == "PC-PROD").ProfitCenterId;
        long pcRnd = db.ProfitCenters.First(p => p.CenterCode == "PC-RND").ProfitCenterId;

        var now = DateTime.UtcNow;
        int seq = 0;

        void AddVoucher(long periodId, DateTime date, long orgId, string summary,
            params (string code, decimal debit, decimal credit, long? pc)[] lines)
        {
            seq++;
            var v = new FinVoucher
            {
                VoucherNo = $"SIM-{seq:D4}",
                PeriodId = periodId,
                VoucherDate = date,
                VoucherType = "normal",
                Summary = summary,
                TotalDebit = lines.Sum(l => l.debit),
                TotalCredit = lines.Sum(l => l.credit),
                Status = "posted",
                Source = "manual",
                OrganizationId = orgId,
                CreatedBy = 1,
                CreatedAt = now,
                PostedAt = now,
            };
            db.Vouchers.Add(v);
            db.SaveChanges();

            int line = 0;
            foreach (var l in lines)
            {
                var acct = A(l.code);
                db.VoucherEntries.Add(new FinVoucherEntry
                {
                    VoucherId = v.VoucherId,
                    LineOrder = ++line,
                    AccountId = acct.AccountId,
                    AccountCode = acct.AccountCode,
                    AccountName = acct.AccountName,
                    Summary = summary,
                    DebitAmount = l.debit,
                    CreditAmount = l.credit,
                    Currency = "CNY",
                    ProfitCenterId = l.pc,
                });
            }
            db.SaveChanges();
        }

        // ===== 上月业务（已关账期）=====
        var prevDate = new DateTime(pPrev.Year, pPrev.Month, 15, 0, 0, 0, DateTimeKind.Utc);
        AddVoucher(pPrev.PeriodId, prevDate, hq, "赊购原材料入库",
            ("1405", 300000m, 0m, pcProd), ("2202", 0m, 300000m, pcProd));
        AddVoucher(pPrev.PeriodId, prevDate, hq, "确认销售收入",
            ("1122", 500000m, 0m, pcSales), ("6001", 0m, 500000m, pcSales));
        AddVoucher(pPrev.PeriodId, prevDate, hq, "结转销售成本",
            ("6401", 300000m, 0m, pcProd), ("1405", 0m, 300000m, pcProd));
        AddVoucher(pPrev.PeriodId, prevDate, hq, "支付管理费用",
            ("6602", 50000m, 0m, pcRnd), ("1002", 0m, 50000m, pcRnd));
        AddVoucher(pPrev.PeriodId, prevDate, hq, "计提职工薪酬",
            ("6602", 80000m, 0m, pcProd), ("2211", 0m, 80000m, pcProd));
        AddVoucher(pPrev.PeriodId, prevDate, hq, "提取备用金",
            ("1001", 20000m, 0m, (long?)null), ("1002", 0m, 20000m, null));

        // ===== 本月业务（开放期）=====
        var curDate = new DateTime(pCur.Year, pCur.Month, 10, 0, 0, 0, DateTimeKind.Utc);
        AddVoucher(pCur.PeriodId, curDate, hq, "赊购商品入库",
            ("1405", 400000m, 0m, pcProd), ("2202", 0m, 400000m, pcProd));
        AddVoucher(pCur.PeriodId, curDate, hq, "确认销售收入",
            ("1122", 600000m, 0m, pcSales), ("6001", 0m, 600000m, pcSales));
        AddVoucher(pCur.PeriodId, curDate, south, "其他业务收入（分公司）",
            ("1122", 100000m, 0m, pcSales), ("6051", 0m, 100000m, pcSales));
        AddVoucher(pCur.PeriodId, curDate, hq, "结转销售成本",
            ("6401", 350000m, 0m, pcProd), ("1405", 0m, 350000m, pcProd));
        AddVoucher(pCur.PeriodId, curDate, hq, "支付销售费用",
            ("6601", 60000m, 0m, pcSales), ("1002", 0m, 60000m, pcSales));
        AddVoucher(pCur.PeriodId, curDate, hq, "支付管理费用",
            ("6602", 90000m, 0m, pcRnd), ("1002", 0m, 90000m, pcRnd));
        AddVoucher(pCur.PeriodId, curDate, hq, "支付财务费用",
            ("6603", 10000m, 0m, pcProd), ("1002", 0m, 10000m, pcProd));
        AddVoucher(pCur.PeriodId, curDate, hq, "收回应收账款",
            ("1002", 400000m, 0m, pcSales), ("1122", 0m, 400000m, pcSales));
        AddVoucher(pCur.PeriodId, curDate, hq, "支付应付账款",
            ("2202", 250000m, 0m, pcProd), ("1002", 0m, 250000m, pcProd));

        db.SaveChanges();
    }

    // ================================================================
    // 存量库自愈（FIN 用 EnsureCreated，仅在库不存在时建表；旧库不会增量加表/加列）
    // ================================================================

    /// <summary>补建 EF 模型中新增但旧库缺失的表与索引（幂等，可重复执行）。</summary>
    public static void EnsureTablesExist(FinDbContext db)
    {
        if (!db.Database.IsRelational()) return;

        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            var required = new[]
            {
                "fin_cost_object", "fin_product_cost", "fin_cost_component", "fin_user_role",
                "fin_goods_receipt", "fin_goods_receipt_item", "fin_supplier_invoice", "fin_supplier_invoice_item",
                "fin_sales_refund", "fin_fixed_asset", "fin_fixed_asset_depreciation", "fin_budget_item",
                "fin_consolidation_elimination", "fin_ar_credit_note",
            };
            if (!required.Any(t => !TableExists(conn, t))) return;

            var creator = (IRelationalDatabaseCreator)db.GetService<IDatabaseCreator>();
            foreach (var raw in creator.GenerateCreateScript().Split(';'))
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
                catch (Exception ex) { Console.WriteLine($"[FinDbSeeder] 自愈建表跳过：{ex.Message}"); }
            }
            Console.WriteLine("[FinDbSeeder] Schema 自愈完成（已补齐缺失的表/索引）");
        }
        finally { if (!wasOpen) conn.Close(); }
    }

    /// <summary>列级自愈：旧库缺少业务维度列时 ALTER TABLE 补齐（幂等）。</summary>
    public static void EnsureCompatibleSchema(FinDbContext db)
    {
        if (!db.Database.IsRelational()) return;

        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            var expected = new (string Table, string Col, string Def)[]
            {
                ("fin_voucher_entry", "CustomerId", "INTEGER NULL"),
                ("fin_voucher_entry", "SalesRepId", "INTEGER NULL"),
                ("fin_voucher_entry", "ProductId",  "INTEGER NULL"),
                ("fin_voucher_entry", "ChannelId",  "INTEGER NULL"),
                ("fin_voucher_entry", "ContractId", "INTEGER NULL"),
                ("fin_ar_receipt", "PaymentType", "TEXT NOT NULL DEFAULT 'full'"),
                ("fin_supplier_invoice", "ExceptionReason", "TEXT NULL"),
                ("fin_supplier_invoice", "ExceptionApprovedBy", "INTEGER NULL"),
                ("fin_supplier_invoice", "ExceptionApprovedAt", "TEXT NULL"),
                ("fin_ar_invoice", "CreditedAmount", "TEXT NOT NULL DEFAULT 0"),
                ("fin_ar_credit_note", "AfterSaleNo", "TEXT NULL"),
                ("fin_fixed_asset", "DisposedAt", "TEXT NULL"),
                ("fin_fixed_asset", "DisposalProceeds", "TEXT NOT NULL DEFAULT 0"),
                ("fin_fixed_asset", "DisposalVoucherId", "INTEGER NULL"),
            };

            foreach (var (table, col, def) in expected)
            {
                if (!TableExists(conn, table)) continue;
                if (ColumnExists(conn, table, col)) continue;
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {col} {def}";
                    cmd.ExecuteNonQuery();
                    Console.WriteLine($"[FinDbSeeder] 列级自愈：{table}.{col} 已补齐 ({def})");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[FinDbSeeder] ALTER TABLE 失败 {table}.{col}：{ex.Message}");
                }
            }
        }
        finally { if (!wasOpen) conn.Close(); }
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

    private static bool ColumnExists(System.Data.Common.DbConnection conn, string table, string col)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info('{table}')";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            if (string.Equals(reader.GetString(1), col, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ================================================================
    // 成本核算种子（产品标准成本卷积，docs/plans/FIN_SYSTEM_PLAN.md 第 5 节）
    // ================================================================

    /// <summary>
    /// 三款成品的成本对象 + 标准成本 + 成本项目明细。幂等键：成本对象=ObjectCode；
    /// 产品成本=(ObjectId, Version)；明细=(CostId, CostElement, RefCode)。
    /// 口径唯一来自契约 ProductStandardCost()，不重复实现卷积逻辑。
    /// </summary>
    public static void SeedChiChaoWanCost(FinDbContext db)
    {
        var now = DateTime.UtcNow;

        foreach (var (sku, name, _, _, _) in DemoCompanyProfile.Products)
        {
            var obj = db.CostObjects.FirstOrDefault(o => o.ObjectCode == sku);
            if (obj == null)
            {
                obj = new FinCostObject
                {
                    ObjectCode = sku, ObjectName = name, ObjectType = "product",
                    Status = "active", CreatedAt = now,
                };
                db.CostObjects.Add(obj);
                db.SaveChanges();
            }

            if (db.ProductCosts.Any(c => c.ObjectId == obj.ObjectId && c.Version == DemoCompanyProfile.CostVersion))
                continue;

            var (material, labor, overhead, total) = DemoCompanyProfile.ProductStandardCost(sku);
            var cost = new FinProductCost
            {
                ObjectId = obj.ObjectId, Version = DemoCompanyProfile.CostVersion,
                MaterialCost = material, LaborCost = labor, OverheadCost = overhead, TotalCost = total,
                EffectiveFrom = now, Status = "active", CreatedAt = now,
            };
            db.ProductCosts.Add(cost);
            db.SaveChanges();

            var mfg = Array.Find(DemoCompanyProfile.Manufacturing, m => m.SkuCode == sku);
            if (mfg == null) continue;

            // 直接材料明细：实际耗用量 = 用量 × (1 + 损耗率)
            foreach (var line in mfg.Lines)
            {
                var mat = DemoCompanyProfile.RequireMaterial(line.MaterialCode);
                var qty = Math.Round(line.Quantity * (1m + line.LossRate), 4);
                var price = DemoCompanyProfile.MaterialUnitPrice(line.MaterialCode);
                db.CostComponents.Add(new FinCostComponent
                {
                    CostId = cost.CostId, CostElement = "material",
                    RefCode = line.MaterialCode, RefName = mat.Name,
                    Quantity = qty, UnitPrice = price, Amount = Math.Round(qty * price, 4),
                });
            }

            // 直接人工明细：先乘后除，避免秒÷3600 的无限小数截断（与主表口径一致）
            foreach (var op in mfg.Operations)
            {
                var hours = Math.Round(op.CycleSec / 3600m, 4);
                db.CostComponents.Add(new FinCostComponent
                {
                    CostId = cost.CostId, CostElement = "labor",
                    RefCode = op.Code, RefName = op.Name,
                    Quantity = hours, UnitPrice = DemoCompanyProfile.LaborHourRate,
                    Amount = Math.Round(op.CycleSec * DemoCompanyProfile.LaborHourRate / 3600m, 4),
                });
            }

            // 制造费用：按直接人工总工时分摊
            var totalCycleSec = mfg.Operations.Sum(o => o.CycleSec);
            db.CostComponents.Add(new FinCostComponent
            {
                CostId = cost.CostId, CostElement = "overhead",
                RefCode = "OVERHEAD", RefName = "制造费用分摊",
                Quantity = Math.Round(totalCycleSec / 3600m, 4),
                UnitPrice = DemoCompanyProfile.OverheadRatePerHour,
                Amount = Math.Round(totalCycleSec * DemoCompanyProfile.OverheadRatePerHour / 3600m, 4),
            });

            db.SaveChanges();
        }

        Console.WriteLine("[FinDbSeeder] 易潮玩产品标准成本种子完成（幂等）");
    }

    // ================================================================
    // FIN 角色镜像种子（角色化 BI 的数据视角）
    // ================================================================

    /// <summary>UMC 用户 → FIN 角色镜像。幂等键：UmcUserId。</summary>
    public static void SeedFinUserRoles(FinDbContext db)
    {
        var now = DateTime.UtcNow;
        foreach (var (userId, userName, role) in DemoCompanyProfile.FinUserRoles)
        {
            var existing = db.UserRoles.FirstOrDefault(r => r.UmcUserId == userId);
            if (existing == null)
            {
                db.UserRoles.Add(new FinUserRole
                {
                    UmcUserId = userId, UserName = userName, FinRole = role,
                    Status = "active", CreatedAt = now,
                });
            }
            else if (existing.FinRole != role || existing.UserName != userName)
            {
                existing.FinRole = role;
                existing.UserName = userName;
            }
        }
        db.SaveChanges();
    }

    // ================================================================
    // 业务维度回填 + COGS 结转（存量凭证补维度，新出库结转成本）
    // ================================================================

    /// <summary>
    /// 给易潮玩凭证分录补业务维度，并按出库计划结转销售成本。
    /// 幂等：维度仅在为空时写入；COGS 凭证按 SourceRef 判重。
    /// 会计约束：已过账凭证不拆分分录——李百诚一张应收含两款产品，产品维度留空（BI 归为"混合订单"）。
    /// </summary>
    public static void SeedDimensionBackfill(FinDbContext db)
    {
        if (!db.Accounts.Any()) return;

        var accounts = db.Accounts.ToDictionary(a => a.AccountCode);
        var lisi = DemoCompanyProfile.SalesRepLiSiUserId;
        var guoCustomer = DemoCompanyProfile.CrmCustomerIdFor("CUS-LS-001");
        var liCustomer = DemoCompanyProfile.CrmCustomerIdFor("CUS-LS-003");
        var aliChannel = DemoCompanyProfile.OmsChannelIdFor("ALIBABA");
        var wechatChannel = DemoCompanyProfile.OmsChannelIdFor("WECHAT_PRIVATE");
        var guoContract = DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.CustomContractCode);
        var liContract = DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.SubscriptionContractCode);
        var blindBox = DemoCompanyProfile.ProductIdFor("MC-FRXX-LM-054-A");

        // SourceRef → 维度（ProductId 为 null 表示混合订单，不拆分已过账分录）
        var dimMap = new Dictionary<string, (long? CustomerId, long? SalesRepId, long? ProductId, long? ChannelId, long? ContractId)>
        {
            [D.GuoArInvoice] = (guoCustomer, lisi, blindBox, aliChannel, guoContract),
            [D.GuoDepositReceipt] = (guoCustomer, lisi, blindBox, aliChannel, guoContract),
            [D.LiArInvoice] = (liCustomer, lisi, null, wechatChannel, liContract),
            [D.LiReceipt] = (liCustomer, lisi, null, wechatChannel, liContract),
        };

        var changed = false;
        foreach (var (sourceRef, dim) in dimMap)
        {
            var voucher = db.Vouchers.FirstOrDefault(v => v.SourceRef == sourceRef);
            if (voucher == null) continue;
            foreach (var e in db.VoucherEntries.Where(x => x.VoucherId == voucher.VoucherId))
            {
                if (e.CustomerId != null || e.SalesRepId != null) continue; // 已有维度，不覆盖
                e.CustomerId = dim.CustomerId;
                e.SalesRepId = dim.SalesRepId;
                e.ProductId = dim.ProductId;
                e.ChannelId = dim.ChannelId;
                e.ContractId = dim.ContractId;
                changed = true;
            }
        }
        if (changed) db.SaveChanges();

        SeedCogsVouchers(db, accounts);
    }

    /// <summary>按出库计划结转销售成本（借 6401 / 贷 1405），分录带完整业务维度。</summary>
    private static void SeedCogsVouchers(FinDbContext db, Dictionary<string, FinAccount> accounts)
    {
        var now = DateTime.UtcNow;
        var hq = db.Organizations.FirstOrDefault(o => o.OrgCode == "HQ")?.OrganizationId;
        var pcSales = db.ProfitCenters.FirstOrDefault(p => p.CenterCode == "PC-SALES")?.ProfitCenterId;
        var lisi = DemoCompanyProfile.SalesRepLiSiUserId;

        FinPeriod? PeriodOf(int year, int month) => db.Periods.FirstOrDefault(p => p.Year == year && p.Month == month);
        var p2027 = PeriodOf(2027, 1);
        var p2026 = PeriodOf(2026, 12);
        if (p2027 == null || p2026 == null) return;
        if (!accounts.TryGetValue("6401", out var cogs) || !accounts.TryGetValue("1405", out var stock)) return;

        // (SourceRef, 期间, 日期, 摘要, 分录明细)
        var plans = new List<(string SourceRef, FinPeriod Period, DateTime Date, string Summary,
            (string SkuCode, decimal Quantity)[] Lines)>();

        // 郭志业定制单：2027-01-21 出库 500 只盲盒
        var guoOrder = Array.Find(DemoCompanyProfile.LiSiOrders, o => o.ExternalOrderNo == DemoCompanyProfile.GuoOrderNo);
        if (guoOrder != null)
        {
            plans.Add(("COGS-LS-001", p2027,
                DateTime.Parse(DemoCompanyProfile.LiSiOutboundPlanDate, CultureInfo.InvariantCulture),
                "结转销售成本：郭志业定制盲盒出库",
                [(guoOrder.SkuCode, guoOrder.Quantity)]));
        }

        // 李百诚月度订购：2026-12 两款各 100 只（按订单拆两条分录，产品维度精确）
        var liLines = DemoCompanyProfile.LiSiOrders
            .Where(o => o.ContractCode == DemoCompanyProfile.BizDocs.SubscriptionContractCode)
            .Select(o => (o.SkuCode, o.Quantity)).ToArray();
        if (liLines.Length > 0)
        {
            plans.Add(("COGS-LS-003", p2026,
                DateTime.Parse("2026-12-01", CultureInfo.InvariantCulture),
                "结转销售成本：李百诚月度订购出库", liLines));
        }

        foreach (var (sourceRef, period, date, summary, lines) in plans)
        {
            if (db.Vouchers.Any(v => v.SourceRef == sourceRef)) continue;

            var amounts = lines.Select(l => DemoCompanyProfile.CogsFor(l.SkuCode, l.Quantity)).ToArray();
            var total = amounts.Sum();

            var v = new FinVoucher
            {
                VoucherNo = sourceRef, PeriodId = period.PeriodId, VoucherDate = date,
                VoucherType = "normal", Summary = summary,
                TotalDebit = total, TotalCredit = total,
                Status = "posted", Source = "wms-cogs", SourceRef = sourceRef,
                OrganizationId = hq, CreatedBy = lisi, CreatedAt = now, PostedAt = now,
            };
            db.Vouchers.Add(v);
            db.SaveChanges();

            var order = Array.Find(DemoCompanyProfile.LiSiOrders, o =>
                lines.Any(l => l.SkuCode == o.SkuCode && l.Quantity == o.Quantity));
            var customerCode = order == null ? string.Empty : DemoCompanyProfile.CustomerCodeForOrder(order.ExternalOrderNo);
            var channelCode = order == null ? string.Empty : DemoCompanyProfile.ChannelCodeForShop(order.ShopCode);
            var contractCode = order?.ContractCode ?? string.Empty;

            var lineNo = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var sku = lines[i].SkuCode;
                var amt = amounts[i];
                var productId = DemoCompanyProfile.ProductIdFor(sku);

                // 借：主营业务成本
                db.VoucherEntries.Add(new FinVoucherEntry
                {
                    VoucherId = v.VoucherId, LineOrder = ++lineNo,
                    AccountId = cogs.AccountId, AccountCode = cogs.AccountCode, AccountName = cogs.AccountName,
                    Summary = $"{summary} - {DemoCompanyProfile.RequireProduct(sku).ProductName}",
                    DebitAmount = amt, CreditAmount = 0m, Currency = "CNY", ProfitCenterId = pcSales,
                    CustomerId = DemoCompanyProfile.CrmCustomerIdFor(customerCode),
                    SalesRepId = lisi, ProductId = productId,
                    ChannelId = DemoCompanyProfile.OmsChannelIdFor(channelCode),
                    ContractId = DemoCompanyProfile.CrmContractIdFor(contractCode),
                });
                // 贷：库存商品
                db.VoucherEntries.Add(new FinVoucherEntry
                {
                    VoucherId = v.VoucherId, LineOrder = ++lineNo,
                    AccountId = stock.AccountId, AccountCode = stock.AccountCode, AccountName = stock.AccountName,
                    Summary = $"{summary} - {DemoCompanyProfile.RequireProduct(sku).ProductName}",
                    DebitAmount = 0m, CreditAmount = amt, Currency = "CNY", ProfitCenterId = pcSales,
                    CustomerId = DemoCompanyProfile.CrmCustomerIdFor(customerCode),
                    SalesRepId = lisi, ProductId = productId,
                    ChannelId = DemoCompanyProfile.OmsChannelIdFor(channelCode),
                    ContractId = DemoCompanyProfile.CrmContractIdFor(contractCode),
                });
            }
            db.SaveChanges();
        }

        Console.WriteLine("[FinDbSeeder] 业务维度回填与 COGS 结转完成（幂等）");
    }
}
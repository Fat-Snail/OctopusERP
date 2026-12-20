using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using System.Data;

namespace OctopusCRM.Api.Persistence;

public static class CrmDbSeeder
{
    public static void Seed(CrmDbContext db)
    {
        EnsureOutboxSchema(db);
        // P16 门户身份绑定：旧库补列（ADR-007 列级自愈），必须在任何查询 UmcUserId 之前
        EnsurePortalSchema(db);

        if (!db.SyncUsers.Any())
        {
            SeedMainData(db);
        }
        // 服装客户与款号字典：幂等，每次启动都尝试补齐(以 CustomerCode "CUS-GARM-001" 为 marker)
        SeedGarmentCustomers(db);

        // P16：幂等绑定演示客户到 UMC 用户（sub 2/3），使门户"仅本人"可验证
        BindPortalCustomers(db);
        // P16：客服消息/文档演示种子（幂等）
        SeedPortalContent(db);
        // 易潮玩演示：带类型标签的下游经销体系（幂等，从共享契约取值）
        SeedCompanyProfileCustomers(db);
        // 易潮玩演示：百度/抖音加盟潜客等线索（幂等，从共享契约取值）
        SeedCompanyProfileLeads(db);
        // 李四名下三笔真实业务（幂等，从共享契约取值）：定制合同/询盘/月度订购/周期提醒
        SeedLiSiBusiness(db);
        // 回款类型自愈（YE-31）：定金标 deposit，首付/尾款标 balance，其余 default full（幂等）
        BackfillPaymentTypes(db);
        // 报价管理（P0~P3）：列级自愈 + 新表 + 存量状态迁移 + 规则种子 + 存量报价明细回填（幂等）
        EnsureQuoteSchema(db);
        SeedQuotePricingRules(db);
        EnsureQuoteDemoItems(db);
        // 客户治理回填：李四三客户专属、其余客户入公海（幂等，不覆盖用户后续调整）
        SeedCustomerGovernance(db);
        // 其他客户的周期性补货提醒（销售工作台"本月待办"演示，独立编号段 RM-EY-）
        SeedAdditionalReminders(db);
    }

    /// <summary>
    /// 其他客户的周期性补货提醒（契约 AdditionalReminders，编号段 RM-EY-）。
    /// 幂等：按 ReminderCode 判定；客户按 CustomerCode 取已播种记录（外键完整）。
    /// 负责人/创建人取契约 AssignedTo，与李四名下提醒口径一致。
    /// </summary>
    public static void SeedAdditionalReminders(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = false;
        foreach (var (code, customerCode, dayOfMonth, action, assignedTo) in DemoCompanyProfile.AdditionalReminders)
        {
            if (db.FollowUpReminders.Any(r => r.ReminderCode == code)) continue;
            var customer = db.Customers.FirstOrDefault(c => c.CustomerCode == customerCode);
            if (customer == null) continue; // 客户未播种则跳过，避免外键失败
            db.FollowUpReminders.Add(new CrmFollowUpReminder
            {
                ReminderCode = code,
                CustomerId = customer.CustomerId,
                SkuCode = null,
                DayOfMonth = dayOfMonth,
                Action = action,
                AssignedTo = assignedTo,
                AssignedToName = assignedTo == DemoCompanyProfile.SalesRepLiSiUserId
                    ? DemoCompanyProfile.SalesRepLiSiName : null,
                Status = "active",
                Remark = $"{customer.CustomerName}·周期性补货跟进",
                CreatedBy = assignedTo,
                CreatedAt = now,
                UpdatedAt = now,
            });
            added = true;
        }
        if (added) db.SaveChanges();
    }

    /// <summary>
    /// 客户治理回填（YE-25/YE-26）：李四三客户专属、其余客户入公海。
    /// 幂等条件：仅处理"无负责人且仍停留在默认 private"的客户；
    /// 用户领取、管理员退回公海、手动改归属后均不再覆盖。
    /// </summary>
    public static void SeedCustomerGovernance(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        var changed = false;
        bool NeedsBackfill(CrmCustomer c) => c.OwnerUserId == null &&
            (string.IsNullOrEmpty(c.OwnershipType) ||
             c.OwnershipType.Equals(DemoCompanyProfile.CustomerOwnershipTypes.Private, StringComparison.OrdinalIgnoreCase));

        var liSiCodes = DemoCompanyProfile.LiSiCustomerGovernance.ToDictionary(x => x.Code, x => x);
        var liSiId = DemoCompanyProfile.SalesRepLiSiUserId;
        var typeByCode = DemoCompanyProfile.LiSiCustomers.ToDictionary(
            x => x.Code, x => x.Type, StringComparer.OrdinalIgnoreCase);

        foreach (var c in db.Customers.ToList())
        {
            if (!NeedsBackfill(c)) continue;
            if (liSiCodes.TryGetValue(c.CustomerCode, out var gov))
            {
                c.OwnerUserId = liSiId;
                c.OwnerDeptId = gov.OwnerDeptId;
                c.OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Private;
                c.LifecycleStage = gov.Stage;
                c.PrivacyLevel = gov.Privacy;
                c.ProtectionUntil = now.AddDays(DemoCompanyProfile.ProtectionDaysFor(
                    typeByCode.TryGetValue(c.CustomerCode, out var t) ? t : c.CustomerType));
                c.UpdatedAt = now;
                changed = true;
                continue;
            }
            c.OwnerUserId = null;
            c.OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Pool;
            c.LifecycleStage = DemoCompanyProfile.CustomerLifecycleStages.Pool;
            c.PrivacyLevel = DemoCompanyProfile.CustomerPrivacyLevels.Normal;
            c.UpdatedAt = now;
            changed = true;
        }
        if (changed) db.SaveChanges();
    }

    /// <summary>
    /// 易潮玩潜客线索（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）：百度/抖音加盟大量潜客、企微定制、1688 批量。
    /// 幂等：以 LeadCode（LED-EY-）判定；独立编号段不碰既有数据。
    /// </summary>
    public static void SeedCompanyProfileLeads(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = false;
        foreach (var (code, name, source, model, stage, intent, contact, phone) in DemoCompanyProfile.Leads)
        {
            if (db.Leads.Any(l => l.LeadCode == code)) continue;
            db.Leads.Add(new CrmLead
            {
                LeadCode = code,
                LeadName = name,
                SourceChannel = source,
                BusinessModel = model,
                Stage = stage,
                IntentLevel = intent,
                ContactName = contact,
                Phone = phone,
                Remark = $"来源{DemoCompanyProfile.LeadSources.Normalize(source)}·{DemoCompanyProfile.CustomerBusinessModels.Normalize(model)}",
                CreatedBy = 1,
                CreatedAt = now,
                UpdatedAt = now,
            });
            added = true;
        }
        if (added) db.SaveChanges();
    }

    /// <summary>
    /// 易潮玩下游客户（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）：客户/代理商/加盟商三类。
    /// 幂等：以 CustomerCode（CUS-EY-）判定；独立编号段不碰 CUS-20260101-*/CUS-GARM-* 断言。
    /// </summary>
    public static void SeedCompanyProfileCustomers(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        var added = false;
        foreach (var (code, name, type, level, source, model) in DemoCompanyProfile.Customers)
        {
            if (db.Customers.Any(c => c.CustomerCode == code)) continue;
            db.Customers.Add(new CrmCustomer
            {
                CustomerCode = code,
                CustomerName = name,
                CustomerType = type,
                SourceChannel = source,
                BusinessModel = model,
                IndustryType = "潮玩零售",
                Level = level,
                Status = "active",
                Remark = $"易潮玩经销体系·{DemoCompanyProfile.CustomerTypes.Normalize(type)}·来源{DemoCompanyProfile.LeadSources.Normalize(source)}",
                CreatedBy = 1,
                CreatedAt = now,
                UpdatedAt = now,
            });
            added = true;
        }
        if (added) db.SaveChanges();
    }

    /// <summary>客户门户客服消息与文档种子（幂等，以 Count==0 为 gate）。</summary>
    private static void SeedPortalContent(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        if (!db.PortalDocuments.Any())
        {
            db.PortalDocuments.AddRange(
                new CrmPortalDocument { Title = "2026 秋冬面料产品手册", Category = "产品手册", FileName = "catalog-aw26.pdf", FileSize = "8.2 MB", UpdatedAt = now.AddDays(-31), Downloads = 132 },
                new CrmPortalDocument { Title = "面料洗护与工艺说明", Category = "技术文档", FileName = "fabric-care.pdf", FileSize = "1.4 MB", UpdatedAt = now.AddDays(-53), Downloads = 87 },
                new CrmPortalDocument { Title = "ODM 合作流程指引", Category = "合作指南", FileName = "odm-guide.pdf", FileSize = "2.1 MB", UpdatedAt = now.AddDays(-97), Downloads = 56 });
        }
        if (!db.PortalChatMessages.Any())
        {
            // 给已绑定的两个客户各放一条欢迎消息
            var bound = db.Customers.Where(c => c.UmcUserId.HasValue)
                .Select(c => c.CustomerId).ToList();
            foreach (var cid in bound)
                db.PortalChatMessages.Add(new CrmPortalChatMessage
                {
                    CustomerId = cid, From = "agent",
                    Text = "您好，我是您的专属客户经理，有什么可以帮您？",
                    CreatedAt = now.AddMinutes(-10),
                });
        }
        db.SaveChanges();
    }

    /// <summary>
    /// P16 列级自愈：旧库 crm_customer 表缺 UmcUserId 列时补列并建唯一索引。
    /// EnsureCreated 只为新库建全列，存量库需手动补齐（ADR-007 约定）。
    /// </summary>
    public static void EnsurePortalSchema(CrmDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            if (!TableExists(conn, "crm_customer")) return;
            if (!ColumnExists(conn, "crm_customer", "UmcUserId"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "ALTER TABLE crm_customer ADD COLUMN UmcUserId INTEGER NULL";
                cmd.ExecuteNonQuery();
                Console.WriteLine("[CrmDbSeeder] 列级自愈：crm_customer.UmcUserId 已补齐");
            }
            // 易潮玩演示：客户类型 / 来源渠道 / 业务模式（docs/requirements/DEMO_COMPANY_PROFILE.md）
            foreach (var col in new[] { "CustomerType", "SourceChannel", "BusinessModel" })
            {
                if (ColumnExists(conn, "crm_customer", col)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"ALTER TABLE crm_customer ADD COLUMN {col} TEXT NULL";
                cmd.ExecuteNonQuery();
                Console.WriteLine($"[CrmDbSeeder] 列级自愈：crm_customer.{col} 已补齐");
            }
            // 客户治理（YE-25）：归属 / 生命周期 / 隐私 / 保护期 / 有效跟进
            foreach (var (col, def) in new[]
            {
                ("OwnerUserId", "INTEGER NULL"),
                ("OwnerDeptId", "INTEGER NULL"),
                ("OwnershipType", "TEXT NULL DEFAULT 'private'"),
                ("LifecycleStage", "TEXT NULL DEFAULT 'prospect'"),
                ("PrivacyLevel", "TEXT NULL DEFAULT 'normal'"),
                ("ProtectionUntil", "TEXT NULL"),
                ("LastFollowUpAt", "TEXT NULL"),
                ("CreditLimit", "DECIMAL(18,4) NULL"),
                ("CreditStatus", "TEXT NOT NULL DEFAULT 'active'"),
            })
            {
                if (ColumnExists(conn, "crm_customer", col)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"ALTER TABLE crm_customer ADD COLUMN {col} {def}";
                cmd.ExecuteNonQuery();
                Console.WriteLine($"[CrmDbSeeder] 列级自愈：crm_customer.{col} 已补齐");
            }
            // 合同物流字段（P16）：发货运单号/承运商
            if (TableExists(conn, "crm_contract"))
            {
                foreach (var (col, def) in new[] { ("TrackingNumber", "TEXT NULL"), ("Carrier", "TEXT NULL") })
                {
                    if (ColumnExists(conn, "crm_contract", col)) continue;
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE crm_contract ADD COLUMN {col} {def}";
                    cmd.ExecuteNonQuery();
                    Console.WriteLine($"[CrmDbSeeder] 列级自愈：crm_contract.{col} 已补齐");
                }
            }
            // 跟进日志（集团账号可见）：来源与记录人，存量库按手动登记回填
            if (TableExists(conn, "crm_customer_follow_up"))
            {
                foreach (var (col, def) in new[]
                {
                    ("Source", "TEXT NOT NULL DEFAULT 'manual'"),
                    ("CreatedByName", "TEXT NULL"),
                })
                {
                    if (ColumnExists(conn, "crm_customer_follow_up", col)) continue;
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE crm_customer_follow_up ADD COLUMN {col} {def}";
                    cmd.ExecuteNonQuery();
                    Console.WriteLine($"[CrmDbSeeder] 列级自愈：crm_customer_follow_up.{col} 已补齐");
                }
            }
            // 回款类型（YE-31）：定金 / 尾款 / 全款拆分
            if (TableExists(conn, "crm_payment") && !ColumnExists(conn, "crm_payment", "PaymentType"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "ALTER TABLE crm_payment ADD COLUMN PaymentType TEXT NOT NULL DEFAULT 'full'";
                cmd.ExecuteNonQuery();
                Console.WriteLine("[CrmDbSeeder] 列级自愈：crm_payment.PaymentType 已补齐");
            }
            // 唯一索引：重复历史数据时跳过，避免阻塞启动
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS IX_crm_customer_UmcUserId ON crm_customer(UmcUserId)";
                cmd.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CrmDbSeeder] 建 UmcUserId 唯一索引跳过：{ex.Message}");
            }

            // P16 新表（旧库 EnsureCreated 不会增量建表）
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS crm_portal_chat_message (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId INTEGER NOT NULL,
    ""From"" TEXT NOT NULL,
    ""Text"" TEXT NOT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_portal_chat_customer ON crm_portal_chat_message(CustomerId);
CREATE TABLE IF NOT EXISTS crm_portal_document (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Title TEXT NOT NULL,
    Category TEXT NOT NULL,
    FileName TEXT NOT NULL,
    FileSize TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    Downloads INTEGER NOT NULL DEFAULT 0,
    IsGlobal INTEGER NOT NULL DEFAULT 1,
    CustomerId INTEGER NULL
);
CREATE TABLE IF NOT EXISTS crm_lead (
    LeadId INTEGER PRIMARY KEY AUTOINCREMENT,
    LeadCode TEXT NOT NULL,
    LeadName TEXT NOT NULL,
    SourceChannel TEXT NULL,
    BusinessModel TEXT NULL,
    Stage TEXT NOT NULL DEFAULT 'new',
    IntentLevel TEXT NULL,
    ContactName TEXT NULL,
    Phone TEXT NULL,
    Remark TEXT NULL,
    ConvertedCustomerId INTEGER NULL,
    CreatedBy INTEGER NOT NULL DEFAULT 1,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_crm_lead_code ON crm_lead(LeadCode);
CREATE TABLE IF NOT EXISTS crm_follow_up_reminder (
    ReminderId INTEGER PRIMARY KEY AUTOINCREMENT,
    ReminderCode TEXT NOT NULL,
    CustomerId INTEGER NOT NULL,
    SkuCode TEXT NULL,
    DayOfMonth INTEGER NOT NULL DEFAULT 23,
    Action TEXT NOT NULL,
    AssignedTo INTEGER NOT NULL DEFAULT 1,
    AssignedToName TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'active',
    LastDoneMonth TEXT NULL,
    Remark TEXT NULL,
    CreatedBy INTEGER NOT NULL DEFAULT 1,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS IX_crm_follow_up_reminder_code ON crm_follow_up_reminder(ReminderCode);
CREATE TABLE IF NOT EXISTS crm_customer_access_log (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId INTEGER NOT NULL,
    UserId INTEGER NOT NULL,
    UserName TEXT NULL,
    Action TEXT NOT NULL,
    Reason TEXT NULL,
    Detail TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_customer_access_log_customer ON crm_customer_access_log(CustomerId);
CREATE TABLE IF NOT EXISTS crm_customer_follow_up (
    FollowUpId INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId INTEGER NOT NULL,
    OwnerUserId INTEGER NOT NULL,
    Channel TEXT NOT NULL DEFAULT 'phone',
    Content TEXT NOT NULL,
    NextAction TEXT NULL,
    ContactedAt TEXT NOT NULL,
    Source TEXT NOT NULL DEFAULT 'manual',
    CreatedBy INTEGER NOT NULL,
    CreatedByName TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_customer_follow_up_customer ON crm_customer_follow_up(CustomerId);";
                cmd.ExecuteNonQuery();
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    /// <summary>存量 CRM 库补齐持久发件箱表；新库由 EnsureCreated 按模型建表。</summary>
    public static void EnsureOutboxSchema(CrmDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS crm_outbox_message (
    Id INTEGER NOT NULL CONSTRAINT PK_crm_outbox_message PRIMARY KEY AUTOINCREMENT,
    Target TEXT NOT NULL,
    Path TEXT NOT NULL,
    PayloadJson TEXT NOT NULL,
    Status TEXT NOT NULL,
    Attempts INTEGER NOT NULL,
    NextAttemptAtUtc TEXT NOT NULL,
    LastError TEXT NULL,
    CreatedAt TEXT NOT NULL,
    DeliveredAt TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_outbox_message_Status_NextAttemptAtUtc
    ON crm_outbox_message (Status, NextAttemptAtUtc);";
            cmd.ExecuteNonQuery();
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    /// <summary>
    /// 幂等绑定：将演示客户档案绑定到已有 UMC 用户（zhangsan=2 / lisi=3），
    /// 供客户门户以各自 sub 登录后只能看到本人数据。已绑定的不覆盖。
    /// </summary>
    private static void BindPortalCustomers(CrmDbContext db)
    {
        var bindings = new (string Code, long UmcUserId)[]
        {
            ("CUS-20260101-001", 2),
            ("CUS-20260101-002", 3),
        };
        var changed = false;
        foreach (var (code, umcId) in bindings)
        {
            var customer = db.Customers.FirstOrDefault(c => c.CustomerCode == code);
            if (customer == null || customer.UmcUserId.HasValue) continue;
            customer.UmcUserId = umcId;
            changed = true;
        }
        if (changed) db.SaveChanges();
    }

    /// <summary>
    /// 报价管理 P0~P3 存量库自愈（ADR-007 列级自愈 + 新表补齐 + 状态迁移）。
    /// 幂等：列存在则跳过；状态只迁移一次；索引用 IF NOT EXISTS。
    /// </summary>
    public static void EnsureQuoteSchema(CrmDbContext db)
    {
        if (!db.Database.IsRelational()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            // 1) 报价主表新列
            if (TableExists(conn, "crm_quote"))
            {
                foreach (var (col, def) in new[]
                {
                    ("RevisionNo", "INTEGER NOT NULL DEFAULT 1"),
                    ("RootQuoteId", "INTEGER NULL"),
                    ("SupersededByQuoteId", "INTEGER NULL"),
                    ("ApprovalStatus", "TEXT NOT NULL DEFAULT 'none'"),
                    ("ApprovalComment", "TEXT NULL"),
                    ("CloseReason", "TEXT NULL"),
                    ("ActivatedAt", "TEXT NULL"),
                    ("ActivatedBy", "INTEGER NULL"),
                    ("ClosedAt", "TEXT NULL"),
                    ("PriceListId", "INTEGER NULL"),
                    ("SubtotalAmount", "TEXT NULL DEFAULT '0'"),
                    ("DiscountAmount", "TEXT NULL DEFAULT '0'"),
                    ("TotalCost", "TEXT NULL"),
                    ("TotalMarginRate", "TEXT NULL"),
                })
                {
                    if (ColumnExists(conn, "crm_quote", col)) continue;
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE crm_quote ADD COLUMN {col} {def}";
                    cmd.ExecuteNonQuery();
                    Console.WriteLine($"[CrmDbSeeder] 列级自愈：crm_quote.{col} 已补齐");
                }
            }

            // 2) 报价明细新列
            if (TableExists(conn, "crm_quote_item"))
            {
                foreach (var (col, def) in new[]
                {
                    ("SkuCode", "TEXT NULL"),
                    ("ListPrice", "TEXT NULL DEFAULT '0'"),
                    ("DiscountRate", "TEXT NULL DEFAULT '0'"),
                    ("CostPrice", "TEXT NULL"),
                    ("MarginRate", "TEXT NULL"),
                    ("PriceSource", "TEXT NOT NULL DEFAULT 'manual'"),
                    ("PriceListId", "INTEGER NULL"),
                    ("IsNonStandard", "INTEGER NOT NULL DEFAULT 0"),
                    ("SortOrder", "INTEGER NOT NULL DEFAULT 0"),
                })
                {
                    if (ColumnExists(conn, "crm_quote_item", col)) continue;
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE crm_quote_item ADD COLUMN {col} {def}";
                    cmd.ExecuteNonQuery();
                    Console.WriteLine($"[CrmDbSeeder] 列级自愈：crm_quote_item.{col} 已补齐");
                }
            }

            // 3) 合同明细定价锁定
            if (TableExists(conn, "crm_contract_item") && !ColumnExists(conn, "crm_contract_item", "PriceLocked"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "ALTER TABLE crm_contract_item ADD COLUMN PriceLocked INTEGER NOT NULL DEFAULT 0";
                cmd.ExecuteNonQuery();
                Console.WriteLine("[CrmDbSeeder] 列级自愈：crm_contract_item.PriceLocked 已补齐");
            }

            // 4) 新表（旧库 EnsureCreated 不会增量建表）
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS crm_quote_status_log (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    QuoteId INTEGER NOT NULL,
    FromStatus TEXT NULL,
    ToStatus TEXT NOT NULL,
    Action TEXT NOT NULL,
    Reason TEXT NULL,
    OperatorId INTEGER NOT NULL,
    OperatorName TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_quote_status_log_quote ON crm_quote_status_log(QuoteId);

CREATE TABLE IF NOT EXISTS crm_price_list (
    PriceListId INTEGER PRIMARY KEY AUTOINCREMENT,
    Code TEXT NOT NULL,
    Name TEXT NOT NULL,
    Currency TEXT NOT NULL DEFAULT 'CNY',
    CustomerType TEXT NULL,
    CustomerLevel TEXT NULL,
    SourceChannel TEXT NULL,
    BusinessModel TEXT NULL,
    Priority INTEGER NOT NULL DEFAULT 0,
    EffectiveFrom TEXT NULL,
    EffectiveTo TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'active',
    CurrentVersion INTEGER NOT NULL DEFAULT 1,
    CreatedBy INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS crm_price_list_item (
    ItemId INTEGER PRIMARY KEY AUTOINCREMENT,
    PriceListId INTEGER NOT NULL,
    PlmProductId INTEGER NULL,
    SkuCode TEXT NULL,
    ProductName TEXT NOT NULL,
    UnitPrice TEXT NOT NULL DEFAULT '0',
    MinQty TEXT NOT NULL DEFAULT '0'
);
CREATE INDEX IF NOT EXISTS IX_crm_price_list_item_list ON crm_price_list_item(PriceListId);

CREATE TABLE IF NOT EXISTS crm_price_list_version (
    VersionId INTEGER PRIMARY KEY AUTOINCREMENT,
    PriceListId INTEGER NOT NULL,
    VersionNo INTEGER NOT NULL,
    SnapshotJson TEXT NOT NULL DEFAULT '[]',
    Note TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_price_list_version_list ON crm_price_list_version(PriceListId);

CREATE TABLE IF NOT EXISTS crm_discount_policy (
    PolicyId INTEGER PRIMARY KEY AUTOINCREMENT,
    Role TEXT NULL,
    CustomerLevel TEXT NULL,
    CustomerType TEXT NULL,
    MaxDiscountRate TEXT NOT NULL DEFAULT '0',
    MaxAmount TEXT NULL,
    MinMarginRate TEXT NULL,
    ApproverRole TEXT NULL,
    Priority INTEGER NOT NULL DEFAULT 0,
    Enabled INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS crm_quote_approval_rule (
    RuleId INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    ConditionType TEXT NOT NULL,
    ConditionValue TEXT NOT NULL DEFAULT '0',
    ApproverType TEXT NOT NULL DEFAULT 'role',
    ApproverValue TEXT NOT NULL DEFAULT 'admin',
    SortOrder INTEGER NOT NULL DEFAULT 0,
    Enabled INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS crm_quote_approval_log (
    LogId INTEGER PRIMARY KEY AUTOINCREMENT,
    QuoteId INTEGER NOT NULL,
    OaApprovalId INTEGER NOT NULL,
    ApproverId INTEGER NULL,
    ApproverName TEXT NULL,
    Decision TEXT NOT NULL,
    Comment TEXT NULL,
    MatchedRule TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_quote_approval_log_oa ON crm_quote_approval_log(OaApprovalId);

CREATE TABLE IF NOT EXISTS crm_price_unlock_log (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ContractId INTEGER NOT NULL,
    ItemId INTEGER NOT NULL,
    OldUnitPrice TEXT NOT NULL DEFAULT '0',
    NewUnitPrice TEXT NOT NULL DEFAULT '0',
    OperatorId INTEGER NOT NULL,
    OperatorName TEXT NULL,
    Reason TEXT NULL,
    CreatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_crm_price_unlock_log_contract ON crm_price_unlock_log(ContractId);
";
                cmd.ExecuteNonQuery();
            }

            // 5) 存量报价状态迁移（旧口径 -> 新生命周期 + 审批子状态）
            if (TableExists(conn, "crm_quote"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
-- 旧口径映射：approved/confirmed -> active；accepted -> closed（客户接受）；submitted/pending_approval -> draft + pending；rejected -> draft + rejected
UPDATE crm_quote SET ApprovalStatus='approved', Status='active' WHERE Status IN ('approved','confirmed') AND ApprovalStatus='none';
UPDATE crm_quote SET ApprovalStatus='approved', Status='closed', CloseReason='客户接受', ClosedAt=UpdatedAt WHERE Status='accepted' AND ApprovalStatus='none';
UPDATE crm_quote SET ApprovalStatus='pending', Status='draft' WHERE Status IN ('submitted','pending_approval') AND ApprovalStatus='none';
UPDATE crm_quote SET ApprovalStatus='rejected', Status='draft' WHERE Status='rejected' AND ApprovalStatus='none';
-- 版本链根：首版指向自身
UPDATE crm_quote SET RootQuoteId=QuoteId WHERE RootQuoteId IS NULL;
-- 明细价格快照回填：标准价=实际价，来源 manual
UPDATE crm_quote_item SET ListPrice=UnitPrice WHERE CAST(ListPrice AS REAL)=0;
UPDATE crm_quote_item SET PriceSource='manual' WHERE PriceSource IS NULL OR PriceSource='';
";
                cmd.ExecuteNonQuery();
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    /// <summary>价目表 / 折扣策略 / 审批规则种子（幂等，按 Code / Name 判重）。</summary>
    public static void SeedQuotePricingRules(CrmDbContext db)
    {
        var now = DateTime.UtcNow;

        // 存量自愈：若上次启动在写版本快照时失败，价目表可能已落库但版本缺失；幂等补初始版本
        foreach (var existing in db.PriceLists.ToList())
        {
            if (db.PriceListVersions.Any(v => v.PriceListId == existing.PriceListId)) continue;
            db.PriceListVersions.Add(new CrmPriceListVersion
            {
                PriceListId = existing.PriceListId,
                VersionNo = existing.CurrentVersion > 0 ? existing.CurrentVersion : 1,
                SnapshotJson = "[]",
                Note = "初始版本（缺失版本自愈回填）",
                CreatedAt = now,
            });
        }

        // 默认价目表：所有客户通用，取 PLM 标准价
        if (!db.PriceLists.Any(x => x.Code == "PL-DEFAULT"))
        {
            var pl = new CrmPriceList
            {
                Code = "PL-DEFAULT", Name = "标准价目表", Currency = "CNY",
                Priority = 0, Status = "active", EffectiveFrom = new DateTime(2026, 1, 1),
                CurrentVersion = 1, CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
            };
            db.PriceLists.Add(pl);
            db.SaveChanges();
            db.PriceListVersions.Add(new CrmPriceListVersion
            {
                PriceListId = pl.PriceListId, VersionNo = 1, SnapshotJson = "[]",
                Note = "初始版本（取 PLM 标准价）", CreatedAt = now,
            });
        }

        // A 级客户专属价目表
        if (!db.PriceLists.Any(x => x.Code == "PL-LEVEL-A"))
        {
            var pl = new CrmPriceList
            {
                Code = "PL-LEVEL-A", Name = "A 级客户价目表", Currency = "CNY",
                CustomerLevel = "A", Priority = 10, Status = "active",
                EffectiveFrom = new DateTime(2026, 1, 1), CurrentVersion = 1,
                CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
            };
            db.PriceLists.Add(pl);
            db.SaveChanges();
            db.PriceListVersions.Add(new CrmPriceListVersion
            {
                PriceListId = pl.PriceListId, VersionNo = 1, SnapshotJson = "[]",
                Note = "A 级客户 95 折（在取价时按系数应用）", CreatedAt = now,
            });
        }

        // 折扣权限矩阵：销售 10% / 主管 20% / 管理员 30%
        if (!db.DiscountPolicies.Any())
        {
            db.DiscountPolicies.AddRange(
                new CrmDiscountPolicy { Role = "editor", MaxDiscountRate = 0.10m, ApproverRole = "manager", Priority = 10 },
                new CrmDiscountPolicy { Role = "manager", MaxDiscountRate = 0.20m, ApproverRole = "admin", Priority = 20 },
                new CrmDiscountPolicy { Role = "admin", MaxDiscountRate = 0.30m, ApproverRole = "admin", Priority = 30 });
        }

        // 审批规则：折扣超限 / 金额超限 / 毛利红线 / 非标件
        if (!db.QuoteApprovalRules.Any())
        {
            db.QuoteApprovalRules.AddRange(
                new CrmQuoteApprovalRule { Name = "折扣超限", ConditionType = "discount_rate", ConditionValue = 0.10m, ApproverType = "role", ApproverValue = "manager", SortOrder = 1 },
                new CrmQuoteApprovalRule { Name = "大额报价", ConditionType = "amount", ConditionValue = 50000m, ApproverType = "role", ApproverValue = "admin", SortOrder = 2 },
                new CrmQuoteApprovalRule { Name = "毛利低于红线", ConditionType = "margin_rate", ConditionValue = 0.15m, ApproverType = "role", ApproverValue = "admin", SortOrder = 3 },
                new CrmQuoteApprovalRule { Name = "含非标件", ConditionType = "non_standard", ConditionValue = 1m, ApproverType = "role", ApproverValue = "manager", SortOrder = 4 });
        }

        db.SaveChanges();
    }

    /// <summary>
    /// 存量报价明细回填（幂等）：老种子只建了报价头和合同，未建报价明细，导致工作台显示"报价明细为空"。
    /// 优先从合同明细复制，其次从询盘明细复制，最后按易潮玩演示契约补 C1/C3。
    /// </summary>
    public static void EnsureQuoteDemoItems(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        var quotes = db.Quotes.ToList();
        if (quotes.Count == 0) return;

        var quoteIdsWithItems = db.QuoteItems.Select(x => x.QuoteId).ToHashSet();
        var contractIdsByQuote = db.Contracts.AsNoTracking()
            .GroupBy(x => x.QuoteId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ContractId).ToHashSet());
        var contractItems = db.ContractItems.AsNoTracking().ToList();
        var inquiryItems = db.InquiryItems.AsNoTracking().ToList();
        var changed = false;

        static (string SkuCode, decimal Price, decimal Cost)? ResolveProduct(long? plmId, string name)
        {
            var p = DemoCompanyProfile.Products.FirstOrDefault(
                x => plmId.HasValue && DemoCompanyProfile.ProductIdFor(x.SkuCode) == plmId.Value);
            if (p.SkuCode is null)
                p = DemoCompanyProfile.Products.FirstOrDefault(x => x.ProductName == name);
            return p.SkuCode is null ? null : (p.SkuCode, p.Price, p.Cost);
        }

        foreach (var quote in quotes)
        {
            if (quoteIdsWithItems.Contains(quote.QuoteId)) continue;

            var sources = new List<(long? PlmProductId, string ProductName, string? Spec, decimal Quantity, string? Unit, decimal UnitPrice, decimal Amount, string? Remark)>();
            if (contractIdsByQuote.TryGetValue(quote.QuoteId, out var contractIds) && contractIds.Count > 0)
            {
                sources.AddRange(contractItems.Where(x => contractIds.Contains(x.ContractId)).Select(x =>
                    ((long?)x.PlmProductId, x.ProductName, (string?)null, x.Quantity, x.Unit, x.UnitPrice, x.Amount, (string?)null)));
            }
            if (sources.Count == 0)
            {
                sources.AddRange(inquiryItems.Where(x => x.InquiryId == quote.InquiryId).Select(x =>
                    (x.PlmProductId, x.ProductName, x.Spec, x.Quantity, x.Unit, 0m, 0m, x.Remark)));
            }

            // 易潮玩演示契约兜底：老库里这两张报价没有任何来源明细，按契约补一条/两条
            if (sources.Count == 0 && quote.QuoteCode == "QUO-LS-C1")
            {
                var spec = new DemoCompanyProfile.CustomOrderSpec();
                var prod = DemoCompanyProfile.RequireProduct(spec.SkuCode);
                sources.Add((DemoCompanyProfile.ProductIdFor(spec.SkuCode), prod.ProductName, null,
                    spec.Quantity, "只", prod.Price, prod.Price * spec.Quantity, spec.Remark));
            }
            if (sources.Count == 0 && quote.QuoteCode == "QUO-LS-C3")
            {
                foreach (var sku in DemoCompanyProfile.MonthlyOrderSkus)
                {
                    var prod = DemoCompanyProfile.RequireProduct(sku);
                    sources.Add((DemoCompanyProfile.ProductIdFor(sku), prod.ProductName, null,
                        0m, "只", prod.Price, 0m, "按需订购，月度确认数量"));
                }
            }
            if (sources.Count == 0) continue;

            var sortOrder = 0;
            var newItems = new List<CrmQuoteItem>();
            foreach (var source in sources)
            {
                var product = ResolveProduct(source.PlmProductId, source.ProductName);
                var unitPrice = source.UnitPrice > 0 ? source.UnitPrice : (product?.Price ?? 0m);
                var amount = source.Amount != 0 ? source.Amount : source.Quantity * unitPrice;
                var cost = product.HasValue && product.Value.Cost > 0 ? product.Value.Cost : (decimal?)null;
                var margin = cost.HasValue && unitPrice > 0 ? (unitPrice - cost.Value) / unitPrice : (decimal?)null;
                newItems.Add(new CrmQuoteItem
                {
                    QuoteId = quote.QuoteId,
                    PlmProductId = source.PlmProductId,
                    SkuCode = product?.SkuCode,
                    ProductName = source.ProductName,
                    Spec = source.Spec,
                    Quantity = source.Quantity,
                    Unit = source.Unit,
                    UnitPrice = unitPrice,
                    Amount = amount,
                    Remark = source.Remark,
                    ListPrice = unitPrice,
                    DiscountRate = 0m,
                    CostPrice = cost,
                    MarginRate = margin,
                    PriceSource = "manual",
                    IsNonStandard = false,
                    SortOrder = sortOrder++,
                });
            }
            db.QuoteItems.AddRange(newItems);
            quoteIdsWithItems.Add(quote.QuoteId);
            if (quote.TotalAmount <= 0 && newItems.Sum(x => x.Amount) > 0)
                quote.TotalAmount = newItems.Sum(x => x.Amount);
            quote.UpdatedAt = now;
            changed = true;
        }

        if (changed) db.SaveChanges();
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

    private static void SeedMainData(CrmDbContext db)
    {
        var now = DateTime.UtcNow;

        // 同步用户（对应 UMC UserId 1/2/3）
        db.SyncUsers.AddRange(
            new CrmSyncUser
            {
                UmcUserId = 1, UserName = "admin", NickName = "超级管理员",
                Email = "admin@octopus.com", Status = 1, LastSyncAt = now
            },
            new CrmSyncUser
            {
                UmcUserId = 2, UserName = "zhangsan", NickName = "张三",
                Email = "zhangsan@octopus.com", PhoneNumber = "13800138001", Status = 1, LastSyncAt = now
            },
            new CrmSyncUser
            {
                UmcUserId = 3, UserName = "lisi", NickName = "李四",
                Email = "lisi@octopus.com", PhoneNumber = "13800138002", Status = 1, LastSyncAt = now
            }
        );

        // 客户
        var customerHuawei = new CrmCustomer
        {
            CustomerCode = "CUS-20260101-001",
            CustomerName = "示例客户1",
            IndustryType = "电子",
            Level = "A",
            Status = "active",
            Address = "示例省示例市示例区示例路1号",
            Website = "https://example.invalid/customer1",
            Remark = "重点客户，优先服务",
            CreatedBy = 1,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now.AddDays(-5)
        };

        var customerAlibaba = new CrmCustomer
        {
            CustomerCode = "CUS-20260101-002",
            CustomerName = "示例客户2",
            IndustryType = "互联网",
            Level = "B",
            Status = "active",
            Address = "示例省示例市示例区示例路2号",
            Website = "https://example.invalid/customer2",
            Remark = "互联网头部企业",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-45),
            UpdatedAt = now.AddDays(-10)
        };

        var customerByteDance = new CrmCustomer
        {
            CustomerCode = "CUS-20260101-003",
            CustomerName = "示例客户3",
            IndustryType = "互联网",
            Level = "C",
            Status = "prospect",
            Address = "示例省示例市示例区示例路3号",
            Website = "https://example.invalid/customer3",
            Remark = "潜在客户，持续跟进",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-20),
            UpdatedAt = now.AddDays(-3)
        };

        // 新增客户：与 PLM 商品直接关联的分销商
        var customerSuning = new CrmCustomer
        {
            CustomerCode = "CUS-20260101-004",
            CustomerName = "示例客户4",
            IndustryType = "零售",
            Level = "A",
            Status = "active",
            Address = "示例省示例市示例区示例路4号",
            Website = "https://example.invalid/customer4",
            Remark = "全国连锁零售商，采购智能手机分销",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-30),
            UpdatedAt = now.AddDays(-2)
        };

        var customerJD = new CrmCustomer
        {
            CustomerCode = "CUS-20260101-005",
            CustomerName = "示例客户5",
            IndustryType = "零售",
            Level = "B",
            Status = "prospect",
            Address = "示例省示例市示例区示例路5号",
            Website = "https://example.invalid/customer5",
            Remark = "正在洽谈年度框架合同",
            CreatedBy = 3,
            CreatedAt = now.AddDays(-10),
            UpdatedAt = now.AddDays(-1)
        };

        db.Customers.AddRange(customerHuawei, customerAlibaba, customerByteDance, customerSuning, customerJD);
        db.SaveChanges();

        // 联系人
        db.Contacts.AddRange(
            new CrmContact
            {
                CustomerId = customerHuawei.CustomerId,
                Name = "联系人A",
                Title = "采购总监",
                Phone = "13900139001",
                Email = "contacta@example.invalid",
                IsPrimary = true,
                CreatedAt = now.AddDays(-60)
            },
            new CrmContact
            {
                CustomerId = customerHuawei.CustomerId,
                Name = "联系人B",
                Title = "技术经理",
                Phone = "13900139002",
                Email = "contactb@example.invalid",
                IsPrimary = false,
                CreatedAt = now.AddDays(-58)
            },
            new CrmContact
            {
                CustomerId = customerAlibaba.CustomerId,
                Name = "联系人C",
                Title = "采购经理",
                Phone = "13900139003",
                Email = "contactc@example.invalid",
                IsPrimary = true,
                CreatedAt = now.AddDays(-45)
            },
            new CrmContact
            {
                CustomerId = customerByteDance.CustomerId,
                Name = "联系人D",
                Title = "硬件负责人",
                Phone = "13900139004",
                Email = "contactd@example.invalid",
                IsPrimary = true,
                CreatedAt = now.AddDays(-20)
            },
            new CrmContact
            {
                CustomerId = customerSuning.CustomerId,
                Name = "联系人E",
                Title = "手机品类采购总监",
                Phone = "13900139005",
                Email = "contacte@example.invalid",
                IsPrimary = true,
                CreatedAt = now.AddDays(-30)
            },
            new CrmContact
            {
                CustomerId = customerJD.CustomerId,
                Name = "联系人F",
                Title = "供应链负责人",
                Phone = "13900139006",
                Email = "contactf@example.invalid",
                IsPrimary = true,
                CreatedAt = now.AddDays(-10)
            }
        );

        // 询盘
        var inquiryHuawei = new CrmInquiry
        {
            InquiryCode = "INQ-20260101-001",
            CustomerId = customerHuawei.CustomerId,
            Title = "示例客户1手机屏幕及相机模组采购询盘",
            Description = "需要采购新款旗舰手机屏幕和相机模组，数量较大",
            Status = "quoted",
            ExpectedDelivery = now.AddDays(30),
            AssignedTo = 2,        // UMC UserId=2 张三
            AssignedToName = "张三",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-40),
            UpdatedAt = now.AddDays(-20)
        };

        var inquiryAlibaba = new CrmInquiry
        {
            InquiryCode = "INQ-20260101-002",
            CustomerId = customerAlibaba.CustomerId,
            Title = "示例客户2服务器配件采购询盘",
            Description = "数据中心扩容，需要采购一批服务器配件",
            Status = "open",
            ExpectedDelivery = now.AddDays(45),
            AssignedTo = 3,        // UMC UserId=3 李四
            AssignedToName = "李四",
            CreatedBy = 3,
            CreatedAt = now.AddDays(-15),
            UpdatedAt = now.AddDays(-15)
        };

        // 示例客户4询盘（关联 PLM 商品 iPhone 15 Pro + 小米 14）
        var inquirySuning = new CrmInquiry
        {
            InquiryCode = "INQ-20260101-003",
            CustomerId = customerSuning.CustomerId,
            Title = "示例客户4 Q2 智能手机采购询盘",
            Description = "面向 Q2 旺季备货，需要大批量采购主流智能手机机型",
            Status = "in_progress",
            ExpectedDelivery = now.AddDays(20),
            AssignedTo = 2,        // UMC UserId=2 张三
            AssignedToName = "张三",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-8),
            UpdatedAt = now.AddDays(-2)
        };

        // 示例客户5询盘（关联 PLM 小米 14）
        var inquiryJD = new CrmInquiry
        {
            InquiryCode = "INQ-20260101-004",
            CustomerId = customerJD.CustomerId,
            Title = "示例客户5手机品类试销询盘",
            Description = "先小批量试销，测试销量后决定年度框架采购量",
            Status = "open",
            ExpectedDelivery = now.AddDays(60),
            AssignedTo = 3,        // UMC UserId=3 李四
            AssignedToName = "李四",
            CreatedBy = 3,
            CreatedAt = now.AddDays(-3),
            UpdatedAt = now.AddDays(-3)
        };

        db.Inquiries.AddRange(inquiryHuawei, inquiryAlibaba, inquirySuning, inquiryJD);
        db.SaveChanges();

        // 询盘明细
        db.InquiryItems.AddRange(
            // 示例客户1询盘：屏幕+摄像头组件
            new CrmInquiryItem
            {
                InquiryId = inquiryHuawei.InquiryId,
                ProductName = "OLED手机屏幕",
                Spec = "6.7英寸 2K 120Hz",
                Quantity = 10000,
                Unit = "块",
                Remark = "需要通过示例客户1认证"
            },
            new CrmInquiryItem
            {
                InquiryId = inquiryHuawei.InquiryId,
                ProductName = "摄像头模组",
                Spec = "5000万像素 潜望式变焦",
                Quantity = 10000,
                Unit = "套",
                Remark = "含支架和连接线"
            },
            // 示例客户2询盘：服务器配件
            new CrmInquiryItem
            {
                InquiryId = inquiryAlibaba.InquiryId,
                ProductName = "服务器内存条",
                Spec = "DDR5 64GB ECC",
                Quantity = 500,
                Unit = "条",
                Remark = null
            },
            new CrmInquiryItem
            {
                InquiryId = inquiryAlibaba.InquiryId,
                ProductName = "NVMe固态硬盘",
                Spec = "PCIe 4.0 4TB",
                Quantity = 200,
                Unit = "块",
                Remark = "企业级"
            },
            // 示例客户4询盘：关联 PLM 商品（PLM ProductId = 1: iPhone 15 Pro, 2: 小米 14）
            new CrmInquiryItem
            {
                InquiryId = inquirySuning.InquiryId,
                ProductName = "iPhone 15 Pro",
                Spec = "256GB 钛金属原色",
                Quantity = 2000,
                Unit = "台",
                PlmProductId = 1,   // PLM: iPhone 15 Pro
                Remark = "需附带保修卡和配件"
            },
            new CrmInquiryItem
            {
                InquiryId = inquirySuning.InquiryId,
                ProductName = "小米 14",
                Spec = "512GB 岩石青",
                Quantity = 3000,
                Unit = "台",
                PlmProductId = 2,   // PLM: 小米 14
                Remark = "附赠原装充电套装"
            },
            // 示例客户5询盘：关联 PLM 小米 14
            new CrmInquiryItem
            {
                InquiryId = inquiryJD.InquiryId,
                ProductName = "小米 14",
                Spec = "256GB 黑色",
                Quantity = 500,
                Unit = "台",
                PlmProductId = 2,   // PLM: 小米 14
                Remark = "试销批次"
            }
        );

        // 报价单（示例客户1）
        var quoteHuawei = new CrmQuote
        {
            QuoteCode = "QUO-20260101-001",
            InquiryId = inquiryHuawei.InquiryId,
            CustomerId = customerHuawei.CustomerId,
            Status = "approved",
            TotalAmount = 280000m,
            Currency = "CNY",
            ValidUntil = now.AddDays(30),
            ExpectedDelivery = now.AddDays(30),
            Terms = "货到付款30%，发货前付清70%",
            Remark = "已获客户口头确认",
            OaApprovalId = 1,      // OA 审批 ID=1（张三的请假申请——演示数据中复用）
            CreatedBy = 2,
            CreatedAt = now.AddDays(-20),
            UpdatedAt = now.AddDays(-10)
        };

        // 报价单（示例客户4，关联 PLM 商品）
        var quoteSuning = new CrmQuote
        {
            QuoteCode = "QUO-20260101-002",
            InquiryId = inquirySuning.InquiryId,
            CustomerId = customerSuning.CustomerId,
            Status = "submitted",
            TotalAmount = 36800000m,   // iPhone 15 Pro × 2000 @ 9999 + 小米 14 × 3000 @ 3999 ≈ 3198w+1200w
            Currency = "CNY",
            ValidUntil = now.AddDays(15),
            ExpectedDelivery = now.AddDays(20),
            Terms = "款到发货，分两批交付",
            Remark = "示例客户4 Q2 备货报价",
            OaApprovalId = 2,      // OA 审批 ID=2（李四的报销申请——演示数据中复用）
            CreatedBy = 2,
            CreatedAt = now.AddDays(-3),
            UpdatedAt = now.AddDays(-1)
        };

        db.Quotes.AddRange(quoteHuawei, quoteSuning);
        db.SaveChanges();

        // 报价明细
        db.QuoteItems.AddRange(
            // 示例客户1报价明细
            new CrmQuoteItem
            {
                QuoteId = quoteHuawei.QuoteId,
                ProductName = "OLED手机屏幕",
                Spec = "6.7英寸 2K 120Hz",
                Quantity = 10000,
                Unit = "块",
                UnitPrice = 18m,
                Amount = 180000m,
                Remark = null
            },
            new CrmQuoteItem
            {
                QuoteId = quoteHuawei.QuoteId,
                ProductName = "摄像头模组",
                Spec = "5000万像素 潜望式变焦",
                Quantity = 10000,
                Unit = "套",
                UnitPrice = 10m,
                Amount = 100000m,
                Remark = null
            },
            // 示例客户4报价明细（关联 PLM 商品）
            new CrmQuoteItem
            {
                QuoteId = quoteSuning.QuoteId,
                ProductName = "iPhone 15 Pro",
                Spec = "256GB 钛金属原色",
                Quantity = 2000,
                Unit = "台",
                UnitPrice = 9999m,
                Amount = 19998000m,
                PlmProductId = 1,   // PLM: iPhone 15 Pro
                Remark = null
            },
            new CrmQuoteItem
            {
                QuoteId = quoteSuning.QuoteId,
                ProductName = "小米 14",
                Spec = "512GB 岩石青",
                Quantity = 3000,
                Unit = "台",
                UnitPrice = 3999m,
                Amount = 11997000m,
                PlmProductId = 2,   // PLM: 小米 14
                Remark = null
            }
        );

        // 合同（示例客户1）
        var contractHuawei = new CrmContract
        {
            ContractCode = "CON-20260101-001",
            QuoteId = quoteHuawei.QuoteId,
            CustomerId = customerHuawei.CustomerId,
            Title = "示例客户1手机屏幕及相机模组采购合同",
            TotalAmount = 280000m,
            Currency = "CNY",
            SignDate = now.AddDays(-10),
            DeliveryDate = now.AddDays(30),
            Status = "active",
            OaApprovalId = 2,      // OA 审批 ID=2
            Remark = "重点合同，按时交付",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-10),
            UpdatedAt = now.AddDays(-10)
        };

        db.Contracts.Add(contractHuawei);
        db.SaveChanges();

        // 合同明细
        db.ContractItems.AddRange(
            new CrmContractItem
            {
                ContractId = contractHuawei.ContractId,
                ProductName = "OLED手机屏幕",
                Quantity = 10000,
                Unit = "块",
                UnitPrice = 18m,
                Amount = 180000m
            },
            new CrmContractItem
            {
                ContractId = contractHuawei.ContractId,
                ProductName = "摄像头模组",
                Quantity = 10000,
                Unit = "套",
                UnitPrice = 10m,
                Amount = 100000m
            }
        );

        // 回款（30% 预付款 = 84000）
        db.Payments.Add(new CrmPayment
        {
            ContractId = contractHuawei.ContractId,
            Amount = 84000m,
            PaymentMethod = "银行转账",
            PaymentDate = now.AddDays(-8),
            Status = "confirmed",
            BankReference = "TXN20260101001",
            Remark = "合同预付款30%",
            CreatedBy = 2,
            CreatedAt = now.AddDays(-8)
        });

        db.SaveChanges();

        // ─── 历史订单（BI 看板演示数据：5 个月 OTD 趋势 + 审批积压 + DSO）───────────
        // 每月 15 日作为发货锚点，保证 OTD 趋势图落入正确月份
        var m5 = new DateTime(now.Year, now.Month, 15, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var m4 = new DateTime(now.Year, now.Month, 15, 0, 0, 0, DateTimeKind.Utc).AddMonths(-4);
        var m3 = new DateTime(now.Year, now.Month, 15, 0, 0, 0, DateTimeKind.Utc).AddMonths(-3);
        var m2 = new DateTime(now.Year, now.Month, 15, 0, 0, 0, DateTimeKind.Utc).AddMonths(-2);
        var m1 = new DateTime(now.Year, now.Month, 15, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);

        // ── 历史询盘（5 条）──────────────────────────────────────────────────────────
        var inqH1 = new CrmInquiry
        {
            InquiryCode = "INQ-HIST-001", CustomerId = customerSuning.CustomerId,
            Title = "示例客户4 iPhone 春季大批量备货询盘", Status = "won",
            AssignedTo = 2, AssignedToName = "张三", CreatedBy = 2,
            CreatedAt = m5.AddDays(-22), UpdatedAt = m5.AddDays(-10)
        };
        var inqH2 = new CrmInquiry
        {
            InquiryCode = "INQ-HIST-002", CustomerId = customerHuawei.CustomerId,
            Title = "示例客户1手机维修配件年度采购询盘", Status = "won",
            AssignedTo = 2, AssignedToName = "张三", CreatedBy = 2,
            CreatedAt = m4.AddDays(-16), UpdatedAt = m4.AddDays(-5)
        };
        var inqH3 = new CrmInquiry
        {
            InquiryCode = "INQ-HIST-003", CustomerId = customerAlibaba.CustomerId,
            Title = "示例客户2数据中心服务器扩容硬件询盘", Status = "won",
            AssignedTo = 3, AssignedToName = "李四", CreatedBy = 3,
            CreatedAt = m3.AddDays(-20), UpdatedAt = m3.AddDays(-8)
        };
        var inqH4 = new CrmInquiry
        {
            InquiryCode = "INQ-HIST-004", CustomerId = customerByteDance.CustomerId,
            Title = "示例客户3服务器硬件试购询盘", Status = "won",
            AssignedTo = 3, AssignedToName = "李四", CreatedBy = 3,
            CreatedAt = m2.AddDays(-16), UpdatedAt = m2.AddDays(-5)
        };
        var inqH5 = new CrmInquiry
        {
            InquiryCode = "INQ-HIST-005", CustomerId = customerSuning.CustomerId,
            Title = "示例客户4小米 14 Q1 备货询盘", Status = "won",
            AssignedTo = 2, AssignedToName = "张三", CreatedBy = 2,
            CreatedAt = m1.AddDays(-11), UpdatedAt = m1.AddDays(-3)
        };
        db.Inquiries.AddRange(inqH1, inqH2, inqH3, inqH4, inqH5);
        db.SaveChanges();

        // ── 历史报价（5 条已批准 + 1 条审批中积压）───────────────────────────────────
        // 审批时效：H1=2d、H2=1d、H3=3d（超SLA）、H4=1d、H5=2d → 均值 ~1.8d
        var quoH1 = new CrmQuote
        {
            QuoteCode = "QUO-HIST-001", InquiryId = inqH1.InquiryId,
            CustomerId = customerSuning.CustomerId, Status = "approved",
            TotalAmount = 9998000m, Currency = "CNY", ValidUntil = m5.AddDays(30),
            Terms = "款到发货", CreatedBy = 2,
            CreatedAt = m5.AddDays(-20), UpdatedAt = m5.AddDays(-18)   // 2d approval
        };
        var quoH2 = new CrmQuote
        {
            QuoteCode = "QUO-HIST-002", InquiryId = inqH2.InquiryId,
            CustomerId = customerHuawei.CustomerId, Status = "approved",
            TotalAmount = 580000m, Currency = "CNY", CreatedBy = 2,
            CreatedAt = m4.AddDays(-14), UpdatedAt = m4.AddDays(-13)   // 1d approval
        };
        var quoH3 = new CrmQuote
        {
            QuoteCode = "QUO-HIST-003", InquiryId = inqH3.InquiryId,
            CustomerId = customerAlibaba.CustomerId, Status = "approved",
            TotalAmount = 1350000m, Currency = "CNY", CreatedBy = 3,
            CreatedAt = m3.AddDays(-18), UpdatedAt = m3.AddDays(-15)   // 3d approval（超SLA）
        };
        var quoH4 = new CrmQuote
        {
            QuoteCode = "QUO-HIST-004", InquiryId = inqH4.InquiryId,
            CustomerId = customerByteDance.CustomerId, Status = "approved",
            TotalAmount = 720000m, Currency = "CNY", CreatedBy = 3,
            CreatedAt = m2.AddDays(-14), UpdatedAt = m2.AddDays(-13)   // 1d approval
        };
        var quoH5 = new CrmQuote
        {
            QuoteCode = "QUO-HIST-005", InquiryId = inqH5.InquiryId,
            CustomerId = customerSuning.CustomerId, Status = "approved",
            TotalAmount = 3999000m, Currency = "CNY", CreatedBy = 2,
            CreatedAt = m1.AddDays(-9), UpdatedAt = m1.AddDays(-7)     // 2d approval
        };
        // 示例客户5报价：审批积压（4天前提交，超2天SLA → overdue）
        var quoPendingJD = new CrmQuote
        {
            QuoteCode = "QUO-PENDING-001", InquiryId = inquiryJD.InquiryId,
            CustomerId = customerJD.CustomerId, Status = "pending_approval",
            TotalAmount = 1997500m, Currency = "CNY",
            ValidUntil = now.AddDays(10), ExpectedDelivery = now.AddDays(45),
            Terms = "款到发货，试销结算", OaApprovalId = 3, CreatedBy = 3,
            CreatedAt = now.AddDays(-4), UpdatedAt = now.AddDays(-4)   // 4d → overdue
        };
        db.Quotes.AddRange(quoH1, quoH2, quoH3, quoH4, quoH5, quoPendingJD);
        db.SaveChanges();

        // ── 历史合同（5 条，覆盖 OTD 趋势 5 个月）────────────────────────────────────
        // H1,H2,H4,H5 准时交付；H3 逾期 5 天 → 整体 OTD = 4/5 = 80%
        var conH1 = new CrmContract
        {
            ContractCode = "CON-HIST-001", QuoteId = quoH1.QuoteId,
            CustomerId = customerSuning.CustomerId,
            Title = "示例客户4 iPhone 15 Pro 春季采购合同",
            TotalAmount = 9998000m, Currency = "CNY",
            SignDate = m5.AddDays(-15), DeliveryDate = m5.AddDays(2),
            ActualDeliveryDate = m5,                                    // ON TIME（提前2天）
            Status = "completed", OaApprovalId = null,
            CreatedBy = 2, CreatedAt = m5.AddDays(-15), UpdatedAt = m5
        };
        var conH2 = new CrmContract
        {
            ContractCode = "CON-HIST-002", QuoteId = quoH2.QuoteId,
            CustomerId = customerHuawei.CustomerId,
            Title = "示例客户1手机维修配件年度采购合同",
            TotalAmount = 580000m, Currency = "CNY",
            SignDate = m4.AddDays(-10), DeliveryDate = m4.AddDays(3),
            ActualDeliveryDate = m4,                                    // ON TIME（提前3天）
            Status = "completed",
            CreatedBy = 2, CreatedAt = m4.AddDays(-10), UpdatedAt = m4
        };
        var conH3 = new CrmContract
        {
            ContractCode = "CON-HIST-003", QuoteId = quoH3.QuoteId,
            CustomerId = customerAlibaba.CustomerId,
            Title = "示例客户2数据中心服务器配件采购合同",
            TotalAmount = 1350000m, Currency = "CNY",
            SignDate = m3.AddDays(-12), DeliveryDate = m3,
            ActualDeliveryDate = m3.AddDays(5),                         // LATE（逾期5天）
            Status = "completed",
            CreatedBy = 3, CreatedAt = m3.AddDays(-12), UpdatedAt = m3.AddDays(5)
        };
        var conH4 = new CrmContract
        {
            ContractCode = "CON-HIST-004", QuoteId = quoH4.QuoteId,
            CustomerId = customerByteDance.CustomerId,
            Title = "示例客户3服务器硬件采购合同",
            TotalAmount = 720000m, Currency = "CNY",
            SignDate = m2.AddDays(-10), DeliveryDate = m2.AddDays(2),
            ActualDeliveryDate = m2.AddDays(-1),                        // ON TIME（提前1天）
            Status = "completed",
            CreatedBy = 3, CreatedAt = m2.AddDays(-10), UpdatedAt = m2.AddDays(-1)
        };
        var conH5 = new CrmContract
        {
            ContractCode = "CON-HIST-005", QuoteId = quoH5.QuoteId,
            CustomerId = customerSuning.CustomerId,
            Title = "示例客户4小米 14 Q1 批次采购合同",
            TotalAmount = 3999000m, Currency = "CNY",
            SignDate = m1.AddDays(-5), DeliveryDate = m1.AddDays(5),
            ActualDeliveryDate = m1,                                    // ON TIME（提前5天）
            Status = "shipped",
            CreatedBy = 2, CreatedAt = m1.AddDays(-5), UpdatedAt = m1
        };
        db.Contracts.AddRange(conH1, conH2, conH3, conH4, conH5);
        db.SaveChanges();

        // ── 历史回款（H1~H4 全额收讫，H5 已收90%，余款审批积压）──────────────────────
        db.Payments.AddRange(
            new CrmPayment
            {
                ContractId = conH1.ContractId, Amount = 9998000m,
                PaymentMethod = "银行转账", PaymentDate = m5.AddDays(10),
                Status = "confirmed", BankReference = "TXN-HIST-001",
                Remark = "全额收款", CreatedBy = 2, CreatedAt = m5.AddDays(10)
            },
            new CrmPayment
            {
                ContractId = conH2.ContractId, Amount = 580000m,
                PaymentMethod = "银行转账", PaymentDate = m4.AddDays(15),
                Status = "confirmed", BankReference = "TXN-HIST-002",
                Remark = "全额收款", CreatedBy = 2, CreatedAt = m4.AddDays(15)
            },
            new CrmPayment
            {
                ContractId = conH3.ContractId, Amount = 1350000m,
                PaymentMethod = "银行转账", PaymentDate = m3.AddDays(20),
                Status = "confirmed", BankReference = "TXN-HIST-003",
                Remark = "逾期交付后全额收款", CreatedBy = 3, CreatedAt = m3.AddDays(20)
            },
            new CrmPayment
            {
                ContractId = conH4.ContractId, Amount = 720000m,
                PaymentMethod = "银行转账", PaymentDate = m2.AddDays(10),
                Status = "confirmed", BankReference = "TXN-HIST-004",
                Remark = "全额收款", CreatedBy = 3, CreatedAt = m2.AddDays(10)
            },
            // H5：90% 已收款（9,000 台 × 3999 × 90%）
            new CrmPayment
            {
                ContractId = conH5.ContractId, Amount = 3599100m,
                PaymentMethod = "银行转账", PaymentDate = m1.AddDays(8),
                Status = "confirmed", BankReference = "TXN-HIST-005",
                Remark = "首付90%款项", CreatedBy = 2, CreatedAt = m1.AddDays(8)
            },
            // H5 余款（10%）：审批积压（4天前提交，超2天SLA → overdue）
            new CrmPayment
            {
                ContractId = conH5.ContractId, Amount = 399900m,
                PaymentMethod = "银行转账", Status = "pending_approval",
                Remark = "小米 14 余款收款申请，待财务审批", CreatedBy = 2,
                CreatedAt = now.AddDays(-4)
            }
        );
        db.SaveChanges();
    }

    // 服装客户 + 客户款号字典种子（幂等）
    // 数据来源：22春夏 排程表中真实出现的核心服装客户(按出现频次取 Top 15)
    private static void SeedGarmentCustomers(CrmDbContext db)
    {
        if (db.Customers.Any(c => c.CustomerCode == "CUS-GARM-001")) return;

        var now = DateTime.UtcNow;

        // 数据格式: (Code, Name, Level, Address)
        var data = new (string code, string name, string level, string addr)[]
        {
            ("CUS-GARM-001", "服装客户01",     "A", "示例省示例市示例区"),
            ("CUS-GARM-002", "服装客户02",   "A", "示例省示例市示例区"),
            ("CUS-GARM-003", "服装客户03",       "A", "示例省示例市示例区"),
            ("CUS-GARM-004", "服装客户04",     "B", "示例省示例市示例区"),
            ("CUS-GARM-005", "服装客户05",       "A", "示例省示例市示例区"),
            ("CUS-GARM-006", "服装客户06",     "A", "示例省示例市示例区"),
            ("CUS-GARM-007", "服装客户07",       "A", "示例省示例市示例区"),
            ("CUS-GARM-008", "服装客户08",     "A", "示例省示例市示例区"),
            ("CUS-GARM-009", "服装客户09",     "B", "示例省示例市示例区"),
            ("CUS-GARM-010", "服装客户10",     "B", "示例省示例市示例区"),
            ("CUS-GARM-011", "服装客户11",     "B", "示例省示例市示例区"),
            ("CUS-GARM-012", "服装客户12",   "B", "示例省示例市示例区"),
            ("CUS-GARM-013", "服装客户13",     "A", "示例省示例市示例区"),
            ("CUS-GARM-014", "服装客户14",       "B", "示例省示例市示例区"),
            ("CUS-GARM-015", "服装客户15",     "C", "示例省示例市示例区"),
            ("CUS-GARM-016", "服装客户16",       "C", "示例省示例市示例区"),
            ("CUS-GARM-017", "服装客户17",   "C", "示例省示例市示例区"),
            ("CUS-GARM-018", "服装客户18",     "B", "示例省示例市示例区"),
        };

        foreach (var d in data)
        {
            db.Customers.Add(new CrmCustomer
            {
                CustomerCode = d.code,
                CustomerName = d.name,
                IndustryType = "服装",
                Level = d.level,
                Status = "active",
                Address = d.addr,
                Remark = $"22春夏 排程客户",
                CreatedBy = 1,
                CreatedAt = now.AddDays(-180),
                UpdatedAt = now.AddDays(-30),
            });
        }
        db.SaveChanges();

        // 客户款号字典：用真实 Excel 出现的客户款号种子
        // (CustomerCode, CustomerOrderNo, StyleCodeSnapshot)
        var styleData = new (string custCode, string orderNo, string styleCode)[]
        {
            ("CUS-GARM-001", "98071",    "LB5210100龟背绣花"),
            ("CUS-GARM-001", "98072",    "FB5200100不绣不印"),
            ("CUS-GARM-001", "98221",    "LA5210100"),
            ("CUS-GARM-002", "96225",    "LA5400200上领面印花"),
            ("CUS-GARM-002", "96321",    "LA5500121前幅绣花"),
            ("CUS-GARM-002", "98232",    "LA2400121前幅绣花"),
            ("CUS-GARM-003", "98090",    "LC0000204不绣不印"),
            ("CUS-GARM-003", "98096",    "LC6200000不绣不印"),
            ("CUS-GARM-004", "CC1557",   "LA0000204不绣不印"),
            ("CUS-GARM-004", "CC1685",   "LB6200000不绣不印"),
            ("CUS-GARM-004", "CC1717",   "LA2200000不绣不印"),
            ("CUS-GARM-005", "97797加2", "LA9B00204不绣不印"),
            ("CUS-GARM-005", "98167",    "LB5500200前幅绣花"),
            ("CUS-GARM-006", "98062",    "LA0030000前幅绣花"),
            ("CUS-GARM-006", "98064",    "LA2200000不绣不印"),
            ("CUS-GARM-007", "98114",    "LA6500300前幅绣花"),
            ("CUS-GARM-008", "98229",    "LA6200321前幅绣花"),
            ("CUS-GARM-009", "98282",    "LA2400200前幅绣花"),
        };

        var custIdByCode = db.Customers
            .Where(c => c.CustomerCode.StartsWith("CUS-GARM-"))
            .ToDictionary(c => c.CustomerCode, c => c.CustomerId);

        foreach (var s in styleData)
        {
            if (!custIdByCode.TryGetValue(s.custCode, out var custId)) continue;
            db.CustomerStyles.Add(new CrmCustomerStyle
            {
                CustomerId = custId,
                CustomerOrderNo = s.orderNo,
                PlmProductId = null,  // PLM 端补完后由 A3 任务回填脚本关联
                StyleCodeSnapshot = s.styleCode,
                Season = "22春夏",
                CreatedAt = now.AddDays(-90),
            });
        }
        db.SaveChanges();
    }


    /// <summary>
    /// 业务员李四名下三笔真实业务（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）。
    /// ①郭志业定制盲盒合同(500只/定金3万/27-01-21出库) ②林美轩儿童玩具定制询盘 ③李百诚月度订购两款童趣SKU+每月23日缺货提醒。
    /// 幂等：客户按 CustomerCode、联系人按 CustomerId+Name、合同按 ContractCode、询盘按 InquiryCode、提醒按 ReminderCode 判定。
    /// 全部归属李四（AssignedTo/CreatedBy=DemoCompanyProfile.SalesRepLiSiUserId=3）。
    /// </summary>
    public static void SeedLiSiBusiness(CrmDbContext db)
    {
        var now = DateTime.UtcNow;
        const long rep = DemoCompanyProfile.SalesRepLiSiUserId;
        var repName = DemoCompanyProfile.SalesRepLiSiName;
        var added = false;

        // ── 三个客户 + 主联系人 ──────────────────────────────────
        var customerIds = new Dictionary<string, long>();
        foreach (var (code, name, source, contact, phone, type) in DemoCompanyProfile.LiSiCustomers)
        {
            var customer = db.Customers.FirstOrDefault(c => c.CustomerCode == code);
            if (customer == null)
            {
                var model = source == DemoCompanyProfile.LeadSources.WechatPrivate
                    ? DemoCompanyProfile.CustomerBusinessModels.Custom
                    : source == DemoCompanyProfile.LeadSources.Alibaba1688
                        ? DemoCompanyProfile.CustomerBusinessModels.Bulk
                        : DemoCompanyProfile.CustomerBusinessModels.Franchise;
                customer = new CrmCustomer
                {
                    CustomerCode = code,
                    CustomerName = name,
                    CustomerType = type,
                    SourceChannel = source,
                    BusinessModel = model,
                    IndustryType = "潮玩零售",
                    Level = "A",
                    Status = "active",
                    Remark = $"李四名下客户·来源{DemoCompanyProfile.LeadSources.Normalize(source)}",
                    CreatedBy = rep,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Customers.Add(customer);
                db.SaveChanges();
                added = true;
            }
            customerIds[code] = customer.CustomerId;

            if (!db.Contacts.Any(x => x.CustomerId == customer.CustomerId && x.Name == contact))
            {
                db.Contacts.Add(new CrmContact
                {
                    CustomerId = customer.CustomerId,
                    Name = contact,
                    Phone = phone,
                    Title = "采购负责人",
                    IsPrimary = true,
                    Remark = $"{name}·采购对接人",
                    CreatedAt = now,
                });
                added = true;
            }
        }
        if (added) { db.SaveChanges(); added = false; }


        // ── 业务①：郭志业定制盲盒合同 + 定金 ──────────────────────
        var spec = new DemoCompanyProfile.CustomOrderSpec();
        var contractCode = DemoCompanyProfile.BizDocs.CustomContractCode;
        if (!db.Contracts.Any(c => c.ContractCode == contractCode))
        {
            long? productId = DemoCompanyProfile.ProductIdFor(spec.SkuCode);
            var prod = DemoCompanyProfile.RequireProduct(spec.SkuCode);
            var amount = prod.Price * spec.Quantity;
            var quoteId1 = EnsureQuoteFor(db, customerIds[spec.CustomerCode], "INQ-LS-C1", "QUO-LS-C1", "鸣潮联名盲盒定制报价", amount, rep, repName, now);
            var contract = new CrmContract
            {
                ContractCode = contractCode,
                QuoteId = quoteId1,
                CustomerId = customerIds[spec.CustomerCode],
                Title = $"鸣潮·凡人联名盲盒定制 {spec.Quantity} 只",
                TotalAmount = amount,
                Currency = "CNY",
                DeliveryDate = DateTime.Parse(spec.DeliveryDate),
                Status = "confirmed",
                CustomerOrderNo = spec.SkuCode,
                Remark = spec.Remark,
                CreatedBy = rep,
                CreatedAt = now,
                UpdatedAt = now,
            };
            contract.Items.Add(new CrmContractItem
            {
                PlmProductId = productId,
                ProductName = prod.ProductName,
                Quantity = spec.Quantity,
                Unit = "只",
                UnitPrice = prod.Price,
                Amount = amount,
            });
            db.Contracts.Add(contract);
            db.SaveChanges();

            var depositCode = DemoCompanyProfile.BizDocs.DepositCode;
            if (!db.Payments.Any(x => x.BankReference == depositCode))
            {
                db.Payments.Add(new CrmPayment
                {
                    ContractId = contract.ContractId,
                    Amount = spec.DepositAmount,
                    PaymentMethod = "bank_transfer",
                    PaymentType = DemoCompanyProfile.PaymentTypes.Deposit,
                    PaymentDate = now.AddDays(-3),
                    Status = "received",
                    BankReference = depositCode,
                    Remark = $"定制盲盒定金（合同 {contractCode}）",
                    CreatedBy = rep,
                });
            }
            added = true;
        }

        // ── 业务②：林美轩儿童玩具定制询盘 ────────────────────────
        var inq = new DemoCompanyProfile.InquirySpec();
        var inquiryCode = DemoCompanyProfile.BizDocs.InquiryCode;
        if (!db.Inquiries.Any(i => i.InquiryCode == inquiryCode))
        {
            var inquiry = new CrmInquiry
            {
                InquiryCode = inquiryCode,
                CustomerId = customerIds[inq.CustomerCode],
                Title = inq.Title,
                Description = inq.Description,
                Status = "open",
                AssignedTo = rep,
                AssignedToName = repName,
                CreatedBy = rep,
                CreatedAt = now,
                UpdatedAt = now,
            };
            inquiry.Items.Add(new CrmInquiryItem
            {
                ProductName = inq.ProductName,
                Quantity = inq.Quantity,
                Unit = "只",
                Remark = "客户询问批量定制能力与报价",
            });
            db.Inquiries.Add(inquiry);
            added = true;
        }

        // ── 业务③：李百诚月度框架合同 + 两条缺货提醒 ──────────────
        var sub = new DemoCompanyProfile.SubscriptionSpec();
        var subCode = DemoCompanyProfile.BizDocs.SubscriptionContractCode;
        if (!db.Contracts.Any(c => c.ContractCode == subCode))
        {
            var quoteId3 = EnsureQuoteFor(db, customerIds[sub.CustomerCode], "INQ-LS-C3", "QUO-LS-C3", "童趣系列月度订购框架报价", 0m, rep, repName, now);
            var contract = new CrmContract
            {
                ContractCode = subCode,
                QuoteId = quoteId3,
                CustomerId = customerIds[sub.CustomerCode],
                Title = "童趣系列月度按需订购框架",
                TotalAmount = 0m, // 按需订购，逐月确认
                Currency = "CNY",
                Status = "active",
                Remark = "每月按需订购；每月23日前主动询问缺货（见跟进提醒）",
                CreatedBy = rep,
                CreatedAt = now,
                UpdatedAt = now,
            };
            foreach (var sku in DemoCompanyProfile.MonthlyOrderSkus)
            {
                var prod = DemoCompanyProfile.RequireProduct(sku);
                contract.Items.Add(new CrmContractItem
                {
                    PlmProductId = DemoCompanyProfile.ProductIdFor(sku),
                    ProductName = prod.ProductName,
                    Quantity = 0m, // 按需，月度确认数量
                    Unit = "只",
                    UnitPrice = prod.Price,
                    Amount = 0m,
                });
            }
            db.Contracts.Add(contract);
            added = true;
        }
        if (added) { db.SaveChanges(); added = false; }

        // ── 两条周期性跟进提醒（每月23日问缺货）───────────────────
        for (var i = 0; i < DemoCompanyProfile.MonthlyOrderSkus.Length; i++)
        {
            var sku = DemoCompanyProfile.MonthlyOrderSkus[i];
            var code = $"RM-LS-{i + 1:000}";
            if (db.FollowUpReminders.Any(r => r.ReminderCode == code)) continue;
            db.FollowUpReminders.Add(new CrmFollowUpReminder
            {
                ReminderCode = code,
                CustomerId = customerIds[sub.CustomerCode],
                SkuCode = sku,
                DayOfMonth = DemoCompanyProfile.RestockReminderDayOfMonth,
                Action = DemoCompanyProfile.RestockReminderAction,
                AssignedTo = rep,
                AssignedToName = repName,
                Status = "active",
                Remark = $"童趣系列 {sku} 月度补货跟进",
                CreatedBy = rep,
                CreatedAt = now,
                UpdatedAt = now,
            });
            added = true;
        }

        if (added) db.SaveChanges();
        Console.WriteLine("[CrmDbSeeder] 李四三笔业务种子完成（幂等）");
    }

    /// <summary>
    /// 回款类型自愈（YE-31）：旧库存量回款只有金额与备注，按业务键/备注回填 PaymentType：
    /// 定金（备注含「定金」或 BankReference=SK-LS-001）→ deposit；
    /// 首付/尾款/余款（进度款）→ balance；其余空值 → full。幂等，不覆盖已明确设置的值。
    /// </summary>
    public static void BackfillPaymentTypes(CrmDbContext db)
    {
        var changed = false;
        var depositRef = DemoCompanyProfile.BizDocs.DepositCode;
        foreach (var p in db.Payments.ToList())
        {
            var current = p.PaymentType;
            var remark = p.Remark ?? string.Empty;
            string target;
            if (p.BankReference == depositRef || remark.Contains("定金"))
                target = DemoCompanyProfile.PaymentTypes.Deposit;
            else if (remark.Contains("首付") || remark.Contains("尾款") || remark.Contains("余款"))
                target = DemoCompanyProfile.PaymentTypes.Balance;
            else
                target = string.IsNullOrWhiteSpace(current)
                    ? DemoCompanyProfile.PaymentTypes.Full
                    : DemoCompanyProfile.PaymentTypes.Normalize(current);
            if (string.Equals(current, target, StringComparison.Ordinal)) continue;
            p.PaymentType = target;
            changed = true;
        }
        if (changed) db.SaveChanges();
    }

    /// <summary>为合同建立配套 Inquiry→Quote 链（外键完整）；幂等，按 QuoteCode 判定。</summary>
    private static long EnsureQuoteFor(CrmDbContext db, long customerId, string inquiryCode, string quoteCode, string title, decimal amount, long rep, string repName, DateTime now)
    {
        var existing = db.Quotes.FirstOrDefault(q => q.QuoteCode == quoteCode);
        if (existing != null) return existing.QuoteId;

        long inquiryId;
        var inquiry = db.Inquiries.FirstOrDefault(i => i.InquiryCode == inquiryCode);
        if (inquiry == null)
        {
            inquiry = new CrmInquiry
            {
                InquiryCode = inquiryCode,
                CustomerId = customerId,
                Title = title,
                Description = $"{title}（业务配套内部询盘）",
                Status = "converted",
                AssignedTo = rep,
                AssignedToName = repName,
                CreatedBy = rep,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Inquiries.Add(inquiry);
            db.SaveChanges();
        }
        inquiryId = inquiry.InquiryId;

        var quote = new CrmQuote
        {
            QuoteCode = quoteCode,
            InquiryId = inquiryId,
            CustomerId = customerId,
            Status = "accepted",
            TotalAmount = amount,
            Currency = "CNY",
            Remark = $"{title}（业务配套报价）",
            CreatedBy = rep,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Quotes.Add(quote);
        db.SaveChanges();
        return quote.QuoteId;
    }

}

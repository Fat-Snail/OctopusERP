using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// 存量库迁移冒烟：模拟旧版 crm_quote 表（无新列），验证 EnsureQuoteSchema
/// 幂等补齐列/表并迁移状态，不覆盖已迁移数据。
/// </summary>
public class QuoteMigrationSmokeTests
{
    [Fact]
    public void EnsureQuoteSchema_MigratesLegacyDatabase()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        Exec(conn, @"
CREATE TABLE crm_quote (
  QuoteId INTEGER PRIMARY KEY AUTOINCREMENT,
  QuoteCode TEXT NOT NULL,
  InquiryId INTEGER NOT NULL,
  CustomerId INTEGER NOT NULL,
  Status TEXT NOT NULL DEFAULT 'draft',
  TotalAmount TEXT NOT NULL DEFAULT '0',
  Currency TEXT NOT NULL DEFAULT 'CNY',
  ValidUntil TEXT NULL, ExpectedDelivery TEXT NULL, Terms TEXT NULL, Remark TEXT NULL,
  OaApprovalId INTEGER NULL, CreatedBy INTEGER NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
);
CREATE TABLE crm_quote_item (
  ItemId INTEGER PRIMARY KEY AUTOINCREMENT, QuoteId INTEGER NOT NULL,
  PlmProductId INTEGER NULL, ProductName TEXT NOT NULL, Spec TEXT NULL, Quantity TEXT NOT NULL,
  Unit TEXT NULL, UnitPrice TEXT NOT NULL, Amount TEXT NOT NULL, Remark TEXT NULL
);
CREATE TABLE crm_contract_item (
  ItemId INTEGER PRIMARY KEY AUTOINCREMENT, ContractId INTEGER NOT NULL,
  PlmProductId INTEGER NULL, ProductName TEXT NOT NULL, Quantity TEXT NOT NULL,
  Unit TEXT NULL, UnitPrice TEXT NOT NULL, Amount TEXT NOT NULL
);
INSERT INTO crm_quote (QuoteCode, InquiryId, CustomerId, Status, TotalAmount, CreatedBy, CreatedAt, UpdatedAt)
VALUES ('QUO-LEGACY-001', 1, 1, 'approved', '100', 1, '2026-01-01', '2026-01-01');
INSERT INTO crm_quote (QuoteCode, InquiryId, CustomerId, Status, TotalAmount, CreatedBy, CreatedAt, UpdatedAt)
VALUES ('QUO-LEGACY-002', 1, 1, 'pending_approval', '200', 1, '2026-01-02', '2026-01-02');
INSERT INTO crm_quote (QuoteCode, InquiryId, CustomerId, Status, TotalAmount, CreatedBy, CreatedAt, UpdatedAt)
VALUES ('QUO-LEGACY-003', 1, 1, 'accepted', '300', 1, '2026-01-03', '2026-01-03');
INSERT INTO crm_quote (QuoteCode, InquiryId, CustomerId, Status, TotalAmount, CreatedBy, CreatedAt, UpdatedAt)
VALUES ('QUO-LEGACY-004', 1, 1, 'submitted', '400', 1, '2026-01-04', '2026-01-04');
INSERT INTO crm_quote_item (QuoteId, ProductName, Quantity, UnitPrice, Amount)
VALUES (1, '旧商品', 2, '50', '100');
");

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(conn).Options;
        using var db = new CrmDbContext(options);

        // 第一次执行：补列 + 建表 + 迁移
        CrmDbSeeder.EnsureQuoteSchema(db);
        // 第二次执行：幂等，不应抛异常
        CrmDbSeeder.EnsureQuoteSchema(db);

        var rows = Query(conn, "SELECT QuoteId, QuoteCode, Status, ApprovalStatus, RootQuoteId, RevisionNo FROM crm_quote ORDER BY QuoteId");
        rows.Should().HaveCount(4);
        rows[0]["Status"].Should().Be("active");
        rows[0]["ApprovalStatus"].Should().Be("approved");
        rows[0]["RootQuoteId"].Should().Be(rows[0]["QuoteId"]);
        rows[1]["Status"].Should().Be("draft");
        rows[1]["ApprovalStatus"].Should().Be("pending");
        rows[2]["Status"].Should().Be("closed");
        rows[2]["ApprovalStatus"].Should().Be("approved");
        rows[3]["Status"].Should().Be("draft");
        rows[3]["ApprovalStatus"].Should().Be("pending");

        var item = Query(conn, "SELECT ListPrice, PriceSource FROM crm_quote_item")[0];
        item["ListPrice"].Should().Be("50");
        item["PriceSource"].Should().Be("manual");

        TableExists(conn, "crm_price_list").Should().BeTrue();
        TableExists(conn, "crm_quote_status_log").Should().BeTrue();
        TableExists(conn, "crm_price_unlock_log").Should().BeTrue();
        ColumnExists(conn, "crm_contract_item", "PriceLocked").Should().BeTrue();
    }

    [Fact]
    public void SeedQuotePricingRules_AfterEnsureQuoteSchema_UsesPriceListIdAndBackfillsVersion()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(conn).Options;
        using var db = new CrmDbContext(options);

        CrmDbSeeder.EnsureQuoteSchema(db);

        // 模拟上次启动失败后的残留：PL-DEFAULT 已落库，但版本快照未写入
        Exec(conn, @"
INSERT INTO crm_price_list (Code, Name, Currency, CustomerType, CustomerLevel, SourceChannel, BusinessModel, Priority, EffectiveFrom, EffectiveTo, Status, CurrentVersion, CreatedBy, CreatedAt, UpdatedAt)
VALUES ('PL-DEFAULT', '标准价目表', 'CNY', NULL, NULL, NULL, NULL, 0, '2026-01-01', NULL, 'active', 1, 1, '2026-01-01', '2026-01-01');
");

        // 修复前这里会报：table crm_price_list_version has no column named CrmPriceListPriceListId
        CrmDbSeeder.SeedQuotePricingRules(db);

        db.Model.FindEntityType(typeof(CrmPriceListVersion))!
            .GetForeignKeys().Single().Properties.Single().Name.Should().Be("PriceListId");
        db.Model.FindEntityType(typeof(CrmPriceListItem))!
            .GetForeignKeys().Single().Properties.Single().Name.Should().Be("PriceListId");

        var versions = Query(conn, "SELECT PriceListId, VersionNo FROM crm_price_list_version ORDER BY VersionId");
        versions.Should().HaveCount(2);
        versions.Should().OnlyContain(v => Convert.ToInt64(v["PriceListId"]) > 0);
        ColumnExists(conn, "crm_price_list_version", "CrmPriceListPriceListId").Should().BeFalse();
        ColumnExists(conn, "crm_price_list_item", "CrmPriceListPriceListId").Should().BeFalse();
    }

    [Fact]
    public void EnsureQuoteDemoItems_BackfillsItemsFromContract()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(conn).Options;
        using var db = new CrmDbContext(options);
        db.Database.EnsureCreated();

        var now = new DateTime(2026, 12, 19);
        db.Customers.Add(new CrmCustomer
        {
            CustomerCode = "CUS-LS-001", CustomerName = "郭志业", CustomerType = "customer",
            Level = "A", Status = "active", CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
        });
        db.Inquiries.Add(new CrmInquiry
        {
            InquiryCode = "INQ-LS-C1", CustomerId = 1, Title = "定制报价询盘",
            Status = "converted", AssignedTo = 1, CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
        });
        db.SaveChanges();

        var quote = new CrmQuote
        {
            QuoteCode = "QUO-LS-C1", InquiryId = 1, CustomerId = 1, Status = "closed",
            TotalAmount = 34000m, Currency = "CNY", CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
        };
        db.Quotes.Add(quote);
        db.SaveChanges();

        var contract = new CrmContract
        {
            ContractCode = "HT-LS-001", QuoteId = quote.QuoteId, CustomerId = 1,
            TotalAmount = 34000m, Currency = "CNY", Status = "confirmed",
            CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
        };
        contract.Items.Add(new CrmContractItem
        {
            PlmProductId = 9001, ProductName = "鸣潮·凡人联名盲盒",
            Quantity = 500m, Unit = "只", UnitPrice = 68m, Amount = 34000m,
        });
        db.Contracts.Add(contract);
        db.SaveChanges();

        CrmDbSeeder.EnsureQuoteDemoItems(db);

        var item = db.QuoteItems.Single();
        item.QuoteId.Should().Be(quote.QuoteId);
        item.SkuCode.Should().Be("MC-FRXX-LM-054-A");
        item.UnitPrice.Should().Be(68m);
        item.CostPrice.Should().Be(28m);
        item.Amount.Should().Be(34000m);
        db.QuoteItems.Count().Should().Be(1);
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static List<Dictionary<string, object>> Query(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var result = new List<Dictionary<string, object>>();
        while (reader.Read())
        {
            var row = new Dictionary<string, object>();
            for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.GetValue(i);
            result.Add(row);
        }
        return result;
    }

    private static bool TableExists(SqliteConnection conn, string table) =>
        Convert.ToInt64(Scalar(conn, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='" + table + "'")) > 0;

    private static bool ColumnExists(SqliteConnection conn, string table, string col)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA table_info(" + table + ")";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            if (reader["name"]?.ToString() == col) return true;
        return false;
    }

    private static object Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()!;
    }
}

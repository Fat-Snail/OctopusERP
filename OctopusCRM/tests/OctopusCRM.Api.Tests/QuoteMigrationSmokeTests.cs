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
        rows.Should().HaveCount(2);
        rows[0]["Status"].Should().Be("active");
        rows[0]["ApprovalStatus"].Should().Be("approved");
        rows[0]["RootQuoteId"].Should().Be(rows[0]["QuoteId"]);
        rows[1]["Status"].Should().Be("draft");
        rows[1]["ApprovalStatus"].Should().Be("pending");

        var item = Query(conn, "SELECT ListPrice, PriceSource FROM crm_quote_item")[0];
        item["ListPrice"].Should().Be("50");
        item["PriceSource"].Should().Be("manual");

        TableExists(conn, "crm_price_list").Should().BeTrue();
        TableExists(conn, "crm_quote_status_log").Should().BeTrue();
        TableExists(conn, "crm_price_unlock_log").Should().BeTrue();
        ColumnExists(conn, "crm_contract_item", "PriceLocked").Should().BeTrue();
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

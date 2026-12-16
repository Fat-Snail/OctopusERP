using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// 存量库自愈校验：真实 octopus_fin.db 升级路径。
/// FIN 用 EnsureCreated，它只在库不存在时建表——旧库既不会加列也不会建新表，
/// 因此必须显式自愈；这里用「手工建的旧版表」模拟升级前的库。
/// </summary>
public class LegacyDbSelfHealTests
{
    private static SqliteConnection LegacyDb()
    {
        var conn = new SqliteConnection($"Data Source=fin_legacy_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        using var cmd = conn.CreateCommand();
        // 旧版 fin_voucher_entry：只有利润中心维度，没有业务维度列；成本/角色表不存在
        cmd.CommandText = @"
CREATE TABLE fin_voucher_entry (
    EntryId INTEGER PRIMARY KEY AUTOINCREMENT,
    VoucherId INTEGER NOT NULL,
    LineOrder INTEGER NOT NULL,
    AccountId INTEGER NOT NULL,
    AccountCode TEXT NOT NULL,
    AccountName TEXT NOT NULL,
    Summary TEXT NOT NULL,
    DebitAmount TEXT NOT NULL,
    CreditAmount TEXT NOT NULL,
    Currency TEXT NOT NULL,
    ProfitCenterId INTEGER NULL
);";
        cmd.ExecuteNonQuery();
        return conn;
    }

    private static List<string> ColumnsOf(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info('{table}')";
        using var reader = cmd.ExecuteReader();
        var cols = new List<string>();
        while (reader.Read()) cols.Add(reader.GetString(1));
        return cols;
    }

    private static bool TableExists(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name=@n LIMIT 1";
        var p = cmd.CreateParameter();
        p.ParameterName = "@n";
        p.Value = table;
        cmd.Parameters.Add(p);
        return cmd.ExecuteScalar() != null;
    }

    [Fact]
    public void LegacyDb_GetsDimensionColumnsAndCostTables()
    {
        using var conn = LegacyDb();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        using var db = new FinDbContext(opt);

        // 升级前：缺 5 个维度列、缺 4 张新表
        ColumnsOf(conn, "fin_voucher_entry").Should().NotContain("CustomerId");
        TableExists(conn, "fin_cost_object").Should().BeFalse();

        FinDbSeeder.EnsureTablesExist(db);
        FinDbSeeder.EnsureCompatibleSchema(db);

        // 升级后：维度列补齐
        var cols = ColumnsOf(conn, "fin_voucher_entry");
        cols.Should().Contain("CustomerId");
        cols.Should().Contain("SalesRepId");
        cols.Should().Contain("ProductId");
        cols.Should().Contain("ChannelId");
        cols.Should().Contain("ContractId");
        // 原有列不受影响
        cols.Should().Contain("ProfitCenterId");
        cols.Should().Contain("DebitAmount");

        // 新表补齐
        TableExists(conn, "fin_cost_object").Should().BeTrue();
        TableExists(conn, "fin_product_cost").Should().BeTrue();
        TableExists(conn, "fin_cost_component").Should().BeTrue();
        TableExists(conn, "fin_user_role").Should().BeTrue();
    }

    [Fact]
    public void SelfHeal_IsIdempotent_OnAlreadyUpgradedDb()
    {
        using var conn = LegacyDb();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        using var db = new FinDbContext(opt);

        FinDbSeeder.EnsureTablesExist(db);
        FinDbSeeder.EnsureCompatibleSchema(db);
        var colsAfterFirst = ColumnsOf(conn, "fin_voucher_entry");

        // 重复执行不应报错、不应重复加列
        FinDbSeeder.EnsureTablesExist(db);
        FinDbSeeder.EnsureCompatibleSchema(db);

        ColumnsOf(conn, "fin_voucher_entry").Should().BeEquivalentTo(colsAfterFirst);
        TableExists(conn, "fin_cost_object").Should().BeTrue();
    }

    [Fact]
    public void SelfHeal_OnFreshDb_DoesNotThrow()
    {
        // 全新库走 EnsureCreated，自愈应安全跳过（无旧表可补）
        using var conn = new SqliteConnection($"Data Source=fin_fresh_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        using var db = new FinDbContext(opt);
        db.Database.EnsureCreated();

        FinDbSeeder.EnsureTablesExist(db);
        FinDbSeeder.EnsureCompatibleSchema(db);

        TableExists(conn, "fin_cost_object").Should().BeTrue();
        ColumnsOf(conn, "fin_voucher_entry").Should().Contain("SalesRepId");
    }
}

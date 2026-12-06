using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusRetail.Api.Persistence;

namespace OctopusRetail.Api.Tests;

/// <summary>
/// 验证 RetailDbSeeder 的「缺表自愈」：模拟旧库（只有基础表、缺 retail_mall_*），
/// 启动 Seeder 后应幂等补建商城两张表，且 EF 能正常读写（含 decimal 列类型）。
/// </summary>
public class MallSchemaSelfHealTests
{
    private static (RetailDbContext Db, SqliteConnection Conn) Build()
    {
        var conn = new SqliteConnection($"Data Source=retail_heal_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<RetailDbContext>().UseSqlite(conn).Options;
        var db = new RetailDbContext(opt, TestTenantContext.For(null));
        db.Database.EnsureCreated();   // 造出完整 schema（含 mall 表）
        return (db, conn);
    }

    private static bool TableExists(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
        using var r = cmd.ExecuteReader();
        return r.Read();
    }

    private static void Drop(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DROP TABLE IF EXISTS \"{table}\"";
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Seed_RecreatesMissingMallTables_Idempotently()
    {
        var (db, conn) = Build();
        using var _ = conn;

        // 模拟旧库：mall 表不存在
        Drop(conn, "retail_mall_stock");
        Drop(conn, "retail_mall_product");
        TableExists(conn, "retail_mall_product").Should().BeFalse();

        RetailDbSeeder.Seed(db);   // EnsureSchemaUpToDate 应补建缺失表

        TableExists(conn, "retail_mall_product").Should().BeTrue();
        TableExists(conn, "retail_mall_stock").Should().BeTrue();
        // 种子演示商品已落库，且 decimal 列可被 EF 正确读出
        var product = db.MallProducts.IgnoreQueryFilters().Single();
        product.Price.Should().Be(99m);
        db.MallStocks.IgnoreQueryFilters().Single().AvailableQty.Should().Be(50m);

        // 再跑一次应幂等（不报「表已存在」、不重复种子）
        RetailDbSeeder.Seed(db);
        db.MallProducts.IgnoreQueryFilters().Count().Should().Be(1);
    }
}
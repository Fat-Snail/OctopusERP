using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Tests;

/// <summary>齐套 BOM 查询：产品编码命中 / BOM 组件反查（导入商品）/ 无 BOM 返回 Found=false。</summary>
public class KittingBomQueryServiceTests
{
    private static SqliteConnection NewSeededDb(out MesDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<MesDbContext>().UseSqlite(conn).Options;
        db = new MesDbContext(options);
        db.Database.EnsureCreated();
        MesDbSeeder.Seed(db);
        return conn;
    }

    [Fact]
    public async Task Query_ByProductCode_ReturnsBomLines()
    {
        using var conn = NewSeededDb(out var db);
        db.Products.Add(new MesProduct { ProductId = 20020, ProductCode = "SP-KB-900", ProductName = "机械键盘" });
        db.Boms.Add(new MesBom { BomId = 90020, ProductId = 20020, BomCode = "BOM-SP-KB-900", Version = "1.0", Status = "active" });
        db.BomItems.Add(new MesBomItem { BomItemId = 90201, BomId = 90020, LineNo = 1, MaterialCode = "MAT-KB-PCB", MaterialName = "主控板", Quantity = 1 });
        db.SaveChanges();

        var result = await new KittingBomQueryService(db).QueryAsync("SP-KB-900");
        result.Found.Should().BeTrue();
        result.BomCode.Should().Be("BOM-SP-KB-900");
        result.Lines.Should().ContainSingle(l => l.MaterialCode == "MAT-KB-PCB" && l.Quantity == 1m);
    }

    [Fact]
    public async Task Query_ImportedSku_ViaBomComponent_ReturnsBom()
    {
        using var conn = NewSeededDb(out var db);
        db.Products.Add(new MesProduct { ProductId = 20016, ProductCode = "SP-TL-604", ProductName = "20V 无刷锂电冲击钻套装" });
        db.Boms.Add(new MesBom { BomId = 90016, ProductId = 20016, BomCode = "BOM-SP-TL-604", Version = "1.0", Status = "active" });
        db.BomItems.AddRange(
            new MesBomItem { BomItemId = 90161, BomId = 90016, LineNo = 1, MaterialCode = "SP-TL-604-1BAT", MaterialName = "单电版", Quantity = 1 },
            new MesBomItem { BomItemId = 90162, BomId = 90016, LineNo = 2, MaterialCode = "SP-TL-604-2BAT", MaterialName = "双电版", Quantity = 1 });
        db.SaveChanges();

        var result = await new KittingBomQueryService(db).QueryAsync("SP-TL-604-1BAT");
        result.Found.Should().BeTrue();
        result.BomCode.Should().Be("BOM-SP-TL-604");
        result.Lines.Should().HaveCount(2);
        result.Lines.Should().Contain(l => l.MaterialCode == "SP-TL-604-2BAT" && l.Quantity == 1m);
    }

    [Fact]
    public async Task Query_UnknownSku_ReturnsNotFound()
    {
        using var conn = NewSeededDb(out var db);
        var result = await new KittingBomQueryService(db).QueryAsync("NO-SUCH-SKU");
        result.Found.Should().BeFalse();
        result.Lines.Should().BeEmpty();
    }
}

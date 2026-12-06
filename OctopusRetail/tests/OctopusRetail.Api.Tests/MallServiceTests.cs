using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusRetail.Api.Dtos;
using OctopusRetail.Api.Persistence;
using OctopusRetail.Api.Services;
using System.Net;
using System.Security.Claims;
using System.Text;

namespace OctopusRetail.Api.Tests;

/// <summary>MallService 单元测试：内存 SQLite + 解析租户 + 假 PLM/WMS HTTP。</summary>
public class MallServiceTests
{
    private sealed record Call(string Method, string Path, string? Body);

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Call> Calls { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            Calls.Add(new Call(req.Method.Method, req.RequestUri!.AbsolutePath, body));
            return responder(req);
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler) { Timeout = TimeSpan.FromSeconds(5) };
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage PlmOk() => Json(
        """{"code":200,"msg":"ok","data":[{"productId":5,"productName":"测试品","mainImage":"http://img/x.png","description":"演示描述","skus":[{"skuId":7,"skuCode":"S7","price":10,"costPrice":6}]}]}""");

    private static HttpResponseMessage WmsRows() => Json(
        """{"code":200,"msg":"ok","data":[{"inventoryId":11,"productCode":"S7","quantity":100,"lockedQuantity":0,"availableQuantity":100,"warehouseId":1}]}""");

    private static HttpResponseMessage FreezeOk() => Json(
        """{"code":200,"msg":"ok","data":{"inventoryId":11,"productCode":"S7","quantity":100,"lockedQuantity":30,"availableQuantity":70,"warehouseId":1}}""");

    private static (MallService Svc, RetailDbContext Db, SqliteConnection Conn, RecordingHandler? Handler) Build(
        string tenantId, Func<HttpRequestMessage, HttpResponseMessage>? responder = null)
    {
        var conn = new SqliteConnection($"Data Source=retail_mall_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<RetailDbContext>().UseSqlite(conn).Options;
        var tenant = TestTenantContext.For(tenantId);
        var db = new RetailDbContext(opt, tenant);
        db.Database.EnsureCreated();

        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "kc-test") }, "test")),
            },
        };
        var currentUser = new CurrentUser(accessor);

        PlmClient plm = null!;
        WmsClient wms = null!;
        RecordingHandler? handler = null;
        if (responder != null)
        {
            handler = new RecordingHandler(responder);
            var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Retail:PlmBaseUrl"] = "http://fake-plm",
                ["Retail:WmsBaseUrl"] = "http://fake-wms",
                ["Webhooks:PlmSecret"] = "plm-shared-secret-dev",
                ["InternalApi:SharedSecret"] = "retail-internal-secret-dev",
            }).Build();
            var env = new HostingEnvironment { EnvironmentName = "Test" };
            var factory = new FakeFactory(handler);
            plm = new PlmClient(factory, cfg, env, NullLogger<PlmClient>.Instance);
            wms = new WmsClient(factory, cfg, env, NullLogger<WmsClient>.Instance);
        }

        var svc = new MallService(db, tenant, currentUser, plm, wms, NullLogger<MallService>.Instance);
        return (svc, db, conn, handler);
    }

    private static HttpResponseMessage DefaultResponder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/api/product/internal/batch")) return PlmOk();
        if (path.Contains("/api/inventory/internal/by-product/")) return WmsRows();
        if (path.EndsWith("/freeze-delta")) return FreezeOk();
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    // ── Task 3 ─────────────────────────────────────────
    [Fact]
    public async Task AddSelf_CreatesListedProductWithStock()
    {
        var (svc, db, conn, _) = Build("t_shanghai_001");
        using var __ = conn;

        var p = await svc.AddSelfAsync(new CreateSelfProductRequest { Name = "自有 T恤", Price = 99m, AvailableQty = 50m });

        p.Status.Should().Be("listed");
        p.SourceType.Should().Be("self");
        db.MallStocks.FirstOrDefault(s => s.MallProductId == p.Id)!.AvailableQty.Should().Be(50m);
    }

    [Fact]
    public async Task AddSelf_EmptyName_Throws()
    {
        var (svc, _, conn, _) = Build("t_shanghai_001");
        using var __ = conn;
        var act = async () => await svc.AddSelfAsync(new CreateSelfProductRequest { Name = " ", AvailableQty = 1m });
        await act.Should().ThrowAsync<MallException>();
    }

    [Fact]
    public async Task ListCatalog_ReturnsOnlyListed()
    {
        var (svc, db, conn, _) = Build("t_shanghai_001");
        using var __ = conn;
        await svc.AddSelfAsync(new CreateSelfProductRequest { Name = "上架品", Price = 10m, AvailableQty = 5m });
        db.MallProducts.Add(new RetailMallProduct
        {
            TenantId = "t_shanghai_001", SourceType = "self", Name = "下架品",
            Price = 5m, Status = "offline", CreatedBy = "x", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var catalog = await svc.ListCatalogAsync();
        catalog.Should().Contain(x => x.Name == "上架品").And.NotContain(x => x.Name == "下架品");
        catalog.Should().OnlyContain(x => x.Status == "listed");
    }

    // ── Task 4 ─────────────────────────────────────────
    [Fact]
    public async Task ListFromPlm_FreezesThenPersists()
    {
        var (svc, db, conn, handler) = Build("t_shanghai_001", DefaultResponder);
        using var __ = conn;

        var p = await svc.ListFromPlmAsync(new ListFromPlmRequest
        { PlmProductId = 5, PlmSkuId = 7, Price = 20m, LockQty = 30m });

        p.SourceType.Should().Be("plm");
        p.Status.Should().Be("listed");
        p.MainImage.Should().Be("http://img/x.png");   // 主图随 PLM 上架一起存下
        var stock = db.MallStocks.First(s => s.MallProductId == p.Id);
        stock.WmsInventoryId.Should().Be(11);
        stock.LockedQty.Should().Be(30m);
        // 先冻结：确有 freeze-delta 调用，delta=+30
        handler!.Calls.Should().Contain(c => c.Path.EndsWith("/freeze-delta") && c.Body!.Contains("\"delta\":30"));
    }

    [Fact]
    public async Task ListFromPlm_FreezeFails_DoesNotPersist()
    {
        var responder = (HttpRequestMessage req) =>
            req.RequestUri!.AbsolutePath.EndsWith("/freeze-delta")
                ? Json("""{"code":400,"msg":"超界","data":null}""")
                : DefaultResponder(req);
        var (svc, db, conn, _) = Build("t_shanghai_001", responder);
        using var __ = conn;

        var act = async () => await svc.ListFromPlmAsync(new ListFromPlmRequest
        { PlmProductId = 5, PlmSkuId = 7, Price = 20m, LockQty = 30m });

        await act.Should().ThrowAsync<MallException>();
        db.MallProducts.Count().Should().Be(0);   // 冻结失败不落库
    }

    [Fact]
    public async Task ListFromPlm_Idempotent_DoesNotDoubleFreeze()
    {
        var (svc, db, conn, handler) = Build("t_shanghai_001", DefaultResponder);
        using var __ = conn;
        var req = new ListFromPlmRequest { PlmProductId = 5, PlmSkuId = 7, Price = 20m, LockQty = 30m };

        var first = await svc.ListFromPlmAsync(req);
        var second = await svc.ListFromPlmAsync(req);

        second.Id.Should().Be(first.Id);
        db.MallProducts.Count().Should().Be(1);
        handler!.Calls.Count(c => c.Path.EndsWith("/freeze-delta")).Should().Be(1);
    }

    [Fact]
    public async Task Offline_PlmProduct_ReleasesFreeze()
    {
        var (svc, _, conn, handler) = Build("t_shanghai_001", DefaultResponder);
        using var __ = conn;
        var p = await svc.ListFromPlmAsync(new ListFromPlmRequest { PlmProductId = 5, PlmSkuId = 7, Price = 20m, LockQty = 30m });

        await svc.OfflineAsync(p.Id);

        var snapshot = await svc.GetProductAsync(p.Id, listedOnly: false);
        snapshot!.Status.Should().Be("offline");
        handler!.Calls.Should().Contain(c => c.Path.EndsWith("/freeze-delta") && c.Body!.Contains("\"delta\":-30"));
    }

    [Fact]
    public async Task UpdateStock_PlmProduct_DeltaFreezes()
    {
        var (svc, db, conn, handler) = Build("t_shanghai_001", DefaultResponder);
        using var __ = conn;
        var p = await svc.ListFromPlmAsync(new ListFromPlmRequest { PlmProductId = 5, PlmSkuId = 7, Price = 20m, LockQty = 30m });

        await svc.UpdateStockAsync(p.Id, new UpdateStockRequest { AvailableQty = 50m });

        var stock = db.MallStocks.First(s => s.MallProductId == p.Id);
        stock.LockedQty.Should().Be(50m);
        handler!.Calls.Should().Contain(c => c.Path.EndsWith("/freeze-delta") && c.Body!.Contains("\"delta\":20"));
    }

    [Fact]
    public async Task GetPlmSelection_MergesWmsAvailablePerSku()
    {
        var (svc, _, conn, _) = Build("t_shanghai_001", DefaultResponder);
        using var __ = conn;

        var sel = await svc.GetPlmSelectionAsync(5);

        sel.Should().NotBeNull();
        sel!.Skus.Should().ContainSingle();
        sel.Skus[0].SkuCode.Should().Be("S7");
        sel.Skus[0].Available.Should().Be(100m);
    }

    [Fact]
    public async Task ListFromPlm_PatchesMissingImage_OnRelist()
    {
        var (svc, db, conn, _) = Build("t_shanghai_001", DefaultResponder);
        using var __ = conn;

        // 模拟历史数据：已有同 PlmSkuId 的商品，但当时没存主图
        db.MallProducts.Add(new RetailMallProduct
        {
            TenantId = "t_shanghai_001", SourceType = "plm", PlmProductId = 5, PlmSkuId = 7,
            Name = "旧商品", Price = 20m, MainImage = null, Status = "listed", CreatedBy = "x",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var p = await svc.ListFromPlmAsync(new ListFromPlmRequest
        { PlmProductId = 5, PlmSkuId = 7, Price = 20m, LockQty = 30m });

        // 幂等命中已有行，但顺手补上了 PLM 主图，且没有重复建商品
        p.MainImage.Should().Be("http://img/x.png");
        db.MallProducts.Count().Should().Be(1);
    }
}
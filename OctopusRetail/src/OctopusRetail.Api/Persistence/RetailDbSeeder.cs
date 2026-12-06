using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace OctopusRetail.Api.Persistence;

/// <summary>
/// 开发用种子数据。
///
/// 刻意构造「一人多租户」场景，用于验证 workspace 切换与跨租户隔离：
///   kc-zhangsan → 上海南京路店(manager) + 连锁总部(staff)   ← 需要 workspace 切换
///   kc-lisi     → 上海南京路店(staff)
///   kc-wangwu   → 北京王府井店(manager)
///
/// ⚠️ 这些 KcSub 是**占位值**，在真实 Keycloak 里不存在。因此它们的
/// KcSyncState 一律标为 <see cref="MembershipSyncState.Unmanaged"/>，
/// 否则后台对账器会每轮为它们发起 Keycloak 请求并永久失败，刷屏日志
/// 且让「待同步数」失去意义。
///
/// 真实环境要拿到第一个店长权限，请调用 POST /api/retail/tenants 自助建店
/// （见 TenantService），不要依赖本种子。
/// </summary>
public static class RetailDbSeeder
{
    public static void Seed(RetailDbContext db)
    {
        EnsureSchemaUpToDate(db);

        if (!db.Tenants.Any()) SeedDemoData(db);

        // 幂等修补：老库里已经以 pending 落库的占位成员关系要转成 unmanaged，
        // 否则升级后仍会持续重试失败。
        MarkPlaceholderMembershipsUnmanaged(db);
    }

    /// <summary>演示数据用的占位 sub（不对应真实 Keycloak 用户）</summary>
    private static readonly string[] PlaceholderSubs = { "kc-zhangsan", "kc-lisi", "kc-wangwu" };

    private static void MarkPlaceholderMembershipsUnmanaged(RetailDbContext db)
    {
        var stale = db.Memberships
            .IgnoreQueryFilters()
            .Where(m => PlaceholderSubs.Contains(m.KcSub))
            .ToList()
            .Where(m => m.KcSyncState != MembershipSyncState.Unmanaged)
            .ToList();

        if (stale.Count == 0) return;

        foreach (var m in stale)
        {
            m.KcSyncState = MembershipSyncState.Unmanaged;
            m.KcSyncedAt = null;
        }
        db.SaveChanges();
    }

    private static void SeedDemoData(RetailDbContext db)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        db.Tenants.AddRange(
            new RetailTenant
            {
                TenantId = "t_chain_hq", TenantCode = "HQ", TenantName = "连锁总部",
                TenantType = "chain", Status = "active", CreatedAt = now,
            },
            new RetailTenant
            {
                TenantId = "t_shanghai_001", TenantCode = "SH001", TenantName = "上海南京路店",
                TenantType = "store", ParentTenantId = "t_chain_hq", Status = "active", CreatedAt = now,
            },
            new RetailTenant
            {
                TenantId = "t_beijing_002", TenantCode = "BJ002", TenantName = "北京王府井店",
                TenantType = "store", ParentTenantId = "t_chain_hq", Status = "active", CreatedAt = now,
            });

        db.Memberships.AddRange(
            new RetailMembership
            {
                KcSub = "kc-zhangsan", TenantId = "t_shanghai_001", RoleInTenant = "manager",
                Status = "active", JoinedAt = now.AddDays(-30),
                KcSyncState = MembershipSyncState.Unmanaged,
            },
            new RetailMembership
            {
                KcSub = "kc-zhangsan", TenantId = "t_chain_hq", RoleInTenant = "staff",
                Status = "active", JoinedAt = now.AddDays(-10),
                KcSyncState = MembershipSyncState.Unmanaged,
            },
            new RetailMembership
            {
                KcSub = "kc-lisi", TenantId = "t_shanghai_001", RoleInTenant = "staff",
                Status = "active", JoinedAt = now.AddDays(-20),
                KcSyncState = MembershipSyncState.Unmanaged,
            },
            new RetailMembership
            {
                KcSub = "kc-wangwu", TenantId = "t_beijing_002", RoleInTenant = "manager",
                Status = "active", JoinedAt = now.AddDays(-15),
                KcSyncState = MembershipSyncState.Unmanaged,
            });

        db.MemberProfiles.AddRange(
            new RetailMemberProfile
            {
                TenantId = "t_shanghai_001", KcSub = "kc-zhangsan",
                DisplayName = "张三", Phone = "13800000002", CreatedAt = now,
            },
            new RetailMemberProfile
            {
                TenantId = "t_shanghai_001", KcSub = "kc-lisi",
                DisplayName = "李四", Phone = "13800000003", CreatedAt = now,
            },
            new RetailMemberProfile
            {
                TenantId = "t_beijing_002", KcSub = "kc-wangwu",
                DisplayName = "王五", Phone = "13800000005", CreatedAt = now,
            });

        // 演示商场：一个自主添加的商品（本地库存，不依赖 WMS）
        var mall = new RetailMallProduct
        {
            TenantId = "t_shanghai_001", SourceType = "self", Name = "自有品牌 T恤",
            Description = "演示商品", Price = 99m, Status = "listed",
            CreatedBy = "kc-zhangsan", CreatedAt = now, UpdatedAt = now,
        };
        db.MallProducts.Add(mall);
        db.SaveChanges();   // 先持久化商品拿到自增 Id

        db.MallStocks.Add(new RetailMallStock
        {
            TenantId = "t_shanghai_001", MallProductId = mall.Id,
            AvailableQty = 50m, LockedQty = 50m, UpdatedAt = now,
        });

        db.SaveChanges();
    }

    /// <summary>
    /// SQLite 下 `EnsureCreated` 只在库文件不存在时建表，**新增列不会增量同步**。
    /// 这里按需补列（同 ADR-007 的模型驱动自愈思路，零售域只需极简版本）。
    /// 生产切 MySQL 后应改用 EF Migrations。
    /// </summary>
    private static void EnsureSchemaUpToDate(RetailDbContext db)
    {
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened) conn.Open();
        try
        {
            var cols = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(\"retail_invite\")";
                using var r = cmd.ExecuteReader();
                while (r.Read()) cols.Add(r.GetString(1));
            }

            // 表还不存在：交给 EnsureCreated
            if (cols.Count == 0) return;

            if (!cols.Contains("ShortCodeHash"))
            {
                using var alter = conn.CreateCommand();
                alter.CommandText =
                    "ALTER TABLE \"retail_invite\" ADD COLUMN \"ShortCodeHash\" TEXT NULL";
                alter.ExecuteNonQuery();
            }

            // 成员关系的新增列（成员管理页需要展示用户名/姓名）
            var memberCols = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(\"retail_membership\")";
                using var r = cmd.ExecuteReader();
                while (r.Read()) memberCols.Add(r.GetString(1));
            }
            if (memberCols.Count > 0)
            {
                foreach (var col in new[] { "UserName", "DisplayName", "Phone" })
                {
                    if (memberCols.Contains(col)) continue;
                    using var alter = conn.CreateCommand();
                    alter.CommandText =
                        $"ALTER TABLE \"retail_membership\" ADD COLUMN \"{col}\" TEXT NULL";
                    alter.ExecuteNonQuery();
                }
            }

            // 新增表：EnsureCreated 不会给已存在的库补表，这里幂等自愈（非破坏）
            EnsureMallSchema(conn);
        }
        finally
        {
            if (opened) conn.Close();
        }
    }

    /// <summary>
    /// 商城两张表的幂等自愈。列类型刻意与 EF 在 SQLite 下的实际 DDL 对齐
    /// （decimal(18,2)/(18,4)、DateTime→TEXT），保证既有库升级后 EF 读写一致。
    /// </summary>
    private static void EnsureMallSchema(DbConnection conn)
    {
        if (!TableExists(conn, "retail_mall_product"))
        {
            Exec(conn, """
                CREATE TABLE "retail_mall_product" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_retail_mall_product" PRIMARY KEY AUTOINCREMENT,
                    "TenantId" TEXT NOT NULL,
                    "SourceType" TEXT NOT NULL,
                    "PlmProductId" INTEGER NULL,
                    "PlmSkuId" INTEGER NULL,
                    "Name" TEXT NOT NULL,
                    "Description" TEXT NULL,
                    "MainImage" TEXT NULL,
                    "Price" decimal(18,2) NOT NULL,
                    "CostPrice" decimal(18,2) NULL,
                    "Barcode" TEXT NULL,
                    "Status" TEXT NOT NULL,
                    "CreatedBy" TEXT NOT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    "UpdatedAt" TEXT NOT NULL
                )
                """);
            Exec(conn, "CREATE UNIQUE INDEX \"IX_retail_mall_product_TenantId_PlmSkuId\" ON \"retail_mall_product\" (\"TenantId\", \"PlmSkuId\")");
            Exec(conn, "CREATE INDEX \"IX_retail_mall_product_TenantId_Status\" ON \"retail_mall_product\" (\"TenantId\", \"Status\")");
        }

        if (!TableExists(conn, "retail_mall_stock"))
        {
            Exec(conn, """
                CREATE TABLE "retail_mall_stock" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_retail_mall_stock" PRIMARY KEY AUTOINCREMENT,
                    "TenantId" TEXT NOT NULL,
                    "MallProductId" INTEGER NOT NULL,
                    "WmsInventoryId" INTEGER NULL,
                    "ProductCode" TEXT NULL,
                    "AvailableQty" decimal(18,4) NOT NULL,
                    "LockedQty" decimal(18,4) NOT NULL,
                    "UpdatedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_retail_mall_stock_retail_mall_product_MallProductId"
                        FOREIGN KEY ("MallProductId") REFERENCES "retail_mall_product" ("Id") ON DELETE CASCADE
                )
                """);
            Exec(conn, "CREATE UNIQUE INDEX \"IX_retail_mall_stock_TenantId_MallProductId\" ON \"retail_mall_stock\" (\"TenantId\", \"MallProductId\")");
        }
    }

    private static bool TableExists(DbConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
        using var r = cmd.ExecuteReader();
        return r.Read();
    }

    private static void Exec(DbConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

using OctopusUMC.Core.Domain.Entities;
using OctopusCommon.Seeding;

namespace OctopusUMC.Infrastructure.Persistence;

public static class DbSeeder
{
    public static void Seed(ApplicationDbContext context)
    {
        // 主种子：只在空库时插入
        if (!context.Users.Any())
        {
            SeedMainData(context);
        }

        // 服装行业身份种子：幂等(以 DeptId=100 为 marker)，每次启动都尝试补齐
        SeedGarmentIdentity(context);

        // 易尤集团/易潮玩组织种子：幂等(以 DeptId=500 为 marker)，从共享契约取值
        SeedCompanyProfileDepts(context);

        // 历史库修复：SystemCode 列是 P0 新增的，旧行在自愈时被填成 ''（空串），
        // 而 my-routes 按 SystemCode='umc' 过滤，会导致超管菜单全部消失。
        // 必须在 BusinessMenuSeeder 之前回填，避免误伤已明确归属的业务菜单。
        BackfillLegacyMenuSystemCodes(context);

        // 业务系统菜单登记（MENU_UPGRADE_PLAN P0）：8 个系统的菜单与权限码，
        // 按 SystemCode 隔离，每个系统以根节点 MenuId 为 marker，幂等补齐
        BusinessMenuSeeder.Seed(context);

        // 易尤演示账号：租户管理员 + 李四业务员角色。必须在 BusinessMenuSeeder 之后
        // （依赖业务菜单已落地，才能按 SystemCode 授权）。幂等，每次启动补齐缺失授权。
        SeedYiYouAccounts(context);
    }

    /// <summary>
    /// 易尤集团演示账号（租户管理员 + 业务员角色）。幂等，可重复执行。
    ///
    /// 设计：
    /// - 租户管理员 yiyi_admin：功能权限齐全（授全部 UMC + 业务菜单，等价于 admin 的具体权限码集合），
    ///   但 RoleKey 不是 admin（不拿 *:*:* 通配），DataScope=2 + 归属 DeptId=500 易尤集团根节点，
    ///   数据范围 = 易尤集团整棵树（500/501-507），看不到章鱼科技(1)/海星科技(9)。
    /// - 业务员 yiyi_sales：DataScope=4 仅本人，授工作台 + CRM/OMS/OA 菜单，追加给既有李四(UserId=3)。
    ///   李四保留原 common+editor 角色——多角色取最宽，既有测试语义不变；FIN 侧业务员隔离
    ///   由 fin_user_role 的 sales 视角 + 服务端 SalesRepId 过滤强制，与 UMC DataScope 无关。
    /// </summary>
    public static void SeedYiYouAccounts(ApplicationDbContext context)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // ── 角色（幂等，按 RoleKey 定位；固定 ID 被占用时回退自增）──
        var adminRole = EnsureDemoRole(context, DemoCompanyProfile.YiYouAdminRoleId,
            DemoCompanyProfile.YiYouAdminRoleKey, "易尤集团租户管理员", "2", now);
        var salesRole = EnsureDemoRole(context, DemoCompanyProfile.YiYouSalesRoleId,
            DemoCompanyProfile.YiYouSalesRoleKey, "易尤业务员", "4", now);

        // ── 租户管理员用户（幂等，按 UserName 定位）──
        var adminUser = context.Users.FirstOrDefault(u => u.UserName == DemoCompanyProfile.YiYouAdminUserName);
        if (adminUser == null)
        {
            var uid = context.Users.Any(u => u.UserId == DemoCompanyProfile.YiYouAdminUserId)
                ? 0 : DemoCompanyProfile.YiYouAdminUserId; // 固定 ID 被占用 → 回退自增
            adminUser = new User
            {
                UserId = uid,
                UserName = DemoCompanyProfile.YiYouAdminUserName,
                NickName = DemoCompanyProfile.YiYouAdminDisplayName,
                Email = "yiyi_admin@octopus.com",
                PhoneNumber = "13800000510",
                Sex = "1",
                Status = 1,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(DemoAccountPassword),
                Remark = "易尤集团租户管理员（演示，数据范围限定易尤集团部门树）",
                CreateTime = now,
            };
            context.Users.Add(adminUser);
            context.SaveChanges();
        }

        // 归属易尤集团根节点(500)：DataScope=2 展开后覆盖 500/501-507
        EnsureUserDept(context, adminUser.UserId, 500, null, isPrimary: true);
        EnsureUserRole(context, adminUser.UserId, adminRole.RoleId);

        // 功能权限齐全：授全部菜单（UMC 管理菜单 + 全部业务系统菜单）。
        // 每次启动补齐新增菜单，避免后续系统上线后管理员权限滞后。
        foreach (var menuId in context.Menus.Select(m => m.MenuId).ToList())
            EnsureRoleMenu(context, adminRole.RoleId, menuId);
        // 岗位工作台只属于具体采购员/MC，不给集团管理员保留入口；避免误把他人岗位看板当管理总览。
        var specialistWorkbenches = context.Menus
            .Where(m => m.SystemCode == "mes" && (m.Path == "/buyer-workbench" || m.Path == "/mc-workbench"))
            .Select(m => m.MenuId).ToList();
        context.RoleMenus.RemoveRange(context.RoleMenus.Where(rm =>
            rm.RoleId == adminRole.RoleId && specialistWorkbenches.Contains(rm.MenuId)));

        // ── 李四追加业务员角色（保留既有角色，避免破坏数据范围与权限测试）──
        var lisi = context.Users.FirstOrDefault(u => u.UserId == DemoCompanyProfile.SalesRepLiSiUserId)
                   ?? context.Users.FirstOrDefault(u => u.UserName == "lisi");
        if (lisi != null)
        {
            EnsureUserRole(context, lisi.UserId, salesRole.RoleId);
            // 销售只拥有销售日常页面；不再把 CRM/OMS/OA 整系统所有页面和按钮全授给销售。
            var salesSystemIds = context.Menus
                .Where(m => m.SystemCode == "crm" || m.SystemCode == "oms" || m.SystemCode == "oa")
                .Select(m => m.MenuId).ToList();
            context.RoleMenus.RemoveRange(context.RoleMenus.Where(rm =>
                rm.RoleId == salesRole.RoleId && salesSystemIds.Contains(rm.MenuId)));
            context.SaveChanges();

            var salesPaths = new HashSet<string>
            {
                "/home", "/customer", "/inquiry", "/quote", "/contract", "/sales-workbench",
                "/orders", "/after-sales",
                "/approval/pending", "/approval/mine", "/approval/apply",
                "/flow/pending", "/flow/apply", "/flow/mine",
                "/notice/list", "/contact", "/attendance/mine",
                "/meeting/calendar", "/meeting/mine", "/profile",
            };
            var salesPages = context.Menus
                .Where(m => m.MenuType == "C" &&
                            (m.SystemCode == "crm" || m.SystemCode == "oms" || m.SystemCode == "oa") &&
                            salesPaths.Contains(m.Path))
                .Select(m => new { m.MenuId, m.ParentId, m.Path }).ToList();
            var salesPageIds = salesPages.Select(x => x.MenuId).ToList();
            var blockedSalesPermissions = new HashSet<string>
            {
                "oms:refund:approve", "oms:rule:manage", "oms:risk:manage", "oms:channel:manage",
                "crm:payment:manage", "oa:template:edit", "oa:flow:design", "oa:user:role",
                "oa:employee:manage", "oa:attendance:stats", "oa:attendance:rule", "oa:meeting:room",
            };
            var salesButtons = context.Menus
                .Where(m => m.MenuType == "F" && salesPageIds.Contains(m.ParentId) &&
                            !blockedSalesPermissions.Contains(m.Permission ?? ""))
                .Select(m => m.MenuId).ToList();
            foreach (var menuId in new long[] { 1, 10 }.Concat(salesPageIds).Concat(salesButtons))
                EnsureRoleMenu(context, salesRole.RoleId, menuId);
        }

        // ── YE-34：采购员李梅(511) + 物控 MC 黄建伟(512)，各自登录见自己的工作台 ──
        var buyerRole = EnsureDemoRole(context, DemoCompanyProfile.YiYouBuyerRoleId,
            DemoCompanyProfile.YiYouBuyerRoleKey, "易尤采购员", "4", now);
        var mcRole = EnsureDemoRole(context, DemoCompanyProfile.YiYouMcRoleId,
            DemoCompanyProfile.YiYouMcRoleKey, "易尤物控 MC", "4", now);

        var buyerUser = EnsureDemoUser(context, DemoCompanyProfile.BuyerLiMeiUserId,
            DemoCompanyProfile.BuyerLiMeiUserName, DemoCompanyProfile.BuyerLiMeiDisplayName,
            "limei@octopus.com", "13800000511", "易尤集团采购员（演示，采购工作台）", now);
        var mcUser = EnsureDemoUser(context, DemoCompanyProfile.McHuangJianweiUserId,
            DemoCompanyProfile.McHuangJianweiUserName, DemoCompanyProfile.McHuangJianweiDisplayName,
            "huangjianwei@octopus.com", "13800000512", "易尤物控 MC（演示，MC 物控工作台）", now);

        EnsureUserDept(context, buyerUser.UserId, DemoCompanyProfile.SupplyChainDeptId, null, isPrimary: true);
        EnsureUserDept(context, mcUser.UserId, DemoCompanyProfile.SupplyChainDeptId, null, isPrimary: true);
        EnsureUserRole(context, buyerUser.UserId, buyerRole.RoleId);
        EnsureUserRole(context, mcUser.UserId, mcRole.RoleId);

        // 菜单按岗位最小授权：采购员只看采购工作台/采购页面，物控只看 MC/MRP/生产计划。
        // 先清掉旧种子给这两个角色的“全部 MES 菜单”，再做增量补权，确保存量库纠偏。
        var mesNonDirectoryIds = context.Menus
            .Where(m => m.SystemCode == "mes" && m.MenuType != "M")
            .Select(m => m.MenuId).ToList();
        foreach (var roleId in new[] { buyerRole.RoleId, mcRole.RoleId })
        {
            var oldMesPages = context.RoleMenus
                .Where(rm => rm.RoleId == roleId && mesNonDirectoryIds.Contains(rm.MenuId)).ToList();
            context.RoleMenus.RemoveRange(oldMesPages);
        }
        context.SaveChanges();

        var buyerPaths = new HashSet<string>
        {
            "/home", "/buyer-workbench", "/supplier", "/purchase", "/rfq",
            "/tooling", "/iqc", "/supplier-scorecard",
        };
        var mcPaths = new HashSet<string>
        {
            "/home", "/mc-workbench", "/mrp", "/workorder", "/garment-schedule",
            "/scheduling", "/garment-team", "/oee", "/purchase",
        };
        var mesPages = context.Menus.Where(m => m.SystemCode == "mes" && m.MenuType == "C")
            .Select(m => new { m.MenuId, m.Path }).ToList();
        foreach (var roleId in new[] { buyerRole.RoleId, mcRole.RoleId })
        {
            EnsureRoleMenu(context, roleId, 1);   // 工作台入口
            EnsureRoleMenu(context, roleId, 10);  // 个人中心
        }
        foreach (var page in mesPages.Where(x => buyerPaths.Contains(x.Path)))
            EnsureRoleMenu(context, buyerRole.RoleId, page.MenuId);
        foreach (var page in mesPages.Where(x => mcPaths.Contains(x.Path)))
            EnsureRoleMenu(context, mcRole.RoleId, page.MenuId);

        context.SaveChanges();

        // ── YE-35：仓库主管蔡明(513)，登录 WMS 见「生产仓看板」，五大环节作业 ──
        var warehouseRole = EnsureDemoRole(context, DemoCompanyProfile.YiYouWarehouseRoleId,
            DemoCompanyProfile.YiYouWarehouseRoleKey, "易尤仓库主管", "4", now);
        var caiMing = EnsureDemoUser(context, DemoCompanyProfile.WarehouseCaiMingUserId,
            DemoCompanyProfile.WarehouseCaiMingUserName, DemoCompanyProfile.WarehouseCaiMingDisplayName,
            "caiming@octopus.com", "13800000513", "易尤集团仓库主管（演示，生产仓看板）", now);
        EnsureUserDept(context, caiMing.UserId, DemoCompanyProfile.SupplyChainDeptId, null, isPrimary: true);
        EnsureUserRole(context, caiMing.UserId, warehouseRole.RoleId);

        // 岗位最小授权：生产仓看板 + 五大环节作业页 + 只读库存/流水参考页；写权限码 wms:production:manage。
        // 先清掉可能误授的整系统 WMS 页面，再按白名单增量补权（存量库纠偏）。
        var wmsNonDirectoryIds = context.Menus
            .Where(m => m.SystemCode == "wms" && m.MenuType != "M")
            .Select(m => m.MenuId).ToList();
        context.RoleMenus.RemoveRange(context.RoleMenus.Where(rm =>
            rm.RoleId == warehouseRole.RoleId && wmsNonDirectoryIds.Contains(rm.MenuId)));
        context.SaveChanges();

        var warehousePaths = new HashSet<string>
        {
            "/production-board", "/putaway", "/production-picking", "/line-side",
            "/material-return", "/cycle-count",
            "/home", "/inventory", "/stock-ledger",
        };
        EnsureRoleMenu(context, warehouseRole.RoleId, 1);  // 工作台入口
        EnsureRoleMenu(context, warehouseRole.RoleId, 10); // 工作台首页
        var wmsPages = context.Menus
            .Where(m => m.SystemCode == "wms" && m.MenuType == "C" && warehousePaths.Contains(m.Path))
            .Select(m => m.MenuId).ToList();
        foreach (var menuId in wmsPages) EnsureRoleMenu(context, warehouseRole.RoleId, menuId);
        // 写权限按钮（wms:production:manage）：授给仓库主管，驱动上架/发料/补料/退料/盘点写操作。
        var productionButtons = context.Menus
            .Where(m => m.SystemCode == "wms" && m.MenuType == "F" && m.Permission == "wms:production:manage")
            .Select(m => m.MenuId).ToList();
        foreach (var menuId in productionButtons) EnsureRoleMenu(context, warehouseRole.RoleId, menuId);

        context.SaveChanges();
    }

    private static User EnsureDemoUser(ApplicationDbContext context, long preferredId,
        string userName, string nickName, string email, string phone, string remark, DateTime now)
    {
        var user = context.Users.FirstOrDefault(u => u.UserName == userName);
        if (user != null) return user;

        var id = context.Users.Any(u => u.UserId == preferredId) ? 0 : preferredId; // 固定 ID 被占用 → 回退自增
        user = new User
        {
            UserId = id,
            UserName = userName,
            NickName = nickName,
            Email = email,
            PhoneNumber = phone,
            Sex = "1",
            Status = 1,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(DemoAccountPassword),
            Remark = remark,
            CreateTime = now,
        };
        context.Users.Add(user);
        context.SaveChanges();
        return user;
    }

    private const string DemoAccountPassword = "Admin@123";

    private static Role EnsureDemoRole(ApplicationDbContext context, long preferredId,
        string roleKey, string roleName, string dataScope, DateTime now)
    {
        var role = context.Roles.FirstOrDefault(r => r.RoleKey == roleKey);
        if (role == null)
        {
            var id = context.Roles.Any(r => r.RoleId == preferredId) ? 0 : preferredId;
            role = new Role
            {
                RoleId = id, RoleKey = roleKey, RoleName = roleName, DataScope = dataScope,
                RoleSort = (int)preferredId, Status = 1, Remark = "易尤演示角色", CreateTime = now,
            };
            context.Roles.Add(role);
            context.SaveChanges();
        }
        else if (role.DataScope != dataScope)
        {
            role.DataScope = dataScope; // 存量库口径纠正
            context.SaveChanges();
        }
        return role;
    }

    private static void EnsureUserRole(ApplicationDbContext context, long userId, long roleId)
    {
        if (context.UserRoles.Any(ur => ur.UserId == userId && ur.RoleId == roleId)) return;
        context.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleId });
        context.SaveChanges();
    }

    private static void EnsureUserDept(ApplicationDbContext context, long userId, long deptId,
        long? postId, bool isPrimary)
    {
        if (context.UserDepts.Any(ud => ud.UserId == userId && ud.DeptId == deptId)) return;
        context.UserDepts.Add(new UserDept
        {
            UserId = userId, DeptId = deptId, PostId = postId, IsPrimary = isPrimary,
        });
        context.SaveChanges();
    }

    private static void EnsureRoleMenu(ApplicationDbContext context, long roleId, long menuId)
    {
        if (context.RoleMenus.Any(rm => rm.RoleId == roleId && rm.MenuId == menuId)) return;
        context.RoleMenus.Add(new RoleMenu { RoleId = roleId, MenuId = menuId });
    }

    /// <summary>把历史菜单的空 SystemCode 回填为 umc（幂等）。</summary>
    private static void BackfillLegacyMenuSystemCodes(ApplicationDbContext context)
    {
        var legacy = context.Menus.Where(m => m.SystemCode == null || m.SystemCode == "").ToList();
        if (legacy.Count == 0) return;
        foreach (var menu in legacy) menu.SystemCode = "umc";
        context.SaveChanges();
    }

    private static void SeedMainData(ApplicationDbContext context)
    {
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // ── 部门 ──────────────────────────────────────────────
        context.Depts.AddRange(
            // ── 公司A：章鱼科技有限公司 ──────────────────────────
            new Dept { DeptId = 1, ParentId = 0, DeptName = "章鱼科技有限公司",  OrderNum = 0, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 2, ParentId = 1, DeptName = "总裁办",            OrderNum = 1, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 3, ParentId = 1, DeptName = "技术部",            OrderNum = 2, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 4, ParentId = 1, DeptName = "市场部",            OrderNum = 3, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 5, ParentId = 1, DeptName = "行政部",            OrderNum = 4, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 6, ParentId = 3, DeptName = "前端组",            OrderNum = 1, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 7, ParentId = 3, DeptName = "后端组",            OrderNum = 2, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 8, ParentId = 3, DeptName = "测试组",            OrderNum = 3, Status = 1, CreateTime = baseTime },
            // ── 公司B：海星科技有限公司 ──────────────────────────
            // 多公司场景：同一 UMC 实例下管理两家独立公司的组织架构
            // zhangsan 同时兼任 A公司技术部(主) 和 B公司技术部(副)，演示跨公司人员管理
            new Dept { DeptId = 9,  ParentId = 0, DeptName = "海星科技有限公司", OrderNum = 1, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 10, ParentId = 9, DeptName = "技术部",           OrderNum = 1, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 11, ParentId = 9, DeptName = "市场部",           OrderNum = 2, Status = 1, CreateTime = baseTime }
        );

        // ── 职位 ──────────────────────────────────────────────
        context.Posts.AddRange(
            new Post { PostId = 1, PostName = "董事长",   PostCode = "ceo", PostSort = 1, Status = 1, CreateTime = baseTime },
            new Post { PostId = 2, PostName = "总经理",   PostCode = "gm",  PostSort = 2, Status = 1, CreateTime = baseTime },
            new Post { PostId = 3, PostName = "技术总监", PostCode = "cto", PostSort = 3, Status = 1, CreateTime = baseTime },
            new Post { PostId = 4, PostName = "工程师",   PostCode = "dev", PostSort = 4, Status = 1, CreateTime = baseTime }
        );

        // ── 菜单 ──────────────────────────────────────────────
        context.Menus.AddRange(
            // 一级目录
            new Menu { MenuId = 1,    ParentId = 0, MenuName = "工作台",   MenuType = "M", Path = "dashboard",  Icon = "HomeFilled",  OrderNum = 1,  Status = 1, Visible = true },
            new Menu { MenuId = 2,    ParentId = 0, MenuName = "系统管理", MenuType = "M", Path = "system",     Icon = "Setting",     OrderNum = 2,  Status = 1, Visible = true },
            new Menu { MenuId = 3,    ParentId = 0, MenuName = "系统监控", MenuType = "M", Path = "monitor",    Icon = "Monitor",     OrderNum = 3,  Status = 1, Visible = true },
            new Menu { MenuId = 4,    ParentId = 0, MenuName = "系统工具", MenuType = "M", Path = "tool",       Icon = "Tools",       OrderNum = 4,  Status = 1, Visible = true },
            // 工作台菜单
            new Menu { MenuId = 10,   ParentId = 1, MenuName = "工作台首页", MenuType = "C", Path = "workbench",  Component = "dashboard/workbench/index",  OrderNum = 1, Status = 1, Visible = true },
            new Menu { MenuId = 11,   ParentId = 1, MenuName = "数据分析",   MenuType = "C", Path = "analysis",   Component = "dashboard/analysis/index",   OrderNum = 2, Status = 1, Visible = true },
            new Menu { MenuId = 12,   ParentId = 1, MenuName = "统计报表",   MenuType = "C", Path = "statistics", Component = "dashboard/statistics/index", OrderNum = 3, Status = 1, Visible = true },
            // 系统管理菜单
            new Menu { MenuId = 100,  ParentId = 2, MenuName = "用户管理", MenuType = "C", Path = "user",   Component = "system/user/index",   Permission = "system:user:list",  Icon = "User",         OrderNum = 1, Status = 1, Visible = true },
            new Menu { MenuId = 101,  ParentId = 2, MenuName = "机构管理", MenuType = "C", Path = "dept",   Component = "system/dept/index",   Permission = "system:dept:list",  Icon = "OfficeBuilding", OrderNum = 2, Status = 1, Visible = true },
            new Menu { MenuId = 102,  ParentId = 2, MenuName = "职位管理", MenuType = "C", Path = "post",   Component = "system/post/index",   Permission = "system:post:list",  Icon = "Briefcase",    OrderNum = 3, Status = 1, Visible = true },
            new Menu { MenuId = 103,  ParentId = 2, MenuName = "菜单管理", MenuType = "C", Path = "menu",   Component = "system/menu/index",   Permission = "system:menu:list",  Icon = "Menu",         OrderNum = 4, Status = 1, Visible = true },
            new Menu { MenuId = 104,  ParentId = 2, MenuName = "角色管理", MenuType = "C", Path = "role",   Component = "system/role/index",   Permission = "system:role:list",  Icon = "UserFilled",   OrderNum = 5, Status = 1, Visible = true },
            new Menu { MenuId = 105,  ParentId = 2, MenuName = "字典管理", MenuType = "C", Path = "dict",   Component = "system/dict/index",   Permission = "system:dict:list",  Icon = "Collection",   OrderNum = 6, Status = 1, Visible = true },
            // 用户管理按钮
            new Menu { MenuId = 1001, ParentId = 100, MenuName = "用户查询", MenuType = "F", Path = "", Permission = "system:user:list",     OrderNum = 1, Status = 1, Visible = false },
            new Menu { MenuId = 1002, ParentId = 100, MenuName = "用户新增", MenuType = "F", Path = "", Permission = "system:user:add",      OrderNum = 2, Status = 1, Visible = false },
            new Menu { MenuId = 1003, ParentId = 100, MenuName = "用户修改", MenuType = "F", Path = "", Permission = "system:user:edit",     OrderNum = 3, Status = 1, Visible = false },
            new Menu { MenuId = 1004, ParentId = 100, MenuName = "用户删除", MenuType = "F", Path = "", Permission = "system:user:delete",   OrderNum = 4, Status = 1, Visible = false },
            new Menu { MenuId = 1005, ParentId = 100, MenuName = "重置密码", MenuType = "F", Path = "", Permission = "system:user:resetPwd", OrderNum = 5, Status = 1, Visible = false },
            new Menu { MenuId = 1006, ParentId = 100, MenuName = "敏感字段查看", MenuType = "F", Path = "", Permission = "system:user:sensitive:view", OrderNum = 6, Status = 1, Visible = false },
            // 机构管理按钮
            new Menu { MenuId = 1011, ParentId = 101, MenuName = "机构查询", MenuType = "F", Path = "", Permission = "system:dept:list",   OrderNum = 1, Status = 1, Visible = false },
            new Menu { MenuId = 1012, ParentId = 101, MenuName = "机构新增", MenuType = "F", Path = "", Permission = "system:dept:add",    OrderNum = 2, Status = 1, Visible = false },
            new Menu { MenuId = 1013, ParentId = 101, MenuName = "机构修改", MenuType = "F", Path = "", Permission = "system:dept:edit",   OrderNum = 3, Status = 1, Visible = false },
            new Menu { MenuId = 1014, ParentId = 101, MenuName = "机构删除", MenuType = "F", Path = "", Permission = "system:dept:delete", OrderNum = 4, Status = 1, Visible = false },
            // 角色管理按钮
            new Menu { MenuId = 1041, ParentId = 104, MenuName = "角色查询", MenuType = "F", Path = "", Permission = "system:role:list",   OrderNum = 1, Status = 1, Visible = false },
            new Menu { MenuId = 1042, ParentId = 104, MenuName = "角色新增", MenuType = "F", Path = "", Permission = "system:role:add",    OrderNum = 2, Status = 1, Visible = false },
            new Menu { MenuId = 1043, ParentId = 104, MenuName = "角色修改", MenuType = "F", Path = "", Permission = "system:role:edit",   OrderNum = 3, Status = 1, Visible = false },
            new Menu { MenuId = 1044, ParentId = 104, MenuName = "角色删除", MenuType = "F", Path = "", Permission = "system:role:delete", OrderNum = 4, Status = 1, Visible = false },
            // 系统监控菜单
            new Menu { MenuId = 110,  ParentId = 3, MenuName = "在线用户", MenuType = "C", Path = "online",     Component = "monitor/online/index",     Permission = "monitor:online:list",     Icon = "Connection",      OrderNum = 1, Status = 1, Visible = true },
            new Menu { MenuId = 111,  ParentId = 3, MenuName = "服务监控", MenuType = "C", Path = "server",     Component = "monitor/server/index",     Permission = "monitor:server:list",     Icon = "Cpu",             OrderNum = 2, Status = 1, Visible = true },
            new Menu { MenuId = 112,  ParentId = 3, MenuName = "操作日志", MenuType = "C", Path = "operlog",    Component = "monitor/operlog/index",    Permission = "monitor:operlog:list",    Icon = "Document",        OrderNum = 3, Status = 1, Visible = true },
            new Menu { MenuId = 113,  ParentId = 3, MenuName = "访问日志", MenuType = "C", Path = "logininfor", Component = "monitor/logininfor/index", Permission = "monitor:logininfor:list", Icon = "DocumentChecked", OrderNum = 4, Status = 1, Visible = true },
            // 系统工具菜单
            new Menu { MenuId = 120,  ParentId = 4, MenuName = "公告管理", MenuType = "C", Path = "notice", Component = "tool/notice/index", Permission = "tool:notice:list",  Icon = "Bell",         OrderNum = 1, Status = 1, Visible = true },
            new Menu { MenuId = 121,  ParentId = 4, MenuName = "文件管理", MenuType = "C", Path = "file",   Component = "tool/file/index",   Permission = "tool:file:list",    Icon = "FolderOpened", OrderNum = 2, Status = 1, Visible = true },
            new Menu { MenuId = 122,  ParentId = 4, MenuName = "任务调度", MenuType = "C", Path = "job",    Component = "tool/job/index",    Permission = "tool:job:list",     Icon = "Timer",        OrderNum = 3, Status = 1, Visible = true },
            new Menu { MenuId = 123,  ParentId = 4, MenuName = "系统配置", MenuType = "C", Path = "config", Component = "tool/config/index", Permission = "tool:config:list",  Icon = "SetUp",        OrderNum = 4, Status = 1, Visible = true },
            new Menu { MenuId = 124,  ParentId = 4, MenuName = "邮件短信", MenuType = "C", Path = "mail",   Component = "tool/mail/index",   Permission = "tool:mail:send",    Icon = "Message",      OrderNum = 5, Status = 1, Visible = true },
            new Menu { MenuId = 125,  ParentId = 4, MenuName = "接入应用", MenuType = "C", Path = "client", Component = "tool/client/index", Permission = "tool:client:list",  Icon = "Connection",   OrderNum = 6, Status = 1, Visible = true }
        );

        // ── 角色（无 MenuIds/DeptIds 字段） ──────────────────
        context.Roles.AddRange(
            new Role { RoleId = 1, RoleName = "超级管理员", RoleKey = "admin",    RoleSort = 1,  DataScope = "1", Status = 1, CreateTime = baseTime },
            new Role { RoleId = 2, RoleName = "普通用户",   RoleKey = "common",   RoleSort = 2,  DataScope = "4", Status = 1, CreateTime = baseTime },
            new Role { RoleId = 3, RoleName = "编辑员",     RoleKey = "editor",   RoleSort = 3,  DataScope = "3", Status = 1, CreateTime = baseTime },
            // P16：门户角色 — customer 仅访问客户门户；supplier 仅访问供应商门户
            new Role { RoleId = 4, RoleName = "客户",       RoleKey = "customer", RoleSort = 10, DataScope = "4", Status = 1, CreateTime = baseTime },
            new Role { RoleId = 5, RoleName = "供应商",     RoleKey = "supplier", RoleSort = 11, DataScope = "4", Status = 1, CreateTime = baseTime }
        );

        // ── 用户（无 DeptId/PostId/RoleIds 字段） ─────────────
        context.Users.AddRange(
            // ── 种子账号密码统一为 Admin@123 ──────────────────────────────
            // 历史遗留：zhangsan/lisi/wangwu… 用 User@123、editor 用 Editor@123，
            // 而 Keycloak 的 realm JSON 给 zhangsan 种的是 Admin@123，
            // 导致"同一个用户名两个系统两套密码"，登录失败时极难判断原因。
            // 现在统一为 Admin@123（开发环境约定），生产环境请勿沿用。
            // wangwu 的 Status=0 仍然使它无法登录，与密码无关。
            new User { UserId = 1, UserName = "admin",      NickName = "超级管理员",     Email = "admin@octopus.com",      PhoneNumber = "13800000001", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),    CreateTime = baseTime.AddDays(-60) },
            new User { UserId = 2, UserName = "zhangsan",   NickName = "张三",           Email = "zhangsan@octopus.com",   PhoneNumber = "13800000002", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),     CreateTime = baseTime.AddDays(-30) },
            new User { UserId = 3, UserName = "lisi",       NickName = "李四",           Email = "lisi@octopus.com",       PhoneNumber = "13800000003", Sex = "0", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),     CreateTime = baseTime.AddDays(-20) },
            new User { UserId = 4, UserName = "wangwu",     NickName = "王五",           Email = "wangwu@octopus.com",     PhoneNumber = null,          Sex = "1", Status = 0, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),     CreateTime = baseTime.AddDays(-10) },
            new User { UserId = 5, UserName = "editor",     NickName = "编辑员",         Email = "editor@octopus.com",     PhoneNumber = "13800000005", Sex = "0", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),   CreateTime = baseTime.AddDays(-5) },
            // 公司B 海星科技专属员工：赵六，仅属于海星技术部，不在章鱼科技
            new User { UserId = 6, UserName = "zhaoliu",    NickName = "赵六(海星技术)", Email = "zhaoliu@haixing.com",    PhoneNumber = "13900000006", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"),     CreateTime = baseTime.AddDays(-3) }
        );

        // ── 字典类型 ──────────────────────────────────────────
        context.DictTypes.AddRange(
            new DictType { DictId = 1, DictName = "用户性别", DictTypeCode = "sys_user_sex",       Status = 1, Remark = "用户性别列表", CreateTime = baseTime },
            new DictType { DictId = 2, DictName = "菜单状态", DictTypeCode = "sys_show_hide",      Status = 1, Remark = "菜单状态列表", CreateTime = baseTime },
            new DictType { DictId = 3, DictName = "系统开关", DictTypeCode = "sys_normal_disable", Status = 1, Remark = "系统开关列表", CreateTime = baseTime }
        );

        // ── 字典数据 ──────────────────────────────────────────
        context.DictDatas.AddRange(
            new DictData { DictCode = 1, DictType = "sys_user_sex",       DictLabel = "男",   DictValue = "1", DictSort = 1, Status = 1, IsDefault = true,  CreateTime = baseTime },
            new DictData { DictCode = 2, DictType = "sys_user_sex",       DictLabel = "女",   DictValue = "0", DictSort = 2, Status = 1, IsDefault = false, CreateTime = baseTime },
            new DictData { DictCode = 3, DictType = "sys_user_sex",       DictLabel = "未知", DictValue = "2", DictSort = 3, Status = 1, IsDefault = false, CreateTime = baseTime },
            new DictData { DictCode = 4, DictType = "sys_show_hide",      DictLabel = "显示", DictValue = "1", DictSort = 1, Status = 1, IsDefault = true,  CreateTime = baseTime },
            new DictData { DictCode = 5, DictType = "sys_show_hide",      DictLabel = "隐藏", DictValue = "0", DictSort = 2, Status = 1, IsDefault = false, CreateTime = baseTime },
            new DictData { DictCode = 6, DictType = "sys_normal_disable", DictLabel = "正常", DictValue = "1", DictSort = 1, Status = 1, IsDefault = true,  CreateTime = baseTime },
            new DictData { DictCode = 7, DictType = "sys_normal_disable", DictLabel = "停用", DictValue = "0", DictSort = 2, Status = 1, IsDefault = false, CreateTime = baseTime }
        );

        // ── OIDC 客户端 ────────────────────────────────────────
        context.OidcClients.Add(new OidcClient
        {
            Id = "oa-client-001",
            ClientId = "octopus-oa-web",
            ClientName = "OctopusOA Web",
            ClientType = "public",
            RedirectUris = new List<string> { "http://localhost:5174/callback" },
            PostLogoutRedirectUris = new List<string> { "http://localhost:5174" },
            Status = 1,
            CreatedAt = baseTime.AddDays(-30)
        });
        context.OidcClients.Add(new OidcClient
        {
            Id = "plm-client-001",
            ClientId = "octopus-plm-web",
            ClientName = "OctopusPLM Web",
            ClientType = "public",
            RedirectUris = new List<string> { "http://localhost:5175/callback" },
            PostLogoutRedirectUris = new List<string> { "http://localhost:5175" },
            Status = 1,
            CreatedAt = baseTime.AddDays(-30)
        });
        context.OidcClients.Add(new OidcClient
        {
            Id = "crm-client-001",
            ClientId = "octopus-crm-web",
            ClientName = "OctopusCRM Web",
            ClientType = "public",
            RedirectUris = new List<string> { "http://localhost:5176/callback" },
            PostLogoutRedirectUris = new List<string> { "http://localhost:5176" },
            Status = 1,
            CreatedAt = baseTime.AddDays(-30)
        });

        // ── 公告 ──────────────────────────────────────────────
        context.Notices.AddRange(
            new Notice { NoticeId = 1, NoticeTitle = "系统升级通知",   NoticeType = "2", NoticeContent = "系统将于本周六进行升级维护，请提前做好准备。",           Status = 1, CreateBy = "admin",    CreateTime = baseTime.AddDays(-2) },
            new Notice { NoticeId = 2, NoticeTitle = "国庆节放假通知", NoticeType = "1", NoticeContent = "国庆节假期为10月1日至7日，共7天，请大家提前安排工作。", Status = 1, CreateBy = "admin",    CreateTime = baseTime.AddDays(-5) },
            new Notice { NoticeId = 3, NoticeTitle = "新员工入职培训", NoticeType = "1", NoticeContent = "请新员工于下周一上午9点到会议室参加入职培训。",           Status = 0, CreateBy = "zhangsan", CreateTime = baseTime.AddDays(-10) }
        );

        // ── 任务调度 ───────────────────────────────────────────
        context.Jobs.AddRange(
            new Job { JobId = 1, JobName = "清理过期Token", JobGroup = "SYSTEM", InvokeTarget = "CleanExpiredTokensJob", CronExpression = "0 0 2 * * *",   Status = 1, CreateTime = baseTime },
            new Job { JobId = 2, JobName = "同步用户缓存",  JobGroup = "SYSTEM", InvokeTarget = "SyncUserCacheJob",      CronExpression = "0 */30 * * * *", Status = 1, CreateTime = baseTime },
            new Job { JobId = 3, JobName = "生成月度报表",  JobGroup = "REPORT", InvokeTarget = "GenerateMonthlyReport", CronExpression = "0 0 6 1 * *",    Status = 0, CreateTime = baseTime }
        );

        // ── 系统配置 ───────────────────────────────────────────
        context.Configs.AddRange(
            new SysConfig { ConfigId = 1, ConfigName = "系统名称",          ConfigKey = "sys.name",         ConfigValue = "OctopusUMC", ConfigType = true,  Remark = "系统名称配置",    CreateTime = baseTime },
            new SysConfig { ConfigId = 2, ConfigName = "用户初始密码",      ConfigKey = "sys.user.initPwd", ConfigValue = "Admin@123",   ConfigType = true,  Remark = "新增用户初始密码", CreateTime = baseTime },
            new SysConfig { ConfigId = 3, ConfigName = "Token有效期(小时)", ConfigKey = "sys.token.expiry", ConfigValue = "24",         ConfigType = true,  Remark = "Token 有效时长", CreateTime = baseTime }
        );

        // ── 文件 ──────────────────────────────────────────────
        context.OssFiles.AddRange(
            new OssFile { OssId = 1, FileName = "avatar_admin.png",   OriginalName = "头像.png",        FileSuffix = ".png",  Url = "/uploads/avatar_admin.png",   Service = "local", CreateBy = "admin", CreateTime = baseTime.AddDays(-10) },
            new OssFile { OssId = 2, FileName = "report_2024q1.xlsx", OriginalName = "2024Q1报表.xlsx", FileSuffix = ".xlsx", Url = "/uploads/report_2024q1.xlsx", Service = "local", CreateBy = "admin", CreateTime = baseTime.AddDays(-5) }
        );

        // ── 操作日志 ───────────────────────────────────────────
        context.OperLogs.AddRange(
            // Status 约定与 OperLogFilter / 前端保持一致：0=正常，1=异常
            new OperLog { OperId = 1, Title = "用户管理", OperName = "admin",    OperUrl = "/api/system/user",      RequestMethod = "POST",   OperParam = "{\"userName\":\"test\"}", JsonResult = "{\"code\":200}", Status = 0, OperTime = baseTime.AddHours(-1), CostTime = 35 },
            new OperLog { OperId = 2, Title = "角色管理", OperName = "admin",    OperUrl = "/api/system/role/menu", RequestMethod = "POST",   OperParam = "{\"roleId\":2}",          JsonResult = "{\"code\":200}", Status = 0, OperTime = baseTime.AddHours(-2), CostTime = 22 },
            new OperLog { OperId = 3, Title = "用户管理", OperName = "zhangsan", OperUrl = "/api/system/user/3",    RequestMethod = "DELETE", OperParam = "{\"ids\":\"3\"}",         JsonResult = "{\"code\":500}", Status = 1, OperTime = baseTime.AddHours(-3), CostTime = 5, ErrorMsg = "权限不足" },
            new OperLog { OperId = 4, Title = "字典管理", OperName = "admin",    OperUrl = "/api/system/dict/type", RequestMethod = "POST",   OperParam = "{\"dictType\":\"test\"}", JsonResult = "{\"code\":200}", Status = 0, OperTime = baseTime.AddHours(-5), CostTime = 18 },
            new OperLog { OperId = 5, Title = "菜单管理", OperName = "admin",    OperUrl = "/api/system/menu",      RequestMethod = "PUT",    OperParam = "{\"menuId\":100}",        JsonResult = "{\"code\":200}", Status = 0, OperTime = baseTime.AddHours(-8), CostTime = 41 }
        );

        // ── 访问日志 ───────────────────────────────────────────
        context.LoginInfos.AddRange(
            new LoginInfo { InfoId = 1, UserName = "admin",    Ipaddr = "192.168.1.1",  LoginLocation = "内网IP", Browser = "Chrome 120",  Os = "macOS",   Status = 1, Msg = "登录成功",        LoginTime = baseTime.AddHours(-1) },
            new LoginInfo { InfoId = 2, UserName = "zhangsan", Ipaddr = "192.168.1.2",  LoginLocation = "内网IP", Browser = "Edge 120",    Os = "Windows", Status = 1, Msg = "登录成功",        LoginTime = baseTime.AddHours(-2) },
            new LoginInfo { InfoId = 3, UserName = "unknown",  Ipaddr = "110.23.45.67", LoginLocation = "北京市", Browser = "Firefox 121", Os = "Linux",   Status = 0, Msg = "用户名或密码错误", LoginTime = baseTime.AddHours(-3) },
            new LoginInfo { InfoId = 4, UserName = "lisi",     Ipaddr = "192.168.1.3",  LoginLocation = "内网IP", Browser = "Safari 17",   Os = "iOS",     Status = 1, Msg = "登录成功",        LoginTime = baseTime.AddHours(-6) },
            new LoginInfo { InfoId = 5, UserName = "admin",    Ipaddr = "192.168.1.1",  LoginLocation = "内网IP", Browser = "Chrome 120",  Os = "macOS",   Status = 1, Msg = "退出成功",        LoginTime = baseTime.AddHours(-12) }
        );

        // SaveChanges 第一批（主实体，无外键依赖）
        context.SaveChanges();

        // ── UserDept 关联 ──────────────────────────────────────
        //
        // 多公司场景说明：
        //   张三(zhangsan, UserId=2) 跨公司兼任：
        //     ① A公司-章鱼科技-技术部(DeptId=3) [主部门, 职位:技术总监]
        //     ② B公司-海星科技-技术部(DeptId=10)[兼职, 职位:工程师]
        //
        //   赵六(zhaoliu, UserId=6) 仅属于 B 公司：
        //     ① B公司-海星科技-技术部(DeptId=10)[主部门, 职位:工程师]
        //
        //   数据权限查询示意：
        //     ?deptId=3  → A公司技术部 → [张三(主), 李四]        (zhangsan.DeptId=3显示)
        //     ?deptId=10 → B公司技术部 → [张三(兼), 赵六(主)]    (zhangsan.DeptId=3显示, zhaoliu.DeptId=10显示)
        //     ?deptId=11 → B公司市场部 → []  (暂无人员)
        //
        context.UserDepts.AddRange(
            // A公司各部门
            new UserDept { UserId = 1, DeptId = 2,  PostId = 1,    IsPrimary = true  }, // admin → A公司总裁办, 董事长
            new UserDept { UserId = 2, DeptId = 3,  PostId = 3,    IsPrimary = true  }, // zhangsan → A公司技术部, 技术总监 [主]
            new UserDept { UserId = 3, DeptId = 3,  PostId = 4,    IsPrimary = true  }, // lisi → A公司技术部, 工程师
            new UserDept { UserId = 4, DeptId = 4,  PostId = null, IsPrimary = true  }, // wangwu → A公司市场部, 无职位
            new UserDept { UserId = 5, DeptId = 5,  PostId = 4,    IsPrimary = true  }, // editor → A公司行政部, 工程师
            // B公司各部门
            new UserDept { UserId = 2, DeptId = 10, PostId = 4,    IsPrimary = false }, // zhangsan → B公司技术部, 工程师 [兼职副部门]
            new UserDept { UserId = 6, DeptId = 10, PostId = 4,    IsPrimary = true  }  // zhaoliu → B公司技术部, 工程师 [仅属于B公司]
        );

        // ── UserRole 关联 ──────────────────────────────────────
        // admin(UserId=1)：超级管理员(RoleId=1)
        // zhangsan(UserId=2)：普通用户(RoleId=2)
        // lisi(UserId=3)：普通用户(RoleId=2) + 编辑员(RoleId=3)
        // wangwu(UserId=4)：编辑员(RoleId=3)
        // editor(UserId=5)：编辑员(RoleId=3)
        // zhaoliu(UserId=6)：普通用户(RoleId=2) [B公司专属员工]
        context.UserRoles.AddRange(
            new UserRole { UserId = 1, RoleId = 1 },
            new UserRole { UserId = 2, RoleId = 2 },
            new UserRole { UserId = 3, RoleId = 2 },
            new UserRole { UserId = 3, RoleId = 3 },
            new UserRole { UserId = 4, RoleId = 3 },
            new UserRole { UserId = 5, RoleId = 3 },
            new UserRole { UserId = 6, RoleId = 2 }
        );

        // ── RoleMenu 关联 ──────────────────────────────────────
        // 超级管理员(RoleId=1)：所有关键菜单
        var adminMenuIds = new long[] { 1,2,3,4,10,11,12,100,101,102,103,104,105,110,111,112,113,120,121,122,123,124,125,1001,1002,1003,1004,1005,1006,1011,1012,1013,1014,1041,1042,1043,1044 };
        foreach (var menuId in adminMenuIds)
            context.RoleMenus.Add(new RoleMenu { RoleId = 1, MenuId = menuId });

        // 普通用户(RoleId=2)：最小权限——工作台 + 个人中心（管理页面一概不授）
        // 注意：个人中心是前端固定入口（/profile），不需要菜单授权。
        var commonMenuIds = new long[] { 1, 10 };
        foreach (var menuId in commonMenuIds)
            context.RoleMenus.Add(new RoleMenu { RoleId = 2, MenuId = menuId });

        // 编辑员(RoleId=3)：工作台 + 只读型管理页（用户/机构/职位）
        // F 按钮仅授「用户新增/修改」——删除、重置密码等敏感操作不授。
        var editorMenuIds = new long[] { 1, 10, 2, 100, 101, 102, 1002, 1003 };
        foreach (var menuId in editorMenuIds)
            context.RoleMenus.Add(new RoleMenu { RoleId = 3, MenuId = menuId });

        // 客户/供应商(RoleId=4/5)：仅工作台（管理端不应有可见入口）
        foreach (var roleId in new long[] { 4, 5 })
            foreach (var menuId in new long[] { 1, 10 })
                context.RoleMenus.Add(new RoleMenu { RoleId = roleId, MenuId = menuId });

        // SaveChanges 第二批（关联表）
        context.SaveChanges();
    }

    /// <summary>
    /// 易尤集团 → 易潮玩组织架构（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）。
    /// 幂等：根节点 DeptId=500 存在即跳过；独立 ID 段 500+ 避开既有 1-11/100-107。
    /// 只加部门，不改既有公司/人员归属，零破坏。
    /// </summary>
    public static void SeedCompanyProfileDepts(ApplicationDbContext context)
    {
        const long markerId = 500; // 易尤集团根节点
        if (context.Depts.Any(d => d.DeptId == markerId)) return;

        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var (id, parentId, name, order) in DemoCompanyProfile.Departments)
        {
            context.Depts.Add(new Dept
            {
                DeptId = id, ParentId = parentId, DeptName = name,
                OrderNum = order, Status = 1, CreateTime = baseTime
            });
        }
        context.SaveChanges();
    }

    // 服装行业身份种子：生产部 + 5 个车间组 + 6 个组长用户 + 服装工种职位
    // 设计：幂等 — 用 marker 检测（DeptId=100=生产部 是否存在）；独立 ID 段(100+) 避免冲突。
    public static void SeedGarmentIdentity(ApplicationDbContext context)
    {
        // marker：生产部存在则视为已植入
        if (context.Depts.Any(d => d.DeptId == 100)) return;

        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // ── 部门：章鱼科技下挂"生产部" + 5 子部门(A/B/C/D/L 组)；L 组下再挂 2 个子组（104/105）
        context.Depts.AddRange(
            new Dept { DeptId = 100, ParentId = 1,   DeptName = "生产部",       OrderNum = 5, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 101, ParentId = 100, DeptName = "A组(车缝)",   OrderNum = 1, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 102, ParentId = 100, DeptName = "B组(车缝)",   OrderNum = 2, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 103, ParentId = 100, DeptName = "C组(车缝)",   OrderNum = 3, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 104, ParentId = 100, DeptName = "D组(车缝)",   OrderNum = 4, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 105, ParentId = 100, DeptName = "L组(车缝)",   OrderNum = 5, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 106, ParentId = 105, DeptName = "L组-104",  OrderNum = 1, Status = 1, CreateTime = baseTime },
            new Dept { DeptId = 107, ParentId = 105, DeptName = "L组-105", OrderNum = 2, Status = 1, CreateTime = baseTime }
        );

        // ── 服装行业职位（PostId 100+）
        context.Posts.AddRange(
            new Post { PostId = 100, PostName = "生产经理",  PostCode = "prod_mgr",   PostSort = 100, Status = 1, CreateTime = baseTime },
            new Post { PostId = 101, PostName = "车间组长",  PostCode = "team_lead",  PostSort = 101, Status = 1, CreateTime = baseTime },
            new Post { PostId = 102, PostName = "车缝工",    PostCode = "sewer",      PostSort = 102, Status = 1, CreateTime = baseTime },
            new Post { PostId = 103, PostName = "裁床工",    PostCode = "cutter",     PostSort = 103, Status = 1, CreateTime = baseTime },
            new Post { PostId = 104, PostName = "熨烫工",    PostCode = "ironer",     PostSort = 104, Status = 1, CreateTime = baseTime },
            new Post { PostId = 105, PostName = "质检工",    PostCode = "qc",         PostSort = 105, Status = 1, CreateTime = baseTime }
        );

        // ── 6 名真实组长用户（UserId 100+）
        context.Users.AddRange(
            new User { UserId = 100, UserName = "worker100", NickName = "员工100", Email = "worker100@example.invalid", PhoneNumber = "13900100001", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"), CreateTime = baseTime.AddDays(-365) },
            new User { UserId = 101, UserName = "worker101",  NickName = "员工101", Email = "worker101@example.invalid",  PhoneNumber = "13900100002", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"), CreateTime = baseTime.AddDays(-365) },
            new User { UserId = 102, UserName = "worker102", NickName = "员工102", Email = "worker102@example.invalid", PhoneNumber = "13900100003", Sex = "0", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"), CreateTime = baseTime.AddDays(-365) },
            new User { UserId = 103, UserName = "worker103",  NickName = "员工103", Email = "worker103@example.invalid",  PhoneNumber = "13900100004", Sex = "0", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"), CreateTime = baseTime.AddDays(-365) },
            new User { UserId = 104, UserName = "worker104",     NickName = "员工104",   Email = "worker104@example.invalid",     PhoneNumber = "13900100005", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"), CreateTime = baseTime.AddDays(-365) },
            new User { UserId = 105, UserName = "worker105",   NickName = "员工105", Email = "worker105@example.invalid",   PhoneNumber = "13900100006", Sex = "1", Status = 1, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin@123"), CreateTime = baseTime.AddDays(-365) }
        );

        // SaveChanges 主实体后再做关联
        context.SaveChanges();

        // ── UserDept：组长 → 各自的车间子部门 + 车间组长职位
        context.UserDepts.AddRange(
            new UserDept { UserId = 100, DeptId = 101, PostId = 101, IsPrimary = true }, // worker100 → A组, 车间组长
            new UserDept { UserId = 101, DeptId = 102, PostId = 101, IsPrimary = true }, // worker101 → B组, 车间组长
            new UserDept { UserId = 102, DeptId = 103, PostId = 101, IsPrimary = true }, // worker102 → C组, 车间组长
            new UserDept { UserId = 103, DeptId = 104, PostId = 101, IsPrimary = true }, // worker103 → D组, 车间组长
            new UserDept { UserId = 104, DeptId = 106, PostId = 101, IsPrimary = true }, // worker104 → L组-104, 车间组长
            new UserDept { UserId = 105, DeptId = 107, PostId = 101, IsPrimary = true }  // worker105 → L组-105, 车间组长
        );

        // ── UserRole：6 名组长统一普通用户角色（RoleId=2 普通用户；OA 端 oa_manager 在 OA 同步时映射）
        context.UserRoles.AddRange(
            new UserRole { UserId = 100, RoleId = 2 },
            new UserRole { UserId = 101, RoleId = 2 },
            new UserRole { UserId = 102, RoleId = 2 },
            new UserRole { UserId = 103, RoleId = 2 },
            new UserRole { UserId = 104, RoleId = 2 },
            new UserRole { UserId = 105, RoleId = 2 }
        );

        context.SaveChanges();
    }
}

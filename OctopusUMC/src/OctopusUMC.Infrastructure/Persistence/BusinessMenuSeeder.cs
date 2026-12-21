using OctopusUMC.Core.Domain.Entities;

namespace OctopusUMC.Infrastructure.Persistence;

/// <summary>
/// 业务系统菜单登记（MENU_UPGRADE_PLAN P0）。
///
/// 把 8 个业务系统前端硬编码的菜单与权限码登记到 UMC 菜单表，使角色授权界面
/// 能按系统配置。菜单归属用 <see cref="Menu.SystemCode"/> 区分，ID 段独立分配。
///
/// 幂等：每个系统以根节点 MenuId 为 marker，已存在则跳过该系统，可安全重复执行。
/// 只登记数据，不改变任何业务系统行为——各系统仍用本地菜单渲染，
/// 直到 P1/P2 才切到 UMC 下发。
/// </summary>
public static class BusinessMenuSeeder
{
    private sealed record MenuDef(string Group, string Name, string Path, string[] Perms);
    private sealed record SystemDef(
        string Code, string Name, long RootId, long GroupBase, long MenuBase, long ButtonBase,
        MenuDef[] Menus, string[] ExtraPerms);

    private static readonly SystemDef[] Systems =
    [
        new("wms", "WMS 仓储", 20000, 20100, 21000, 22000,
        [
            new("工作", "库存看板", "/home", []),
            new("工作", "跨境工作台", "/cross-border-dashboard", []),
            new("仓库", "仓库管理", "/warehouse", ["wms:master:manage"]),
            new("仓库", "库存查询", "/inventory", ["wms:inventory:adjust", "wms:measurement:manage"]),
            new("作业", "入库管理", "/inbound", ["wms:inbound:manage"]),
            new("作业", "出库管理", "/outbound", ["wms:outbound:manage"]),
            new("作业", "盘点管理", "/stocktake", ["wms:stocktake:manage"]),
            new("跨境主数据", "商品跨境档案", "/customs-products", []),
            new("跨境主数据", "平台 SKU 映射", "/sku-mappings", []),
            new("头程与入库", "头程运输单", "/headway", ["wms:fulfillment:manage"]),
            new("头程与入库", "ASN 预约到货", "/asn", []),
            new("头程与入库", "装箱单", "/packing/lists", []),
            new("头程与入库", "提单", "/packing/bills", []),
            new("库存与仓内", "跨境库存总览", "/cross-border-stock", []),
            new("库存与仓内", "库存流水账", "/stock-ledger", []),
            new("库存与仓内", "序列号追溯", "/serials", ["wms:serial:manage"]),
            new("库存与仓内", "贴标换标作业", "/serials/orders", []),
            new("库存与仓内", "补货建议", "/replenishment", ["wms:replenishment:manage"]),
            new("库存与仓内", "多渠道库存共享", "/inventory-share", []),
            new("履约与出库", "履约路由", "/fulfillment", []),
            new("履约与出库", "国际面单", "/shipping-labels", []),
            new("履约与出库", "物流轨迹", "/tracking", ["wms:tracking:manage"]),
            new("履约与出库", "轨迹异常告警", "/tracking/alerts", []),
            new("履约与出库", "出库拦截与合拆单", "/outbound-intercept", []),
            new("税费与合规", "报关报检单据", "/customs-documents", ["wms:customs:manage"]),
            new("税费与合规", "关税税率表", "/tax/rates", []),
            new("税费与合规", "禁限运规则", "/compliance/rules", []),
            new("税费与合规", "清关单", "/customs-clearance", []),
            new("税费与合规", "清关异常单", "/customs-clearance/exceptions", []),
            new("逆向物流", "退货授权 RMA", "/rma", ["wms:rma:manage"]),
            new("逆向物流", "退货质检分级", "/qc", ["wms:qc:manage"]),
            new("计费与系统", "仓储计费引擎", "/billing", ["wms:billing:manage"]),
            new("计费与系统", "多币种汇率", "/currency/rates", []),
            new("计费与系统", "双金额台账", "/currency/amounts", []),
            new("计费与系统", "单据文档中心", "/documents", ["wms:documents:manage"]),
            new("计费与系统", "审计与告警中心", "/audit", ["wms:audit:manage"]),
            new("计费与系统", "数据权限范围", "/permissions", ["wms:scope:manage"]),
        ], ["wms:movement:manage"]),

        new("oa", "OA 办公", 30000, 30100, 31000, 32000,
        [
            new("工作", "首页", "/home", []),
            new("工作", "待我审批", "/approval/pending", []),
            new("工作", "我的申请", "/approval/mine", []),
            new("工作", "发起申请", "/approval/apply", ["oa:request:use"]),
            new("审批中心", "待我处理", "/flow/pending", []),
            new("审批中心", "发起流程", "/flow/apply", []),
            new("审批中心", "我的申请", "/flow/mine", []),
            new("应用", "公告中心", "/notice/list", []),
            new("应用", "通讯录", "/contact", []),
            new("应用", "我的考勤", "/attendance/mine", ["oa:attendance:check"]),
            new("应用", "会议室预订", "/meeting/calendar", ["oa:meeting:book"]),
            new("应用", "我的预订", "/meeting/mine", []),
            new("管理", "流程模板", "/approval/template", ["oa:template:edit"]),
            new("管理", "流程定义", "/flow/definitions", ["oa:flow:design"]),
            new("管理", "全部审批", "/approval/all", ["oa:approval:all"]),
            new("管理", "考勤统计", "/attendance/stats", ["oa:attendance:stats"]),
            new("管理", "班次管理", "/attendance/shift", ["oa:attendance:rule"]),
            new("管理", "考勤规则", "/attendance/rule", []),
            new("管理", "会议室管理", "/meeting/room", ["oa:meeting:room"]),
            new("管理", "职员管理", "/employee/list", ["oa:employee:read", "oa:employee:manage", "oa:employee:review"]),
            new("管理", "用户管理", "/admin/user", ["oa:user:role"]),
            new("个人", "个人中心", "/profile", []),
        ], []),

        new("mes", "MES 制造", 40000, 40100, 41000, 42000,
        [
            new("工作", "生产看板", "/home", []),
            new("采购", "供应商管理", "/supplier", ["mes:supplier:manage"]),
            new("采购", "采购订单", "/purchase", ["mes:purchase:manage"]),
            new("生产", "工单管理", "/workorder", ["mes:workorder:manage"]),
            new("生产", "服装春夏排程", "/garment-schedule", ["mes:schedule:manage"]),
            new("生产", "通用生产排程", "/scheduling", []),
            new("生产", "PLM 同步管理", "/plm-sync", ["mes:product:manage"]),
            new("生产", "车间组管理", "/garment-team", ["mes:team:manage"]),
            new("生产", "设备 OEE", "/oee", []),
        ], ["mes:production-order:manage"]),

        new("oms", "OMS 订单", 50000, 50100, 51000, 52000,
        [
            new("总览", "订单概览", "/home", []),
            new("渠道", "渠道与店铺", "/channels", ["oms:channel:manage"]),
            new("渠道", "SKU 映射", "/mappings", []),
            new("订单", "订单管理", "/orders", ["oms:order:manage", "oms:catalog:manage"]),
            new("订单", "订单规则", "/order-rules", ["oms:rule:manage"]),
            new("订单", "库存规则", "/inventory", ["oms:inventory:manage"]),
            new("订单", "风控复核", "/risk", ["oms:risk:manage"]),
            new("订单", "售后管理", "/after-sales", ["oms:aftersale:manage", "oms:refund:approve"]),
        ], []),

        new("plm", "PLM 产品", 60000, 60100, 61000, 62000,
        [
            new("商品", "商品列表", "/plm/product", ["plm:product:manage", "plm:product:review"]),
            new("类目", "类目管理", "/plm/category/manage", ["plm:category:manage"]),
            new("类目", "类目模型", "/plm/category-model", []),
            new("渠道", "渠道映射", "/plm/channel", ["plm:channel:manage"]),
            new("设计", "制造版本管理", "/plm/manufacturing", ["plm:bom-template:manage", "plm:bom-template:apply", "plm:bom-template:extract"]),
            new("设计", "物料库", "/plm/material", ["plm:material:manage"]),
            new("系统", "模型管理", "/plm/system/model", ["plm:vector:admin"]),
            new("个人", "个人中心", "/plm/profile", []),
        ], []),

        new("fin", "FIN 财务", 70000, 70100, 71000, 72000,
        [
            new("总览", "财务概览", "/home", []),
            new("账务", "凭证管理", "/vouchers", ["fin:voucher:read", "fin:voucher:write", "fin:voucher:post", "fin:voucher:void"]),
            new("账务", "会计科目", "/accounts", ["fin:account:read", "fin:account:manage"]),
            new("往来", "应收应付", "/ar-ap", ["fin:ar:read", "fin:ar:receipt", "fin:ap:read", "fin:ap:payment"]),
            new("期末", "会计期间", "/periods", ["fin:period:read", "fin:period:close"]),
            new("期末", "财务报表", "/reports", ["fin:report:read"]),
        ], ["fin:tax:read", "fin:tax:manage", "fin:bank:read", "fin:bank:manage", "fin:profitcenter:read", "fin:profitcenter:manage"]),

        new("crm", "CRM 客户", 80000, 80100, 81000, 82000,
        [
            new("工作", "工作台", "/home", []),
            new("销售", "客户管理", "/customer", ["crm:customer:manage"]),
            new("销售", "跟进日志", "/follow-up-log", []),
            new("销售", "询盘管理", "/inquiry", ["crm:inquiry:manage"]),
            new("销售", "报价管理", "/quote", ["crm:quote:manage"]),
            new("销售", "定价规则", "/pricing/rules", []),
            new("销售", "合同管理", "/contract", ["crm:contract:manage"]),
            new("分析", "销售流程看板", "/sales-workbench", []),
            new("分析", "全链路 BI 看板", "/bi", ["crm:payment:manage"]),
        ], []),

        new("hrm", "HRM 人力", 90000, 90100, 91000, 92000,
        [
            new("总览", "人力概览", "/home", []),
            new("组织", "员工档案", "/employees", ["hrm:employee:manage"]),
            new("薪酬绩效", "薪资核算", "/payroll", ["hrm:payroll:manage"]),
            new("薪酬绩效", "假期与绩效", "/leave-kpi", ["hrm:leave:adjust", "hrm:kpi:manage"]),
        ], []),
    ];

    public static void Seed(ApplicationDbContext context)
    {
        foreach (var sys in Systems)
        {
            // 幂等：每个系统独立 marker，部分失败后重启可补齐其余系统
            if (context.Menus.Any(m => m.MenuId == sys.RootId)) continue;

            var added = new List<Menu>
            {
                new()
                {
                    MenuId = sys.RootId, ParentId = 0, SystemCode = sys.Code,
                    MenuName = sys.Name, MenuType = "M", Path = sys.Code,
                    OrderNum = 0, Status = 1, Visible = true,
                },
            };

            var groupIds = new Dictionary<string, long>();
            var nextGroup = sys.GroupBase;
            var nextMenu = sys.MenuBase;
            var nextButton = sys.ButtonBase;

            foreach (var group in sys.Menus.Select(m => m.Group).Distinct())
            {
                var id = nextGroup++;
                groupIds[group] = id;
                added.Add(new Menu
                {
                    MenuId = id, ParentId = sys.RootId, SystemCode = sys.Code,
                    MenuName = group, MenuType = "M", Path = "",
                    OrderNum = added.Count, Status = 1, Visible = true,
                });
            }

            foreach (var item in sys.Menus)
            {
                var menuId = nextMenu++;
                added.Add(new Menu
                {
                    MenuId = menuId, ParentId = groupIds[item.Group], SystemCode = sys.Code,
                    MenuName = item.Name, MenuType = "C", Path = item.Path,
                    OrderNum = added.Count, Status = 1, Visible = true,
                });

                foreach (var perm in item.Perms.Distinct())
                    added.Add(new Menu
                    {
                        MenuId = nextButton++, ParentId = menuId, SystemCode = sys.Code,
                        MenuName = perm, MenuType = "F", Path = "", Permission = perm,
                        OrderNum = 0, Status = 1, Visible = false,
                    });
            }

            foreach (var perm in sys.ExtraPerms.Distinct())
                added.Add(new Menu
                {
                    MenuId = nextButton++, ParentId = sys.RootId, SystemCode = sys.Code,
                    MenuName = perm, MenuType = "F", Path = "", Permission = perm,
                    OrderNum = 0, Status = 1, Visible = false,
                });

            context.Menus.AddRange(added);
            context.SaveChanges();

            // admin 授权全部业务菜单；其它平台角色默认不授，待管理员在角色界面勾选。
            // 不自动给 editor/common 是有意的：P0 阶段这些系统还没切到 UMC 下发，
            // 预先授权会在 P1 切换瞬间改变可见范围，必须让管理员显式确认。
            var admin = context.Roles.FirstOrDefault(r => r.RoleKey == "admin");
            if (admin is not null)
            {
                context.RoleMenus.AddRange(added.Select(m => new RoleMenu
                {
                    RoleId = admin.RoleId, MenuId = m.MenuId,
                }));
                context.SaveChanges();
            }
        }

        EnsureIncrementalMenus(context);
        EnsureProductionWarehouseMenus(context);
        EnsureHrmPagePermissions(context);
    }

    /// <summary>
    /// YE-35 生产仓（蔡明）菜单增量：新建「生产仓」分组（20111），登记看板 + 五大环节作业页
    /// （21101-21106）与写权限按钮 wms:production:manage（22101）。按 SystemCode+Path 判重，幂等；
    /// admin 自动授权，仓库主管角色由 DbSeeder.SeedYiYouAccounts 按岗位白名单授权。
    /// 与既有 WMS 菜单（21001-21037 / 按钮 22001+）ID 段隔离，不冲突。
    /// </summary>
    private static void EnsureProductionWarehouseMenus(ApplicationDbContext context)
    {
        const long rootId = 20000;
        if (!context.Menus.Any(m => m.MenuId == rootId)) return; // WMS 根节点未落地，等下次完整种子
        var admin = context.Roles.FirstOrDefault(r => r.RoleKey == "admin");
        var added = new List<Menu>();

        // 分组「生产仓」（20111）：不存在则新建（支持新建分组）。
        var group = context.Menus.FirstOrDefault(m => m.SystemCode == "wms"
            && m.ParentId == rootId && m.MenuType == "M" && m.MenuName == "生产仓");
        if (group is null)
        {
            var gid = context.Menus.Any(m => m.MenuId == 20111) ? 0 : 20111;
            group = new Menu
            {
                MenuId = gid, ParentId = rootId, SystemCode = "wms", MenuName = "生产仓",
                MenuType = "M", Path = "", OrderNum = 11, Status = 1, Visible = true,
            };
            context.Menus.Add(group);
            context.SaveChanges();
            added.Add(group);
        }

        var pages = new (long MenuId, string Name, string Path)[]
        {
            (21101, "生产仓看板", "/production-board"),
            (21102, "上架作业", "/putaway"),
            (21103, "齐套发料", "/production-picking"),
            (21104, "线边补料", "/line-side"),
            (21105, "退料与余料", "/material-return"),
            (21106, "循环盘点", "/cycle-count"),
        };
        long boardMenuId = 0;
        foreach (var (menuId, name, path) in pages)
        {
            var existing = context.Menus.FirstOrDefault(m => m.SystemCode == "wms" && m.Path == path);
            if (existing is not null)
            {
                if (path == "/production-board") boardMenuId = existing.MenuId;
                continue;
            }
            var id = context.Menus.Any(m => m.MenuId == menuId) ? 0 : menuId;
            var menu = new Menu
            {
                MenuId = id, ParentId = group.MenuId, SystemCode = "wms", MenuName = name,
                MenuType = "C", Path = path, OrderNum = 99, Status = 1, Visible = true,
            };
            context.Menus.Add(menu);
            context.SaveChanges();
            added.Add(menu);
            if (path == "/production-board") boardMenuId = menu.MenuId;
        }

        // 写权限按钮 wms:production:manage（22101），挂在生产仓看板下。
        const string perm = "wms:production:manage";
        if (!context.Menus.Any(m => m.SystemCode == "wms" && m.Permission == perm))
        {
            var id = context.Menus.Any(m => m.MenuId == 22101) ? 0 : 22101;
            var button = new Menu
            {
                MenuId = id, ParentId = boardMenuId, SystemCode = "wms", MenuName = perm,
                MenuType = "F", Path = "", Permission = perm, OrderNum = 0, Status = 1, Visible = false,
            };
            context.Menus.Add(button);
            context.SaveChanges();
            added.Add(button);
        }

        if (admin is not null)
        {
            foreach (var m in added)
                if (!context.RoleMenus.Any(rm => rm.RoleId == admin.RoleId && rm.MenuId == m.MenuId))
                    context.RoleMenus.Add(new RoleMenu { RoleId = admin.RoleId, MenuId = m.MenuId });
            context.SaveChanges();
        }
    }

    /// <summary>
    /// HRM 页面权限：UMC 菜单只授给 admin / yiyi_admin，但此前 C 菜单没有权限码，
    /// 导致 HRM 路由没有 meta.perm、读接口也全员开放。这里为 C 菜单补页面查看码，
    /// 页面授权与 my-perms/token claims 使用同一来源。
    /// </summary>
    private static void EnsureHrmPagePermissions(ApplicationDbContext context)
    {
        var pagePermissions = new Dictionary<string, string>
        {
            ["/home"] = "hrm:home:view",
            ["/employees"] = "hrm:employee:view",
            ["/payroll"] = "hrm:payroll:view",
            ["/leave-kpi"] = "hrm:leave-kpi:view",
        };
        var pages = context.Menus
            .Where(m => m.SystemCode == "hrm" && m.MenuType == "C").ToList();
        foreach (var page in pages)
            if (pagePermissions.TryGetValue(page.Path, out var permission) && page.Permission != permission)
                page.Permission = permission;
        context.SaveChanges();
    }

    /// <summary>
    /// 存量库增量补齐：给已存在根节点的系统补登记后续新增的菜单项（如 CRM「销售流程看板」）。
    /// 固定使用 81007 段（CRM 菜单 81001+；82000+ 为按钮段，不冲突），按 SystemCode+Path 判重，幂等；
    /// 管理员角色自动授权，其余角色由各自授权逻辑（如易尤业务员按 SystemCode 授权）覆盖。
    /// </summary>
    private static void EnsureIncrementalMenus(ApplicationDbContext context)
    {
        var incremental = new (string SystemCode, long RootId, long MenuId, string Group, string Name, string Path)[]
        {
            ("crm", 80000, 81007, "分析", "销售流程看板", "/sales-workbench"),
            ("crm", 80000, 81008, "销售", "跟进日志", "/follow-up-log"),
            ("crm", 80000, 81009, "销售", "定价规则", "/pricing/rules"),
            // YE-34 盲盒采购询价：工作台 + 询价 / 模具 / 来料检验 / 供应商绩效
            ("mes", 40000, 41010, "工作", "采购工作台", "/buyer-workbench"),
            ("mes", 40000, 41011, "工作", "MC 物控工作台", "/mc-workbench"),
            ("mes", 40000, 41012, "采购", "询价管理", "/rfq"),
            ("mes", 40000, 41013, "采购", "模具台账", "/tooling"),
            ("mes", 40000, 41014, "采购", "来料检验", "/iqc"),
            ("mes", 40000, 41015, "采购", "供应商绩效", "/supplier-scorecard"),
            ("mes", 40000, 41009, "生产", "MRP 物料需求计划", "/mrp"),
        };
        var admin = context.Roles.FirstOrDefault(r => r.RoleKey == "admin");
        foreach (var item in incremental)
        {
            if (!context.Menus.Any(m => m.MenuId == item.RootId)) continue; // 该系统连根节点都没有：等下次完整种子
            if (context.Menus.Any(m => m.SystemCode == item.SystemCode && m.Path == item.Path)) continue;

            var group = context.Menus.FirstOrDefault(m => m.SystemCode == item.SystemCode
                && m.ParentId == item.RootId && m.MenuType == "M" && m.MenuName == item.Group);
            if (group is null) continue;

            var id = context.Menus.Any(m => m.MenuId == item.MenuId) ? 0 : item.MenuId;
            var menu = new Menu
            {
                MenuId = id, ParentId = group.MenuId, SystemCode = item.SystemCode,
                MenuName = item.Name, MenuType = "C", Path = item.Path,
                OrderNum = 99, Status = 1, Visible = true,
            };
            context.Menus.Add(menu);
            context.SaveChanges();

            if (admin is not null && !context.RoleMenus.Any(rm => rm.RoleId == admin.RoleId && rm.MenuId == menu.MenuId))
                context.RoleMenus.Add(new RoleMenu { RoleId = admin.RoleId, MenuId = menu.MenuId });
            context.SaveChanges();
        }
    }
}

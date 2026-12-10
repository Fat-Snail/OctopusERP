using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Services;
using OctopusWMS.Api.Services;
using System.Security.Claims;

namespace OctopusWMS.Api.Controllers;

/// <summary>
/// WMS 访问控制查询接口。
///
/// <c>my-perms</c> 是按钮门禁的事实源；<c>my-menus</c> 是侧边栏菜单的事实源，
/// 优先取 UMC 下发，UMC 不可达时回退到本地清单（fail-open，不把用户锁在系统外）。
/// </summary>
[ApiController]
[Authorize]
[Route("api/wms")]
public class WmsAccessController(
    WmsPermissionService perms,
    UmcMenuService menus,
    UmcMenuCache menuCache) : ControllerBase
{
    private const string SystemCode = "wms";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    /// <summary>当前用户权限清单</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }

    /// <summary>
    /// 当前用户的侧边栏菜单（扁平节点，前端按 parentId 构树）。
    /// source=umc 表示来自 UMC 配置；source=local 表示 UMC 不可达时的本地兜底。
    /// </summary>
    [HttpGet("my-menus")]
    public async Task<IActionResult> MyMenus(CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null)
            return Ok(new { code = 200, msg = "ok", data = new { source = "anonymous", menus = LocalMenus() } });

        var cached = menuCache.Get(SystemCode, userId.Value);
        if (cached is not null)
            return Ok(new { code = 200, msg = "ok", data = new { source = "umc", menus = cached } });

        var fromUmc = await menus.GetMyMenusAsync(SystemCode, userId.Value, ct);
        if (fromUmc is not null && fromUmc.Count > 0)
        {
            menuCache.Set(SystemCode, userId.Value, fromUmc, CacheTtl);
            return Ok(new { code = 200, msg = "ok", data = new { source = "umc", menus = fromUmc } });
        }

        return Ok(new { code = 200, msg = "ok", data = new { source = "local", menus = LocalMenus() } });
    }

    private long? CurrentUserId()
    {
        var raw = User.FindFirst("sub")?.Value
                  ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(raw, out var id) ? id : null;
    }

    /// <summary>本地兜底菜单，与前端 SubMenu.vue 的历史硬编码一致。</summary>
    internal static List<object> LocalMenus()
    {
        var groups = new (string Group, string[] Items)[]
        {
            ("工作", ["库存看板|/home", "跨境工作台|/cross-border-dashboard"]),
            ("仓库", ["仓库管理|/warehouse", "库存查询|/inventory"]),
            ("作业", ["入库管理|/inbound", "出库管理|/outbound", "盘点管理|/stocktake"]),
            ("跨境主数据", ["商品跨境档案|/customs-products", "平台 SKU 映射|/sku-mappings"]),
            ("头程与入库", ["头程运输单|/headway", "ASN 预约到货|/asn", "装箱单|/packing/lists", "提单|/packing/bills"]),
            ("库存与仓内", ["跨境库存总览|/cross-border-stock", "库存流水账|/stock-ledger", "序列号追溯|/serials", "贴标换标作业|/serials/orders", "补货建议|/replenishment", "多渠道库存共享|/inventory-share"]),
            ("履约与出库", ["履约路由|/fulfillment", "国际面单|/shipping-labels", "物流轨迹|/tracking", "轨迹异常告警|/tracking/alerts", "出库拦截与合拆单|/outbound-intercept"]),
            ("税费与合规", ["报关报检单据|/customs-documents", "关税税率表|/tax/rates", "禁限运规则|/compliance/rules", "清关单|/customs-clearance", "清关异常单|/customs-clearance/exceptions"]),
            ("逆向物流", ["退货授权 RMA|/rma", "退货质检分级|/qc"]),
            ("计费与系统", ["仓储计费引擎|/billing", "多币种汇率|/currency/rates", "双金额台账|/currency/amounts", "单据文档中心|/documents", "审计与告警中心|/audit", "数据权限范围|/permissions"]),
        };

        var result = new List<object>();
        long rootId = 20000, groupId = 20100, menuId = 21000;
        result.Add(new { menuId = rootId, parentId = 0L, menuName = "WMS 仓储", menuType = "M", path = "/", orderNum = 0 });
        foreach (var (group, items) in groups)
        {
            var gid = groupId++;
            result.Add(new { menuId = gid, parentId = rootId, menuName = group, menuType = "M", path = "", orderNum = 0 });
            foreach (var item in items)
            {
                var parts = item.Split('|');
                result.Add(new { menuId = menuId++, parentId = gid, menuName = parts[0], menuType = "C", path = parts[1], orderNum = 0 });
            }
        }
        return result;
    }
}

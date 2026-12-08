using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using OctopusUMC.Api.Attributes;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using System.Security.Claims;
using System.Text.Json;

namespace OctopusUMC.Api.Controllers;

/// <summary>菜单管理接口</summary>
[ApiController]
[Route("api/system/menu")]
public class MenuController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IDistributedCache _cache;
    private readonly MenuCacheInvalidator _invalidator;
    private const string CacheKeyTree = "umc:menu:tree";
    private static readonly DistributedCacheEntryOptions _treeCacheOpt = new()
    {
        SlidingExpiration = TimeSpan.FromMinutes(5),
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30),
    };

    public MenuController(ApplicationDbContext context, IDistributedCache cache, MenuCacheInvalidator invalidator)
    {
        _context = context;
        _cache = cache;
        _invalidator = invalidator;
    }

    private MenuResponse MapMenu(Menu m) => new()
    {
        MenuId = m.MenuId,
        ParentId = m.ParentId,
        MenuName = m.MenuName,
        MenuType = m.MenuType,
        Path = m.Path,
        Component = m.Component,
        Permission = m.Permission,
        Icon = m.Icon,
        OrderNum = m.OrderNum,
        Status = m.Status,
        IsCache = m.IsCache,
        IsFrame = m.IsFrame,
        Visible = m.Visible,
    };

    private List<MenuResponse> BuildTree(List<MenuResponse> all, long parentId) =>
        all.Where(m => m.ParentId == parentId)
           .Select(m => { m.Children = BuildTree(all, m.MenuId); return m; })
           .OrderBy(m => m.OrderNum)
           .ToList();

    /// <summary>获取菜单树形结构（5min 分布式缓存）</summary>
    [HttpGet("tree")]
    [HasPermission("system:menu:list")]
    public async Task<ApiResponse<List<MenuResponse>>> GetTree()
    {
        var cached = await _cache.GetStringAsync(CacheKeyTree);
        if (!string.IsNullOrEmpty(cached))
        {
            var hit = JsonSerializer.Deserialize<List<MenuResponse>>(cached);
            if (hit != null) return ApiResponse<List<MenuResponse>>.Success(hit);
        }
        var all = _context.Menus.ToList().Select(MapMenu).ToList();
        var tree = BuildTree(all, 0);
        await _cache.SetStringAsync(CacheKeyTree, JsonSerializer.Serialize(tree), _treeCacheOpt);
        return ApiResponse<List<MenuResponse>>.Success(tree);
    }

    /// <summary>失效菜单树缓存（CRUD 内部调用）</summary>
    private void InvalidateMenuTreeCache() => _invalidator.Invalidate();

    /// <summary>
    /// 当前登录用户可见的菜单树（M 目录 + C 页面，不含 F 按钮）。
    /// admin 返回全量；其他角色仅返回被 RoleMenu 授权的菜单，并自动补全父目录。
    /// 供前端侧边栏渲染——「谁能看到哪些页面」以这里为准。
    /// </summary>
    [HttpGet("my-routes")]
    [Authorize]
    public async Task<ApiResponse<List<MenuResponse>>> GetMyRoutes()
    {
        var userId = long.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0");
        var isAdmin = User.IsInRole("admin");
        var cacheKey = $"umc:menu:routes:{_invalidator.CurrentVersion()}:{userId}";

        var cached = await _cache.GetStringAsync(cacheKey);
        if (!string.IsNullOrEmpty(cached))
        {
            var hit = JsonSerializer.Deserialize<List<MenuResponse>>(cached);
            if (hit != null) return ApiResponse<List<MenuResponse>>.Success(hit);
        }

        var pages = _context.Menus
            .Where(m => m.Status == 1 && m.Visible && m.MenuType != "F")
            .OrderBy(m => m.OrderNum)
            .ToList();

        if (!isAdmin)
        {
            var roleIds = _context.UserRoles.Where(ur => ur.UserId == userId)
                .Select(ur => ur.RoleId).Distinct().ToList();
            var grantedIds = _context.RoleMenus.Where(rm => roleIds.Contains(rm.RoleId))
                .Select(rm => rm.MenuId).Distinct().ToHashSet();

            var byId = pages.ToDictionary(m => m.MenuId);
            var keep = pages.Where(m => grantedIds.Contains(m.MenuId))
                .Select(m => m.MenuId).ToHashSet();

            // 补全父目录，否则子页面挂在一个看不见的父节点上
            foreach (var id in keep.ToList())
            {
                var parentId = byId[id].ParentId;
                while (parentId != 0 && byId.TryGetValue(parentId, out var pm) && keep.Add(parentId))
                    parentId = pm.ParentId;
            }

            pages = pages.Where(m => keep.Contains(m.MenuId)).ToList();
        }

        var tree = BuildTree(pages.Select(MapMenu).ToList(), 0);

        // 剪掉没有任何可见子页面的空目录（如角色只授了父模块）：
        // 否则侧边栏会出现「点进去什么都没有」的空菜单。
        tree = PruneEmptyDirectories(tree);

        await _cache.SetStringAsync(cacheKey, JsonSerializer.Serialize(tree), _treeCacheOpt);
        return ApiResponse<List<MenuResponse>>.Success(tree);
    }

    private static List<MenuResponse> PruneEmptyDirectories(List<MenuResponse> nodes)
    {
        foreach (var node in nodes)
        {
            node.Children = PruneEmptyDirectories(node.Children);
        }
        return nodes.Where(n => n.MenuType != "M" || n.Children.Count > 0).ToList();
    }

    /// <summary>获取菜单平铺列表（支持条件筛选）</summary>
    [HttpGet("list")]
    [HasPermission("system:menu:list")]
    public ApiResponse<List<MenuResponse>> GetList(
        [FromQuery] string? menuName,
        [FromQuery] int? status,
        [FromQuery] string? menuType)
    {
        var query = _context.Menus.AsQueryable();
        if (!string.IsNullOrEmpty(menuName))
            query = query.Where(m => m.MenuName.Contains(menuName));
        if (status.HasValue)
            query = query.Where(m => m.Status == status.Value);
        if (!string.IsNullOrEmpty(menuType))
            query = query.Where(m => m.MenuType == menuType);
        return ApiResponse<List<MenuResponse>>.Success(
            query.OrderBy(m => m.OrderNum).ToList().Select(MapMenu).ToList());
    }

    /// <summary>根据菜单ID获取详情</summary>
    [HttpGet("{id:long}")]
    [HasPermission("system:menu:list")]
    public ApiResponse<MenuResponse> GetById(long id)
    {
        var m = _context.Menus.FirstOrDefault(m => m.MenuId == id);
        if (m == null) return ApiResponse<MenuResponse>.Fail("菜单不存在", 404);
        return ApiResponse<MenuResponse>.Success(MapMenu(m));
    }

    /// <summary>新增菜单</summary>
    [HasPermission("system:menu:add")]
    [HttpPost]
    public ApiResponse<MenuResponse> Create([FromBody] CreateMenuRequest req)
    {
        var menu = new Menu
        {
            ParentId = req.ParentId,
            MenuName = req.MenuName,
            MenuType = req.MenuType,
            Path = req.Path,
            Component = req.Component,
            Permission = req.Permission,
            Icon = req.Icon,
            OrderNum = req.OrderNum,
            Status = req.Status,
            IsCache = req.IsCache,
            IsFrame = req.IsFrame,
            Visible = req.Visible,
        };
        _context.Menus.Add(menu);
        _context.SaveChanges();
        InvalidateMenuTreeCache();
        return ApiResponse<MenuResponse>.Success(MapMenu(menu), "新增成功");
    }

    /// <summary>修改菜单</summary>
    [HasPermission("system:menu:edit")]
    [HttpPut]
    public ApiResponse<MenuResponse> Update([FromBody] UpdateMenuRequest req)
    {
        var m = _context.Menus.FirstOrDefault(m => m.MenuId == req.MenuId);
        if (m == null) return ApiResponse<MenuResponse>.Fail("菜单不存在", 404);
        m.ParentId = req.ParentId;
        m.MenuName = req.MenuName;
        m.MenuType = req.MenuType;
        m.Path = req.Path;
        m.Component = req.Component;
        m.Permission = req.Permission;
        m.Icon = req.Icon;
        m.OrderNum = req.OrderNum;
        m.Status = req.Status;
        m.IsCache = req.IsCache;
        m.IsFrame = req.IsFrame;
        m.Visible = req.Visible;
        _context.SaveChanges();
        InvalidateMenuTreeCache();
        return ApiResponse<MenuResponse>.Success(MapMenu(m), "修改成功");
    }

    /// <summary>删除菜单（有子菜单时不允许删除）</summary>
    [HasPermission("system:menu:delete")]
    [HttpDelete("{id:long}")]
    public ApiResponse<object?> Delete(long id)
    {
        if (_context.Menus.Any(m => m.ParentId == id))
            return ApiResponse<object?>.Fail("存在子菜单，不允许删除");
        var menu = _context.Menus.FirstOrDefault(m => m.MenuId == id);
        if (menu == null)
            return ApiResponse<object?>.Fail("菜单不存在", 404);
        _context.Menus.Remove(menu);
        _context.SaveChanges();
        InvalidateMenuTreeCache();
        return ApiResponse<object?>.Success(null, "删除成功");
    }

    /// <summary>获取角色已绑定的菜单ID列表</summary>
    [HttpGet("role/{roleId:long}")]
    [HasPermission("system:menu:list")]
    public ApiResponse<List<long>> GetRoleMenuIds(long roleId)
    {
        var role = _context.Roles.FirstOrDefault(r => r.RoleId == roleId);
        if (role == null) return ApiResponse<List<long>>.Fail("角色不存在", 404);
        var menuIds = _context.RoleMenus.Where(rm => rm.RoleId == roleId).Select(rm => rm.MenuId).ToList();
        return ApiResponse<List<long>>.Success(menuIds);
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using OctopusUMC.Api.Attributes;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Controllers;

/// <summary>角色管理接口</summary>
[ApiController]
[Route("api/system/role")]
public class RoleController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IDistributedCache _cache;
    private readonly MenuCacheInvalidator _menuCache;
    public RoleController(ApplicationDbContext context, IDistributedCache cache, MenuCacheInvalidator menuCache)
    {
        _context = context;
        _cache = cache;
        _menuCache = menuCache;
    }

    private RoleResponse MapRole(Role r) => new()
    {
        RoleId = r.RoleId,
        RoleName = r.RoleName,
        RoleKey = r.RoleKey,
        RoleSort = r.RoleSort,
        DataScope = r.DataScope,
        Status = r.Status,
        MenuIds = _context.RoleMenus.Where(rm => rm.RoleId == r.RoleId).Select(rm => rm.MenuId).ToList(),
        DeptIds = _context.RoleDepts.Where(rd => rd.RoleId == r.RoleId).Select(rd => rd.DeptId).ToList(),
        CreateTime = r.CreateTime,
        Remark = r.Remark,
    };

    /// <summary>分页查询角色列表</summary>
    [HttpGet("list")]
    [HasPermission("system:role:list")]
    public ApiResponse<PagedResult<RoleResponse>> GetList(
        [FromQuery] string? roleName,
        [FromQuery] string? roleKey,
        [FromQuery] int? status,
        [FromQuery] int pageNum = 1,
        [FromQuery] int pageSize = 10)
    {
        var query = _context.Roles.AsQueryable();
        if (!string.IsNullOrEmpty(roleName))
            query = query.Where(r => r.RoleName.Contains(roleName));
        if (!string.IsNullOrEmpty(roleKey))
            query = query.Where(r => r.RoleKey.Contains(roleKey));
        if (status.HasValue)
            query = query.Where(r => r.Status == status.Value);

        var total = query.Count();
        var rows = query.OrderBy(r => r.RoleSort)
            .Skip((pageNum - 1) * pageSize).Take(pageSize)
            .ToList()
            .Select(MapRole).ToList();
        return ApiResponse<PagedResult<RoleResponse>>.Success(new() { Rows = rows, Total = total });
    }

    /// <summary>根据角色ID获取详情</summary>
    [HttpGet("{id:long}")]
    [HasPermission("system:role:list")]
    public ApiResponse<RoleResponse> GetById(long id)
    {
        var r = _context.Roles.FirstOrDefault(r => r.RoleId == id);
        if (r == null) return ApiResponse<RoleResponse>.Fail("角色不存在", 404);
        return ApiResponse<RoleResponse>.Success(MapRole(r));
    }

    /// <summary>新增角色</summary>
    [HasPermission("system:role:add")]
    [Log("角色管理-新增")]
    [HttpPost]
    public ApiResponse<RoleResponse> Create([FromBody] CreateRoleRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.RoleKey))
            return ApiResponse<RoleResponse>.Fail("角色标识不能为空");
        if (req.RoleKey == "admin")
            return ApiResponse<RoleResponse>.Fail("不允许创建内置超级管理员角色标识");
        if (_context.Roles.Any(r => r.RoleKey == req.RoleKey))
            return ApiResponse<RoleResponse>.Fail("角色标识已存在");

        var role = new Role
        {
            RoleName = req.RoleName,
            RoleKey = req.RoleKey,
            RoleSort = req.RoleSort,
            DataScope = req.DataScope,
            Status = req.Status,
            Remark = req.Remark,
            CreateTime = DateTime.UtcNow,
        };
        _context.Roles.Add(role);
        _context.SaveChanges();

        // 插入 RoleMenu 关联
        foreach (var menuId in req.MenuIds)
            _context.RoleMenus.Add(new RoleMenu { RoleId = role.RoleId, MenuId = menuId });
        _context.SaveChanges();
        _menuCache.Invalidate();

        return ApiResponse<RoleResponse>.Success(MapRole(role), "新增成功");
    }

    /// <summary>修改角色</summary>
    [HasPermission("system:role:edit")]
    [Log("角色管理-修改")]
    [HttpPut]
    public ApiResponse<RoleResponse> Update([FromBody] UpdateRoleRequest req)
    {
        var r = _context.Roles.FirstOrDefault(r => r.RoleId == req.RoleId);
        if (r == null) return ApiResponse<RoleResponse>.Fail("角色不存在", 404);
        if (IsBuiltinAdmin(r) && (req.RoleKey != r.RoleKey || req.Status != 1))
            return ApiResponse<RoleResponse>.Fail("内置超级管理员角色的标识与状态不允许修改");
        if (string.IsNullOrWhiteSpace(req.RoleKey))
            return ApiResponse<RoleResponse>.Fail("角色标识不能为空");
        if (req.RoleKey == "admin" && r.RoleKey != "admin")
            return ApiResponse<RoleResponse>.Fail("不允许将角色标识改为 admin");
        if (_context.Roles.Any(x => x.RoleKey == req.RoleKey && x.RoleId != req.RoleId))
            return ApiResponse<RoleResponse>.Fail("角色标识已存在");
        r.RoleName = req.RoleName;
        r.RoleKey = req.RoleKey;
        r.RoleSort = req.RoleSort;
        r.DataScope = req.DataScope;
        r.Status = req.Status;
        r.Remark = req.Remark;

        // 重建 RoleMenu 关联
        var oldMenus = _context.RoleMenus.Where(rm => rm.RoleId == req.RoleId).ToList();
        _context.RoleMenus.RemoveRange(oldMenus);
        foreach (var menuId in req.MenuIds)
            _context.RoleMenus.Add(new RoleMenu { RoleId = r.RoleId, MenuId = menuId });

        _context.SaveChanges();

        // P1：角色菜单变更影响该角色下所有用户的权限缓存，批量失效
        var userIds = _context.UserRoles.Where(ur => ur.RoleId == req.RoleId).Select(ur => ur.UserId).ToList();
        foreach (var uid in userIds)
            AccountController.InvalidateUserPermsCache(_cache, uid);
        _menuCache.Invalidate();

        return ApiResponse<RoleResponse>.Success(MapRole(r), "修改成功");
    }

    /// <summary>批量删除角色（逗号分隔ID）</summary>
    [HasPermission("system:role:delete")]
    [Log("角色管理-删除")]
    [HttpDelete("{ids}")]
    public ApiResponse<object?> Delete(string ids)
    {
        var idList = ids.Split(',').Select(long.Parse).ToList();
        var items = _context.Roles.Where(r => idList.Contains(r.RoleId)).ToList();
        if (items.Count == 0)
            return ApiResponse<object?>.Fail("角色不存在", 404);
        if (items.Any(IsBuiltinAdmin))
            return ApiResponse<object?>.Fail("内置超级管理员角色不允许删除");

        // P1：删除角色影响其名下所有用户的权限缓存（先查受影响用户再删关联）
        var affectedUserIds = _context.UserRoles
            .Where(ur => idList.Contains(ur.RoleId)).Select(ur => ur.UserId).Distinct().ToList();

        // 先删除关联表
        _context.RoleMenus.RemoveRange(_context.RoleMenus.Where(rm => idList.Contains(rm.RoleId)));
        _context.RoleDepts.RemoveRange(_context.RoleDepts.Where(rd => idList.Contains(rd.RoleId)));
        _context.UserRoles.RemoveRange(_context.UserRoles.Where(ur => idList.Contains(ur.RoleId)));
        _context.Roles.RemoveRange(items);
        _context.SaveChanges();
        foreach (var uid in affectedUserIds)
            AccountController.InvalidateUserPermsCache(_cache, uid);
        _menuCache.Invalidate();
        return ApiResponse<object?>.Success(null, "删除成功");
    }

    /// <summary>内置超级管理员角色：不允许删除、改标识、禁用、移除</summary>
    private static bool IsBuiltinAdmin(Role r) => r.RoleKey == "admin" || r.RoleId == 1;

    /// <summary>失效指定角色下所有用户的权限缓存（角色授权变更必须调用）</summary>
    private void InvalidateRoleUsers(long roleId)
    {
        var userIds = _context.UserRoles.Where(ur => ur.RoleId == roleId)
            .Select(ur => ur.UserId).ToList();
        foreach (var uid in userIds)
            AccountController.InvalidateUserPermsCache(_cache, uid);
    }

    /// <summary>修改角色状态</summary>
    [HasPermission("system:role:edit")]
    [HttpPut("status")]
    public ApiResponse<object?> UpdateStatus([FromBody] UpdateStatusRequest req)
    {
        var r = _context.Roles.FirstOrDefault(r => r.RoleId == req.UserId);
        if (r == null) return ApiResponse<object?>.Fail("角色不存在", 404);
        if (req.Status != 1 && IsBuiltinAdmin(r))
            return ApiResponse<object?>.Fail("内置超级管理员角色不允许禁用");
        r.Status = req.Status;
        _context.SaveChanges();
        InvalidateRoleUsers(r.RoleId);
        _menuCache.Invalidate();
        return ApiResponse<object?>.Success(null, "状态更新成功");
    }

    /// <summary>角色绑定菜单权限</summary>
    [HasPermission("system:role:edit")]
    [HttpPost("menu")]
    public ApiResponse<object?> BindMenu([FromBody] RoleMenuRequest req)
    {
        var r = _context.Roles.FirstOrDefault(r => r.RoleId == req.RoleId);
        if (r == null) return ApiResponse<object?>.Fail("角色不存在", 404);

        // 按系统局部替换：前端角色弹窗切换系统时，只提交当前系统的菜单。
        // 若把其它系统的授权一起清掉，用户配完 WMS 会发现 UMC 自己进不去了。
        var menuIdsBySystem = _context.Menus.ToDictionary(m => m.MenuId, m => m.SystemCode);
        if (string.IsNullOrWhiteSpace(req.SystemCode))
        {
            // 兼容旧调用：全量替换
            var old = _context.RoleMenus.Where(rm => rm.RoleId == req.RoleId).ToList();
            _context.RoleMenus.RemoveRange(old);
        }
        else
        {
            var code = req.SystemCode.Trim().ToLowerInvariant();
            var idsInSystem = menuIdsBySystem.Where(kv => kv.Value == code)
                .Select(kv => kv.Key).ToHashSet();
            var old = _context.RoleMenus.Where(rm => rm.RoleId == req.RoleId
                && idsInSystem.Contains(rm.MenuId)).ToList();
            _context.RoleMenus.RemoveRange(old);
        }

        foreach (var menuId in req.MenuIds.Distinct())
        {
            // 防跨系统注入：提交的菜单必须存在，且传了 system 时必须属于该系统
            if (!menuIdsBySystem.TryGetValue(menuId, out var sc)) continue;
            if (!string.IsNullOrWhiteSpace(req.SystemCode)
                && sc != req.SystemCode.Trim().ToLowerInvariant()) continue;
            _context.RoleMenus.Add(new RoleMenu { RoleId = req.RoleId, MenuId = menuId });
        }
        _context.SaveChanges();
        InvalidateRoleUsers(r.RoleId);
        _menuCache.Invalidate();
        return ApiResponse<object?>.Success(null, "菜单权限设置成功");
    }

    /// <summary>角色绑定数据权限</summary>
    [HasPermission("system:role:edit")]
    [HttpPost("dept")]
    public ApiResponse<object?> BindDept([FromBody] RoleDeptRequest req)
    {
        var r = _context.Roles.FirstOrDefault(r => r.RoleId == req.RoleId);
        if (r == null) return ApiResponse<object?>.Fail("角色不存在", 404);

        var old = _context.RoleDepts.Where(rd => rd.RoleId == req.RoleId).ToList();
        _context.RoleDepts.RemoveRange(old);
        r.DataScope = req.DataScope;
        if (req.DataScope == "5")
        {
            foreach (var deptId in req.DeptIds.Distinct())
                _context.RoleDepts.Add(new RoleDept { RoleId = req.RoleId, DeptId = deptId });
        }
        _context.SaveChanges();
        // 数据权限在 ResolveAsync 中按角色实时计算，不经用户权限缓存；
        // 但角色改了数据范围会影响可见部门树，仍推进菜单版本以触发前端重新拉菜单。
        _menuCache.Invalidate();
        return ApiResponse<object?>.Success(null, "数据权限设置成功");
    }
}

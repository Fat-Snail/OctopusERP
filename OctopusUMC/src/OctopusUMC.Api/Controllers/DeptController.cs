using Microsoft.AspNetCore.Mvc;
using OctopusUMC.Api.Attributes;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Controllers;

/// <summary>部门管理接口</summary>
[ApiController]
[Route("api/system/dept")]
public class DeptController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly DeptSyncService _syncService;
    private readonly DataScopeService _dataScope;
    private readonly KeycloakDeptSyncDispatcher _keycloakDepts;
    public DeptController(ApplicationDbContext context, DeptSyncService syncService, DataScopeService dataScope, KeycloakDeptSyncDispatcher keycloakDepts)
    {
        _context = context;
        _syncService = syncService;
        _dataScope = dataScope;
        _keycloakDepts = keycloakDepts;
    }

    /// <summary>按数据权限裁剪部门集合（保留祖先，避免树断链）。</summary>
    private async Task<List<Dept>> ScopedDeptsAsync()
    {
        var all = _context.Depts.ToList();
        var scope = await _dataScope.ResolveAsync(User);
        if (scope.All) return all;

        var byId = all.ToDictionary(d => d.DeptId);
        var keep = new HashSet<long>(scope.DeptIds);
        foreach (var id in scope.DeptIds)
        {
            if (!byId.TryGetValue(id, out var d)) continue;
            var parentId = d.ParentId;
            while (parentId != 0 && byId.TryGetValue(parentId, out var pd) && keep.Add(parentId))
                parentId = pd.ParentId;
        }
        return all.Where(d => keep.Contains(d.DeptId)).ToList();
    }

    private void PushSync(Dept d, string action = "upsert")
    {
        _ = _syncService.NotifyDeptChangedAsync(new DeptSyncPayload
        {
            Action = action,
            DeptId = d.DeptId,
            ParentId = d.ParentId,
            DeptName = d.DeptName,
            OrderNum = d.OrderNum,
            Status = d.Status,
        });
    }

    private DeptResponse MapDept(Dept d) => new()
    {
        DeptId = d.DeptId,
        ParentId = d.ParentId,
        DeptName = d.DeptName,
        OrderNum = d.OrderNum,
        Status = d.Status,
        CreateTime = d.CreateTime,
    };

    private List<DeptResponse> BuildTree(List<DeptResponse> all, long parentId) =>
        all.Where(d => d.ParentId == parentId)
           .Select(d => { d.Children = BuildTree(all, d.DeptId); return d; })
           .OrderBy(d => d.OrderNum)
           .ToList();

    /// <summary>获取部门树形结构</summary>
    [HttpGet("tree")]
    [HasPermission("system:dept:list")]
    public async Task<ApiResponse<List<DeptResponse>>> GetTree()
    {
        var all = (await ScopedDeptsAsync()).Select(MapDept).ToList();
        return ApiResponse<List<DeptResponse>>.Success(BuildTree(all, 0));
    }

    /// <summary>获取部门平铺列表（支持条件筛选）</summary>
    [HttpGet("list")]
    [HasPermission("system:dept:list")]
    public async Task<ApiResponse<List<DeptResponse>>> GetList(
        [FromQuery] string? deptName,
        [FromQuery] int? status)
    {
        var scoped = (await ScopedDeptsAsync()).AsQueryable();
        if (!string.IsNullOrEmpty(deptName))
            scoped = scoped.Where(d => d.DeptName.Contains(deptName));
        if (status.HasValue)
            scoped = scoped.Where(d => d.Status == status.Value);
        return ApiResponse<List<DeptResponse>>.Success(
            scoped.OrderBy(d => d.OrderNum).ToList().Select(MapDept).ToList());
    }

    /// <summary>根据ID获取部门详情</summary>
    [HttpGet("{id:long}")]
    [HasPermission("system:dept:list")]
    public async Task<ApiResponse<DeptResponse>> GetById(long id)
    {
        var d = _context.Depts.FirstOrDefault(d => d.DeptId == id);
        if (d == null) return ApiResponse<DeptResponse>.Fail("部门不存在", 404);
        if (!await _dataScope.CanAccessDeptAsync(id, User))
            return ApiResponse<DeptResponse>.Fail("无权访问该部门", 403);
        return ApiResponse<DeptResponse>.Success(MapDept(d));
    }

    /// <summary>获取排除指定节点的部门树（编辑时防止自循环）</summary>
    [HttpGet("exclude/{id:long}")]
    [HasPermission("system:dept:list")]
    public async Task<ApiResponse<List<DeptResponse>>> GetExclude(long id)
    {
        // 复用列表的数据权限裁剪，避免编辑弹窗借排除树拿到全量组织架构
        var all = (await ScopedDeptsAsync())
            .Where(d => d.DeptId != id)
            .Select(MapDept)
            .ToList();
        return ApiResponse<List<DeptResponse>>.Success(BuildTree(all, 0));
    }

    /// <summary>新增部门</summary>
    [HasPermission("system:dept:add")]
    [Log("部门管理-新增")]
    [HttpPost]
    public async Task<ApiResponse<DeptResponse>> Create([FromBody] CreateDeptRequest req)
    {
        var scope = await _dataScope.ResolveAsync(User);
        if (!scope.All)
        {
            if (req.ParentId == 0)
                return ApiResponse<DeptResponse>.Fail("仅超级管理员可创建顶级部门", 403);
            if (!scope.DeptIds.Contains(req.ParentId))
                return ApiResponse<DeptResponse>.Fail("无权在该部门下新增", 403);
        }

        var dept = new Dept
        {
            ParentId = req.ParentId,
            DeptName = req.DeptName,
            OrderNum = req.OrderNum,
            Status = req.Status,
            CreateTime = DateTime.UtcNow,
        };
        _context.Depts.Add(dept);
        _context.SaveChanges();
        PushSync(dept);
        // M2 欠债补齐：部门变更同步到 Keycloak 组织组（/depts/d{DeptId}）
        _ = _keycloakDepts.SyncDeptAsync(dept.DeptId);
        return ApiResponse<DeptResponse>.Success(MapDept(dept), "新增成功");
    }

    /// <summary>修改部门</summary>
    [HasPermission("system:dept:edit")]
    [Log("部门管理-修改")]
    [HttpPut]
    public async Task<ApiResponse<DeptResponse>> Update([FromBody] UpdateDeptRequest req)
    {
        var scope = await _dataScope.ResolveAsync(User);
        if (!scope.All)
        {
            if (!scope.DeptIds.Contains(req.DeptId))
                return ApiResponse<DeptResponse>.Fail("无权修改该部门", 403);
            if (req.ParentId == 0 || !scope.DeptIds.Contains(req.ParentId))
                return ApiResponse<DeptResponse>.Fail("无权将部门挂到该父节点下", 403);
        }

        var d = _context.Depts.FirstOrDefault(d => d.DeptId == req.DeptId);
        if (d == null) return ApiResponse<DeptResponse>.Fail("部门不存在", 404);
        d.ParentId = req.ParentId;
        d.DeptName = req.DeptName;
        d.OrderNum = req.OrderNum;
        d.Status = req.Status;
        _context.SaveChanges();
        PushSync(d);
        _ = _keycloakDepts.SyncDeptAsync(d.DeptId);
        return ApiResponse<DeptResponse>.Success(MapDept(d), "修改成功");
    }

    /// <summary>删除部门（有子部门或用户时不允许删除）</summary>
    [HasPermission("system:dept:delete")]
    [Log("部门管理-删除")]
    [HttpDelete("{id:long}")]
    public async Task<ApiResponse<object?>> Delete(long id)
    {
        var scope = await _dataScope.ResolveAsync(User);
        if (!scope.All && !scope.DeptIds.Contains(id))
            return ApiResponse<object?>.Fail("无权删除该部门", 403);
        if (_context.Depts.Any(d => d.ParentId == id))
            return ApiResponse<object?>.Fail("存在子部门，不允许删除");
        if (_context.UserDepts.Any(ud => ud.DeptId == id))
            return ApiResponse<object?>.Fail("部门下存在用户，不允许删除");
        var dept = _context.Depts.FirstOrDefault(d => d.DeptId == id);
        if (dept == null)
            return ApiResponse<object?>.Fail("部门不存在", 404);
        _context.Depts.Remove(dept);
        _context.SaveChanges();
        PushSync(dept, "delete");
        _ = _keycloakDepts.DeleteDeptAsync(dept.DeptId);
        return ApiResponse<object?>.Success(null, "删除成功");
    }
}

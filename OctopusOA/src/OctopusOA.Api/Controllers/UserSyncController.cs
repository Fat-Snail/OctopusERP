using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOA.Api.Filters;
using OctopusOA.Api.Persistence;
using OctopusOA.Api.Services;

namespace OctopusOA.Api.Controllers;

/// <summary>用户同步接口（由 UMC 调用）</summary>
[ApiController]
public class UserSyncController : ControllerBase
{
    private readonly OaDbContext _db;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;
    public UserSyncController(OaDbContext db, IConfiguration config, IHostEnvironment env)
    {
        _db = db;
        _config = config;
        _env = env;
    }

    /// <summary>接收 UMC 推送的用户同步数据</summary>
    [HttpPost("/api/users/sync")]
    [AllowAnonymous]
    public async Task<IActionResult> SyncUser()
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        // fail-closed：密钥未配置且非开发环境时必须拒绝，不能让「漏配」等于「不验签」
        var secret = InternalSyncSecrets.Resolve(_config, _env);
        if (secret is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { code = 503, msg = "服务端未配置 UserSync:SharedSecret，内部接口已拒绝" });

        if (!InternalSyncSecrets.Matches(body, Request.Headers["X-Sync-Signature"].FirstOrDefault(), secret))
            return Unauthorized(new { code = 401, msg = "签名验证失败" });

        var payload = System.Text.Json.JsonSerializer.Deserialize<UserSyncPayload>(body,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (payload == null)
            return BadRequest(new { code = 400, msg = "无效的请求体" });

        var existing = _db.SyncUsers.FirstOrDefault(u => u.UmcUserId == payload.UserId);
        if (existing != null)
        {
            existing.UserName = payload.UserName;
            existing.NickName = payload.NickName;
            existing.Email = payload.Email;
            existing.PhoneNumber = payload.PhoneNumber;
            existing.Status = payload.Status;
            existing.LastSyncAt = DateTime.UtcNow;
            _db.SaveChanges();
            return Ok(new { code = 200, msg = "同步成功（更新）" });
        }

        _db.SyncUsers.Add(new SyncUser
        {
            UmcUserId = payload.UserId,
            UserName = payload.UserName,
            NickName = payload.NickName,
            Email = payload.Email,
            PhoneNumber = payload.PhoneNumber,
            Status = payload.Status,
            LastSyncAt = DateTime.UtcNow,
            OaRoles = new() { "oa_user" }
        });
        _db.SaveChanges();
        return Ok(new { code = 200, msg = "同步成功（新增）" });
    }

    /// <summary>
    /// 获取已同步用户列表。
    ///
    /// 此前是 <c>[AllowAnonymous]</c> 且直接返回整张 <c>SyncUsers</c>（含姓名/邮箱/手机号），
    /// 等于对未登录者广播全员 PII。改为需登录 + 具备「OA 角色分配」权限（管理员）才可读。
    /// </summary>
    [HttpGet("/api/users/sync")]
    [Authorize]
    [HasOaPermission(OaPermissions.OaRoleAssign)]
    public IActionResult GetSyncUsers()
    {
        return Ok(new { code = 200, msg = "ok", data = _db.SyncUsers.ToList() });
    }
}

/// <summary>用户同步数据载荷</summary>
public class UserSyncPayload
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string NickName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public int Status { get; set; }
}

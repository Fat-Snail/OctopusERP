using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusPLM.Api.DTOs;
using OctopusPLM.Infrastructure.Persistence;

namespace OctopusPLM.Api.Controllers;

/// <summary>用户同步接口（由 UMC 调用）</summary>
[ApiController]
public class UserSyncController : ControllerBase
{
    private readonly PlmDbContext _db;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;

    public UserSyncController(PlmDbContext db, IConfiguration config, IHostEnvironment env)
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

        // fail-closed：密钥漏配不得退化成「不验签」
        var secret = InternalSyncSecrets.Resolve(_config, _env);
        if (secret is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { code = 503, msg = "服务端未配置 UserSync:SharedSecret，内部接口已拒绝" });

        if (!InternalSyncSecrets.Matches(body, Request.Headers["X-Sync-Signature"].FirstOrDefault(), secret))
            return Unauthorized(new { code = 401, msg = "签名验证失败" });

        var payload = JsonSerializer.Deserialize<UserSyncPayload>(body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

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

        _db.SyncUsers.Add(new Core.Entities.SyncUser
        {
            UmcUserId = payload.UserId,
            UserName = payload.UserName,
            NickName = payload.NickName,
            Email = payload.Email,
            PhoneNumber = payload.PhoneNumber,
            Status = payload.Status,
            PlmRoles = "plm_user",
            LastSyncAt = DateTime.UtcNow,
        });
        _db.SaveChanges();
        return Ok(new { code = 200, msg = "同步成功（新增）" });
    }

    /// <summary>
    /// 获取已同步用户列表。
    ///
    /// 此前为 <c>[AllowAnonymous]</c>，未登录也能拉到全员姓名/邮箱/手机号。
    /// PLM 尚未接入本系统 RBAC（无权限码体系），先收紧为「必须登录」，
    /// 待权限码落地后再升级为具体权限判定。
    /// </summary>
    [HttpGet("/api/users/sync")]
    [Authorize]
    public IActionResult GetSyncUsers()
    {
        return Ok(new { code = 200, msg = "ok", data = _db.SyncUsers.ToList() });
    }
}

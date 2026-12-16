using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using OctopusCommon.Security;

namespace OctopusOMS.Api.Controllers;

/// <summary>
/// UMC back-channel 登出通知接收端点（继承共享实现）。
/// 验签后在分布式缓存记录该 sub 的登出时间，JWT 校验据此拒绝旧令牌。
/// </summary>
[ApiController]
public sealed class BackChannelLogoutController(IDistributedCache cache, IConfiguration config, IHostEnvironment env)
    : BackChannelLogout.BackChannelLogoutControllerBase(cache, config, env)
{
}

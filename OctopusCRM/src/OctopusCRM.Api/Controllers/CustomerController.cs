using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

/// <summary>
/// 客户档案（YE-25 客户治理）：
/// - 列表/详情服务端强制归属范围，前端 scope 参数不能越权；
/// - 联系方式默认脱敏，明文需带理由的 reveal 端点并留痕；
/// - 公海领取/退回、查重冲突提示、跟进留痕、管理员审计。
/// </summary>
[ApiController]
[Route("api/customer")]
[Authorize]
public class CustomerController(CustomerService customerService, CustomerCreditService creditService) : ControllerBase
{
    private long GetCurrentUserId() =>
        long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> GetList(
        [FromQuery] string? keyword, [FromQuery] string? level,
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int size = 20,
        [FromQuery] string? scope = null, [FromQuery] string? stage = null, [FromQuery] string? rules = null)
    {
        var (rows, total) = await customerService.GetListAsync(keyword, level, status, page, size, scope, stage, rules);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    [HttpGet("duplicate-check")]
    public async Task<IActionResult> CheckDuplicate([FromQuery] string? name, [FromQuery] string? phone)
    {
        var rows = await customerService.CheckDuplicateAsync(name, phone);
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    /// <summary>
    /// 集团账号跟进日志：仅 admin / yiyi_admin 可查全量；业务员返回 404。
    /// 支持负责人、客户、联系时间窗口与关键字筛选，最多 500 条。
    /// </summary>
    [HttpGet("follow-up-log")]
    public async Task<IActionResult> GetFollowUpLog(
        [FromQuery] long? ownerUserId, [FromQuery] string? customer,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? keyword,
        [FromQuery] string? rules = null)
    {
        var rows = await customerService.GetFollowUpLogAsync(ownerUserId, customer, from, to, keyword, rules);
        if (rows == null)
            return Ok(new { code = 404, msg = "仅集团账号可查看跟进日志", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = rows });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var customer = await customerService.GetDetailAsync(id);
        if (customer == null) return Ok(new { code = 404, msg = "客户不存在或无权访问", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = customer });
    }

    [HttpPost]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Create([FromBody] CreateCustomerRequest req)
    {
        var customer = await customerService.CreateAsync(
            req.CustomerName, req.IndustryType, req.Level ?? "C",
            req.Status ?? "prospect", req.Address, req.Website, req.Remark, GetCurrentUserId(),
            req.CustomerType, req.LifecycleStage, req.PrivacyLevel, req.OwnerUserId, req.OwnerDeptId);
        return Ok(new { code = 200, msg = "创建成功", data = await customerService.GetDetailAsync(customer.CustomerId) });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateCustomerRequest req)
    {
        var error = await customerService.UpdateAsync(
            id, req.CustomerName, req.IndustryType, req.Level, req.Status,
            req.Address, req.Website, req.Remark,
            req.CustomerType, req.LifecycleStage, req.PrivacyLevel, req.OwnerUserId);
        if (error != null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = await customerService.GetDetailAsync(id) });
    }

    [HttpDelete("{id:long}")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var error = await customerService.DeleteAsync(id);
        if (error != null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "删除成功", data = (object?)null });
    }

    /// <summary>客户信用视图：额度、已占用（未收合同余额）、可用额度。</summary>
    [HttpGet("{id:long}/credit")]
    public async Task<IActionResult> GetCredit(long id)
    {
        if (await customerService.GetByIdAsync(id) is null)
            return Ok(new { code = 404, msg = "客户不存在或无权访问", data = (object?)null });
        var data = await creditService.GetAsync(id);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>设置/冻结客户信用；只允许授信管理员，变更写客户审计日志。</summary>
    [HttpPut("{id:long}/credit")]
    [RequirePermission(CrmPermissions.CreditManage)]
    public async Task<IActionResult> SetCredit(long id, [FromBody] SetCustomerCreditRequest req)
    {
        if (await customerService.GetByIdAsync(id) is null)
            return Ok(new { code = 404, msg = "客户不存在或无权访问", data = (object?)null });
        var (data, error) = await creditService.SetAsync(id, req.CreditLimit, req.CreditStatus, req.Reason, GetCurrentUserId());
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "客户信用已更新", data });
    }

    [HttpGet("{id:long}/contacts")]
    public async Task<IActionResult> GetContacts(long id)
    {
        var contacts = await customerService.GetContactsAsync(id);
        if (contacts.Count == 0 && await customerService.GetByIdAsync(id) == null)
            return Ok(new { code = 404, msg = "客户不存在或无权访问", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = contacts });
    }

    [HttpPost("{id:long}/contact")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> AddContact(long id, [FromBody] CreateContactRequest req)
    {
        var contact = await customerService.AddContactAsync(
            id, req.Name, req.Title, req.Phone, req.Email, req.IsPrimary, req.Remark);
        if (contact == null) return Ok(new { code = 404, msg = "客户不存在或无权访问", data = (object?)null });
        return Ok(new { code = 200, msg = "添加成功", data = contact });
    }

    [HttpPut("contact/{contactId:long}")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> UpdateContact(long contactId, [FromBody] UpdateContactRequest req)
    {
        var error = await customerService.UpdateContactAsync(
            contactId, req.Name, req.Title, req.Phone, req.Email, req.IsPrimary, req.Remark);
        if (error != null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = (object?)null });
    }

    [HttpDelete("contact/{contactId:long}")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> DeleteContact(long contactId)
    {
        var error = await customerService.DeleteContactAsync(contactId);
        if (error != null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "删除成功", data = (object?)null });
    }

    // ── 公海 / 隐私 / 留痕 ──────────────────────────────────────────

    [HttpPost("{id:long}/claim")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Claim(long id)
    {
        var data = await customerService.ClaimAsync(id);
        if (data == null) return Ok(new { code = 404, msg = "公海客户不存在或已被领取", data = (object?)null });
        return Ok(new { code = 200, msg = "领取成功", data });
    }

    [HttpPost("{id:long}/release")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> Release(long id)
    {
        var ok = await customerService.ReleaseAsync(id);
        if (!ok) return Ok(new { code = 404, msg = "客户不存在或无权操作", data = (object?)null });
        return Ok(new { code = 200, msg = "已退回公海", data = (object?)null });
    }

    /// <summary>查看明文联系方式：必须给出理由，服务端逐次留痕。</summary>
    [HttpPost("{id:long}/contact/{contactId:long}/reveal")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> RevealContact(long id, long contactId, [FromBody] RevealRequest req)
    {
        var data = await customerService.RevealContactAsync(id, contactId, req.Reason);
        if (data == null) return Ok(new { code = 404, msg = "联系人不存在、无权访问或未填写查看理由", data = (object?)null });
        return Ok(new { code = 200, msg = "已记录查看日志", data });
    }

    [HttpGet("{id:long}/follow-ups")]
    public async Task<IActionResult> GetFollowUps(long id)
    {
        var data = await customerService.GetFollowUpsAsync(id);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("{id:long}/follow-ups")]
    [RequirePermission(CrmPermissions.CustomerManage)]
    public async Task<IActionResult> AddFollowUp(long id, [FromBody] FollowUpRequest req)
    {
        var data = await customerService.AddFollowUpAsync(
            id, req.Channel ?? "phone", req.Content, req.NextAction, req.ContactedAt);
        if (data == null) return Ok(new { code = 404, msg = "客户不存在、无权访问或沟通内容为空", data = (object?)null });
        return Ok(new { code = 200, msg = "跟进已留痕", data });
    }

    [HttpGet("{id:long}/access-logs")]
    public async Task<IActionResult> GetAccessLogs(long id)
    {
        var logs = await customerService.GetAccessLogsAsync(id);
        if (logs == null) return Ok(new { code = 404, msg = "仅管理员可查看审计日志", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = logs });
    }
}

public record CreateCustomerRequest(
    string CustomerName,
    string? IndustryType,
    string? Level,
    string? Status,
    string? Address,
    string? Website,
    string? Remark,
    string? CustomerType = null,
    string? LifecycleStage = null,
    string? PrivacyLevel = null,
    long? OwnerUserId = null,
    long? OwnerDeptId = null);

public record UpdateCustomerRequest(
    string? CustomerName,
    string? IndustryType,
    string? Level,
    string? Status,
    string? Address,
    string? Website,
    string? Remark,
    string? CustomerType = null,
    string? LifecycleStage = null,
    string? PrivacyLevel = null,
    long? OwnerUserId = null);

public record CreateContactRequest(
    string Name,
    string? Title,
    string? Phone,
    string? Email,
    bool IsPrimary,
    string? Remark);

public record UpdateContactRequest(
    string? Name,
    string? Title,
    string? Phone,
    string? Email,
    bool? IsPrimary,
    string? Remark);

public record RevealRequest(string? Reason);

public record FollowUpRequest(
    string? Channel,
    string Content,
    string? NextAction,
    DateTime? ContactedAt);

public record SetCustomerCreditRequest(decimal? CreditLimit, string? CreditStatus, string? Reason);

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

public record CustomerListRow(
    long CustomerId,
    string CustomerCode,
    string CustomerName,
    string? IndustryType,
    string Level,
    string Status,
    int ContactCount,
    int InquiryCount,
    DateTime CreatedAt,
    string? CustomerType = null,
    string? SourceChannel = null,
    string? BusinessModel = null,
    long? OwnerUserId = null,
    string? OwnerName = null,
    string? OwnershipType = null,
    string? LifecycleStage = null,
    string? PrivacyLevel = null,
    DateTime? ProtectionUntil = null,
    bool CanClaim = false,
    bool IsMine = false,
    long? PrimaryContactId = null,
    string? PrimaryContactName = null,
    string? PrimaryPhoneMasked = null);

/// <summary>客户详情：非负责人只拿基础字段，联系方式默认脱敏。</summary>
public sealed class CustomerDetailDto
{
    public long CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string? IndustryType { get; set; }
    public string? CustomerType { get; set; }
    public string? SourceChannel { get; set; }
    public string? BusinessModel { get; set; }
    public string Level { get; set; } = "C";
    public string Status { get; set; } = "prospect";
    public string? Address { get; set; }
    public string? Website { get; set; }
    public string? Remark { get; set; }
    public long? UmcUserId { get; set; }
    public long? OwnerUserId { get; set; }
    public string? OwnerName { get; set; }
    public long? OwnerDeptId { get; set; }
    public string OwnershipType { get; set; } = "private";
    public string LifecycleStage { get; set; } = "prospect";
    public string PrivacyLevel { get; set; } = "normal";
    public DateTime? ProtectionUntil { get; set; }
    public DateTime? LastFollowUpAt { get; set; }
    public decimal? CreditLimit { get; set; }
    public string CreditStatus { get; set; } = "active";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<CustomerScopeService.ContactView> Contacts { get; set; } = [];
    public int InquiryCount { get; set; }
    public bool CanManage { get; set; }
    public bool CanClaim { get; set; }
    public bool IsMasked { get; set; }
}

/// <summary>查重提示：只证明“客户已有主”，不含联系方式/地址等隐私字段。</summary>
public record DuplicateHint(
    long CustomerId,
    string CustomerCode,
    string CustomerName,
    long? OwnerUserId,
    string? OwnerName,
    long? OwnerDeptId,
    string OwnershipType,
    string LifecycleStage,
    string State,
    string Message);

public record FollowUpView(
    long FollowUpId,
    long CustomerId,
    long OwnerUserId,
    string Channel,
    string Content,
    string? NextAction,
    DateTime ContactedAt,
    long CreatedBy,
    DateTime CreatedAt,
    string Source = "manual",
    string? CreatedByName = null);

/// <summary>集团账号查看的全量跟进日志：跨客户、带负责人与记录人，不含联系方式等敏感字段。</summary>
public sealed record FollowUpLogView(
    long FollowUpId,
    long CustomerId,
    string CustomerCode,
    string CustomerName,
    long? OwnerUserId,
    string? OwnerName,
    long CreatedBy,
    string? CreatedByName,
    string Channel,
    string Source,
    string Content,
    string? NextAction,
    DateTime ContactedAt,
    DateTime CreatedAt);

public record AccessLogView(
    long Id,
    long CustomerId,
    long UserId,
    string? UserName,
    string Action,
    string? Reason,
    string? Detail,
    DateTime CreatedAt);

/// <summary>
/// 客户档案服务（YE-25）：服务端归属范围 + 字段脱敏 + 公海/查重/留痕。
/// 数据范围与脱敏口径统一走 <see cref="CustomerScopeService"/>，前端传参不可越权。
/// </summary>
public class CustomerService(CrmDbContext db, CustomerScopeService scope)
{
    // ── 范围与基础工具 ──────────────────────────────────────────────

    private IQueryable<CrmCustomer> VisibleQuery()
    {
        if (scope.IsGlobalAdmin) return db.Customers.AsQueryable();
        if (scope.IsTenantAdmin)
        {
            var deptIds = scope.TenantDeptIds;
            var userIds = scope.TenantUserIds;
            return db.Customers.Where(x =>
                (x.OwnerDeptId.HasValue && deptIds.Contains(x.OwnerDeptId.Value)) ||
                (x.OwnerUserId.HasValue && userIds.Contains(x.OwnerUserId.Value)));
        }
        var me = scope.CurrentUserId;
        return db.Customers.AsQueryable().Where(x =>
            x.OwnerUserId == null || x.OwnerUserId == me ||
            x.OwnershipType == DemoCompanyProfile.CustomerOwnershipTypes.Company);
    }

    private IQueryable<CrmCustomer> ManageableQuery()
    {
        if (scope.IsGlobalAdmin) return db.Customers.AsQueryable();
        if (scope.IsTenantAdmin)
        {
            var deptIds = scope.TenantDeptIds;
            var userIds = scope.TenantUserIds;
            return db.Customers.Where(x =>
                (x.OwnerDeptId.HasValue && deptIds.Contains(x.OwnerDeptId.Value)) ||
                (x.OwnerUserId.HasValue && userIds.Contains(x.OwnerUserId.Value)));
        }
        return db.Customers.AsQueryable().Where(x => x.OwnerUserId == scope.CurrentUserId);
    }

    private async Task<Dictionary<long, string>> OwnerNamesAsync(IEnumerable<long> ids)
    {
        var list = ids.Where(x => x > 0).Distinct().ToList();
        if (list.Count == 0) return new Dictionary<long, string>();
        return await db.SyncUsers.AsNoTracking()
            .Where(u => list.Contains(u.UmcUserId))
            .ToDictionaryAsync(u => u.UmcUserId, u => u.UserName);
    }

    /// <summary>保护期到期且无有效跟进 → 自动回池（幂等，列表/详情查询前调用）。</summary>
    public async Task<int> RecoverExpiredAsync()
    {
        var now = DateTime.UtcNow;
        var expired = await db.Customers
            .Where(c => c.OwnerUserId != null && c.ProtectionUntil != null && c.ProtectionUntil < now)
            .ToListAsync();
        var changed = 0;
        foreach (var c in expired)
        {
            if (c.LastFollowUpAt.HasValue && c.LastFollowUpAt.Value >= c.ProtectionUntil!.Value) continue;
            c.OwnerUserId = null;
            c.OwnerDeptId = null;
            c.OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Pool;
            c.LifecycleStage = DemoCompanyProfile.CustomerLifecycleStages.Pool;
            c.ProtectionUntil = null;
            c.UpdatedAt = now;
            db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
            {
                CustomerId = c.CustomerId, UserId = 0, UserName = "system",
                Action = "auto_release", Reason = "保护期到期且无有效跟进",
                CreatedAt = now,
            });
            changed++;
        }
        if (changed > 0) await db.SaveChangesAsync();
        return changed;
    }

    // ── 列表 / 详情 ────────────────────────────────────────────────

    public async Task<(List<CustomerListRow> Rows, int Total)> GetListAsync(
        string? keyword, string? level, string? status, int page = 1, int size = 20,
        string? scopeFilter = null, string? stage = null, string? rules = null)
    {
        await RecoverExpiredAsync();
        var q = VisibleQuery();

        // scope=mine/pool/all 只在可见范围内再收窄，不能突破 CanSee
        if (string.Equals(scopeFilter, "mine", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.OwnerUserId == scope.CurrentUserId);
        else if (string.Equals(scopeFilter, "pool", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.OwnerUserId == null);

        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.CustomerName.Contains(keyword) || x.CustomerCode.Contains(keyword));
        if (!string.IsNullOrWhiteSpace(level)) q = q.Where(x => x.Level == level);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(stage)) q = q.Where(x => x.LifecycleStage == stage);
        var extra = DynamicFilterBuilder.Build<CrmCustomer>(
            DynamicFilterBuilder.Parse(rules), CrmFilterSpecs.Customers());
        if (extra is not null) q = q.Where(extra);

        var total = await q.CountAsync();
        var customers = await q.AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(x => new
            {
                x.CustomerId, x.CustomerCode, x.CustomerName, x.IndustryType,
                x.Level, x.Status, x.CreatedAt, x.CustomerType, x.SourceChannel, x.BusinessModel,
                x.OwnerUserId, x.OwnershipType, x.LifecycleStage, x.PrivacyLevel, x.ProtectionUntil,
                ContactCount = x.Contacts.Count,
                InquiryCount = x.Inquiries.Count,
            })
            .ToListAsync();

        var ids = customers.Select(x => x.CustomerId).ToList();
        var contacts = await db.Contacts.AsNoTracking().Where(c => ids.Contains(c.CustomerId)).ToListAsync();
        var ownerNames = await OwnerNamesAsync(customers.Where(x => x.OwnerUserId.HasValue).Select(x => x.OwnerUserId!.Value));

        var rows = customers.Select(x =>
        {
            var primary = contacts.Where(c => c.CustomerId == x.CustomerId && c.IsPrimary)
                .OrderBy(c => c.ContactId).FirstOrDefault()
                ?? contacts.Where(c => c.CustomerId == x.CustomerId).OrderBy(c => c.ContactId).FirstOrDefault();
            string? ownerName = null;
            if (x.OwnerUserId.HasValue) ownerNames.TryGetValue(x.OwnerUserId.Value, out ownerName);
            return new CustomerListRow(
                x.CustomerId, x.CustomerCode, x.CustomerName, x.IndustryType,
                x.Level, x.Status, x.ContactCount, x.InquiryCount, x.CreatedAt,
                x.CustomerType, x.SourceChannel, x.BusinessModel,
                x.OwnerUserId, ownerName, x.OwnershipType, x.LifecycleStage, x.PrivacyLevel, x.ProtectionUntil,
                !scope.IsAdmin && x.OwnerUserId == null,
                x.OwnerUserId == scope.CurrentUserId,
                primary?.ContactId, primary?.Name,
                scope.IsAdmin ? primary?.Phone : CustomerScopeService.MaskPhone(primary?.Phone));
        }).ToList();

        return (rows, total);
    }

    public async Task<CustomerDetailDto?> GetDetailAsync(long id)
    {
        await RecoverExpiredAsync();
        var c = await VisibleQuery().AsNoTracking()
            .Include(x => x.Contacts)
            .FirstOrDefaultAsync(x => x.CustomerId == id);
        if (c == null) return null;
        return await ToDetailAsync(c);
    }

    /// <summary>兼容旧调用：返回范围内的实体（未跟踪），供只读取值的场景使用。</summary>
    public async Task<CrmCustomer?> GetByIdAsync(long id) =>
        await VisibleQuery().AsNoTracking().FirstOrDefaultAsync(x => x.CustomerId == id);

    private async Task<CustomerDetailDto> ToDetailAsync(CrmCustomer c)
    {
        var contacts = c.Contacts.Count > 0
            ? c.Contacts
            : await db.Contacts.AsNoTracking().Where(x => x.CustomerId == c.CustomerId).ToListAsync();
        string? ownerName = null;
        if (c.OwnerUserId.HasValue)
        {
            var names = await OwnerNamesAsync([c.OwnerUserId.Value]);
            names.TryGetValue(c.OwnerUserId.Value, out ownerName);
        }
        var inquiryCount = await db.Inquiries.AsNoTracking().CountAsync(x => x.CustomerId == c.CustomerId);
        var masked = !scope.IsAdmin;
        return new CustomerDetailDto
        {
            CustomerId = c.CustomerId,
            CustomerCode = c.CustomerCode,
            CustomerName = c.CustomerName,
            IndustryType = masked ? null : c.IndustryType,
            CustomerType = c.CustomerType,
            SourceChannel = c.SourceChannel,
            BusinessModel = c.BusinessModel,
            Level = c.Level,
            Status = c.Status,
            Address = masked ? null : c.Address,
            Website = masked ? null : c.Website,
            Remark = masked ? null : c.Remark,
            UmcUserId = masked ? null : c.UmcUserId,
            OwnerUserId = c.OwnerUserId,
            OwnerName = ownerName,
            OwnerDeptId = masked ? null : c.OwnerDeptId,
            OwnershipType = c.OwnershipType,
            LifecycleStage = c.LifecycleStage,
            PrivacyLevel = c.PrivacyLevel,
            // 保护期/有效跟进时间是业务状态，不是隐私字段；负责人需要看到
            ProtectionUntil = c.ProtectionUntil,
            LastFollowUpAt = c.LastFollowUpAt,
            CreditLimit = c.CreditLimit,
            CreditStatus = c.CreditStatus,
            CreatedBy = c.CreatedBy,
            CreatedAt = c.CreatedAt,
            UpdatedAt = c.UpdatedAt,
            Contacts = contacts.OrderBy(x => x.ContactId)
                .Select(x => scope.ToContactView(x)).ToList(),
            InquiryCount = inquiryCount,
            CanManage = scope.CanManage(c),
            CanClaim = scope.CanClaim(c),
            IsMasked = masked,
        };
    }

    public async Task<List<CustomerScopeService.ContactView>> GetContactsAsync(long customerId)
    {
        var c = await VisibleQuery().AsNoTracking()
            .Include(x => x.Contacts)
            .FirstOrDefaultAsync(x => x.CustomerId == customerId);
        if (c == null) return [];
        return c.Contacts.OrderBy(x => x.ContactId)
            .Select(x => scope.ToContactView(x)).ToList();
    }

    // ── 客户/联系人写操作（负责人或管理员）──────────────────────────

    public async Task<CrmCustomer> CreateAsync(
        string name, string? industryType, string level, string status,
        string? address, string? website, string? remark, long createdBy,
        string? customerType = null, string? lifecycleStage = null, string? privacyLevel = null,
        long? ownerUserId = null, long? ownerDeptId = null)
    {
        var code = await GenerateCodeAsync();
        var now = DateTime.UtcNow;
        var type = string.IsNullOrWhiteSpace(customerType) ? DemoCompanyProfile.CustomerTypes.Customer : customerType.Trim();
        var owner = scope.IsAdmin && ownerUserId.HasValue ? ownerUserId.Value : scope.CurrentUserId;
        var customer = new CrmCustomer
        {
            CustomerCode = code,
            CustomerName = name,
            CustomerType = type,
            IndustryType = industryType,
            Level = level,
            Status = status,
            Address = address,
            Website = website,
            Remark = remark,
            OwnerUserId = owner,
            OwnerDeptId = ownerDeptId,
            OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Private,
            LifecycleStage = string.IsNullOrWhiteSpace(lifecycleStage) ? DemoCompanyProfile.CustomerLifecycleStages.Prospect : lifecycleStage.Trim(),
            PrivacyLevel = string.IsNullOrWhiteSpace(privacyLevel) ? DemoCompanyProfile.CustomerPrivacyLevels.Restricted : privacyLevel.Trim(),
            ProtectionUntil = now.AddDays(DemoCompanyProfile.ProtectionDaysFor(type)),
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    public async Task<string?> UpdateAsync(
        long id, string? name, string? industryType, string? level, string? status,
        string? address, string? website, string? remark,
        string? customerType = null, string? lifecycleStage = null, string? privacyLevel = null,
        long? ownerUserId = null)
    {
        var customer = await ManageableQuery().FirstOrDefaultAsync(x => x.CustomerId == id);
        if (customer == null) return "客户不存在或无权访问";

        if (!string.IsNullOrWhiteSpace(name)) customer.CustomerName = name;
        if (!string.IsNullOrWhiteSpace(customerType)) customer.CustomerType = customerType.Trim();
        if (!string.IsNullOrWhiteSpace(lifecycleStage)) customer.LifecycleStage = lifecycleStage.Trim();
        if (!string.IsNullOrWhiteSpace(privacyLevel)) customer.PrivacyLevel = privacyLevel.Trim();
        if (industryType != null) customer.IndustryType = industryType;
        if (!string.IsNullOrWhiteSpace(level)) customer.Level = level;
        if (!string.IsNullOrWhiteSpace(status)) customer.Status = status;
        if (address != null) customer.Address = address;
        if (website != null) customer.Website = website;
        if (remark != null) customer.Remark = remark;
        // 归属变更只允许管理员，防止业务员私下转客户
        if (scope.IsAdmin && ownerUserId.HasValue)
        {
            customer.OwnerUserId = ownerUserId.Value;
            customer.OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Private;
        }
        customer.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<string?> DeleteAsync(long id)
    {
        var customer = await ManageableQuery()
            .Include(x => x.Inquiries)
            .FirstOrDefaultAsync(x => x.CustomerId == id);
        if (customer == null) return "客户不存在或无权访问";
        if (customer.Inquiries.Any()) return "该客户下有询盘，无法删除";
        if (await db.Contracts.AnyAsync(x => x.CustomerId == id)) return "该客户下有合同，无法删除";
        db.Customers.Remove(customer);
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<CrmContact?> AddContactAsync(
        long customerId, string name, string? title, string? phone, string? email,
        bool isPrimary, string? remark)
    {
        if (!await ManageableQuery().AnyAsync(x => x.CustomerId == customerId)) return null;
        var contact = new CrmContact
        {
            CustomerId = customerId,
            Name = name,
            Title = title,
            Phone = phone,
            Email = email,
            IsPrimary = isPrimary,
            Remark = remark,
            CreatedAt = DateTime.UtcNow,
        };
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();
        return contact;
    }

    public async Task<string?> UpdateContactAsync(
        long contactId, string? name, string? title, string? phone, string? email,
        bool? isPrimary, string? remark)
    {
        var contact = await db.Contacts.Include(x => x.Customer)
            .FirstOrDefaultAsync(x => x.ContactId == contactId);
        if (contact == null || contact.Customer == null || !scope.CanManage(contact.Customer))
            return "联系人不存在或无权访问";
        if (!string.IsNullOrWhiteSpace(name)) contact.Name = name;
        if (title != null) contact.Title = title;
        if (phone != null) contact.Phone = phone;
        if (email != null) contact.Email = email;
        if (isPrimary.HasValue) contact.IsPrimary = isPrimary.Value;
        if (remark != null) contact.Remark = remark;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<string?> DeleteContactAsync(long contactId)
    {
        var contact = await db.Contacts.Include(x => x.Customer)
            .FirstOrDefaultAsync(x => x.ContactId == contactId);
        if (contact == null || contact.Customer == null || !scope.CanManage(contact.Customer))
            return "联系人不存在或无权访问";
        db.Contacts.Remove(contact);
        await db.SaveChangesAsync();
        return null;
    }

    // ── 查重 / 公海 / 留痕 ──────────────────────────────────────────

    /// <summary>
    /// 客户查重：名称模糊 + 手机号精确。只返回"已有主"提示，不返回联系方式、地址、跟进记录。
    /// 用来回答"这个客户是不是同事的"，同时避免隐私泄露。
    /// </summary>
    public async Task<List<DuplicateHint>> CheckDuplicateAsync(string? name, string? phone)
    {
        var found = new List<CrmCustomer>();
        if (!string.IsNullOrWhiteSpace(name))
        {
            var keyword = name.Trim();
            found.AddRange(await db.Customers.AsNoTracking()
                .Where(c => c.CustomerName.Contains(keyword) || c.CustomerCode.Contains(keyword))
                .Take(20).ToListAsync());
        }
        if (!string.IsNullOrWhiteSpace(phone))
        {
            var number = phone.Trim();
            var ids = await db.Contacts.AsNoTracking()
                .Where(c => c.Phone == number).Select(c => c.CustomerId).ToListAsync();
            if (ids.Count > 0)
                found.AddRange(await db.Customers.AsNoTracking()
                    .Where(c => ids.Contains(c.CustomerId)).Take(20).ToListAsync());
        }

        var names = await OwnerNamesAsync(found.Where(c => c.OwnerUserId.HasValue).Select(c => c.OwnerUserId!.Value));
        var me = scope.CurrentUserId;
        return found.GroupBy(c => c.CustomerId).Select(g => g.First()).Select(c =>
        {
            string? ownerName = null;
            if (c.OwnerUserId.HasValue) names.TryGetValue(c.OwnerUserId.Value, out ownerName);
            string state = c.OwnerUserId == null ? "pool"
                : c.OwnerUserId == me ? "mine" : "occupied";
            var message = state switch
            {
                "mine" => "这是你名下的客户",
                "pool" => "公海客户，可申请领取",
                _ => $"该客户由 {ownerName ?? $"用户{c.OwnerUserId}"}（部门 {c.OwnerDeptId?.ToString() ?? "—"}）跟进中，请联系管理员协调",
            };
            return new DuplicateHint(
                c.CustomerId, c.CustomerCode, c.CustomerName,
                c.OwnerUserId, ownerName, c.OwnerDeptId,
                c.OwnershipType, c.LifecycleStage, state, message);
        }).ToList();
    }

    public async Task<CustomerDetailDto?> ClaimAsync(long id)
    {
        await RecoverExpiredAsync();
        var c = await db.Customers.FirstOrDefaultAsync(x => x.CustomerId == id && x.OwnerUserId == null);
        if (c == null) return null;
        var now = DateTime.UtcNow;
        c.OwnerUserId = scope.CurrentUserId;
        c.OwnerDeptId = null;
        c.OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Private;
        if (c.LifecycleStage == DemoCompanyProfile.CustomerLifecycleStages.Pool)
            c.LifecycleStage = DemoCompanyProfile.CustomerLifecycleStages.Prospect;
        c.ProtectionUntil = now.AddDays(DemoCompanyProfile.ProtectionDaysFor(c.CustomerType));
        c.UpdatedAt = now;
        db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
        {
            CustomerId = c.CustomerId, UserId = scope.CurrentUserId, UserName = scope.CurrentUserName,
            Action = "claim", Reason = "领取公海客户", CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return await GetDetailAsync(c.CustomerId);
    }

    public async Task<bool> ReleaseAsync(long id)
    {
        var c = await ManageableQuery().FirstOrDefaultAsync(x => x.CustomerId == id);
        if (c == null) return false;
        var now = DateTime.UtcNow;
        c.OwnerUserId = null;
        c.OwnerDeptId = null;
        c.OwnershipType = DemoCompanyProfile.CustomerOwnershipTypes.Pool;
        c.LifecycleStage = DemoCompanyProfile.CustomerLifecycleStages.Pool;
        c.ProtectionUntil = null;
        c.UpdatedAt = now;
        db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
        {
            CustomerId = c.CustomerId, UserId = scope.CurrentUserId, UserName = scope.CurrentUserName,
            Action = "release", Reason = "负责人退回公海", CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>查看明文联系方式：理由必填，每次调用写审计日志。</summary>
    public async Task<CustomerScopeService.ContactView?> RevealContactAsync(long customerId, long contactId, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return null;
        var c = await ManageableQuery().FirstOrDefaultAsync(x => x.CustomerId == customerId);
        if (c == null) return null;
        var contact = await db.Contacts.FirstOrDefaultAsync(x => x.ContactId == contactId && x.CustomerId == customerId);
        if (contact == null) return null;
        db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
        {
            CustomerId = customerId, UserId = scope.CurrentUserId, UserName = scope.CurrentUserName,
            Action = "reveal_contact", Reason = reason.Trim(),
            Detail = $"contact#{contactId}", CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return scope.ToContactView(contact, reveal: true);
    }

    public async Task<FollowUpView?> AddFollowUpAsync(long customerId, string channel, string content,
        string? nextAction, DateTime? contactedAt)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var c = await ManageableQuery().FirstOrDefaultAsync(x => x.CustomerId == customerId);
        if (c == null) return null;
        var now = DateTime.UtcNow;
        var entity = new CrmCustomerFollowUp
        {
            CustomerId = customerId,
            OwnerUserId = c.OwnerUserId ?? scope.CurrentUserId,
            Channel = string.IsNullOrWhiteSpace(channel) ? "phone" : channel.Trim(),
            Content = content.Trim(),
            NextAction = string.IsNullOrWhiteSpace(nextAction) ? null : nextAction.Trim(),
            ContactedAt = contactedAt ?? now,
            Source = "manual",
            CreatedBy = scope.CurrentUserId,
            CreatedByName = scope.CurrentUserName,
            CreatedAt = now,
        };
        db.CustomerFollowUps.Add(entity);
        c.LastFollowUpAt = entity.ContactedAt;
        db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
        {
            CustomerId = customerId, UserId = scope.CurrentUserId, UserName = scope.CurrentUserName,
            Action = "follow_up", Reason = entity.Channel, Detail = entity.Content, CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return new FollowUpView(entity.FollowUpId, entity.CustomerId, entity.OwnerUserId,
            entity.Channel, entity.Content, entity.NextAction, entity.ContactedAt, entity.CreatedBy, entity.CreatedAt,
            entity.Source, entity.CreatedByName);
    }

    public async Task<List<FollowUpView>> GetFollowUpsAsync(long customerId)
    {
        if (!await ManageableQuery().AnyAsync(x => x.CustomerId == customerId)) return [];
        return await db.CustomerFollowUps.AsNoTracking()
            .Where(x => x.CustomerId == customerId)
            .OrderByDescending(x => x.ContactedAt)
            .Select(x => new FollowUpView(x.FollowUpId, x.CustomerId, x.OwnerUserId,
                x.Channel, x.Content, x.NextAction, x.ContactedAt, x.CreatedBy, x.CreatedAt,
                x.Source, x.CreatedByName))
            .ToListAsync();
    }

    /// <summary>
    /// 集团账号跟进日志：全量跨客户查询，仅 admin / yiyi_admin 可用；业务员返回 null（接口 404）。
    /// 日期窗口按联系时间过滤，左闭右开；最多返回 500 条避免大表无界扫描。
    /// </summary>
    public async Task<List<FollowUpLogView>?> GetFollowUpLogAsync(
        long? ownerUserId, string? customerKeyword, string? from, string? to, string? keyword, string? rules = null)
    {
        if (!scope.IsAdmin) return null;

        var q = from f in db.CustomerFollowUps.AsNoTracking()
                join c in db.Customers.AsNoTracking() on f.CustomerId equals c.CustomerId into gj
                from c in gj.DefaultIfEmpty()
                select new CrmFilterSpecs.FollowUpLogRow { F = f, C = c };

        if (scope.IsTenantAdmin)
        {
            var deptIds = scope.TenantDeptIds;
            var userIds = scope.TenantUserIds;
            q = q.Where(x => x.C != null &&
                ((x.C.OwnerDeptId.HasValue && deptIds.Contains(x.C.OwnerDeptId.Value)) ||
                 (x.C.OwnerUserId.HasValue && userIds.Contains(x.C.OwnerUserId.Value))));
        }

        if (ownerUserId.HasValue)
            q = q.Where(x => x.C != null && x.C.OwnerUserId == ownerUserId.Value);
        if (!string.IsNullOrWhiteSpace(customerKeyword))
        {
            var kw = customerKeyword.Trim();
            q = q.Where(x => x.C != null && (x.C.CustomerName.Contains(kw) || x.C.CustomerCode.Contains(kw)));
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            q = q.Where(x => x.F.Content.Contains(kw)
                || (x.F.NextAction ?? "").Contains(kw)
                || (x.F.CreatedByName ?? "").Contains(kw));
        }
        var start = ParseLogDate(from);
        if (start.HasValue) q = q.Where(x => x.F.ContactedAt >= start.Value);
        var endExclusive = ParseLogDate(to)?.AddDays(1);
        if (endExclusive.HasValue) q = q.Where(x => x.F.ContactedAt < endExclusive.Value);

        var extra = DynamicFilterBuilder.Build<CrmFilterSpecs.FollowUpLogRow>(
            DynamicFilterBuilder.Parse(rules), CrmFilterSpecs.FollowUpLogs());
        if (extra is not null) q = q.Where(extra);

        var rows = await q.OrderByDescending(x => x.F.ContactedAt)
            .ThenByDescending(x => x.F.FollowUpId).Take(500).ToListAsync();
        var ownerNames = await OwnerNamesAsync(rows.Select(x => x.C?.OwnerUserId ?? 0));

        return rows.Select(x =>
        {
            var ownerId = x.C?.OwnerUserId;
            var ownerName = ownerId.HasValue && ownerNames.TryGetValue(ownerId.Value, out var n) ? n : null;
            return new FollowUpLogView(
                x.F.FollowUpId, x.F.CustomerId,
                x.C?.CustomerCode ?? "", x.C?.CustomerName ?? $"客户#{x.F.CustomerId}",
                ownerId, ownerName,
                x.F.CreatedBy, x.F.CreatedByName, x.F.Channel, x.F.Source,
                x.F.Content, x.F.NextAction, x.F.ContactedAt, x.F.CreatedAt);
        }).ToList();
    }

    private static DateTime? ParseLogDate(string? value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date : null;

    /// <summary>合规审计：仅管理员可查某客户的敏感操作日志。</summary>
    public async Task<List<AccessLogView>?> GetAccessLogsAsync(long customerId)
    {
        if (!scope.IsAdmin) return null;
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.CustomerId == customerId);
        if (customer is null || !scope.CanSee(customer)) return null;
        return await db.CustomerAccessLogs.AsNoTracking()
            .Where(x => x.CustomerId == customerId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new AccessLogView(x.Id, x.CustomerId, x.UserId, x.UserName,
                x.Action, x.Reason, x.Detail, x.CreatedAt))
            .ToListAsync();
    }

    private async Task<string> GenerateCodeAsync()
    {
        var today = DateTime.UtcNow.ToString("yyyyMMdd");
        var prefix = $"CUS-{today}-";
        var codes = await db.Customers
            .Where(x => x.CustomerCode.StartsWith(prefix))
            .Select(x => x.CustomerCode).ToListAsync();
        int seq = 1;
        var nums = codes.Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0).Where(n => n > 0);
        if (nums.Any()) seq = nums.Max() + 1;
        return $"{prefix}{seq:D3}";
    }
}

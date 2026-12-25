using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>
/// 线索/潜客服务：百度/抖音加盟大量潜客、企微私域定制、1688 批量采购线索。
/// 转化动作把线索一键转为客户，并回写 ConvertedCustomerId + Stage=converted（幂等：已转化直接返回）。
/// </summary>
public class LeadService(CrmDbContext db)
{
    public async Task<(List<CrmLead> Rows, int Total)> GetListAsync(
        string? keyword, string? source, string? model, string? stage, int page = 1, int size = 20, string? rules = null)
    {
        var query = db.Leads.AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword))
            query = query.Where(x => x.LeadName.Contains(keyword) || x.LeadCode.Contains(keyword)
                || (x.ContactName != null && x.ContactName.Contains(keyword)));
        if (!string.IsNullOrWhiteSpace(source)) query = query.Where(x => x.SourceChannel == source);
        if (!string.IsNullOrWhiteSpace(model)) query = query.Where(x => x.BusinessModel == model);
        if (!string.IsNullOrWhiteSpace(stage)) query = query.Where(x => x.Stage == stage);
        var extra = DynamicFilterBuilder.Build<CrmLead>(
            DynamicFilterBuilder.Parse(rules), CrmFilterSpecs.Leads());
        if (extra is not null) query = query.Where(extra);

        var total = await query.CountAsync();
        var rows = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * size).Take(size)
            .ToListAsync();
        return (rows, total);
    }

    public async Task<CrmLead?> GetByIdAsync(long id) => await db.Leads.FindAsync(id);

    public async Task<CrmLead> CreateAsync(
        string name, string? source, string? model, string? stage, string? intent,
        string? contact, string? phone, string? remark, long createdBy)
    {
        var now = DateTime.UtcNow;
        var lead = new CrmLead
        {
            LeadCode = await GenerateCodeAsync(),
            LeadName = name,
            SourceChannel = DemoCompanyProfile.LeadSources.IsValid(source)
                ? DemoCompanyProfile.LeadSources.Normalize(source) : DemoCompanyProfile.LeadSources.WechatPrivate,
            BusinessModel = DemoCompanyProfile.CustomerBusinessModels.IsValid(model)
                ? DemoCompanyProfile.CustomerBusinessModels.Normalize(model) : DemoCompanyProfile.CustomerBusinessModels.Bulk,
            Stage = DemoCompanyProfile.LeadStages.IsValid(stage)
                ? DemoCompanyProfile.LeadStages.Normalize(stage) : DemoCompanyProfile.LeadStages.New,
            IntentLevel = intent,
            ContactName = contact,
            Phone = phone,
            Remark = remark,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Leads.Add(lead);
        await db.SaveChangesAsync();
        return lead;
    }

    public async Task<string?> UpdateStageAsync(long id, string? stage, string? remark)
    {
        var lead = await db.Leads.FindAsync(id);
        if (lead == null) return "线索不存在";
        if (!string.IsNullOrWhiteSpace(stage))
        {
            if (!DemoCompanyProfile.LeadStages.IsValid(stage)) return "无效的线索阶段";
            lead.Stage = DemoCompanyProfile.LeadStages.Normalize(stage);
        }
        if (remark != null) lead.Remark = remark;
        lead.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>转化为正式客户：业务模式/来源渠道带入客户档案；幂等（已转化直接返回既有客户）。</summary>
    public async Task<(CrmCustomer? Customer, string? Error)> ConvertAsync(long id, long userId, string? level)
    {
        var lead = await db.Leads.FindAsync(id);
        if (lead == null) return (null, "线索不存在");
        if (lead.ConvertedCustomerId.HasValue)
        {
            var existing = await db.Customers.FindAsync(lead.ConvertedCustomerId.Value);
            return (existing, null);
        }

        var now = DateTime.UtcNow;
        // 业务模式映射到客户类型：加盟→加盟商，代理→代理商，其余→客户
        var customerType = lead.BusinessModel switch
        {
            DemoCompanyProfile.CustomerBusinessModels.Franchise => DemoCompanyProfile.CustomerTypes.Franchisee,
            DemoCompanyProfile.CustomerBusinessModels.Agency => DemoCompanyProfile.CustomerTypes.Agent,
            _ => DemoCompanyProfile.CustomerTypes.Customer,
        };
        var customer = new CrmCustomer
        {
            CustomerCode = await GenerateCustomerCodeAsync(),
            CustomerName = lead.LeadName,
            CustomerType = customerType,
            SourceChannel = lead.SourceChannel,
            BusinessModel = lead.BusinessModel,
            IndustryType = "潮玩",
            Level = string.IsNullOrWhiteSpace(level) ? "C" : level!,
            Status = "active",
            Remark = $"由线索 {lead.LeadCode} 转化",
            CreatedBy = userId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(); // 拿到 CustomerId

        lead.ConvertedCustomerId = customer.CustomerId;
        lead.Stage = DemoCompanyProfile.LeadStages.Converted;
        lead.UpdatedAt = now;
        await db.SaveChangesAsync();
        return (customer, null);
    }

    private async Task<string> GenerateCodeAsync()
    {
        var prefix = "LED-";
        var codes = await db.Leads.Where(x => x.LeadCode.StartsWith(prefix))
            .Select(x => x.LeadCode).ToListAsync();
        var seq = codes.Select(c => int.TryParse(c.Substring(prefix.Length), out var n) ? n : 0)
            .Where(n => n > 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{seq:D3}";
    }

    private async Task<string> GenerateCustomerCodeAsync()
    {
        var prefix = $"CUS-{DateTime.UtcNow:yyyyMMdd}-";
        var codes = await db.Customers.Where(x => x.CustomerCode.StartsWith(prefix))
            .Select(x => x.CustomerCode).ToListAsync();
        var seq = codes.Select(c => int.TryParse(c.Substring(prefix.Length), out var n) ? n : 0)
            .Where(n => n > 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{seq:D3}";
    }
}

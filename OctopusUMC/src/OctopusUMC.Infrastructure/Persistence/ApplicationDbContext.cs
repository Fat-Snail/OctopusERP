using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using OctopusUMC.Core.Domain.Entities;
using System.Text.Json;

namespace OctopusUMC.Infrastructure.Persistence;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options) { }

    // 主实体
    public DbSet<User>      Users      => Set<User>();
    public DbSet<Role>      Roles      => Set<Role>();
    public DbSet<Dept>      Depts      => Set<Dept>();
    public DbSet<Menu>      Menus      => Set<Menu>();
    public DbSet<Post>      Posts      => Set<Post>();
    public DbSet<DictType>  DictTypes  => Set<DictType>();
    public DbSet<DictData>  DictDatas  => Set<DictData>();
    public DbSet<Notice>    Notices    => Set<Notice>();
    public DbSet<Job>       Jobs       => Set<Job>();
    public DbSet<JobLog>    JobLogs    => Set<JobLog>();
    public DbSet<SysConfig> Configs    => Set<SysConfig>();
    public DbSet<OssFile>   OssFiles   => Set<OssFile>();
    public DbSet<OperLog>   OperLogs   => Set<OperLog>();
    public DbSet<LoginInfo> LoginInfos => Set<LoginInfo>();
    public DbSet<AuditLog>  AuditLogs  => Set<AuditLog>();
    public DbSet<OidcClient> OidcClients => Set<OidcClient>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<SmsSendRecord> SmsSendRecords => Set<SmsSendRecord>();

    // 关联表
    public DbSet<UserDept> UserDepts => Set<UserDept>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RoleMenu> RoleMenus => Set<RoleMenu>();
    public DbSet<RoleDept> RoleDepts => Set<RoleDept>();

    // 第三方登录
    public DbSet<WechatExternalLogin> WechatLogins => Set<WechatExternalLogin>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // OpenIddict 实体表
        modelBuilder.UseOpenIddict();

        // MySQL utf8mb4 每字符 4 字节；IX_OpenIddictTokens_ApplicationId_Status_Subject_Type
        // 默认 Subject varchar(400) → 1600 字节，合计 3420 > 3072 上限，必须收窄
        modelBuilder.Entity<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreApplication>(e =>
            e.Property(a => a.ClientId).HasMaxLength(100));
        modelBuilder.Entity<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreToken>(e =>
            e.Property(t => t.Subject).HasMaxLength(200));
        modelBuilder.Entity<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>(e =>
            e.Property(a => a.Subject).HasMaxLength(200));

        // ValueConverter for List<string> → JSON string (for OidcClient)
        var stringListConverter = new ValueConverter<List<string>, string>(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>()
        );
        var stringListComparer = new ValueComparer<List<string>>(
            (l, r) => l != null && r != null && l.SequenceEqual(r),
            c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v == null ? 0 : v.GetHashCode())),
            c => c.ToList()
        );

        // ── User ─────────────────────────────────────────────
        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("sys_user");

            // ADR-010：用户类型与来源，用于把「客户」挡在下游同步之外
            e.Property(u => u.UserType).HasMaxLength(32).HasDefaultValue("employee");
            e.Property(u => u.Source).HasMaxLength(32).HasDefaultValue("umc");
            e.Property(u => u.KcSub).HasMaxLength(64);
            e.HasIndex(u => u.KcSub);
            e.HasKey(u => u.UserId);
            e.Property(u => u.UserId).ValueGeneratedOnAdd();
            e.Ignore(u => u.UserDepts);
            e.Ignore(u => u.UserRoles);
        });

        // ── Role ─────────────────────────────────────────────
        modelBuilder.Entity<Role>(e =>
        {
            e.ToTable("sys_role");
            e.HasKey(r => r.RoleId);
            e.Property(r => r.RoleId).ValueGeneratedOnAdd();
            e.Ignore(r => r.RoleMenus);
            e.Ignore(r => r.RoleDepts);
        });

        // ── Dept ─────────────────────────────────────────────
        modelBuilder.Entity<Dept>(e =>
        {
            e.ToTable("sys_dept");
            e.HasKey(d => d.DeptId);
            e.Property(d => d.DeptId).ValueGeneratedOnAdd();
            e.Ignore(d => d.Children);
        });

        // ── Menu ─────────────────────────────────────────────
        modelBuilder.Entity<Menu>(e =>
        {
            e.ToTable("sys_menu");
            e.HasKey(m => m.MenuId);
            e.Property(m => m.MenuId).ValueGeneratedOnAdd();
            // SchemaUpgrader 读这个值生成 ALTER TABLE 的默认值；不声明的话
            // 历史行会被兜底成 ''，导致 my-routes 按 SystemCode='umc' 过滤时菜单全空。
            e.Property(m => m.SystemCode).HasDefaultValue("umc");
            e.Ignore(m => m.Children);
        });

        // ── Post ─────────────────────────────────────────────
        modelBuilder.Entity<Post>(e =>
        {
            e.ToTable("sys_post");
            e.HasKey(p => p.PostId);
            e.Property(p => p.PostId).ValueGeneratedOnAdd();
        });

        // ── UserDept（关联表）────────────────────────────────
        modelBuilder.Entity<UserDept>(e =>
        {
            e.ToTable("sys_user_dept");
            e.HasKey(ud => new { ud.UserId, ud.DeptId });
        });

        // ── UserRole（关联表）────────────────────────────────
        modelBuilder.Entity<UserRole>(e =>
        {
            e.ToTable("sys_user_role");
            e.HasKey(ur => new { ur.UserId, ur.RoleId });
        });

        // ── RoleMenu（关联表）────────────────────────────────
        modelBuilder.Entity<RoleMenu>(e =>
        {
            e.ToTable("sys_role_menu");
            e.HasKey(rm => new { rm.RoleId, rm.MenuId });
        });

        // ── RoleDept（关联表）────────────────────────────────
        modelBuilder.Entity<RoleDept>(e =>
        {
            e.ToTable("sys_role_dept");
            e.HasKey(rd => new { rd.RoleId, rd.DeptId });
        });

        // ── DictType ─────────────────────────────────────────
        modelBuilder.Entity<DictType>(e =>
        {
            e.ToTable("sys_dict_type");
            e.HasKey(t => t.DictId);
            e.Property(t => t.DictId).ValueGeneratedOnAdd();
        });

        // ── DictData ─────────────────────────────────────────
        modelBuilder.Entity<DictData>(e =>
        {
            e.ToTable("sys_dict_data");
            e.HasKey(d => d.DictCode);
            e.Property(d => d.DictCode).ValueGeneratedOnAdd();
        });

        // ── Notice ───────────────────────────────────────────
        modelBuilder.Entity<Notice>(e =>
        {
            e.ToTable("sys_notice");
            e.HasKey(n => n.NoticeId);
            e.Property(n => n.NoticeId).ValueGeneratedOnAdd();
        });

        // ── UserNotification (P9 跨系统通知中心) ──────────────
        modelBuilder.Entity<UserNotification>(e =>
        {
            e.ToTable("sys_user_notification");
            e.HasKey(n => n.NotificationId);
            e.Property(n => n.NotificationId).ValueGeneratedOnAdd();
            e.HasIndex(n => new { n.UserId, n.IsRead });
            e.HasIndex(n => n.CreatedAt);
        });

        // ── SmsSendRecord (FR-09 短信发送记录) ─────────────────
        modelBuilder.Entity<SmsSendRecord>(e =>
        {
            e.ToTable("sys_sms_send_record");
            e.HasKey(r => r.RecordId);
            e.Property(r => r.RecordId).ValueGeneratedOnAdd();
            e.HasIndex(r => r.Phone);
            e.HasIndex(r => r.SentAt);
        });

        // ── Job ──────────────────────────────────────────────
        modelBuilder.Entity<Job>(e =>
        {
            e.ToTable("sys_job");
            e.HasKey(j => j.JobId);
            e.Property(j => j.JobId).ValueGeneratedOnAdd();
        });

        // ── JobLog ───────────────────────────────────────────
        modelBuilder.Entity<JobLog>(e =>
        {
            e.ToTable("sys_job_log");
            e.HasKey(l => l.JobLogId);
            e.Property(l => l.JobLogId).ValueGeneratedOnAdd();
        });

        // ── SysConfig ────────────────────────────────────────
        modelBuilder.Entity<SysConfig>(e =>
        {
            e.ToTable("sys_config");
            e.HasKey(c => c.ConfigId);
            e.Property(c => c.ConfigId).ValueGeneratedOnAdd();
        });

        // ── OssFile ──────────────────────────────────────────
        modelBuilder.Entity<OssFile>(e =>
        {
            e.ToTable("sys_oss");
            e.HasKey(f => f.OssId);
            e.Property(f => f.OssId).ValueGeneratedOnAdd();
        });

        // ── OperLog ──────────────────────────────────────────
        modelBuilder.Entity<OperLog>(e =>
        {
            e.ToTable("sys_oper_log");
            e.HasKey(l => l.OperId);
            e.Property(l => l.OperId).ValueGeneratedOnAdd();
        });

        // ── LoginInfo ────────────────────────────────────────
        modelBuilder.Entity<LoginInfo>(e =>
        {
            e.ToTable("sys_logininfor");
            e.HasKey(l => l.InfoId);
            e.Property(l => l.InfoId).ValueGeneratedOnAdd();
        });

        // ── AuditLog（追加写审计流水）────────────────────────
        modelBuilder.Entity<AuditLog>(e =>
        {
            e.ToTable("sys_audit_log");
            e.HasKey(e2 => e2.EventId);
            e.Property(e2 => e2.EventId).ValueGeneratedOnAdd();
            e.HasIndex(e2 => new { e2.System, e2.EventId });
            e.HasIndex(e2 => new { e2.UserId, e2.EventId });
            e.HasIndex(e2 => new { e2.OccurredAt, e2.EventId });
            e.HasIndex(e2 => new { e2.Tenant, e2.EventId });
        });

        // ── OidcClient ───────────────────────────────────────
        modelBuilder.Entity<OidcClient>(e =>
        {
            e.ToTable("tool_oidc_client");
            e.HasKey(c => c.Id);
            e.Property(c => c.RedirectUris)
             .HasConversion(stringListConverter, stringListComparer)
             .HasColumnType("TEXT");
            e.Property(c => c.PostLogoutRedirectUris)
             .HasConversion(stringListConverter, stringListComparer)
             .HasColumnType("TEXT");
        });

        // ── WechatExternalLogin ──────────────────────────────
        modelBuilder.Entity<WechatExternalLogin>(e =>
        {
            e.ToTable("sys_wechat_login");
            e.HasKey(w => w.Id);
            e.Property(w => w.Id).ValueGeneratedOnAdd();
            e.HasIndex(w => w.OpenId).IsUnique();
        });
    }

    public override int SaveChanges()
    {
        GuardAuditImmutable();
        return base.SaveChanges();
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        GuardAuditImmutable();
        return await base.SaveChangesAsync(cancellationToken);
    }

    /// <summary>审计流水只可追加：任何更新/删除尝试都在持久化层被拒绝。</summary>
    private void GuardAuditImmutable()
    {
        var illegal = ChangeTracker.Entries<AuditLog>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);
        if (illegal)
            throw new InvalidOperationException("审计日志只可追加，不允许修改或删除");
    }
}

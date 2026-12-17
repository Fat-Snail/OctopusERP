using Microsoft.EntityFrameworkCore;

namespace OctopusCRM.Api.Persistence;

public class CrmDbContext : DbContext
{
    public CrmDbContext(DbContextOptions<CrmDbContext> options) : base(options) { }

    public DbSet<CrmSyncUser> SyncUsers => Set<CrmSyncUser>();
    public DbSet<CrmCustomer> Customers => Set<CrmCustomer>();
    public DbSet<CrmCustomerAccessLog> CustomerAccessLogs => Set<CrmCustomerAccessLog>();
    public DbSet<CrmCustomerFollowUp> CustomerFollowUps => Set<CrmCustomerFollowUp>();
    public DbSet<CrmLead> Leads => Set<CrmLead>();
    public DbSet<CrmFollowUpReminder> FollowUpReminders => Set<CrmFollowUpReminder>();
    public DbSet<CrmContact> Contacts => Set<CrmContact>();
    public DbSet<CrmInquiry> Inquiries => Set<CrmInquiry>();
    public DbSet<CrmInquiryItem> InquiryItems => Set<CrmInquiryItem>();
    public DbSet<CrmQuote> Quotes => Set<CrmQuote>();
    public DbSet<CrmQuoteItem> QuoteItems => Set<CrmQuoteItem>();
    public DbSet<CrmContract> Contracts => Set<CrmContract>();
    public DbSet<CrmContractItem> ContractItems => Set<CrmContractItem>();
    public DbSet<CrmPayment> Payments => Set<CrmPayment>();
    public DbSet<CrmCustomerStyle> CustomerStyles => Set<CrmCustomerStyle>();
    public DbSet<CrmPortalChatMessage> PortalChatMessages => Set<CrmPortalChatMessage>();
    public DbSet<CrmPortalDocument> PortalDocuments => Set<CrmPortalDocument>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<CrmSyncUser>().ToTable("crm_sync_user");
        b.Entity<CrmCustomer>().ToTable("crm_customer");
        b.Entity<CrmCustomerAccessLog>().ToTable("crm_customer_access_log");
        b.Entity<CrmCustomerFollowUp>().ToTable("crm_customer_follow_up");
        b.Entity<CrmLead>().ToTable("crm_lead");
        b.Entity<CrmFollowUpReminder>().ToTable("crm_follow_up_reminder");
        b.Entity<CrmContact>().ToTable("crm_contact");
        b.Entity<CrmInquiry>().ToTable("crm_inquiry");
        b.Entity<CrmInquiryItem>().ToTable("crm_inquiry_item");
        b.Entity<CrmQuote>().ToTable("crm_quote");
        b.Entity<CrmQuoteItem>().ToTable("crm_quote_item");
        b.Entity<CrmContract>().ToTable("crm_contract");
        b.Entity<CrmContractItem>().ToTable("crm_contract_item");
        b.Entity<CrmPayment>().ToTable("crm_payment");
        b.Entity<CrmCustomerStyle>().ToTable("crm_customer_style");
        b.Entity<CrmPortalChatMessage>().ToTable("crm_portal_chat_message");
        b.Entity<CrmPortalDocument>().ToTable("crm_portal_document");

        // 显式主键 + 自增
        b.Entity<CrmSyncUser>().HasKey(x => x.Id);
        b.Entity<CrmSyncUser>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<CrmCustomer>().HasKey(x => x.CustomerId);
        b.Entity<CrmCustomer>().Property(x => x.CustomerId).ValueGeneratedOnAdd();
        b.Entity<CrmCustomerAccessLog>().HasKey(x => x.Id);
        b.Entity<CrmCustomerAccessLog>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<CrmCustomerFollowUp>().HasKey(x => x.FollowUpId);
        b.Entity<CrmCustomerFollowUp>().Property(x => x.FollowUpId).ValueGeneratedOnAdd();
        b.Entity<CrmLead>().HasKey(x => x.LeadId);
        b.Entity<CrmLead>().Property(x => x.LeadId).ValueGeneratedOnAdd();
        b.Entity<CrmLead>().HasIndex(x => x.LeadCode).IsUnique();
        b.Entity<CrmFollowUpReminder>().HasKey(x => x.ReminderId);
        b.Entity<CrmFollowUpReminder>().Property(x => x.ReminderId).ValueGeneratedOnAdd();
        b.Entity<CrmFollowUpReminder>().HasIndex(x => x.ReminderCode).IsUnique();
        b.Entity<CrmFollowUpReminder>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CrmContact>().HasKey(x => x.ContactId);
        b.Entity<CrmContact>().Property(x => x.ContactId).ValueGeneratedOnAdd();
        b.Entity<CrmInquiry>().HasKey(x => x.InquiryId);
        b.Entity<CrmInquiry>().Property(x => x.InquiryId).ValueGeneratedOnAdd();
        b.Entity<CrmInquiryItem>().HasKey(x => x.ItemId);
        b.Entity<CrmInquiryItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<CrmQuote>().HasKey(x => x.QuoteId);
        b.Entity<CrmQuote>().Property(x => x.QuoteId).ValueGeneratedOnAdd();
        b.Entity<CrmQuoteItem>().HasKey(x => x.ItemId);
        b.Entity<CrmQuoteItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<CrmContract>().HasKey(x => x.ContractId);
        b.Entity<CrmContract>().Property(x => x.ContractId).ValueGeneratedOnAdd();
        b.Entity<CrmContractItem>().HasKey(x => x.ItemId);
        b.Entity<CrmContractItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<CrmPayment>().HasKey(x => x.PaymentId);
        b.Entity<CrmPayment>().Property(x => x.PaymentId).ValueGeneratedOnAdd();
        b.Entity<CrmPortalChatMessage>().HasKey(x => x.Id);
        b.Entity<CrmPortalChatMessage>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<CrmPortalDocument>().HasKey(x => x.Id);
        b.Entity<CrmPortalDocument>().Property(x => x.Id).ValueGeneratedOnAdd();

        // Decimal 精度
        b.Entity<CrmInquiryItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<CrmQuoteItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<CrmQuoteItem>().Property(x => x.UnitPrice).HasColumnType("decimal(18,4)");
        b.Entity<CrmQuoteItem>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<CrmQuote>().Property(x => x.TotalAmount).HasColumnType("decimal(18,4)");
        b.Entity<CrmContractItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<CrmContractItem>().Property(x => x.UnitPrice).HasColumnType("decimal(18,4)");
        b.Entity<CrmContractItem>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<CrmContract>().Property(x => x.TotalAmount).HasColumnType("decimal(18,4)");
        b.Entity<CrmPayment>().Property(x => x.Amount).HasColumnType("decimal(18,4)");

        // 唯一索引
        b.Entity<CrmSyncUser>().HasIndex(x => x.UmcUserId).IsUnique();
        // P16：一个 UMC 用户最多绑定一个客户档案（null 不受唯一约束限制）
        b.Entity<CrmCustomer>().HasIndex(x => x.UmcUserId).IsUnique();

        // 客户治理索引
        b.Entity<CrmCustomer>().HasIndex(x => x.OwnerUserId);
        b.Entity<CrmCustomer>().HasIndex(x => x.OwnershipType);
        b.Entity<CrmCustomer>().HasIndex(x => x.LifecycleStage);
        b.Entity<CrmCustomerAccessLog>().HasIndex(x => x.CustomerId);
        b.Entity<CrmCustomerFollowUp>().HasIndex(x => x.CustomerId);
        b.Entity<CrmCustomerAccessLog>()
            .HasOne(x => x.Customer).WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CrmCustomerFollowUp>()
            .HasOne(x => x.Customer).WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);

        // 关系配置
        b.Entity<CrmCustomer>()
            .HasMany(x => x.Contacts)
            .WithOne(x => x.Customer)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<CrmCustomer>()
            .HasMany(x => x.Inquiries)
            .WithOne(x => x.Customer)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        b.Entity<CrmInquiry>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Inquiry)
            .HasForeignKey(x => x.InquiryId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<CrmQuote>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Quote)
            .HasForeignKey(x => x.QuoteId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<CrmContract>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Contract)
            .HasForeignKey(x => x.ContractId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<CrmContract>()
            .HasMany(x => x.Payments)
            .WithOne(x => x.Contract)
            .HasForeignKey(x => x.ContractId)
            .OnDelete(DeleteBehavior.Restrict);

        b.Entity<CrmCustomerStyle>().HasKey(x => x.CustomerStyleId);
        b.Entity<CrmCustomerStyle>().Property(x => x.CustomerStyleId).ValueGeneratedOnAdd();
        b.Entity<CrmCustomerStyle>().HasIndex(x => new { x.CustomerId, x.CustomerOrderNo }).IsUnique();
        b.Entity<CrmCustomerStyle>()
            .HasOne(x => x.Customer)
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);

        // CustomerOrderNo: 同客户内唯一
        b.Entity<CrmContract>().HasIndex(x => new { x.CustomerId, x.CustomerOrderNo });
    }
}

using Microsoft.EntityFrameworkCore;

namespace OctopusFIN.Api.Persistence;

public class FinDbContext : DbContext
{
    public FinDbContext(DbContextOptions<FinDbContext> options) : base(options) { }

    public DbSet<FinAccount> Accounts => Set<FinAccount>();
    public DbSet<FinPeriod> Periods => Set<FinPeriod>();
    public DbSet<FinVoucher> Vouchers => Set<FinVoucher>();
    public DbSet<FinVoucherEntry> VoucherEntries => Set<FinVoucherEntry>();
    public DbSet<FinArInvoice> ArInvoices => Set<FinArInvoice>();
    public DbSet<FinArReceipt> ArReceipts => Set<FinArReceipt>();
    public DbSet<FinArCreditNote> ArCreditNotes => Set<FinArCreditNote>();
    public DbSet<FinApInvoice> ApInvoices => Set<FinApInvoice>();
    public DbSet<FinApPayment> ApPayments => Set<FinApPayment>();
    public DbSet<FinGoodsReceipt> GoodsReceipts => Set<FinGoodsReceipt>();
    public DbSet<FinGoodsReceiptItem> GoodsReceiptItems => Set<FinGoodsReceiptItem>();
    public DbSet<FinSupplierInvoice> SupplierInvoices => Set<FinSupplierInvoice>();
    public DbSet<FinSupplierInvoiceItem> SupplierInvoiceItems => Set<FinSupplierInvoiceItem>();
    public DbSet<FinSalesRefund> SalesRefunds => Set<FinSalesRefund>();
    public DbSet<FinFixedAsset> FixedAssets => Set<FinFixedAsset>();
    public DbSet<FinFixedAssetDepreciation> FixedAssetDepreciations => Set<FinFixedAssetDepreciation>();
    public DbSet<FinBudgetItem> BudgetItems => Set<FinBudgetItem>();
    public DbSet<FinConsolidationElimination> ConsolidationEliminations => Set<FinConsolidationElimination>();
    public DbSet<FinSyncUser> SyncUsers => Set<FinSyncUser>();
    public DbSet<FinOrganization> Organizations => Set<FinOrganization>();
    public DbSet<FinProfitCenter> ProfitCenters => Set<FinProfitCenter>();
    public DbSet<FinInvoice> Invoices => Set<FinInvoice>();
    public DbSet<FinInvoiceItem> InvoiceItems => Set<FinInvoiceItem>();
    public DbSet<FinTaxReturn> TaxReturns => Set<FinTaxReturn>();
    public DbSet<FinBankAccount> BankAccounts => Set<FinBankAccount>();
    public DbSet<FinBankStatement> BankStatements => Set<FinBankStatement>();
    public DbSet<FinCostObject> CostObjects => Set<FinCostObject>();
    public DbSet<FinProductCost> ProductCosts => Set<FinProductCost>();
    public DbSet<FinCostComponent> CostComponents => Set<FinCostComponent>();
    public DbSet<FinUserRole> UserRoles => Set<FinUserRole>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<FinAccount>().ToTable("fin_account");
        b.Entity<FinPeriod>().ToTable("fin_period");
        b.Entity<FinVoucher>().ToTable("fin_voucher");
        b.Entity<FinVoucherEntry>().ToTable("fin_voucher_entry");
        b.Entity<FinArInvoice>().ToTable("fin_ar_invoice");
        b.Entity<FinArReceipt>().ToTable("fin_ar_receipt");
        b.Entity<FinApInvoice>().ToTable("fin_ap_invoice");
        b.Entity<FinApPayment>().ToTable("fin_ap_payment");
        b.Entity<FinGoodsReceipt>().ToTable("fin_goods_receipt");
        b.Entity<FinGoodsReceiptItem>().ToTable("fin_goods_receipt_item");
        b.Entity<FinSupplierInvoice>().ToTable("fin_supplier_invoice");
        b.Entity<FinSupplierInvoiceItem>().ToTable("fin_supplier_invoice_item");
        b.Entity<FinSalesRefund>().ToTable("fin_sales_refund");
        b.Entity<FinFixedAsset>().ToTable("fin_fixed_asset");
        b.Entity<FinFixedAssetDepreciation>().ToTable("fin_fixed_asset_depreciation");
        b.Entity<FinBudgetItem>().ToTable("fin_budget_item");
        b.Entity<FinSyncUser>().ToTable("fin_sync_user");
        b.Entity<FinOrganization>().ToTable("fin_organization");
        b.Entity<FinProfitCenter>().ToTable("fin_profit_center");
        b.Entity<FinInvoice>().ToTable("fin_invoice");
        b.Entity<FinInvoiceItem>().ToTable("fin_invoice_item");
        b.Entity<FinTaxReturn>().ToTable("fin_tax_return");
        b.Entity<FinBankAccount>().ToTable("fin_bank_account");
        b.Entity<FinBankStatement>().ToTable("fin_bank_statement");
        b.Entity<FinCostObject>().ToTable("fin_cost_object");
        b.Entity<FinProductCost>().ToTable("fin_product_cost");
        b.Entity<FinCostComponent>().ToTable("fin_cost_component");
        b.Entity<FinUserRole>().ToTable("fin_user_role");

        b.Entity<FinAccount>().HasKey(x => x.AccountId);
        b.Entity<FinAccount>().Property(x => x.AccountId).ValueGeneratedOnAdd();
        b.Entity<FinAccount>().HasIndex(x => x.AccountCode).IsUnique();

        b.Entity<FinPeriod>().HasKey(x => x.PeriodId);
        b.Entity<FinPeriod>().Property(x => x.PeriodId).ValueGeneratedOnAdd();
        b.Entity<FinPeriod>().HasIndex(x => x.PeriodCode).IsUnique();

        b.Entity<FinVoucher>().HasKey(x => x.VoucherId);
        b.Entity<FinVoucher>().Property(x => x.VoucherId).ValueGeneratedOnAdd();
        b.Entity<FinVoucher>().HasIndex(x => x.VoucherNo).IsUnique();
        b.Entity<FinVoucher>().Property(x => x.TotalDebit).HasColumnType("decimal(18,4)");
        b.Entity<FinVoucher>().Property(x => x.TotalCredit).HasColumnType("decimal(18,4)");

        b.Entity<FinVoucherEntry>().HasKey(x => x.EntryId);
        b.Entity<FinVoucherEntry>().Property(x => x.EntryId).ValueGeneratedOnAdd();
        b.Entity<FinVoucherEntry>().Property(x => x.DebitAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinVoucherEntry>().Property(x => x.CreditAmount).HasColumnType("decimal(18,4)");

        b.Entity<FinVoucher>()
            .HasMany(x => x.Entries)
            .WithOne(x => x.Voucher)
            .HasForeignKey(x => x.VoucherId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<FinArInvoice>().HasKey(x => x.InvoiceId);
        b.Entity<FinArInvoice>().Property(x => x.InvoiceId).ValueGeneratedOnAdd();
        b.Entity<FinArInvoice>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinArInvoice>().Property(x => x.ReceivedAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinArInvoice>().Property(x => x.CreditedAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinArCreditNote>().ToTable("fin_ar_credit_note");
        b.Entity<FinArCreditNote>().HasKey(x => x.CreditNoteId);
        b.Entity<FinArCreditNote>().Property(x => x.CreditNoteId).ValueGeneratedOnAdd();
        b.Entity<FinArCreditNote>().HasIndex(x => x.InvoiceId);
        b.Entity<FinArCreditNote>().HasIndex(x => x.AfterSaleNo).IsUnique();
        b.Entity<FinArCreditNote>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinArInvoice>().HasIndex(x => x.InvoiceNo).IsUnique();

        b.Entity<FinArReceipt>().HasKey(x => x.ReceiptId);
        b.Entity<FinArReceipt>().Property(x => x.ReceiptId).ValueGeneratedOnAdd();
        b.Entity<FinArReceipt>().Property(x => x.Amount).HasColumnType("decimal(18,4)");

        b.Entity<FinApInvoice>().HasKey(x => x.InvoiceId);
        b.Entity<FinApInvoice>().Property(x => x.InvoiceId).ValueGeneratedOnAdd();
        b.Entity<FinApInvoice>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinApInvoice>().Property(x => x.PaidAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinApInvoice>().HasIndex(x => x.InvoiceNo).IsUnique();

        b.Entity<FinApPayment>().HasKey(x => x.PaymentId);
        b.Entity<FinApPayment>().Property(x => x.PaymentId).ValueGeneratedOnAdd();
        b.Entity<FinApPayment>().Property(x => x.Amount).HasColumnType("decimal(18,4)");

        b.Entity<FinGoodsReceipt>().HasKey(x => x.ReceiptId);
        b.Entity<FinGoodsReceipt>().Property(x => x.ReceiptId).ValueGeneratedOnAdd();
        b.Entity<FinGoodsReceipt>().HasIndex(x => x.MesPurchaseOrderId).IsUnique();
        b.Entity<FinGoodsReceipt>().Property(x => x.TotalAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinGoodsReceipt>().HasMany(x => x.Items).WithOne(x => x.Receipt)
            .HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<FinGoodsReceiptItem>().HasKey(x => x.ItemId);
        b.Entity<FinGoodsReceiptItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<FinGoodsReceiptItem>().Property(x => x.OrderedQty).HasColumnType("decimal(18,4)");
        b.Entity<FinGoodsReceiptItem>().Property(x => x.ReceivedQty).HasColumnType("decimal(18,4)");
        b.Entity<FinGoodsReceiptItem>().Property(x => x.UnitPrice).HasColumnType("decimal(18,4)");
        b.Entity<FinSupplierInvoice>().HasKey(x => x.SupplierInvoiceId);
        b.Entity<FinSupplierInvoice>().Property(x => x.SupplierInvoiceId).ValueGeneratedOnAdd();
        b.Entity<FinSupplierInvoice>().HasIndex(x => x.InvoiceNo).IsUnique();
        b.Entity<FinSupplierInvoice>().Property(x => x.TotalAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinSupplierInvoice>().HasMany(x => x.Items).WithOne(x => x.SupplierInvoice)
            .HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<FinSupplierInvoiceItem>().HasKey(x => x.ItemId);
        b.Entity<FinSupplierInvoiceItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<FinSupplierInvoiceItem>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<FinSupplierInvoiceItem>().Property(x => x.UnitPrice).HasColumnType("decimal(18,4)");
        b.Entity<FinSupplierInvoiceItem>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinSalesRefund>().HasKey(x => x.RefundId);
        b.Entity<FinSalesRefund>().Property(x => x.RefundId).ValueGeneratedOnAdd();
        b.Entity<FinSalesRefund>().HasIndex(x => x.AfterSaleNo).IsUnique();
        b.Entity<FinSalesRefund>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinFixedAsset>().HasKey(x => x.AssetId);
        b.Entity<FinFixedAsset>().Property(x => x.AssetId).ValueGeneratedOnAdd();
        b.Entity<FinFixedAsset>().HasIndex(x => x.AssetNo).IsUnique();
        b.Entity<FinFixedAsset>().Property(x => x.OriginalCost).HasColumnType("decimal(18,4)");
        b.Entity<FinFixedAsset>().Property(x => x.ResidualRate).HasColumnType("decimal(8,6)");
        b.Entity<FinFixedAsset>().Property(x => x.AccumulatedDepreciation).HasColumnType("decimal(18,4)");
        b.Entity<FinFixedAsset>().Property(x => x.NetBookValue).HasColumnType("decimal(18,4)");
        b.Entity<FinFixedAssetDepreciation>().ToTable("fin_fixed_asset_depreciation");
        b.Entity<FinFixedAssetDepreciation>().HasKey(x => x.Id);
        b.Entity<FinFixedAssetDepreciation>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<FinFixedAssetDepreciation>().HasIndex(x => new { x.AssetId, x.PeriodId }).IsUnique();
        b.Entity<FinFixedAssetDepreciation>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinBudgetItem>().HasKey(x => x.BudgetItemId);
        b.Entity<FinBudgetItem>().Property(x => x.BudgetItemId).ValueGeneratedOnAdd();
        b.Entity<FinBudgetItem>().HasIndex(x => new { x.PeriodId, x.AccountCode }).IsUnique();
        b.Entity<FinBudgetItem>().Property(x => x.BudgetAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinConsolidationElimination>().ToTable("fin_consolidation_elimination");
        b.Entity<FinConsolidationElimination>().HasKey(x => x.Id);
        b.Entity<FinConsolidationElimination>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<FinConsolidationElimination>().HasIndex(x => x.PeriodId);
        b.Entity<FinConsolidationElimination>().Property(x => x.Amount).HasColumnType("decimal(18,4)");

        b.Entity<FinSyncUser>().HasKey(x => x.Id);
        b.Entity<FinSyncUser>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<FinSyncUser>().HasIndex(x => x.UmcUserId).IsUnique();

        b.Entity<FinOrganization>().HasKey(x => x.OrganizationId);
        b.Entity<FinOrganization>().Property(x => x.OrganizationId).ValueGeneratedOnAdd();
        b.Entity<FinOrganization>().HasIndex(x => x.OrgCode).IsUnique();

        b.Entity<FinProfitCenter>().HasKey(x => x.ProfitCenterId);
        b.Entity<FinProfitCenter>().Property(x => x.ProfitCenterId).ValueGeneratedOnAdd();
        b.Entity<FinProfitCenter>().HasIndex(x => x.CenterCode).IsUnique();
        b.Entity<FinProfitCenter>()
            .HasOne(x => x.Organization)
            .WithMany()
            .HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        // 凭证维度：按组织建索引，加速多组织报表查询
        b.Entity<FinVoucher>().HasIndex(x => x.OrganizationId);
        // 分录维度：按利润中心建索引，加速阿米巴报表下钻
        b.Entity<FinVoucherEntry>().HasIndex(x => x.ProfitCenterId);

        b.Entity<FinInvoice>().HasKey(x => x.InvoiceId);
        b.Entity<FinInvoice>().Property(x => x.InvoiceId).ValueGeneratedOnAdd();
        b.Entity<FinInvoice>().HasIndex(x => x.InvoiceNo).IsUnique();
        b.Entity<FinInvoice>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinInvoice>().Property(x => x.TaxAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinInvoice>().Property(x => x.TotalAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinInvoice>()
            .HasMany(x => x.Items)
            .WithOne(x => x.Invoice)
            .HasForeignKey(x => x.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<FinInvoiceItem>().HasKey(x => x.ItemId);
        b.Entity<FinInvoiceItem>().Property(x => x.ItemId).ValueGeneratedOnAdd();
        b.Entity<FinInvoiceItem>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinInvoiceItem>().Property(x => x.TaxAmount).HasColumnType("decimal(18,4)");

        b.Entity<FinTaxReturn>().HasKey(x => x.ReturnId);
        b.Entity<FinTaxReturn>().Property(x => x.ReturnId).ValueGeneratedOnAdd();
        b.Entity<FinTaxReturn>().Property(x => x.TaxableAmount).HasColumnType("decimal(18,4)");
        b.Entity<FinTaxReturn>().Property(x => x.TaxPayable).HasColumnType("decimal(18,4)");
        b.Entity<FinTaxReturn>().Property(x => x.TaxPaid).HasColumnType("decimal(18,4)");
        b.Entity<FinTaxReturn>().Property(x => x.TaxRefund).HasColumnType("decimal(18,4)");

        b.Entity<FinBankAccount>().HasKey(x => x.AccountId);
        b.Entity<FinBankAccount>().Property(x => x.AccountId).ValueGeneratedOnAdd();
        b.Entity<FinBankAccount>().HasIndex(x => x.AccountNo).IsUnique();

        b.Entity<FinBankStatement>().HasKey(x => x.StatementId);
        b.Entity<FinBankStatement>().Property(x => x.StatementId).ValueGeneratedOnAdd();
        b.Entity<FinBankStatement>().HasIndex(x => x.ExternalTxnId);
        b.Entity<FinBankStatement>().Property(x => x.Amount).HasColumnType("decimal(18,4)");

        // ── 业务维度索引：角色化 BI 高频过滤（业务员/客户/产品）──────
        b.Entity<FinVoucherEntry>().HasIndex(x => x.SalesRepId);
        b.Entity<FinVoucherEntry>().HasIndex(x => x.CustomerId);
        b.Entity<FinVoucherEntry>().HasIndex(x => x.ProductId);

        // ── 成本核算 ─────────────────────────────────────────────
        b.Entity<FinCostObject>().HasKey(x => x.ObjectId);
        b.Entity<FinCostObject>().Property(x => x.ObjectId).ValueGeneratedOnAdd();
        b.Entity<FinCostObject>().HasIndex(x => x.ObjectCode).IsUnique();

        b.Entity<FinProductCost>().HasKey(x => x.CostId);
        b.Entity<FinProductCost>().Property(x => x.CostId).ValueGeneratedOnAdd();
        b.Entity<FinProductCost>().HasIndex(x => new { x.ObjectId, x.Version }).IsUnique();
        b.Entity<FinProductCost>().Property(x => x.MaterialCost).HasColumnType("decimal(18,4)");
        b.Entity<FinProductCost>().Property(x => x.LaborCost).HasColumnType("decimal(18,4)");
        b.Entity<FinProductCost>().Property(x => x.OverheadCost).HasColumnType("decimal(18,4)");
        b.Entity<FinProductCost>().Property(x => x.TotalCost).HasColumnType("decimal(18,4)");
        b.Entity<FinProductCost>()
            .HasOne(x => x.CostObject)
            .WithMany()
            .HasForeignKey(x => x.ObjectId)
            .OnDelete(DeleteBehavior.Cascade);

        b.Entity<FinCostComponent>().HasKey(x => x.ComponentId);
        b.Entity<FinCostComponent>().Property(x => x.ComponentId).ValueGeneratedOnAdd();
        b.Entity<FinCostComponent>().HasIndex(x => new { x.CostId, x.CostElement, x.RefCode }).IsUnique();
        b.Entity<FinCostComponent>().Property(x => x.Quantity).HasColumnType("decimal(18,4)");
        b.Entity<FinCostComponent>().Property(x => x.UnitPrice).HasColumnType("decimal(18,4)");
        b.Entity<FinCostComponent>().Property(x => x.Amount).HasColumnType("decimal(18,4)");
        b.Entity<FinCostComponent>()
            .HasOne(x => x.ProductCost)
            .WithMany()
            .HasForeignKey(x => x.CostId)
            .OnDelete(DeleteBehavior.Cascade);

        // ── FIN 本地角色镜像 ─────────────────────────────────────
        b.Entity<FinUserRole>().HasKey(x => x.Id);
        b.Entity<FinUserRole>().Property(x => x.Id).ValueGeneratedOnAdd();
        b.Entity<FinUserRole>().HasIndex(x => x.UmcUserId).IsUnique();
    }
}

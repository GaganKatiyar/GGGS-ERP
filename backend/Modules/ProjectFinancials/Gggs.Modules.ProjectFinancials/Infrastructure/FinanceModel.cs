using Gggs.Data;
using Gggs.Modules.ProjectFinancials.Domain;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.ProjectFinancials.Infrastructure;

/// <summary>The ProjectFinancials module's tables, in the <c>pfin</c> schema.</summary>
internal sealed class FinanceModel : IModuleModel
{
    public const string Schema = "pfin";

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<ProjectBudgetLine>(entity =>
        {
            entity.ToTable("ProjectBudgetLine", Schema);
            entity.Property(line => line.Category).HasConversion<byte>();
            entity.Property(line => line.Amount).HasPrecision(18, 2);
            entity.Property(line => line.Notes).HasMaxLength(500);
            entity.HasIndex(line => new { line.TenantId, line.ProjectId, line.Category })
                .HasDatabaseName("UX_ProjectBudgetLine_TenantId_Project_Category")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.Ignore(line => line.DomainEvents);
        });

        modelBuilder.Entity<ProjectRate>(entity =>
        {
            entity.ToTable("ProjectRate", Schema);
            entity.Property(rate => rate.BillingRate).HasPrecision(18, 2);
            entity.Property(rate => rate.CostRate).HasPrecision(18, 2);
            entity.HasIndex(rate => new { rate.TenantId, rate.ProjectId }).HasDatabaseName("IX_ProjectRate_TenantId_Project");
            entity.Ignore(rate => rate.DomainEvents);
        });

        modelBuilder.Entity<ProjectCost>(entity =>
        {
            entity.ToTable("ProjectCost", Schema);
            entity.Property(cost => cost.Category).HasConversion<byte>();
            entity.Property(cost => cost.Amount).HasPrecision(18, 2);
            entity.Property(cost => cost.Vendor).HasMaxLength(200);
            entity.Property(cost => cost.Description).HasMaxLength(300);
            entity.Property(cost => cost.Reference).HasMaxLength(100);
            entity.HasIndex(cost => new { cost.TenantId, cost.ProjectId, cost.Date }).HasDatabaseName("IX_ProjectCost_TenantId_Project_Date");
            entity.Ignore(cost => cost.DomainEvents);
        });

        modelBuilder.Entity<ProjectInvoice>(entity =>
        {
            entity.ToTable("ProjectInvoice", Schema);
            entity.Property(invoice => invoice.Number).HasMaxLength(40);
            entity.Property(invoice => invoice.Status).HasConversion<byte>();
            entity.Property(invoice => invoice.Amount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.TaxAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.CreditedAmount).HasPrecision(18, 2);
            entity.Ignore(invoice => invoice.OpenAmount);
            entity.Property(invoice => invoice.Notes).HasMaxLength(1000);
            entity.Property(invoice => invoice.SentTo).HasMaxLength(1000);
            entity.Property(invoice => invoice.Title).HasMaxLength(300);
            entity.Property(invoice => invoice.PoNumber).HasMaxLength(100);
            entity.Property(invoice => invoice.TaxMode).HasConversion<byte>();
            entity.Property(invoice => invoice.PaymentInstructions).HasMaxLength(1000);
            entity.Ignore(invoice => invoice.IsIssued);
            entity.Property(invoice => invoice.ReceivedAmount).HasPrecision(18, 2);
            entity.Property(invoice => invoice.WrittenOffAmount).HasPrecision(18, 2);
            entity.Ignore(invoice => invoice.Total);
            entity.Ignore(invoice => invoice.CreditedWithTax);
            entity.Ignore(invoice => invoice.Outstanding);
            entity.HasIndex(invoice => new { invoice.TenantId, invoice.Number })
                .HasDatabaseName("UX_ProjectInvoice_TenantId_Number")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.HasIndex(invoice => new { invoice.TenantId, invoice.ProjectId }).HasDatabaseName("IX_ProjectInvoice_TenantId_Project");
            entity.Ignore(invoice => invoice.DomainEvents);
        });

        modelBuilder.Entity<ProjectInvoiceLine>(entity =>
        {
            entity.ToTable("ProjectInvoiceLine", Schema);
            entity.Property(line => line.Kind).HasConversion<byte>();
            entity.Property(line => line.Description).HasMaxLength(300);
            entity.Property(line => line.Quantity).HasPrecision(18, 2);
            entity.Property(line => line.Rate).HasPrecision(18, 2);
            entity.Property(line => line.Amount).HasPrecision(18, 2);
            entity.Property(line => line.Unit).HasMaxLength(40);
            entity.HasOne<ProjectInvoice>().WithMany().HasForeignKey(line => line.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(line => new { line.TenantId, line.ProjectId, line.Kind, line.Month }).HasDatabaseName("IX_ProjectInvoiceLine_TenantId_Project_Kind_Month");
            entity.Ignore(line => line.IsCredited);
            entity.Ignore(line => line.DomainEvents);
        });

        modelBuilder.Entity<ProjectOutcomeUnits>(entity =>
        {
            entity.ToTable("ProjectOutcomeUnits", Schema);
            entity.Property(units => units.Quantity).HasPrecision(18, 2);
            entity.Property(units => units.UnitPrice).HasPrecision(18, 2);
            entity.Property(units => units.Reference).HasMaxLength(200);
            entity.Property(units => units.AcceptedBy).HasMaxLength(200);
            entity.Property(units => units.Evidence).HasMaxLength(1000);
            entity.HasIndex(units => new { units.TenantId, units.ProjectId, units.AcceptedOn }).HasDatabaseName("IX_ProjectOutcomeUnits_TenantId_Project_Date");
            entity.Ignore(units => units.Amount);
            entity.Ignore(units => units.DomainEvents);
        });

        modelBuilder.Entity<BillingRequest>(entity =>
        {
            entity.ToTable("BillingRequest", Schema);
            entity.Property(request => request.Title).HasMaxLength(200);
            entity.Property(request => request.BillingType).HasMaxLength(40);
            entity.Property(request => request.Currency).HasMaxLength(3);
            entity.Property(request => request.Amount).HasPrecision(18, 2);
            entity.Property(request => request.Hours).HasPrecision(10, 2);
            entity.Property(request => request.Status).HasConversion<byte>();
            entity.Property(request => request.Note).HasMaxLength(1000);
            entity.Property(request => request.DecisionComment).HasMaxLength(1000);
            entity.Property(request => request.NoDocumentReason).HasMaxLength(500);
            entity.Property(request => request.LinesJson).IsRequired();
            entity.Ignore(request => request.Lines);
            entity.Ignore(request => request.IsLive);

            // One live request per milestone; a rejected one leaves room to raise it again.
            entity.HasIndex(request => new { request.TenantId, request.MilestoneId })
                .HasDatabaseName("UX_BillingRequest_TenantId_Milestone_Live")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0 AND [Status] <> 4");
            entity.HasIndex(request => new { request.TenantId, request.Status }).HasDatabaseName("IX_BillingRequest_TenantId_Status");
            entity.HasIndex(request => new { request.TenantId, request.ProjectId }).HasDatabaseName("IX_BillingRequest_TenantId_Project");
            entity.HasIndex(request => new { request.TenantId, request.InvoiceId }).HasDatabaseName("IX_BillingRequest_TenantId_Invoice");
            entity.Ignore(request => request.DomainEvents);
        });

        modelBuilder.Entity<AccumulatedHours>(entity =>
        {
            entity.ToTable("AccumulatedHours", Schema);
            entity.Property(row => row.Hours).HasPrecision(10, 2);
            entity.Property(row => row.Note).HasMaxLength(200);
            entity.HasIndex(row => new { row.TenantId, row.ProjectId, row.EmployeeId }).HasDatabaseName("IX_AccumulatedHours_TenantId_Project_Employee");
            entity.HasIndex(row => new { row.TenantId, row.BillingRequestId }).HasDatabaseName("IX_AccumulatedHours_TenantId_Request");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<InvoicePayment>(entity =>
        {
            entity.ToTable("InvoicePayment", Schema);
            entity.Property(payment => payment.Mode).HasMaxLength(40);
            entity.Property(payment => payment.Amount).HasPrecision(18, 2);
            entity.Property(payment => payment.Tds).HasPrecision(18, 2);
            entity.Property(payment => payment.BankCharges).HasPrecision(18, 2);
            entity.Property(payment => payment.InrCredited).HasPrecision(18, 2);
            entity.Property(payment => payment.Reference).HasMaxLength(100);
            entity.Property(payment => payment.Note).HasMaxLength(500);
            entity.Ignore(payment => payment.Applied);
            entity.HasOne<ProjectInvoice>().WithMany().HasForeignKey(payment => payment.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(payment => new { payment.TenantId, payment.InvoiceId }).HasDatabaseName("IX_InvoicePayment_TenantId_Invoice");
            entity.Ignore(payment => payment.DomainEvents);
        });

        modelBuilder.Entity<InvoiceWriteOff>(entity =>
        {
            entity.ToTable("InvoiceWriteOff", Schema);
            entity.Property(writeOff => writeOff.Amount).HasPrecision(18, 2);
            entity.Property(writeOff => writeOff.Reason).HasMaxLength(200);
            entity.Property(writeOff => writeOff.Note).HasMaxLength(1000);
            entity.HasOne<ProjectInvoice>().WithMany().HasForeignKey(writeOff => writeOff.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(writeOff => new { writeOff.TenantId, writeOff.InvoiceId }).HasDatabaseName("IX_InvoiceWriteOff_TenantId_Invoice");
            entity.Ignore(writeOff => writeOff.DomainEvents);
        });

        modelBuilder.Entity<InvoiceDispute>(entity =>
        {
            entity.ToTable("InvoiceDispute", Schema);
            entity.Property(dispute => dispute.Reason).HasMaxLength(200);
            entity.Property(dispute => dispute.Amount).HasPrecision(18, 2);
            entity.Property(dispute => dispute.ResolvedAmount).HasPrecision(18, 2);
            entity.Property(dispute => dispute.Note).HasMaxLength(1000);
            entity.Property(dispute => dispute.ResolutionNote).HasMaxLength(1000);
            entity.Property(dispute => dispute.Outcome).HasConversion<byte>();
            entity.Ignore(dispute => dispute.IsOpen);
            entity.HasOne<ProjectInvoice>().WithMany().HasForeignKey(dispute => dispute.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(dispute => new { dispute.TenantId, dispute.InvoiceId }).HasDatabaseName("IX_InvoiceDispute_TenantId_Invoice");
            entity.Ignore(dispute => dispute.DomainEvents);
        });

        modelBuilder.Entity<BillingAttachment>(entity =>
        {
            entity.ToTable("BillingAttachment", Schema);
            entity.Property(file => file.FileName).HasMaxLength(260);
            entity.Property(file => file.ContentType).HasMaxLength(100);
            entity.Property(file => file.StorageKey).HasMaxLength(400);
            entity.HasIndex(file => new { file.TenantId, file.MilestoneId }).HasDatabaseName("IX_BillingAttachment_TenantId_Milestone");
            entity.Ignore(file => file.DomainEvents);
        });

        modelBuilder.Entity<ProjectCreditNote>(entity =>
        {
            entity.ToTable("ProjectCreditNote", Schema);
            entity.Property(note => note.Number).HasMaxLength(40);
            entity.Property(note => note.Amount).HasPrecision(18, 2);
            entity.Property(note => note.TaxAmount).HasPrecision(18, 2);
            entity.Property(note => note.Reason).HasMaxLength(500);
            entity.HasOne<ProjectInvoice>().WithMany().HasForeignKey(note => note.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(note => new { note.TenantId, note.Number })
                .HasDatabaseName("UX_ProjectCreditNote_TenantId_Number")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.Ignore(note => note.DomainEvents);
        });

        modelBuilder.Entity<ProjectFinanceProfile>(entity =>
        {
            entity.ToTable("ProjectFinanceProfile", Schema);
            entity.Property(profile => profile.ContractValue).HasPrecision(18, 2);
            entity.Property(profile => profile.RetainerMonthlyFee).HasPrecision(18, 2);
            entity.Property(profile => profile.NotToExceed).HasPrecision(18, 2);
            entity.Property(profile => profile.UnitName).HasMaxLength(60);
            entity.Property(profile => profile.UnitPrice).HasPrecision(18, 2);
            entity.Property(profile => profile.TargetUnits).HasPrecision(18, 2);
            entity.Property(profile => profile.PoNumber).HasMaxLength(100);
            entity.Property(profile => profile.PoValue).HasPrecision(18, 2);
            entity.Property(profile => profile.IncludedHoursPerMonth).HasPrecision(8, 2);
            entity.Property(profile => profile.OverageRate).HasPrecision(18, 2);
            entity.Ignore(profile => profile.Terms);
            entity.Property(profile => profile.MilestoneAmountsJson).IsRequired();
            entity.HasIndex(profile => new { profile.TenantId, profile.ProjectId })
                .HasDatabaseName("UX_ProjectFinanceProfile_TenantId_Project")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.Ignore(profile => profile.MilestoneAmounts);
            entity.Ignore(profile => profile.DomainEvents);
        });

        modelBuilder.Entity<ProjectFinancialSnapshot>(entity =>
        {
            entity.ToTable("ProjectFinancialSnapshot", Schema);
            entity.Property(snapshot => snapshot.Revenue).HasPrecision(18, 2);
            entity.Property(snapshot => snapshot.Cost).HasPrecision(18, 2);
            entity.Property(snapshot => snapshot.Billed).HasPrecision(18, 2);
            entity.Property(snapshot => snapshot.Collected).HasPrecision(18, 2);
            entity.Property(snapshot => snapshot.ForecastCost).HasPrecision(18, 2);
            entity.Property(snapshot => snapshot.ForecastRevenue).HasPrecision(18, 2);
            entity.HasIndex(snapshot => new { snapshot.TenantId, snapshot.ProjectId, snapshot.Month })
                .HasDatabaseName("UX_ProjectFinancialSnapshot_TenantId_Project_Month")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.Ignore(snapshot => snapshot.DomainEvents);
        });
    }
}

internal static class FinanceData
{
    extension(AppDbContext db)
    {
        public DbSet<ProjectBudgetLine> ProjectBudgetLines => db.Set<ProjectBudgetLine>();

        public DbSet<ProjectRate> ProjectRates => db.Set<ProjectRate>();

        public DbSet<ProjectCost> ProjectCosts => db.Set<ProjectCost>();

        public DbSet<ProjectInvoice> ProjectInvoices => db.Set<ProjectInvoice>();

        public DbSet<ProjectInvoiceLine> ProjectInvoiceLines => db.Set<ProjectInvoiceLine>();

        public DbSet<ProjectOutcomeUnits> ProjectOutcomeUnits => db.Set<ProjectOutcomeUnits>();

        public DbSet<ProjectCreditNote> ProjectCreditNotes => db.Set<ProjectCreditNote>();

        public DbSet<BillingRequest> BillingRequests => db.Set<BillingRequest>();

        public DbSet<AccumulatedHours> AccumulatedHours => db.Set<AccumulatedHours>();

        public DbSet<BillingAttachment> BillingAttachments => db.Set<BillingAttachment>();

        public DbSet<InvoicePayment> InvoicePayments => db.Set<InvoicePayment>();

        public DbSet<InvoiceWriteOff> InvoiceWriteOffs => db.Set<InvoiceWriteOff>();

        public DbSet<InvoiceDispute> InvoiceDisputes => db.Set<InvoiceDispute>();

        public DbSet<ProjectFinanceProfile> ProjectFinanceProfiles => db.Set<ProjectFinanceProfile>();

        public DbSet<ProjectFinancialSnapshot> ProjectFinancialSnapshots => db.Set<ProjectFinancialSnapshot>();
    }
}

using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Infrastructure;

/// <summary>The CRM module's tables, in the <c>crm</c> schema.</summary>
internal sealed class CrmModel : IModuleModel
{
    public const string Schema = "crm";

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<CrmSettings>(entity =>
        {
            entity.ToTable("Settings", Schema);
            entity.Property(row => row.DiscountLimitPercent).HasPrecision(5, 2);
            entity.Property(row => row.Currency).HasMaxLength(3);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmStage>(entity =>
        {
            entity.ToTable("Stage", Schema);
            entity.Property(row => row.Name).HasMaxLength(60);
            entity.Property(row => row.Colour).HasMaxLength(7);
            entity.Property(row => row.Kind).HasConversion<byte>();
            entity.HasIndex(row => row.SortOrder).HasDatabaseName("IX_Stage_SortOrder");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmScoringRule>(entity =>
        {
            entity.ToTable("ScoringRule", Schema);
            entity.Property(row => row.Kind).HasConversion<byte>();
            entity.Property(row => row.Label).HasMaxLength(200);
            entity.Property(row => row.Value).HasMaxLength(200);
            entity.HasIndex(row => row.SortOrder).HasDatabaseName("IX_ScoringRule_SortOrder");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmTarget>(entity =>
        {
            entity.ToTable("Target", Schema);
            entity.Property(row => row.Amount).HasPrecision(18, 2);
            entity.HasIndex(row => new { row.Year, row.Quarter, row.OwnerEmployeeId }).HasDatabaseName("UX_Target_Quarter_Owner").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmCompany>(entity =>
        {
            entity.ToTable("Company", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.NameKey).HasMaxLength(200);
            entity.Property(row => row.Domain).HasMaxLength(200);
            entity.Property(row => row.Industry).HasMaxLength(100);
            entity.Property(row => row.City).HasMaxLength(100);
            entity.Property(row => row.Country).HasMaxLength(100);
            entity.Property(row => row.Phone).HasMaxLength(50);
            entity.Property(row => row.LinkedIn).HasMaxLength(300);
            entity.Property(row => row.Source).HasMaxLength(100);
            entity.Property(row => row.Notes).HasMaxLength(2000);
            entity.Property(row => row.Lifecycle).HasConversion<byte>();
            entity.HasIndex(row => row.Domain).HasDatabaseName("IX_Company_Domain");
            entity.HasIndex(row => row.NameKey).HasDatabaseName("IX_Company_NameKey");
            entity.HasIndex(row => row.OwnerEmployeeId).HasDatabaseName("IX_Company_Owner");
            entity.HasIndex(row => row.ClientId).HasDatabaseName("IX_Company_Client");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmContact>(entity =>
        {
            entity.ToTable("Contact", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Title).HasMaxLength(150);
            entity.Property(row => row.Email).HasMaxLength(256);
            entity.Property(row => row.Phone).HasMaxLength(50);
            entity.Property(row => row.LinkedIn).HasMaxLength(300);
            entity.HasIndex(row => row.CompanyId).HasDatabaseName("IX_Contact_Company");
            entity.HasIndex(row => row.Email).HasDatabaseName("IX_Contact_Email");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmLead>(entity =>
        {
            entity.ToTable("Lead", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Title).HasMaxLength(150);
            entity.Property(row => row.Email).HasMaxLength(256);
            entity.Property(row => row.Phone).HasMaxLength(50);
            entity.Property(row => row.CompanyName).HasMaxLength(200);
            entity.Property(row => row.Source).HasMaxLength(100);
            entity.Property(row => row.Message).HasMaxLength(2000);
            entity.Property(row => row.SignalsJson).HasMaxLength(1000);
            entity.Property(row => row.DisqualifyReason).HasMaxLength(200);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.HasIndex(row => new { row.Status, row.OwnerEmployeeId }).HasDatabaseName("IX_Lead_Status_Owner");
            entity.HasIndex(row => row.CompanyId).HasDatabaseName("IX_Lead_Company");
            entity.HasIndex(row => row.CampaignId).HasDatabaseName("IX_Lead_Campaign");
            entity.Ignore(row => row.Signals);
            entity.Ignore(row => row.IsClosed);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmDeal>(entity =>
        {
            entity.ToTable("Deal", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Amount).HasPrecision(18, 2);
            entity.Property(row => row.Currency).HasMaxLength(3);
            entity.Property(row => row.NextStep).HasMaxLength(500);
            entity.Property(row => row.Source).HasMaxLength(100);
            entity.Property(row => row.Description).HasMaxLength(2000);
            entity.Property(row => row.LostReason).HasMaxLength(100);
            entity.Property(row => row.BookingReference).HasMaxLength(40);
            entity.HasIndex(row => row.StageId).HasDatabaseName("IX_Deal_Stage");
            entity.HasIndex(row => row.OwnerEmployeeId).HasDatabaseName("IX_Deal_Owner");
            entity.HasIndex(row => row.CompanyId).HasDatabaseName("IX_Deal_Company");
            entity.HasIndex(row => row.BookingId).HasDatabaseName("IX_Deal_Booking");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmActivity>(entity =>
        {
            entity.ToTable("Activity", Schema);
            entity.Property(row => row.Kind).HasConversion<byte>();
            entity.Property(row => row.Text).HasMaxLength(2000);
            entity.HasIndex(row => new { row.DealId, row.At }).HasDatabaseName("IX_Activity_Deal");
            entity.HasIndex(row => row.LeadId).HasDatabaseName("IX_Activity_Lead");
            entity.HasIndex(row => row.CompanyId).HasDatabaseName("IX_Activity_Company");
            entity.HasIndex(row => new { row.AssigneeEmployeeId, row.Done }).HasDatabaseName("IX_Activity_Assignee");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmPresalesRequest>(entity =>
        {
            entity.ToTable("PresalesRequest", Schema);
            entity.Property(row => row.Title).HasMaxLength(200);
            entity.Property(row => row.Requirements).HasMaxLength(4000);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.Property(row => row.Priority).HasConversion<byte>();
            entity.HasIndex(row => row.DealId).HasDatabaseName("IX_PresalesRequest_Deal");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmEstimate>(entity =>
        {
            entity.ToTable("Estimate", Schema);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.Property(row => row.ContingencyPercent).HasPrecision(6, 2);
            entity.Property(row => row.MarginPercent).HasPrecision(6, 2);
            entity.Property(row => row.Assumptions).HasMaxLength(4000);
            entity.HasIndex(row => new { row.DealId, row.Version }).HasDatabaseName("UX_Estimate_Deal_Version").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.Lines);
            entity.Ignore(row => row.Hours);
            entity.Ignore(row => row.Cost);
            entity.Ignore(row => row.Price);
            entity.Ignore(row => row.IsEditable);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmProposal>(entity =>
        {
            entity.ToTable("Proposal", Schema);
            entity.Property(row => row.Title).HasMaxLength(200);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.Property(row => row.GrossAmount).HasPrecision(18, 2);
            entity.Property(row => row.Currency).HasMaxLength(3);
            entity.Property(row => row.DiscountPercent).HasPrecision(5, 2);
            entity.Property(row => row.Scope).HasMaxLength(8000);
            entity.Property(row => row.Terms).HasMaxLength(4000);
            entity.HasIndex(row => new { row.DealId, row.Version }).HasDatabaseName("UX_Proposal_Deal_Version").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.NetAmount);
            entity.Ignore(row => row.IsEditable);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmHandover>(entity =>
        {
            entity.ToTable("Handover", Schema);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.Property(row => row.ItemsJson).HasMaxLength(8000);
            entity.Property(row => row.NotesToDelivery).HasMaxLength(4000);
            entity.HasIndex(row => row.DealId).HasDatabaseName("UX_Handover_Deal").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.Items);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmCampaign>(entity =>
        {
            entity.ToTable("Campaign", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Type).HasConversion<byte>();
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.Property(row => row.Budget).HasPrecision(18, 2);
            entity.Property(row => row.Description).HasMaxLength(2000);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmAudience>(entity =>
        {
            entity.ToTable("Audience", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Description).HasMaxLength(1000);
            entity.Property(row => row.FilterJson).HasMaxLength(4000);
            entity.Ignore(row => row.Filter);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmSequence>(entity =>
        {
            entity.ToTable("Sequence", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Description).HasMaxLength(1000);
            entity.Property(row => row.StepsJson).HasMaxLength(12000);
            entity.Ignore(row => row.Steps);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmSequenceEnrollment>(entity =>
        {
            entity.ToTable("SequenceEnrollment", Schema);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.HasIndex(row => row.Status).HasDatabaseName("IX_SequenceEnrollment_Status");
            entity.HasIndex(row => row.LeadId).HasDatabaseName("IX_SequenceEnrollment_Lead");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmSuppression>(entity =>
        {
            entity.ToTable("Suppression", Schema);
            entity.Property(row => row.Value).HasMaxLength(256);
            entity.Property(row => row.Reason).HasMaxLength(100);
            entity.Property(row => row.Source).HasMaxLength(200);
            entity.Ignore(row => row.IsPermanent);
            entity.HasIndex(row => row.Value).HasDatabaseName("UX_Suppression_Value").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.DomainEvents);
        });

        ConfigureEmailCampaigns(modelBuilder);
    }

    private static void ConfigureEmailCampaigns(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CrmCampaignMessage>(entity =>
        {
            entity.ToTable("CampaignMessage", Schema);
            entity.Property(row => row.Subject).HasMaxLength(300);
            entity.Property(row => row.PreviewText).HasMaxLength(300);
            entity.Property(row => row.BodyHtml).HasMaxLength(100_000);
            entity.Property(row => row.Timing).HasConversion<byte>();
            entity.Property(row => row.State).HasConversion<byte>();
            entity.HasIndex(row => row.CampaignId).HasDatabaseName("UX_CampaignMessage_Campaign").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.HasIndex(row => row.State).HasDatabaseName("IX_CampaignMessage_State");
            entity.Ignore(row => row.Missing);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmCampaignRecipient>(entity =>
        {
            entity.ToTable("CampaignRecipient", Schema);
            entity.Property(row => row.Email).HasMaxLength(256);
            entity.Property(row => row.FirstName).HasMaxLength(100);
            entity.Property(row => row.LastName).HasMaxLength(100);
            entity.Property(row => row.Company).HasMaxLength(200);
            entity.Property(row => row.City).HasMaxLength(100);
            entity.Property(row => row.Note).HasMaxLength(300);
            entity.Property(row => row.Token).HasMaxLength(32);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.HasIndex(row => new { row.CampaignId, row.Email }).HasDatabaseName("UX_CampaignRecipient_Campaign_Email").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.HasIndex(row => new { row.CampaignId, row.Status }).HasDatabaseName("IX_CampaignRecipient_Campaign_Status");
            entity.HasIndex(row => row.Token).HasDatabaseName("IX_CampaignRecipient_Token");
            entity.HasIndex(row => row.SentAt).HasDatabaseName("IX_CampaignRecipient_SentAt");
            entity.Ignore(row => row.FullName);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmEmailTemplate>(entity =>
        {
            entity.ToTable("EmailTemplate", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Description).HasMaxLength(500);
            entity.Property(row => row.Subject).HasMaxLength(300);
            entity.Property(row => row.PreviewText).HasMaxLength(300);
            entity.Property(row => row.BodyHtml).HasMaxLength(100_000);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmAudiencePerson>(entity =>
        {
            entity.ToTable("AudiencePerson", Schema);
            entity.Property(row => row.Email).HasMaxLength(256);
            entity.Property(row => row.FirstName).HasMaxLength(100);
            entity.Property(row => row.LastName).HasMaxLength(100);
            entity.Property(row => row.Company).HasMaxLength(200);
            entity.Property(row => row.City).HasMaxLength(100);
            entity.Property(row => row.Source).HasConversion<byte>();
            entity.HasIndex(row => new { row.AudienceId, row.Email }).HasDatabaseName("UX_AudiencePerson_Audience_Email").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<CrmMarketingSettings>(entity =>
        {
            entity.ToTable("MarketingSettings", Schema);
            entity.Property(row => row.FooterAddress).HasMaxLength(500);
            entity.Ignore(row => row.DomainEvents);
        });
    }
}

internal static class CrmData
{
    extension(AppDbContext db)
    {
        public DbSet<CrmSettings> CrmSettings => db.Set<CrmSettings>();

        public DbSet<CrmStage> CrmStages => db.Set<CrmStage>();

        public DbSet<CrmScoringRule> CrmScoringRules => db.Set<CrmScoringRule>();



        public DbSet<CrmTarget> CrmTargets => db.Set<CrmTarget>();


        public DbSet<CrmCompany> CrmCompanies => db.Set<CrmCompany>();

        public DbSet<CrmContact> CrmContacts => db.Set<CrmContact>();

        public DbSet<CrmLead> CrmLeads => db.Set<CrmLead>();

        public DbSet<CrmDeal> CrmDeals => db.Set<CrmDeal>();

        public DbSet<CrmActivity> CrmActivities => db.Set<CrmActivity>();

        public DbSet<CrmPresalesRequest> CrmPresalesRequests => db.Set<CrmPresalesRequest>();

        public DbSet<CrmEstimate> CrmEstimates => db.Set<CrmEstimate>();

        public DbSet<CrmProposal> CrmProposals => db.Set<CrmProposal>();

        public DbSet<CrmHandover> CrmHandovers => db.Set<CrmHandover>();

        public DbSet<CrmCampaign> CrmCampaigns => db.Set<CrmCampaign>();

        public DbSet<CrmAudience> CrmAudiences => db.Set<CrmAudience>();

        public DbSet<CrmSequence> CrmSequences => db.Set<CrmSequence>();

        public DbSet<CrmSequenceEnrollment> CrmSequenceEnrollments => db.Set<CrmSequenceEnrollment>();

        public DbSet<CrmSuppression> CrmSuppressions => db.Set<CrmSuppression>();

        public DbSet<CrmCampaignMessage> CrmCampaignMessages => db.Set<CrmCampaignMessage>();

        public DbSet<CrmCampaignRecipient> CrmCampaignRecipients => db.Set<CrmCampaignRecipient>();

        public DbSet<CrmEmailTemplate> CrmEmailTemplates => db.Set<CrmEmailTemplate>();

        public DbSet<CrmAudiencePerson> CrmAudiencePeople => db.Set<CrmAudiencePerson>();

        public DbSet<CrmMarketingSettings> CrmMarketingSettings => db.Set<CrmMarketingSettings>();

    }
}

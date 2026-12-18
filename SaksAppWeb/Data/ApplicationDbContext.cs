using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using SaksAppWeb.Models;

namespace SaksAppWeb.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        if (!optionsBuilder.IsConfigured) return;

        optionsBuilder.AddInterceptors(new BusyTimeoutInterceptor());
    }

    public DbSet<BoardCase> BoardCases => Set<BoardCase>();
    public DbSet<CaseComment> CaseComments => Set<CaseComment>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<CaseCommentAttachment> CaseCommentAttachments => Set<CaseCommentAttachment>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<Meeting> Meetings => Set<Meeting>();
    public DbSet<MeetingCase> MeetingCases => Set<MeetingCase>();

    public DbSet<PdfGeneration> PdfGenerations => Set<PdfGeneration>();

    public DbSet<MeetingMinutes> MeetingMinutes => Set<MeetingMinutes>();
    public DbSet<MeetingMinutesCaseEntry> MeetingMinutesCaseEntries => Set<MeetingMinutesCaseEntry>();
    public DbSet<MeetingMinutesAttachment> MeetingMinutesAttachments => Set<MeetingMinutesAttachment>();
    public DbSet<MeetingMinutesCaseEntryAttachment> MeetingMinutesCaseEntryAttachments => Set<MeetingMinutesCaseEntryAttachment>();

    public DbSet<MeetingCaseAttachment> MeetingCaseAttachments => Set<MeetingCaseAttachment>();

    public DbSet<CaseEvent> CaseEvents => Set<CaseEvent>();
    public DbSet<CaseEventCase> CaseEventCases => Set<CaseEventCase>();
    public DbSet<CaseEventAttachment> CaseEventAttachments => Set<CaseEventAttachment>();
    public DbSet<MeetingEventLink> MeetingEventLinks => Set<MeetingEventLink>();

    public DbSet<ClassificationValue> ClassificationValues => Set<ClassificationValue>();
    public DbSet<CaseEventClassification> CaseEventClassifications => Set<CaseEventClassification>();
    public DbSet<CaseEventRelation> CaseEventRelations => Set<CaseEventRelation>();

    public DbSet<PlanItem> PlanItems => Set<PlanItem>();
    public DbSet<PlanItemDependency> PlanItemDependencies => Set<PlanItemDependency>();
    public DbSet<PlanItemArea> PlanItemAreas => Set<PlanItemArea>();
    public DbSet<PlanItemEvent> PlanItemEvents => Set<PlanItemEvent>();
    public DbSet<RiskItem> RiskItems => Set<RiskItem>();
    public DbSet<RiskArea> RiskAreas => Set<RiskArea>();
    public DbSet<PlanItemRisk> PlanItemRisks => Set<PlanItemRisk>();
    public DbSet<PlanSettings> PlanSettings => Set<PlanSettings>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeAvvikStatus();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        NormalizeAvvikStatus();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Only avvik have a status: an avvik without one is open, and an event that is not (or is no longer) an
    /// avvik carries no status or closing data. Applied on every save so all code paths that create or
    /// recategorise events (event log, case page) keep the same rule.
    /// </summary>
    private void NormalizeAvvikStatus()
    {
        foreach (var entry in ChangeTracker.Entries<CaseEvent>()
                     .Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var e = entry.Entity;
            if (e.Category == CaseEventCategories.Avvik)
            {
                e.Status ??= CaseEventStatuses.Open;
            }
            else
            {
                e.Status = null;
                e.ClosedAt = null;
                e.ClosedAtIsEstimate = false;
                e.ClosedByUserId = null;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<BoardCase>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<CaseComment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<Attachment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<CaseCommentAttachment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<Meeting>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<MeetingCase>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<PdfGeneration>().HasQueryFilter(x => !x.Meeting.IsDeleted);
        builder.Entity<MeetingMinutes>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<MeetingMinutesCaseEntry>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<MeetingMinutesAttachment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<MeetingMinutesCaseEntryAttachment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<MeetingCaseAttachment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<CaseEvent>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<CaseEventCase>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<CaseEventAttachment>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<MeetingEventLink>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<CaseEventClassification>().HasQueryFilter(x => !x.CaseEvent.IsDeleted);
        builder.Entity<CaseEventRelation>().HasQueryFilter(x => !x.AvvikEvent.IsDeleted && !x.TiltakEvent.IsDeleted);

        builder.Entity<CaseEvent>(b =>
        {
            // Database-level defaults, so raw-SQL inserts (data migrations, imports) need not name the new columns.
            b.Property(x => x.ClosedAtIsEstimate).HasDefaultValue(false);
            b.Property(x => x.IsRecurring).HasDefaultValue(false);
        });

        builder.Entity<ClassificationValue>(b =>
        {
            b.HasIndex(x => new { x.Dimension, x.Name }).IsUnique();

            b.HasOne(x => x.Parent)
                .WithMany(x => x.Children)
                .HasForeignKey(x => x.ParentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CaseEventClassification>(b =>
        {
            b.HasIndex(x => new { x.CaseEventId, x.ClassificationValueId }).IsUnique();

            b.HasOne(x => x.CaseEvent)
                .WithMany(x => x.Classifications)
                .HasForeignKey(x => x.CaseEventId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.ClassificationValue)
                .WithMany()
                .HasForeignKey(x => x.ClassificationValueId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CaseEventRelation>(b =>
        {
            b.HasIndex(x => new { x.AvvikEventId, x.TiltakEventId }).IsUnique();

            b.HasOne(x => x.AvvikEvent)
                .WithMany(x => x.TiltakRelations)
                .HasForeignKey(x => x.AvvikEventId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.TiltakEvent)
                .WithMany(x => x.AvvikRelations)
                .HasForeignKey(x => x.TiltakEventId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PlanItem>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<PlanItemArea>().HasQueryFilter(x => !x.PlanItem.IsDeleted);
        builder.Entity<PlanItemEvent>().HasQueryFilter(x => !x.PlanItem.IsDeleted && !x.CaseEvent.IsDeleted);
        builder.Entity<RiskItem>().HasQueryFilter(x => !x.IsDeleted);
        builder.Entity<RiskArea>().HasQueryFilter(x => !x.RiskItem.IsDeleted);
        builder.Entity<PlanItemRisk>().HasQueryFilter(x => !x.PlanItem.IsDeleted && !x.RiskItem.IsDeleted);

        builder.Entity<RiskItem>(b =>
        {
            b.HasIndex(x => x.Code).IsUnique().HasFilter("\"IsDeleted\" = 0");
            b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RiskArea>(b =>
        {
            b.HasIndex(x => new { x.RiskItemId, x.ClassificationValueId }).IsUnique();
            b.HasOne(x => x.RiskItem).WithMany(x => x.Areas).HasForeignKey(x => x.RiskItemId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.ClassificationValue).WithMany().HasForeignKey(x => x.ClassificationValueId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PlanItemRisk>(b =>
        {
            b.HasIndex(x => new { x.PlanItemId, x.RiskItemId }).IsUnique();
            b.HasOne(x => x.PlanItem).WithMany(x => x.Risks).HasForeignKey(x => x.PlanItemId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.RiskItem).WithMany(x => x.PlanItems).HasForeignKey(x => x.RiskItemId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<PlanItemDependency>().HasQueryFilter(x => !x.PlanItem.IsDeleted && !x.DependsOnPlanItem.IsDeleted);

        builder.Entity<PlanItem>(b =>
        {
            b.HasIndex(x => x.Code).IsUnique().HasFilter("\"IsDeleted\" = 0");
            b.Property(x => x.CostPerTime).HasPrecision(12, 2);
        });

        builder.Entity<PlanItemArea>(b =>
        {
            b.HasIndex(x => new { x.PlanItemId, x.ClassificationValueId }).IsUnique();

            b.HasOne(x => x.PlanItem)
                .WithMany(x => x.Areas)
                .HasForeignKey(x => x.PlanItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.ClassificationValue)
                .WithMany()
                .HasForeignKey(x => x.ClassificationValueId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PlanItemEvent>(b =>
        {
            b.HasIndex(x => new { x.PlanItemId, x.CaseEventId }).IsUnique();

            b.HasOne(x => x.PlanItem)
                .WithMany(x => x.Events)
                .HasForeignKey(x => x.PlanItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.CaseEvent)
                .WithMany(x => x.PlanItems)
                .HasForeignKey(x => x.CaseEventId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PlanItemDependency>(b =>
        {
            b.HasIndex(x => new { x.PlanItemId, x.DependsOnPlanItemId }).IsUnique();

            b.HasOne(x => x.PlanItem)
                .WithMany(x => x.DependsOn)
                .HasForeignKey(x => x.PlanItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.DependsOnPlanItem)
                .WithMany(x => x.RequiredBy)
                .HasForeignKey(x => x.DependsOnPlanItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PdfGeneration>(b =>
        {
            b.HasIndex(x => new { x.MeetingId, x.DocumentType, x.SequenceNumber }).IsUnique();
            b.HasIndex(x => new { x.MeetingId, x.DocumentType });

            b.HasOne(x => x.Meeting)
                .WithMany()
                .HasForeignKey(x => x.MeetingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MeetingMinutes>(b =>
        {
            b.HasIndex(x => x.MeetingId).IsUnique();

            b.HasOne(x => x.Meeting)
                .WithMany()
                .HasForeignKey(x => x.MeetingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MeetingMinutesCaseEntry>(b =>
        {
            b.HasIndex(x => new { x.MeetingId, x.MeetingCaseId }).IsUnique();

            b.HasOne(x => x.Meeting)
                .WithMany()
                .HasForeignKey(x => x.MeetingId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.MeetingCase)
                .WithMany()
                .HasForeignKey(x => x.MeetingCaseId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.BoardCase)
                .WithMany()
                .HasForeignKey(x => x.BoardCaseId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MeetingMinutesAttachment>(b =>
        {
            b.HasIndex(x => new { x.MeetingId, x.AttachmentId }).IsUnique();

            b.HasOne(x => x.Meeting)
                .WithMany()
                .HasForeignKey(x => x.MeetingId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Attachment)
                .WithMany()
                .HasForeignKey(x => x.AttachmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MeetingMinutesCaseEntryAttachment>(b =>
        {
            b.HasIndex(x => new { x.MeetingMinutesCaseEntryId, x.AttachmentId }).IsUnique();

            b.HasOne(x => x.MeetingMinutesCaseEntry)
                .WithMany()
                .HasForeignKey(x => x.MeetingMinutesCaseEntryId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Attachment)
                .WithMany()
                .HasForeignKey(x => x.AttachmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MeetingCaseAttachment>(b =>
        {
            b.HasIndex(x => new { x.MeetingCaseId, x.AttachmentId }).IsUnique();

            b.HasOne(x => x.MeetingCase)
                .WithMany()
                .HasForeignKey(x => x.MeetingCaseId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Attachment)
                .WithMany()
                .HasForeignKey(x => x.AttachmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CaseEventCase>(b =>
        {
            b.HasIndex(x => new { x.CaseEventId, x.BoardCaseId }).IsUnique().HasFilter("\"IsDeleted\" = 0");

            b.HasOne(x => x.CaseEvent)
                .WithMany(x => x.Cases)
                .HasForeignKey(x => x.CaseEventId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.BoardCase)
                .WithMany()
                .HasForeignKey(x => x.BoardCaseId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CaseEventAttachment>(b =>
        {
            b.HasIndex(x => new { x.CaseEventId, x.AttachmentId }).IsUnique();

            b.HasOne(x => x.CaseEvent)
                .WithMany(x => x.Attachments)
                .HasForeignKey(x => x.CaseEventId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Attachment)
                .WithMany()
                .HasForeignKey(x => x.AttachmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MeetingEventLink>(b =>
        {
            b.HasIndex(x => new { x.MeetingId, x.CaseEventId }).IsUnique();

            b.HasOne(x => x.Meeting)
                .WithMany()
                .HasForeignKey(x => x.MeetingId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.CaseEvent)
                .WithOne(x => x.MeetingLink)
                .HasForeignKey<MeetingEventLink>(x => x.CaseEventId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

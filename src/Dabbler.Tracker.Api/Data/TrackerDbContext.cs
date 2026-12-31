using System.Security.Claims;
using System.Text.Json;
using Dabbler.Security.Authorization;
using Dabbler.Security.Services;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Dabbler.Tracker.Api.Data;

/// <summary>
/// Tracker's business data. Every query is limited to the signed-in user's
/// active organization, unless one of their roles may see all of them; with
/// no user or no active organization, it returns nothing.
/// </summary>
public class TrackerDbContext(
    DbContextOptions<TrackerDbContext> options,
    IHttpContextAccessor httpContextAccessor,
    OrganizationScopeFilter organizationScope,
    IBakedInRoleProvider bakedInRoles) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();

    public DbSet<FormDefinition> FormDefinitions => Set<FormDefinition>();

    public DbSet<FormVersion> FormVersions => Set<FormVersion>();

    public DbSet<FormAssignment> FormAssignments => Set<FormAssignment>();

    public DbSet<FormLink> FormLinks => Set<FormLink>();

    public DbSet<FormResponse> FormResponses => Set<FormResponse>();

    public DbSet<FormCorrection> FormCorrections => Set<FormCorrection>();

    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

    public DbSet<WorkItemRevision> WorkItemRevisions => Set<WorkItemRevision>();

    public DbSet<WorkItemEvent> WorkItemEvents => Set<WorkItemEvent>();

    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<ItemLink> ItemLinks => Set<ItemLink>();

    public DbSet<RefinementRound> RefinementRounds => Set<RefinementRound>();

    public DbSet<DevelopmentRun> DevelopmentRuns => Set<DevelopmentRun>();

    public DbSet<RunEvidence> RunEvidence => Set<RunEvidence>();

    public DbSet<Deployment> Deployments => Set<Deployment>();

    public DbSet<Attachment> Attachments => Set<Attachment>();

    // The query filters read these two again for each query.

    /// <summary>The organization the signed-in user is working in, if any.</summary>
    public int? ActiveOrganizationId =>
        int.TryParse(
            User?.FindFirstValue(UserSessionContextConstants.ActiveOrganizationIdClaimType),
            out var id)
            ? id
            : null;

    private bool SeesAllOrganizations =>
        User is { } user && organizationScope.CanBypassOrganizationScope(
            user.FindAll(ClaimTypes.Role).Select(role => role.Value), bakedInRoles);

    private ClaimsPrincipal? User => httpContextAccessor.HttpContext?.User;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(project =>
        {
            KeepHistory(project, "Projects");
            project.Property(p => p.Name).HasMaxLength(200);
            project.HasIndex(p => p.OrganizationId);
            project.HasQueryFilter(p =>
                SeesAllOrganizations || p.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<ProjectMember>(member =>
        {
            KeepHistory(member, "ProjectMembers");
            member.PrimitiveCollection(m => m.Roles)
                .ElementType(role => role.HasConversion<string>());
            member.HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId);
            member.HasIndex(m => new { m.ProjectId, m.UserId }).IsUnique();
            member.HasIndex(m => m.OrganizationId);
            member.HasQueryFilter(m =>
                SeesAllOrganizations || m.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<ApiToken>(token =>
        {
            KeepHistory(token, "ApiTokens");
            token.Property(t => t.Name).HasMaxLength(ApiToken.MaxNameLength);
            token.Property(t => t.TokenHash).HasMaxLength(32);
            token.HasOne<Project>().WithMany().HasForeignKey(t => t.ProjectId);
            token.HasIndex(t => t.TokenHash).IsUnique();
            token.HasIndex(t => t.OrganizationId);
            token.HasQueryFilter(t =>
                SeesAllOrganizations || t.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<FormDefinition>(form =>
        {
            KeepHistory(form, "FormDefinitions");
            form.Property(f => f.Name).HasMaxLength(200);
            form.HasOne<Project>().WithMany().HasForeignKey(f => f.ProjectId);
            form.HasIndex(f => f.OrganizationId);
            form.HasQueryFilter(f =>
                SeesAllOrganizations || f.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<FormVersion>(version =>
        {
            KeepHistory(version, "FormVersions");
            version.Property(v => v.Purpose).HasConversion<string>().HasMaxLength(20);
            version.HasOne<FormDefinition>().WithMany().HasForeignKey(v => v.FormDefinitionId);
            version.HasIndex(v => new { v.FormDefinitionId, v.VersionNumber }).IsUnique();
            version.HasIndex(v => v.OrganizationId);
            version.HasQueryFilter(v =>
                SeesAllOrganizations || v.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<FormAssignment>(assignment =>
        {
            KeepHistory(assignment, "FormAssignments");
            assignment.Property(a => a.CancellationReason).HasMaxLength(FormAssignment.MaxReasonLength);
            assignment.Property(a => a.RowVersion).IsConcurrencyToken();
            assignment.HasOne<FormVersion>().WithMany().HasForeignKey(a => a.FormVersionId);
            assignment.HasOne<Deployment>().WithMany().HasForeignKey(a => a.DeploymentId);
            assignment.HasIndex(a => a.OrganizationId);
            assignment.HasQueryFilter(a =>
                SeesAllOrganizations || a.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<FormLink>(link =>
        {
            KeepHistory(link, "FormLinks");
            link.Property(l => l.TokenHash).HasMaxLength(32);
            link.HasOne<FormAssignment>().WithMany().HasForeignKey(l => l.FormAssignmentId);
            link.HasIndex(l => l.TokenHash).IsUnique();
            link.HasIndex(l => l.OrganizationId);
            link.HasQueryFilter(l =>
                SeesAllOrganizations || l.OrganizationId == ActiveOrganizationId);
        });

        // No history: it would keep the drafts that DraftPurgeJob deletes, and
        // a submitted response never changes.
        modelBuilder.Entity<FormResponse>(response =>
        {
            response.Property(r => r.UserEmail).HasMaxLength(320);
            response.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            response.Property(r => r.Signature).HasMaxLength(100);
            response.Property(r => r.KeyId).HasMaxLength(20);
            // Every save changes it, so a draft saved from a stale copy cannot
            // replace a newer one, or a submitted response.
            response.Property(r => r.SavedAtUtc).IsConcurrencyToken();
            response.HasOne<FormAssignment>().WithMany().HasForeignKey(r => r.FormAssignmentId);
            response.HasMany(r => r.Corrections).WithOne().HasForeignKey(c => c.FormResponseId);
            response.HasIndex(r => r.FormAssignmentId).IsUnique();
            response.HasIndex(r => r.OrganizationId);
            response.HasQueryFilter(r =>
                SeesAllOrganizations || r.OrganizationId == ActiveOrganizationId);
        });

        // No history: a correction never changes.
        modelBuilder.Entity<FormCorrection>(correction =>
        {
            correction.Property(c => c.Reason).HasMaxLength(FormCorrection.MaxReasonLength);
            correction.Property(c => c.UserEmail).HasMaxLength(320);
            correction.Property(c => c.Signature).HasMaxLength(100);
            correction.Property(c => c.KeyId).HasMaxLength(20);
            // Of two people who correct the same answers at once, one is refused.
            correction.HasIndex(c => new { c.FormResponseId, c.Number }).IsUnique();
            correction.HasIndex(c => c.OrganizationId);
            correction.HasQueryFilter(c =>
                SeesAllOrganizations || c.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<WorkItem>(item =>
        {
            KeepHistory(item, "WorkItems");
            item.Property(i => i.Type).HasConversion<string>().HasMaxLength(20);
            item.Property(i => i.Origin).HasConversion<string>().HasMaxLength(20);
            // The list is never changed in place, so a snapshot of it is the list itself.
            item.Property(i => i.Evidence).HasConversion(
                evidence => JsonSerializer.Serialize(evidence, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<List<RequirementEvidence>>(json, JsonSerializerOptions.Web)!,
                new ValueComparer<IReadOnlyList<RequirementEvidence>>(
                    (a, b) => a!.SequenceEqual(b!), evidence => evidence.Count, evidence => evidence));
            item.Property(i => i.InferenceKey).HasMaxLength(WorkItem.MaxInferenceKeyLength);
            item.Property(i => i.ImportedTextHash).HasMaxLength(64);
            item.Property(i => i.Title).HasMaxLength(200);
            item.Property(i => i.Stage).HasConversion<string>().HasMaxLength(20);
            item.Property(i => i.Resolution).HasConversion<string>().HasMaxLength(20);
            item.Property(i => i.BlockedReason).HasMaxLength(WorkItemEvent.MaxReasonLength);
            item.Property(i => i.DeferredReason).HasMaxLength(WorkItemEvent.MaxReasonLength);
            // The item counts its own changes: SQLite has no rowversion column.
            item.Property(i => i.RowVersion).IsConcurrencyToken();
            item.Ignore(i => i.CurrentRevision);
            item.HasOne<Project>().WithMany().HasForeignKey(i => i.ProjectId);
            item.HasOne<WorkItem>().WithMany().HasForeignKey(i => i.ParentItemId)
                .OnDelete(DeleteBehavior.Restrict);
            item.HasMany(i => i.Revisions).WithOne().HasForeignKey(r => r.WorkItemId);
            item.HasMany(i => i.Events).WithOne().HasForeignKey(e => e.WorkItemId);
            item.HasIndex(i => new { i.ProjectId, i.Number }).IsUnique();
            item.HasIndex(i => new { i.ProjectId, i.InferenceKey }).IsUnique();
            item.HasIndex(i => i.OrganizationId);
            item.HasQueryFilter(i =>
                SeesAllOrganizations || i.OrganizationId == ActiveOrganizationId);
        });

        // No history: a revision never changes.
        modelBuilder.Entity<WorkItemRevision>(revision =>
        {
            revision.OwnsMany(r => r.AcceptanceCriteria, criterion => criterion.ToJson());
            revision.HasIndex(r => new { r.WorkItemId, r.RevisionNumber }).IsUnique();
            revision.HasIndex(r => r.OrganizationId);
            revision.HasQueryFilter(r =>
                SeesAllOrganizations || r.OrganizationId == ActiveOrganizationId);
        });

        // No history: it is one, and an event never changes.
        modelBuilder.Entity<WorkItemEvent>(happened =>
        {
            happened.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            happened.Property(e => e.Reason).HasMaxLength(WorkItemEvent.MaxReasonLength);
            happened.Property(e => e.FromStage).HasConversion<string>().HasMaxLength(20);
            happened.Property(e => e.ToStage).HasConversion<string>().HasMaxLength(20);
            happened.HasIndex(e => e.OrganizationId);
            happened.HasQueryFilter(e =>
                SeesAllOrganizations || e.OrganizationId == ActiveOrganizationId);
        });

        // No history: it would keep what a person deleted from the discussion.
        modelBuilder.Entity<Comment>(comment =>
        {
            // An edit, or a second first reply, from a copy that is not
            // answered yet cannot follow the answer.
            comment.Property(c => c.AnsweredAtUtc).IsConcurrencyToken();
            comment.HasOne<WorkItem>().WithMany().HasForeignKey(c => c.WorkItemId);
            comment.HasMany(c => c.Replies).WithOne().HasForeignKey(c => c.ReplyToCommentId)
                .OnDelete(DeleteBehavior.Restrict);
            comment.HasIndex(c => c.AddressedToUserId);
            comment.HasIndex(c => c.OrganizationId);
            comment.HasQueryFilter(c =>
                SeesAllOrganizations || c.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<ItemLink>(link =>
        {
            KeepHistory(link, "ItemLinks");
            link.Property(l => l.Type).HasConversion<string>().HasMaxLength(20);
            // SQL Server allows only one cascading path between two tables.
            link.HasOne<WorkItem>().WithMany().HasForeignKey(l => l.SourceItemId)
                .OnDelete(DeleteBehavior.Restrict);
            link.HasOne<WorkItem>().WithMany().HasForeignKey(l => l.TargetItemId)
                .OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => new { l.SourceItemId, l.TargetItemId, l.Type }).IsUnique();
            link.HasIndex(l => l.OrganizationId);
            link.HasQueryFilter(l =>
                SeesAllOrganizations || l.OrganizationId == ActiveOrganizationId);
        });

        modelBuilder.Entity<RefinementRound>(round =>
        {
            KeepHistory(round, "RefinementRounds");
            round.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            round.Property(r => r.Reason).HasMaxLength(RefinementRound.MaxReasonLength);
            // A round decided from a copy that was still open is refused.
            round.Property(r => r.Outcome).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
            // So is one decided, or proposed, from answers that were corrected since.
            round.Property(r => r.CorrectionCount).IsConcurrencyToken();
            // Drafting takes a while: a draft saved meanwhile is not overwritten.
            round.Property(r => r.DraftDefinitionJson).IsConcurrencyToken();
            round.Property(r => r.Proposal).HasConversion(
                proposal => JsonSerializer.Serialize(proposal, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<RevisionProposal>(json, JsonSerializerOptions.Web));
            round.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.WorkItemId);
            // SQL Server allows only one cascading path between two tables.
            round.HasOne<WorkItemRevision>().WithMany().HasForeignKey(r => r.BaseRevisionId)
                .OnDelete(DeleteBehavior.Restrict);
            round.HasOne(r => r.ProposedRevision).WithMany().HasForeignKey(r => r.ProposedRevisionId)
                .OnDelete(DeleteBehavior.Restrict);
            round.HasOne<DevelopmentRun>().WithMany().HasForeignKey(r => r.DevelopmentRunId)
                .OnDelete(DeleteBehavior.Restrict);
            round.HasMany(r => r.Assignments).WithOne().HasForeignKey(a => a.RefinementRoundId);
            round.HasIndex(r => new { r.WorkItemId, r.Kind, r.RoundNumber }).IsUnique();
            round.HasIndex(r => r.OrganizationId);
            round.HasQueryFilter(r =>
                SeesAllOrganizations || r.OrganizationId == ActiveOrganizationId);
        });

        // No history: a run never changes.
        modelBuilder.Entity<DevelopmentRun>(run =>
        {
            run.Property(r => r.RunId).HasMaxLength(DevelopmentRun.MaxRunIdLength);
            run.Property(r => r.Repository).HasMaxLength(DevelopmentRun.MaxNameLength);
            run.Property(r => r.Branch).HasMaxLength(DevelopmentRun.MaxNameLength);
            run.Property(r => r.Outcome).HasConversion<string>().HasMaxLength(20);
            run.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.WorkItemId);
            // SQL Server allows only one cascading path between two tables.
            run.HasOne<WorkItemRevision>().WithMany().HasForeignKey(r => r.WorkItemRevisionId)
                .OnDelete(DeleteBehavior.Restrict);
            run.HasIndex(r => new { r.WorkItemId, r.RunId }).IsUnique();
            run.HasIndex(r => r.OrganizationId);
            run.HasQueryFilter(r =>
                SeesAllOrganizations || r.OrganizationId == ActiveOrganizationId);
        });

        // No history: evidence never changes.
        modelBuilder.Entity<RunEvidence>(evidence =>
        {
            evidence.Property(e => e.Key).HasMaxLength(Domain.WorkItems.RunEvidence.MaxKeyLength);
            evidence.Property(e => e.Title).HasMaxLength(Domain.WorkItems.RunEvidence.MaxTitleLength);
            evidence.Property(e => e.Caption).HasMaxLength(Domain.WorkItems.RunEvidence.MaxCaptionLength);
            evidence.HasOne(e => e.Attachment).WithMany().HasForeignKey(e => e.AttachmentId);
            // SQL Server allows only one cascading path between two tables.
            evidence.HasOne<DevelopmentRun>().WithMany().HasForeignKey(e => e.DevelopmentRunId)
                .OnDelete(DeleteBehavior.Restrict);
            evidence.HasIndex(e => new { e.DevelopmentRunId, e.Key }).IsUnique();
            evidence.HasIndex(e => e.OrganizationId);
            evidence.HasQueryFilter(e =>
                SeesAllOrganizations || e.OrganizationId == ActiveOrganizationId);
        });

        // No history: a deployment never changes.
        modelBuilder.Entity<Deployment>(deployment =>
        {
            deployment.Property(d => d.Environment).HasConversion<string>().HasMaxLength(20);
            deployment.Property(d => d.Url).HasMaxLength(Deployment.MaxUrlLength);
            deployment.Property(d => d.BuildVersion).HasMaxLength(Deployment.MaxBuildVersionLength);
            deployment.Property(d => d.CommitSha).HasMaxLength(64);
            deployment.HasOne<Project>().WithMany().HasForeignKey(d => d.ProjectId);
            // SQL Server allows only one cascading path between two tables.
            deployment.HasMany(d => d.Items).WithMany().UsingEntity(
                "DeploymentItems",
                carried => carried.HasOne(typeof(WorkItem)).WithMany().HasForeignKey("WorkItemId")
                    .OnDelete(DeleteBehavior.Restrict),
                carried => carried.HasOne(typeof(Deployment)).WithMany().HasForeignKey("DeploymentId"));
            deployment.HasIndex(d => d.OrganizationId);
            deployment.HasQueryFilter(d =>
                SeesAllOrganizations || d.OrganizationId == ActiveOrganizationId);
        });

        // No history: an attachment never changes, and history would keep the
        // names of the files that were deleted with a draft or a comment.
        modelBuilder.Entity<Attachment>(attachment =>
        {
            attachment.Property(a => a.FileName).HasMaxLength(Attachment.MaxFileNameLength);
            attachment.Property(a => a.ContentType).HasMaxLength(100);
            attachment.Property(a => a.Sha256).HasMaxLength(64);
            attachment.HasOne<WorkItem>().WithMany().HasForeignKey(a => a.WorkItemId);
            attachment.HasOne<Comment>().WithMany().HasForeignKey(a => a.CommentId);
            attachment.HasOne<FormResponse>().WithMany().HasForeignKey(a => a.FormResponseId);
            attachment.HasIndex(a => a.OrganizationId);
            attachment.HasQueryFilter(a =>
                SeesAllOrganizations || a.OrganizationId == ActiveOrganizationId);
        });
    }

    /// <summary>
    /// Makes the table temporal, with the platform's SysStart and SysEnd
    /// columns. SQLite, which the tests use, has no temporal tables.
    /// </summary>
    private void KeepHistory<T>(EntityTypeBuilder<T> entity, string table) where T : class
    {
        if (!Database.IsSqlServer())
        {
            return;
        }

        entity.ToTable(table, t => t.IsTemporal(period =>
        {
            period.HasPeriodStart("SysStart");
            period.HasPeriodEnd("SysEnd");
            period.UseHistoryTable(table, "history");
        }));
    }
}

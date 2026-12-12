using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// The context of the <c>req</c> schema (06 §3.8), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the steps of the
/// approvals of the subjects of other modules (BLK-F1-019 part 19h-1, ADR-020) and the comments of their decisions (part 19h-3).
/// </summary>
internal sealed class RequestsDbContext(DbContextOptions<RequestsDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    internal DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();

    internal DbSet<RequestNote> RequestNotes => Set<RequestNote>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(RequestsModule.Schema);
        ConfigureApprovalStep(modelBuilder);
        ConfigureRequestNote(modelBuilder);
    }

    // 06 ENT-ApprovalStep: the two filtered indexes are the inbox (a user, and an employee: DirectManager and ManagerOfManager); the third finds the steps of
    // a subject. SUPUESTO: one step of a subject waits at a time (the filtered unique index), so an OpenApprovalV1 delivered twice opens it once.
    private static void ConfigureApprovalStep(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ApprovalStep>(entity =>
        {
            entity.ToTable("ApprovalStep", static table =>
            {
                table.HasCheckConstraint("CK_ApprovalStep_SubjectModule", $"[SubjectModule] IN ({Quoted(RequestsVocabulary.SubjectModules)})");
                table.HasCheckConstraint("CK_ApprovalStep_SubjectType", $"[SubjectType] IN ({Quoted(RequestsVocabulary.SubjectTypes)})");
                table.HasCheckConstraint("CK_ApprovalStep_AssigneeKind", $"[AssigneeKind] IN ({Quoted(RequestsVocabulary.AssigneeKinds)})");
                table.HasCheckConstraint("CK_ApprovalStep_Status", $"[Status] IN ({Quoted(RequestsVocabulary.StepStatuses)})");
                table.HasCheckConstraint("CK_ApprovalStep_Level", "[Level] >= 1");

                // A manager decides by their employee record and a specific user by their user (06 ENT-ApprovalStep); HR of the scope is whoever holds it.
                table.HasCheckConstraint(
                    "CK_ApprovalStep_Assignee",
                    $"([AssigneeKind] IN ('{RequestsVocabulary.DirectManager}', '{RequestsVocabulary.ManagerOfManager}') AND [AssigneeEmployeeId] IS NOT NULL)"
                    + $" OR ([AssigneeKind] = '{RequestsVocabulary.SpecificUser}' AND [AssigneeUserId] IS NOT NULL)"
                    + $" OR ([AssigneeKind] = '{RequestsVocabulary.HrOfScope}' AND [AssigneeEmployeeId] IS NULL)");

                // Nobody approves their own subject (RN-201): the manager who decides is never the worker it is about.
                table.HasCheckConstraint("CK_ApprovalStep_NotOwnSubject", "[AssigneeEmployeeId] IS NULL OR [AssigneeEmployeeId] <> [SubjectEmployeeId]");

                // A pending step has no decision; an approved or rejected one has who and when.
                table.HasCheckConstraint(
                    "CK_ApprovalStep_Decision",
                    $"([Status] = '{RequestsVocabulary.Pending}' AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL)"
                    + $" OR ([Status] IN ('{RequestsVocabulary.Approved}', '{RequestsVocabulary.Rejected}') AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL)"
                    + $" OR [Status] NOT IN ('{RequestsVocabulary.Pending}', '{RequestsVocabulary.Approved}', '{RequestsVocabulary.Rejected}')");
                table.HasCheckConstraint("CK_ApprovalStep_SummaryJson", "ISJSON([SummaryJson]) = 1");
                table.HasCheckConstraint("CK_ApprovalStep_DecisionPayloadJson", "[DecisionPayloadJson] IS NULL OR ISJSON([DecisionPayloadJson]) = 1");
            });

            entity.HasKey(static step => step.Id);
            entity.Property(static step => step.Id).ValueGeneratedNever();
            // Named, so EF keeps two indexes over the same columns (the one of a subject and the unique one of its pending step).
            entity.HasIndex(static step => new { step.TenantId, step.AssigneeUserId, step.DueAtUtc }, "IX_ApprovalStep_AssigneeUser")
                .HasFilter($"[Status] = '{RequestsVocabulary.Pending}'");
            entity.HasIndex(static step => new { step.TenantId, step.AssigneeEmployeeId, step.DueAtUtc }, "IX_ApprovalStep_AssigneeEmployee")
                .HasFilter($"[Status] = '{RequestsVocabulary.Pending}'");
            entity.HasIndex(static step => new { step.TenantId, step.SubjectType, step.SubjectId }, "IX_ApprovalStep_Subject");
            entity.HasIndex(static step => new { step.TenantId, step.SubjectType, step.SubjectId }, "UQ_ApprovalStep_PendingPerSubject")
                .IsUnique()
                .HasFilter($"[Status] = '{RequestsVocabulary.Pending}'");

            entity.Property(static step => step.SubjectModule).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static step => step.SubjectType).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static step => step.AssigneeKind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static step => step.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(RequestsVocabulary.Pending);
            entity.Property(static step => step.EscalationLevel).HasDefaultValue((byte)0);
            entity.Property(static step => step.SummaryJson).IsRequired();
            entity.Property(static step => step.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static step => step.RowVersion).IsRowVersion();
        });

    // 06 ENT-RequestNote, as 06 ENT-PunchNote: the free text, apart from its decision. A note keeps its text and its salt together until the retention
    // suppresses both (then it says when), and its commitment always.
    private static void ConfigureRequestNote(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RequestNote>(entity =>
        {
            entity.ToTable("RequestNote", static table =>
            {
                table.HasCheckConstraint("CK_RequestNote_Kind", $"[Kind] IN ({Quoted(RequestsVocabulary.NoteKinds)})");
                table.HasCheckConstraint(
                    "CK_RequestNote_Suppression",
                    "([Text] IS NOT NULL AND [Salt] IS NOT NULL AND [SuppressedAtUtc] IS NULL) OR ([Text] IS NULL AND [Salt] IS NULL AND [SuppressedAtUtc] IS NOT NULL)");
                table.HasCheckConstraint("CK_RequestNote_Text", "[Text] IS NULL OR DATALENGTH([Text]) > 0");
            });

            entity.HasKey(static note => note.Id).IsClustered(false);
            entity.HasIndex(static note => new { note.TenantId, note.SubjectId, note.CreatedAtUtc, note.Id })
                .HasDatabaseName("CIX_RequestNote")
                .IsUnique()
                .IsClustered();

            entity.Property(static note => note.Id).ValueGeneratedNever();
            entity.Property(static note => note.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static note => note.Text).HasMaxLength(RequestsVocabulary.NoteMaxLength);
            entity.Property(static note => note.Salt).HasMaxLength(32).IsFixedLength();
            entity.Property(static note => note.Commitment).HasMaxLength(32).IsFixedLength();
        });

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}

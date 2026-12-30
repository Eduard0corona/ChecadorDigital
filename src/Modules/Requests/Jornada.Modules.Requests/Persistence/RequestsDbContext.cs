using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Requests.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// The context of the <c>req</c> schema (06 §3.8), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the steps of the
/// approvals of the subjects of other modules (BLK-F1-019 part 19h-1, ADR-020), the comments of their decisions (part 19h-3), the delegations and the
/// escalations of the steps (BLK-F2-004 part 4b), and the base of the requests with their events (part 4e-1).
/// </summary>
internal sealed class RequestsDbContext(DbContextOptions<RequestsDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>
    /// The unique key of <c>req.ApprovalRouteSnapshot</c> over its tenant, subject, instance and revision: the target of the reference of a step and of the
    /// reference of each revision to the opening of its instance (part 4i-1).
    /// </summary>
    internal const string SubjectRevisionKey = "UQ_ApprovalRouteSnapshot_Subject_FlowInstanceId_Revision";

    internal DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();

    internal DbSet<RequestNote> RequestNotes => Set<RequestNote>();

    internal DbSet<ApprovalDelegationRecord> ApprovalDelegations => Set<ApprovalDelegationRecord>();

    internal DbSet<ApprovalEscalationRecord> ApprovalEscalations => Set<ApprovalEscalationRecord>();

    internal DbSet<RequestRecord> Requests => Set<RequestRecord>();

    internal DbSet<RequestEventRecord> RequestEvents => Set<RequestEventRecord>();

    internal DbSet<ApprovalRouteRecord> ApprovalRoutes => Set<ApprovalRouteRecord>();

    internal DbSet<ApprovalRouteSnapshotRecord> ApprovalRouteSnapshots => Set<ApprovalRouteSnapshotRecord>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(RequestsModule.Schema);
        ConfigureApprovalStep(modelBuilder);
        ConfigureRequestNote(modelBuilder);
        ConfigureApprovalDelegation(modelBuilder);
        ConfigureApprovalEscalation(modelBuilder);
        ConfigureRequest(modelBuilder);
        ConfigureRequestEvent(modelBuilder);
        ConfigureApprovalRoute(modelBuilder);
        ConfigureApprovalRouteSnapshot(modelBuilder);
    }

    // 06 ENT-ApprovalRouteSnapshot (part 4i-1): the frozen route of each instance of a flow of the port, append-only. The CHECKs are the ones 06 writes (the
    // version of the route with both columns or neither, the four causes, the columns of the cause by Cause and never by Revision) and the block [E] of a
    // system actor; the unique indexes are the three of 06, the first one also the key the steps refer to with their tenant.
    private static void ConfigureApprovalRouteSnapshot(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ApprovalRouteSnapshotRecord>(entity =>
        {
            entity.ToTable("ApprovalRouteSnapshot", static table =>
            {
                table.HasCheckConstraint("CK_ApprovalRouteSnapshot_SubjectModule", $"[SubjectModule] IN ({Quoted(RequestsVocabulary.SubjectModules)})");
                table.HasCheckConstraint("CK_ApprovalRouteSnapshot_SubjectType", $"[SubjectType] IN ({Quoted(RequestsVocabulary.SubjectTypes)})");
                table.HasCheckConstraint("CK_ApprovalRouteSnapshot_SubjectKind", $"[SubjectKind] IN ({Quoted(RequestsVocabulary.RouteSubjectKinds)})");
                table.HasCheckConstraint("CK_ApprovalRouteSnapshot_Revision", "[Revision] >= 0");
                table.HasCheckConstraint("CK_ApprovalRouteSnapshot_Cause", $"[Cause] IN ({Quoted(RequestsVocabulary.SnapshotCauses)})");
                table.HasCheckConstraint(
                    "CK_ApprovalRouteSnapshot_Route",
                    "([ApprovalRouteId] IS NULL AND [RouteVersion] IS NULL) OR ([ApprovalRouteId] IS NOT NULL AND [RouteVersion] IS NOT NULL)");
                table.HasCheckConstraint(
                    "CK_ApprovalRouteSnapshot_CauseColumns",
                    "([Cause] IN ('Opened','Backfilled','BackfilledReassignment') AND [CauseMessageId] IS NULL AND [CauseEffectiveDate] IS NULL)"
                    + " OR ([Cause] = 'ManagerChanged' AND [CauseMessageId] IS NOT NULL AND [CauseEffectiveDate] IS NOT NULL)");
                table.HasCheckConstraint("CK_ApprovalRouteSnapshot_RouteJson", "ISJSON([RouteJson], OBJECT) = 1");
                table.HasCheckConstraint(
                    "CK_ApprovalRouteSnapshot_Actor",
                    $"[ActorKind] = '{RequestsVocabulary.SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL");

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_ApprovalRouteSnapshot_AppendOnly");
            });

            entity.HasKey(static snapshot => snapshot.Id).IsClustered(false);
            entity.Property(static snapshot => snapshot.Id).ValueGeneratedNever();
            entity.HasAlternateKey(static snapshot => new { snapshot.TenantId, snapshot.FlowInstanceId, snapshot.Revision })
                .HasName("UQ_ApprovalRouteSnapshot_TenantId_FlowInstanceId_Revision")
                .IsClustered();

            // The key a step refers to (FK_ApprovalStep_ApprovalRouteSnapshot) and the one the revisions of an instance refer to
            // (FK_ApprovalRouteSnapshot_Opening, written by the migration): the instance and the revision with their exact subject (recommendation of the
            // authorized assistant, comment 8205878449). Unique already by its tenant, instance and revision; all its columns are required, so it is a key.
            // The migration adds the persisted computed column OpeningRevision (always 0) and FK_ApprovalRouteSnapshot_Opening, from (TenantId,
            // SubjectModule, SubjectType, SubjectId, FlowInstanceId, OpeningRevision) to this key: every revision names the revision 0 of its instance with
            // the same subject (the opening names itself), so the subject of an instance never changes across its revisions. Neither is in the model: EF
            // never writes the column, and a self reference of a row to itself is not something EF orders.
            entity.HasAlternateKey(static snapshot => new
            {
                snapshot.TenantId,
                snapshot.SubjectModule,
                snapshot.SubjectType,
                snapshot.SubjectId,
                snapshot.FlowInstanceId,
                snapshot.Revision,
            })
                .HasName(SubjectRevisionKey);
            entity.HasIndex(static snapshot => new { snapshot.TenantId, snapshot.FlowInstanceId }, "UQ_ApprovalRouteSnapshot_Opening")
                .IsUnique()
                .HasFilter("[Revision] = 0");
            entity.HasIndex(static snapshot => new { snapshot.TenantId, snapshot.FlowInstanceId, snapshot.CauseMessageId }, "UQ_ApprovalRouteSnapshot_CauseMessage")
                .IsUnique()
                .HasFilter("[CauseMessageId] IS NOT NULL");
            entity.HasIndex(static snapshot => new { snapshot.TenantId, snapshot.SubjectType, snapshot.SubjectId }, "IX_ApprovalRouteSnapshot_Subject");

            entity.Property(static snapshot => snapshot.SubjectModule).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static snapshot => snapshot.SubjectType).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static snapshot => snapshot.SubjectKind).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static snapshot => snapshot.Cause).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static snapshot => snapshot.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static snapshot => snapshot.RouteJson).IsRequired();
        });

    // 06 ENT-ApprovalRoute (part 4h-1): versions of a route by kind and scope, content-immutable as org.PolicyValue. The CHECKs keep each row one version of a
    // known kind at a known scope, with its levels as a non-empty array of objects and its escalation as an object; the canonical texts are RouteJson's.
    // The unique indexes keep one version 1, 2, … per kind and scope, one start per day and one open version; that the versions do not overlap is the
    // application's (part 4h-2), which closes the previous one in the same transaction.
    private static void ConfigureApprovalRoute(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ApprovalRouteRecord>(entity =>
        {
            entity.ToTable("ApprovalRoute", static table =>
            {
                table.HasCheckConstraint("CK_ApprovalRoute_SubjectKind", $"[SubjectKind] IN ({Quoted(RequestsVocabulary.RouteSubjectKinds)})");
                table.HasCheckConstraint("CK_ApprovalRoute_ScopeType", $"[ScopeType] IN ({Quoted(RequestsVocabulary.RouteScopeTypes)})");
                table.HasCheckConstraint(
                    "CK_ApprovalRoute_ScopeId",
                    "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                table.HasCheckConstraint("CK_ApprovalRoute_Version", "[Version] >= 1");
                table.HasCheckConstraint("CK_ApprovalRoute_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");

                // In LIKE, [[] is a literal [: an array that opens with an object and closes with one (06: "arreglo no vacío de niveles").
                table.HasCheckConstraint("CK_ApprovalRoute_LevelsJson", "ISJSON([LevelsJson]) = 1 AND [LevelsJson] LIKE N'[[]{%}]'");
                table.HasCheckConstraint("CK_ApprovalRoute_EscalationJson", "ISJSON([EscalationJson], OBJECT) = 1");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_ApprovalRoute_ContentImmutable");
            });

            entity.HasKey(static route => route.Id);
            entity.Property(static route => route.Id).ValueGeneratedNever();
            entity.Property(static route => route.SubjectKind).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static route => route.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static route => route.LevelsJson).IsRequired();
            entity.Property(static route => route.EscalationJson).IsRequired();
            entity.Property(static route => route.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static route => route.RowVersion).IsRowVersion();

            // Without the filter EF adds to a unique index on a nullable column: the routes of the tenant (ScopeId null) are unique too.
            entity.HasIndex(static route => new { route.TenantId, route.SubjectKind, route.ScopeType, route.ScopeId, route.Version }).IsUnique()
                .HasFilter(null).HasDatabaseName("UQ_ApprovalRoute_TenantId_SubjectKind_ScopeType_ScopeId_Version");
            entity.HasIndex(static route => new { route.TenantId, route.SubjectKind, route.ScopeType, route.ScopeId, route.ValidFrom }).IsUnique()
                .IncludeProperties(static route => new { route.ValidTo })
                .HasFilter(null).HasDatabaseName("UQ_ApprovalRoute_TenantId_SubjectKind_ScopeType_ScopeId_ValidFrom");
            entity.HasIndex(static route => new { route.TenantId, route.SubjectKind, route.ScopeType, route.ScopeId }).IsUnique()
                .HasFilter("[ValidTo] IS NULL").HasDatabaseName("UQ_ApprovalRoute_TenantId_SubjectKind_ScopeType_ScopeId_Open");
        });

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

                // Part 4i-1: the instance and the revision of the frozen route of the step, both or neither (SUPUESTO 188 of the note).
                table.HasCheckConstraint(
                    "CK_ApprovalStep_FlowInstance",
                    "([FlowInstanceId] IS NULL AND [RouteRevision] IS NULL) OR ([FlowInstanceId] IS NOT NULL AND [RouteRevision] IS NOT NULL)");
            });

            entity.HasKey(static step => step.Id);
            entity.Property(static step => step.Id).ValueGeneratedNever();

            // The key the escalations refer to with their tenant (part 4b): a foreign key is checked without row-level security, so one over the id alone
            // would let an escalation of one tenant hang from a step of another (as UQ_AuditEntry_TenantId_Id, MINOR of #120).
            entity.HasAlternateKey(static step => new { step.TenantId, step.Id }).HasName("UQ_ApprovalStep_TenantId_Id");
            // Named, so EF keeps two indexes over the same columns (the one of a subject and the unique one of its pending step).
            entity.HasIndex(static step => new { step.TenantId, step.AssigneeUserId, step.DueAtUtc }, "IX_ApprovalStep_AssigneeUser")
                .HasFilter($"[Status] = '{RequestsVocabulary.Pending}'");
            entity.HasIndex(static step => new { step.TenantId, step.AssigneeEmployeeId, step.DueAtUtc }, "IX_ApprovalStep_AssigneeEmployee")
                .HasFilter($"[Status] = '{RequestsVocabulary.Pending}'");
            entity.HasIndex(static step => new { step.TenantId, step.SubjectType, step.SubjectId }, "IX_ApprovalStep_Subject");
            entity.HasIndex(static step => new { step.TenantId, step.SubjectType, step.SubjectId }, "UQ_ApprovalStep_PendingPerSubject")
                .IsUnique()
                .HasFilter($"[Status] = '{RequestsVocabulary.Pending}'");

            // Part 4i-1 (06 ENT-ApprovalStep): the frozen route of the step, of its own tenant and of its very subject, as the escalations refer to the step
            // (a foreign key is checked without row-level security). With the subject in the key, a step never hangs from the instance of another subject of
            // its tenant, so the access of its worker never reaches the route of someone else (recommendation of the authorized assistant, comment
            // 8205878449). A step without an instance has no reference: SQL Server does not check a key with a null column.
            entity.HasIndex(
                static step => new { step.TenantId, step.SubjectModule, step.SubjectType, step.SubjectId, step.FlowInstanceId, step.RouteRevision },
                "IX_ApprovalStep_RouteSnapshot");
            entity.HasOne<ApprovalRouteSnapshotRecord>()
                .WithMany()
                .HasForeignKey(static step => new { step.TenantId, step.SubjectModule, step.SubjectType, step.SubjectId, step.FlowInstanceId, step.RouteRevision })
                .HasPrincipalKey(static snapshot => new
                {
                    snapshot.TenantId,
                    snapshot.SubjectModule,
                    snapshot.SubjectType,
                    snapshot.SubjectId,
                    snapshot.FlowInstanceId,
                    snapshot.Revision,
                })
                .HasConstraintName("FK_ApprovalStep_ApprovalRouteSnapshot")
                .OnDelete(DeleteBehavior.NoAction);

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

    // 06 ENT-ApprovalDelegation (RN-202, A-3): mutable, as the steps; its status and its early end change in part 4c. The database keeps what does not
    // depend on the day: another person (06: CK distinto), the two dates in order (both included, SUPUESTO of part 4a), a status of the vocabulary, and
    // the kinds as JSON that opens with [" and closes with "], a non-empty array whose first and last elements are strings (not those in between, nor
    // whether each string is a kind: their canonical form, Domain.Approvals.SubjectKindsJson, is the application's, a check constraint cannot read each
    // element). The two indexes find, by date, the delegations of a manager (to open a step, RN-202) and those of a delegate (the inbox and the
    // decision, part 4c).
    private static void ConfigureApprovalDelegation(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ApprovalDelegationRecord>(entity =>
        {
            entity.ToTable("ApprovalDelegation", static table =>
            {
                table.HasCheckConstraint("CK_ApprovalDelegation_NotSelf", "[DelegatorEmployeeId] <> [DelegateEmployeeId]");
                table.HasCheckConstraint("CK_ApprovalDelegation_Dates", "[EndDate] >= [StartDate]");
                table.HasCheckConstraint("CK_ApprovalDelegation_Status", $"[Status] IN ({Quoted(RequestsVocabulary.DelegationStatuses)})");

                // In LIKE, [[] is a literal [: the text opens with [" and closes with "], so, with ISJSON, it is a non-empty array whose first and last elements are strings.
                table.HasCheckConstraint(
                    "CK_ApprovalDelegation_SubjectKindsJson",
                    "ISJSON([SubjectKindsJson]) = 1 AND [SubjectKindsJson] LIKE N'[[]\"%\"]'");
            });

            entity.HasKey(static delegation => delegation.Id);
            entity.Property(static delegation => delegation.Id).ValueGeneratedNever();
            entity.HasIndex(static delegation => new { delegation.TenantId, delegation.DelegatorEmployeeId, delegation.StartDate })
                .HasDatabaseName("IX_ApprovalDelegation_Delegator")
                .IncludeProperties(static delegation => new { delegation.EndDate, delegation.Status });
            entity.HasIndex(static delegation => new { delegation.TenantId, delegation.DelegateEmployeeId, delegation.StartDate })
                .HasDatabaseName("IX_ApprovalDelegation_Delegate")
                .IncludeProperties(static delegation => new { delegation.EndDate, delegation.Status });

            entity.Property(static delegation => delegation.SubjectKindsJson).IsRequired();
            entity.Property(static delegation => delegation.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation)
                .HasDefaultValue(RequestsVocabulary.DelegationActive);
            entity.Property(static delegation => delegation.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static delegation => delegation.RowVersion).IsRowVersion();
        });

    // 06 ENT-ApprovalEscalation (RN-203): append-only (06 §5.1), one row per escalation of a step, written by the system and never by a person (the [E]
    // block with the system as its only actor, as time.RiskSignal). Clustered by its step and its level, which also makes each level of a step escalate
    // once even when the job runs twice (part 4j); that index also serves its foreign key to the step, which carries the tenant. SUPUESTO 28 of the note:
    // HR of the scope, a pool, has neither id.
    private static void ConfigureApprovalEscalation(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ApprovalEscalationRecord>(entity =>
        {
            entity.ToTable("ApprovalEscalation", static table =>
            {
                table.HasCheckConstraint("CK_ApprovalEscalation_EscalationLevel", "[EscalationLevel] >= 1");
                table.HasCheckConstraint(
                    "CK_ApprovalEscalation_Actor",
                    $"[ActorKind] = '{RequestsVocabulary.SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL");

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_ApprovalEscalation_AppendOnly");
            });

            entity.HasKey(static escalation => escalation.Id).IsClustered(false);
            entity.HasIndex(static escalation => new { escalation.TenantId, escalation.ApprovalStepId, escalation.EscalationLevel })
                .HasDatabaseName("CIX_ApprovalEscalation")
                .IsUnique()
                .IsClustered();
            entity.HasOne<ApprovalStep>()
                .WithMany()
                .HasForeignKey(static escalation => new { escalation.TenantId, escalation.ApprovalStepId })
                .HasPrincipalKey(static step => new { step.TenantId, step.Id })
                .HasConstraintName("FK_ApprovalEscalation_ApprovalStep")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static escalation => escalation.Id).ValueGeneratedNever();
            entity.Property(static escalation => escalation.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-Request (part 4e-1): the base of every request, mutable (06 §5.1), without its subtypes. The database keeps what the common machine says
    // without the day (RequestChecks): the vocabularies, a status its type may have, the two dates in order, the resolution and the level of a pending
    // request. Clustered by its tenant first (06 §1.4) through the key its events refer to with their tenant (as UQ_ApprovalStep_TenantId_Id); the two
    // indexes of 06 find the requests of a worker by date and the pending ones by expiry; the client key submits a request once per tenant (06: UQ).
    private static void ConfigureRequest(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RequestRecord>(entity =>
        {
            entity.ToTable("Request", static table =>
            {
                table.HasCheckConstraint("CK_Request_RequestType", RequestChecks.RequestTypeCheck);
                table.HasCheckConstraint("CK_Request_Origin", RequestChecks.OriginCheck);
                table.HasCheckConstraint("CK_Request_Status", RequestChecks.StatusCheck);
                table.HasCheckConstraint("CK_Request_StatusOfType", RequestChecks.StatusOfTypeCheck);
                table.HasCheckConstraint("CK_Request_EffectiveDates", RequestChecks.EffectiveDatesCheck);
                table.HasCheckConstraint("CK_Request_Resolution", RequestChecks.ResolutionCheck);
                table.HasCheckConstraint("CK_Request_CurrentLevel", RequestChecks.CurrentLevelCheck);
                table.HasCheckConstraint("CK_Request_RouteSnapshotJson", RequestChecks.RouteSnapshotJsonCheck);
            });

            entity.HasKey(static request => request.Id).IsClustered(false);
            entity.Property(static request => request.Id).ValueGeneratedNever();
            entity.HasAlternateKey(static request => new { request.TenantId, request.Id }).HasName("UQ_Request_TenantId_Id").IsClustered();
            entity.HasIndex(static request => new { request.TenantId, request.EmployeeId, request.EffectiveFrom })
                .HasDatabaseName("IX_Request_TenantId_EmployeeId_EffectiveFrom");
            entity.HasIndex(static request => new { request.TenantId, request.Status, request.ExpiresAtUtc })
                .HasDatabaseName("IX_Request_TenantId_Status_ExpiresAtUtc")
                .HasFilter($"[Status] = '{nameof(RequestStatus.Pending)}'");
            entity.HasIndex(static request => new { request.TenantId, request.ClientRequestId })
                .HasDatabaseName("UQ_Request_TenantId_ClientRequestId")
                .IsUnique()
                .HasFilter("[ClientRequestId] IS NOT NULL");

            entity.Property(static request => request.RequestType).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.Origin).HasMaxLength(RequestsVocabulary.RequestOriginLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static request => request.Status).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.ReasonCode).HasMaxLength(RequestsVocabulary.ReasonCodeLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static request => request.RouteSnapshotJson).IsRequired();
            entity.Property(static request => request.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static request => request.RowVersion).IsRowVersion();
        });

    // 06 ENT-RequestEvent (part 4e-1): append-only (06 §5.1), one row per act on a request, with the block [E]. The database keeps the rows of the common
    // machine (RequestChecks.TransitionCheck), that the system only expires (D14: no tacit acceptance), and that only an approver decides a level or acts
    // by delegation. Clustered by its request and its time, which also serves its foreign key to the request, which carries the tenant.
    private static void ConfigureRequestEvent(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RequestEventRecord>(entity =>
        {
            entity.ToTable("RequestEvent", static table =>
            {
                table.HasCheckConstraint("CK_RequestEvent_EventType", RequestChecks.EventTypeCheck);
                table.HasCheckConstraint("CK_RequestEvent_FromStatus", RequestChecks.FromStatusCheck);
                table.HasCheckConstraint("CK_RequestEvent_ToStatus", RequestChecks.ToStatusCheck);
                table.HasCheckConstraint("CK_RequestEvent_Transition", RequestChecks.TransitionCheck);
                table.HasCheckConstraint("CK_RequestEvent_ActorKind", RequestChecks.ActorKindCheck);
                table.HasCheckConstraint("CK_RequestEvent_Actor", RequestChecks.ActorCheck);
                table.HasCheckConstraint("CK_RequestEvent_Level", RequestChecks.LevelCheck);
                table.HasCheckConstraint("CK_RequestEvent_DelegatedFrom", RequestChecks.DelegatedFromCheck);
                table.HasCheckConstraint("CK_RequestEvent_PayloadJson", RequestChecks.PayloadJsonCheck);

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_RequestEvent_AppendOnly");
            });

            entity.HasKey(static requestEvent => requestEvent.Id).IsClustered(false);
            entity.HasIndex(static requestEvent => new { requestEvent.TenantId, requestEvent.RequestId, requestEvent.RecordedAtUtc, requestEvent.Id })
                .HasDatabaseName("CIX_RequestEvent")
                .IsUnique()
                .IsClustered();
            entity.HasOne<RequestRecord>()
                .WithMany()
                .HasForeignKey(static requestEvent => new { requestEvent.TenantId, requestEvent.RequestId })
                .HasPrincipalKey(static request => new { request.TenantId, request.Id })
                .HasConstraintName("FK_RequestEvent_Request")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static requestEvent => requestEvent.Id).ValueGeneratedNever();
            entity.Property(static requestEvent => requestEvent.EventType).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static requestEvent => requestEvent.FromStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static requestEvent => requestEvent.ToStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static requestEvent => requestEvent.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}

namespace Jornada.ArchitectureTests.Rules;

/// <summary>A parameter of a <c>[LoggerMessage]</c> method that may be logged without a classification attribute, accepted after review.</summary>
/// <param name="Assembly">Simple name of the assembly that declares the method.</param>
/// <param name="Method">Full name of the method: <c>Namespace.Type.Method</c> (nested types as <c>Outer+Inner</c>).</param>
/// <param name="Parameter">Name of the parameter.</param>
/// <param name="Reason">Why it cannot carry personal data (what the value is, and who writes it).</param>
internal sealed record ReviewedLogParameter(string Assembly, string Method, string Parameter, string Reason);

/// <summary>
/// The reviewed list for rule R8 (SEC-047): the only parameters of type string, Guid, strongly typed id, double, float, decimal or object (or a
/// collection of them) that a <c>[LoggerMessage]</c> method may declare without <c>[PersonalData]</c>, <c>[SensitiveData]</c>,
/// <c>[PseudonymizedId]</c> or another classification of <c>Microsoft.Extensions.Compliance</c>. Keep it short and minimal: every entry says
/// what the value is and why it cannot identify a person. A value that might (a name, an e-mail, a CURP, an id of a worker, a coordinate) is never
/// listed here: it is classified. The rule reports an entry that no longer matches a parameter, so the list cannot keep growing stale.
/// </summary>
internal static class ReviewedLogParameters
{
    /// <summary>The parameters reviewed and accepted in the real solution.</summary>
    public static IReadOnlyList<ReviewedLogParameter> Official { get; } =
    [
        new(
            "Jornada.DbMigrator",
            "Jornada.DbMigrator.MigrationRunner.LogCertificate",
            "certificate",
            "The name of a certificate of the retention inventory (retention_sign_<purpose>, checked against a closed pattern), written by us."),
        new(
            "Jornada.DbMigrator",
            "Jornada.DbMigrator.MigrationRunner.LogCertificate",
            "thumbprint",
            "The public SHA-1 thumbprint of a certificate the migrator just made (PA-108); public by definition, and no key or password."),
        new(
            "Jornada.DbMigrator",
            "Jornada.DbMigrator.MigrationRunner.LogCertificate",
            "serialNumber",
            "The serial number SQL Server gave a certificate the migrator just made (PA-108); public, not derived from any person."),
        new(
            "Jornada.DbMigrator",
            "Jornada.DbMigrator.MigrationRunner.LogCertificate",
            "procedures",
            "Names of procedures of the retention inventory (retention.usp_*, checked against a closed pattern), written by us."),
        new(
            "Jornada.DbMigrator",
            "Jornada.DbMigrator.MigrationRunner.LogCertificate",
            "inventorySha256",
            "The SHA-256 of the retention inventory in the repository (PA-108): a digest of code, not of data."),
        new(
            "Jornada.DbMigrator",
            "Jornada.DbMigrator.MigrationRunner.LogCertificate",
            "migratorVersion",
            "The informational version of the migrator assembly, set by the build."),
        new(
            "Jornada.Application",
            "Jornada.Application.LoggingAuditSink.CommandSucceeded",
            "commandType",
            "The CLR type name of the command (a class name written by us), never a value of the command."),
        new(
            "Jornada.Application",
            "Jornada.Application.LoggingAuditSink.CommandFailed",
            "commandType",
            "The CLR type name of the command (a class name written by us), never a value of the command."),
        new(
            "Jornada.Application",
            "Jornada.Application.LoggingAuditSink.CommandFailed",
            "errorCode",
            "A code of the closed catalog of errors (ErrorCodes), not text typed by a user."),
        new(
            "Jornada.Api",
            "Jornada.Api.Problems.GlobalExceptionHandler.LogUnhandled",
            "exceptionType",
            "The full name of the exception CLR type; the message and the stack are deliberately not logged."),
        new(
            "Jornada.Api",
            "Jornada.Api.Problems.GlobalExceptionHandler.LogUnhandled",
            "requestId",
            "The W3C trace id the server generates (a client-sent X-Request-Id is ignored, see RequestIds)."),
        new(
            "Jornada.ServiceDefaults",
            "Jornada.ServiceDefaults.EphemeralKeyNotice.LogEphemeralKey",
            "configurationSection",
            "The name of a configuration section (a constant of the code), not a configuration value."),
        new(
            "Jornada.ServiceDefaults",
            "Jornada.ServiceDefaults.RedactingHealthCheck.CheckThrew",
            "healthCheckName",
            "The registration name of a health check, chosen in code by the host."),
        new(
            "Jornada.Identity",
            "Jornada.Identity.Oidc.RefreshTokenReuseAlert.LogReuse",
            "clientId",
            "One of the client ids of JornadaOidc (constants: jornada-bff, jornada-mobile) or \"other\"; never text of the request."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateJob.LogUpToDate",
            "version",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateJob.LogUpToDate",
            "embeddedVersion",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateJob.LogPublished",
            "version",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateJob.LogRejected",
            "version",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person. \"unknown\" when latest.txt named none."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateJob.LogRejected",
            "embeddedVersion",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateJob.LogRejected",
            "failures",
            "The reasons of TzdbFiles.Check and TzdbValidation: text of the code with ids of IANA zones, years, offsets and a validated version; never bytes of the file."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogLoaded",
            "version",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogStoreUnavailable",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET or of the Azure SDK); the message, which may carry addresses of the account, is not logged."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogStoreUnavailable",
            "embeddedVersion",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogRejected",
            "version",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogRejected",
            "embeddedVersion",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogRejected",
            "failures",
            "The reasons of TzdbFiles.Check and TzdbValidation: text of the code with ids of IANA zones, years, offsets and a validated version; never bytes of the file."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogTooLate",
            "version",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbStartup.LogTooLate",
            "versionInUse",
            "A version of the tzdb (2026f): validated against the pattern of IANA, or the one embedded in NodaTime; data of no person."),
        new(
            "Jornada.Infrastructure",
            "Jornada.Infrastructure.TimeZones.TzdbUpdateSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET or of the Azure SDK); the message, which may carry addresses of the account, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.MissingPunchDetectionSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Timesheets.IssueTimesheetsJob.LogFailed",
            "failure",
            "The CLR type name of the exception (a class name of .NET, EF Core or SqlClient) or a code of the closed catalog ErrorCodes; never the worker, the week or the content."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Timesheets.IssueTimesheetsSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Timesheets.TimesheetDeadlineJob.LogFailed",
            "failure",
            "The CLR type name of the exception (a class name of .NET, EF Core, SqlClient or Integrity) or a code of the closed catalog ErrorCodes; never the worker, the week or the version."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Timesheets.TimesheetDeadlineSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportCommitJob.LogAbandoned",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core or of the code); the message, which may carry the name of the server, is not logged (BLK-F1-009 part 9g-3a)."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.TakeImportCommitTurnHandler.LogRetriesExhaustedHaltedAs",
            "reason",
            "The HaltReason really written when retakes exhausted halt at the frontier of the failure for a block of policy or of authority (ApplyNotAvailable, DpaNotAccepted, AuthorNotAllowed) or for counts that do not square (EffectsNotReconciled), a constant of the closed list ImportHaltReasons; never a job, a file or a row (BLK-F1-009 part 9g-3b-2b-2, MINOR 5073452139 and owner technical review 8149211257 on #574)."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportCommitJob.LogHalted",
            "reason",
            "A reason of the closed list ImportHaltReasons (RetriesExhausted, KeyConflict, ApplyNotAvailable, FileNotVerified, AuthorNotAllowed, DpaNotAccepted, RowsNotValid, NoRowApplied, EffectsNotReconciled), a constant of the code; never a job, a file or a row (BLK-F1-009 parts 9g-3a and 9g-3b-1)."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportCommitJob.LogFailed",
            "reason",
            "The FailureCode of a definitive failure of the confirmation: RowsNotValid or NoRowApplied (P-10), or ImportFileMissing or ImportFileChanged for a demonstrated failure of the file (P-11), a constant of the code; never a job, a file or a row (BLK-F1-009 part 9g-3b-2b-2). The retakes exhausted log 3929 without a reason."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportMaintenanceJob.LogFailed",
            "failure",
            "The CLR type name of the exception (a class name of .NET, EF Core or SqlClient) or a code of an Error of the code (ImportTurnLockNotGranted); never a job, a file or a row (BLK-F1-009 part 9f-2c-1)."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportMaintenanceSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportValidationJob.LogAbandoned",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core, of Azure.Storage or of the code); the message, which may carry the name of the server or of a blob, is not logged (BLK-F1-009 part 9f-2b)."),
        new(
            "Jornada.Modules.Organization",
            "Jornada.Modules.Organization.Importing.ImportValidationJob.LogFailed",
            "code",
            "The code of an ImportFileProblem, from the closed set the code writes (ImportFileMissing, ImportFileChanged, ImportFileTooLarge, ImportKindNotSupported and the codes of EmployeeImportReader); never a value of the file, whose message is not logged (BLK-F1-009 part 9f-2b)."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.GenerateExportJob.LogCannotGenerate",
            "errorCode",
            "A code of the closed catalog ExportGenerationErrors (ExportTemplateNotFound, ExportFiltersUnreadable…) written by the code, not text typed by a user; the export and its workers are not logged."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.GenerateExportJob.LogEvidenceDoesNotVerify",
            "day",
            "A UTC day as LocalDatePattern.Iso writes it (yyyy-MM-dd), or null, from the EvidenceIntegrityException of Integrity: the day of an anchor or of the evidence of the tenant, of no person (the worker of the finding is never logged, and the seq is an integer)."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.GenerateExportJob.LogFailed",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core, of Azure.Storage or of the code); the message, which may carry the name of the server or of a blob, is not logged."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.GenerateExportJob.LogNotDeleted",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core, of Azure.Storage or of the code); the message, which may carry the name of the server or of a blob, is not logged."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.GenerateExportJob.LogNotKnown",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of EF Core); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.GenerateExportJob.LogRetried",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core, of Azure.Storage or of the code); the message, which may carry the name of the server or of a blob, is not logged."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.DailyFacts.DailyFactReconciliationSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Reporting",
            "Jornada.Modules.Reporting.Exports.ExpiredExportsSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Requests",
            "Jornada.Modules.Requests.Approvals.SeedApprovalRoutesSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.MissingPunchEscalator.LogFailed",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core or of the code); the message, which may carry values of the date or the name of the server, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.MissingPunchEscalator.LogRejected",
            "errorCode",
            "A code of the closed catalog of errors (ErrorCodes) of the rejected revalidation or escalation, not text typed by a user; the worker, the date and the occurrence are not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.RecalculateWorkdaysJob.LogFailed",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core or of the code); the message, which may carry values of the date or the name of the server, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.RecalculateWorkdaysJob.LogNotReleased",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient, of EF Core or of the code); the message, which may carry values of the date or the name of the server, is not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.RecalculateWorkdaysJob.LogRejected",
            "errorCode",
            "A code of the closed catalog of errors (ErrorCodes) of the rejected recalculation, not text typed by a user; the worker and the date are not logged."),
        new(
            "Jornada.Modules.Attendance",
            "Jornada.Modules.Attendance.Workdays.WorkdayRecalcRequests.LogNotEnqueued",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.AnchorDailyRootsJob.LogMismatch",
            "anchorDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the anchor of a tenant for a day, of no person."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.AnchorDailyRootsJob.LogBehind",
            "nextDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the next day to anchor, of no person."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.AnchorDailyRootsSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.VerifyIntegrityJob.LogMismatch",
            "anchorDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the anchor of a tenant for a day, of no person (the worker and the seq go only in the event)."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.VerifyIntegrityJob.LogBehind",
            "nextDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the next day to verify, of no person."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.VerifyIntegrityJob.LogUnverified",
            "date",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the day of an entry of a chain, of no person (the worker and the seq are not logged)."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.VerifyIntegritySchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.PlatformAnchorJob.LogWritten",
            "platformDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the root of the platform for a day, of no tenant and no person (the counts are of tenants, never their ids)."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.PlatformAnchorJob.LogMismatch",
            "platformDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the root of the platform for a day, of no tenant and no person."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.PlatformAnchorJob.LogBehind",
            "nextDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the next day of the root of the platform, of no tenant and no person."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.PlatformAnchorJob.LogUnexpectedAnchor",
            "platformDate",
            "A UTC day as AnchorDocumentV1.FormatDate writes it (yyyy-MM-dd), computed by the job; the day of an anchor.json that is not canonical, whose tenant is not logged."),
        new(
            "Jornada.Modules.Integrity",
            "Jornada.Modules.Integrity.Anchors.PlatformAnchorSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Email.AcsEmailSender.LogNoToken",
            "exceptionType",
            "The CLR type name of the exception (a class name of Azure.Identity or of .NET); the message, which may carry the endpoint of the managed identity or the id of its client, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Email.AcsEmailSender.LogUnknown",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET or of Azure.Core); the message, which may carry the endpoint of ACS, is not logged, and the e-mail, its address and its text are never logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Email.EmailDeliveryJob.LogSenderThrew",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of Azure.Core or of the sender); the message, which may carry the address of the recipient, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Email.EmailNotificationRequests.LogSenderThrew",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of Azure.Core or of the sender); the message, which may carry the address of the worker, is not logged, and neither is the code."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Email.EmailDeliveryJob.LogNotReleased",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of EF Core); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Email.EmailDeliverySchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.MissingPunchNoticeReconciliationJob.LogFailed",
            "errorCode",
            "The code the job records as LastErrorCode: the CLR type name of the exception, letters and digits only (ErrorCode); the message, which may carry the name of the server or a value, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.MissingPunchNoticeReconciliationJob.LogFailureNotRecorded",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of EF Core); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.MissingPunchNoticeReconciliationSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.EscalationNoticeAlerts.LogUnroutable",
            "tenant",
            "The id of the tenant, an opaque UUID that 05 §16 and RN-025 allow in the minimized alert of a notice without a recipient (\"solo el tenant\"); never the worker, the manager or the occurrence."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.EscalationNoticeAlerts.LogReconciliationFailed",
            "tenant",
            "The id of the tenant, an opaque UUID that 05 §16 allows in a minimized alert (\"solo el tenant\"), as in LogUnroutable; never the worker, the manager or the occurrence."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.EscalationNoticeAlerts.LogReconciliationFailed",
            "errorCode",
            "The code of the first delivery that failed: the CLR type name of its exception, letters and digits only (MissingPunchNoticeReconciliationJob.ErrorCode); the message, which may carry the name of the server or a value, is not logged."),
        new(
            "Jornada.Modules.Notifications",
            "Jornada.Modules.Notifications.Escalation.EscalationNoticeAlerts.LogUnroutable",
            "reference",
            "The opaque reference of the notice (EscalationNoticeReference: 24 hexadecimal digits of a SHA-256 of the tenant, the occurrence and the channel), which names no person and cannot be turned back into the occurrence (RN-025: \"una referencia opaca\")."),
        new(
            "Jornada.Modules.Platform",
            "Jornada.Modules.Platform.Anonymizers.AnonymizerNetworksJob.LogRejected",
            "reason",
            "Why the public file of ip2asn was rejected: a text of the code (Ip2AsnFile, BoundedReadStream, the job) with a line number and the limits, or the message of .NET for a gzip that is not one; never a value of the file, and the file has no data of a person."),
        new(
            "Jornada.Modules.Platform",
            "Jornada.Modules.Platform.Anonymizers.AnonymizerNetworksSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Platform",
            "Jornada.Modules.Platform.Geography.MunicipalitiesJob.LogRejected",
            "reason",
            "Why the file of the municipalities of INEGI was rejected: a text of the code (MunicipalityFile, BoundedReadStream, MunicipalityLoadReader, the job) with a line number, the limits, an error number of SQL Server or the code of a municipality (public geography), or the message of .NET for a gzip that is not one; never a coordinate, and the file has no data of a person."),
        new(
            "Jornada.Modules.Platform",
            "Jornada.Modules.Platform.Geography.MunicipalitiesSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
        new(
            "Jornada.Modules.Platform",
            "Jornada.Modules.Platform.Tenants.ProvisionTenantsSchedule.LogNotRegistered",
            "exceptionType",
            "The CLR type name of the exception (a class name of .NET, of SqlClient or of Hangfire); the message, which may carry the name of the server, is not logged."),
    ];
}

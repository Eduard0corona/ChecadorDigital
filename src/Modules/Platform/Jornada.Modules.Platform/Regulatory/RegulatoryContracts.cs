using System.Text.Json;

namespace Jornada.Modules.Platform.Regulatory;

// The bodies of API-Platform (regulatory catalogue, BLK-F1-001) and of GET /legal-parameters (API-Admin-Policies). Dates are ISO dates (yyyy-MM-dd), instants
// RFC 3339 in UTC; a validity is half-open [validFrom, validTo) (RN-222). The members of a request are nullable because System.Text.Json does not enforce
// the annotations: the validator says what is missing.

/// <summary>A new version of the catalogue: its parameters (01 §5) and its days of mandatory rest (art. 74), created as a draft.</summary>
/// <param name="Code">Unique code (<c>LFT-2027-01</c>, <c>STPS-2027-01</c>): capital letters, digits and hyphens.</param>
/// <param name="Description">What the version is.</param>
/// <param name="SourceRef">The legal source (DOF, article): the note of RF-PLT-008.</param>
/// <param name="Parameters">Its rows; may be empty if it only publishes days.</param>
/// <param name="Holidays">Its days of mandatory rest; may be empty.</param>
internal sealed record RegulatoryParameterSetDraft(
    string? Code, string? Description, string? SourceRef, IReadOnlyList<RegulatoryParameterDraft>? Parameters, IReadOnlyList<StatutoryHolidayDraft>? Holidays);

/// <summary>A row of the catalogue in the format of 01 §5.</summary>
/// <param name="Key">The key (<c>weekly_max_ordinary_hours</c>): lower case, digits, <c>_</c> and <c>.</c>.</param>
/// <param name="Value">The value: any JSON (a number, null, a string, an object).</param>
/// <param name="ValidFrom">The first day of the version.</param>
/// <param name="ValidTo">The first day after the version; absent while it is open.</param>
/// <param name="Level"><c>F</c>, <c>M</c>, <c>S</c> or <c>I</c>.</param>
/// <param name="ImprovementDirection"><c>Lower</c>, <c>Higher</c> or <c>None</c>; absent when the key has none.</param>
/// <param name="LegalBasis">The article or instrument (<c>LFT 59; T2</c>).</param>
/// <param name="SourceRef">The source of the value.</param>
internal sealed record RegulatoryParameterDraft(
    string? Key, JsonElement Value, string? ValidFrom, string? ValidTo, string? Level, string? ImprovementDirection, string? LegalBasis, string? SourceRef);

/// <summary>A day of mandatory rest (RN-048): national, or the local election of a state.</summary>
/// <param name="Date">The date.</param>
/// <param name="Key">Its rule (<c>holiday.election</c>…).</param>
/// <param name="StateCode">The INEGI code of the state (<c>01</c>…<c>32</c>) for a local election; absent when national.</param>
/// <param name="IsElection">Whether it is an election day.</param>
/// <param name="LegalBasis">Its basis (<c>LFT 74 fr. IX</c>).</param>
internal sealed record StatutoryHolidayDraft(string? Date, string? Key, string? StateCode, bool IsElection, string? LegalBasis);

/// <summary>A version of the catalogue and where it is in the two approvals.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Code">Its code.</param>
/// <param name="Description">What it is.</param>
/// <param name="SourceRef">Its legal source.</param>
/// <param name="Status"><c>Draft</c>, <c>PendingSecondApproval</c>, <c>Published</c> or <c>Withdrawn</c>.</param>
/// <param name="CreatedByUserId">Who created it, who never approves it (UX-121); null in the sets of the seeds of the normative package.</param>
/// <param name="FirstApprovedByUserId">The first approver.</param>
/// <param name="SecondApprovedByUserId">The second approver, another person.</param>
/// <param name="PublishedAt">When it was published.</param>
/// <param name="ParameterCount">How many rows it has.</param>
/// <param name="HolidayCount">How many days it has.</param>
internal sealed record RegulatoryParameterSetSummary(
    Guid Id, string Code, string Description, string SourceRef, string Status, Guid? CreatedByUserId, Guid? FirstApprovedByUserId, Guid? SecondApprovedByUserId, string? PublishedAt,
    int ParameterCount, int HolidayCount);

/// <summary>The versions of the catalogue, by code.</summary>
/// <param name="Items">The versions.</param>
internal sealed record RegulatoryParameterSetPage(IReadOnlyList<RegulatoryParameterSetSummary> Items);

/// <summary>A version of the catalogue with its rows and days.</summary>
/// <param name="Set">The version.</param>
/// <param name="Parameters">Its rows, by key and validity.</param>
/// <param name="Holidays">Its days, by date.</param>
internal sealed record RegulatoryParameterSetDetail(RegulatoryParameterSetSummary Set, IReadOnlyList<RegulatoryParameterView> Parameters, IReadOnlyList<StatutoryHolidayView> Holidays);

/// <summary>A row of a version of the catalogue.</summary>
/// <param name="Id">Its id (a result keeps it, RN-222).</param>
/// <param name="Key">The key.</param>
/// <param name="Value">The value.</param>
/// <param name="ValidFrom">The first day.</param>
/// <param name="ValidTo">The first day after it.</param>
/// <param name="Level">The level.</param>
/// <param name="ImprovementDirection">The direction of improvement.</param>
/// <param name="LegalBasis">The basis.</param>
/// <param name="SourceRef">The source.</param>
internal sealed record RegulatoryParameterView(
    Guid Id, string Key, JsonElement Value, string ValidFrom, string? ValidTo, string Level, string? ImprovementDirection, string LegalBasis, string SourceRef);

/// <summary>A day of mandatory rest.</summary>
/// <param name="Date">The date.</param>
/// <param name="Key">Its rule.</param>
/// <param name="StateCode">The state of a local election.</param>
/// <param name="IsElection">Whether it is an election day.</param>
/// <param name="LegalBasis">Its basis.</param>
internal sealed record StatutoryHolidayView(string Date, string Key, string? StateCode, bool IsElection, string LegalBasis);

/// <summary>The days of mandatory rest in force in a year (of each year, key and state, those of the version published last).</summary>
/// <param name="Year">The year.</param>
/// <param name="Items">The days, by date.</param>
internal sealed record StatutoryHolidayPage(int Year, IReadOnlyList<StatutoryHolidayView> Items);

/// <summary>A legal parameter in force on a date, for a tenant (read only, RF-PLT-008, RN-221).</summary>
/// <param name="ParameterId">The id of the version.</param>
/// <param name="Key">The key.</param>
/// <param name="Value">The value.</param>
/// <param name="ValidFrom">The first day of the version.</param>
/// <param name="ValidTo">The first day after it.</param>
/// <param name="Level"><c>F</c>, <c>M</c>, <c>S</c> or <c>I</c>: what the tenant may do with it.</param>
/// <param name="ImprovementDirection">Which values favor the worker.</param>
/// <param name="LegalBasis">The basis.</param>
/// <param name="ParameterSetCode">The version of the catalogue it comes from.</param>
internal sealed record LegalParameterView(
    Guid ParameterId, string Key, JsonElement Value, string ValidFrom, string? ValidTo, string Level, string ImprovementDirection, string LegalBasis, string ParameterSetCode);

/// <summary>The legal parameters in force on a date.</summary>
/// <param name="Date">The date.</param>
/// <param name="Items">The parameters, by key.</param>
internal sealed record LegalParameterPage(string Date, IReadOnlyList<LegalParameterView> Items);

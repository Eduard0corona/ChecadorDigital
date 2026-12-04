namespace Jornada.Modules.FxR7Violator.Contracts.IntegrationEvents;

/// <summary>
/// Violates rule 7: types of this project that borrow the names of NodaTime's <c>LocalDate</c> and <c>Instant</c>, each with personal data inside, and
/// a real NodaTime type outside the list (<c>LocalDateTime</c>). Only the real <c>LocalDate</c> and <c>Instant</c> of NodaTime are allowed (the clean
/// fixture carries them). Internal like the borrowed types; the rule reads every type of the namespace.
/// </summary>
/// <param name="EmployeeId">An identifier: allowed.</param>
/// <param name="Birthday">A borrowed <c>NodaTime.LocalDate</c> with a CURP: not allowed.</param>
/// <param name="SeenAt">A borrowed <c>NodaTime.Instant</c> with a name: not allowed.</param>
/// <param name="ClockedAt">A real <c>NodaTime.LocalDateTime</c>: not in the list.</param>
#pragma warning disable CS0436 // The borrowed types of Borrowed/ win over NodaTime's on purpose, here only.
internal sealed record FxBirthdayRecordedV1(Guid EmployeeId, global::NodaTime.LocalDate Birthday, global::NodaTime.Instant SeenAt, global::NodaTime.LocalDateTime ClockedAt);
#pragma warning restore CS0436

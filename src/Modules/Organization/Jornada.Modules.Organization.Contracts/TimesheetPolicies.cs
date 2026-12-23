namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The values of the three keys of the weekly summary of a worker (03 §12.3, RN-169, D21, D37; BLK-F1-028 part 28d-1), each one by the hierarchy of RN-220
/// for the worker on a date, or the default of 03 §12.3 (<see cref="IOrganizationQueries.GetTimesheetPoliciesAsync"/>). Values of the company, never
/// personal data.
/// </summary>
/// <param name="WeeklySummaryEnabled"><c>Correction.weekly_summary_enabled</c> (D21; true by default).</param>
/// <param name="SummaryDelayHours"><c>Correction.summary_delay_hours</c> (RN-169, D37; 24 by default, 0 to 24): how long after the close it is issued.</param>
/// <param name="SummaryResponseDays"><c>Correction.summary_response_days</c> (RN-169, D37; 5 natural days by default, 5 or more).</param>
/// <param name="GenerationWindowHours">
/// The most hours the catalogue lets <c>summary_delay_hours</c> take (D37: "dentro de las 24 h posteriores al cierre"): the window TST-084 measures a
/// generation against. Not a key of the company: the catalogue has none for it (<c>PREGUNTA ABIERTA</c> PA-028-1 of BLK-F1-028).
/// </param>
public sealed record TimesheetPolicies(bool WeeklySummaryEnabled, int SummaryDelayHours, int SummaryResponseDays, int GenerationWindowHours);

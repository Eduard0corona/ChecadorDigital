using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>
/// How many business days each deadline of an ARCO request has (D56: forward in ≤ 3, preventive alert on business day 15, determination in 20,
/// execution in 15 more). Arguments, never constants of this core (invariant 7): whoever builds them reads the regulatory catalogue.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 01 §5 has no key for these numbers yet (note of BLK-F1-033 §5, question 1, and the change proposed in §6:
/// <c>arco_response_business_days</c>, <c>arco_effect_business_days</c>, <c>arco_processor_forward_business_days</c>,
/// <c>arco_preventive_alert_business_day</c>). Until that documentation PR, no production code builds this record: the only instance with the values of D56
/// lives in the tests, as test data. The extension is one and as long as the original term (art. 31 in the numbering of 08: "por un periodo igual"), so it
/// has no number of its own; how many extensions there are is not a number either, it is the machine of 06 (<see cref="ArcoMachine"/>).
/// </remarks>
internal sealed record ArcoTerms
{
    /// <summary>The terms, checked: every one at least 1 business day, the alert before the end of the term to answer and the forward within it.</summary>
    /// <param name="forwardBusinessDays">Business days for Jornada, as processor, to forward a request to the employer (D56: 3).</param>
    /// <param name="preventiveAlertBusinessDay">The business day of the term to answer that raises the preventive alert (D56: 15).</param>
    /// <param name="responseBusinessDays">Business days to communicate the determination (D56, PRV-018: 20).</param>
    /// <param name="effectBusinessDays">Business days to execute it once communicated (D56, PRV-018: 15).</param>
    /// <exception cref="ArgumentOutOfRangeException">A term below 1, an alert that is not before the end of the term, or a forward that does not fit in it.</exception>
    public ArcoTerms(int forwardBusinessDays, int preventiveAlertBusinessDay, int responseBusinessDays, int effectBusinessDays)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(forwardBusinessDays, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(preventiveAlertBusinessDay, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(responseBusinessDays, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(effectBusinessDays, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(preventiveAlertBusinessDay, responseBusinessDays);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(forwardBusinessDays, responseBusinessDays);
        ForwardBusinessDays = forwardBusinessDays;
        PreventiveAlertBusinessDay = preventiveAlertBusinessDay;
        ResponseBusinessDays = responseBusinessDays;
        EffectBusinessDays = effectBusinessDays;
    }

    /// <summary>Business days for Jornada, as processor, to forward a request to the employer.</summary>
    public int ForwardBusinessDays { get; }

    /// <summary>The business day of each term to answer that raises the preventive alert.</summary>
    public int PreventiveAlertBusinessDay { get; }

    /// <summary>Business days to communicate the determination; an extension adds as many.</summary>
    public int ResponseBusinessDays { get; }

    /// <summary>Business days to execute the determination once communicated.</summary>
    public int EffectBusinessDays { get; }
}

/// <summary>What the deadlines of a request are counted with: the business days, the zone of the tenant and the terms.</summary>
/// <param name="Calendar">The business days of the years the request spans (its receipt and the next one).</param>
/// <param name="Zone">The IANA zone of the tenant (<c>OperatingTenant.DefaultTimeZone</c>): the dates of the acts are its dates.</param>
/// <param name="Terms">How many business days each deadline has.</param>
internal sealed record ArcoDeadlineContext(BusinessCalendar Calendar, DateTimeZone Zone, ArcoTerms Terms);

/// <summary>The deadlines of a request, as dates in the zone of the tenant, each the last day it may be met (inclusive).</summary>
/// <param name="ReceivedOn">The date of receipt; it never counts (day 1 is the first business day after it).</param>
/// <param name="ForwardDue">The last day for Jornada to forward it to the employer; null when it does not need a forward.</param>
/// <param name="PreventiveAlertOn">The day the preventive alert of the term to answer in force starts.</param>
/// <param name="ResponseDue">The last day to communicate the determination; after it, the request is overdue.</param>
/// <param name="EffectDue">The last day to execute the determination; null until it is communicated.</param>
internal sealed record ArcoDeadlines(
    LocalDate ReceivedOn,
    LocalDate? ForwardDue,
    LocalDate PreventiveAlertOn,
    LocalDate ResponseDue,
    LocalDate? EffectDue = null);

/// <summary>What a request needs on a day (<see cref="ArcoTimers.AlertsOn"/>): what <c>ArcoDeadlineJob</c> notifies (N-32) and the inbox shows.</summary>
[Flags]
internal enum ArcoAlerts
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Jornada received it for an employer and the day to forward it passed without the forward (PRV-021).</summary>
    ForwardOverdue = 1,

    /// <summary>From the preventive alert day to the last day to answer, without an answer (D56: business day 15; PRV-018).</summary>
    PreventiveAlert = 2,

    /// <summary>The last day to answer passed without an answer (PRV-018: "vencida en el tablero").</summary>
    ResponseOverdue = 4,

    /// <summary>The last day to execute the answer passed and it is not marked effected.</summary>
    EffectOverdue = 8,
}

/// <summary>
/// The deadlines of D56 and PRV-018 over the business days of 33a-1 (<see cref="BusinessCalendar"/>): forward, preventive alert, determination, its one
/// extension and the execution. Pure: the terms, the calendar and the zone are arguments, and "today" is a date the caller gives.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> every term counts from a date that never counts (note §4, <c>SUPUESTO</c> 2): the forward and the term to answer from the date of receipt,
/// also for a request Jornada received (the forward is an internal commitment that neither restarts nor extends the legal term, D56); the execution from the
/// date of the determination.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the extension adds a term as long as the original one, counted from the end of the original one (art. 31 in the numbering of 08, "por un
/// periodo igual"), which is the business day 2×20 counted from the receipt; and its preventive alert is its own business day 15, counted from the end of the
/// original term. It is never automatic: only <see cref="ArcoRequests.Extend"/>, an act of the responsible, calls <see cref="Extend"/>. 06 and 08 give one
/// extension, of the term to answer; the law of the numbering of 08 lets each of the two terms be extended once (note §8, <c>PREGUNTA ABIERTA</c>), and this
/// core extends only the first one, which keeps the term of the execution shorter.
/// </para>
/// </remarks>
internal static class ArcoTimers
{
    /// <summary>The deadlines of a request received on <paramref name="receivedOn"/>.</summary>
    /// <param name="receivedOn">The date of receipt in the zone of the tenant.</param>
    /// <param name="needsForward">Whether Jornada received it for an employer.</param>
    /// <param name="terms">The terms.</param>
    /// <param name="calendar">The business days.</param>
    /// <exception cref="InvalidOperationException">A deadline falls in a year the calendar does not know.</exception>
    public static ArcoDeadlines Start(LocalDate receivedOn, bool needsForward, ArcoTerms terms, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(calendar);
        return new ArcoDeadlines(
            receivedOn,
            needsForward ? calendar.BusinessDayAfter(receivedOn, terms.ForwardBusinessDays) : null,
            calendar.BusinessDayAfter(receivedOn, terms.PreventiveAlertBusinessDay),
            calendar.BusinessDayAfter(receivedOn, terms.ResponseBusinessDays));
    }

    /// <summary>The deadlines once the term to answer is extended: a new term as long as the original one, with its own preventive alert.</summary>
    /// <param name="deadlines">The deadlines in force, not extended yet.</param>
    /// <param name="terms">The terms.</param>
    /// <param name="calendar">The business days.</param>
    /// <exception cref="InvalidOperationException">A deadline falls in a year the calendar does not know.</exception>
    public static ArcoDeadlines Extend(ArcoDeadlines deadlines, ArcoTerms terms, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(deadlines);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(calendar);
        return deadlines with
        {
            PreventiveAlertOn = calendar.BusinessDayAfter(deadlines.ResponseDue, terms.PreventiveAlertBusinessDay),
            ResponseDue = calendar.BusinessDayAfter(deadlines.ResponseDue, terms.ResponseBusinessDays),
        };
    }

    /// <summary>The deadlines once the determination is communicated on <paramref name="determinedOn"/>: the term to execute it.</summary>
    /// <param name="deadlines">The deadlines in force.</param>
    /// <param name="determinedOn">The date of the answer in the zone of the tenant.</param>
    /// <param name="terms">The terms.</param>
    /// <param name="calendar">The business days.</param>
    /// <exception cref="InvalidOperationException">The deadline falls in a year the calendar does not know.</exception>
    public static ArcoDeadlines Determine(ArcoDeadlines deadlines, LocalDate determinedOn, ArcoTerms terms, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(deadlines);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(calendar);
        return deadlines with { EffectDue = calendar.BusinessDayAfter(determinedOn, terms.EffectBusinessDays) };
    }

    /// <summary>
    /// What <paramref name="request"/> needs on <paramref name="today"/>: a forward overdue, the preventive alert, the answer overdue or the execution overdue.
    /// None of them moves the request (D56): the job notifies and the inbox shows.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="today">The date of today in the zone of the tenant.</param>
    public static ArcoAlerts AlertsOn(ArcoRequest request, LocalDate today)
    {
        ArgumentNullException.ThrowIfNull(request);
        var deadlines = request.Deadlines;
        var alerts = ArcoAlerts.None;
        if (ArcoMachine.AwaitsDetermination(request.Status))
        {
            if (request.NeedsForward && request.ForwardedAt is null && deadlines.ForwardDue is { } forwardDue && today > forwardDue)
            {
                alerts |= ArcoAlerts.ForwardOverdue;
            }

            if (today > deadlines.ResponseDue)
            {
                alerts |= ArcoAlerts.ResponseOverdue;
            }
            else if (today >= deadlines.PreventiveAlertOn)
            {
                alerts |= ArcoAlerts.PreventiveAlert;
            }
        }

        if (request.Status == ArcoRequestStatus.Answered && deadlines.EffectDue is { } effectDue && today > effectDue)
        {
            alerts |= ArcoAlerts.EffectOverdue;
        }

        return alerts;
    }
}

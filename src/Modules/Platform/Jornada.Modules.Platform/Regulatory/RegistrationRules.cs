using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;
using static Jornada.Modules.Platform.Contracts.Regulatory.LegalParameterKeys;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>
/// RN-240–243 over the catalogue in force on the day asked (<see cref="IRegistrationRules"/>): the instrument of the STPS is data, so publishing its
/// version (with the two approvals of RF-PLT-008) changes these answers on its dates without deploying code (NRM-058 CA, CP-37).
/// </summary>
internal sealed class RegistrationRules(ILegalParameters catalog) : IRegistrationRules
{
    public async Task<RegistrationObligation> GetObligationAsync(EmployerRegistrationProfile employer, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employer);
        var version = await OptionalAsync(StpsRulesVersion, day, cancellationToken).ConfigureAwait(false);
        var mandatoryFrom = await RequiredAsync(RegistrationMandatoryFrom, day, cancellationToken).ConfigureAwait(false);
        var schedule = await OptionalAsync(RegistrationSizeBandSchedule, day, cancellationToken).ConfigureAwait(false);
        var grace = await OptionalAsync(RegistrationGracePeriodDays, day, cancellationToken).ConfigureAwait(false);
        var minFields = await RequiredAsync(RegistrationMinFields, day, cancellationToken).ConfigureAwait(false);

        var reference = version is null ? null : RegulatoryShapes.Text(version.Value);
        var obligation = RegistrationInstrument.Obligation(
            reference,
            RegistrationInstrument.Date(mandatoryFrom.Value)!.Value,
            schedule is null ? null : RegistrationInstrument.ParseSchedule(schedule.Value, out _),
            grace is null ? null : RegulatoryShapes.Int(grace.Value),
            employer,
            day);
        return new RegistrationObligation(
            obligation.MandatoryFrom,
            obligation.GraceEndsOn,
            obligation.Phase,
            obligation.SizeBand,
            reference,
            RegistrationInstrument.ParseMinFields(minFields.Value, out _)!,
            Ids(version, mandatoryFrom, schedule, grace, minFields));
    }

    public async Task<RegistrationSubjection> GetSubjectionAsync(
        EmployeeRegistrationProfile employee, IReadOnlyList<RegistrationExemptionRule> tenantExemptions, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(tenantExemptions);
        var exemptions = await OptionalAsync(RegistrationExemptions, day, cancellationToken).ConfigureAwait(false);
        var instrument = exemptions is null ? [] : RegistrationInstrument.ParseExemptions(exemptions.Value, out _)!;
        var subjection = RegistrationInstrument.Subjection(employee, [.. instrument, .. tenantExemptions], day);
        return new RegistrationSubjection(subjection.Exempt, subjection.Waived, subjection.Bases, Ids(exemptions));
    }

    private static Guid[] Ids(params LegalParameterValue?[] values) => [.. values.OfType<LegalParameterValue>().Select(static value => value.ParameterId)];

    private async Task<LegalParameterValue?> OptionalAsync(string key, LocalDate day, CancellationToken cancellationToken)
    {
        var value = await catalog.GetAsync(key, day, cancellationToken).ConfigureAwait(false);
        if (value is not null)
        {
            RegulatoryShapes.Require(value);
        }

        return value;
    }

    private async Task<LegalParameterValue> RequiredAsync(string key, LocalDate day, CancellationToken cancellationToken) =>
        await OptionalAsync(key, day, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The catalogue has no version of {key} in force on {day:uuuu-MM-dd}: the seed of 01 §5.3 always has one.");
}

/// <summary>RN-221 over the catalogue in force on the day of the value (<see cref="ILegalImprovements"/>).</summary>
internal sealed class LegalImprovements(ILegalParameters catalog) : ILegalImprovements
{
    public async Task<LegalImprovementCheck> CheckAsync(string key, JsonElement value, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        var legal = await catalog.GetAsync(key, day, cancellationToken).ConfigureAwait(false);
        return legal is null ? new LegalImprovementCheck(LegalImprovementOutcome.Accepted, null, null) : LegalImprovement.Check(legal, value);
    }
}

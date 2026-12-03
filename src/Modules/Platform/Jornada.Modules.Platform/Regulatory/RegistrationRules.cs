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
/// <remarks>
/// RN-243 treats the instrument as one version (its reference, table, grace and concepts): its keys are read from one snapshot of the catalogue
/// (<see cref="ILegalParameters.GetAllAsync"/>), never one read per key, which a refresh or a publication between two reads would mix into a combination
/// that was never in force together (MAJOR of #100; RN-222).
/// </remarks>
internal sealed class RegistrationRules(ILegalParameters catalog) : IRegistrationRules
{
    public async Task<RegistrationObligation> GetObligationAsync(EmployerRegistrationProfile employer, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employer);
        var inForce = await InForceAsync(day, cancellationToken).ConfigureAwait(false);
        var version = Optional(inForce, StpsRulesVersion);
        var mandatoryFrom = Required(inForce, RegistrationMandatoryFrom, day);
        var schedule = Optional(inForce, RegistrationSizeBandSchedule);
        var grace = Optional(inForce, RegistrationGracePeriodDays);
        var minFields = Required(inForce, RegistrationMinFields, day);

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
            obligation.CapturedSizeBandIgnored,
            reference,
            RegistrationInstrument.ParseMinFields(minFields.Value, out _)!,
            Ids(version, mandatoryFrom, schedule, grace, minFields));
    }

    public async Task<RegistrationSubjection> GetSubjectionAsync(
        EmployeeRegistrationProfile employee, IReadOnlyList<RegistrationExemptionRule> tenantExemptions, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(tenantExemptions);
        var exemptions = Optional(await InForceAsync(day, cancellationToken).ConfigureAwait(false), RegistrationExemptions);
        var instrument = exemptions is null ? [] : RegistrationInstrument.ParseExemptions(exemptions.Value, out _)!;
        var subjection = RegistrationInstrument.Subjection(employee, [.. instrument, .. tenantExemptions], day);
        return new RegistrationSubjection(subjection.Exempt, subjection.Waived, subjection.Bases, Ids(exemptions));
    }

    private static Guid[] Ids(params LegalParameterValue?[] values) => [.. values.OfType<LegalParameterValue>().Select(static value => value.ParameterId)];

    private static LegalParameterValue? Optional(IReadOnlyDictionary<string, LegalParameterValue> inForce, string key)
    {
        var value = inForce.GetValueOrDefault(key);
        if (value is not null)
        {
            RegulatoryShapes.Require(value);
        }

        return value;
    }

    private static LegalParameterValue Required(IReadOnlyDictionary<string, LegalParameterValue> inForce, string key, LocalDate day) =>
        Optional(inForce, key)
            ?? throw new InvalidOperationException($"The catalogue has no version of {key} in force on {day:uuuu-MM-dd}: the seed of 01 §5.3 always has one.");

    /// <summary>Every key in force on the day, from one snapshot of the catalogue.</summary>
    private async Task<IReadOnlyDictionary<string, LegalParameterValue>> InForceAsync(LocalDate day, CancellationToken cancellationToken) =>
        (await catalog.GetAllAsync(day, cancellationToken).ConfigureAwait(false)).ToDictionary(static value => value.Key, StringComparer.Ordinal);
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

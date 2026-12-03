using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.Modules.Platform.Contracts.Regulatory;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// The parts of the instrument of the STPS kept in the catalogue (01 §5.3, NRM-058) and the pure rules over them: the size bands and the enforceable date
/// of an employer (RN-240), the grace (RN-243) and the exemptions (RN-241).
/// </summary>
/// <remarks>
/// SUPUESTO: the instrument does not exist yet, so the shape of its values is ours until it is published (tipo B of 10 §6.4 if it does not fit):
/// <code>
/// registration_size_band_schedule = {
///   "sizeBands": [{"band":"micro","maxWorkers":10}, …, {"band":"large","maxWorkers":null}],
///   "schedule":  [{"sizeBands":["micro"], "scianPrefixes":null, "jurisdiction":null, "mandatoryFrom":"2028-01-01"}, …] }
/// registration_exemptions = [{"scope":"Position","value":"vigilante","kind":"Total","waives":[],
///                             "legalBasis":"…, art. 7, DOF 1-oct-2027","validFrom":"2028-01-01","validTo":null}, …]
/// </code>
/// The size bands go up by <c>maxWorkers</c> and the last one has none, so every employer has a band. A row of the schedule without a list matches every
/// band, sector or jurisdiction; <c>scianPrefixes</c> match the start of the code of the employer. The exemptions of the instrument reach a position or a
/// sector; the ones of a worker, a group, a site or an employer are the tenant's (<c>org.RegistrationExemption</c>).
/// </remarks>
internal static partial class RegistrationInstrument
{
    /// <summary>The concepts a record always has, the legal minimum of art. 132 fr. XXXIV (01 §5.3: <c>["start","end"]</c>).</summary>
    public static readonly IReadOnlyList<string> LegalMinFields = ["start", "end"];

    private static readonly LocalDatePattern IsoDate = LocalDatePattern.Iso;

    /// <summary>A size band of the instrument and the most workers it has (none for the largest).</summary>
    public sealed record SizeBand(string Band, int? MaxWorkers);

    /// <summary>A row of the schedule: the employers it matches and their enforceable date.</summary>
    public sealed record ScheduleRow(IReadOnlyList<string>? SizeBands, IReadOnlyList<string>? ScianPrefixes, LaborJurisdiction? Jurisdiction, LocalDate MandatoryFrom);

    /// <summary>The schedule of the instrument.</summary>
    public sealed record Schedule(IReadOnlyList<SizeBand> SizeBands, IReadOnlyList<ScheduleRow> Rows)
    {
        /// <summary>The band of an employer with <paramref name="activeWorkers"/> (RN-240: from the thresholds of the instrument).</summary>
        public string BandFor(int activeWorkers) =>
            SizeBands.First(band => band.MaxWorkers is not { } max || activeWorkers <= max).Band;

        /// <summary>RN-240: the earliest date of the rows that match the band, the sector and the jurisdiction; null when none matches.</summary>
        public LocalDate? MandatoryFrom(string band, string? scianCode, LaborJurisdiction jurisdiction)
        {
            var dates = Rows
                .Where(row => row.SizeBands is null || row.SizeBands.Contains(band, StringComparer.Ordinal))
                .Where(row => row.ScianPrefixes is null || (scianCode is not null && row.ScianPrefixes.Any(prefix => scianCode.StartsWith(prefix, StringComparison.Ordinal))))
                .Where(row => row.Jurisdiction is not { } required || required == jurisdiction)
                .Select(static row => row.MandatoryFrom)
                .ToList();
            return dates.Count == 0 ? null : dates.Min();
        }
    }

    /// <summary>
    /// RN-240 and RN-243: the enforceable date (the default without an instrument, or without a row that matches), the first day after the grace, the
    /// phase of <paramref name="day"/> and the band that counted. The band captured by HR wins only when the instrument in force declares it: one it does
    /// not declare (another spelling, or a band of an earlier version that the STPS renamed) would match no row and fall to the default in silence, so
    /// the band derives from the active workers instead and <c>CapturedSizeBandIgnored</c> says so, for HR to capture it again (MAJOR of #100).
    /// </summary>
    public static (LocalDate MandatoryFrom, LocalDate? GraceEndsOn, RegistrationPhase Phase, string? SizeBand, bool CapturedSizeBandIgnored) Obligation(
        string? stpsRulesVersion, LocalDate defaultMandatoryFrom, Schedule? schedule, int? graceDays, EmployerRegistrationProfile employer, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(employer);
        string? band = null;
        var ignored = false;
        var mandatoryFrom = defaultMandatoryFrom;
        if (stpsRulesVersion is not null && schedule is not null)
        {
            var captured = employer.CapturedSizeBand;
            var declared = captured is not null && schedule.SizeBands.Any(sizeBand => string.Equals(sizeBand.Band, captured, StringComparison.Ordinal));
            ignored = captured is not null && !declared;
            band = declared ? captured! : schedule.BandFor(employer.ActiveWorkers);
            mandatoryFrom = schedule.MandatoryFrom(band, employer.ScianCode, employer.Jurisdiction) ?? defaultMandatoryFrom;
        }

        LocalDate? graceEndsOn = graceDays is > 0 ? mandatoryFrom.PlusDays(graceDays.Value) : null;
        var phase = day < mandatoryFrom ? RegistrationPhase.NotYetMandatory
            : graceEndsOn is { } end && day < end ? RegistrationPhase.Grace
            : RegistrationPhase.Mandatory;
        return (mandatoryFrom, graceEndsOn, phase, band, ignored);
    }

    /// <summary>
    /// RN-241: the exemptions in force on <paramref name="day"/> that reach the worker. One without a legal basis never counts (it is rejected when it is
    /// saved; this is the second lock). A total one wins over the partial ones.
    /// </summary>
    public static (bool Exempt, IReadOnlyList<string> Waived, IReadOnlyList<string> Bases) Subjection(
        EmployeeRegistrationProfile employee, IEnumerable<RegistrationExemptionRule> exemptions, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(employee);
        var reaching = exemptions.Where(rule => rule.Problems().Count == 0 && rule.IsInForce(day) && Reaches(rule, employee)).ToList();
        var exempt = reaching.Any(static rule => rule.Kind == RegistrationExemptionKind.Total);
        IReadOnlyList<string> waived = exempt
            ? []
            : [.. reaching.SelectMany(static rule => rule.WaivedConcepts).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        IReadOnlyList<string> bases = [.. reaching.Where(rule => !exempt || rule.Kind == RegistrationExemptionKind.Total).Select(static rule => rule.LegalBasis!).Distinct(StringComparer.Ordinal)];
        return (exempt, waived, bases);
    }

    /// <summary>The schedule of <paramref name="json"/> (null for JSON <c>null</c>), or the reason it is not one.</summary>
    public static Schedule? ParseSchedule(JsonElement json, out string? problem)
    {
        problem = null;
        if (json.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("sizeBands", out var bandsJson) || bandsJson.ValueKind != JsonValueKind.Array
            || !json.TryGetProperty("schedule", out var rowsJson) || rowsJson.ValueKind != JsonValueKind.Array || json.EnumerateObject().Count() != 2)
        {
            problem = "El calendario lleva sizeBands (las bandas de tamaño) y schedule (las fechas por banda, sector y competencia).";
            return null;
        }

        List<SizeBand> bands = [];
        foreach (var bandJson in bandsJson.EnumerateArray())
        {
            if (bandJson.ValueKind != JsonValueKind.Object || Text(bandJson, "band") is not { } name || !BandPattern().IsMatch(name)
                || !bandJson.TryGetProperty("maxWorkers", out var maxJson) || (maxJson.ValueKind != JsonValueKind.Null && (!RegulatoryShapes.TryInt(maxJson, out var max) || max < 0)))
            {
                problem = "Cada banda lleva su nombre (minúsculas, como micro) y maxWorkers (un entero, o null en la más grande).";
                return null;
            }

            bands.Add(new SizeBand(name, maxJson.ValueKind == JsonValueKind.Null ? null : maxJson.GetInt32()));
        }

        var ascending = bands.Count > 0
            && bands.Take(bands.Count - 1).All(static band => band.MaxWorkers is not null)
            && bands[^1].MaxWorkers is null
            && bands.Zip(bands.Skip(1)).All(static pair => pair.Second.MaxWorkers is not { } next || next > pair.First.MaxWorkers);
        if (!ascending || bands.Select(static band => band.Band).Distinct(StringComparer.Ordinal).Count() != bands.Count)
        {
            problem = "Las bandas tienen nombres distintos, suben por maxWorkers y solo la última no tiene tope: toda razón social tiene banda.";
            return null;
        }

        List<ScheduleRow> rows = [];
        foreach (var rowJson in rowsJson.EnumerateArray())
        {
            if (Row(rowJson, bands) is not { } row)
            {
                problem = "Cada fila lleva sizeBands (bandas declaradas, o null), scianPrefixes (prefijos SCIAN de 2 a 6 dígitos, o null), jurisdiction (Federal, Local o null) y mandatoryFrom (fecha ISO).";
                return null;
            }

            rows.Add(row);
        }

        return new Schedule(bands, rows);
    }

    /// <summary>The exemptions of <paramref name="json"/> (none for JSON <c>null</c>), or the reason they are not; one without a legal basis is rejected.</summary>
    public static IReadOnlyList<RegistrationExemptionRule>? ParseExemptions(JsonElement json, out string? problem)
    {
        problem = null;
        if (json.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (json.ValueKind != JsonValueKind.Array)
        {
            problem = "Las exenciones son un arreglo, cada una con su fundamento.";
            return null;
        }

        List<RegistrationExemptionRule> rules = [];
        var index = 0;
        foreach (var item in json.EnumerateArray())
        {
            if (Exemption(item) is not { } rule)
            {
                problem = $"La exención {index} lleva scope (Position o Sector), value, kind (Total o Partial), waives, legalBasis, validFrom y validTo.";
                return null;
            }

            if (rule.Problems() is { Count: > 0 } problems)
            {
                problem = $"La exención {index}: {string.Join(' ', problems)}";
                return null;
            }

            rules.Add(rule);
            index++;
        }

        return rules;
    }

    /// <summary>The concepts of <paramref name="json"/>, or the reason they are not (RN-242: they always include the start and the end).</summary>
    public static IReadOnlyList<string>? ParseMinFields(JsonElement json, out string? problem)
    {
        problem = null;
        if (json.ValueKind != JsonValueKind.Array || json.EnumerateArray().Any(static item => item.ValueKind != JsonValueKind.String || !ConceptPattern().IsMatch(item.GetString()!)))
        {
            problem = "Los campos mínimos son un arreglo de conceptos (start, end, breaks…).";
            return null;
        }

        List<string> fields = [.. json.EnumerateArray().Select(static item => item.GetString()!)];
        if (fields.Distinct(StringComparer.Ordinal).Count() != fields.Count || !LegalMinFields.All(fields.Contains))
        {
            problem = "Los campos mínimos no se repiten e incluyen siempre start y end (el mínimo legal del art. 132 fr. XXXIV).";
            return null;
        }

        return fields;
    }

    /// <summary>The date of a JSON string (<c>"2027-01-01"</c>), or null.</summary>
    public static LocalDate? Date(JsonElement json) =>
        json.ValueKind == JsonValueKind.String && IsoDate.Parse(json.GetString()!) is { Success: true } result && result.Value.Year is >= 1970 and <= 9998
            ? result.Value
            : null;

    private static bool Reaches(RegistrationExemptionRule rule, EmployeeRegistrationProfile employee) => rule.Scope switch
    {
        RegistrationExemptionScope.Employee => rule.ScopeId == employee.EmployeeId,
        RegistrationExemptionScope.Employer => rule.ScopeId == employee.EmployerId,
        RegistrationExemptionScope.WorkSite => employee.WorkSiteId is { } site && rule.ScopeId == site,
        RegistrationExemptionScope.PolicyGroup => rule.ScopeId is { } group && employee.PolicyGroupIds.Contains(group),
        RegistrationExemptionScope.Position => employee.Position is { } position
            && string.Equals(position.Trim(), rule.ScopeValue!.Trim(), StringComparison.OrdinalIgnoreCase),
        RegistrationExemptionScope.Sector => employee.EmployerScianCode is { } code && code.StartsWith(rule.ScopeValue!, StringComparison.Ordinal),
        _ => false,
    };

    private static ScheduleRow? Row(JsonElement json, List<SizeBand> bands)
    {
        if (json.ValueKind != JsonValueKind.Object
            || !json.TryGetProperty("mandatoryFrom", out var fromJson) || Date(fromJson) is not { } from
            || json.EnumerateObject().Any(static property => property.Name is not ("sizeBands" or "scianPrefixes" or "jurisdiction" or "mandatoryFrom")))
        {
            return null;
        }

        var sizeBands = Strings(json, "sizeBands", name => bands.Any(band => band.Band == name), out var badBands);
        var prefixes = Strings(json, "scianPrefixes", static prefix => ScianPrefixPattern().IsMatch(prefix), out var badPrefixes);
        LaborJurisdiction? jurisdiction = null;
        if (json.TryGetProperty("jurisdiction", out var jurisdictionJson) && jurisdictionJson.ValueKind != JsonValueKind.Null)
        {
            jurisdiction = Text(json, "jurisdiction") switch
            {
                "Federal" => LaborJurisdiction.Federal,
                "Local" => LaborJurisdiction.Local,
                _ => null,
            };
            if (jurisdiction is null)
            {
                return null;
            }
        }

        return badBands || badPrefixes ? null : new ScheduleRow(sizeBands, prefixes, jurisdiction, from);
    }

    private static RegistrationExemptionRule? Exemption(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object
            || json.EnumerateObject().Any(static property => property.Name is not ("scope" or "value" or "kind" or "waives" or "legalBasis" or "validFrom" or "validTo"))
            || Text(json, "scope") is not ("Position" or "Sector") || Text(json, "kind") is not ("Total" or "Partial")
            || !json.TryGetProperty("validFrom", out var fromJson) || Date(fromJson) is not { } from)
        {
            return null;
        }

        LocalDate? to = null;
        if (json.TryGetProperty("validTo", out var toJson) && toJson.ValueKind != JsonValueKind.Null)
        {
            if (Date(toJson) is not { } end)
            {
                return null;
            }

            to = end;
        }

        var waives = Strings(json, "waives", static concept => ConceptPattern().IsMatch(concept), out var badWaives) ?? [];
        if (badWaives)
        {
            return null;
        }

        var scope = Text(json, "scope") == "Position" ? RegistrationExemptionScope.Position : RegistrationExemptionScope.Sector;
        var value = Text(json, "value");
        if (scope == RegistrationExemptionScope.Sector && (value is null || !ScianPrefixPattern().IsMatch(value)))
        {
            return null;
        }

        var kind = Text(json, "kind") == "Total" ? RegistrationExemptionKind.Total : RegistrationExemptionKind.Partial;
        return new RegistrationExemptionRule(scope, null, value, kind, waives, Text(json, "legalBasis"), from, to);
    }

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<string>? Strings(JsonElement json, string name, Func<string, bool> valid, out bool bad)
    {
        bad = false;
        if (!json.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String || !valid(item.GetString()!)))
        {
            bad = true;
            return null;
        }

        return [.. value.EnumerateArray().Select(static item => item.GetString()!)];
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex BandPattern();

    [GeneratedRegex("^[a-z][a-z_]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex ConceptPattern();

    [GeneratedRegex("^[0-9]{2,6}$", RegexOptions.CultureInvariant)]
    private static partial Regex ScianPrefixPattern();
}

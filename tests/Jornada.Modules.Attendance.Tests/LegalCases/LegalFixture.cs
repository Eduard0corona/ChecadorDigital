using System.Globalization;
using System.Text.RegularExpressions;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Tests.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using NodaTime.Text;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Jornada.Modules.Attendance.Tests.LegalCases;

/// <summary>A scenario of a legal case: the case itself or one of its variants, as the inputs of the engine and what 03 §15 expects of its workday.</summary>
/// <param name="Name">The name of the variant, or <see cref="LegalFixture.CaseName"/> for the case itself.</param>
/// <param name="Inputs">The punches, the days around them and an instant long after them, so the workday is closed.</param>
/// <param name="RuleSet">The values of the catalogue in 2027 with the policies of the case.</param>
/// <param name="Expect">What is expected, by key, as written in the fixture.</param>
internal sealed record LegalScenario(string Name, WorkdayInputs Inputs, WorkdayRuleSet RuleSet, IReadOnlyDictionary<string, YamlNode> Expect);

/// <summary>
/// A legal case of <c>tests/fixtures/legal/CP-xx.yaml</c> in the format of 11 §3.2, read strictly: a key the format does not have, a missing key or a
/// value that does not parse is an error, never a default, so a fixture cannot pass by saying something the runner does not read.
/// </summary>
/// <param name="Id">The id of the case in 03 §15 (<c>CP-01</c>).</param>
/// <param name="Title">The title of the case, as in 03 §15.</param>
/// <param name="Rules">The rules of the case, as in 03 §15.</param>
/// <param name="Docs">The version of the docs the fixture comes from (the variable <c>{{DOCS_TAG}}</c> until the owner creates the tag).</param>
/// <param name="Pending">The keys of what is expected that a block without merge computes, and that block.</param>
/// <param name="Scenarios">The case and its variants.</param>
internal sealed partial record LegalFixture(
    string Id, string Title, IReadOnlyList<string> Rules, string Docs, IReadOnlyDictionary<string, string> Pending, IReadOnlyList<LegalScenario> Scenarios)
{
    /// <summary>The name of the scenario of the case itself.</summary>
    public const string CaseName = "caso";

    /// <summary>
    /// The policies that the rules of other blocks read and the engine of BLK-F1-016 does not: a fixture may set them for those rules (the tolerance of
    /// 03 §15, for example), and the runner checks only that they are there.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> PoliciesOfOtherBlocks = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Attendance.grace_in_minutes"] = "BLK-F2-005",
        ["Attendance.grace_out_minutes"] = "BLK-F2-005",
    };

    private static readonly LocalDatePattern DatePattern = LocalDatePattern.Iso;
    private static readonly LocalTimePattern TimePattern = LocalTimePattern.CreateWithInvariantCulture("HH':'mm");
    private static readonly LocalDateTimePattern LocalPattern = LocalDateTimePattern.CreateWithInvariantCulture("uuuu-MM-dd'T'HH':'mm");
    private static readonly string[] Patchable = ["context", "schedule", "punches"];

    /// <summary>The fixture of a file.</summary>
    /// <exception cref="InvalidDataException">The file is not a fixture in the format of 11 §3.2.</exception>
    public static LegalFixture Load(string path) => Parse(File.ReadAllText(path), Path.GetFileName(path));

    /// <summary>The fixture of a text.</summary>
    /// <exception cref="InvalidDataException">The text is not a fixture in the format of 11 §3.2.</exception>
    public static LegalFixture Parse(string text, string name)
    {
        var root = Document(text, name);
        Keys(root, name, ["id", "title", "rules", "docs", "context", "punches", "expect"], ["schedule", "pending", "variants"]);
        var pending = root.Children.TryGetValue(new YamlScalarNode("pending"), out var pendingNode)
            ? Mapping(pendingNode, $"{name}: pending").Children.ToDictionary(
                static entry => Text(entry.Key, "pending"), entry => Text(entry.Value, $"{name}: pending"), StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

        var scenarios = new List<LegalScenario> { Scenario(CaseName, root, Child(root, "expect", name), name) };
        if (root.Children.TryGetValue(new YamlScalarNode("variants"), out var variants))
        {
            foreach (var node in Sequence(variants, $"{name}: variants"))
            {
                var variant = Mapping(node, $"{name}: variants");
                Keys(variant, $"{name}: variant", ["name", "patch", "expect"], []);
                var variantName = Text(Child(variant, "name", name), $"{name}: variant name");
                var where = $"{name} · {variantName}";
                if (variantName == CaseName || scenarios.Any(scenario => scenario.Name == variantName))
                {
                    throw new InvalidDataException($"{where}: the name of a variant is unique and is not '{CaseName}'.");
                }

                // Each variant patches its own copy of the case.
                var copy = Document(text, name);
                foreach (var (path, value) in Mapping(Child(variant, "patch", where), $"{where}: patch").Children)
                {
                    Patch(copy, Text(path, $"{where}: patch"), value, where);
                }

                scenarios.Add(Scenario(variantName, copy, Child(variant, "expect", where), where));
            }
        }

        return new LegalFixture(
            Text(Child(root, "id", name), $"{name}: id"),
            Text(Child(root, "title", name), $"{name}: title"),
            [.. Sequence(Child(root, "rules", name), $"{name}: rules").Select(rule => Text(rule, $"{name}: rules"))],
            Text(Child(root, "docs", name), $"{name}: docs"),
            pending,
            scenarios);
    }

    /// <summary>An integer of what is expected.</summary>
    public static int Int(YamlNode node, string where) =>
        int.TryParse(Text(node, where), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidDataException($"{where}: '{node}' is not a whole number of minutes.");

    /// <summary>A date (<c>uuuu-MM-dd</c>) of what is expected or of a day.</summary>
    public static LocalDate Date(YamlNode node, string where) =>
        DatePattern.Parse(Text(node, where)) is { Success: true } result ? result.Value : throw new InvalidDataException($"{where}: '{node}' is not a date.");

    /// <summary>A value of an enumeration, by its name only (a number is not a name).</summary>
    public static TEnum Enum<TEnum>(YamlNode node, string where)
        where TEnum : struct, Enum
    {
        var text = Text(node, where);
        return System.Enum.GetNames<TEnum>().Contains(text, StringComparer.Ordinal)
            ? System.Enum.Parse<TEnum>(text)
            : throw new InvalidDataException($"{where}: '{text}' is not one of {string.Join(", ", System.Enum.GetNames<TEnum>())}.");
    }

    private static YamlMappingNode Document(string text, string name)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException exception)
        {
            throw new InvalidDataException($"{name}: {exception.Message}", exception);
        }

        return stream.Documents.Count == 1 ? Mapping(stream.Documents[0].RootNode, name) : throw new InvalidDataException($"{name}: a fixture is one document.");
    }

    private static LegalScenario Scenario(string scenario, YamlMappingNode root, YamlNode expect, string where)
    {
        var context = Mapping(Child(root, "context", where), $"{where}: context");
        Keys(context, $"{where}: context", ["referenceTimeZone"], ["policies", "distributionAgreement"]);
        var zoneId = Text(Child(context, "referenceTimeZone", where), $"{where}: referenceTimeZone");
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(zoneId) ?? throw new InvalidDataException($"{where}: '{zoneId}' is not a zone of the tzdb.");
        if (context.Children.TryGetValue(new YamlScalarNode("distributionAgreement"), out var agreement))
        {
            // The agreement of distribution of art. 59 changes C_d (RN-080, BLK-F2-011), which the engine of BLK-F1-016 does not compute.
            _ = Bool(agreement, $"{where}: distributionAgreement");
        }

        var ruleSet = Calculations.RuleSet with { WorkedTime = Policies(context, where) };
        var shifts = root.Children.TryGetValue(new YamlScalarNode("schedule"), out var schedule)
            ? Sequence(schedule, $"{where}: schedule").Select(node => Shift(node, zone, where)).ToList()
            : [];
        if (shifts.GroupBy(static shift => shift.Date).Any(static group => group.Count() > 1))
        {
            throw new InvalidDataException($"{where}: the schedule has each date once.");
        }

        var byDate = shifts.ToDictionary(static shift => shift.Date);

        var punches = Sequence(Child(root, "punches", where), $"{where}: punches").Select((node, index) => Punch(node, index, zone, where)).ToList();
        if (punches.Count == 0)
        {
            throw new InvalidDataException($"{where}: a case has punches.");
        }

        // The days of the punches and of the shifts, with the day before and the day after; a date without a shift follows the week of 03 §15.
        var dates = shifts.Select(static shift => shift.Date).Concat(punches.Select(punch => punch.At.InZone(zone).Date)).ToArray();
        var days = new List<WorkdayDay>();
        for (var date = dates.Min().PlusDays(-1); date <= dates.Max().PlusDays(1); date = date.PlusDays(1))
        {
            days.Add(byDate.TryGetValue(date, out var shift)
                ? Calculations.Plain(date, zone, shift.Hours) with { PlannedBreaks = shift.Breaks }
                : Calculations.Plain(date, zone) with { Kind = KindOf(date) });
        }

        var asOf = punches.Max(static punch => punch.At) + Duration.FromDays(7);
        var expected = Mapping(expect, $"{where}: expect").Children.ToDictionary(
            static entry => Text(entry.Key, "expect"), static entry => entry.Value, StringComparer.Ordinal);
        return new LegalScenario(scenario, new WorkdayInputs(punches, days, asOf), ruleSet, expected);
    }

    private static DayKind KindOf(LocalDate date) => date.DayOfWeek switch
    {
        IsoDayOfWeek.Saturday => DayKind.NonWorkingDay,
        IsoDayOfWeek.Sunday => DayKind.RestDay,
        _ => DayKind.Workday,
    };

    private static WorkedTimeRules Policies(YamlMappingNode context, string where)
    {
        var rules = Calculations.RuleSet.WorkedTime;
        if (!context.Children.TryGetValue(new YamlScalarNode("policies"), out var policies))
        {
            return rules;
        }

        foreach (var (keyNode, value) in Mapping(policies, $"{where}: policies").Children)
        {
            var key = Text(keyNode, $"{where}: policies");
            rules = key switch
            {
                "Attendance.break_overrun_grace_minutes" => rules with { BreakOverrunGrace = Duration.FromMinutes(Int(value, $"{where}: {key}")) },
                "Attendance.early_arrival_counts" => rules with { EarlyArrivalCounts = Bool(value, $"{where}: {key}") },
                _ when PoliciesOfOtherBlocks.ContainsKey(key) => rules,
                _ => throw new InvalidDataException($"{where}: the runner does not know the policy '{key}'."),
            };
        }

        return rules;
    }

    private static (LocalDate Date, ScheduledHours Hours, IReadOnlyList<PlannedBreak> Breaks) Shift(YamlNode node, DateTimeZone zone, string where)
    {
        var shift = Mapping(node, $"{where}: schedule");
        Keys(shift, $"{where}: schedule", ["date", "start", "end"], ["breaks"]);
        var date = Date(Child(shift, "date", where), $"{where}: schedule date");
        var start = Time(Child(shift, "start", where), $"{where}: schedule start");
        var end = Time(Child(shift, "end", where), $"{where}: schedule end");

        // A time at or before the one it follows is of the next day: 22:00–05:00 ends the next day, and a break at 01:00 of it is of the next day too.
        var startAt = date.At(start);
        var segment = new Interval(InZone(startAt, zone), InZone((end > start ? date : date.PlusDays(1)).At(end), zone));
        var breaks = new List<PlannedBreak>();
        if (shift.Children.TryGetValue(new YamlScalarNode("breaks"), out var breakNodes))
        {
            foreach (var breakNode in Sequence(breakNodes, $"{where}: breaks"))
            {
                var planned = Mapping(breakNode, $"{where}: breaks");
                Keys(planned, $"{where}: break", ["start", "end", "countsAsWork"], ["type", "punchRequired"]);
                var from = Time(Child(planned, "start", where), $"{where}: break start");
                var to = Time(Child(planned, "end", where), $"{where}: break end");
                var fromAt = (from >= start ? date : date.PlusDays(1)).At(from);
                var window = new Interval(InZone(fromAt, zone), InZone((to > from ? fromAt.Date : fromAt.Date.PlusDays(1)).At(to), zone));
                if (window.Start < segment.Start || window.End > segment.End)
                {
                    throw new InvalidDataException($"{where}: a break is within its shift.");
                }

                breaks.Add(new PlannedBreak(
                    planned.Children.TryGetValue(new YamlScalarNode("type"), out var type) ? Enum<BreakKind>(type, $"{where}: break type") : BreakKind.Meal,
                    window,
                    window.Duration,
                    planned.Children.TryGetValue(new YamlScalarNode("punchRequired"), out var required) && Bool(required, $"{where}: punchRequired"),
                    Bool(Child(planned, "countsAsWork", where), $"{where}: countsAsWork")));
            }
        }

        // S_d (RN-003): the segment minus the breaks that do not count.
        var deducted = IntervalSet.Of(breaks.Where(static planned => !planned.IsComputable).Select(static planned => planned.Window));
        var effective = IntervalSet.Of([segment]).Except(deducted);
        return (date, new ScheduledHours([segment], deducted.Intervals, effective.Intervals, effective.Total, Continuous: false), breaks);
    }

    private static WorkdayPunch Punch(YamlNode node, int index, DateTimeZone zone, string where)
    {
        var punch = Mapping(node, $"{where}: punches");
        Keys(punch, $"{where}: punch", ["type", "local"], ["breakType", "status"]);
        var type = Enum<PunchTypeCode>(Child(punch, "type", where), $"{where}: punch type");
        var text = Text(Child(punch, "local", where), $"{where}: punch local");
        var local = LocalPattern.Parse(text) is { Success: true } parsed ? parsed.Value : throw new InvalidDataException($"{where}: '{text}' is not a local time.");

        // A punch is an instant: a local time that is skipped or repeated by a change of offset does not say which one, so it is an error.
        var mapping = zone.MapLocal(local);
        var at = mapping.Count == 1
            ? mapping.Single().ToInstant()
            : throw new InvalidDataException($"{where}: {text} {(mapping.Count == 0 ? "does not exist" : "happens twice")} in {zone.Id}.");
        BreakKind? breakType = null;
        if (punch.Children.TryGetValue(new YamlScalarNode("breakType"), out var breakNode))
        {
            breakType = type == PunchTypeCode.BreakStart
                ? Enum<BreakKind>(breakNode, $"{where}: breakType")
                : throw new InvalidDataException($"{where}: only a BreakStart has a type of break.");
        }

        var status = punch.Children.TryGetValue(new YamlScalarNode("status"), out var statusNode)
            ? Enum<PunchStatusCode>(statusNode, $"{where}: status")
            : PunchStatusCode.Valid;
        return new WorkdayPunch(new Guid(index + 1, 0, 0, new byte[8]), type, at, at, status, BreakType: breakType);
    }

    private static Instant InZone(LocalDateTime local, DateTimeZone zone) => ReferenceTime.InZone(local, zone).ToInstant();

    /// <summary>Replaces the node at a path such as <c>schedule[0].breaks[0].countsAsWork</c>, which exists already, in the context, the schedule or the punches.</summary>
    private static void Patch(YamlMappingNode root, string path, YamlNode value, string where)
    {
        var steps = path.Split('.');
        if (!Patchable.Contains(PathStep().Match(steps[0]).Groups["key"].Value, StringComparer.Ordinal))
        {
            throw new InvalidDataException($"{where}: a patch changes the context, the schedule or the punches, not '{path}'.");
        }

        YamlNode current = root;
        Action<YamlNode>? replace = null;
        foreach (var step in steps)
        {
            var match = PathStep().Match(step);
            if (!match.Success)
            {
                throw new InvalidDataException($"{where}: '{path}' is not a path of the fixture.");
            }

            var mapping = Mapping(current, $"{where}: {path}");
            var key = new YamlScalarNode(match.Groups["key"].Value);
            current = mapping.Children.TryGetValue(key, out var child) ? child : throw new InvalidDataException($"{where}: '{path}' does not exist.");
            replace = node => mapping.Children[key] = node;
            foreach (Capture capture in match.Groups["index"].Captures)
            {
                var sequence = current as YamlSequenceNode ?? throw new InvalidDataException($"{where}: '{path}' indexes what is not a list.");
                var index = int.Parse(capture.Value, NumberStyles.None, CultureInfo.InvariantCulture);
                current = index < sequence.Children.Count ? sequence.Children[index] : throw new InvalidDataException($"{where}: '{path}' does not exist.");
                replace = node => sequence.Children[index] = node;
            }
        }

        replace!(value);
    }

    [GeneratedRegex(@"^(?<key>[A-Za-z][A-Za-z0-9_]*)(\[(?<index>[0-9]+)\])*$", RegexOptions.CultureInvariant)]
    private static partial Regex PathStep();

    private static void Keys(YamlMappingNode node, string where, string[] required, string[] optional)
    {
        var keys = node.Children.Keys.Select(key => Text(key, where)).ToArray();
        if (keys.FirstOrDefault(key => !required.Contains(key, StringComparer.Ordinal) && !optional.Contains(key, StringComparer.Ordinal)) is { } unknown)
        {
            throw new InvalidDataException($"{where}: the format has no key '{unknown}'.");
        }

        if (required.FirstOrDefault(key => !keys.Contains(key, StringComparer.Ordinal)) is { } missing)
        {
            throw new InvalidDataException($"{where}: the key '{missing}' is missing.");
        }
    }

    private static YamlNode Child(YamlMappingNode node, string key, string where) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var child) ? child : throw new InvalidDataException($"{where}: the key '{key}' is missing.");

    private static YamlMappingNode Mapping(YamlNode node, string where) =>
        node as YamlMappingNode ?? throw new InvalidDataException($"{where}: a mapping was expected.");

    private static IEnumerable<YamlNode> Sequence(YamlNode node, string where) =>
        (node as YamlSequenceNode ?? throw new InvalidDataException($"{where}: a list was expected.")).Children;

    private static string Text(YamlNode node, string where) =>
        node is YamlScalarNode { Value: { Length: > 0 } value } ? value : throw new InvalidDataException($"{where}: a value was expected.");

    private static bool Bool(YamlNode node, string where) => Text(node, where) switch
    {
        "true" => true,
        "false" => false,
        var text => throw new InvalidDataException($"{where}: '{text}' is not true or false."),
    };

    private static LocalTime Time(YamlNode node, string where) =>
        TimePattern.Parse(Text(node, where)) is { Success: true } result ? result.Value : throw new InvalidDataException($"{where}: '{node}' is not a time (HH:mm).");
}

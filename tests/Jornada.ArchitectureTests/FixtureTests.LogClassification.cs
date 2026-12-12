using System.Reflection;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rule R8, classification of logged values (SEC-047, PRV-002): every parameter that could identify a person is classified so the logging
/// pipeline redacts it. A SUPUESTO of BLK-F0-003 (it is not one of rules 1 to 5 of 05 §3.4); finding R2 6.2.
/// </summary>
public partial class FixtureTests
{
    private const string ViolatorLogs = "Jornada.FxLogViolator.PunchLogs";
    private const string OpenTypeLogs = "Jornada.FxLogViolator.OpenTypeLogs";

    [Fact]
    public void SEC_047_R8_reports_unclassified_ids_texts_and_coordinates_of_logger_message_methods()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        violations.ShouldReport($"{ViolatorLogs}.EmailLogged parameter email is String with no classification");
        violations.ShouldReport($"{ViolatorLogs}.WorkerLogged parameter employee is EmployeeId with no classification");
        violations.ShouldReport($"{ViolatorLogs}.WorkerLogged parameter raw is Guid with no classification");
        violations.ShouldReport($"{ViolatorLogs}.LocationLogged parameter latitude is Double with no classification");
        violations.ShouldReport($"{ViolatorLogs}.LocationLogged parameter longitude is Decimal with no classification");
        violations.ShouldReport($"{ViolatorLogs}.LocationLogged parameter accuracy is Single with no classification");
        violations.ShouldReport($"{ViolatorLogs}.LocationLogged parameter optional is Guid? with no classification");
        violations.ShouldReport($"{ViolatorLogs}.ManyLogged parameter ids is IReadOnlyList<Guid> with no classification");
        violations.ShouldReport($"{ViolatorLogs}.MixedLogged parameter kind is String with no classification");
    }

    [Fact]
    public void SEC_047_R8_does_not_report_the_classified_parameter_of_a_method_that_has_another_one_unclassified_nor_values_that_cannot_identify_a_person()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        violations.ShouldNotReport("MixedLogged parameter token");
        violations.ShouldNotReport("MixedLogged parameter count");
        violations.ShouldNotReport("PlainLogged");
        violations.ShouldNotReport("FailureLogged");
    }

    [Fact]
    public void SEC_047_R8_reports_unclassified_properties_of_a_log_properties_object_at_any_depth_when_it_is_transitive()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        const string summary = $"{ViolatorLogs}.SummaryLogged parameter summary is [LogProperties]";
        violations.ShouldReport(summary, "summary.Email (String)");
        violations.ShouldReport(summary, "summary.EmployeeGuid (Guid)");

        // Not transitive (the default): the nested object is logged whole with its ToString(), so the member itself is reported, not the members inside.
        violations.ShouldReport(summary, "summary.Address (UnclassifiedAddress, logged whole with its ToString()", "Transitive = true");
        violations.ShouldNotContain(v => v.Contains(summary, StringComparison.Ordinal) && v.Contains("summary.Address.Street", StringComparison.Ordinal));

        // Transitive: the generator logs the nested object member by member, so the rule follows it.
        const string transitive = $"{ViolatorLogs}.SummaryTransitiveLogged parameter summary is [LogProperties]";
        violations.ShouldReport(transitive, "summary.Address.Street (String)");
        violations.ShouldNotContain(v => v.Contains(transitive, StringComparison.Ordinal) && v.Contains("summary.Address (", StringComparison.Ordinal));
        violations.ShouldNotReport("summary.Count");
    }

    [Fact]
    public void SEC_047_R8_accepts_only_the_exception_of_the_call_and_asks_a_classification_of_an_exception_that_is_data()
    {
        // The exception layer redacts only the exception argument of ILogger.Log. A second exception parameter, or an exception member of a [LogProperties] object, is written
        // with its ToString() (message, inner exceptions and stack) and never reaches that layer.
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        const string logs = "Jornada.FxLogViolator.ExceptionDataLogs";
        violations.ShouldReport($"{logs}.ExceptionSummaryLogged parameter summary is [LogProperties]", "summary.LastError (InvalidOperationException)");
        violations.ShouldReport($"{logs}.TwoExceptionsLogged parameter other is Exception with no classification");
        violations.ShouldNotReport($"{logs}.TwoExceptionsLogged parameter exception ");
        violations.ShouldNotReport($"{ViolatorLogs}.FailureLogged");
    }

    [Fact]
    public void SEC_047_R8_reports_a_member_of_our_own_type_that_is_classified_only_inside_when_the_log_properties_parameter_is_not_transitive()
    {
        // The generator writes InnerClassifiedAddress { Street = ... } in the clear: the classification of Street is never applied without Transitive = true.
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        const string inner = $"{ViolatorLogs}.InnerClassifiedLogged parameter summary is [LogProperties]";
        violations.ShouldReport(inner, "summary.Address (InnerClassifiedAddress, logged whole with its ToString()");
        violations.Count(v => v.Contains(inner, StringComparison.Ordinal)).ShouldBe(1, "only the nested object: the number is fine and the classified street is not what gets logged");
    }

    [Fact]
    public void SEC_047_R8_reports_calls_to_the_template_overloads_of_the_logger_because_their_arguments_cannot_be_classified()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        violations.ShouldReport($"{ViolatorLogs}.TemplateCall calls LoggerExtensions.LogInformation", "message template", "cannot be classified", "[LoggerMessage]");
        violations.ShouldReport($"{ViolatorLogs}.TemplateCall calls LoggerExtensions.BeginScope", "message template");
    }

    [Fact]
    public void SEC_047_R8_reports_logger_log_and_begin_scope_called_by_hand_because_their_state_cannot_be_classified()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        violations.ShouldReport($"{ViolatorLogs}.DirectLog calls ILogger.Log outside generated code", "no parameter to classify", "[LoggerMessage]");
        violations.ShouldReport($"{ViolatorLogs}.DirectScope calls ILogger.BeginScope outside generated code", "cannot be classified");

        // Calls made in a lambda are reported as made by the method that contains it, whether the lambda captures this object or a parameter (a closure class of its own).
        violations.ShouldReport($"{ViolatorLogs}.DeferredLog calls ILogger.Log outside generated code");
        violations.ShouldReport($"{ViolatorLogs}.DeferredWithClosure calls ILogger.Log outside generated code");

        // Exactly the hand-written calls: the implementations that the generator emits for the [LoggerMessage] methods call ILogger.Log too, and are not reported.
        violations.Count(v => v.Contains("calls ILogger.Log outside generated code", StringComparison.Ordinal)).ShouldBe(3);
        violations.Count(v => v.Contains("calls ILogger.BeginScope outside generated code", StringComparison.Ordinal)).ShouldBe(1);
        violations.ShouldNotReport($"{ViolatorLogs}.EmailLogged calls");
        violations.ShouldNotReport($"{ViolatorLogs}.SummaryLogged calls");
    }

    [Fact]
    public void SEC_047_R8_reports_logger_message_define_and_define_scope_because_their_values_carry_no_classification()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        violations.ShouldReport("Jornada.FxLogViolator.DefinedLogs..cctor calls LoggerMessage.Define outside generated code", "no classification metadata", "[LoggerMessage]");
        violations.ShouldReport("Jornada.FxLogViolator.DefinedLogs..cctor calls LoggerMessage.DefineScope outside generated code", "no classification metadata");
    }

    [Fact]
    public void SEC_047_R8_accepts_a_reviewed_logger_call_only_for_its_method_and_api_and_reports_an_entry_that_no_longer_matches()
    {
        var reviewedCalls = new[]
        {
            new ReviewedLoggerCall(Fixtures.LogViolator, $"{ViolatorLogs}.DirectLog", "ILogger.Log", "forwards a log that is already classified (fixture)"),
            // The right method with another API does not excuse the call, and it is stale itself: DirectScope calls BeginScope, not Log.
            new ReviewedLoggerCall(Fixtures.LogViolator, $"{ViolatorLogs}.DirectScope", "ILogger.Log", "wrong API on purpose (fixture)"),
            new ReviewedLoggerCall(Fixtures.LogViolator, $"{ViolatorLogs}.Gone", "ILogger.Log", "stale on purpose (fixture)"),
            // An assembly that is not under inspection: the entry is neither used nor stale here.
            new ReviewedLoggerCall("Jornada.ServiceDefaults", "Jornada.ServiceDefaults.Elsewhere", "ILogger.Log", "another assembly (fixture)"),
        };

        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), [], reviewedCalls);

        violations.ShouldNotReport($"{ViolatorLogs}.DirectLog calls");

        // An entry excuses its own method only: the other methods that call ILogger.Log (in a lambda, in a closure) are still reported.
        violations.ShouldReport($"{ViolatorLogs}.DeferredLog calls ILogger.Log outside generated code");
        violations.ShouldReport($"{ViolatorLogs}.DeferredWithClosure calls ILogger.Log outside generated code");
        violations.ShouldReport($"{ViolatorLogs}.DirectScope calls ILogger.BeginScope outside generated code");
        violations.ShouldReport($"{ViolatorLogs}.DirectScope calling ILogger.Log", "remove the entry from ReviewedLoggerCalls");
        violations.ShouldReport($"{ViolatorLogs}.Gone calling ILogger.Log", "remove the entry from ReviewedLoggerCalls");
        violations.ShouldNotReport("Elsewhere");
        violations.ShouldNotReport($"{ViolatorLogs}.DirectLog calling");
    }

    [Fact]
    public void SEC_047_R8_does_not_report_the_calls_of_the_generated_code_of_logger_message_methods()
    {
        var subject = Fixtures.Subject(Fixtures.LogClean);

        // The generator really calls ILogger.Log from the implementations of the log methods (the rule skips them because they are generated code).
        subject.TypesOf(Fixtures.LogClean)
            .SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .Where(call => call.TargetMember.DeclaringType.FullName == "Microsoft.Extensions.Logging.ILogger" && call.TargetMember.Name.StartsWith("Log", StringComparison.Ordinal))
            .ShouldNotBeEmpty();

        ArchitectureRules.LogClassification(subject, []).ShouldBeNone("Rule R8 on the clean fixture");
    }

    [Fact]
    public void SEC_047_R8_takes_a_type_marked_generated_code_and_the_types_nested_in_it_for_generated_code_and_reports_a_hand_written_define_beside_generated_ones()
    {
        var subject = Fixtures.Subject(Fixtures.LogGenerated);
        const string fixture = "Jornada.FxLogGenerated";

        // The calls are real: the marked type, its nested type and the other types all call ILogger.Log or LoggerMessage.Define from their own code.
        var calls = subject.TypesOf(Fixtures.LogGenerated).SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .Select(c => $"{c.OriginMember.DeclaringType.FullName}::{c.TargetMember.DeclaringType.Name}.{c.TargetMember.Name.Split('(', '<')[0]}")
            .ToList();
        calls.ShouldContain($"{fixture}.MarkedType::ILogger.Log");
        calls.ShouldContain($"{fixture}.MarkedType+NestedInMarked::ILogger.Log");

        var violations = ArchitectureRules.LogClassification(subject, []);

        // A type marked [GeneratedCode], and a type nested in it, are generated code by definition: their calls are not reported (the mark put on by hand is the declared limit).
        violations.ShouldNotReport("MarkedType");
        violations.ShouldNotReport("NestedInMarked");

        // A Define written by hand beside a [LoggerMessage] method (Microsoft.Gen.Logging leaves no generated field): reported.
        violations.ShouldReport($"{fixture}.HandDefinedBesideLogMethod..cctor calls LoggerMessage.Define outside generated code");

        // A static field marked [GeneratedCode] in a type with no [LoggerMessage] method is not the shape of the integrated generator: reported.
        violations.ShouldReport($"{fixture}.MarkedFieldWithoutLogMethods..cctor calls LoggerMessage.Define outside generated code");

        // The shape of the integrated generator written by hand (a [LoggerMessage] method and a marked static field): the Define of the static initializer passes, and nothing else does.
        violations.ShouldNotReport($"{fixture}.MarkedFieldAndLogMethod..cctor calls LoggerMessage.Define");
        violations.ShouldReport($"{fixture}.MarkedFieldAndLogMethod..cctor calls ILogger.Log outside generated code");
        violations.ShouldReport($"{fixture}.MarkedFieldAndLogMethod..ctor calls LoggerMessage.Define outside generated code");

        violations.Count.ShouldBe(4, "the generated implementations of the [LoggerMessage] methods are not reported, nor is the marked type");
    }

    [Fact]
    public void SEC_047_R8_does_not_report_the_delegates_that_the_integrated_logging_generator_keeps_in_the_static_initializer()
    {
        var subject = Fixtures.Subject(Fixtures.LogIntegrated);

        // The exemption is exercised: this project has no Microsoft.Gen.Logging (it does not reference SharedKernel), so the generated implementations call a
        // LoggerMessage.Define delegate that is assigned in the .cctor of the type, where only the field is marked [GeneratedCode].
        subject.TypesOf(Fixtures.LogIntegrated)
            .SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .ShouldContain(call => call.OriginMember.Name.StartsWith(".cctor", StringComparison.Ordinal)
                && call.TargetMember.DeclaringType.FullName == "Microsoft.Extensions.Logging.LoggerMessage"
                && call.TargetMember.Name.StartsWith("Define", StringComparison.Ordinal));

        ArchitectureRules.LogClassification(subject, []).ShouldBeNone("Rule R8 on a project that uses the integrated generator");
    }

    [Fact]
    public void SEC_047_R8_accepts_a_parameter_of_the_reviewed_list_and_reports_an_entry_that_no_longer_matches()
    {
        var reviewed = new[]
        {
            new ReviewedLogParameter(Fixtures.LogViolator, $"{ViolatorLogs}.ReviewedLogged", "kind", "the name of an enumeration member (fixture)"),
            new ReviewedLogParameter(Fixtures.LogViolator, $"{ViolatorLogs}.Gone", "kind", "stale on purpose (fixture)"),
            // An assembly that is not under inspection: the entry is neither used nor stale here.
            new ReviewedLogParameter("Jornada.Application", "Jornada.Application.LoggingAuditSink.CommandFailed", "errorCode", "another assembly (fixture)"),
        };

        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), reviewed);

        violations.ShouldNotReport("ReviewedLogged parameter kind is");
        violations.ShouldReport($"{ViolatorLogs}.Gone parameter kind", "remove the entry from ReviewedLogParameters");
        violations.ShouldNotReport("LoggingAuditSink");
        violations.ShouldReport($"{ViolatorLogs}.EmailLogged parameter email", "no classification");
    }

    [Fact]
    public void SEC_047_R8_does_not_accept_a_reviewed_entry_of_another_assembly_for_a_parameter_or_a_call_of_the_one_under_inspection()
    {
        // The right method and the right parameter (or API), declared for ANOTHER assembly: an entry excuses what is in its own assembly only.
        var reviewed = new[] { new ReviewedLogParameter("Jornada.Application", $"{ViolatorLogs}.ReviewedLogged", "kind", "right method and parameter, wrong assembly (fixture)") };
        var reviewedCalls = new[] { new ReviewedLoggerCall("Jornada.Application", $"{ViolatorLogs}.DirectLog", "ILogger.Log", "right method and API, wrong assembly (fixture)") };

        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), reviewed, reviewedCalls);

        violations.ShouldReport($"{ViolatorLogs}.ReviewedLogged parameter kind is String with no classification");
        violations.ShouldReport($"{ViolatorLogs}.DirectLog calls ILogger.Log outside generated code");
        violations.ShouldNotReport("remove the entry from");
    }

    [Fact]
    public void SEC_047_R8_accepts_classified_parameters_a_classification_of_microsoft_and_values_that_cannot_identify_a_person()
    {
        var subject = Fixtures.Subject(Fixtures.LogClean);

        // The clean fixture really declares log methods (the rule is not vacuous on it): instance and static, with every kind of parameter.
        var logs = subject.Assemblies.Single().GetType("Jornada.FxLogClean.PunchLogs").ShouldNotBeNull();
        logs.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Count(m => CustomAttributeData.GetCustomAttributes(m).Any(a => a.AttributeType.Name == "LoggerMessageAttribute"))
            .ShouldBe(9);

        ArchitectureRules.LogClassification(subject, []).ShouldBeNone("Rule R8 on the clean fixture");
    }

    [Fact]
    public void SEC_047_R8_denies_by_default_a_parameter_of_a_type_that_is_not_in_the_closed_list_even_when_it_only_wraps_a_string()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        // The types the first version let through: a value object of our own, a class of our own, the BCL types that hold text, a tuple, a pair, characters and bytes.
        violations.ShouldReport($"{OpenTypeLogs}.CurpLogged parameter curp is Curp with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.PersonNameLogged parameter name is PersonName with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.UriLogged parameter uri is Uri with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.MapLogged parameter tags is Dictionary<String, String> with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.AddressLogged parameter address is IPAddress with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.CharsLogged parameter chars is Char[] with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.TupleLogged parameter pair is ValueTuple<String, String> with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.PairLogged parameter entry is KeyValuePair<String, String> with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.BuilderLogged parameter builder is StringBuilder with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.CharLogged parameter letter is Char with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.PhotoLogged parameter photo is Byte[] with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.NamesLogged parameter names is IReadOnlyList<PersonName> with no classification");

        // Types that look harmless and are still outside the closed list: a date and time (a birth date, a punch time), a signed-byte sequence (like byte[]), a pair of numbers
        // (KeyValuePair is in the namespace of the BCL collections but is not a collection) and an ArraySegment (enumerable, but it lives in System).
        violations.ShouldReport($"{OpenTypeLogs}.DateLogged parameter when is DateTime with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.SignedBytesLogged parameter bytes is SByte[] with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.NumberPairLogged parameter pair is KeyValuePair<Int32, Int32> with no classification");
        violations.ShouldReport($"{OpenTypeLogs}.SegmentLogged parameter segment is ArraySegment<Int32> with no classification");

        // The message says what the default is, so the fix is not a guess.
        violations.ShouldReport($"{OpenTypeLogs}.CurpLogged", "only booleans, integers, enumerations, TimeSpan, DateTimeOffset, Instant, Duration, the exception of the call, loggers", "[LogProperties]", "ReviewedLogParameters");
    }

    [Fact]
    public void SEC_047_R8_follows_log_properties_into_value_objects_of_our_own_and_asks_a_classification_of_any_other_type_that_holds_text()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        const string profile = $"{OpenTypeLogs}.ProfileLogged parameter profile is [LogProperties]";
        violations.ShouldReport(profile, "profile.Curp.Value (String)");
        violations.ShouldReport(profile, "profile.Backup.Value (String)");
        violations.ShouldReport(profile, "profile.Website (Uri)");
        violations.ShouldReport(profile, "profile.Name.First (String)");
        violations.ShouldReport(profile, "profile.Name.Last (String)");

        // A nullable of a value object of our own is followed into its own members like the non-nullable one (not reported as an opaque "Curp?").
        violations.ShouldReport(profile, "profile.Previous.Value (String)");
        violations.ShouldNotContain(v => v.Contains(profile, StringComparison.Ordinal) && v.Contains("profile.Previous (", StringComparison.Ordinal));

        // An array of value objects is a leaf (reported as such, not followed into the members of an array type).
        violations.ShouldReport(profile, "profile.History (Curp[])");
        violations.ShouldNotReport("profile.History.");
        violations.ShouldNotReport("profile.Alias");
        violations.ShouldNotReport("profile.Visits");
        violations.ShouldNotContain(v => v.Contains(profile, StringComparison.Ordinal) && v.Contains("profile.Name (", StringComparison.Ordinal));
        violations.ShouldNotContain(v => v.Contains(profile, StringComparison.Ordinal) && v.Contains("profile.Curp (", StringComparison.Ordinal));
    }

    [Fact]
    public void SEC_047_R8_treats_every_member_of_our_own_type_as_a_leaf_when_the_log_properties_parameter_is_not_transitive()
    {
        // The same profile without Transitive (the default): the generator writes each member of a type of our own whole with its ToString() (the CURP, the name), so each one
        // needs its classification as a whole and the rule does not look inside.
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        const string whole = $"{OpenTypeLogs}.ProfileWholeLogged parameter profile is [LogProperties]";
        violations.ShouldReport(whole, "profile.Curp (Curp, logged whole with its ToString()");
        violations.ShouldReport(whole, "profile.Backup (Curp, logged whole with its ToString()");
        violations.ShouldReport(whole, "profile.Name (PersonName, logged whole with its ToString()");
        violations.ShouldReport(whole, "profile.Previous (Curp?, logged whole with its ToString()");
        violations.ShouldReport(whole, "profile.Website (Uri)");
        violations.ShouldReport(whole, "profile.History (Curp[])");
        violations.ShouldNotContain(v => v.Contains(whole, StringComparison.Ordinal) && v.Contains(".Value (", StringComparison.Ordinal));
        violations.ShouldNotContain(v => v.Contains(whole, StringComparison.Ordinal) && v.Contains("profile.Name.", StringComparison.Ordinal));
    }

    [Fact]
    public void SEC_047_R8_treats_a_strongly_typed_id_of_a_log_properties_object_as_a_leaf_that_needs_its_classification_as_a_whole()
    {
        // SharedKernel is among the inspected assemblies here, so its types are "ours": a strongly typed id is still not followed into its own members (its Guid is not a member to classify
        // one by one: the id is classified as a whole, or it is not).
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator, "Jornada.SharedKernel"), []);

        violations.ShouldReport($"{OpenTypeLogs}.ProfileLogged parameter profile is [LogProperties]", "profile.Employee (EmployeeId)");
        violations.ShouldNotReport("profile.Employee.");
    }

    [Fact]
    public void SEC_047_R8_reads_the_public_fields_of_a_log_properties_object_as_well_as_its_properties()
    {
        // The generator logs only properties (it refuses a type with none), but a public field is as public as a property: the rule asks for its classification too.
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        const string fields = $"{OpenTypeLogs}.FieldsLogged parameter profile is [LogProperties]";
        violations.ShouldReport(fields, "profile.Handle (String)");
        violations.ShouldReport(fields, "profile.Owner (Curp, logged whole with its ToString()");
        violations.ShouldNotReport("profile.Alias");
        violations.ShouldNotReport("profile.Visits");
        violations.Count(v => v.Contains("FieldsLogged", StringComparison.Ordinal)).ShouldBe(2, "the unclassified string field and the value object field (logged whole: not transitive); the classified field and the number are fine");
    }

    [Fact]
    public void SEC_047_R8_does_not_take_a_type_of_our_own_for_a_bcl_collection_because_it_declares_itself_in_the_namespace_of_one()
    {
        var subject = Fixtures.Subject(Fixtures.LogViolator);

        // The evasion is real: the type is enumerable, generic, its argument is an int (in the closed list), and its namespace is the one of the BCL collections.
        var bag = subject.Assemblies.Single().GetTypes().Single(t => t.Name == "PersonBag`1");
        bag.Namespace.ShouldBe("System.Collections.Generic");
        bag.MakeGenericType(typeof(int)).GetInterfaces().ShouldContain(typeof(IEnumerable<int>));
        ArchitectureRules.IsFrameworkCollectionAssembly(bag.Assembly.GetName()).ShouldBeFalse();

        var violations = ArchitectureRules.LogClassification(subject, []);

        violations.ShouldReport($"{OpenTypeLogs}.BorrowedNamespaceLogged parameter bag is PersonBag<Int32> with no classification");

        // The same with a type of our own that declares itself NodaTime.Duration and holds a name: only NodaTime's own Duration is in the list.
        violations.ShouldReport($"{OpenTypeLogs}.BorrowedNodaTimeLogged parameter elapsed is Duration with no classification");

        // A collection with one argument in the list and one outside it is not in the list: all the arguments must be (a string key makes the dictionary identify).
        violations.ShouldReport($"{OpenTypeLogs}.MixedCountsLogged parameter counts is Dictionary<String, Int32> with no classification");
    }

    [Fact]
    public void SEC_047_R8_accepts_the_collections_of_the_bcl_of_numbers_whatever_their_framework_assembly()
    {
        // The clean fixture logs collections declared in System.Private.CoreLib (List, Dictionary, HashSet, Collection, ReadOnlyCollection) and in System.Collections.Immutable
        // (ImmutableArray, ImmutableList): the rule accepts them by the assembly that declares them, whichever it is.
        var subject = Fixtures.Subject(Fixtures.LogClean);
        var logs = subject.Assemblies.Single().GetType("Jornada.FxLogClean.NonIdentifyingLogs").ShouldNotBeNull();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var collections = logs.GetMethods(all).SelectMany(m => m.GetParameters()).Select(p => p.ParameterType).Where(t => t.IsGenericType && t.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true).ToList();

        collections.Select(t => t.Assembly.GetName().Name).Distinct().Order(StringComparer.Ordinal).ShouldBe(["System.Collections.Immutable", "System.Private.CoreLib"]);
        collections.Select(t => t.Name).ShouldBe(["List`1", "Dictionary`2", "HashSet`1", "Collection`1", "ReadOnlyCollection`1", "ImmutableArray`1", "ImmutableList`1", "IReadOnlyList`1"], ignoreOrder: true);
        collections.ShouldAllBe(t => ArchitectureRules.IsFrameworkCollectionAssembly(t.Assembly.GetName()));

        ArchitectureRules.LogClassification(subject, []).ShouldBeNone("Rule R8 on collections of numbers from the framework");
    }

    [Fact]
    public void SEC_047_R8_tells_a_framework_collection_assembly_by_its_name_and_the_public_key_token_of_microsoft_together()
    {
        // The real assemblies of the collections: CoreLib (its own token), System.Collections, System.Collections.Immutable and System.ObjectModel (the token of the rest of the framework).
        ArchitectureRules.IsFrameworkCollectionAssembly(typeof(List<int>).Assembly.GetName()).ShouldBeTrue();
        ArchitectureRules.IsFrameworkCollectionAssembly(typeof(SortedSet<int>).Assembly.GetName()).ShouldBeTrue();
        ArchitectureRules.IsFrameworkCollectionAssembly(typeof(System.Collections.Immutable.ImmutableArray<int>).Assembly.GetName()).ShouldBeTrue();
        ArchitectureRules.IsFrameworkCollectionAssembly(typeof(System.Collections.ObjectModel.ObservableCollection<int>).Assembly.GetName()).ShouldBeTrue();

        // The right name with the token of another assembly, the right token with another name, no token at all, and an assembly of the repository: none is the framework.
        const string coreLibToken = "7cec85d7bea7798e";
        const string frameworkToken = "b03f5f7f11d50a3a";
        static AssemblyName WithToken(string name, string token)
        {
            var assembly = new AssemblyName(name);
            assembly.SetPublicKeyToken(Convert.FromHexString(token));
            return assembly;
        }

        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("System.Private.CoreLib", coreLibToken)).ShouldBeTrue();
        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("System.Collections", frameworkToken)).ShouldBeTrue();
        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("System.Private.CoreLib", frameworkToken)).ShouldBeFalse("CoreLib has its own token");
        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("System.Collections", coreLibToken)).ShouldBeFalse("the rest of the framework does not have the token of CoreLib");
        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("System.Collections", "0123456789abcdef")).ShouldBeFalse("a project that names itself like the framework has no Microsoft token");
        ArchitectureRules.IsFrameworkCollectionAssembly(new AssemblyName("System.Collections")).ShouldBeFalse("no public key token");
        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("system.collections", frameworkToken)).ShouldBeFalse("names are exact");
        ArchitectureRules.IsFrameworkCollectionAssembly(WithToken("System.Linq", frameworkToken)).ShouldBeFalse("not one of the assemblies that declare the collections");
        ArchitectureRules.IsFrameworkCollectionAssembly(typeof(ArchitectureRules).Assembly.GetName()).ShouldBeFalse();
        ArchitectureRules.IsFrameworkCollectionAssembly(Assembly.Load(new AssemblyName(Fixtures.LogViolator)).GetName()).ShouldBeFalse();
    }

    [Fact]
    public void SEC_047_R8_reports_an_object_parameter_that_the_integrated_generator_accepts_and_microsoft_gen_logging_refuses()
    {
        // Microsoft.Gen.Logging rejects an object parameter (LOGGEN036), so the fixture of the other generator cannot declare one; the integrated generator of
        // Microsoft.Extensions.Logging (the one of a project that does not reference SharedKernel) accepts it and writes the object as is.
        var subject = Fixtures.Subject(Fixtures.LogIntegratedViolator);

        var violations = ArchitectureRules.LogClassification(subject, []);

        violations.ShouldReport("Jornada.FxLogIntegratedViolator.IntegratedViolatorLogs.ObjectLogged parameter value is Object with no classification");

        // An exception named in the template is formatted with its ToString() in the message (SYSLIB1013 only warns): it is data, not the exception of the call.
        violations.ShouldReport("Jornada.FxLogIntegratedViolator.IntegratedViolatorLogs.TemplateExceptionLogged parameter error is Exception with no classification");
        violations.ShouldNotReport("IntegratedViolatorLogs.Failed");
        violations.ShouldNotReport("parameter logger");
        violations.Count.ShouldBe(2, "the delegates of the integrated generator in the static initializer are not reported either");
    }

    [Fact]
    public void SEC_047_R8_accepts_a_reviewed_parameter_of_a_type_outside_the_closed_list_only_for_its_own_method_and_parameter()
    {
        var reviewed = new[]
        {
            new ReviewedLogParameter(Fixtures.LogViolator, $"{OpenTypeLogs}.EndpointLogged", "endpoint", "the address of a service of ours, chosen in code (fixture)"),
        };

        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), reviewed);

        violations.ShouldNotReport("EndpointLogged parameter endpoint");
        violations.ShouldNotReport("remove the entry from ReviewedLogParameters");
        violations.ShouldReport($"{OpenTypeLogs}.UriLogged parameter uri is Uri with no classification");
    }

    [Fact]
    public void SEC_047_R8_accepts_the_closed_list_of_types_that_cannot_identify_a_person_and_the_same_open_types_when_they_are_classified()
    {
        var subject = Fixtures.Subject(Fixtures.LogClean);
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // Neither fixture class is vacuous: each declares log methods, and together they use every kind of type on the list and the open types, classified.
        static int LogMethods(Type type) =>
            type.GetMethods(all).Count(m => CustomAttributeData.GetCustomAttributes(m).Any(a => a.AttributeType.Name == "LoggerMessageAttribute"));
        var nonIdentifying = subject.Assemblies.Single().GetType("Jornada.FxLogClean.NonIdentifyingLogs").ShouldNotBeNull();
        var classified = subject.Assemblies.Single().GetType("Jornada.FxLogClean.ClassifiedOpenTypeLogs").ShouldNotBeNull();
        LogMethods(nonIdentifying).ShouldBe(12);
        LogMethods(classified).ShouldBe(13);

        var parameterTypes = nonIdentifying.GetMethods(all).SelectMany(m => m.GetParameters()).Select(p => p.ParameterType.Name).ToList();
        parameterTypes.ShouldContain("FxKind");
        parameterTypes.ShouldContain("Int32");
        parameterTypes.ShouldContain("Boolean");
        parameterTypes.ShouldContain("Instant");
        parameterTypes.ShouldContain("Duration");
        parameterTypes.ShouldContain("TimeSpan");
        parameterTypes.ShouldContain("DateTimeOffset");
        parameterTypes.ShouldContain("IReadOnlyList`1");
        parameterTypes.ShouldContain("LogLevel");
        parameterTypes.ShouldContain("ILogger");
        parameterTypes.ShouldContain("ILogger`1");
        parameterTypes.ShouldContain("List`1");
        parameterTypes.ShouldContain("Dictionary`2");
        parameterTypes.ShouldContain("HashSet`1");
        parameterTypes.ShouldContain("Collection`1");
        parameterTypes.ShouldContain("ReadOnlyCollection`1");
        parameterTypes.ShouldContain("ImmutableArray`1");
        parameterTypes.ShouldContain("ImmutableList`1");
        classified.GetMethods(all).SelectMany(m => m.GetParameters()).Select(p => p.ParameterType.Name)
            .ShouldBe(["Curp", "ClassifiedName", "Uri", "Dictionary`2", "IPAddress", "Char[]", "ValueTuple`2", "KeyValuePair`2", "StringBuilder", "Char", "Byte[]", "ClassifiedProfile", "ClassifiedNode"], ignoreOrder: true);

        // ClassifiedProfile and ClassifiedNode are not transitive: their members of our own type are classified as a whole (ClassifiedSummary, which is transitive, classifies
        // its nested object member by member).
        ArchitectureRules.LogClassification(subject, []).ShouldBeNone("Rule R8 on the clean fixture: the closed list, and the open types classified");
    }
}

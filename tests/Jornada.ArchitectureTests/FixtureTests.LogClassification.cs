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
    public void SEC_047_R8_reports_unclassified_properties_of_a_log_properties_object_at_any_depth()
    {
        var violations = ArchitectureRules.LogClassification(Fixtures.Subject(Fixtures.LogViolator), []);

        violations.ShouldReport($"{ViolatorLogs}.SummaryLogged parameter summary is [LogProperties]", "summary.Email (String)");
        violations.ShouldReport($"{ViolatorLogs}.SummaryLogged parameter summary is [LogProperties]", "summary.EmployeeGuid (Guid)");
        violations.ShouldReport($"{ViolatorLogs}.SummaryLogged parameter summary is [LogProperties]", "summary.Address.Street (String)");
        violations.ShouldNotReport("summary.Count");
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

        // The message says what the default is, so the fix is not a guess.
        violations.ShouldReport($"{OpenTypeLogs}.CurpLogged", "only booleans, integers, enumerations, TimeSpan, DateTimeOffset, Instant, Duration, exceptions, loggers", "[LogProperties]", "ReviewedLogParameters");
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
        violations.ShouldNotReport("profile.Alias");
        violations.ShouldNotReport("profile.Visits");
        violations.ShouldNotReport("profile.Name (");
        violations.ShouldNotReport("profile.Curp (");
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
        LogMethods(nonIdentifying).ShouldBe(8);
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
        classified.GetMethods(all).SelectMany(m => m.GetParameters()).Select(p => p.ParameterType.Name)
            .ShouldBe(["Curp", "ClassifiedName", "Uri", "Dictionary`2", "IPAddress", "Char[]", "ValueTuple`2", "KeyValuePair`2", "StringBuilder", "Char", "Byte[]", "ClassifiedProfile", "ClassifiedNode"], ignoreOrder: true);

        // ClassifiedNode contains itself: the rule follows it once per path and terminates, and reports nothing because every member is classified.
        ArchitectureRules.LogClassification(subject, []).ShouldBeNone("Rule R8 on the clean fixture: the closed list, and the open types classified");
    }
}

using System.Reflection;
using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Support;
using Assembly = System.Reflection.Assembly;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    private const string LoggerMessageAttributeName = "Microsoft.Extensions.Logging.LoggerMessageAttribute";
    private const string LogPropertiesAttributeName = "Microsoft.Extensions.Logging.LogPropertiesAttribute";
    private const string DataClassificationAttributeName = "Microsoft.Extensions.Compliance.Classification.DataClassificationAttribute";
    private const string LoggerExtensionsTypeName = "Microsoft.Extensions.Logging.LoggerExtensions";
    private const string LoggerTypeName = "Microsoft.Extensions.Logging.ILogger";
    private const string LoggerMessageTypeName = "Microsoft.Extensions.Logging.LoggerMessage";
    private const string GeneratedCodeAttributeName = "System.CodeDom.Compiler.GeneratedCodeAttribute";

    private static readonly BindingFlags AllDeclaredMethods =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>
    /// Rule R8 (SEC-047, PRV-002; a SUPUESTO of BLK-F0-003, it is not one of rules 1 to 5 of 05 §3.4): logs do not carry personal data in the clear.
    /// The logging pipeline redacts what is classified, so whoever writes a log statement must classify every parameter that could identify a person.
    /// The default is DENY (ronda 3, V2-ARCH 2): a parameter needs a classification unless its type is in a closed, minimal list of types that cannot identify
    /// a person on their own (<see cref="CannotIdentifyAPerson"/>): <c>bool</c>, the integer types, enumerations, <c>TimeSpan</c>, <c>DateTimeOffset</c>, NodaTime
    /// <c>Instant</c> and <c>Duration</c>, <c>ILogger</c>, <c>CancellationToken</c>, and arrays or BCL collections whose
    /// elements are all in the list (a sequence of bytes is not: it can be a photo or a signature). The exception of the call (<see cref="ExceptionOfTheCall"/>) needs none either:
    /// the exception layer redacts it; an exception anywhere else is data. A <c>char</c>, a tuple, a <c>KeyValuePair</c>, a <c>StringBuilder</c>, a
    /// <c>Uri</c>, an <c>IPAddress</c>, a dictionary of strings, a type of our own (a struct, a class, a record, a value object that wraps a string) or anything else not in
    /// the list needs a classification on the parameter, or <c>[LogProperties]</c> with its properties classified. The previous version listed what needed one
    /// (strings, <c>Guid</c>, decimals, <c>object</c>, strongly typed ids) and let everything else through, so a <c>Curp</c> value object or a <c>Uri</c> reached every sink in the clear.
    /// The rule fails for:
    /// <list type="bullet">
    /// <item>a parameter of a <c>[LoggerMessage]</c> method whose type is not in that list and that has no classification attribute (<c>[PersonalData]</c>,
    /// <c>[SensitiveData]</c>, <c>[PseudonymizedId]</c> or any other derived from <c>DataClassificationAttribute</c> of Microsoft.Extensions.Compliance)
    /// and is not in <see cref="ReviewedLogParameters"/>;</item>
    /// <item>the same for each property or public field, at any depth, of a parameter marked <c>[LogProperties]</c> (an object that the generator logs member by member;
    /// a member of a type of our own is followed into its own members, a member of any other type needs its classification);</item>
    /// <item>a call to the template overloads of <c>ILogger</c> (<c>LogInformation("... {Id}", id)</c>, <c>BeginScope</c>...): their arguments go into an
    /// <c>object[]</c> and cannot be classified, so a log is written with <c>[LoggerMessage]</c> (CA1848 asks the same, but an analyzer can be suppressed);</item>
    /// <item>a call to <c>ILogger.Log&lt;TState&gt;</c>, <c>ILogger.BeginScope&lt;TState&gt;</c> or <c>LoggerMessage.Define*</c>/<c>DefineScope*</c> made from code that is
    /// not generated (generated code is a method or a type marked <c>[GeneratedCode]</c>, or a <c>[LoggerMessage]</c> method; that is where the generator calls them):
    /// a state object, a formatter or the arguments of a delegate are values with no parameter to classify, so the log reaches every sink in the clear. The only
    /// exceptions are the calls of <see cref="ReviewedLoggerCalls"/> (the decorator that forwards what it receives). These two kinds were already deny-by-default (every
    /// call is reported, whatever it logs, because the value of a template argument or of a state is not visible in the compiled call);</item>
    /// <item>an entry of either reviewed list that no longer matches a parameter or a call, so that the lists stay minimal.</item>
    /// </list>
    /// A type that cannot be loaded fails the rule too (its logs would not be inspected). It applies to every assembly of the repository, hosts included.
    /// Not covered: <c>[LogPropertyIgnore]</c> is not honoured (a member that the generator skips still needs its classification here: classify it or take it out of the type),
    /// and what a <c>[TagProvider]</c> writes for a parameter is not seen (the parameter itself still needs its classification).
    /// </summary>
    /// <param name="subject">The assemblies to inspect.</param>
    /// <param name="reviewed">The reviewed list of parameters (default: <see cref="ReviewedLogParameters.Official"/>).</param>
    /// <param name="reviewedCalls">The reviewed list of calls to <c>ILogger.Log</c>, <c>BeginScope</c> and <c>LoggerMessage.Define*</c> (default: <see cref="ReviewedLoggerCalls.Official"/>).</param>
    public static IReadOnlyList<string> LogClassification(
        ArchitectureSubject subject,
        IReadOnlyList<ReviewedLogParameter>? reviewed = null,
        IReadOnlyList<ReviewedLoggerCall>? reviewedCalls = null)
    {
        ArgumentNullException.ThrowIfNull(subject);
        var reviewedList = reviewed ?? ReviewedLogParameters.Official;
        var reviewedCallList = reviewedCalls ?? ReviewedLoggerCalls.Official;
        var ownAssemblies = subject.AssemblyNames.ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<ReviewedLogParameter>();
        var usedCalls = new HashSet<ReviewedLoggerCall>();
        var violations = new List<string>();

        foreach (var assembly in subject.Assemblies)
        {
            var assemblyName = ArchitectureSubject.NameOf(assembly);
            foreach (var type in LoadableTypes(assembly, assemblyName, violations))
            {
                CheckLoggerMessageMethods(type, assemblyName, reviewedList, ownAssemblies, used, violations);
            }

            CheckTemplateCalls(subject, assemblyName, violations);
            CheckUnclassifiableLoggerCalls(subject, assemblyName, reviewedCallList, usedCalls, violations);
        }

        foreach (var entry in reviewedList.Where(e => ownAssemblies.Contains(e.Assembly) && !used.Contains(e)))
        {
            violations.Add(
                $"R8 the reviewed list has {entry.Method} parameter {entry.Parameter}, which is not an unclassified parameter of a [LoggerMessage] method of {entry.Assembly}: "
                + "remove the entry from ReviewedLogParameters (the list stays minimal) or fix its name.");
        }

        foreach (var entry in reviewedCallList.Where(e => ownAssemblies.Contains(e.Assembly) && !usedCalls.Contains(e)))
        {
            violations.Add(
                $"R8 the reviewed list of logger calls has {entry.Method} calling {entry.Api}, which is not a call from non-generated code of {entry.Assembly}: "
                + "remove the entry from ReviewedLoggerCalls (the list stays minimal) or fix its name.");
        }

        return Normalize(violations);
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly, string assemblyName, List<string> violations)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            var reason = exception.LoaderExceptions.OfType<Exception>().Select(e => e.Message).FirstOrDefault() ?? "unknown reason";
            violations.Add(
                $"R8 {assemblyName}: {exception.Types.Count(t => t is null)} type(s) could not be loaded, so their log statements were not inspected: {reason}");
            return exception.Types.OfType<Type>();
        }
    }

    private static void CheckLoggerMessageMethods(
        Type type,
        string assemblyName,
        IReadOnlyList<ReviewedLogParameter> reviewed,
        IReadOnlySet<string> ownAssemblies,
        HashSet<ReviewedLogParameter> used,
        List<string> violations)
    {
        try
        {
            foreach (var method in type.GetMethods(AllDeclaredMethods).Where(m => HasAttribute(m, LoggerMessageAttributeName)))
            {
                var methodName = $"{type.FullName}.{method.Name}";
                var exceptionOfTheCall = ExceptionOfTheCall(method);
                foreach (var parameter in method.GetParameters())
                {
                    // THE exception of the call is the only exception the exception layer redacts (it replaces the exception argument of ILogger.Log); any other one is data.
                    if (parameter == exceptionOfTheCall)
                    {
                        continue;
                    }

                    var parameterType = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
                    if (HasAttribute(parameter, LogPropertiesAttributeName))
                    {
                        CheckLogProperties(parameterType, parameter.Name ?? string.Empty, ownAssemblies, [parameterType], IsTransitive(parameter), property =>
                            violations.Add($"R8 {methodName} parameter {parameter.Name} is [LogProperties] and its property {property} has no classification (SEC-047)."));
                        continue;
                    }

                    if (CannotIdentifyAPerson(parameterType) || HasClassification(parameter))
                    {
                        continue;
                    }

                    if (reviewed.FirstOrDefault(r => r.Assembly == assemblyName && r.Method == methodName && r.Parameter == parameter.Name) is { } entry)
                    {
                        used.Add(entry);
                        continue;
                    }

                    violations.Add(
                        $"R8 {methodName} parameter {parameter.Name} is {TypeDisplayName(parameterType)} with no classification: only booleans, integers, enumerations, TimeSpan, "
                        + "DateTimeOffset, Instant, Duration, the exception of the call, loggers, cancellation tokens and arrays or collections of those are logged without one; classify it with "
                        + "[PersonalData], [SensitiveData] or [PseudonymizedId] (or use [LogProperties] on an object whose properties are classified), or, if it can never identify a "
                        + "person, list it in ReviewedLogParameters with the reason (SEC-047, PRV-002).");
                }
            }
        }
        catch (Exception exception) when (exception is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException or NotSupportedException)
        {
            violations.Add($"R8 {type.FullName} ({assemblyName}) could not be inspected, so its log statements were not checked: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>
    /// Checks the members that <c>[LogProperties]</c> logs. Microsoft.Gen.Logging follows a member of a complex type into its own members only with
    /// <c>Transitive = true</c>; without it (the default) the member is ONE tag with its <c>ToString()</c> (LOGGEN036 asks for one), and the classification of its
    /// inner members is never applied: a record <c>Address([PersonalData] string Street)</c> is logged as <c>Address { Street = ... }</c> in the clear (checked against
    /// the generator). So a member of a type of our own is followed only when the parameter is transitive; otherwise it is a leaf that needs its classification as a whole.
    /// </summary>
    private static void CheckLogProperties(Type type, string path, IReadOnlySet<string> ownAssemblies, HashSet<Type> visited, bool transitive, Action<string> report)
    {
        foreach (var (member, memberType) in LoggedMembers(type))
        {
            var memberPath = $"{path}.{member.Name}";
            if (HasClassification(member) || CannotIdentifyAPerson(memberType))
            {
                continue;
            }

            // A member of a type of our own (a value object, a nested record) is logged through its own members only with Transitive = true: follow it then. Without it, it is
            // logged whole with its ToString(), so it is a leaf. A strongly typed id is a leaf either way (it is classified as a whole), and so is anything that is not ours (a Uri,
            // a string, a BCL type: only a classification on the member makes it safe).
            var inner = Nullable.GetUnderlyingType(memberType) ?? memberType;
            if (IsOwnComplexType(inner, ownAssemblies))
            {
                if (!transitive)
                {
                    report($"{memberPath} ({TypeDisplayName(memberType)}, logged whole with its ToString() because the parameter is not [LogProperties(Transitive = true)]: classify the member as a whole or make the parameter transitive)");
                    continue;
                }

                // Only the types on the path from the root are tracked (a type that contains itself is not followed forever; the generator refuses it anyway, LOGGEN021); the same
                // type in two members is reported in each.
                if (visited.Add(inner))
                {
                    CheckLogProperties(inner, memberPath, ownAssemblies, visited, transitive, report);
                    visited.Remove(inner);
                }

                continue;
            }

            report($"{memberPath} ({TypeDisplayName(memberType)})");
        }
    }

    /// <summary>True when the <c>[LogProperties]</c> of the parameter sets <c>Transitive = true</c> (read from the metadata, as every attribute of this rule).</summary>
    private static bool IsTransitive(ParameterInfo parameter) =>
        CustomAttributeData.GetCustomAttributes(parameter)
            .Where(data => data.AttributeType.FullName == LogPropertiesAttributeName)
            .SelectMany(data => data.NamedArguments)
            .Any(argument => argument.MemberName == "Transitive" && argument.TypedValue.Value is true);

    /// <summary>The public readable properties (not indexers) and public fields of a type: what <c>[LogProperties]</c> logs.</summary>
    private static IEnumerable<(MemberInfo Member, Type Type)> LoggedMembers(Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
        {
            yield return (property, property.PropertyType);
        }

        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            yield return (field, field.FieldType);
        }
    }

    /// <summary>A class, struct or record declared in one of the assemblies under inspection that is not an enumeration, an array or a strongly typed id: logged member by member.</summary>
    private static bool IsOwnComplexType(Type type, IReadOnlySet<string> ownAssemblies) =>
        !type.IsPrimitive
        && !type.IsEnum
        && !type.IsArray
        && !type.IsPointer
        && !IsStronglyTypedId(type)
        && ownAssemblies.Contains(type.Assembly.GetName().Name ?? string.Empty);

    /// <summary>Calls to the template overloads of <c>ILogger</c> (the <c>LoggerExtensions</c> methods): their arguments cannot be classified.</summary>
    private static void CheckTemplateCalls(ArchitectureSubject subject, string assemblyName, List<string> violations)
    {
        foreach (var type in subject.TypesOf(assemblyName))
        {
            foreach (var call in type.Dependencies.OfType<MethodCallDependency>())
            {
                if (call.TargetMember is MethodMember target
                    && target.DeclaringType.FullName == LoggerExtensionsTypeName
                    && (MemberBaseName(target).StartsWith("Log", StringComparison.Ordinal) || MemberBaseName(target) == "BeginScope"))
                {
                    violations.Add(
                        $"R8 {call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)} calls {target.DeclaringType.Name}.{MemberBaseName(target)} with a message template: "
                        + "its arguments go into an object[] and cannot be classified; declare the log with [LoggerMessage] and classify the parameters (SEC-047).");
                }
            }
        }
    }

    /// <summary>
    /// Calls to <c>ILogger.Log&lt;TState&gt;</c>, <c>ILogger.BeginScope&lt;TState&gt;</c> and <c>LoggerMessage.Define*</c>/<c>DefineScope*</c> from code that is
    /// not generated: their values (a state, a formatter, the arguments of a delegate) cannot be classified. The generator of <c>[LoggerMessage]</c> emits
    /// these calls itself, from methods marked <c>[GeneratedCode]</c> (and <c>[LoggerMessage]</c>): those are skipped.
    /// </summary>
    private static void CheckUnclassifiableLoggerCalls(
        ArchitectureSubject subject,
        string assemblyName,
        IReadOnlyList<ReviewedLoggerCall> reviewed,
        HashSet<ReviewedLoggerCall> used,
        List<string> violations)
    {
        var types = new Dictionary<string, IType>(StringComparer.Ordinal);
        foreach (var type in subject.TypesOf(assemblyName))
        {
            types.TryAdd(type.FullName, type);
        }

        foreach (var type in subject.TypesOf(assemblyName))
        {
            foreach (var call in type.Dependencies.OfType<MethodCallDependency>())
            {
                if (call.TargetMember is not MethodMember target
                    || UnclassifiableLoggerApi(target) is not { } api
                    || IsGeneratedCode(call.OriginMember, types)
                    || (api.StartsWith("LoggerMessage.Define", StringComparison.Ordinal) && IsIntegratedGeneratorCallback(call.OriginMember)))
                {
                    continue;
                }

                var origin = $"{call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)}";
                if (reviewed.FirstOrDefault(r => r.Assembly == assemblyName && r.Method == origin && r.Api == api) is { } entry)
                {
                    used.Add(entry);
                    continue;
                }

                violations.Add($"R8 {origin} calls {api} outside generated code: {WhyUnclassifiable(api)}; declare the log with [LoggerMessage] and classify its parameters (SEC-047, PRV-002).");
            }
        }
    }

    /// <summary>The API of <paramref name="target"/> when it is one that logs values without a classification (<c>ILogger.Log</c>, <c>BeginScope</c>, <c>LoggerMessage.Define*</c>), or <c>null</c>.</summary>
    private static string? UnclassifiableLoggerApi(MethodMember target)
    {
        var declaring = target.DeclaringType.FullName;
        var name = MemberBaseName(target);
        if (declaring == LoggerTypeName && name is "Log" or "BeginScope")
        {
            return $"ILogger.{name}";
        }

        return declaring == LoggerMessageTypeName && name.StartsWith("Define", StringComparison.Ordinal) ? $"LoggerMessage.{name}" : null;
    }

    private static string WhyUnclassifiable(string api) =>
        api switch
        {
            "ILogger.Log" => "the state and the formatter are values with no parameter to classify, so they reach every sink as they are",
            "ILogger.BeginScope" => "the state of a scope is written by the providers as it is (the console prints it with IncludeScopes) and cannot be classified",
            _ => "the delegate takes its arguments as they are, with no classification metadata",
        };

    /// <summary>
    /// True for the static initializer of a type whose <c>[LoggerMessage]</c> methods were generated by the INTEGRATED generator of
    /// Microsoft.Extensions.Logging (the one a project gets when it does not reference <c>Jornada.SharedKernel</c>, which brings Microsoft.Gen.Logging):
    /// that generator keeps one static <c>LoggerMessage.Define</c> delegate per method, assigned in the <c>.cctor</c> of the user's own type (only the field
    /// is marked <c>[GeneratedCode]</c>, the <c>.cctor</c> is not). Those calls are the generated callbacks of a declaration whose parameters this rule already
    /// inspects. SUPUESTO: it cannot tell a hand-written <c>Define</c> in the same static initializer from them (the call is the same); the residue is only for a
    /// type that has <c>[LoggerMessage]</c> methods and a generated callback field at the same time.
    /// </summary>
    private static bool IsIntegratedGeneratorCallback(IMember origin) =>
        origin is MethodMember { MethodForm: MethodForm.Constructor } cctor
        && cctor.Name.StartsWith(".cctor", StringComparison.Ordinal)
        && origin.DeclaringType.Members.OfType<MethodMember>().Any(m => m.Attributes.Any(a => a.FullName == LoggerMessageAttributeName))
        && origin.DeclaringType.Members.OfType<FieldMember>().Any(f => f.Attributes.Any(a => a.FullName == GeneratedCodeAttributeName));

    /// <summary>True when the member is generated code: it, or the type that declares it (or one that encloses it), is marked <c>[GeneratedCode]</c>, or it is a <c>[LoggerMessage]</c> method.</summary>
    private static bool IsGeneratedCode(IMember origin, Dictionary<string, IType> typesByName)
    {
        if (origin is MethodMember method && method.Attributes.Any(a => a.FullName is GeneratedCodeAttributeName or LoggerMessageAttributeName))
        {
            return true;
        }

        for (var type = origin.DeclaringType; type is not null;)
        {
            if (type.Attributes.Any(a => a.FullName == GeneratedCodeAttributeName))
            {
                return true;
            }

            var plus = type.FullName.LastIndexOf('+');
            type = plus >= 0 && typesByName.TryGetValue(type.FullName[..plus], out var enclosing) ? enclosing : null;
        }

        return false;
    }

    /// <summary>
    /// The closed, minimal list of types that cannot identify a person on their own and are logged without a classification. Everything else needs one (R8 is deny-by-default).
    /// A <c>byte</c> by itself is a number; a sequence of bytes is not on the list (a photo, a signature, a document).
    /// </summary>
    private static readonly HashSet<Type> NonIdentifyingTypes =
    [
        typeof(bool),
        typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(nint), typeof(nuint),
        typeof(TimeSpan),
        typeof(DateTimeOffset),
        typeof(CancellationToken),
    ];

    private static readonly string[] BclCollectionNamespaces = ["System.Collections.Generic", "System.Collections.ObjectModel", "System.Collections.Immutable"];

    /// <summary>
    /// The assemblies of the framework that declare the collections of <see cref="BclCollectionNamespaces"/>, with the public key token of Microsoft that signs each one
    /// (<c>System.Private.CoreLib</c> has its own token, the rest of the framework shares another). A namespace is only a name that any project can declare
    /// (<c>namespace System.Collections.Generic { class PersonBag&lt;T&gt; }</c>), so a collection is the BCL's only when it also comes from one of these assemblies.
    /// </summary>
    private static readonly Dictionary<string, string> FrameworkCollectionAssemblies = new(StringComparer.Ordinal)
    {
        ["System.Private.CoreLib"] = "7cec85d7bea7798e",
        ["System.Collections"] = "b03f5f7f11d50a3a",
        ["System.Collections.Immutable"] = "b03f5f7f11d50a3a",
        ["System.ObjectModel"] = "b03f5f7f11d50a3a",
    };

    /// <summary>
    /// True when the assembly is one of the framework assemblies that declare the BCL collections (<see cref="FrameworkCollectionAssemblies"/>): its simple name and its public key
    /// token must both be those of the framework. An assembly of the repository (an inspected one, or one of a project that it references) is never one of them.
    /// </summary>
    internal static bool IsFrameworkCollectionAssembly(AssemblyName assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.Name is { } name
            && FrameworkCollectionAssemblies.TryGetValue(name, out var expectedToken)
            && string.Equals(Convert.ToHexString(assembly.GetPublicKeyToken() ?? []), expectedToken, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True for a collection type of the BCL: declared in one of <see cref="BclCollectionNamespaces"/> AND in a framework assembly, not in a type of our own that borrows the namespace.</summary>
    private static bool IsFrameworkCollection(Type type) =>
        BclCollectionNamespaces.Contains(type.Namespace, StringComparer.Ordinal) && IsFrameworkCollectionAssembly(type.Assembly.GetName());

    /// <summary>
    /// True when the type is in the closed list of types that cannot identify a person on their own (R8 is deny-by-default: <c>false</c> means the parameter or property needs a
    /// classification). The list: <c>bool</c>, the integer types, enumerations, <c>TimeSpan</c>, <c>DateTimeOffset</c>, NodaTime <c>Instant</c> and <c>Duration</c> (the types of NodaTime itself, not a type of our own that borrows their names), <c>ILogger</c>, <c>CancellationToken</c>, a nullable of those, and an array or BCL collection (<c>System.Collections.Generic</c>,
    /// <c>ObjectModel</c>, <c>Immutable</c>, declared in an assembly of the framework: a type of our own that borrows one of those namespaces is not a BCL collection) whose elements
    /// and type arguments are all in the list, bytes excepted. A <c>char</c>, a tuple, a <c>KeyValuePair</c> (it is not a
    /// collection), a <c>StringBuilder</c>, a <c>Uri</c>, an <c>IPAddress</c>, a string, a <c>Guid</c>, a decimal number, <c>object</c> and every type of our own are not.
    /// </summary>
    /// <summary>
    /// The exception of the call of a <c>[LoggerMessage]</c> method: its first parameter of an exception type, unless the template names it (then the generator writes its
    /// <c>ToString()</c> in the message: SYSLIB1013 warns, LOGGEN009 refuses). Only that one reaches the exception argument of <c>ILogger.Log</c>, which the exception layer
    /// redacts; an exception anywhere else (a second parameter, a member of a <c>[LogProperties]</c> object, a template) is data and needs a classification.
    /// </summary>
    private static ParameterInfo? ExceptionOfTheCall(MethodInfo method)
    {
        var first = method.GetParameters().FirstOrDefault(p => typeof(Exception).IsAssignableFrom(p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType));
        if (first is null)
        {
            return null;
        }

        var template = CustomAttributeData.GetCustomAttributes(method)
            .Where(data => data.AttributeType.FullName == LoggerMessageAttributeName)
            .SelectMany(data => data.ConstructorArguments.Select(a => a.Value as string)
                .Concat(data.NamedArguments.Where(a => a.MemberName == "Message").Select(a => a.TypedValue.Value as string)))
            .FirstOrDefault(text => text is not null) ?? string.Empty;
        var named = TemplatePlaceholder().Matches(template).Any(m => string.Equals(m.Groups["name"].Value, first.Name, StringComparison.OrdinalIgnoreCase));
        return named ? null : first;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\{(?<name>[^{}:,]+)")]
    private static partial System.Text.RegularExpressions.Regex TemplatePlaceholder();

    private static bool CannotIdentifyAPerson(Type type)
    {
        if (type.IsByRef)
        {
            return CannotIdentifyAPerson(type.GetElementType()!);
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return CannotIdentifyAPerson(underlying);
        }

        if (type.IsEnum
            || NonIdentifyingTypes.Contains(type)
            || type == typeof(NodaTime.Instant)
            || type == typeof(NodaTime.Duration)
            || type.FullName == LoggerTypeName
            || type.GetInterfaces().Any(i => i.FullName == LoggerTypeName))
        {
            return true;
        }

        if (type.IsArray)
        {
            return CollectionElementCannotIdentifyAPerson(type.GetElementType()!);
        }

        return type.IsGenericType
            && !type.IsGenericTypeDefinition
            && IsFrameworkCollection(type)
            && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
            && type.GetGenericArguments().All(CollectionElementCannotIdentifyAPerson);
    }

    /// <summary>An element of a collection: a number is fine on its own, a sequence of bytes is not (a photo, a signature), so a byte is not accepted as the element of one.</summary>
    private static bool CollectionElementCannotIdentifyAPerson(Type element) =>
        element != typeof(byte) && element != typeof(sbyte) && CannotIdentifyAPerson(element);

    /// <summary>A short, readable type name for a report: <c>Guid?</c>, <c>IReadOnlyList&lt;Guid&gt;</c>, <c>String[]</c>.</summary>
    private static string TypeDisplayName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return TypeDisplayName(underlying) + "?";
        }

        if (type.IsArray)
        {
            return TypeDisplayName(type.GetElementType()!) + "[]";
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)];
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(TypeDisplayName))}>";
    }

    /// <summary>True when the member has an attribute derived from <c>DataClassificationAttribute</c> (read without instantiating the attribute).</summary>
    private static bool HasClassification(MemberInfo member) =>
        CustomAttributeData.GetCustomAttributes(member).Any(data => InheritsFrom(data.AttributeType, DataClassificationAttributeName));

    private static bool HasClassification(ParameterInfo parameter) =>
        CustomAttributeData.GetCustomAttributes(parameter).Any(data => InheritsFrom(data.AttributeType, DataClassificationAttributeName));

    private static bool HasAttribute(MemberInfo member, string attributeFullName) =>
        CustomAttributeData.GetCustomAttributes(member).Any(data => data.AttributeType.FullName == attributeFullName);

    private static bool HasAttribute(ParameterInfo parameter, string attributeFullName) =>
        CustomAttributeData.GetCustomAttributes(parameter).Any(data => data.AttributeType.FullName == attributeFullName);

    private static bool InheritsFrom(Type? type, string baseFullName)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.FullName == baseFullName)
            {
                return true;
            }
        }

        return false;
    }
}

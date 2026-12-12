using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>One log message that an assembly can write: where, at which level and with which template.</summary>
/// <param name="Assembly">Simple name of the assembly.</param>
/// <param name="Category">Approximation of the logger category: the namespace and the outermost type that holds the call site (the framework creates its loggers from that type).</param>
/// <param name="Level">Level of the message (<c>Trace</c>, <c>Debug</c>, <c>Information</c>, <c>Warning</c>, <c>Error</c> or <c>Critical</c>; <c>Unknown</c> when the level is a variable).</param>
/// <param name="Template">The message template, with its <c>{Placeholders}</c>.</param>
/// <param name="Method">The method whose body holds the call (the generated log method, for <c>[LoggerMessage]</c>; its static constructor when the delegate is built there).</param>
internal sealed record LogTemplate(string Assembly, string Category, string Level, string Template, string Method)
{
    // A name may have dots: the generator of Microsoft.Extensions.Telemetry and the libraries that follow the semantic conventions of OpenTelemetry write {url.path}, {server.address}.
    private static readonly Regex PlaceholderPattern = new(@"\{(?<name>[@$]?[A-Za-z_][A-Za-z0-9_.]*)(?:[,:][^}]*)?\}", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The names of the placeholders of the template (without the <c>@</c>/<c>$</c> prefix and the format; dotted names whole).</summary>
    public IReadOnlyList<string> Placeholders =>
        [.. PlaceholderPattern.Matches(Template.Replace("{{", string.Empty, StringComparison.Ordinal)).Select(match => match.Groups["name"].Value.TrimStart('@', '$'))];
}

/// <summary>
/// Reads the log messages that an assembly can write straight from its IL (no loading, no execution), with the level and the template literal of each: the calls to
/// <c>LoggerMessage.Define*</c> (what the built-in generator of <c>[LoggerMessage]</c> writes for up to 6 parameters, and what the framework writes by hand), to
/// <c>LoggerExtensions.LogXxx</c> and <c>LoggerExtensions.Log</c>, and the <c>{OriginalFormat}</c> tag that both generators write when they do not use <c>Define</c>
/// (the built-in one with more than 6 parameters, in the indexer of a state struct; the one of Microsoft.Extensions.Telemetry always, in the generated method). It is the
/// sweep that round 4 (V3-PRIV 2 and 3) used to find the categories that copy data of the caller to a message, and the base of the tests that fail when a version of a
/// framework or a library adds one that nobody reviewed.
/// </summary>
/// <remarks>
/// Each argument of a call is traced to the instruction that pushed it (a forward simulation of the evaluation stack, branches and exception handlers included, and through a
/// local that the method stores once), so the template is the argument in the position of the template whatever comes after it (any number of arguments, literal ones too)
/// and the level is the constant in the position of the level however the event id is built. The state of <c>ILogger.Log&lt;TState&gt;</c> is the type argument, or the
/// object built in the position of the state when the framework passes it as <c>object</c>. It sees what the code writes as a literal: a template or a level that is a
/// parameter, a field or the result of a call or of a conditional expression is not a literal (the template is not listed; the level is <c>Unknown</c>), and neither is a
/// message formatted by hand without an <c>{OriginalFormat}</c> literal (stated limits).
/// </remarks>
internal static class LogTemplateScanner
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    private static readonly string[] Levels = ["Trace", "Debug", "Information", "Warning", "Error", "Critical", "None"];

    /// <summary>Every template of every managed assembly in <paramref name="directory"/> whose file name starts with one of <paramref name="prefixes"/> (all when none is given).</summary>
    /// <param name="directory">The folder with the assemblies.</param>
    /// <param name="prefixes">File-name prefixes (case-sensitive) of the assemblies to read.</param>
    /// <returns>The messages found.</returns>
    public static IReadOnlyList<LogTemplate> ScanDirectory(string directory, params string[] prefixes)
    {
        ArgumentNullException.ThrowIfNull(directory);

        var found = new List<LogTemplate>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (prefixes.Length > 0 && !prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            {
                continue;
            }

            found.AddRange(Scan(file));
        }

        return found;
    }

    /// <summary>The templates of one assembly. A file that is not a managed assembly yields none.</summary>
    /// <param name="path">Path of the assembly.</param>
    /// <returns>The messages found, without duplicates.</returns>
    public static IReadOnlyList<LogTemplate> Scan(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return [];
            }

            return ScanMetadata(pe, pe.GetMetadataReader());
        }
        catch (BadImageFormatException)
        {
            return [];
        }
    }

    private const string OriginalFormat = "{OriginalFormat}";

    private static List<LogTemplate> ScanMetadata(PEReader pe, MetadataReader reader)
    {
        var assembly = reader.GetString(reader.GetAssemblyDefinition().Name);
        var found = new HashSet<LogTemplate>();

        // The built-in generator with more than 6 parameters (and the state types that the framework writes by hand): the template is in the indexer of the state, the level and
        // the category in the call of ILogger.Log<TState> that passes it.
        var callsByState = new Dictionary<TypeDefinitionHandle, List<(string Level, string Method, string Category)>>();
        var templatesOfStates = new List<(TypeDefinitionHandle State, string Category, string Template)>();

        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0)
            {
                continue;
            }

            var declaringType = method.GetDeclaringType();
            var category = CategoryOf(reader, declaringType);
            var methodName = reader.GetString(method.Name);
            var body = pe.GetMethodBody(method.RelativeVirtualAddress);
            var instructions = Decode(body.GetILBytes() ?? []);
            Dictionary<int, int[]>? producers = null;
            int[] ArgumentsOf(int callIndex) => (producers ??= ArgumentProducers(reader, instructions, body.ExceptionRegions))[callIndex];
            string? LiteralAt(int producer) =>
                producer >= 0 && instructions[producer].OpCode == OpCodes.Ldstr ? reader.GetUserString(MetadataTokens.UserStringHandle((int)instructions[producer].Operand & 0x00FFFFFF)) : null;

            var originalFormats = new List<string>();
            var loggerCalls = new List<string>();
            for (var index = 0; index < instructions.Count; index++)
            {
                var instruction = instructions[index];
                if (instruction.OpCode == OpCodes.Ldstr && IsOriginalFormatPair(reader, instructions, index) && LiteralAt(index) == OriginalFormat && LiteralAt(index + 1) is { } formatted)
                {
                    originalFormats.Add(formatted);
                    continue;
                }

                if (instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
                {
                    continue;
                }

                var token = MetadataTokens.EntityHandle((int)instruction.Operand);
                var (type, name) = Resolve(reader, token);
                switch (type)
                {
                    case "Microsoft.Extensions.Logging.LoggerMessage" when name.StartsWith("Define", StringComparison.Ordinal) && name != "DefineScope":
                        {
                            // Define(LogLevel logLevel, EventId eventId, string formatString[, LogDefineOptions options])
                            var arguments = ArgumentsOf(index);
                            if (arguments.Length >= 3 && LiteralAt(arguments[2]) is { } template)
                            {
                                found.Add(new LogTemplate(assembly, category, LevelAt(instructions, arguments[0]), template, methodName));
                            }

                            break;
                        }

                    case "Microsoft.Extensions.Logging.LoggerExtensions" when name.StartsWith("Log", StringComparison.Ordinal):
                        {
                            // LogXxx(this ILogger logger, [EventId eventId,] [Exception? exception,] string? message, params object?[] args); Log(this ILogger logger, LogLevel logLevel, ...the same).
                            var level = name.Length > 3 && Levels.Contains(name[3..], StringComparer.Ordinal) ? name[3..] : null;
                            if (name != "Log" && level is null)
                            {
                                break;
                            }

                            var arguments = ArgumentsOf(index);
                            if (arguments.Length >= 3 && LiteralAt(arguments[^2]) is { } template)
                            {
                                found.Add(new LogTemplate(assembly, category, level ?? LevelAt(instructions, arguments[1]), template, methodName));
                            }

                            break;
                        }

                    case "Microsoft.Extensions.Logging.ILogger" when name == "Log":
                        {
                            // Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter), the instance first.
                            var arguments = ArgumentsOf(index);
                            var level = arguments.Length >= 2 ? LevelAt(instructions, arguments[1]) : "Unknown";
                            loggerCalls.Add(level);
                            if (StateTypeOf(reader, token, instructions, arguments.Length >= 4 ? arguments[3] : -1) is { } stateType)
                            {
                                if (!callsByState.TryGetValue(stateType, out var calls))
                                {
                                    callsByState[stateType] = calls = [];
                                }

                                calls.Add((level, methodName, category));
                            }

                            break;
                        }
                }
            }

            foreach (var template in originalFormats)
            {
                if (loggerCalls.Count > 0)
                {
                    // The generator of Microsoft.Extensions.Telemetry: the tag and the call are in the generated method.
                    found.Add(new LogTemplate(assembly, category, SingleOrUnknown(loggerCalls), template, methodName));
                }
                else
                {
                    templatesOfStates.Add((declaringType, category, template));
                }
            }
        }

        foreach (var (state, category, template) in templatesOfStates)
        {
            var calls = callsByState.GetValueOrDefault(state) ?? [];
            found.Add(calls.Count > 0
                ? new LogTemplate(assembly, calls[0].Category, SingleOrUnknown(calls.Select(call => call.Level)), template, calls[0].Method)
                : new LogTemplate(assembly, category, "Unknown", template, "get_Item"));
        }

        return [.. found];
    }

    /// <summary><c>ldstr; ldstr; newobj KeyValuePair&lt;string, object?&gt;::.ctor</c>: a tag built from two literals, the shape of the <c>{OriginalFormat}</c> tag of both generators.</summary>
    private static bool IsOriginalFormatPair(MetadataReader reader, List<Instruction> instructions, int index) =>
        index + 2 < instructions.Count
        && instructions[index + 1].OpCode == OpCodes.Ldstr
        && instructions[index + 2].OpCode == OpCodes.Newobj
        && Resolve(reader, MetadataTokens.EntityHandle((int)instructions[index + 2].Operand)) == ("System.Collections.Generic.KeyValuePair`2", ".ctor");

    private static string SingleOrUnknown(IEnumerable<string> levels)
    {
        var distinct = levels.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Count == 1 ? distinct[0] : "Unknown";
    }

    /// <summary>The level that the instruction at <paramref name="producer"/> pushed: a constant from 0 to 6, or <c>Unknown</c> (a variable, a field, a call, a merge of branches).</summary>
    private static string LevelAt(List<Instruction> instructions, int producer) =>
        producer >= 0 && IsConstant(instructions[producer].OpCode) && instructions[producer].Operand is >= 0 and <= 6
            ? Levels[(int)instructions[producer].Operand]
            : "Unknown";

    /// <summary>
    /// For every <c>call</c>, <c>callvirt</c> and <c>newobj</c> of a method body: the index of the instruction that pushed each argument (in the order of the parameters, the instance
    /// first), or -1 when no single instruction did (two branches that push different values, a value that the simulation lost). A forward pass over the instructions: the stack
    /// at the target of a branch is the one at the branch (merged with the fall-through), a handler starts with the exception (catch, filter) or with nothing (finally, fault).
    /// </summary>
    private static Dictionary<int, int[]> ArgumentProducers(MetadataReader reader, List<Instruction> instructions, ImmutableArray<ExceptionRegion> regions)
    {
        var arguments = new Dictionary<int, int[]>();
        var atOffset = new Dictionary<int, List<int>>();
        foreach (var region in regions)
        {
            atOffset[region.HandlerOffset] = region.Kind is ExceptionRegionKind.Catch or ExceptionRegionKind.Filter ? [-1] : [];
            if (region.Kind == ExceptionRegionKind.Filter)
            {
                atOffset[region.FilterOffset] = [-1];
            }
        }

        // A local that the method stores exactly once (and never takes the address of) holds the value of that store: a load of it pushes what the store took.
        var stores = new Dictionary<int, int>();
        foreach (var instruction in instructions)
        {
            if (LocalOf(instruction, StoreLocals) is { } stored)
            {
                stores[stored] = stores.GetValueOrDefault(stored) + 1;
            }

            if (LocalOf(instruction, AddressLocals) is { } addressed)
            {
                stores[addressed] = int.MaxValue;
            }
        }

        var values = new Dictionary<int, int>();
        List<int>? stack = [];
        for (var index = 0; index < instructions.Count; index++)
        {
            var instruction = instructions[index];
            if (atOffset.TryGetValue(instruction.Offset, out var recorded))
            {
                stack = stack is null ? [.. recorded] : Merge(stack, recorded);
            }

            stack ??= []; // code after an unconditional transfer that only a backward branch reaches: its stack is empty in what compilers emit

            var (pops, pushes) = StackEffect(reader, instruction);
            var popped = new int[pops];
            for (var slot = pops - 1; slot >= 0; slot--)
            {
                popped[slot] = stack.Count > 0 ? stack[^1] : -1;
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
            }

            if (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt || instruction.OpCode == OpCodes.Newobj)
            {
                arguments[index] = popped;
            }

            if (LocalOf(instruction, StoreLocals) is { } local && stores[local] == 1)
            {
                values[local] = popped[0];
            }

            if (instruction.OpCode == OpCodes.Dup)
            {
                stack.Add(popped[0]);
                stack.Add(popped[0]);
            }
            else if (LocalOf(instruction, LoadLocals) is { } loaded && stores.GetValueOrDefault(loaded) == 1 && values.TryGetValue(loaded, out var value))
            {
                stack.Add(value);
            }
            else
            {
                for (var push = 0; push < pushes; push++)
                {
                    stack.Add(index);
                }
            }

            if (instruction.OpCode == OpCodes.Leave || instruction.OpCode == OpCodes.Leave_S)
            {
                stack.Clear();
            }

            foreach (var target in instruction.Targets)
            {
                atOffset[target] = atOffset.TryGetValue(target, out var existing) ? Merge(existing, stack) : [.. stack];
            }

            if (EndsTheFlow(instruction.OpCode))
            {
                stack = null;
            }
        }

        return arguments;
    }

    private static readonly OpCode[] StoreLocals = [OpCodes.Stloc_0, OpCodes.Stloc_1, OpCodes.Stloc_2, OpCodes.Stloc_3, OpCodes.Stloc_S, OpCodes.Stloc];

    private static readonly OpCode[] LoadLocals = [OpCodes.Ldloc_0, OpCodes.Ldloc_1, OpCodes.Ldloc_2, OpCodes.Ldloc_3, OpCodes.Ldloc_S, OpCodes.Ldloc];

    private static readonly OpCode[] AddressLocals = [OpCodes.Ldloca_S, OpCodes.Ldloca];

    /// <summary>The index of the local that the instruction stores, loads or takes the address of (by the kind in <paramref name="kind"/>: the four short forms and the two with an operand), or null.</summary>
    private static int? LocalOf(Instruction instruction, OpCode[] kind)
    {
        var position = Array.IndexOf(kind, instruction.OpCode);
        return position switch
        {
            < 0 => null,
            _ when kind.Length == 6 && position < 4 => position,
            _ => (int)instruction.Operand,
        };
    }

    private static List<int> Merge(List<int> first, List<int> second) =>
        first.Count == second.Count ? [.. first.Select((producer, slot) => producer == second[slot] ? producer : -1)] : [.. first.Select(_ => -1)];

    private static bool EndsTheFlow(OpCode opCode) =>
        opCode == OpCodes.Br || opCode == OpCodes.Br_S || opCode == OpCodes.Leave || opCode == OpCodes.Leave_S || opCode == OpCodes.Ret || opCode == OpCodes.Throw
        || opCode == OpCodes.Rethrow || opCode == OpCodes.Endfinally || opCode == OpCodes.Endfilter || opCode == OpCodes.Jmp;

    /// <summary>How many values an instruction takes from the stack and how many it leaves (a call, from the signature of the method it calls).</summary>
    private static (int Pops, int Pushes) StackEffect(MetadataReader reader, Instruction instruction)
    {
        var opCode = instruction.OpCode;
        if (opCode == OpCodes.Call || opCode == OpCodes.Callvirt || opCode == OpCodes.Newobj || opCode == OpCodes.Calli)
        {
            var handle = MetadataTokens.EntityHandle((int)instruction.Operand);
            var signature = opCode == OpCodes.Calli && handle.Kind == HandleKind.StandaloneSignature
                ? reader.GetStandaloneSignature((StandaloneSignatureHandle)handle).Signature
                : SignatureOf(reader, handle);
            if (signature.IsNil)
            {
                return (0, opCode == OpCodes.Newobj ? 1 : 0);
            }

            var blob = reader.GetBlobReader(signature);
            var header = blob.ReadSignatureHeader();
            if (header.IsGeneric)
            {
                blob.ReadCompressedInteger();
            }

            var parameters = blob.ReadCompressedInteger();
            var returnType = blob.ReadSignatureTypeCode();
            while (returnType is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
            {
                blob.ReadTypeHandle();
                returnType = blob.ReadSignatureTypeCode();
            }

            var pops = parameters + (header.IsInstance && opCode != OpCodes.Newobj ? 1 : 0) + (opCode == OpCodes.Calli ? 1 : 0);
            return (pops, opCode == OpCodes.Newobj || returnType != SignatureTypeCode.Void ? 1 : 0);
        }

        if (opCode == OpCodes.Ret)
        {
            return (0, 0); // the flow ends here: what it takes does not matter
        }

        var popCount = opCode.StackBehaviourPop switch
        {
            StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
            StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8 or StackBehaviour.Popi_popr4
                or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
            StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8 or StackBehaviour.Popref_popi_popr4
                or StackBehaviour.Popref_popi_popr8 or StackBehaviour.Popref_popi_popref or StackBehaviour.Popref_popi_pop1 => 3,
            _ => 0,
        };
        var pushCount = opCode.StackBehaviourPush switch
        {
            StackBehaviour.Push0 or StackBehaviour.Varpush => 0,
            StackBehaviour.Push1_push1 => 2,
            _ => 1,
        };
        return (popCount, pushCount);
    }

    private static BlobHandle SignatureOf(MetadataReader reader, EntityHandle handle) => handle.Kind switch
    {
        HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)handle).Signature,
        HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)handle).Signature,
        HandleKind.MethodSpecification => SignatureOf(reader, reader.GetMethodSpecification((MethodSpecificationHandle)handle).Method),
        _ => default,
    };

    /// <summary>
    /// The type of the state of a call of <c>ILogger.Log&lt;TState&gt;</c>, when it is a type of the assembly: the type argument (a generic one by its definition, as for a struct
    /// nested in a generic class), or, when the type argument does not name it (the framework calls <c>Log&lt;object&gt;</c>), the type whose constructor built the object passed as the state.
    /// </summary>
    private static TypeDefinitionHandle? StateTypeOf(MetadataReader reader, EntityHandle method, List<Instruction> instructions, int stateProducer)
    {
        if (method.Kind == HandleKind.MethodSpecification)
        {
            var blob = reader.GetBlobReader(reader.GetMethodSpecification((MethodSpecificationHandle)method).Signature);
            if (blob.ReadByte() == (byte)SignatureKind.MethodSpecification && blob.ReadCompressedInteger() >= 1 && TypeDefinitionIn(reader, ref blob) is { } argument)
            {
                return argument;
            }
        }

        if (stateProducer < 0 || instructions[stateProducer].OpCode != OpCodes.Newobj)
        {
            return null;
        }

        var constructor = MetadataTokens.EntityHandle((int)instructions[stateProducer].Operand);
        return constructor.Kind switch
        {
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            HandleKind.MemberReference => TypeDefinitionOf(reader, reader.GetMemberReference((MemberReferenceHandle)constructor).Parent),
            _ => null,
        };
    }

    /// <summary>The type definition of the assembly that a type of a signature names (a generic instantiation by its definition), or null.</summary>
    private static TypeDefinitionHandle? TypeDefinitionIn(MetadataReader reader, ref BlobReader blob)
    {
        var code = blob.ReadSignatureTypeCode();
        if (code == SignatureTypeCode.GenericTypeInstance)
        {
            code = blob.ReadSignatureTypeCode();
        }

        return code == SignatureTypeCode.TypeHandle ? TypeDefinitionOf(reader, blob.ReadTypeHandle()) : null;
    }

    private static TypeDefinitionHandle? TypeDefinitionOf(MetadataReader reader, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return (TypeDefinitionHandle)handle;
            case HandleKind.TypeSpecification:
                var blob = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                return TypeDefinitionIn(reader, ref blob);
            default:
                return null;
        }
    }

    private static bool IsConstant(OpCode opCode) =>
        opCode == OpCodes.Ldc_I4 || opCode == OpCodes.Ldc_I4_S
        || (opCode.Value >= OpCodes.Ldc_I4_M1.Value && opCode.Value <= OpCodes.Ldc_I4_8.Value);

    private static (string Type, string Name) Resolve(MetadataReader reader, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.MemberReference:
                var member = reader.GetMemberReference((MemberReferenceHandle)handle);
                return (TypeName(reader, member.Parent), reader.GetString(member.Name));
            case HandleKind.MethodDefinition:
                var definition = reader.GetMethodDefinition((MethodDefinitionHandle)handle);
                return (TypeName(reader, definition.GetDeclaringType()), reader.GetString(definition.Name));
            case HandleKind.MethodSpecification:
                return Resolve(reader, reader.GetMethodSpecification((MethodSpecificationHandle)handle).Method);
            default:
                return (string.Empty, string.Empty);
        }
    }

    private static string TypeName(MetadataReader reader, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeReference:
                var reference = reader.GetTypeReference((TypeReferenceHandle)handle);
                return Join(reader.GetString(reference.Namespace), reader.GetString(reference.Name));
            case HandleKind.TypeDefinition:
                var definition = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                return Join(reader.GetString(definition.Namespace), reader.GetString(definition.Name));
            case HandleKind.TypeSpecification:
                // A generic instantiation (KeyValuePair<string, object?>): the name of the generic type.
                var blob = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                return blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance && blob.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle
                    ? TypeName(reader, blob.ReadTypeHandle())
                    : string.Empty;
            default:
                return string.Empty;
        }
    }

    private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

    /// <summary>Namespace and outermost type (generic arity removed) of a type: what the framework uses as the category of the loggers of a class.</summary>
    private static string CategoryOf(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        while (!type.GetDeclaringType().IsNil)
        {
            type = reader.GetTypeDefinition(type.GetDeclaringType());
        }

        var name = reader.GetString(type.Name);
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return Join(reader.GetString(type.Namespace), tick >= 0 ? name[..tick] : name);
    }

    /// <summary>One decoded instruction: its offset in the body, its operand (a constant, a token) and the offsets it can branch to.</summary>
    private readonly record struct Instruction(int Offset, OpCode OpCode, long Operand, int[] Targets);

    private static List<Instruction> Decode(byte[] il)
    {
        var instructions = new List<Instruction>();
        var position = 0;
        while (position < il.Length)
        {
            var offset = position;
            var value = (short)il[position++];
            if (value == 0xFE && position < il.Length)
            {
                value = (short)(0xFE00 | il[position++]);
            }

            if (!OpCodesByValue.TryGetValue(value, out var opCode))
            {
                break; // not IL we understand: keep what was read
            }

            long operand = 0;
            int[] targets = [];
            switch (opCode.OperandType)
            {
                case OperandType.InlineNone:
                    if (opCode.Value >= OpCodes.Ldc_I4_M1.Value && opCode.Value <= OpCodes.Ldc_I4_8.Value)
                    {
                        operand = opCode.Value - OpCodes.Ldc_I4_0.Value;
                    }

                    break;
                case OperandType.ShortInlineBrTarget:
                    targets = [position + 1 + (sbyte)il[position]];
                    position += 1;
                    break;
                case OperandType.InlineBrTarget:
                    targets = [position + 4 + BitConverter.ToInt32(il, position)];
                    position += 4;
                    break;
                case OperandType.ShortInlineVar:
                    operand = il[position];
                    position += 1;
                    break;
                case OperandType.ShortInlineI:
                    operand = (sbyte)il[position];
                    position += 1;
                    break;
                case OperandType.InlineVar:
                    operand = BitConverter.ToUInt16(il, position);
                    position += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    position += 8;
                    break;
                case OperandType.InlineSwitch:
                    var count = BitConverter.ToInt32(il, position);
                    var end = position + 4 + (4 * count);
                    targets = [.. Enumerable.Range(0, count).Select(entry => end + BitConverter.ToInt32(il, position + 4 + (4 * entry)))];
                    position = end;
                    break;
                default: // InlineI, InlineField, InlineMethod, InlineSig, InlineString, InlineTok, InlineType, ShortInlineR
                    operand = BitConverter.ToInt32(il, position);
                    position += 4;
                    break;
            }

            instructions.Add(new Instruction(offset, opCode, operand, targets));
        }

        return instructions;
    }
}

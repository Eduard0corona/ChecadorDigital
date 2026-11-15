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
    private static readonly Regex PlaceholderPattern = new(@"\{(?<name>[@$]?[A-Za-z_][A-Za-z0-9_]*)(?:[,:][^}]*)?\}", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The names of the placeholders of the template (without the <c>@</c>/<c>$</c> prefix and the format).</summary>
    public IReadOnlyList<string> Placeholders =>
        [.. PlaceholderPattern.Matches(Template.Replace("{{", string.Empty, StringComparison.Ordinal)).Select(match => match.Groups["name"].Value.TrimStart('@', '$'))];
}

/// <summary>
/// Reads the log messages that an assembly can write straight from its IL (no loading, no execution): the calls to <c>LoggerMessage.Define*</c> (what <c>[LoggerMessage]</c>
/// generates and what the framework writes by hand) and to <c>LoggerExtensions.LogXxx</c>, with the level and the template literal of each. It is the sweep that
/// round 4 (V3-PRIV 2 and 3) used to find the categories that copy data of the caller to a message, and the base of the tests that fail when a version of a
/// framework or a library adds one that nobody reviewed. It sees what the code writes as a literal: a template built at run time is not seen (stated limit).
/// </summary>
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

    private static List<LogTemplate> ScanMetadata(PEReader pe, MetadataReader reader)
    {
        var assembly = reader.GetString(reader.GetAssemblyDefinition().Name);
        var found = new HashSet<LogTemplate>();

        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0)
            {
                continue;
            }

            var category = CategoryOf(reader, method.GetDeclaringType());
            var methodName = reader.GetString(method.Name);
            var instructions = Decode(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes() ?? []);
            for (var index = 0; index < instructions.Count; index++)
            {
                var instruction = instructions[index];
                if (instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
                {
                    continue;
                }

                var (type, name) = Resolve(reader, MetadataTokens.EntityHandle((int)instruction.Operand));
                if (type == "Microsoft.Extensions.Logging.LoggerMessage" && name.StartsWith("Define", StringComparison.Ordinal) && name != "DefineScope")
                {
                    if (TemplateBefore(reader, instructions, index) is { } template)
                    {
                        found.Add(new LogTemplate(assembly, category, LevelOfDefine(instructions, template.Index), template.Text, methodName));
                    }
                }
                else if (type == "Microsoft.Extensions.Logging.LoggerExtensions" && name.StartsWith("Log", StringComparison.Ordinal) && Levels.Contains(name[3..], StringComparer.Ordinal)
                         && TemplateBefore(reader, instructions, index) is { } literal)
                {
                    found.Add(new LogTemplate(assembly, category, name[3..], literal.Text, methodName));
                }
            }
        }

        return [.. found];
    }

    /// <summary>The string literal that is the template of the call at <paramref name="callIndex"/>: the last <c>ldstr</c> before it, and where it is.</summary>
    private static (int Index, string Text)? TemplateBefore(MetadataReader reader, List<Instruction> instructions, int callIndex)
    {
        for (var index = callIndex - 1; index >= Math.Max(0, callIndex - 24); index--)
        {
            if (instructions[index].OpCode == OpCodes.Ldstr)
            {
                return (index, reader.GetUserString(MetadataTokens.UserStringHandle((int)instructions[index].Operand & 0x00FFFFFF)));
            }
        }

        return null;
    }

    /// <summary>
    /// The level of a <c>LoggerMessage.Define(level, eventId, template, ...)</c>: the constant that comes first among the arguments. The event id is either built in place
    /// (<c>ldc id; ldstr name or ldnull; newobj EventId</c>) or read from a static field that the class built before (<c>ldsfld</c>).
    /// </summary>
    private static string LevelOfDefine(List<Instruction> instructions, int templateIndex)
    {
        var index = templateIndex - 1;
        if (index >= 0 && instructions[index].OpCode == OpCodes.Newobj)
        {
            index--;
            if (index >= 0 && (instructions[index].OpCode == OpCodes.Ldstr || instructions[index].OpCode == OpCodes.Ldnull))
            {
                index--; // the name of the event (null when the code does not give one: EventId(int, string? name = null))
            }

            index--; // the id of the event
        }
        else if (index >= 0 && instructions[index].OpCode == OpCodes.Ldsfld)
        {
            index--; // the event id, a static field
        }
        else
        {
            return "Unknown";
        }

        return index >= 0 && IsConstant(instructions[index].OpCode) && instructions[index].Operand is >= 0 and <= 6
            ? Levels[(int)instructions[index].Operand]
            : "Unknown";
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

    private readonly record struct Instruction(OpCode OpCode, long Operand);

    private static List<Instruction> Decode(byte[] il)
    {
        var instructions = new List<Instruction>();
        var position = 0;
        while (position < il.Length)
        {
            var value = (short)il[position++];
            if (value == 0xFE)
            {
                value = (short)(0xFE00 | il[position++]);
            }

            if (!OpCodesByValue.TryGetValue(value, out var opCode))
            {
                break; // not IL we understand: keep what was read
            }

            long operand = 0;
            switch (opCode.OperandType)
            {
                case OperandType.InlineNone:
                    if (opCode.Value >= OpCodes.Ldc_I4_M1.Value && opCode.Value <= OpCodes.Ldc_I4_8.Value)
                    {
                        operand = opCode.Value - OpCodes.Ldc_I4_0.Value;
                    }

                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineVar:
                    position += 1;
                    break;
                case OperandType.ShortInlineI:
                    operand = (sbyte)il[position];
                    position += 1;
                    break;
                case OperandType.InlineVar:
                    position += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    position += 8;
                    break;
                case OperandType.InlineSwitch:
                    var count = BitConverter.ToInt32(il, position);
                    position += 4 + (4 * count);
                    break;
                default: // InlineI, InlineBrTarget, InlineField, InlineMethod, InlineSig, InlineString, InlineTok, InlineType, ShortInlineR
                    operand = BitConverter.ToInt32(il, position);
                    position += 4;
                    break;
            }

            instructions.Add(new Instruction(opCode, operand));
        }

        return instructions;
    }
}

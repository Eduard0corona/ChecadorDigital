using System.Xml.Linq;
using ArchUnitNET.Domain;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>The module that holds the selfies (BLK-F1-023): its two assemblies are <c>Jornada.Modules.TimeTracking</c> and its <c>.Contracts</c>.</summary>
    public const string SelfieModule = "Jornada.Modules.TimeTracking";

    /// <summary>The packages and namespaces of facial recognition services: each one and everything under it.</summary>
    private static readonly string[] FacialRoots =
    [
        "Azure.AI.Vision.Face", "Microsoft.Azure.CognitiveServices.Vision.Face", "Microsoft.ProjectOxford.Face", "Amazon.Rekognition", "AWSSDK.Rekognition",
        "Google.Cloud.Vision",
    ];

    /// <summary>The vision SDKs of the same vendors, of which only what names a face is facial (<c>Azure.AI.Vision.ImageAnalysis</c> alone is not).</summary>
    private static readonly string[] VendorVisionRoots = ["Azure.AI.Vision", "Microsoft.Azure.CognitiveServices.Vision", "Microsoft.ProjectOxford"];

    /// <summary>The port of Phase 2 (ADR-007 §5) and the one type that may use it.</summary>
    private const string FaceProviderPort = "IFaceVerificationProvider";
    private const string FaceProviderUser = "FaceVerificationEvaluator";

    /// <summary>
    /// Rule 12 (BLK-F1-023; D11, ADR-007 §5, RF-VER-008 CA2, 08 §4.2): the module that holds the selfies never reaches a facial recognition service, so a
    /// selfie cannot be sent to one. Seen on three levels, as rule 2 of the building blocks: the type dependencies of the compiled assemblies (namespace or
    /// assembly in <see cref="FacialRoots"/>, or a type whose name holds <c>Face</c> under <see cref="VendorVisionRoots"/>), their assembly references, and the
    /// <c>PackageReference</c> and <c>ProjectReference</c> items of their project files (a reference the code does not use still ships). And no type but
    /// <c>FaceVerificationEvaluator</c> (with what is nested in it) depends on a type named <c>IFaceVerificationProvider</c>, the port of Phase 2.
    /// </summary>
    /// <param name="subject">The assemblies under inspection.</param>
    /// <param name="module">The module whose assemblies are judged: its own and every <c>{module}.*</c> (the real one is <see cref="SelfieModule"/>).</param>
    public static IReadOnlyList<string> NoFacialRecognition(ArchitectureSubject subject, string module)
    {
        ArgumentNullException.ThrowIfNull(subject);
        var violations = new List<string>();
        var judged = subject.AssemblyNames.Where(name => IsInNamespace(name, module)).ToList();
        if (judged.Count == 0)
        {
            violations.Add($"R12 no assembly of {module} is under inspection, so the rule would be vacuous.");
        }

        foreach (var name in judged)
        {
            foreach (var type in subject.TypesOf(name))
            {
                foreach (var dependency in type.Dependencies)
                {
                    var target = dependency.Target;
                    if (IsFacial(target.Namespace?.FullName ?? string.Empty, target.Name) || IsFacial(ArchitectureSubject.SimpleAssemblyName(target), string.Empty))
                    {
                        violations.Add($"R12 {type.FullName} ({name}) depends on {target.FullName} of {ArchitectureSubject.SimpleAssemblyName(target)}: {FacialText}");
                    }
                    else if (target.Name == FaceProviderPort && !IsFaceProviderUser(type.FullName))
                    {
                        violations.Add($"R12 {type.FullName} ({name}) depends on {target.FullName}: only {FaceProviderUser} uses the facial port (ADR-007 §5).");
                    }
                }
            }

            foreach (var reference in subject.Assemblies.Where(a => ArchitectureSubject.NameOf(a) == name).SelectMany(a => a.GetReferencedAssemblies()))
            {
                if (reference.Name is { } referenced && IsFacial(referenced, string.Empty))
                {
                    violations.Add($"R12 {name} references the assembly {referenced}: {FacialText}");
                }
            }

            if (RepoFiles.FindProject(name) is { } projectPath)
            {
                violations.AddRange(NoFacialRecognitionOfProjectFile(name, XDocument.Load(projectPath)));
            }
        }

        return Normalize(violations);
    }

    /// <summary>Rule 12 on the items of one project file: no <c>PackageReference</c> or <c>ProjectReference</c> of a facial recognition service (names ignoring case).</summary>
    public static IReadOnlyList<string> NoFacialRecognitionOfProjectFile(string assemblyName, XDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var violations = new List<string>();
        foreach (var element in project.Descendants())
        {
            var kind = element.Name.LocalName;
            if (!kind.Equals("PackageReference", StringComparison.OrdinalIgnoreCase) && !kind.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var includeAttribute = element.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, "Include", StringComparison.OrdinalIgnoreCase));
            foreach (var include in RepoFiles.SplitItems(includeAttribute?.Value))
            {
                var reference = kind.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(include.Replace('\\', '/')) : include;
                if (IsFacial(reference, string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"R12 the project of {assemblyName} declares <{kind}> {reference}: {FacialText}");
                }
            }
        }

        return Normalize(violations);
    }

    private const string FacialText =
        "the module that holds the selfies never reaches a facial recognition service; a selfie is evidence, not biometrics (D11, ADR-007 §5, RF-VER-008 CA2, 08 §4.2).";

    private static bool IsFacial(string name, string typeName, StringComparison comparison = StringComparison.Ordinal) =>
        FacialRoots.Any(root => IsInNamespace(name, root, comparison))
        || (VendorVisionRoots.Any(root => IsInNamespace(name, root, comparison)) && $"{name}.{typeName}".Contains("Face", StringComparison.OrdinalIgnoreCase));

    private static bool IsFaceProviderUser(string typeFullName)
    {
        var simple = typeFullName.Split('.')[^1];
        return simple == FaceProviderUser || simple.StartsWith(FaceProviderUser + "+", StringComparison.Ordinal);
    }
}

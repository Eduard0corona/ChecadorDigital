using Jornada.DeviceKeys.Interop.Tests.Vectors;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// Regenerates <c>tests/vectors/envelope-v1/synthetic.json</c>. The file is a golden: it is generated ONCE and committed,
/// so this test is explicit (never part of a normal run) and also needs the environment variable
/// <c>JORNADA_REGENERATE_VECTORS=1</c>. Regenerating replaces the ephemeral key and every signature, which is only
/// appropriate when the envelope schema changes (a new <c>v</c>), and the PR must say so.
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class SyntheticVectorGenerator
{
    private const string EnableVariable = "JORNADA_REGENERATE_VECTORS";

    /// <summary>
    /// Run (from the repository root, with <c>JORNADA_REGENERATE_VECTORS=1</c> exported):
    /// <c>dotnet test --project tests/Jornada.DeviceKeys.Interop.Tests/Jornada.DeviceKeys.Interop.Tests.csproj -c Release
    /// --explicit only --filter-method "*Regenerate_synthetic_envelope_vectors*"</c>.
    /// </summary>
    [Fact(Explicit = true)]
    public void Regenerate_synthetic_envelope_vectors_when_JORNADA_REGENERATE_VECTORS_is_1()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(EnableVariable) == "1",
            $"Set {EnableVariable}=1 to overwrite the golden file tests/vectors/envelope-v1/synthetic.json.");

        var content = SyntheticVectorBuilder.Build(TimeProvider.System.GetUtcNow());
        var path = Path.Combine(VectorFile.Directory, "synthetic.json");
        Directory.CreateDirectory(VectorFile.Directory);
        File.WriteAllBytes(path, content);

        // The file just written must satisfy the schema and be discovered like any other vector file.
        var reloaded = VectorFile.Load(path);
        Assert.Equal(VectorFile.SyntheticSource, reloaded.Source);
        Assert.Equal(SyntheticVectorBuilder.PositiveCount, reloaded.Vectors.Count);
    }
}

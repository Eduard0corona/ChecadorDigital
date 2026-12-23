using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jornada.DbMigrator;

/// <summary>One permission of the user of a certificate (06 §8): an operation on a table, on some of its columns when the grant is by column.</summary>
/// <param name="Target">The table, <c>schema.Table</c> (<c>object</c> in the JSON).</param>
/// <param name="Permission">The operation: <c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c> or <c>DELETE</c>.</param>
/// <param name="Columns">The columns of a grant by column (<c>SELECT</c> or <c>UPDATE</c> only); empty for the whole table.</param>
public sealed record RetentionGrant(string Target, string Permission, IReadOnlyList<string> Columns);

/// <summary>A certificate of the inventory (ADR-IMP-015): what its user may do and why, and the procedures it signs.</summary>
/// <param name="Name">The name of the certificate and of the user created from it (<c>retention_sign_…</c>).</param>
/// <param name="Purpose">The purpose its procedures share.</param>
/// <param name="TrustScope">The scope of trust its procedures share.</param>
/// <param name="Rotation">Its rotation (today <c>PerDeployment</c>: the migrator makes a new one, with a new key, on every run).</param>
/// <param name="Permissions">The effective permissions of its user, by object and operation, and nothing else.</param>
public sealed record RetentionCertificate(string Name, string Purpose, string TrustScope, string Rotation, IReadOnlyList<RetentionGrant> Permissions);

/// <summary>A procedure of the inventory: the procedure of <c>retention</c> and the certificate that signs it.</summary>
/// <param name="Name">The procedure, <c>retention.usp_…</c>.</param>
/// <param name="Certificate">The name of its certificate.</param>
public sealed record RetentionProcedure(string Name, string Certificate);

/// <summary>
/// The inventory procedure–certificate–permissions of ADR-IMP-015 (06 §8, §9.1; resolution of the owner of 2026-12-22), as the migrator reads it from
/// <c>db/retention/inventory.json</c> embedded in this assembly, with the text of each procedure (<c>db/retention/&lt;name&gt;.sql</c>). The table of the ADR
/// is the reference that is reviewed; a test compares both.
/// </summary>
/// <remarks>
/// The permissions belong to the certificate, so the procedures that share one share its permissions, purpose, scope of trust and rotation by construction
/// (the four conditions of the owner for a shared certificate). Every name is checked here against a closed pattern before it reaches any SQL: the migrator
/// writes them into its statements (quoted), never anything else of the file.
/// </remarks>
public sealed partial class RetentionInventory
{
    /// <summary>The schema of the signed procedures (06 §8).</summary>
    public const string Schema = "retention";

    /// <summary>The prefix of every certificate of the inventory: a certificate with it that the inventory no longer lists is retired by the migrator.</summary>
    public const string CertificatePrefix = "retention_sign_";

    private const string InventoryResource = "db/retention/inventory.json";
    private const string ProcedurePrefix = "db/retention/";

    private static readonly string[] Operations = ["SELECT", "INSERT", "UPDATE", "DELETE"];

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Creates an inventory and checks it.</summary>
    /// <param name="certificates">The certificates.</param>
    /// <param name="procedures">The procedures.</param>
    /// <param name="definitions">The text of each procedure, by its name.</param>
    /// <exception cref="InvalidOperationException">The inventory is not well formed (see <see cref="Problems"/>).</exception>
    public RetentionInventory(IEnumerable<RetentionCertificate> certificates, IEnumerable<RetentionProcedure> procedures, IReadOnlyDictionary<string, string> definitions)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        ArgumentNullException.ThrowIfNull(procedures);
        ArgumentNullException.ThrowIfNull(definitions);
        Certificates = certificates.ToDictionary(static certificate => certificate.Name, StringComparer.OrdinalIgnoreCase);
        Procedures = procedures.ToDictionary(static procedure => procedure.Name, StringComparer.OrdinalIgnoreCase);
        Definitions = new Dictionary<string, string>(definitions, StringComparer.OrdinalIgnoreCase);
        var problems = Problems(Certificates, Procedures, Definitions);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The inventory of the retention procedures is not well formed (ADR-IMP-015): " + string.Join(" ", problems));
        }

        Sha256 = Digest(Certificates, Procedures, Definitions);
    }

    /// <summary>
    /// The version of the inventory for the deployment evidence (resolution of the owner of 23-dic-2026 on #515, PA-108): SHA-256, in hex, of its content in a
    /// fixed order (certificates with their permissions, procedures with their certificate, and the text of each procedure).
    /// </summary>
    public string Sha256 { get; }

    /// <summary>The certificates by name (ignoring case, as SQL Server compares names).</summary>
    public IReadOnlyDictionary<string, RetentionCertificate> Certificates { get; }

    /// <summary>The procedures by name (<c>retention.usp_…</c>, ignoring case).</summary>
    public IReadOnlyDictionary<string, RetentionProcedure> Procedures { get; }

    /// <summary>The text of each procedure (one batch that starts with <c>CREATE OR ALTER PROCEDURE</c>), by its name.</summary>
    public IReadOnlyDictionary<string, string> Definitions { get; }

    /// <summary>The inventory of <c>db/retention</c>.</summary>
    public static RetentionInventory Embedded { get; } = Load();

    private static string Digest(
        IReadOnlyDictionary<string, RetentionCertificate> certificates,
        IReadOnlyDictionary<string, RetentionProcedure> procedures,
        IReadOnlyDictionary<string, string> definitions)
    {
        var content = new StringBuilder();
        foreach (var certificate in certificates.Values.OrderBy(static certificate => certificate.Name, StringComparer.Ordinal))
        {
            content.Append("certificate\0").Append(certificate.Name).Append('\0').Append(certificate.Purpose).Append('\0').Append(certificate.TrustScope)
                .Append('\0').Append(certificate.Rotation).Append('\n');
            foreach (var grant in certificate.Permissions)
            {
                content.Append("grant\0").Append(grant.Target).Append('\0').Append(grant.Permission).Append('\0').Append(string.Join(',', grant.Columns)).Append('\n');
            }
        }

        foreach (var procedure in procedures.Values.OrderBy(static procedure => procedure.Name, StringComparer.Ordinal))
        {
            content.Append("procedure\0").Append(procedure.Name).Append('\0').Append(procedure.Certificate).Append('\n')
                .Append(definitions.TryGetValue(procedure.Name, out var text) ? text : string.Empty).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
    }

    /// <summary>Reads an inventory from the JSON of <c>inventory.json</c> and the texts of its procedures.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="definitions">The text of each procedure, by its name.</param>
    public static RetentionInventory FromJson(string json, IReadOnlyDictionary<string, string> definitions)
    {
        var document = JsonSerializer.Deserialize<Document>(json, JsonOptions) ?? throw new InvalidOperationException("inventory.json is empty.");
        return new RetentionInventory(
            (document.Certificates ?? []).Select(static pair => new RetentionCertificate(
                pair.Key,
                pair.Value.Purpose ?? string.Empty,
                pair.Value.TrustScope ?? string.Empty,
                pair.Value.Rotation ?? string.Empty,
                [.. (pair.Value.Permissions ?? []).Select(static permission => new RetentionGrant(
                    permission.Object ?? string.Empty, permission.Permission ?? string.Empty, permission.Columns ?? []))])),
            (document.Procedures ?? []).Select(static pair => new RetentionProcedure(pair.Key, pair.Value.Certificate ?? string.Empty)),
            definitions);
    }

    /// <summary>The procedures a certificate signs, in ordinal order.</summary>
    public IReadOnlyList<RetentionProcedure> SignedBy(string certificate) =>
        [.. Procedures.Values.Where(procedure => string.Equals(procedure.Certificate, certificate, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static procedure => procedure.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Whether the objects (and columns) the user of a certificate needs all exist: a procedure is deployed only then, like a table of
    /// <c>table-classes.json</c> listed ahead of its block. The migrator registers every module, so in a deployment all of them exist.
    /// </summary>
    public static bool IsDeployable(RetentionCertificate certificate, IReadOnlyDictionary<string, TableShape> catalog)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(catalog);
        return certificate.Permissions.All(permission => catalog.TryGetValue(permission.Target, out var shape)
            && permission.Columns.All(column => shape.Columns.Contains(column, StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>Splits <c>schema.Name</c>.</summary>
    internal static (string Schema, string Name) Split(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        return (name[..dot], name[(dot + 1)..]);
    }

    private static List<string> Problems(
        IReadOnlyDictionary<string, RetentionCertificate> certificates,
        IReadOnlyDictionary<string, RetentionProcedure> procedures,
        IReadOnlyDictionary<string, string> definitions)
    {
        var problems = new List<string>();
        foreach (var certificate in certificates.Values)
        {
            if (!certificate.Name.StartsWith(CertificatePrefix, StringComparison.Ordinal) || !Identifier().IsMatch(certificate.Name))
            {
                problems.Add($"The certificate '{certificate.Name}' is not named {CertificatePrefix}<letters, digits or _>.");
            }

            if (string.IsNullOrWhiteSpace(certificate.Purpose) || string.IsNullOrWhiteSpace(certificate.TrustScope) || string.IsNullOrWhiteSpace(certificate.Rotation))
            {
                problems.Add($"The certificate '{certificate.Name}' lacks its purpose, scope of trust or rotation.");
            }

            if (certificate.Permissions.Count == 0)
            {
                problems.Add($"The certificate '{certificate.Name}' has no permission: a procedure that needs none needs no signature.");
            }

            foreach (var permission in certificate.Permissions)
            {
                if (!QualifiedName().IsMatch(permission.Target) || !Operations.Contains(permission.Permission, StringComparer.Ordinal)
                    || permission.Columns.Any(column => !Identifier().IsMatch(column))
                    || (permission.Columns.Count > 0 && permission.Permission is not ("SELECT" or "UPDATE")))
                {
                    problems.Add($"The certificate '{certificate.Name}' has a permission that is not an operation of {string.Join(", ", Operations)} on schema.Table (by column, only SELECT or UPDATE).");
                }
            }

            var keys = certificate.Permissions.Select(static permission => permission.Target.ToUpperInvariant() + "|" + permission.Permission).ToList();
            if (keys.Count != keys.Distinct(StringComparer.Ordinal).Count())
            {
                problems.Add($"The certificate '{certificate.Name}' lists the same operation on the same object twice.");
            }

            if (!procedures.Values.Any(procedure => string.Equals(procedure.Certificate, certificate.Name, StringComparison.OrdinalIgnoreCase)))
            {
                problems.Add($"The certificate '{certificate.Name}' signs no procedure.");
            }
        }

        foreach (var procedure in procedures.Values)
        {
            if (!QualifiedName().IsMatch(procedure.Name) || !procedure.Name.StartsWith(Schema + ".usp_", StringComparison.Ordinal))
            {
                problems.Add($"The procedure '{procedure.Name}' is not {Schema}.usp_<letters, digits or _>.");
            }

            if (!certificates.ContainsKey(procedure.Certificate))
            {
                problems.Add($"The procedure '{procedure.Name}' names the certificate '{procedure.Certificate}', which the inventory does not list.");
            }

            if (!definitions.TryGetValue(procedure.Name, out var definition) || !definition.Contains("CREATE OR ALTER PROCEDURE " + procedure.Name, StringComparison.Ordinal))
            {
                problems.Add($"The procedure '{procedure.Name}' has no text db/retention/<name>.sql that creates it with CREATE OR ALTER PROCEDURE {procedure.Name}.");
            }
        }

        return problems;
    }

    private static RetentionInventory Load()
    {
        var assembly = typeof(RetentionInventory).Assembly;
        var definitions = assembly.GetManifestResourceNames()
            .Where(static name => name.StartsWith(ProcedurePrefix, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .ToDictionary(
                static name => Schema + "." + name[ProcedurePrefix.Length..^".sql".Length],
                name => Read(assembly, name),
                StringComparer.OrdinalIgnoreCase);
        return FromJson(Read(assembly, InventoryResource), definitions);
    }

    private static string Read(System.Reflection.Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is not embedded in the migrator.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*\\.[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex QualifiedName();

    private sealed record Document(Dictionary<string, CertificateDocument>? Certificates, Dictionary<string, ProcedureDocument>? Procedures);

    private sealed record CertificateDocument(string? Purpose, string? TrustScope, string? Rotation, List<PermissionDocument>? Permissions);

    private sealed record PermissionDocument(string? Object, string? Permission, List<string>? Columns);

    private sealed record ProcedureDocument(string? Certificate);
}

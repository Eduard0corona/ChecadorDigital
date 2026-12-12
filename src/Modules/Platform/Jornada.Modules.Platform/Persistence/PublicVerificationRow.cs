namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of <c>plat.PublicVerificationRecord</c> (06 ENT-PublicVerificationRecord; BLK-F1-031 part 31d): the public registry of the codes of verification
/// that <c>/verify</c> answers without a session. It has a tenant but no row-level security (06 §4.2: the page of verification reads it across tenants), so
/// only its permissions limit it (<c>db/security/060_platform.sql</c>), and nothing personal: the legal name only of a persona moral.
/// </summary>
internal sealed class PublicVerificationRow
{
    public string Code { get; set; } = string.Empty;

    public Guid TenantId { get; set; }

    public Guid ExportJobId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public byte[] ManifestSha256 { get; set; } = [];

    public string? EmployerLegalName { get; set; }

    public int RecordCount { get; set; }

    public DateTime GeneratedAtUtc { get; set; }

    public DateTime? ExpiresAtUtc { get; set; }

    public DateTime? RevokedAtUtc { get; set; }
}

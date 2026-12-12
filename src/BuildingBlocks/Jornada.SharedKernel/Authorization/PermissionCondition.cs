namespace Jornada.SharedKernel.Authorization;

/// <summary>What a grant needs besides the role and its scope (07 §2.3).</summary>
public enum PermissionCondition
{
    /// <summary>Nothing else.</summary>
    None,

    /// <summary>An explicit grant to see sensitive data (<c>org.SensitiveDataGrant</c>, 08 §4.7, PRV-032): "+ grant".</summary>
    SensitiveDataGrant,

    /// <summary>Only when it was granted to that person (the authority export of the auditor: "si se otorga").</summary>
    ExplicitGrant,

    /// <summary>Only when the policy of the company allows it (a manager proposes corrections: "si política").</summary>
    CompanyPolicy,

    /// <summary>Only the entries about devices (the audit log for the device administrator).</summary>
    DeviceEntriesOnly,
}

using System.Text.RegularExpressions;

namespace Jornada.SharedKernel.Authorization;

/// <summary>
/// A fine permission (05 §8.5), such as <c>Punch.Record</c> or <c>Timesheet.View</c>: what an endpoint requires and the contract publishes in
/// <c>x-permission</c> (07 §1). Its code is stored in <c>plat.RolePermission.Permission</c> (at most 96 characters).
/// </summary>
public readonly partial record struct PermissionCode
{
    private const int MaxLength = 96;

    /// <summary>A permission with a code of the form <c>Area.Action</c> (PascalCase segments separated by dots).</summary>
    /// <exception cref="ArgumentException">The code does not have that form or is longer than 96 characters.</exception>
    public PermissionCode(string code)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        if (code.Length > MaxLength || !CodePattern().IsMatch(code))
        {
            throw new ArgumentException($"A permission is written Area.Action in PascalCase, at most {MaxLength} characters.", nameof(code));
        }

        Value = code;
    }

    /// <summary>The code, such as <c>Punch.Record</c>.</summary>
    public string Value { get; }

    /// <inheritdoc />
    public override string ToString() => Value;

    [GeneratedRegex("^[A-Z][A-Za-z]*(\\.[A-Z][A-Za-z]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}

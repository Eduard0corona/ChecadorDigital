using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>Passwords known to be breached or too common (SEC-023), checked locally: the password never leaves the host.</summary>
internal interface IBreachedPasswords
{
    /// <summary>Whether the password is on the list.</summary>
    bool Contains(string password);
}

/// <summary>
/// The local list: the SHA-1 of each breached password (uppercase hex, one per line; the <c>HASH:count</c> lines of the usual downloadable sets work too) from
/// the file of <see cref="PathKey"/>, plus a short built-in list of obvious passwords written for this code (no third-party data).
/// </summary>
/// <remarks>
/// <para>PREGUNTA ABIERTA (BLK-F0-006 parte 2): which breached-password set to deploy and under which license; none is listed in 05 §3.4.1. SUPUESTO: until
/// the owner decides, only the built-in list applies (the file is optional), so the check is weaker than SEC-023 asks but never absent.</para>
/// <para>The list lives in memory, about 40 bytes per entry (the first 128 bits of each SHA-1): a few million entries fit; the complete public sets (close to
/// a billion) need another structure (a binary search over the sorted file on disk), to choose together with the set. The list is loaded when the host
/// starts, so a wrong path fails the deployment instead of a request.</para>
/// </remarks>
internal sealed class LocalBreachedPasswords : IBreachedPasswords
{
    /// <summary>The configuration key of the path of the file.</summary>
    public const string PathKey = "Identity:BreachedPasswords:Path";

    // Obvious choices, Spanish and English, at least 8 characters (shorter ones are refused by length anyway).
    private static readonly string[] BuiltIn =
    [
        "12345678", "123456789", "1234567890", "87654321", "11111111", "00000000", "12341234", "11223344", "123123123",
        "password", "password1", "passw0rd", "contraseña", "contrasena", "contraseña1", "contrasena1", "qwertyui", "qwerty123", "asdfghjk",
        "iloveyou", "teamo123", "tequiero", "mexico123", "mexico2026", "jornada1", "jornada123", "checador", "checador1", "bienvenido",
        "bienvenido1", "administrador", "admin123", "admin1234", "abcdefgh", "abc12345", "america1", "chivas123", "futbol123",
    ];

    private readonly HashSet<UInt128> _hashes;

    private LocalBreachedPasswords(IEnumerable<UInt128> hashes) => _hashes = [.. hashes];

    public static LocalBreachedPasswords FromConfiguration(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        IEnumerable<UInt128> hashes = BuiltIn.Select(Hash);
        if (configuration[PathKey] is { Length: > 0 } path)
        {
            var file = Path.IsPathRooted(path) ? path : Path.Combine(environment.ContentRootPath, path);
            hashes = hashes.Concat(File.ReadLines(file)
                .Select(static line => line.Split(':', 2)[0].Trim())
                .Where(static hash => hash.Length == 40)
                .Select(static hash => Prefix(Convert.FromHexString(hash))));
        }

        return new LocalBreachedPasswords(hashes);
    }

    public bool Contains(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return _hashes.Contains(Hash(password)) || _hashes.Contains(Hash(password.ToLowerInvariant()));
    }

#pragma warning disable CA5350 // SHA-1 is the format of the breached-password sets; it identifies a password, it protects nothing.
    private static UInt128 Hash(string password) => Prefix(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
#pragma warning restore CA5350

    // The first 128 of the 160 bits: a collision between two passwords of the list is irrelevant, and it takes half the memory of the hex text.
    private static UInt128 Prefix(byte[] sha1) => System.Buffers.Binary.BinaryPrimitives.ReadUInt128BigEndian(sha1);
}

/// <summary>Refuses a password on the breached list (SEC-023) with a generic message: it never says which list or where it appeared.</summary>
internal sealed class BreachedPasswordValidator(IBreachedPasswords breached) : IPasswordValidator<JornadaUser>
{
    public const string ErrorCode = "BreachedPassword";

    public Task<IdentityResult> ValidateAsync(UserManager<JornadaUser> manager, JornadaUser user, string? password) =>
        Task.FromResult(password is not null && breached.Contains(password)
            ? IdentityResult.Failed(new IdentityError { Code = ErrorCode, Description = "Esa contraseña es muy común o apareció en filtraciones de datos. Elige otra." })
            : IdentityResult.Success);
}

/// <summary>Loads the breached-password list when the host starts (instead of on the first password change).</summary>
internal sealed class BreachedPasswordsWarmUp(IBreachedPasswords breached) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(breached);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

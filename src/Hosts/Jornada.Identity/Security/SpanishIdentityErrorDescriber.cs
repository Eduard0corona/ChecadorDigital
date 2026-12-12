using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>The messages of Identity that reach a person, in es-MX (UX-130): passwords, links and e-mails. The codes stay those of Identity.</summary>
internal sealed class SpanishIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError PasswordTooShort(int length) =>
        new() { Code = nameof(PasswordTooShort), Description = $"La contraseña debe tener al menos {length} caracteres (se recomiendan 15 o más)." };

    public override IdentityError PasswordMismatch() => new() { Code = nameof(PasswordMismatch), Description = "La contraseña no es correcta." };

    public override IdentityError InvalidToken() => new() { Code = nameof(InvalidToken), Description = "El enlace no es válido o ya venció. Pide uno nuevo." };

    public override IdentityError DuplicateEmail(string email) =>
        new() { Code = nameof(DuplicateEmail), Description = "Ya hay una cuenta con ese correo electrónico." };

    public override IdentityError ConcurrencyFailure() =>
        new() { Code = nameof(ConcurrencyFailure), Description = "La cuenta cambió mientras se guardaba. Inténtalo de nuevo." };

    public override IdentityError DefaultError() => new() { Code = nameof(DefaultError), Description = "No pudimos completar la operación. Inténtalo de nuevo." };
}

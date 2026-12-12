namespace Jornada.Modules.Platform.Contracts.Exports;

/// <summary>
/// A published version of an authority export template whose stored definition no longer fits the vocabulary of this deployment
/// (<see cref="IAuthorityExportTemplates.FindAsync"/>): a defect of the catalogue, never a transient failure, so generating with it again fails again.
/// Its own type, so that a reader tells it apart from the <see cref="InvalidOperationException"/> in which EF Core wraps a transient failure of SQL.
/// The message carries the code and the version of the template, never a value of a tenant.
/// </summary>
public sealed class AuthorityExportTemplateUnfitException : Exception
{
    /// <summary>Creates the exception.</summary>
    public AuthorityExportTemplateUnfitException()
        : base("The definition of an authority export template no longer fits the vocabulary of this deployment.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public AuthorityExportTemplateUnfitException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    public AuthorityExportTemplateUnfitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

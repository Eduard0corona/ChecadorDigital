namespace Jornada.Infrastructure.Jobs;

/// <summary>A job that is not a platform job carries no <c>TenantId</c> argument (ADR-012 point 3, 05 §4.3): it fails without running and without retries.</summary>
public sealed class JobWithoutTenantException : Exception
{
    /// <summary>Creates the exception.</summary>
    public JobWithoutTenantException()
        : base("The job carries no TenantId argument: every job runs inside one tenant, except the platform jobs (ADR-012, 05 §4.3).")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public JobWithoutTenantException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    public JobWithoutTenantException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

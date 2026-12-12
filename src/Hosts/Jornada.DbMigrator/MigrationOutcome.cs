namespace Jornada.DbMigrator;

/// <summary>How the run ended. <c>Program</c> turns it into the exit code of the process: non-zero when the run failed, so the deployment stops (ADR-016).</summary>
public sealed class MigrationOutcome
{
    /// <summary>Whether the run failed (a gate, a migration, a script, a connection, a missing connection string).</summary>
    public bool Failed { get; internal set; }

    /// <summary>The exit code of the process: 0 on success, 1 on failure.</summary>
    public int ExitCode => Failed ? 1 : 0;
}

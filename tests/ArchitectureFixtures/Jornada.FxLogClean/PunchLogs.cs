using Jornada.SharedKernel;
using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Compliance.Classification;
using Microsoft.Extensions.Logging;

namespace Jornada.FxLogClean;

/// <summary>A classification of a module's own, derived from the one of Microsoft.Extensions.Compliance (any such attribute counts).</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field)]
internal sealed class FxClassifiedAttribute : DataClassificationAttribute
{
    public FxClassifiedAttribute()
        : base(new DataClassification("Fx", "Classified"))
    {
    }
}

/// <summary>A kind.</summary>
public enum FxKind
{
    /// <summary>A kind.</summary>
    One,
}

/// <summary>
/// A summary whose properties are classified one by one, logged through <c>[LogProperties(Transitive = true)]</c>: only then does the generator log the nested object member by
/// member and apply its inner classification (without Transitive it would write <c>ClassifiedAddress { Street = ... }</c> in the clear).
/// </summary>
/// <param name="Name">Personal data.</param>
/// <param name="Employee">A pseudonymized identifier.</param>
/// <param name="Count">A number: it cannot identify anybody.</param>
/// <param name="Address">A nested object whose properties are classified.</param>
internal sealed record ClassifiedSummary(
    [property: PersonalData] string Name,
    [property: PseudonymizedId] Guid Employee,
    int Count,
    ClassifiedAddress Address);

/// <summary>A nested object of <see cref="ClassifiedSummary"/>.</summary>
/// <param name="Street">Personal data.</param>
internal sealed record ClassifiedAddress([property: PersonalData] string Street);

internal sealed partial class PunchLogs(ILogger<PunchLogs> logger)
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Punch of {Email}")]
    public partial void EmailLogged([PersonalData] string email);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Worker {Employee} {Raw}")]
    public partial void WorkerLogged([PseudonymizedId] EmployeeId employee, [PseudonymizedId] Guid raw);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "At {Latitude} {Longitude} {Accuracy} {Optional}")]
    public partial void LocationLogged([PersonalData] double latitude, [PersonalData] decimal longitude, [FxClassified] float accuracy, [PseudonymizedId] Guid? optional);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Related {Ids}")]
    public partial void ManyLogged([PseudonymizedId] IReadOnlyList<Guid> ids);

#pragma warning disable EXTEXP0003 // Fixture de R8: Transitive es experimental en Microsoft.Extensions.Telemetry.Abstractions y la regla debe leerlo.
    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Summary")]
    public partial void SummaryLogged([LogProperties(Transitive = true)] ClassifiedSummary summary);
#pragma warning restore EXTEXP0003

    [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "Mixed {Kind} {Token} {Count}")]
    public partial void MixedLogged([FxClassified] string kind, [SensitiveData] string token, int count);

    [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "Plain {Count} {Flag} {Kind}")]
    public partial void PlainLogged(int count, bool flag, FxKind kind);

    [LoggerMessage(EventId = 8, Level = LogLevel.Warning, Message = "Failed")]
    public partial void FailureLogged(Exception exception);

    [LoggerMessage(EventId = 9, Level = LogLevel.Information, Message = "Static {Kind}")]
    public static partial void StaticLogged(ILogger logger, [FxClassified] string kind);
}

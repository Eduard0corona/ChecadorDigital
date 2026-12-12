using Jornada.SharedKernel;

namespace Jornada.Application.Tests;

// Types that the assembly scan of AddJornadaApplication must find (or ignore). Every handler class in this assembly is picked up
// by a scan of it, so the handlers of the other tests are lambdas registered by hand and never classes.

internal sealed record ScanCommand(string Name) : ICommand<string>;

internal sealed record ScanQuery(string Name) : IQuery<string>;

internal sealed record ScanBothCommand : ICommand<int>;

internal sealed record ScanBothQuery : IQuery<int>;

internal abstract record AbstractScanCommand : ICommand<string>;

internal sealed record GenericScanCommand<T>(T Value) : ICommand<string>;

/// <summary>Public on purpose: the dynamic assembly of the duplicate-handler test must be able to see it.</summary>
public sealed record DuplicatedCommand : ICommand<string>;

internal sealed class ScanCommandHandler : ICommandHandler<ScanCommand, string>
{
    private readonly Guid _instanceId = Guid.NewGuid();

    public Task<Result<string>> Handle(ScanCommand command, CancellationToken cancellationToken) =>
        Task.FromResult<Result<string>>($"scanned:{command.Name}:{_instanceId}");
}

internal sealed class ScanQueryHandler : IQueryHandler<ScanQuery, string>
{
    public Task<Result<string>> Handle(ScanQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<Result<string>>($"found:{query.Name}");
}

internal sealed class ScanBothHandler : ICommandHandler<ScanBothCommand, int>, IQueryHandler<ScanBothQuery, int>
{
    public Task<Result<int>> Handle(ScanBothCommand command, CancellationToken cancellationToken) => Task.FromResult<Result<int>>(1);

    public Task<Result<int>> Handle(ScanBothQuery query, CancellationToken cancellationToken) => Task.FromResult<Result<int>>(2);
}

internal sealed class ScanNameRequiredValidator : IValidator<ScanCommand>
{
    public IReadOnlyList<Error> Validate(ScanCommand instance) =>
        string.IsNullOrWhiteSpace(instance.Name) ? [Error.InvalidField("name", "NameRequired", "El nombre es obligatorio.")] : [];
}

internal sealed class ScanNameLengthValidator : IValidator<ScanCommand>
{
    public IReadOnlyList<Error> Validate(ScanCommand instance) =>
        instance.Name.Length > 10 ? [Error.InvalidField("name", "NameTooLong", "El nombre es demasiado largo.")] : [];
}

internal abstract class AbstractScanHandler : ICommandHandler<AbstractScanCommand, string>
{
    public abstract Task<Result<string>> Handle(AbstractScanCommand command, CancellationToken cancellationToken);
}

internal sealed class GenericScanHandler<T> : ICommandHandler<GenericScanCommand<T>, string>
{
    public Task<Result<string>> Handle(GenericScanCommand<T> command, CancellationToken cancellationToken) =>
        Task.FromResult<Result<string>>("generic");
}

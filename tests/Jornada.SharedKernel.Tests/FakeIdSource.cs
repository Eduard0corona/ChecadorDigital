using Microsoft.Extensions.Time.Testing;

namespace Jornada.SharedKernel.Tests;

/// <summary>Creates ids from a fake clock that moves one millisecond per id, so every id differs and ordering is predictable.</summary>
internal sealed class FakeIdSource
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero));

    public EmployeeId NewEmployeeId() => EmployeeId.New(Tick());

    public TenantId NewTenantId() => TenantId.New(Tick());

    private FakeTimeProvider Tick()
    {
        _time.Advance(TimeSpan.FromMilliseconds(1));
        return _time;
    }
}

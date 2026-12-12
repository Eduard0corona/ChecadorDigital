namespace Jornada.Application.Tests;

/// <summary>Thread-safe ordered log of what happened during a dispatch, to assert the order of the pipeline.</summary>
internal sealed class Probe
{
    private readonly List<string> _events = [];

    public IReadOnlyList<string> Events
    {
        get
        {
            lock (_events)
            {
                return [.. _events];
            }
        }
    }

    public void Add(string name)
    {
        lock (_events)
        {
            _events.Add(name);
        }
    }
}

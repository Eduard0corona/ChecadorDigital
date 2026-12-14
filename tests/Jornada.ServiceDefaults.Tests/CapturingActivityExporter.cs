using System.Collections.Concurrent;
using System.Diagnostics;
using OpenTelemetry;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The span sink of the tests, in the position a real trace exporter takes. A span is exported on the thread that ends it (a simple processor), and
/// spans of the host can still end on another thread while a test reads the ones already captured (a failed start, a connection that closes), so they
/// go to a <see cref="ConcurrentQueue{T}"/>: reading it is a snapshot and never meets "Collection was modified", which the <see cref="List{T}"/> of
/// <c>AddInMemoryExporter</c> did.
/// </summary>
/// <param name="sink">Where the exported spans go.</param>
internal sealed class CapturingActivityExporter(ConcurrentQueue<Activity> sink) : BaseExporter<Activity>
{
    public override ExportResult Export(in Batch<Activity> batch)
    {
        foreach (var activity in batch)
        {
            sink.Enqueue(activity);
        }

        return ExportResult.Success;
    }
}

using Jornada.SharedKernel.Telemetry;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The span capture of the tests themselves (BLK-F0-003). A span is exported on the thread that ends it, and spans of the host (the server span
/// of a request, which ends after the response reached the client) can end while a test reads what was captured. With the <c>List</c> of
/// <c>AddInMemoryExporter</c> the read failed now and then with "Collection was modified" (SEC-047, case <c>framework-with-handler</c>).
/// </summary>
public sealed class TelemetryCaptureTests
{
    [Fact]
    public async Task Spans_ended_on_another_thread_while_a_test_reads_the_capture_never_break_the_read_and_are_all_kept()
    {
        const int readsWhileExporting = 50;
        const int maxSpans = 100_000;
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(capture: capture));

        // The producer keeps ending spans until the reader has finished that many full reads (or a cap, to bound memory), and the reader starts
        // once the first span was exported, so the reads run while spans are being exported.
        var completedReads = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var producer = Task.Run(
            () =>
            {
                var produced = 0;
                while (Volatile.Read(ref completedReads) < readsWhileExporting && produced < maxSpans)
                {
                    using (JornadaSpans.Start("capture.race"))
                    {
                    }

                    produced++;
                    started.TrySetResult();
                }

                return produced;
            },
            TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        do
        {
            // A full read through the enumerator, as the assertions of a test make (SEC-047 walks the capture with foreach). LINQ is not enough:
            // Count over a List reads its span and skips the check that throws "Collection was modified".
            var seen = 0;
            foreach (var activity in capture.Activities)
            {
                if (activity.OperationName == "capture.race")
                {
                    seen++;
                }
            }

            seen.ShouldBeLessThanOrEqualTo(maxSpans);
            Interlocked.Increment(ref completedReads);
        }
        while (!producer.IsCompleted);

        var produced = await producer;
        produced.ShouldBeGreaterThan(0, "control: the producer ended spans while the capture was read");
        capture.Activities.Count(activity => activity.OperationName == "capture.race")
            .ShouldBe(produced, "every span ended was exported, and captured, exactly once");
    }
}

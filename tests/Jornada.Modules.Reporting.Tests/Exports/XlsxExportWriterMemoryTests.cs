using System.Globalization;
using System.Runtime.CompilerServices;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Exports.ExportRows;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The collection of <see cref="XlsxExportWriterMemoryTests"/>: it runs alone, after the others, since it measures the managed heap of the whole process.
/// </summary>
[CollectionDefinition(nameof(MeasuresTheHeap), DisableParallelization = true)]
public sealed class MeasuresTheHeap;

/// <summary>
/// The XLSX of an export is written as its rows are read (BLK-F1-029 part 29h-1, 05 §11.4: "streaming a Blob"): a file of tens of thousands of workdays,
/// whose rows the source makes as they are asked for (no copy of them lives outside the writer), goes to a stream that only counts its bytes, while the
/// source measures, every 10,000 rows, the managed heap that is still reachable and the bytes already written. What the writer holds does not grow with
/// the rows, and the bytes leave as the rows arrive.
/// </summary>
[Collection(nameof(MeasuresTheHeap))]
public sealed class XlsxExportWriterMemoryTests
{
    private const int Rows = 60_000;

    private const int Every = 10_000;

    /// <summary>The heap the writer may hold at any point: the buffers of the sheet and of the ZIP, far below the rows or the file.</summary>
    private const long MaxHeld = 8L << 20;

    /// <summary>What the heap may grow from the first measure to the last: far less than the 50,000 rows between them.</summary>
    private const long MaxGrowth = 256L << 10;

    private static readonly ExportFileDefinition File = new(
        "jornadas",
        ExportVocabulary.Workdays,
        ExportFileFormat.Xlsx,
        ',',
        null,
        [
            new ExportColumnDefinition("employer.rfc", "RFC"),
            new ExportColumnDefinition("workSite.name", "Centro"),
            new ExportColumnDefinition("employee.number", "Número"),
            new ExportColumnDefinition("employee.name", "Nombre"),
            new ExportColumnDefinition("workday.date", "Fecha", ExportColumnFormat.DayMonthYear),
            new ExportColumnDefinition("workday.start", "Inicio"),
            new ExportColumnDefinition("workday.endLocal", "Fin local"),
            new ExportColumnDefinition("workday.effectiveMinutes", "Minutos"),
            new ExportColumnDefinition("workday.ordinaryMinutes", "Ordinarias", ExportColumnFormat.HoursAndMinutes),
            new ExportColumnDefinition("workday.exempt", "Exento"),
            new ExportColumnDefinition("workday.noAgreement", "Sin convenio", ExportColumnFormat.YesNo),
            new ExportColumnDefinition("workday.flags", "Banderas"),
        ]);

    [Fact]
    public async Task The_heap_the_writer_holds_does_not_grow_with_the_rows_and_the_bytes_leave_as_the_rows_arrive()
    {
        var layout = ExportLayout.For(File, includeSensitive: false);

        // A first file leaves in the shared array pool of the runtime the buffers that MiniExcel and the ZIP rent, which the second one reuses (they do
        // not grow with the rows); the second one is measured.
        await XlsxExportWriter.WriteAsync(new CountingStream(), layout, Workdays(Every, null, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        var output = new CountingStream();
        List<(long Held, long Written)> measures = [];
        var baseline = GC.GetTotalMemory(forceFullCollection: true);

        var count = await XlsxExportWriter.WriteAsync(
            output, layout, Workdays(Rows, () => measures.Add((GC.GetTotalMemory(forceFullCollection: true) - baseline, output.Written)), TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken);

        count.ShouldBe(Rows);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Rows} rows, {output.Written:N0} bytes; held (bytes) and written (bytes) every {Every} rows: {string.Join("; ", measures)}"));
        measures.Count.ShouldBe(Rows / Every);
        measures.ShouldAllBe(static measure => measure.Held < MaxHeld, "the writer keeps neither the rows nor the file");
        (measures[^1].Held - measures[0].Held).ShouldBeLessThan(MaxGrowth, "what it holds after 60,000 rows is what it held after 10,000");
        measures.Select(static measure => measure.Written).ShouldBeInOrder(SortDirection.Ascending);
        measures[0].Written.ShouldBeGreaterThan(0, "the first rows already left");
        measures[^1].Written.ShouldBeGreaterThan(output.Written * 3 / 4, "by the last 10,000 rows, most of the file already left");
        output.Written.ShouldBeGreaterThan(MaxHeld / 4, "control: the file is not a few bytes");
    }

    // The workdays of the file, each made when it is asked for; every 10,000 of them, before the next, it measures.
    private static async IAsyncEnumerable<IExportRow> Workdays(int rows, Action? measure, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var start = Instant.FromUtc(2027, 1, 4, 15, 0);
        for (var index = 0; index < rows; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index > 0 && index % Every == 0)
            {
                measure?.Invoke();
            }

            yield return new Workday(index, start + Duration.FromDays(index % 365));
        }

        measure?.Invoke();
        await Task.CompletedTask;
    }

    private sealed class Workday(int index, Instant start) : IExportRow
    {
        public object? Value(string key) => key switch
        {
            "employer.rfc" => "CNO010101AB1",
            "workSite.name" => "Planta Monterrey",
            "employee.number" => string.Create(CultureInfo.InvariantCulture, $"{index / 250:00000}"),
            "employee.name" => string.Create(CultureInfo.InvariantCulture, $"Persona trabajadora {index / 250}"),
            "workday.date" => start.InZone(MexicoCity).Date,
            "workday.start" => start.InZone(MexicoCity),
            "workday.endLocal" => (start + Duration.FromHours(9)).InZone(Tijuana),
            "workday.effectiveMinutes" => 480 + (index % 60),
            "workday.ordinaryMinutes" => 480,
            "workday.exempt" => index % 7 == 0,
            "workday.noAgreement" => false,
            "workday.flags" => index % 3 == 0 ? Flagged : Unflagged,
            _ => throw new KeyNotFoundException(key),
        };

        private static readonly string[] Flagged = ["Provisional"];

        private static readonly string[] Unflagged = [];
    }

    /// <summary>The upload as the writer sees it: it only goes forward, and it keeps nothing but the count of its bytes.</summary>
    private sealed class CountingStream : Stream
    {
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Written += count;

        public override void Write(ReadOnlySpan<byte> buffer) => Written += buffer.Length;

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Written += count;
            return Task.CompletedTask;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Written += buffer.Length;
            return ValueTask.CompletedTask;
        }
    }
}

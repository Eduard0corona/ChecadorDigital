using System.Diagnostics;
using System.Diagnostics.Metrics;
using Jornada.Application;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// PRV-002 / review findings 5.1, 6.3, 7.0, end to end: the dispatcher of <c>AddJornadaApplication</c> and the pipeline of
/// <c>AddServiceDefaults</c> are composed the way a host does it, requests go through the REAL decorators, and what the metric
/// exporters receive is inspected. Until the vocabulary was unified, the decorator emitted <c>type</c> and <c>result</c> while the
/// pipeline only let <c>command.type</c>, <c>query.type</c> and <c>outcome</c> through, so every dispatcher metric left the process
/// with no tag at all and nothing noticed.
/// </summary>
public sealed class DispatcherTelemetryTests
{
    private const string Curp = "TEST800101HDFABC09";
    private static readonly Counter<long> PunchReceived = JornadaTelemetry.Meter.CreateCounter<long>("punch.received");

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_DispatcherMetricsReachTheExporterWithTheirTypeAndOutcomeTags()
    {
        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder(capture: capture);
        builder.Services.AddJornadaApplication(typeof(DispatcherTelemetryTests).Assembly);
        builder.Services.AddPassThroughUnitOfWork();
        await using var app = await TestApp.StartAsync(builder);

        using (var scope = app.Services.CreateScope())
        {
            var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            (await dispatcher.Send(new RecordPunchCommand(Curp), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
            (await dispatcher.Send(new RejectedPunchCommand(Curp), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeFalse();
            (await dispatcher.Query(new GetPunchQuery(Curp), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        capture.Flush(app.Services);

        // Counters and histograms of commands and queries, by the type and the outcome of each request.
        AssertSeries(capture, "command.handled", JornadaTelemetry.Tags.CommandType, typeof(RecordPunchCommand), JornadaTelemetry.Outcomes.Success);
        AssertSeries(capture, "command.duration", JornadaTelemetry.Tags.CommandType, typeof(RecordPunchCommand), JornadaTelemetry.Outcomes.Success);
        AssertSeries(capture, "command.handled", JornadaTelemetry.Tags.CommandType, typeof(RejectedPunchCommand), JornadaTelemetry.Outcomes.Failure);
        AssertSeries(capture, "query.handled", JornadaTelemetry.Tags.QueryType, typeof(GetPunchQuery), JornadaTelemetry.Outcomes.Success);
        AssertSeries(capture, "query.duration", JornadaTelemetry.Tags.QueryType, typeof(GetPunchQuery), JornadaTelemetry.Outcomes.Success);

        // Every tag of every dispatcher metric that left the pipeline is on the list, and the data of the request is nowhere.
        var dispatcherPoints = PointsOf(capture, name => name is "command.handled" or "command.duration" or "query.handled" or "query.duration");
        dispatcherPoints.ShouldNotBeEmpty();
        foreach (var tags in dispatcherPoints)
        {
            foreach (var tag in tags)
            {
                JornadaTelemetry.AllowedTagNames.ShouldContain(tag.Key);
                (tag.Value ?? string.Empty).ShouldNotContain(Curp);
            }
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ATagOutsideTheListSentByAModuleInsideTheRealPipelineIsNotExported()
    {
        // The handler runs inside the dispatcher decorators and records a metric of the shared meter with a personal-data tag, the
        // way a careless module could. The pipeline keeps the tag on the list ("channel") and drops the one that is not.
        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder(capture: capture);
        builder.Services.AddJornadaApplication(typeof(DispatcherTelemetryTests).Assembly);
        builder.Services.AddPassThroughUnitOfWork();
        await using var app = await TestApp.StartAsync(builder);

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecordPunchCommand(Curp), TestContext.Current.CancellationToken);
        }

        capture.Flush(app.Services);

        var received = PointsOf(capture, name => name == "punch.received");
        received.ShouldNotBeEmpty("the handler must have recorded its metric");
        var tagKeys = received.SelectMany(tags => tags.Keys).Distinct().ToList();
        tagKeys.ShouldContain(JornadaTelemetry.Tags.Channel);
        tagKeys.ShouldNotContain("employee.curp");
        received.SelectMany(tags => tags.Values).Select(value => value ?? string.Empty).ShouldNotContain(Curp);
    }

    /// <summary>The tags (name to text) of every exported data point of the metrics whose name is accepted.</summary>
    private static List<Dictionary<string, string?>> PointsOf(TelemetryCapture capture, Func<string, bool> accept)
    {
        var points = new List<Dictionary<string, string?>>();
        foreach (var metric in capture.Metrics.Where(metric => accept(metric.Name)))
        {
            foreach (var point in metric.MetricPoints)
            {
                var tags = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (var tag in point.Tags)
                {
                    tags[tag.Key] = Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture);
                }

                points.Add(tags);
            }
        }

        return points;
    }

    private static void AssertSeries(TelemetryCapture capture, string metricName, string typeTag, Type requestType, string outcome)
    {
        var points = PointsOf(capture, name => name == metricName).Where(tags => tags.GetValueOrDefault(typeTag) == requestType.FullName).ToList();

        points.ShouldNotBeEmpty($"{metricName} for {requestType.Name} must be exported WITH its '{typeTag}' tag");
        foreach (var tags in points)
        {
            tags.Keys.Order().ShouldBe(new[] { typeTag, JornadaTelemetry.Tags.Outcome }.Order(), $"{metricName}: exactly the type and the outcome");
            tags[JornadaTelemetry.Tags.Outcome].ShouldBe(outcome, $"{metricName} for {requestType.Name}");
        }
    }

    private sealed record RecordPunchCommand(string Curp) : ICommand<string>;

    private sealed record RejectedPunchCommand(string Curp) : ICommand<string>;

    private sealed record GetPunchQuery(string Curp) : IQuery<string>;

    private sealed class RecordPunchHandler : ICommandHandler<RecordPunchCommand, string>
    {
        public Task<Result<string>> Handle(RecordPunchCommand command, CancellationToken cancellationToken)
        {
            // A module's own metric on the shared meter, with a tag that is personal data and is not on the list.
            PunchReceived.Add(1, new TagList { { "employee.curp", command.Curp }, { JornadaTelemetry.Tags.Channel, "mobile" } });
            return Task.FromResult<Result<string>>("recorded");
        }
    }

    private sealed class RejectedPunchHandler : ICommandHandler<RejectedPunchCommand, string>
    {
        public Task<Result<string>> Handle(RejectedPunchCommand command, CancellationToken cancellationToken) =>
            Task.FromResult<Result<string>>(Error.Conflict("PunchConflict", "Hay un conflicto."));
    }

    private sealed class GetPunchHandler : IQueryHandler<GetPunchQuery, string>
    {
        public Task<Result<string>> Handle(GetPunchQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<Result<string>>("rows");
    }
}

using System.Text.Json.Nodes;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Punches;
using Shouldly;
using MethodResult = Jornada.Modules.TimeTracking.Punches.MethodResult;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// What the detail and the receipt of a punch read beyond its summary (BLK-F1-006 part 6f-2): its signals from its entry <c>PunchRecorded</c>, with the
/// severity of the online pipeline (SUPUESTO until <c>time.RiskSignal</c>), and the text of the methods of its receipt (07 <c>PunchReceipt.method</c>).
/// </summary>
public sealed class PunchReadsTests
{
    [Fact]
    public void The_signals_of_a_punch_are_the_codes_of_its_entry_in_their_order_with_the_severity_the_pipeline_gives_them()
    {
        var body = new JsonObject { ["signals"] = new JsonArray("NearDuplicate", "ClockSkewExceeded", "OutOfSequence") };

        PunchSignals.Of(body, offline: false).ShouldBe(
        [
            new RiskSignal(RiskSignalCode.NearDuplicate, Severity.Info),
            new RiskSignal(RiskSignalCode.ClockSkewExceeded, Severity.Info),
            new RiskSignal(RiskSignalCode.OutOfSequence, Severity.Medium),
        ]);
        PunchSignals.Of(body, offline: true)[1].Severity.ShouldBe(Severity.Medium, "RN-008: offline, the clock of the device is the evidence");
        PunchSignals.Of(new JsonObject { ["signals"] = new JsonArray() }, offline: false).ShouldBeEmpty();
    }

    [Fact]
    public void Every_signal_the_online_pipeline_can_record_has_its_severity_and_the_two_whose_case_the_entry_does_not_say_are_refused()
    {
        foreach (var code in Enum.GetValues<RiskSignalCode>().Except([RiskSignalCode.ForeignSite, RiskSignalCode.PunchDuringAbsence]))
        {
            PunchSignals.Signal(code, offline: false).Code.ShouldBe(code);
        }

        Should.Throw<InvalidOperationException>(() => PunchSignals.Signal(RiskSignalCode.ForeignSite, offline: false));
        Should.Throw<InvalidOperationException>(() => PunchSignals.Signal(RiskSignalCode.PunchDuringAbsence, offline: false));
    }

    [Theory]
    [InlineData("""{"signals":["NotASignal"]}""")]
    [InlineData("""{"signals":["nearduplicate"]}""")]
    [InlineData("""{"signals":["3"]}""")]
    [InlineData("""{"signals":[3]}""")]
    [InlineData("""{"signals":[null]}""")]
    [InlineData("""{"signals":"OutOfSequence"}""")]
    [InlineData("""{}""")]
    public void An_entry_that_does_not_name_its_signals_as_the_pipeline_writes_them_is_an_inconsistency(string body) =>
        Should.Throw<InvalidOperationException>(() => PunchSignals.Of(JsonNode.Parse(body)!.AsObject(), offline: false));

    [Fact]
    public void The_method_of_a_receipt_names_the_methods_of_the_rule_in_spanish_or_the_channel_without_them()
    {
        ReceiptMethod.Of([new MethodResult("Geofence", "Pass"), new MethodResult("SelfieEvidence", "Pending")], "App").ShouldBe("Geocerca + foto");
        ReceiptMethod.Of([new MethodResult("WebIp", "Indeterminate")], "Web").ShouldBe("Red autorizada");
        ReceiptMethod.Of([new MethodResult("RotatingQr", "Pass")], "App").ShouldBe("QR del centro");
        ReceiptMethod.Of([], "Web").ShouldBe("Web");
        ReceiptMethod.Of([], "Kiosk").ShouldBe("Kiosco");
        Should.Throw<InvalidOperationException>(() => ReceiptMethod.Of([new MethodResult("Telepathy", "Pass")], "Web"));
        Should.Throw<InvalidOperationException>(() => ReceiptMethod.Of([], "Fax"));
    }
}

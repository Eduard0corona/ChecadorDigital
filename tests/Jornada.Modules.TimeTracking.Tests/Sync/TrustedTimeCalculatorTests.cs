using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Time;
using Jornada.Modules.TimeTracking.Punches;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>
/// RN-007 from its pseudocode and its decision table: the single predicate <c>HasUsableAnchor</c>, the online, anchored and unanchored branches, the cut to
/// the receipt, and the skew of RN-008 offline. CP-30 is the example of RN-007 (08:00 local in Mexico City is 14:00Z).
/// </summary>
public sealed class TrustedTimeCalculatorTests
{
    private static readonly Offset Mexico = Offset.FromHours(-6);
    private static readonly Instant AnchorAt = Instant.FromUtc(2027, 1, 15, 14, 0);
    private static readonly Instant Received = Instant.FromUtc(2027, 1, 15, 18, 0);
    private static readonly Instant Ten = Instant.FromUtc(2027, 1, 15, 16, 0);
    private static readonly Duration MaxAge = TrustedTimeCalculator.PlatformMaxAnchorAge;
    private static readonly Duration Threshold = Duration.FromSeconds(300);
    private static readonly Duration OneMs = Duration.FromMilliseconds(1);

    // RN-007: the last sync at 08:00:00 with the counter at 1,000,000 ms.
    private static readonly Int128 AnchorNs = Ns(Duration.FromMilliseconds(1_000_000));
    private static readonly LastSyncClaim Anchor = new(AnchorAt, AnchorNs, "57", TimeTokenVerdict.Valid);

    // CP-30: the counter at 8,200,000 ms (two hours after the anchor), the clock of the device at 10:30, the batch received at 12:00.
    private static readonly TrustedTimeInput Cp30 = new(
        CapturedOffline: true,
        DeviceWallClock: new LocalDateTime(2027, 1, 15, 10, 30).WithOffset(Mexico),
        MonotonicNs: Ns(Duration.FromMilliseconds(8_200_000)),
        BootId: "57",
        LastSync: Anchor,
        LastClockOffsetMs: null,
        ServerReceivedAt: Received);

    private static readonly ReviewThresholds Defaults = new(Severity.Medium, 50, JustificationOnHigh: false);

    private static readonly RiskSignal SkewOffline = new(RiskSignalCode.ClockSkewExceeded, Severity.Medium);
    private static readonly RiskSignal Unverifiable = new(RiskSignalCode.TimeUnverifiable, Severity.Medium);

    public static TheoryData<string, string, string, bool, string> TheDecisionTable()
    {
        // TST-056: timeToken {valid, no lastSync, null, invalid} × boot {same, other, absent} × counter {within, past 14 days, behind, absent} × anchor
        // {≤, > receipt}. The expected reason is the first failed condition, read from the order of RN-007 (1), with the absences of question 3 where their
        // value is read.
        var data = new TheoryData<string, string, string, bool, string>();
        foreach (var token in new[] { "Valid", "NoLastSync", "Null", "Invalid" })
        {
            foreach (var boot in new[] { "Same", "Other", "Absent" })
            {
                foreach (var counter in new[] { "Within", "Expired", "Behind", "Absent" })
                {
                    foreach (var anchorBeforeReceipt in new[] { true, false })
                    {
                        var reason = token switch
                        {
                            "NoLastSync" or "Null" => "TokenMissing",
                            "Invalid" => "TokenInvalid",
                            _ when boot == "Absent" => "AnchorDataMissing",
                            _ when boot == "Other" => "Reboot",
                            _ when counter == "Absent" => "AnchorDataMissing",
                            _ when counter == "Behind" => "MonotonicRegression",
                            _ when counter == "Expired" => "AnchorExpired",
                            _ when !anchorBeforeReceipt => "AnchorAfterReceipt",
                            _ => "None",
                        };
                        data.Add(token, boot, counter, anchorBeforeReceipt, reason);
                    }
                }
            }
        }

        return data;
    }

    [Fact]
    public void The_words_are_the_ones_of_06()
    {
        // The core and the CHECK of time.Punch name the same values (PunchVocabulary feeds the constraints).
        Enum.GetNames<TrustedTimeSource>().ShouldBe(PunchVocabulary.TrustedTimeSources);
        Enum.GetNames<TimeEvidenceStatus>().ShouldBe(PunchVocabulary.TimeEvidenceStatuses);

        // 06 TimeUncertaintyReason. AnchorDataMissing is the single known extra (recommended answer to question 3): 13d cannot persist it until the docs PR
        // adds it to 06, and then this list and the CHECK take it.
        string[] of06 = ["TokenMissing", "TokenInvalid", "Reboot", "MonotonicRegression", "AnchorExpired", "AnchorAfterReceipt"];
        Enum.GetNames<AnchorFailure>().Except(["AnchorDataMissing"]).ShouldBe(of06);
        Enum.GetNames<AnchorFailure>().Except(of06).ShouldBe(["AnchorDataMissing"]);
    }

    [Fact]
    public void CP_30_without_a_reboot_the_counter_gives_ten_and_the_clock_half_an_hour_ahead_sends_the_punch_to_review()
    {
        var time = Compute(Cp30);

        time.TrustedAt.ShouldBe(Ten);
        time.Source.ShouldBe(TrustedTimeSource.MonotonicEstimate);
        time.Status.ShouldBe(TimeEvidenceStatus.AnchoredEstimate);
        time.IsEstimated.ShouldBeTrue();
        time.Bound.ShouldBe(new TrustedTimeBound(AnchorAt, Received));
        time.AnchorFailure.ShouldBeNull();
        time.ClampedToReceipt.ShouldBeFalse();
        time.UncertaintyReason.ShouldBe("None");
        time.ClockSkewSeconds.ShouldBe(1_800);
        time.SyncDelaySeconds.ShouldBe(7_200);
        time.Signals.ShouldBe([SkewOffline]);
        Decide(time).Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Fact]
    public void CP_30_with_a_reboot_in_between_the_time_is_unverifiable_and_the_punch_goes_to_review()
    {
        var rebooted = Cp30 with { BootId = "58" };

        var time = Compute(rebooted);

        TrustedTimeCalculator.HasUsableAnchor(rebooted, MaxAge).ShouldBeFalse();
        time.TrustedAt.ShouldBe(Cp30.DeviceWallClock.ToInstant());
        time.Source.ShouldBe(TrustedTimeSource.Unverifiable);
        time.Status.ShouldBe(TimeEvidenceStatus.UnanchoredEstimate);
        time.Bound.ShouldBe(new TrustedTimeBound(null, Received));
        time.AnchorFailure.ShouldBe(AnchorFailure.Reboot);
        time.UncertaintyReason.ShouldBe("Reboot");
        time.ClockSkewSeconds.ShouldBe(0);
        time.Signals.ShouldBe([Unverifiable]);
        Decide(time).Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Fact]
    public void Without_a_usable_anchor_the_offset_the_server_measured_corrects_the_clock_of_the_device()
    {
        // 06 LastClockOffsetMs: the clock of the device minus the server. Half an hour ahead gives back ten; 90 s behind adds them.
        var ahead = Compute(Cp30 with { BootId = "58", LastClockOffsetMs = 1_800_000 });
        var behind = Compute(Cp30 with { BootId = "58", LastClockOffsetMs = -90_000 });

        ahead.TrustedAt.ShouldBe(Ten);
        ahead.Source.ShouldBe(TrustedTimeSource.DeviceClockCorrected);
        ahead.Status.ShouldBe(TimeEvidenceStatus.UnanchoredEstimate);
        ahead.Bound.NotBefore.ShouldBeNull();
        ahead.ClockSkewSeconds.ShouldBe(1_800);
        ahead.Signals.ShouldBe([Unverifiable, SkewOffline]);
        behind.TrustedAt.ShouldBe(Cp30.DeviceWallClock.ToInstant() + Duration.FromSeconds(90));
        behind.ClockSkewSeconds.ShouldBe(-90);
        behind.Signals.ShouldBe([Unverifiable]);
    }

    [Fact]
    public void Online_the_receipt_is_the_observed_time_and_no_anchor_is_read()
    {
        var online = Cp30 with { CapturedOffline = false, BootId = "58", LastSync = Anchor with { Token = TimeTokenVerdict.Invalid } };

        var time = Compute(online);

        TrustedTimeCalculator.HasUsableAnchor(online with { BootId = "57", LastSync = Anchor }, MaxAge).ShouldBeFalse();
        time.TrustedAt.ShouldBe(Received);
        time.Source.ShouldBe(TrustedTimeSource.ServerReceipt);
        time.Status.ShouldBe(TimeEvidenceStatus.ServerObserved);
        time.IsEstimated.ShouldBeFalse();
        time.Bound.ShouldBe(new TrustedTimeBound(Received, Received));
        time.AnchorFailure.ShouldBeNull();
        time.UncertaintyReason.ShouldBe("None");
        time.SyncDelaySeconds.ShouldBe(0);
        time.ClockSkewSeconds.ShouldBe(-5_400);
        time.Signals.ShouldBe([new RiskSignal(RiskSignalCode.ClockSkewExceeded, Severity.Info)]);
        Compute(online with { DeviceWallClock = (Received + Duration.FromSeconds(300)).WithOffset(Mexico) }).Signals.ShouldBeEmpty();
        Compute(online with { DeviceWallClock = (Received - Duration.FromMilliseconds(300_001)).WithOffset(Mexico) })
            .Signals.ShouldBe([new RiskSignal(RiskSignalCode.ClockSkewExceeded, Severity.Info)]);
    }

    [Theory]
    [InlineData("NoLastSync", "TokenMissing")]
    [InlineData("NullToken", "TokenMissing")]
    [InlineData("InvalidToken", "TokenInvalid")]
    [InlineData("OtherBoot", "Reboot")]
    [InlineData("NoBootId", "AnchorDataMissing")]
    [InlineData("CounterBack", "MonotonicRegression")]
    [InlineData("NoCounter", "AnchorDataMissing")]
    [InlineData("AnchorPast14Days", "AnchorExpired")]
    [InlineData("AnchorAfterReceipt", "AnchorAfterReceipt")]
    public void Each_condition_failing_alone_leaves_an_unanchored_estimate_with_its_reason(string change, string reason)
    {
        var input = change switch
        {
            "NoLastSync" => Cp30 with { LastSync = null },
            "NullToken" => Cp30 with { LastSync = Anchor with { Token = TimeTokenVerdict.Missing } },
            "InvalidToken" => Cp30 with { LastSync = Anchor with { Token = TimeTokenVerdict.Invalid } },
            "OtherBoot" => Cp30 with { BootId = "58" },
            "NoBootId" => Cp30 with { BootId = null },
            "CounterBack" => Cp30 with { MonotonicNs = AnchorNs - 1 },
            "NoCounter" => Cp30 with { MonotonicNs = null },
            "AnchorPast14Days" => Cp30 with { MonotonicNs = AnchorNs + Ns(MaxAge + OneMs) },
            "AnchorAfterReceipt" => Cp30 with { LastSync = Anchor with { ServerInstant = Received + OneMs } },
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
        };

        var time = Compute(input);

        TrustedTimeCalculator.HasUsableAnchor(input, MaxAge).ShouldBeFalse();
        time.AnchorFailure.ToString().ShouldBe(reason);
        time.UncertaintyReason.ShouldBe(reason);
        time.Source.ShouldBe(TrustedTimeSource.Unverifiable);
        time.Status.ShouldBe(TimeEvidenceStatus.UnanchoredEstimate);
        time.Bound.ShouldBe(new TrustedTimeBound(null, Received));
        time.TrustedAt.ShouldBe(Cp30.DeviceWallClock.ToInstant());
        time.Signals.ShouldBe([Unverifiable]);
    }

    [Fact]
    public void When_several_conditions_fail_the_reason_is_the_first_in_the_order_of_RN_007()
    {
        var all = Cp30 with
        {
            LastSync = Anchor with { Token = TimeTokenVerdict.Invalid, ServerInstant = Received + OneMs },
            BootId = "58",
            MonotonicNs = AnchorNs - 1,
        };

        var valid = all with { LastSync = all.LastSync! with { Token = TimeTokenVerdict.Valid } };

        Compute(all).AnchorFailure.ShouldBe(AnchorFailure.TokenInvalid);
        Compute(valid).AnchorFailure.ShouldBe(AnchorFailure.Reboot);
        Compute(valid with { BootId = "57" }).AnchorFailure.ShouldBe(AnchorFailure.MonotonicRegression);
        Compute(valid with { BootId = "57", MonotonicNs = AnchorNs + Ns(Duration.FromDays(15)) }).AnchorFailure.ShouldBe(AnchorFailure.AnchorExpired);
        Compute(valid with { BootId = "57", MonotonicNs = AnchorNs }).AnchorFailure.ShouldBe(AnchorFailure.AnchorAfterReceipt);

        // The absences of question 3, each where its value is read: the token wins over both; no bootId wins over a counter behind or absent; a reboot
        // shown by a present bootId wins over a missing counter; a missing counter wins over the age and the receipt.
        Compute(all with { BootId = null, MonotonicNs = null }).AnchorFailure.ShouldBe(AnchorFailure.TokenInvalid);
        Compute(all with { LastSync = null, BootId = null }).AnchorFailure.ShouldBe(AnchorFailure.TokenMissing);
        Compute(valid with { BootId = null }).AnchorFailure.ShouldBe(AnchorFailure.AnchorDataMissing);
        Compute(valid with { BootId = null, MonotonicNs = null }).AnchorFailure.ShouldBe(AnchorFailure.AnchorDataMissing);
        Compute(valid with { MonotonicNs = null }).AnchorFailure.ShouldBe(AnchorFailure.Reboot);
        Compute(valid with { BootId = "57", MonotonicNs = null }).AnchorFailure.ShouldBe(AnchorFailure.AnchorDataMissing);
    }

    [Theory]
    [InlineData("NoBootId", "AnchorDataMissing", "BootId")]
    [InlineData("NoCounter", "AnchorDataMissing", "MonotonicNs")]
    [InlineData("Neither", "AnchorDataMissing", "BootId, MonotonicNs")]
    [InlineData("NeitherAndNoToken", "TokenMissing", "None")]
    [InlineData("OtherBootAndNoCounter", "Reboot", "None")]
    [InlineData("Both", "None", "None")]
    public void Missing_anchor_data_names_only_which_fields_lacked_and_leaves_the_unanchored_outcome(string change, string reason, string fields)
    {
        // Recommended answer to question 3: neither a reboot nor a regression is claimed without the value to show it. Same outcome as any failed
        // condition: unanchored, notBefore null, TimeUnverifiable, and DeviceClockCorrected only with a measured offset. No new signal code (D35).
        var input = change switch
        {
            "NoBootId" => Cp30 with { BootId = null },
            "NoCounter" => Cp30 with { MonotonicNs = null },
            "Neither" => Cp30 with { BootId = null, MonotonicNs = null },
            "NeitherAndNoToken" => Cp30 with { BootId = null, MonotonicNs = null, LastSync = null },
            "OtherBootAndNoCounter" => Cp30 with { BootId = "58", MonotonicNs = null },
            "Both" => Cp30,
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
        };

        var missing = Enum.Parse<AnchorDataFields>(fields);
        var time = Compute(input);
        var corrected = Compute(input with { LastClockOffsetMs = 1_800_000 });
        var clamped = Compute(input with { DeviceWallClock = (Received + Duration.FromHours(1)).WithOffset(Mexico) });

        time.UncertaintyReason.ShouldBe(reason);
        time.MissingAnchorData.ShouldBe(missing);
        corrected.MissingAnchorData.ShouldBe(missing);
        if (reason == "AnchorDataMissing")
        {
            time.Source.ShouldBe(TrustedTimeSource.Unverifiable);
            time.Status.ShouldBe(TimeEvidenceStatus.UnanchoredEstimate);
            time.Bound.NotBefore.ShouldBeNull();
            time.Signals.ShouldBe([Unverifiable]);
            corrected.Source.ShouldBe(TrustedTimeSource.DeviceClockCorrected);
            corrected.TrustedAt.ShouldBe(Ten);
            clamped.UncertaintyReason.ShouldBe("AnchorDataMissing,ClampedToReceipt");
            clamped.MissingAnchorData.ShouldBe(missing);
            clamped.Signals.ShouldBe([Unverifiable, SkewOffline]);
        }
    }

    [Theory]
    [MemberData(nameof(TheDecisionTable))]
    public void Every_row_and_crossing_of_the_decision_table_gives_the_monotonic_estimate_only_with_a_usable_anchor(
        string token,
        string boot,
        string counter,
        bool anchorBeforeReceipt,
        string reason)
    {
        // A receipt 20 days after the anchor, so an anchor 14 days old is still before it and a usable one is never cut.
        var receivedAt = AnchorAt + Duration.FromDays(20);
        var input = new TrustedTimeInput(
            CapturedOffline: true,
            DeviceWallClock: Cp30.DeviceWallClock,
            MonotonicNs: counter switch
            {
                "Within" => AnchorNs + Ns(Duration.FromHours(2)),
                "Expired" => AnchorNs + Ns(Duration.FromDays(15)),
                "Behind" => AnchorNs - Ns(OneMs),
                _ => null,
            },
            BootId: boot switch
            {
                "Same" => "57",
                "Other" => "58",
                _ => null,
            },
            LastSync: token == "NoLastSync"
                ? null
                : Anchor with
                {
                    ServerInstant = anchorBeforeReceipt ? AnchorAt : receivedAt + OneMs,
                    Token = token switch
                    {
                        "Valid" => TimeTokenVerdict.Valid,
                        "Null" => TimeTokenVerdict.Missing,
                        _ => TimeTokenVerdict.Invalid,
                    },
                },
            LastClockOffsetMs: 1_800_000,
            ServerReceivedAt: receivedAt);

        var usable = TrustedTimeCalculator.HasUsableAnchor(input, MaxAge);
        var time = Compute(input);

        usable.ShouldBe(reason == "None");
        time.UncertaintyReason.ShouldBe(reason);
        time.Source.ShouldBe(usable ? TrustedTimeSource.MonotonicEstimate : TrustedTimeSource.DeviceClockCorrected);
        time.Status.ShouldBe(usable ? TimeEvidenceStatus.AnchoredEstimate : TimeEvidenceStatus.UnanchoredEstimate);
        time.Bound.ShouldBe(new TrustedTimeBound(usable ? AnchorAt : null, receivedAt));
        time.Signals.Contains(Unverifiable).ShouldBe(!usable);
        (time.MissingAnchorData != AnchorDataFields.None).ShouldBe(reason == "AnchorDataMissing");
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void An_anchor_is_usable_up_to_14_days_of_the_counter_included(long msPast14Days, bool usable)
    {
        var elapsed = MaxAge + Duration.FromMilliseconds(msPast14Days);
        var input = Cp30 with { MonotonicNs = AnchorNs + Ns(elapsed), ServerReceivedAt = AnchorAt + Duration.FromDays(20) };

        var time = Compute(input);

        TrustedTimeCalculator.HasUsableAnchor(input, MaxAge).ShouldBe(usable);
        time.AnchorFailure.ShouldBe(usable ? null : AnchorFailure.AnchorExpired);
        if (usable)
        {
            time.TrustedAt.ShouldBe(AnchorAt + elapsed);
        }
    }

    [Fact]
    public void The_age_of_the_anchor_is_a_platform_constant_of_14_days_and_the_core_refuses_one_beyond_it()
    {
        // Recommended answer to question 2: 14 days of the platform (05 §6.6, 07 §4.8), injected so the evidence names it, never above it nor empty.
        TrustedTimeCalculator.PlatformMaxAnchorAge.ShouldBe(Duration.FromDays(14));
        foreach (var age in new[] { Duration.Zero, -Duration.Epsilon, -MaxAge, MaxAge + Duration.Epsilon, Duration.FromDays(15) })
        {
            Should.Throw<ArgumentOutOfRangeException>(() => TrustedTimeCalculator.Compute(Cp30, age, Threshold)).ParamName.ShouldBe("maxAnchorAge");
            Should.Throw<ArgumentOutOfRangeException>(() => TrustedTimeCalculator.HasUsableAnchor(Cp30, age));
        }

        TrustedTimeCalculator.Compute(Cp30, Duration.Epsilon, Threshold).AnchorFailure.ShouldBe(AnchorFailure.AnchorExpired);
        TrustedTimeCalculator.HasUsableAnchor(Cp30, MaxAge).ShouldBeTrue();
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void A_shorter_age_is_still_the_one_the_caller_passes(long msPast7Days, bool usable)
    {
        var sevenDays = Duration.FromDays(7);
        var input = Cp30 with { MonotonicNs = AnchorNs + Ns(sevenDays + Duration.FromMilliseconds(msPast7Days)), ServerReceivedAt = AnchorAt + Duration.FromDays(20) };

        TrustedTimeCalculator.HasUsableAnchor(input, sevenDays).ShouldBe(usable);
        TrustedTimeCalculator.Compute(input, sevenDays, Threshold).AnchorFailure.ShouldBe(usable ? null : AnchorFailure.AnchorExpired);
        TrustedTimeCalculator.HasUsableAnchor(input, MaxAge).ShouldBeTrue();
    }

    [Fact]
    public void One_nanosecond_of_the_counter_past_14_days_expires_the_anchor()
    {
        var input = Cp30 with { MonotonicNs = AnchorNs + Ns(MaxAge) + 1, ServerReceivedAt = AnchorAt + Duration.FromDays(20) };

        Compute(input).AnchorFailure.ShouldBe(AnchorFailure.AnchorExpired);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void A_counter_equal_to_the_anchor_does_not_go_back_and_gives_the_anchor_itself(long msAfterAnchor, bool usable)
    {
        var input = Cp30 with { MonotonicNs = AnchorNs + Ns(Duration.FromMilliseconds(msAfterAnchor)) };

        var time = Compute(input);

        time.AnchorFailure.ShouldBe(usable ? null : AnchorFailure.MonotonicRegression);
        time.TrustedAt.ShouldBe(usable ? AnchorAt + Duration.FromMilliseconds(msAfterAnchor) : Cp30.DeviceWallClock.ToInstant());
    }

    [Fact]
    public void One_nanosecond_back_is_a_regression()
    {
        Compute(Cp30 with { MonotonicNs = AnchorNs - 1 }).AnchorFailure.ShouldBe(AnchorFailure.MonotonicRegression);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void An_anchor_at_the_receipt_is_usable_and_one_after_it_is_not(long msAfterReceipt, bool usable)
    {
        var input = Cp30 with
        {
            LastSync = Anchor with { ServerInstant = Received + Duration.FromMilliseconds(msAfterReceipt) },
            MonotonicNs = AnchorNs,
        };

        var time = Compute(input);

        time.AnchorFailure.ShouldBe(usable ? null : AnchorFailure.AnchorAfterReceipt);
        time.ClampedToReceipt.ShouldBeFalse();
        if (usable)
        {
            time.TrustedAt.ShouldBe(Received + Duration.FromMilliseconds(msAfterReceipt));
        }
    }

    [Theory]
    [InlineData(-1_000_000, false)]
    [InlineData(0, false)]
    [InlineData(999_999, false)]
    [InlineData(1_000_000, true)]
    public void Only_an_estimate_after_the_receipt_is_cut_to_it(long nsAfterReceipt, bool clamped)
    {
        // The clock of the device equals the estimate, so only the cut can raise ClockSkewExceeded. An estimate less than 1 ms after the receipt is the
        // receipt once floored to whole milliseconds, so it is not cut.
        var estimate = Received + Duration.FromNanoseconds(nsAfterReceipt);
        var input = Cp30 with
        {
            MonotonicNs = AnchorNs + Ns(estimate - AnchorAt),
            DeviceWallClock = estimate.WithOffset(Mexico),
        };

        var time = Compute(input);

        time.ClampedToReceipt.ShouldBe(clamped);
        time.TrustedAt.ShouldBe(clamped ? Received : TrustedTimeCalculator.ToWholeMilliseconds(estimate));
        time.UncertaintyReason.ShouldBe(clamped ? "ClampedToReceipt" : "None");
        time.Signals.ShouldBe(clamped ? [SkewOffline] : []);
    }

    [Fact]
    public void A_clamped_estimate_whose_skew_also_passes_the_threshold_counts_ClockSkewExceeded_once()
    {
        // The counter says an hour after the receipt and the clock of the device ten minutes after that: cut, and |skew| = 70 min > 300 s.
        var input = Cp30 with
        {
            MonotonicNs = AnchorNs + Ns(Received - AnchorAt + Duration.FromHours(1)),
            DeviceWallClock = (Received + Duration.FromMinutes(70)).WithOffset(Mexico),
        };

        var time = Compute(input);

        time.ClampedToReceipt.ShouldBeTrue();
        time.TrustedAt.ShouldBe(Received);
        time.ClockSkew.ShouldBe(Duration.FromMinutes(70));
        time.Signals.ShouldBe([SkewOffline]);
    }

    [Fact]
    public void An_anchored_estimate_after_the_receipt_is_cut_and_keeps_its_source_status_and_anchor()
    {
        // The counter says four hours after the anchor, but the batch arrived two hours after it: the receipt is the only instant the server observed.
        var early = Cp30 with
        {
            MonotonicNs = AnchorNs + Ns(Duration.FromHours(4)),
            DeviceWallClock = (AnchorAt + Duration.FromHours(4)).WithOffset(Mexico),
            ServerReceivedAt = AnchorAt + Duration.FromHours(2),
        };

        var time = Compute(early);

        time.TrustedAt.ShouldBe(AnchorAt + Duration.FromHours(2));
        time.ClampedToReceipt.ShouldBeTrue();
        time.UncertaintyReason.ShouldBe("ClampedToReceipt");
        time.Source.ShouldBe(TrustedTimeSource.MonotonicEstimate);
        time.Status.ShouldBe(TimeEvidenceStatus.AnchoredEstimate);
        time.Bound.ShouldBe(new TrustedTimeBound(AnchorAt, AnchorAt + Duration.FromHours(2)));
        time.ClockSkewSeconds.ShouldBe(7_200);
        time.SyncDelaySeconds.ShouldBe(0);
        time.Signals.ShouldBe([SkewOffline]);
    }

    [Fact]
    public void An_unanchored_estimate_after_the_receipt_is_cut_and_adds_the_marker_after_its_reason()
    {
        var ahead = Cp30 with { LastSync = null, DeviceWallClock = (Received + Duration.FromHours(1)).WithOffset(Mexico) };
        var corrected = ahead with { LastClockOffsetMs = -60_000 };

        var time = Compute(ahead);

        time.TrustedAt.ShouldBe(Received);
        time.UncertaintyReason.ShouldBe("TokenMissing,ClampedToReceipt");
        time.ClockSkewSeconds.ShouldBe(3_600);
        time.Signals.ShouldBe([Unverifiable, SkewOffline]);
        Compute(corrected).Source.ShouldBe(TrustedTimeSource.DeviceClockCorrected);
        Compute(corrected).TrustedAt.ShouldBe(Received);
    }

    [Theory]
    [InlineData(299_999, false)]
    [InlineData(300_000, false)]
    [InlineData(300_001, true)]
    [InlineData(300_999, true)]
    [InlineData(301_000, true)]
    public void The_skew_passes_the_threshold_on_the_exact_duration_either_way_and_is_medium_offline(long skewMs, bool exceeded)
    {
        // RN-008 with the recommended answer to question 1: |device clock − trusted time| > threshold on the exact duration at whole milliseconds; equality
        // gives no signal. ClockSkewSeconds stays the informative int of 06, truncated toward zero: 300.999 s reads 300 and passes 300.
        var ahead = Compute(Cp30 with { DeviceWallClock = (Ten + Duration.FromMilliseconds(skewMs)).WithOffset(Mexico) });
        var behind = Compute(Cp30 with { DeviceWallClock = (Ten - Duration.FromMilliseconds(skewMs)).WithOffset(Mexico) });

        ahead.TrustedAt.ShouldBe(Ten);
        ahead.Signals.ShouldBe(exceeded ? [SkewOffline] : []);
        behind.Signals.ShouldBe(exceeded ? [SkewOffline] : []);
        ahead.ClockSkew.ShouldBe(Duration.FromMilliseconds(skewMs));
        behind.ClockSkew.ShouldBe(Duration.FromMilliseconds(-skewMs));
        ahead.ClockSkewSeconds.ShouldBe((int)(skewMs / 1_000));
        behind.ClockSkewSeconds.ShouldBe((int)(-skewMs / 1_000));
    }

    [Fact]
    public void The_clock_of_the_device_is_floored_to_whole_milliseconds_toward_the_past_before_the_skew_is_compared()
    {
        // 300 s and half a millisecond ahead is 300.000 s at the persisted precision (no signal); as much behind is −300.001 s (signal), because flooring
        // goes toward the past, not toward zero.
        var halfMs = Duration.FromNanoseconds(500_000);
        var ahead = Compute(Cp30 with { DeviceWallClock = (Ten + Duration.FromSeconds(300) + halfMs).WithOffset(Mexico) });
        var behind = Compute(Cp30 with { DeviceWallClock = (Ten - Duration.FromSeconds(300) - halfMs).WithOffset(Mexico) });

        ahead.ClockSkew.ShouldBe(Duration.FromSeconds(300));
        ahead.Signals.ShouldBeEmpty();
        behind.ClockSkew.ShouldBe(-Duration.FromMilliseconds(300_001));
        behind.Signals.ShouldBe([SkewOffline]);
        behind.ClockSkewSeconds.ShouldBe(-300);
    }

    [Fact]
    public void The_estimate_is_floored_to_whole_milliseconds_toward_the_past_also_before_1970()
    {
        // Anchored: the counter adds 2 h and 0.9 ms, so the time is ten exactly. Before the epoch, 0.9995 s after 23:59:59 is 23:59:59.999, not midnight.
        var anchored = Compute(Cp30 with { MonotonicNs = AnchorNs + Ns(Duration.FromHours(2)) + 900_000 });
        var epoch = Instant.FromUnixTimeSeconds(0);
        var beforeEpoch = new TrustedTimeInput(
            CapturedOffline: true,
            DeviceWallClock: epoch.WithOffset(Offset.Zero),
            MonotonicNs: AnchorNs + 999_500_000,
            BootId: "57",
            LastSync: Anchor with { ServerInstant = epoch - Duration.FromSeconds(1) },
            LastClockOffsetMs: null,
            ServerReceivedAt: epoch + Duration.FromHours(1));
        var unanchored = Compute(beforeEpoch with { LastSync = null, DeviceWallClock = (epoch - Duration.FromNanoseconds(500_000)).WithOffset(Mexico) });

        anchored.TrustedAt.ShouldBe(Ten);
        Compute(beforeEpoch).TrustedAt.ShouldBe(epoch - Duration.FromMilliseconds(1));
        unanchored.TrustedAt.ShouldBe(epoch - Duration.FromMilliseconds(1));
        unanchored.ClockSkew.ShouldBe(Duration.Zero);
        unanchored.SyncDelay.ShouldBe(Duration.FromMilliseconds(3_600_001));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500_000)]
    [InlineData(999_999)]
    public void A_receipt_finer_than_a_millisecond_is_a_mistake_of_the_caller(long ns)
    {
        // The core works at the persisted precision; 13e truncates the receipt once, on entry. Nothing of the device can make it throw.
        var input = Cp30 with { ServerReceivedAt = Received + Duration.FromNanoseconds(ns) };

        Should.Throw<ArgumentException>(() => Compute(input));
        Should.Throw<ArgumentException>(() => TrustedTimeCalculator.HasUsableAnchor(input, MaxAge));
        Should.Throw<ArgumentException>(() => Compute(input with { CapturedOffline = false }));
    }

    [Fact]
    public void Counters_of_twenty_digits_beyond_an_unsigned_long_still_anchor()
    {
        // 07 LastSync.monotonicNs: up to 20 digits, above 18,446,744,073,709,551,615.
        var input = Cp30 with
        {
            MonotonicNs = Int128.Parse("99999999999999999999", System.Globalization.CultureInfo.InvariantCulture),
            LastSync = Anchor with { MonotonicNs = Int128.Parse("99999992799999999999", System.Globalization.CultureInfo.InvariantCulture) },
        };

        var time = Compute(input);

        time.TrustedAt.ShouldBe(Ten);
        time.Source.ShouldBe(TrustedTimeSource.MonotonicEstimate);
    }

    [Fact]
    public void An_anchor_near_the_end_of_time_saturates_the_estimate_and_the_receipt_cuts_it()
    {
        // The counter ran two hours from an anchor an hour before the last instant of NodaTime: the sum would overflow. It saturates instead, and the
        // saturated estimate is past every receipt, so it is cut and keeps the meaning of ClampedToReceipt, even with a receipt at the last millisecond.
        var last = TrustedTimeCalculator.ToWholeMilliseconds(Instant.MaxValue);
        var anchorAt = Instant.FromUtc(9999, 12, 31, 23, 0);
        var input = Cp30 with
        {
            DeviceWallClock = last.WithOffset(Offset.Zero),
            MonotonicNs = AnchorNs + Ns(Duration.FromHours(2)),
            LastSync = Anchor with { ServerInstant = anchorAt },
            ServerReceivedAt = Instant.FromUtc(9999, 12, 31, 23, 30),
        };

        var time = Compute(input);
        var atTheLast = Compute(input with { ServerReceivedAt = last });
        var justInside = Compute(input with { MonotonicNs = AnchorNs + Ns(last - anchorAt), ServerReceivedAt = last });

        TrustedTimeCalculator.HasUsableAnchor(input, MaxAge).ShouldBeTrue();
        time.TrustedAt.ShouldBe(input.ServerReceivedAt);
        time.ClampedToReceipt.ShouldBeTrue();
        time.Source.ShouldBe(TrustedTimeSource.MonotonicEstimate);
        time.Bound.ShouldBe(new TrustedTimeBound(anchorAt, input.ServerReceivedAt));
        time.UncertaintyReason.ShouldBe("ClampedToReceipt");
        time.Signals.ShouldBe([SkewOffline]);
        atTheLast.TrustedAt.ShouldBe(last);
        atTheLast.ClampedToReceipt.ShouldBeTrue();
        atTheLast.Signals.ShouldBe([SkewOffline]);
        justInside.TrustedAt.ShouldBe(last);
        justInside.ClampedToReceipt.ShouldBeFalse();
        justInside.Signals.ShouldBeEmpty();
    }

    [Fact]
    public void A_clock_of_the_device_at_an_end_of_time_never_throws_and_the_punch_is_kept()
    {
        // The clock of the device is not ours (D18): the correction past an end of Instant is cut to it, the delay and the skew saturate their int.
        var last = Compute(Cp30 with { LastSync = null, DeviceWallClock = Instant.MaxValue.WithOffset(Offset.Zero), LastClockOffsetMs = -1_000 });
        var first = Compute(Cp30 with { LastSync = null, DeviceWallClock = Instant.MinValue.WithOffset(Offset.Zero), LastClockOffsetMs = 1_000 });
        var old = Compute(Cp30 with { LastSync = null, DeviceWallClock = new LocalDateTime(1900, 1, 1, 0, 0).WithOffset(Mexico) });

        last.TrustedAt.ShouldBe(Received);
        last.UncertaintyReason.ShouldBe("TokenMissing,ClampedToReceipt");
        last.ClockSkew.ShouldBe(TrustedTimeCalculator.ToWholeMilliseconds(Instant.MaxValue) - Received);
        last.ClockSkewSeconds.ShouldBe(int.MaxValue);
        last.SyncDelaySeconds.ShouldBe(0);
        last.Signals.ShouldBe([Unverifiable, SkewOffline]);
        first.TrustedAt.ShouldBe(Instant.MinValue);
        first.SyncDelay.ShouldBe(Received - Instant.MinValue);
        first.SyncDelaySeconds.ShouldBe(int.MaxValue);
        first.ClockSkew.ShouldBe(Duration.Zero);
        Compute(Cp30 with { CapturedOffline = false, DeviceWallClock = Instant.MinValue.WithOffset(Offset.Zero) }).ClockSkewSeconds.ShouldBe(-int.MaxValue);
        old.SyncDelaySeconds.ShouldBe(int.MaxValue);
        old.Source.ShouldBe(TrustedTimeSource.Unverifiable);
    }

    [Fact]
    public void With_a_usable_anchor_the_time_does_not_depend_on_the_clock_of_the_device()
    {
        // 10 §4.3 (BLK-F1-013): "con mismo bootId el resultado no depende de deviceWallClock". A seeded loop, since CsCheck is not in the repository; only
        // the skew (and its signal) reads the clock of the device.
        var random = new Random(20_261_226);
        for (var round = 0; round < 1_000; round++)
        {
            var receivedAt = Received + Duration.FromMilliseconds(random.NextInt64(0, 365L * 86_400_000));
            var anchorAt = receivedAt - Duration.FromMilliseconds(random.NextInt64(0, 30L * 86_400_000));
            var anchorNs = (Int128)random.NextInt64(0, long.MaxValue);
            var input = new TrustedTimeInput(
                CapturedOffline: true,
                DeviceWallClock: RandomClock(random),
                MonotonicNs: anchorNs + random.NextInt64(0, MaxAge.ToInt64Nanoseconds() + 1),
                BootId: "boot",
                LastSync: new LastSyncClaim(anchorAt, anchorNs, "boot", TimeTokenVerdict.Valid),
                LastClockOffsetMs: random.Next(2) == 0 ? null : random.Next(),
                ServerReceivedAt: receivedAt);

            var one = Compute(input);
            var other = Compute(input with { DeviceWallClock = RandomClock(random) });

            TrustedTimeCalculator.HasUsableAnchor(input, MaxAge).ShouldBeTrue();
            (other.TrustedAt, other.Source, other.Status, other.Bound, other.UncertaintyReason, other.SyncDelay)
                .ShouldBe((one.TrustedAt, one.Source, one.Status, one.Bound, one.UncertaintyReason, one.SyncDelay), $"round {round}");
        }

        // And the reverse: on another boot the clock of the device decides the estimate.
        var rebooted = Cp30 with { BootId = "58" };
        Compute(rebooted).TrustedAt.ShouldNotBe(Compute(rebooted with { DeviceWallClock = Cp30.DeviceWallClock.PlusHours(1) }).TrustedAt);
    }

    [Fact]
    public void Whatever_the_capture_the_time_never_passes_the_receipt_and_only_a_usable_anchor_bounds_it_from_below()
    {
        var random = new Random(126);
        for (var round = 0; round < 2_000; round++)
        {
            var receivedAt = Received + Duration.FromMilliseconds(random.NextInt64(0, 365L * 86_400_000));
            var anchorAt = receivedAt + Duration.FromMilliseconds(random.NextInt64(-30L * 86_400_000, 3_600_000));
            var anchorNs = (Int128)random.NextInt64(long.MaxValue / 4, long.MaxValue / 2);
            var offline = random.Next(4) != 0;
            var input = new TrustedTimeInput(
                offline,
                RandomClock(random).PlusNanoseconds(random.Next(1_000_000)),
                random.Next(8) == 0 ? null : anchorNs + random.NextInt64(-86_400_000_000_000, 20 * 86_400_000_000_000),
                random.Next(3) switch { 0 => "other", 1 => null, _ => "boot" },
                random.Next(6) == 0 ? null : new LastSyncClaim(anchorAt, anchorNs, "boot", (TimeTokenVerdict)random.Next(3)),
                random.Next(2) == 0 ? null : random.Next(-3_600_000, 3_600_000),
                receivedAt);

            var usable = TrustedTimeCalculator.HasUsableAnchor(input, MaxAge);
            var time = Compute(input);

            var context = $"round {round}";
            time.TrustedAt.ShouldBeLessThanOrEqualTo(receivedAt, context);
            time.Bound.NotAfter.ShouldBe(receivedAt, context);
            (time.Bound.NotBefore is not null).ShouldBe(usable || !offline, context);
            (time.Source == TrustedTimeSource.MonotonicEstimate).ShouldBe(usable, context);
            (time.Status == TimeEvidenceStatus.AnchoredEstimate).ShouldBe(usable, context);
            (time.AnchorFailure is not null).ShouldBe(offline && !usable, context);
            time.Signals.Contains(Unverifiable).ShouldBe(offline && !usable, context);
            var absent = (input.BootId is null ? AnchorDataFields.BootId : AnchorDataFields.None)
                | (input.MonotonicNs is null ? AnchorDataFields.MonotonicNs : AnchorDataFields.None);
            time.MissingAnchorData.ShouldBe(time.AnchorFailure == AnchorFailure.AnchorDataMissing ? absent : AnchorDataFields.None, context);
            time.Signals.Select(static signal => signal.Code).ShouldBeUnique(context);
            TrustedTimeCalculator.ToWholeMilliseconds(time.TrustedAt).ShouldBe(time.TrustedAt, context);
            time.ClockSkew.ShouldBe(TrustedTimeCalculator.ToWholeMilliseconds(input.DeviceWallClock.ToInstant()) - time.TrustedAt, context);
            time.SyncDelay.ShouldBe(receivedAt - time.TrustedAt, context);
            (time.SyncDelay >= Duration.Zero && time.SyncDelaySeconds >= 0).ShouldBeTrue(context);
            var skewed = time.ClampedToReceipt || (time.ClockSkew < Duration.Zero ? -time.ClockSkew : time.ClockSkew) > Threshold;
            time.Signals.Any(static signal => signal.Code == RiskSignalCode.ClockSkewExceeded).ShouldBe(skewed, context);
            if (time.ClampedToReceipt)
            {
                time.TrustedAt.ShouldBe(receivedAt, context);
                time.Signals.ShouldContain(SkewOffline, context);
            }
        }
    }

    private static TrustedTimeResult Compute(TrustedTimeInput input) => TrustedTimeCalculator.Compute(input, MaxAge, Threshold);

    private static Int128 Ns(Duration duration) => duration.ToInt128Nanoseconds();

    private static PunchDecision.Record Decide(TrustedTimeResult time) =>
        InitialStatus.Decide(null, true, VerificationOutcome.Pass, false, time.Signals, Defaults).ShouldBeOfType<PunchDecision.Record>();

    // A clock between 1900 and 2200 with an offset within ±14 h: wide enough for any skew, inside the dates an offset can carry.
    private static OffsetDateTime RandomClock(Random random) =>
        Instant.FromUnixTimeMilliseconds(random.NextInt64(-2_208_988_800_000, 7_258_118_400_000)).WithOffset(Offset.FromSeconds(random.Next(-840, 841) * 60));
}

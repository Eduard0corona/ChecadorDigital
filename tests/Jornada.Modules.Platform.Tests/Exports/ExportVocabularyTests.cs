using Jornada.Modules.Platform.Contracts.Exports;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Exports;

/// <summary>The fields a template can name (RN-242, RF-AUT-002): what each data set has, and which ones are minimised by default (PRV-035).</summary>
public sealed class ExportVocabularyTests
{
    private static readonly string[] Common =
    [
        "employer.legalName", "employer.rfc", "employer.registrationNumber", "workSite.code", "workSite.name", "employee.number", "employee.name",
    ];

    [Fact]
    public void Every_data_set_has_the_employer_the_work_site_and_the_worker_and_its_own_fields_prefixed_by_its_entity()
    {
        ExportVocabulary.Datasets.ShouldBe([ExportVocabulary.Workdays, ExportVocabulary.Punches, ExportVocabulary.Employees]);
        foreach (var (dataset, prefixes) in new[]
        {
            (ExportVocabulary.Workdays, new[] { "workday." }),
            (ExportVocabulary.Punches, new[] { "punch." }),
            (ExportVocabulary.Employees, new[] { "employment.", "assignment." }),
        })
        {
            var keys = ExportVocabulary.FieldsOf(dataset)!.Keys.ToList();
            Common.ShouldBeSubsetOf(keys);
            keys.Except(Common).ShouldAllBe(key => prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void Each_workday_has_its_start_and_end_as_instants_in_the_reference_zone_and_where_it_was_captured()
    {
        foreach (var key in new[] { "workday.start", "workday.end", "workday.startLocal", "workday.endLocal" })
        {
            ExportVocabulary.Field(ExportVocabulary.Workdays, key)!.Type.ShouldBe(ExportFieldType.Instant);
        }
    }

    [Fact]
    public void A_break_without_its_type_has_its_minutes_and_its_pending_mark_for_a_template_that_names_them()
    {
        // RN-026 "Pausa sin clasificar, cálculo provisional" (part 16b of the alignment of BLK-F1-016): the vocabulary grows; no published template changes.
        ExportVocabulary.Field(ExportVocabulary.Workdays, "workday.unclassifiedBreakMinutes")!.Type.ShouldBe(ExportFieldType.Minutes);
        ExportVocabulary.Field(ExportVocabulary.Workdays, "workday.unclassifiedBreakPending")!.Type.ShouldBe(ExportFieldType.Boolean);
    }

    [Fact]
    public void The_references_to_the_chain_are_the_last_field_of_the_workdays_and_of_the_punches_and_no_other_data_set_has_them()
    {
        // 04 REP-028; BLK-F1-031 part 31c-1. Last, so the vocabulary only grows: the fields before them keep their order.
        ExportVocabulary.FieldsOf(ExportVocabulary.Workdays)!.Values.Last().ShouldBe(new ExportField("workday.entryHashes", ExportFieldType.EntryHashes));
        ExportVocabulary.FieldsOf(ExportVocabulary.Punches)!.Values.Last().ShouldBe(new ExportField("punch.entryHash", ExportFieldType.EntryHash));
        (ExportVocabulary.WorkdayEntryHashes, ExportVocabulary.PunchEntryHash).ShouldBe(("workday.entryHashes", "punch.entryHash"));
        ExportVocabulary.Datasets
            .SelectMany(static dataset => ExportVocabulary.FieldsOf(dataset)!.Values)
            .Where(static field => field.Type is ExportFieldType.EntryHash or ExportFieldType.EntryHashes)
            .Select(static field => field.Key)
            .ShouldBe(["workday.entryHashes", "punch.entryHash"]);
    }

    [Fact]
    public void Only_the_exact_coordinates_of_a_punch_are_sensitive()
    {
        var sensitive = ExportVocabulary.Datasets
            .SelectMany(static dataset => ExportVocabulary.FieldsOf(dataset)!.Values)
            .Where(static field => field.Sensitive)
            .Select(static field => field.Key);

        sensitive.ShouldBe(["punch.latitude", "punch.longitude"], ignoreOrder: true);
        ExportVocabulary.Field(ExportVocabulary.Punches, "punch.latitude")!.Type.ShouldBe(ExportFieldType.DecimalNumber);
    }

    [Fact]
    public void A_data_set_or_a_field_the_vocabulary_lacks_is_null()
    {
        ExportVocabulary.FieldsOf("corrections").ShouldBeNull();
        ExportVocabulary.Field("corrections", "employee.number").ShouldBeNull();
        ExportVocabulary.Field(ExportVocabulary.Workdays, "punch.folio").ShouldBeNull();
        ExportVocabulary.Field(ExportVocabulary.Workdays, "Employee.number").ShouldBeNull();
    }

    [Fact]
    public void Every_kind_admits_the_default_format_and_only_minutes_dates_and_yes_or_no_admit_another()
    {
        foreach (var type in Enum.GetValues<ExportFieldType>())
        {
            ExportVocabulary.Admits(type, ExportColumnFormat.Default).ShouldBeTrue();
            ExportVocabulary.Admits(type, ExportColumnFormat.HoursAndMinutes).ShouldBe(type == ExportFieldType.Minutes);
            ExportVocabulary.Admits(type, ExportColumnFormat.DayMonthYear).ShouldBe(type == ExportFieldType.Date);
            ExportVocabulary.Admits(type, ExportColumnFormat.YesNo).ShouldBe(type == ExportFieldType.Boolean);
            ExportVocabulary.Admits(type, (ExportColumnFormat)99).ShouldBeFalse();
        }
    }
}

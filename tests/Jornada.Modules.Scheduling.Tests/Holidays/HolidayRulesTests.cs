using Jornada.Modules.Scheduling.Holidays;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Tests.Holidays;

/// <summary>The shape of a calendar of holidays and of its days (07 /holiday-calendars): what the validator refuses, by field, before anything is read.</summary>
public sealed class HolidayRulesTests
{
    private static readonly Guid Site = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e22");

    private static readonly HolidayEntryDraft Carnival = new("2027-02-09", "Company", "Martes de carnaval", "CCT cláusula 21");

    [Fact]
    public void A_calendar_of_the_tenant_of_an_employer_or_of_a_work_site_with_its_days_is_valid()
    {
        HolidayRules.Errors(new HolidayCalendarDraft("Toda la empresa", "Tenant", null, null, [Carnival])).ShouldBeEmpty();
        HolidayRules.Errors(new HolidayCalendarDraft("Razón social", "Employer", Site, null, null)).ShouldBeEmpty();
        HolidayRules.Errors(new HolidayCalendarDraft("Mérida", "WorkSite", Site, "31", [Carnival, new HolidayEntryDraft("2027-12-08", "ElectionLocal", "Elección local")])).ShouldBeEmpty();
        HolidayRules.Errors(new HolidayCalendarEdit("Mérida", "WorkSite", Site, null, "Inactive")).ShouldBeEmpty();
        HolidayRules.Errors(new HolidayEntriesDraft([])).ShouldBeEmpty("an empty list removes every day");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" Mérida")]
    [InlineData("Mérida ")]
    public void A_name_has_no_spaces_at_its_ends_and_up_to_200_characters(string? name)
    {
        Fields(HolidayRules.Errors(new HolidayCalendarDraft(name, "Tenant", null, null, null))).ShouldBe(["name"]);
        HolidayRules.Errors(new HolidayCalendarDraft(new string('n', 200), "Tenant", null, null, null)).ShouldBeEmpty();
        Fields(HolidayRules.Errors(new HolidayCalendarDraft(new string('n', 201), "Tenant", null, null, null))).ShouldBe(["name"]);
    }

    [Fact]
    public void The_scope_names_its_employer_or_work_site_and_the_tenant_names_none()
    {
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", null, null, null, null))).ShouldBe(["scopeType"]);
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "Team", Site, null, null))).ShouldBe(["scopeType"]);
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "worksite", Site, null, null))).ShouldBe(["scopeType"]);
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "Tenant", Site, null, null))).ShouldBe(["scopeId"]);
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "Employer", null, null, null))).ShouldBe(["scopeId"]);
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "WorkSite", Guid.Empty, null, null))).ShouldBe(["scopeId"]);
    }

    [Theory]
    [InlineData("01", true)]
    [InlineData("09", true)]
    [InlineData("31", true)]
    [InlineData("32", true)]
    [InlineData("00", false)]
    [InlineData("33", false)]
    [InlineData("1", false)]
    [InlineData("031", false)]
    [InlineData("31\n", false)]
    [InlineData("YUC", false)]
    public void The_state_of_the_local_elections_is_its_inegi_code_from_01_to_32(string state, bool valid)
    {
        var errors = Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "Tenant", null, state, null)));
        if (valid)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors.ShouldBe(["includeStateElectionsFor"]);
        }
    }

    [Fact]
    public void Each_day_is_refused_by_its_own_path_and_a_date_is_there_once()
    {
        HolidayEntryDraft?[] entries =
        [
            Carnival,
            new("2027-2-9", "Company", "Fecha corta"),
            new("2027-02-09", "Company", "Repetida"),
            new("1969-12-31", "Cct", "Antes de 1970"),
            new("2027-02-30", "Cct", "No existe"),
            new("2027-03-01", "National", "Tipo de la plataforma"),
            new("2027-03-02", "Company", " Con espacio"),
            new("2027-03-03", "Company", new string('n', 101)),
            new("2027-03-04", "Company", "Fundamento", ""),
            new("2027-03-05", "Company", "Fundamento largo", new string('b', 201)),
            null,
        ];

        Fields(HolidayRules.Errors(new HolidayEntriesDraft(entries.Cast<HolidayEntryDraft>().ToList()))).ShouldBe(
        [
            "entries[1].date",
            "entries[2].date",
            "entries[3].date",
            "entries[4].date",
            "entries[5].kind",
            "entries[6].name",
            "entries[7].name",
            "entries[8].legalBasis",
            "entries[9].legalBasis",
            "entries[10]",
        ]);
        Fields(HolidayRules.Errors(new HolidayEntriesDraft(null))).ShouldBe(["entries"]);
        Fields(HolidayRules.Errors(new HolidayCalendarDraft("X", "Tenant", null, null, [new HolidayEntryDraft("2027-02-09", "Company", "A"), new HolidayEntryDraft("2027-02-09", "Cct", "B")])))
            .ShouldBe(["entries[1].date"]);
    }

    [Fact]
    public void A_calendar_has_at_most_500_days()
    {
        var start = new NodaTime.LocalDate(2027, 1, 1);
        List<HolidayEntryDraft> days = [.. Enumerable.Range(0, HolidayRules.MaxEntries).Select(day => new HolidayEntryDraft(HolidayRules.Text(start.PlusDays(day)), "Company", "Día"))];
        HolidayRules.Errors(new HolidayEntriesDraft(days)).ShouldBeEmpty();
        days.Add(new HolidayEntryDraft("2030-01-01", "Company", "Uno más"));
        Fields(HolidayRules.Errors(new HolidayEntriesDraft(days))).ShouldBe(["entries"]);
    }

    [Fact]
    public void An_edit_has_a_status_and_every_reason_comes_at_once()
    {
        Fields(HolidayRules.Errors(new HolidayCalendarEdit("X", "Tenant", null, null, null))).ShouldBe(["status"]);
        Fields(HolidayRules.Errors(new HolidayCalendarEdit("X", "Tenant", null, null, "Archived"))).ShouldBe(["status"]);
        Fields(HolidayRules.Errors(new HolidayCalendarEdit(" ", "Region", null, "99", "active"))).ShouldBe(["name", "scopeType", "includeStateElectionsFor", "status"]);
        Fields(HolidayRules.Errors((HolidayCalendarEdit?)null)).ShouldBe(["body"]);
        Fields(HolidayRules.Errors((HolidayCalendarDraft?)null)).ShouldBe(["body"]);
    }

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.Select(static error => error.FieldErrors!.Keys.Single())];
}

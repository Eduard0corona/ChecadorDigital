using Jornada.Modules.Organization.Contracts;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.EmployersAndSites;

/// <summary>
/// The registration with the IMSS a row of an export shows (BLK-F1-029 part 29f-1, the column <c>employer.registrationNumber</c>):
/// <see cref="EmployerProfile.RegistrationNumberFor"/>.
/// </summary>
public sealed class EmployerProfileTests
{
    private static readonly Guid North = Guid.Parse("0193c1e2-0000-7000-8000-000000000001");

    private static readonly Guid South = Guid.Parse("0193c1e2-0000-7000-8000-000000000002");

    [Fact]
    public void A_row_shows_the_active_registration_of_its_work_site_else_an_active_one_of_the_whole_employer()
    {
        var profile = Profile(
            Registration("Y1000000001", workSite: null, active: true),
            Registration("Y2000000002", North, active: true),
            Registration("Y3000000003", South, active: false));

        profile.RegistrationNumberFor(North).ShouldBe("Y2000000002");
        profile.RegistrationNumberFor(South).ShouldBe("Y1000000001", "an active one of the whole employer before an inactive one of the work site");
        profile.RegistrationNumberFor(Guid.NewGuid()).ShouldBe("Y1000000001", "a registration of another work site never stands in");
        profile.RegistrationNumberFor(null).ShouldBe("Y1000000001");
    }

    [Fact]
    public void An_inactive_registration_is_shown_only_when_no_active_one_fits_and_among_equals_the_first_by_number_wins()
    {
        var onlyInactive = Profile(Registration("Y3000000003", South, active: false), Registration("Y1000000001", workSite: null, active: false));
        onlyInactive.RegistrationNumberFor(South).ShouldBe("Y3000000003", "of the work site before of the whole employer, both inactive");
        onlyInactive.RegistrationNumberFor(North).ShouldBe("Y1000000001");

        var two = Profile(Registration("Y1000000001", workSite: null, active: true), Registration("Y1000000009", workSite: null, active: true));
        two.RegistrationNumberFor(North).ShouldBe("Y1000000001", "the list comes by number");

        Profile(Registration("Y2000000002", North, active: true)).RegistrationNumberFor(South).ShouldBeNull("nothing of the whole employer nor of the work site");
        Profile().RegistrationNumberFor(null).ShouldBeNull();
    }

    private static EmployerProfile Profile(params EmployerRegistrationNumber[] registrations) =>
        new(Guid.Parse("0193c1e2-0000-7000-8000-0000000000aa"), "Comercializadora del Pacífico", "CPR990101AB1", registrations);

    private static EmployerRegistrationNumber Registration(string number, Guid? workSite, bool active) => new(Guid.NewGuid(), number, workSite, active);
}

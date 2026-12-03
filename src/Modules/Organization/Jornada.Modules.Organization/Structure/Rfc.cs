using NodaTime.Text;

namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// The RFC of an employer (RF-ADM-002 CA1, 06 §10.1): three letters for a legal person (moral, 12 characters) or four for a natural person (physical,
/// 13), the date of constitution or birth as <c>AAMMDD</c>, and a homoclave of three letters or digits. The letters admit <c>Ñ</c> and <c>&amp;</c>, as the
/// SAT assigns them. SUPUESTO: the check digit (the last character) is not recomputed here: the SAT verifies it, and the generic RFC of the SAT
/// (<c>XAXX010101000</c>) would not pass a local check; the date must exist.
/// </summary>
internal static class Rfc
{
    private static readonly LocalDatePattern Date = LocalDatePattern.CreateWithInvariantCulture("uuuuMMdd");

    /// <summary>Whether the RFC fits the type of person: its letters, a date that exists and its homoclave.</summary>
    public static bool IsValid(string? rfc, string? personType)
    {
        var letters = personType switch
        {
            StructureVocabulary.Moral => 3,
            StructureVocabulary.Physical => 4,
            _ => 0,
        };
        if (letters == 0 || rfc is null || rfc.Length != letters + 9)
        {
            return false;
        }

        if (!rfc[..letters].All(static c => c is (>= 'A' and <= 'Z') or 'Ñ' or '&'))
        {
            return false;
        }

        // AAMMDD: any century fits two digits, so a 29 of February is checked against a leap year of either (2000 is one, and 00 stands for it).
        var date = rfc.Substring(letters, 6);
        if (!date.All(char.IsAsciiDigit) || (!Date.Parse("20" + date).Success && !Date.Parse("19" + date).Success))
        {
            return false;
        }

        return rfc[(letters + 6)..].All(static c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9'));
    }
}

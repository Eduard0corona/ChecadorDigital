using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// A postal address in Mexico (06: <c>FiscalAddressJson</c> of an employer, <c>AddressJson</c> of a work site), the way the SAT and the IMSS write it: street,
/// exterior and interior number, neighbourhood (colonia), postal code, municipality or borough, locality and the INEGI code of the state. It is the address
/// of a company, never of a person, except the fiscal one of an employer who is a natural person (06: DP "si es persona física").
/// </summary>
/// <param name="Street">The street (calle).</param>
/// <param name="ExteriorNumber">The exterior number, as written ("120", "S/N", "Km 12.5").</param>
/// <param name="InteriorNumber">The interior number, when there is one.</param>
/// <param name="Neighborhood">The neighbourhood (colonia).</param>
/// <param name="PostalCode">The postal code, five digits.</param>
/// <param name="Municipality">The municipality or borough (municipio o alcaldía).</param>
/// <param name="Locality">The city or locality, when it is not the municipality.</param>
/// <param name="StateCode">The INEGI code of the state, "01" to "32".</param>
internal sealed record PostalAddress(
    string? Street,
    string? ExteriorNumber,
    string? InteriorNumber,
    string? Neighborhood,
    string? PostalCode,
    string? Municipality,
    string? Locality,
    string? StateCode)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The address as it is stored (JSON of the web, without nulls).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The stored address; an empty one when the column holds something that is not one (it was written by this class, so it never should).</summary>
    public static PostalAddress FromJson(string json) =>
        JsonSerializer.Deserialize<PostalAddress>(json, Json) ?? new PostalAddress(null, null, null, null, null, null, null, null);

    /// <summary>The errors of the address, by the path of each field under <paramref name="prefix"/> (07 §1.3).</summary>
    public static IEnumerable<(string Field, string Message)> Errors(string prefix, PostalAddress? address)
    {
        if (address is null)
        {
            yield return (prefix, "Falta el domicilio.");
            yield break;
        }

        foreach (var (name, value, max, label) in new (string, string?, int, string)[]
        {
            ("street", address.Street, 150, "La calle"),
            ("exteriorNumber", address.ExteriorNumber, 30, "El número exterior"),
            ("neighborhood", address.Neighborhood, 120, "La colonia"),
            ("municipality", address.Municipality, 120, "El municipio o alcaldía"),
        })
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > max)
            {
                yield return ($"{prefix}.{name}", $"{label} es obligatorio y lleva a lo más {max} caracteres.");
            }
        }

        foreach (var (name, value, max, label) in new (string, string?, int, string)[]
        {
            ("interiorNumber", address.InteriorNumber, 30, "El número interior"),
            ("locality", address.Locality, 120, "La localidad"),
        })
        {
            if (value is not null && (value.Trim().Length == 0 || value.Length > max))
            {
                yield return ($"{prefix}.{name}", $"{label}, si se indica, lleva de 1 a {max} caracteres.");
            }
        }

        if (address.PostalCode is not { Length: 5 } postalCode || !postalCode.All(char.IsAsciiDigit))
        {
            yield return ($"{prefix}.postalCode", "El código postal lleva cinco dígitos.");
        }

        if (StructureVocabulary.State(address.StateCode) is null)
        {
            yield return ($"{prefix}.stateCode", "La entidad federativa es su clave del INEGI, de 01 a 32.");
        }
    }
}

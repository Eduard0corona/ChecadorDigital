using Jornada.Infrastructure.Identity.Activation;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Activation;

/// <summary>
/// The activation code of a worker (05 §8.4, RF-ADM-008; BLK-F1-009 part 9a): 8 symbols of Crockford's base32 from the cryptographic generator, read the
/// way people type them, and kept only as the HMAC of the code and the employee number with the pepper of the platform (06 ENT-ActivationCode).
/// </summary>
public sealed class ActivationCodesTests
{
    private static readonly byte[] Pepper = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];

    [Fact]
    public void RF_ADM_008_a_new_code_has_8_symbols_of_crockfords_alphabet_and_two_are_never_alike()
    {
        var codes = Enumerable.Range(0, 2_000).Select(static _ => ActivationCodes.Generate()).ToList();

        codes.ShouldAllBe(static code => ActivationCodes.IsCanonical(code));
        codes.Distinct(StringComparer.Ordinal).Count().ShouldBe(codes.Count, "40 bits: a repeat in 2,000 codes would mean a broken generator");

        // Every symbol shows up, and none of the letters that Crockford leaves out.
        var symbols = string.Concat(codes);
        ActivationCodes.Alphabet.ShouldAllBe(symbol => symbols.Contains(symbol, StringComparison.Ordinal));
        symbols.IndexOfAny(['I', 'L', 'O', 'U']).ShouldBe(-1);
    }

    [Theory]
    [InlineData("K7M2QX9P", "K7M2QX9P", "canonical")]
    [InlineData("K7M2-QX9P", "K7M2QX9P", "as printed")]
    [InlineData(" k7m2 qx9p ", "K7M2QX9P", "lower case and spaces")]
    [InlineData("k7m2-qx9p", "K7M2QX9P", "lower case, as printed")]
    [InlineData("0O1IL000", "00111000", "O reads as zero, I and L as one")]
    [InlineData("A-B-C-D-E-F-G-H", "ABCDEFGH", "hyphens anywhere")]
    public void RF_ADM_008_a_code_is_read_the_way_people_type_it(string input, string expected, string reason)
    {
        ActivationCodes.TryNormalize(input, out var code).ShouldBeTrue(reason);
        code.ShouldBe(expected, reason);
    }

    [Theory]
    [InlineData(null, "absent")]
    [InlineData("", "empty")]
    [InlineData("K7M2QX9", "7 symbols")]
    [InlineData("K7M2QX9PA", "9 symbols")]
    [InlineData("K7M2QX9U", "U is not in the alphabet")]
    [InlineData("K7M2_QX9P", "an underscore")]
    [InlineData("K7M2QX9Ñ", "a letter outside ASCII")]
    [InlineData("K7M2.QX9P", "a dot")]
    [InlineData("------------------------------------K7M2QX9P", "longer than any typing of a code")]
    public void RF_ADM_008_anything_else_is_not_a_code(string? input, string reason)
    {
        ActivationCodes.TryNormalize(input, out var code).ShouldBeFalse(reason);
        code.ShouldBeNull(reason);
    }

    [Fact]
    public void RF_ADM_008_a_code_is_printed_in_two_groups_of_four()
    {
        ActivationCodes.Display("K7M2QX9P").ShouldBe("K7M2-QX9P");
        Should.Throw<ArgumentException>(() => ActivationCodes.Display("k7m2qx9p"));
        Should.Throw<ArgumentException>(() => ActivationCodes.Display("K7M2-QX9P"));
    }

    [Theory]
    [InlineData("E-1024", "E-1024")]
    [InlineData(" e-1024 ", "E-1024")]
    [InlineData("0001", "0001")]
    [InlineData("MTY/2024.07_A", "MTY/2024.07_A")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", "ABCDEFGHIJKLMNOPQRSTUVWXYZ012345")]
    public void RF_ADM_008_the_employee_number_is_taken_in_upper_case_with_the_rule_of_organization(string input, string expected)
    {
        ActivationCodes.TryNormalizeEmployeeNumber(input, out var number).ShouldBeTrue(input);
        number.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("-1024")]
    [InlineData("E 1024")]
    [InlineData("E\n1024")]
    [InlineData("ÑANDÚ-1")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456")]
    public void RF_ADM_008_an_employee_number_outside_the_rule_is_not_taken(string? input)
    {
        ActivationCodes.TryNormalizeEmployeeNumber(input, out var number).ShouldBeFalse(input);
        number.ShouldBeNull();
    }

    [Fact]
    public void RF_ADM_008_the_hash_is_the_hmac_of_the_code_and_the_employee_number_with_the_pepper()
    {
        var hasher = new ActivationCodeHasher(Pepper);

        // Computed outside .NET: HMAC-SHA256(00 01 … 1f, "jornada-activation-code/v1\nK7M2QX9P\nE-1024"). A change of the message breaks every code issued.
        Convert.ToHexString(hasher.Hash("K7M2QX9P", "E-1024")).ShouldBe("53279E7B990BA2A2C346097E5AE33801A01DD33B909F0A8CB00225A4A10CD78B");
        Convert.ToHexString(hasher.Hash("K7M2QX9P", "E-1025"))
            .ShouldBe("ED93F5463AC738E1AA2DD7DDE49C1D7D28C34B00B8617E09CF56FBCBC92D55C6", "the same code with another number is another hash");
        hasher.Hash("K7M2QX9P", "E-1024").Length.ShouldBe(ActivationCodeHasher.HashBytes);
        new ActivationCodeHasher([.. Pepper.Reverse()]).Hash("K7M2QX9P", "E-1024")
            .ShouldNotBe(hasher.Hash("K7M2QX9P", "E-1024"), "another pepper, another hash");
    }

    [Fact]
    public void RF_ADM_008_only_a_canonical_code_and_a_normalized_number_are_hashed_and_the_pepper_has_32_bytes()
    {
        var hasher = new ActivationCodeHasher(Pepper);

        Should.Throw<ArgumentException>(() => hasher.Hash("k7m2qx9p", "E-1024"), "lower case: TryNormalize first");
        Should.Throw<ArgumentException>(() => hasher.Hash("K7M2-QX9P", "E-1024"), "as printed");
        Should.Throw<ArgumentException>(() => hasher.Hash("K7M2QX9P", "e-1024"), "a number not normalized would miss its code");
        Should.Throw<ArgumentException>(() => hasher.Hash("K7M2QX9P", " E-1024"));
        Should.Throw<ArgumentException>(() => new ActivationCodeHasher(Pepper.AsSpan(0, 31)));

        var pepper = Pepper.ToArray();
        var copy = new ActivationCodeHasher(pepper);
        var before = copy.Hash("K7M2QX9P", "E-1024");
        pepper[0] ^= 0xFF;
        copy.Hash("K7M2QX9P", "E-1024").ShouldBe(before, "the hasher keeps its own copy of the pepper");
    }
}

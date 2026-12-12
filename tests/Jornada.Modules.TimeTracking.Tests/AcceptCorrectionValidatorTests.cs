using System.Buffers.Text;
using System.Security.Cryptography;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The shape of an acceptance (BLK-F1-019 part 19e-1; 07 <c>POST /corrections/{id}/accept</c>, RN-161): the <c>contentSha256</c> the worker saw is required,
/// and is 32 bytes in base64url without padding in the one form an encoder writes, so the same hash has one text; the messages never repeat it.
/// </summary>
public sealed class AcceptCorrectionValidatorTests
{
    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());
    private static readonly byte[] Hash = SHA256.HashData("la versión que vio el trabajador"u8);
    private static readonly string Content = Base64Url.EncodeToString(Hash);

    [Fact]
    public void The_hash_of_the_version_the_worker_saw_is_valid_and_reads_back_as_its_bytes()
    {
        Errors(Content).ShouldBeEmpty();
        AcceptCorrectionValidator.Sha256Of(Content).ShouldBe(Hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void An_acceptance_without_its_hash_is_refused(string? content) =>
        Errors(content).ShouldHaveSingleItem().ShouldBe(("contentSha256", "Indica el contentSha256 de la versión de la corrección que aceptas."));

    [Fact]
    public void A_hash_out_of_its_one_form_is_refused_and_the_message_does_not_repeat_it()
    {
        var alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var stray = alphabet[alphabet.IndexOf(Content[^1], StringComparison.Ordinal) ^ 1];
        foreach (var content in new[]
        {
            Content + "=",                                    // padding
            Content[..^1] + stray,                            // a stray bit in the last character
            Content[..^1] + "+",                              // base64, not base64url
            Content[..^1] + "!",                              // outside the alphabet
            " " + Content[1..],                               // a space where a character goes
            Content[..^1],                                    // 31 bytes and a half
            Base64Url.EncodeToString(SHA256.HashData(Hash).Concat(Hash).ToArray()), // 64 bytes
            Convert.ToHexString(Hash),                        // hex
        })
        {
            var errors = Errors(content).ToList();
            errors.ShouldHaveSingleItem().ShouldBe(("contentSha256", "Debe ser un SHA-256 en base64url sin relleno, como lo dio la corrección."), content);
            errors.ShouldAllBe(error => !error.Message.Contains(content, StringComparison.Ordinal));
            AcceptCorrectionValidator.Sha256Of(content).ShouldBeNull(content);
        }
    }

    private static IEnumerable<(string Field, string Message)> Errors(string? content) =>
        new AcceptCorrectionValidator().Validate(new AcceptCorrectionCommand(Person, Guid.CreateVersion7(), content, AuthenticatedAt: null))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}

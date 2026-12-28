using Jornada.Modules.Organization.Importing;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The codes of a failed import (<c>org.ImportJob.FailureCode</c>; resolution of the owner 8073872451 on PR #535, BLK-F1-009 part 9f-2b-2): a closed list
/// of stable codes, each with a generic message, and a failure without a code (legacy) that reads with its own message.
/// </summary>
public sealed class ImportFailureCodesTests
{
    [Fact]
    public void RF_ADM_007_the_failure_codes_are_a_closed_list_of_stable_codes_that_fit_their_column_each_with_a_generic_message()
    {
        ImportFailureCodes.All.ShouldBe(
            [
                "ImportFileMissing", "ImportFileChanged", "ImportFileTooLarge", "ImportFileNotText", "ImportFileEmpty", "ImportFileMalformed",
                "ImportMissingColumns", "ImportRepeatedColumn", "ImportUnknownColumn", "ImportTooManyRows", "ImportKindNotSupported", "RetriesExhausted", "RowsNotValid", "NoRowApplied",
            ],
            ignoreOrder: true);
        foreach (var code in ImportFailureCodes.All)
        {
            code.Length.ShouldBeLessThanOrEqualTo(ImportFailureCodes.MaxLength);
            code.ShouldAllBe(static character => char.IsAsciiLetter(character));
            ImportFailureCodes.Message(code).ShouldNotBe(ImportFailureCodes.UnknownMessage, code);

            // Generic: the same for every file, so it never carries a position, a column or a value of it.
            ImportFailureCodes.Message(code).ShouldNotContain("{");
        }

        // HaltReason is another thing (the stop of a confirmation in Committing): KeyConflict is never a failure.
        ImportFailureCodes.IsKnown("KeyConflict").ShouldBeFalse();
        ImportFailureCodes.IsKnown("importfilemissing").ShouldBeFalse("ordinal: the codes are case-sensitive");
        ImportFailureCodes.IsKnown(null).ShouldBeFalse();
    }

    [Fact]
    public void RF_ADM_007_a_failure_without_a_code_or_with_one_of_a_later_version_reads_with_the_message_of_a_failure_without_a_code()
    {
        ImportFailureCodes.Message(null).ShouldBe("La importación no se pudo validar: vuelve a subir el archivo.");
        ImportFailureCodes.Message("ImportSomethingNew").ShouldBe(ImportFailureCodes.UnknownMessage);
    }
}

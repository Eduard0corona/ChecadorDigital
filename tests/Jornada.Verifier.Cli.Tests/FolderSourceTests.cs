using System.Text;
using Shouldly;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>
/// The source of a folder (<see cref="PackageSource.FromDirectory"/>; BLK-F1-031 part 31b-1), as <c>directory_source</c> of the reference verifier: every
/// entry that is not a folder, hidden ones too, with its path relative to the folder joined by <c>/</c>, in ordinal order of UTF-16 code units; a
/// symbolic link, to a file or to a folder, never followed and never opened (an entry that cannot be read); a folder that cannot be listed, exit code 2.
/// </summary>
public sealed class FolderSourceTests
{
    [Fact]
    public void Every_file_is_listed_hidden_ones_too_in_ordinal_order_of_UTF_16_code_units()
    {
        using var folder = new TempFolder();
        string[] names = ["b.txt", "B.txt", "a/z.txt", "a/.oculto", ".git/config", "á.txt", "z\uE000.txt", "z\U0001F600.txt", "datos/marcajes.csv"];
        foreach (var name in names)
        {
            folder.Write(name, Encoding.UTF8.GetBytes(name));
        }

        Directory.CreateDirectory(folder.Combine("vacia", "tambien"));

        var source = PackageSource.FromDirectory(folder.Path);

        source.Paths.ShouldBe([.. names.Order(StringComparer.Ordinal)]);
        source.Paths.ToList().IndexOf("z\U0001F600.txt").ShouldBeLessThan(source.Paths.ToList().IndexOf("z\uE000.txt"), "a surrogate pair sorts before U+E000 in UTF-16 code units");
        source.Paths[^1].ShouldBe("á.txt");
        for (var index = 0; index < source.Paths.Count; index++)
        {
            using var stream = source.Open(index)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            Encoding.UTF8.GetString(copy.ToArray()).ShouldBe(source.Paths[index]);
        }
    }

    [Fact]
    public void A_symbolic_link_is_an_entry_that_is_never_followed()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Symbolic links need a privilege on Windows.");
            return;
        }

        using var folder = new TempFolder();
        var target = folder.Write("fuera/real.txt", "real"u8.ToArray());
        folder.Write("paquete/a.txt", "a"u8.ToArray());
        File.CreateSymbolicLink(folder.Combine("paquete", "enlace.txt"), target);
        Directory.CreateSymbolicLink(folder.Combine("paquete", "carpeta"), folder.Combine("fuera"));
        File.CreateSymbolicLink(folder.Combine("paquete", "roto.txt"), folder.Combine("no-existe"));

        var source = PackageSource.FromDirectory(folder.Combine("paquete"));

        source.Paths.ShouldBe(["a.txt", "carpeta", "enlace.txt", "roto.txt"]);
        for (var index = 1; index < source.Paths.Count; index++)
        {
            Should.Throw<IOException>(() => source.Open(index));
        }
    }

    [Fact]
    public void A_listed_file_that_is_a_symbolic_link_is_UnreadableEntry_and_exit_code_1()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Symbolic links need a privilege on Windows.");
            return;
        }

        using var folder = new TempFolder();
        foreach (var (path, content) in Vectors.Entries(Vectors.Case("intact, with the published keys")))
        {
            folder.Write("paquete/" + path, content);
        }

        var marcajes = folder.Combine("paquete", "datos", "marcajes.csv");
        File.Move(marcajes, folder.Combine("marcajes.csv"));
        File.CreateSymbolicLink(marcajes, folder.Combine("marcajes.csv"));

        var (code, output, error) = Cli.Run(folder.Combine("paquete"), "--json");

        (code, error).ShouldBe((1, string.Empty));
        Cli.Text(output).ShouldContain("""{"code":"UnreadableEntry","path":"datos/marcajes.csv"}""");
    }

    [Fact]
    public void A_folder_that_cannot_be_listed_is_exit_code_2_without_a_report()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix permissions.");
            return;
        }

        using var folder = new TempFolder();
        folder.Write("paquete/manifest.json", "{}"u8.ToArray());
        folder.Write("paquete/cerrada/archivo.txt", "x"u8.ToArray());
        File.SetUnixFileMode(folder.Combine("paquete", "cerrada"), UnixFileMode.None);
        try
        {
            _ = Directory.EnumerateFileSystemEntries(folder.Combine("paquete", "cerrada")).ToList();
            Assert.Skip("This user lists folders without permission (root).");
        }
        catch (UnauthorizedAccessException)
        {
        }

        Should.Throw<UnauthorizedAccessException>(() => PackageSource.FromDirectory(folder.Combine("paquete")));
        var (code, output, error) = Cli.Run(folder.Combine("paquete"));

        (code, output.Length).ShouldBe((2, 0));
        error.ShouldContain("no se pudo leer la carpeta del paquete");
    }

    [Fact]
    public void A_folder_that_does_not_exist_is_an_error_of_the_listing()
    {
        using var folder = new TempFolder();

        Should.Throw<DirectoryNotFoundException>(() => PackageSource.FromDirectory(folder.Combine("no-existe")));
    }
}

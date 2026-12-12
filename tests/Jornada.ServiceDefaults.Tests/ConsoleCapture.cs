namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Redirects <see cref="Console.Out"/> and <see cref="Console.Error"/> to memory while it lives. The real console logger provider
/// takes the writer when the host is built and prints on its own thread, so: create this BEFORE building the host and read
/// <see cref="Text"/> AFTER disposing the host (disposing the provider drains its queue). The assembly runs its tests sequentially
/// (see AssemblyInfo.cs), so nothing else writes to the console meanwhile.
/// </summary>
internal sealed class ConsoleCapture : IDisposable
{
    private readonly TextWriter _originalOut = Console.Out;
    private readonly TextWriter _originalError = Console.Error;
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();

    public ConsoleCapture()
    {
        Console.SetOut(_out);
        Console.SetError(_error);
    }

    /// <summary>Everything written to standard output and to standard error so far.</summary>
    public string Text => Read(_out) + Read(_error);

    public void Dispose()
    {
        Console.SetOut(_originalOut);
        Console.SetError(_originalError);
        _out.Dispose();
        _error.Dispose();
    }

    private static string Read(StringWriter writer)
    {
        lock (writer)
        {
            return writer.ToString();
        }
    }
}

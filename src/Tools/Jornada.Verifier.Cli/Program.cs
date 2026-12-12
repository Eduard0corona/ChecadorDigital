using Jornada.Verifier.Cli;

// jornada-verify (BLK-F1-031 part 31b-1): the only file of the CLI that touches the console. The command writes bytes to its own standard output and
// error (UTF-8, LF), so the text and the report are the same on every system and the tests run it in process with streams of their own.
#pragma warning disable RS0030 // Console: a command-line tool writes to its own standard streams; nothing here is a log of the platform (SEC-047, PRV-002).
using var output = Console.OpenStandardOutput();
using var error = Console.OpenStandardError();
#pragma warning restore RS0030
return VerifyCommand.Run(args, output, error);

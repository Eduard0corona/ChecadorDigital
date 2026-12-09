using Jornada.Infrastructure.Exports;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The store of the API when <c>Exports:ContainerUri</c> is not configured, which only Development and the tests allow (<see cref="ExportDownloadOptions"/>):
/// no export is generated there without a worker that has a container, so no file is downloaded, and any use is a bug that fails loudly. A deployed API
/// always has the container, or it does not start (part 29i-2).
/// </summary>
internal sealed class UnconfiguredExportBlobStore : IExportBlobStore
{
    private const string Message = "There is no container for the files of the exports: Exports:ContainerUri is not configured.";

    public string NewPath(Guid exportJobId) => throw new InvalidOperationException(Message);

    public IExportBlobUpload Start(string path, string contentType) => throw new InvalidOperationException(Message);

    public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken) => throw new InvalidOperationException(Message);

    public Task<bool> DeleteAsync(string path, CancellationToken cancellationToken) => throw new InvalidOperationException(Message);
}

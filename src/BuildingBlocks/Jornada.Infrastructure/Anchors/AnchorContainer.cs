using Azure.Storage.Blobs;

namespace Jornada.Infrastructure.Anchors;

/// <summary>The client of the container <c>anchors</c> of <c>Anchors:ContainerUri</c>, shared by the stores of the anchors of the host.</summary>
/// <param name="Client">The client, entered with the identity of the app.</param>
internal sealed record AnchorContainer(BlobContainerClient Client);

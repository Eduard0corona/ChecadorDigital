using System.Net.Sockets;
using System.Text;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>Sends bytes that no <see cref="HttpClient"/> would send, straight to Kestrel (the case of a hostile or broken caller).</summary>
internal static class RawHttp
{
    /// <summary>Connects to the host, writes <paramref name="request"/> as it is and reads until the server closes the connection.</summary>
    public static async Task<string> SendAsync(Uri address, string request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(address.Host, address.Port, cancellationToken);
        var stream = tcp.GetStream();
        await stream.WriteAsync(Encoding.Latin1.GetBytes(request), cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var answer = new StringBuilder();
        var buffer = new byte[4096];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            {
                answer.Append(Encoding.Latin1.GetString(buffer, 0, read));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The server kept the connection open: what arrived so far is the answer.
        }

        return answer.ToString();
    }
}

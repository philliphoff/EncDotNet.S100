namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// One WebSocket connection that exchanges text frames, as the drivers for
/// WebSocket AIS services use it. <see cref="ClientWebSocketTextTransport"/>
/// wraps a real socket; tests give a driver an in-process fake.
/// </summary>
public interface IWebSocketTextTransport : IAsyncDisposable
{
    /// <summary>Opens the connection.</summary>
    /// <param name="endpoint">The <c>ws</c> or <c>wss</c> address.</param>
    /// <param name="headers">Request headers to send with the handshake, such as <c>Authorization</c>; empty for none.</param>
    /// <param name="cancellationToken">Cancels the connect.</param>
    Task ConnectAsync(Uri endpoint, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken);

    /// <summary>Sends one text frame, such as one JSON object.</summary>
    /// <param name="payload">The text.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    Task SendTextAsync(string payload, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one text frame, or <see langword="null"/> once the peer has
    /// closed the connection.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<string?> ReceiveTextAsync(CancellationToken cancellationToken);
}

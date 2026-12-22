using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>
/// The base of every sonar provider. Derive from <see cref="SonarProvider{TOptions}"/>.
/// </summary>
public abstract class SonarProvider
{
    private protected SonarProvider()
    {
    }

    /// <summary>The sonar's make and model, which the host shows.</summary>
    public abstract string Model { get; }

    /// <summary>
    /// Whether the pings are made up, for a demonstration or a test. The host
    /// labels them and never mixes them with real ones. <c>false</c> by default.
    /// </summary>
    public virtual bool IsSimulated => false;

    /// <summary>
    /// Whether the returns are already level: corrected for roll and pitch.
    /// The host then doesn't correct them again. <c>false</c> by default.
    /// </summary>
    public virtual bool IsMotionCompensated => false;

    /// <summary>
    /// How the SDK batches the provider's pings. By default a ping goes out as
    /// soon as it's reported.
    /// </summary>
    public virtual AddinStreamOptions StreamOptions { get; } = new() { BatchInterval = TimeSpan.Zero, MaxBatchSize = 4, Capacity = 64 };

    internal abstract Task ServeAsync(SonarStreamCall call, CancellationToken cancellationToken);
}

/// <summary>
/// A sonar provider: serves the <c>sonar.provider.v1</c> capability. Register
/// it with <see cref="SonarAddinBuilderExtensions.AddSonarProvider{TProvider}"/>.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type, or <see cref="AddinNoOptions"/>.</typeparam>
/// <remarks>
/// The SDK creates the provider from the add-in's services for each call, so
/// its constructor can take services. It binds the options the host sends,
/// sends a status before anything else, writes pings from one writer, and
/// answers <c>GetCapabilities</c> without options, as the host asks before
/// every subscription.
/// </remarks>
public abstract class SonarProvider<TOptions> : SonarProvider, IAddinProvider
    where TOptions : class, IAddinOptions<TOptions>
{
    /// <summary>Creates a provider.</summary>
    protected SonarProvider()
    {
    }

    /// <inheritdoc />
    static void IAddinProvider.AddOptionsTo(AddinApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddOptions<TOptions>();
    }

    /// <summary>
    /// Reports pings for one subscription until <paramref name="cancellationToken"/>
    /// is cancelled, when the host ends the subscription or the add-in stops.
    /// By default it reports what <see cref="ReadAsync"/> returns.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>A task that completes when the provider has stopped reporting.</returns>
    /// <remarks>
    /// An exception other than cancellation ends the subscription: the SDK
    /// sends the host an <see cref="SonarProviderState.Error"/> status with the
    /// exception's message.
    /// </remarks>
    protected virtual async Task RunAsync(ISonarSession<TOptions> session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await foreach (var ping in ReadAsync(session, cancellationToken).ConfigureAwait(false))
        {
            await session.ReportPingAsync(ping, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Returns the pings for one subscription, for a provider that doesn't override <see cref="RunAsync"/>.</summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>The pings.</returns>
    /// <exception cref="NotSupportedException">The provider overrides neither this nor <see cref="RunAsync"/>.</exception>
    protected virtual IAsyncEnumerable<SonarPing> ReadAsync(ISonarSession<TOptions> session, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} must override RunAsync or ReadAsync.");

    internal override async Task ServeAsync(SonarStreamCall call, CancellationToken cancellationToken)
    {
        var options = call.GetBinder<TOptions>().BindOrThrow(call.Request.Config);
        var session = new SonarSession<TOptions>(options, call.Request, StreamOptions);
        await call.RunAsync(session, ct => RunAsync(session, ct), cancellationToken).ConfigureAwait(false);
    }
}

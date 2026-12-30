using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>
/// The base of every AIS provider. Derive from <see cref="AisProvider{TOptions}"/>.
/// </summary>
public abstract class AisProvider
{
    private protected AisProvider()
    {
    }

    /// <summary>
    /// Whether the traffic is real and current; <see cref="AddinSourceKind.Live"/>
    /// by default. The host tells its user when it isn't.
    /// </summary>
    public virtual AddinSourceKind SourceKind => AddinSourceKind.Live;

    /// <summary>
    /// Whether the provider reports targets it no longer hears, with
    /// <see cref="AisTargetLost"/>. <c>false</c> by default.
    /// </summary>
    public virtual bool ReportsLostTargets => false;

    /// <summary>
    /// The widest area, in degrees of latitude or longitude, that the provider's
    /// source can serve; 0, the default, for no limit.
    /// </summary>
    public virtual double MaxAreaSpanDegrees => 0;

    /// <summary>How the SDK batches the provider's reports.</summary>
    public virtual AddinStreamOptions StreamOptions { get; } = new();

    internal abstract Task ServeAsync(AisStreamCall call, CancellationToken cancellationToken);
}

/// <summary>
/// An AIS provider: serves the <c>ais.provider.v1</c> capability. Register it
/// with <see cref="AisAddinBuilderExtensions.AddAisProvider{TProvider}"/>.
/// </summary>
/// <typeparam name="TOptions">
/// The add-in's options type, or <see cref="AddinNoOptions"/>.
/// </typeparam>
/// <remarks>
/// <para>
/// The SDK creates the provider from the add-in's services for each
/// subscription, so its constructor can take services. Override
/// <see cref="RunAsync"/> to report targets as they come, or
/// <see cref="ReadAsync"/> to return them as a sequence.
/// </para>
/// <para>
/// The SDK checks that the host's first command is a subscription, binds the
/// options it sends, applies later area and MMSI commands to
/// <see cref="IAisSession{TOptions}.Filter"/>, drops reports the filter
/// doesn't want, writes reports in batches from one writer, and answers
/// <c>GetCapabilities</c>.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// public sealed class HarbourAisProvider(HarbourClient client) : AisProvider&lt;HarbourOptions&gt;
/// {
///     protected override async Task RunAsync(IAisSession&lt;HarbourOptions&gt; session, CancellationToken cancellationToken)
///     {
///         session.SetStatus(AisProviderState.Connecting);
///         await foreach (var message in client.ReadAsync(session.Options.Server, cancellationToken))
///         {
///             session.SetStatus(AisProviderState.Streaming);
///             await session.ReportAsync(message.ToReport(), cancellationToken);
///         }
///     }
/// }
/// </code>
/// </example>
public abstract class AisProvider<TOptions> : AisProvider, IAddinProvider
    where TOptions : class, IAddinOptions<TOptions>
{
    /// <summary>Creates a provider.</summary>
    protected AisProvider()
    {
    }

    /// <inheritdoc />
    static void IAddinProvider.AddOptionsTo(AddinApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddOptions<TOptions>();
    }

    /// <summary>
    /// Reports targets for one subscription until
    /// <paramref name="cancellationToken"/> is cancelled, when the host ends
    /// the subscription or the add-in stops. By default it reports what
    /// <see cref="ReadAsync"/> returns.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>A task that completes when the provider has stopped reporting.</returns>
    /// <remarks>
    /// An exception other than cancellation ends the subscription: the SDK
    /// sends the host an <see cref="AisProviderState.Error"/> status with the
    /// exception's message, and the host subscribes again later.
    /// </remarks>
    protected virtual async Task RunAsync(IAisSession<TOptions> session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await foreach (var report in ReadAsync(session, cancellationToken).ConfigureAwait(false))
        {
            await session.ReportAsync(report, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the targets for one subscription, for a provider that doesn't
    /// override <see cref="RunAsync"/>. The SDK drops the reports the filter
    /// doesn't want.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>The reports.</returns>
    /// <exception cref="NotSupportedException">The provider overrides neither this nor <see cref="RunAsync"/>.</exception>
    protected virtual IAsyncEnumerable<AisReport> ReadAsync(IAisSession<TOptions> session, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} must override RunAsync or ReadAsync.");

    internal override async Task ServeAsync(AisStreamCall call, CancellationToken cancellationToken)
    {
        var binder = call.GetBinder<TOptions>();
        var options = binder.BindOrThrow(call.Subscribe.Config);
        var session = new AisSession<TOptions>(options, call.Subscribe, StreamOptions);
        await call.RunAsync(session, ct => RunAsync(session, ct), cancellationToken).ConfigureAwait(false);
    }
}

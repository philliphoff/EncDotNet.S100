using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>
/// The base of every position provider. Derive from <see cref="PositionProvider{TOptions}"/>.
/// </summary>
public abstract class PositionProvider
{
    private protected PositionProvider()
    {
    }

    /// <summary>
    /// Whether the position is real and current; <see cref="AddinSourceKind.Live"/>
    /// by default. The host tells its user when it isn't.
    /// </summary>
    public virtual AddinSourceKind SourceKind => AddinSourceKind.Live;

    /// <summary>Whether the provider reports headings, in fixes or apart. <c>true</c> by default.</summary>
    public virtual bool ProvidesHeading => true;

    /// <summary>Whether the provider's fixes give their accuracy. <c>false</c> by default.</summary>
    public virtual bool ProvidesAccuracy => false;

    /// <summary>Whether the provider's fixes give the number of satellites. <c>false</c> by default.</summary>
    public virtual bool ProvidesSatellites => false;

    /// <summary>Whether the provider follows <see cref="PositionRequest.MinUpdateInterval"/>. <c>false</c> by default.</summary>
    public virtual bool SupportsRateControl => false;

    /// <summary>The most fixes a second the provider sends; 0, the default, when it doesn't say.</summary>
    public virtual double MaxUpdateRateHz => 0;

    /// <summary>
    /// How the SDK batches the provider's reports. By default a fix goes out as
    /// soon as it's reported.
    /// </summary>
    public virtual AddinStreamOptions StreamOptions { get; } = new() { BatchInterval = TimeSpan.Zero, MaxBatchSize = 50, Capacity = 1_000 };

    internal abstract Task ServeAsync(PositionStreamCall call, CancellationToken cancellationToken);

    internal abstract Task<PositionFix?> GetCurrentPositionCoreAsync(
        PositionQuery query,
        CancellationToken cancellationToken);
}

/// <summary>
/// A position provider: serves the <c>position.provider.v1</c> capability.
/// Register it with <see cref="PositionAddinBuilderExtensions.AddPositionProvider{TProvider}"/>.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type, or <see cref="AddinNoOptions"/>.</typeparam>
/// <remarks>
/// <para>
/// The SDK creates the provider from the add-in's services for each call, so
/// its constructor can take services. Override <see cref="RunAsync"/> to report
/// fixes as they come, or <see cref="ReadAsync"/> to return them as a sequence.
/// </para>
/// <para>
/// The SDK checks that the host's first command is a subscription, binds the
/// options it sends, applies later <c>UpdateRequest</c> commands to
/// <see cref="IPositionSession{TOptions}.Request"/>, writes reports from one
/// writer, and answers <c>GetCapabilities</c> and <c>GetCurrentPosition</c>.
/// </para>
/// </remarks>
public abstract class PositionProvider<TOptions> : PositionProvider, IAddinProvider
    where TOptions : class, IAddinOptions<TOptions>
{
    /// <summary>Creates a provider.</summary>
    protected PositionProvider()
    {
    }

    /// <inheritdoc />
    static void IAddinProvider.AddOptionsTo(AddinApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddOptions<TOptions>();
    }

    /// <summary>
    /// Reports fixes for one subscription until
    /// <paramref name="cancellationToken"/> is cancelled, when the host ends
    /// the subscription or the add-in stops. By default it reports what
    /// <see cref="ReadAsync"/> returns.
    /// </summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>A task that completes when the provider has stopped reporting.</returns>
    /// <remarks>
    /// An exception other than cancellation ends the subscription: the SDK
    /// sends the host an <see cref="PositionProviderState.Error"/> status with
    /// the exception's message.
    /// </remarks>
    protected virtual async Task RunAsync(IPositionSession<TOptions> session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await foreach (var fix in ReadAsync(session, cancellationToken).ConfigureAwait(false))
        {
            await session.ReportFixAsync(fix, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Returns the fixes for one subscription, for a provider that doesn't override <see cref="RunAsync"/>.</summary>
    /// <param name="session">The subscription.</param>
    /// <param name="cancellationToken">Cancelled when the subscription ends.</param>
    /// <returns>The fixes.</returns>
    /// <exception cref="NotSupportedException">The provider overrides neither this nor <see cref="RunAsync"/>.</exception>
    protected virtual IAsyncEnumerable<PositionFix> ReadAsync(IPositionSession<TOptions> session, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} must override RunAsync or ReadAsync.");

    /// <summary>
    /// Answers the host's one-shot question "where am I?". By default it
    /// returns the latest fix of a subscription that's running, if any.
    /// </summary>
    /// <param name="options">The options the host sent, bound and validated.</param>
    /// <param name="accuracy">The accuracy the host would like.</param>
    /// <param name="latest">The latest fix of a running subscription, or <c>null</c>.</param>
    /// <param name="cancellationToken">Cancelled when the host gives up.</param>
    /// <returns>
    /// The fix, or <c>null</c> when the provider can't answer quickly; the host
    /// then subscribes and waits for the first fix.
    /// </returns>
    protected virtual Task<PositionFix?> GetCurrentPositionAsync(
        TOptions options,
        PositionAccuracy accuracy,
        PositionFix? latest,
        CancellationToken cancellationToken) =>
        Task.FromResult(latest);

    internal override async Task ServeAsync(PositionStreamCall call, CancellationToken cancellationToken)
    {
        var options = call.GetBinder<TOptions>().BindOrThrow(call.Subscribe.Config);
        var session = new PositionSession<TOptions>(options, call.Subscribe, StreamOptions, call.Latest);
        await call.RunAsync(session, ct => RunAsync(session, ct), cancellationToken).ConfigureAwait(false);
    }

    internal override Task<PositionFix?> GetCurrentPositionCoreAsync(PositionQuery query, CancellationToken cancellationToken)
    {
        var options = query.GetBinder<TOptions>().BindOrThrow(query.Request.Config);
        return GetCurrentPositionAsync(options, PositionMapping.FromProto(query.Request.DesiredAccuracy), query.Latest.Current, cancellationToken);
    }
}

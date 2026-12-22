using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Configures an add-in before it starts: its services, options type and
/// capabilities. Created by <see cref="AddinApplication.CreateBuilder(string[])"/>.
/// </summary>
public sealed class AddinApplicationBuilder
{
    // gRPC needs these members of a service type; matches Grpc.AspNetCore's MapGrpcService.
    internal const DynamicallyAccessedMemberTypes ServiceMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.PublicMethods
        | DynamicallyAccessedMemberTypes.NonPublicMethods;

    private readonly WebApplicationBuilder _web;
    private readonly AddinListenOptions? _listen;
    private readonly AddinManifestRequest? _manifestRequest;
    private readonly Func<string, string?> _environment;
    private readonly List<string> _capabilities = [];
    private readonly List<string> _hostServices = [];
    private readonly List<Action<IEndpointRouteBuilder>> _mappings = [];
    private IReadOnlyList<AddinOptionDescriptor> _options = [];
    private Func<IServiceProvider, IReadOnlyDictionary<string, string>, IReadOnlyList<string>>? _validateOptions;
    private Type? _optionsType;
    private bool _hostContextAdded;
    private bool _built;

    internal AddinApplicationBuilder(string[] args, AddinIdentity identity, Func<string, string?> environment)
    {
        Identity = identity;
        _environment = environment;
        _listen = AddinListenOptions.Parse(args, environment);
        _manifestRequest = AddinManifestRequest.Parse(args);

        _web = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args });

        // Standard output carries only the READY line; the host forwards each
        // line of standard error to its log.
        _web.Logging.ClearProviders();
        _web.Logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.ColorBehavior = LoggerColorBehavior.Disabled;
        });
        _web.Logging.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        _web.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        _web.WebHost.ConfigureKestrel(ConfigureKestrel);
        _web.Services.AddGrpc();
        _web.Services.AddHealthChecks();
    }

    /// <summary>
    /// The add-in's identity. By default it's read from the add-in's assembly;
    /// see <see cref="AddinIdentity.FromAssembly"/>.
    /// </summary>
    public AddinIdentity Identity { get; set; }

    /// <summary>The add-in's services.</summary>
    public IServiceCollection Services => _web.Services;

    /// <summary>The add-in's configuration: its command line and environment variables.</summary>
    public ConfigurationManager Configuration => _web.Configuration;

    /// <summary>The add-in's logging. Every log goes to standard error, which the host writes to its own log.</summary>
    public ILoggingBuilder Logging => _web.Logging;

    /// <summary>
    /// Registers the add-in's options type. Its descriptors and defaults go into
    /// <c>GetManifest</c>, <c>ValidateConfig</c> binds and validates with it, and
    /// an <see cref="AddinOptionsBinder{TOptions}"/> is added to the services for
    /// the capabilities to bind the configuration each subscription sends.
    /// </summary>
    /// <typeparam name="TOptions">
    /// A <c>partial record</c> marked with <see cref="AddinOptionsAttribute"/>.
    /// </typeparam>
    /// <returns>This builder.</returns>
    /// <exception cref="InvalidOperationException">A different options type is already registered.</exception>
    /// <remarks>
    /// Registering a provider of a capability package, such as
    /// <c>AddAisProvider</c>, registers its options type, so an add-in with a
    /// provider doesn't need to call this. Calling it again with the same type
    /// does nothing.
    /// </remarks>
    public AddinApplicationBuilder AddOptions<TOptions>()
        where TOptions : class, IAddinOptions<TOptions>
    {
        ThrowIfBuilt();
        if (_optionsType == typeof(TOptions))
        {
            return this;
        }

        if (_optionsType is not null)
        {
            throw new InvalidOperationException(
                $"An add-in has one options type, and {_optionsType.Name} is already registered; {typeof(TOptions).Name} can't be added too.");
        }

        _optionsType = typeof(TOptions);
        _options = TOptions.Descriptors;
        _validateOptions = static (services, config) =>
            services.GetRequiredService<AddinOptionsBinder<TOptions>>().Bind(config).Errors;
        Services.AddSingleton<AddinOptionsBinder<TOptions>>();
        return this;
    }

    /// <summary>
    /// Serves a capability's gRPC service and reports the capability in
    /// <c>GetManifest</c>.
    /// </summary>
    /// <typeparam name="TService">The service, derived from the capability's generated base class, such as <c>AisProvider.AisProviderBase</c>.</typeparam>
    /// <param name="capabilityId">The capability identifier, such as <see cref="AddinCapabilities.AisProviderV1"/>.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="InvalidOperationException">The capability is already registered.</exception>
    public AddinApplicationBuilder AddCapability<[DynamicallyAccessedMembers(ServiceMembers)] TService>(string capabilityId)
        where TService : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(capabilityId);
        ThrowIfBuilt();
        if (_capabilities.Contains(capabilityId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Capability '{capabilityId}' is already registered.");
        }

        _capabilities.Add(capabilityId);
        _mappings.Add(static endpoints => endpoints.MapGrpcService<TService>());
        return this;
    }

    /// <summary>
    /// Declares a host-context service the add-in reads from the host, such as
    /// <see cref="AddinHostServices.OwnShipV1"/>. It goes into <c>GetManifest</c>
    /// and <c>addin.json</c>, and the user grants it when allowing the add-in.
    /// The host gives the add-in the socket and token to call it in
    /// <see cref="AddinHostServices.UnixSocketEnvironmentVariable"/> and
    /// <see cref="AddinHostServices.TokenEnvironmentVariable"/>.
    /// </summary>
    /// <param name="serviceId">The service identifier.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="serviceId"/> isn't a service identifier, or names a scope.</exception>
    public AddinApplicationBuilder AddHostService(string serviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceId);
        ThrowIfBuilt();
        if (!AddinHostServices.IsValidId(serviceId))
        {
            throw new ArgumentException(
                $"'{serviceId}' isn't a host service identifier such as '{AddinHostServices.OwnShipV1}'; scopes aren't supported yet.",
                nameof(serviceId));
        }

        if (!_hostServices.Contains(serviceId, StringComparer.Ordinal))
        {
            _hostServices.Add(serviceId);
        }

        AddHostContext();
        return this;
    }

    /// <summary>
    /// Declares the host-context services the add-in reads, as
    /// <see cref="AddHostService"/> does for each, and adds an
    /// <see cref="IHostContext"/> to the services for its providers to call them.
    /// </summary>
    /// <param name="configure">Chooses the services, such as <c>services =&gt; services.OwnShip().Environment()</c>.</param>
    /// <returns>This builder.</returns>
    /// <example>
    /// <code language="csharp">
    /// builder.UseHostServices(services => services.OwnShip().Environment());
    /// </code>
    /// </example>
    public AddinApplicationBuilder UseHostServices(Action<AddinHostServicesBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ThrowIfBuilt();
        configure(new AddinHostServicesBuilder(this));
        AddHostContext();
        return this;
    }

    /// <summary>Builds the add-in.</summary>
    /// <returns>The add-in, not yet started.</returns>
    /// <exception cref="InvalidOperationException">
    /// The identity isn't valid, no capability is registered, or the builder was already built.
    /// </exception>
    public AddinApplication Build()
    {
        ThrowIfBuilt();
        Identity.Validate();
        if (_capabilities.Count == 0)
        {
            throw new InvalidOperationException("An add-in serves at least one capability; register one with AddCapability.");
        }

        _built = true;
        var manifest = CreateManifest();
        var environment = new AddinEnvironment(Identity.Id, _listen?.Transport ?? AddinTransport.UnixSocket, _environment);
        Services.AddSingleton(manifest);
        Services.AddSingleton<IAddinEnvironment>(environment);
        var validateOptions = _validateOptions;
        Services.AddSingleton(services => new AddinConfigValidator(
            validateOptions is null ? null : config => validateOptions(services, config)));

        var web = _web.Build();
        web.MapGrpcService<AddinHostService>();
        foreach (var map in _mappings)
        {
            map(web);
        }

        return new AddinApplication(web, manifest, Identity, environment, _listen, _manifestRequest);
    }

    private void AddHostContext()
    {
        if (_hostContextAdded)
        {
            return;
        }

        _hostContextAdded = true;
        var environment = _environment;
        Services.AddOptions<AddinHostContextOptions>().Configure(options =>
        {
            options.SocketPath ??= environment(AddinHostServices.UnixSocketEnvironmentVariable);
            options.Token ??= environment(AddinHostServices.TokenEnvironmentVariable);
        });
        Services.AddSingleton<HostContext>();
        Services.AddSingleton<IHostContext>(static services => services.GetRequiredService<HostContext>());
    }

    private AddinManifest CreateManifest()
    {
        var manifest = new AddinManifest
        {
            Id = Identity.Id,
            Version = Identity.Version,
            DisplayName = Identity.DisplayName ?? string.Empty,
            Description = Identity.Description ?? string.Empty,
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        manifest.Capabilities.AddRange(_capabilities);
        manifest.HostServices.AddRange(_hostServices);
        foreach (var option in _options)
        {
            var field = new OptionFieldSchema
            {
                Name = option.Name,
                Label = option.Label,
                Description = option.Description ?? string.Empty,
                Kind = KindOf(option.Kind),
                Required = option.Required,
                EnvironmentVariable = option.EnvironmentVariable ?? string.Empty,
            };
            field.Choices.AddRange(option.Choices);
            manifest.Options.Add(field);
            if (option.DefaultValue is not null)
            {
                manifest.DefaultOptions[option.Name] = option.DefaultValue;
            }
        }

        return manifest;
    }

    private static OptionKind KindOf(AddinOptionKind kind) => kind switch
    {
        AddinOptionKind.Secret => OptionKind.Secret,
        AddinOptionKind.Boolean => OptionKind.Boolean,
        AddinOptionKind.Integer => OptionKind.Integer,
        AddinOptionKind.Number => OptionKind.Number,
        AddinOptionKind.Duration => OptionKind.Duration,
        AddinOptionKind.Url => OptionKind.Url,
        AddinOptionKind.Choice => OptionKind.Choice,
        _ => OptionKind.Text,
    };

    private void ConfigureKestrel(KestrelServerOptions options)
    {
        static void Http2(ListenOptions listen) => listen.Protocols = HttpProtocols.Http2;

        switch (_listen)
        {
            case { Transport: AddinTransport.Tcp, Port: 0 }:
                // Kestrel picks a free port only on an explicit address, not on localhost.
                options.Listen(System.Net.IPAddress.Loopback, 0, Http2);
                break;
            case { Transport: AddinTransport.Tcp } tcp:
                options.ListenLocalhost(tcp.Port, Http2);
                break;
            case { SocketPath: { } socketPath }:
                options.ListenUnixSocket(socketPath, Http2);
                break;
        }
    }

    private void ThrowIfBuilt()
    {
        if (_built)
        {
            throw new InvalidOperationException("The add-in is already built.");
        }
    }
}

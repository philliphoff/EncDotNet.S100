using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// The listening rules the HTTP-serving commands (<c>feed serve</c>,
/// <c>tiles serve</c>) share: localhost by default, and an access token in
/// every URL when serving beyond this machine, and a health check outside it.
/// </summary>
internal static class ServeHost
{
    /// <summary>The health check's path, <c>/healthz</c>, which is outside any token.</summary>
    public const string HealthPath = "/healthz";

    /// <summary>The response header of <see cref="HealthPath"/> carrying the data revision, when there is one.</summary>
    public const string RevisionHeader = "S100-Revision";

    /// <summary>
    /// Maps <see cref="HealthPath"/>, which answers <c>200 OK</c> with the text
    /// <c>ok</c> while the server runs. It sits outside the token prefix so a
    /// container or load balancer health check needs no token, and it says
    /// nothing about what's served beyond, with <paramref name="revision"/>, an
    /// opaque <see cref="RevisionHeader"/> (issue #1497).
    /// </summary>
    /// <param name="endpoints">The routes to add to.</param>
    /// <param name="revision">The current data revision; <see langword="null"/> (or returning it) for none.</param>
    public static void MapHealth(IEndpointRouteBuilder endpoints, Func<string?>? revision = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(HealthPath, context =>
        {
            context.Response.ContentType = "text/plain";
            context.Response.Headers.CacheControl = "no-store";
            if (revision?.Invoke() is { } current)
                context.Response.Headers[RevisionHeader] = current;
            return context.Response.WriteAsync("ok");
        });
    }

    /// <summary>
    /// Serves every route under <paramref name="prefix"/>, <c>/{token}</c>: a
    /// request under it continues with the token moved to its path base, so
    /// links a page builds keep it; any other request but the health check is
    /// not found. Call it before <c>UseRouting</c>. The token must not be in a
    /// route's template instead: ASP.NET Core's metrics report the template as
    /// <c>http.route</c>.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="prefix">The token's path segment.</param>
    /// <param name="redirectBare">Whether the prefix alone redirects to its slashed URL, for a page that loads its files relative to itself.</param>
    public static void UseTokenPathBase(WebApplication app, PathString prefix, bool redirectBare)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use((context, next) =>
        {
            var request = context.Request;
            if (request.Path.StartsWithSegments(prefix, out var matched, out var rest))
            {
                if (!rest.HasValue && redirectBare)
                {
                    context.Response.Redirect(request.PathBase + prefix + "/" + request.QueryString);
                    return Task.CompletedTask;
                }

                request.PathBase = request.PathBase.Add(matched);
                request.Path = rest.HasValue ? rest : "/";
                return next(context);
            }

            if (request.Path == HealthPath)
                return next(context);

            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
    }

    /// <summary>Checks <c>--host</c>, <c>--port</c>, <c>--token</c> and <c>--no-token</c>.</summary>
    public static ValidationResult Validate(string host, int port, string? token, bool noToken)
    {
        if (!IPAddress.TryParse(host, out _))
            return ValidationResult.Error($"'{host}' is not an IP address.");
        if (port is < 0 or > 65535)
            return ValidationResult.Error("--port must be between 0 and 65535.");
        if (token is not null && noToken)
            return ValidationResult.Error("--token and --no-token are mutually exclusive.");
        if (token is not null && (token.Length == 0 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')))
            return ValidationResult.Error("--token may contain only letters, digits, '-' and '_'.");
        return ValidationResult.Success();
    }

    /// <summary>The given token; otherwise a random one when serving beyond this machine (unless <paramref name="noToken"/>).</summary>
    public static string? ResolveToken(string? token, bool noToken, IPAddress address)
    {
        if (token is not null)
            return token;
        if (noToken || IPAddress.IsLoopback(address))
            return null;

        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>The addresses to print: the address itself, or each of this machine's addresses when listening on all.</summary>
    public static IReadOnlyList<IPAddress> DisplayAddresses(IPAddress address)
    {
        if (!address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any))
            return [address];

        var local = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .Distinct()
            .ToArray();
        return local.Length > 0 ? local : [IPAddress.Loopback];
    }

    /// <summary>The base URL for a host, port and token, e.g. <c>http://192.168.1.20:8100/&lt;token&gt;/</c>.</summary>
    public static Uri BaseUri(IPAddress address, int port, string? token)
    {
        var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        var prefix = token is null ? string.Empty : Uri.EscapeDataString(token) + "/";
        return new Uri(string.Create(CultureInfo.InvariantCulture, $"http://{host}:{port}/{prefix}"));
    }

    /// <summary>
    /// <paramref name="url"/> as the startup output shows it: a generated
    /// token is shown, because clients need it, but one given with
    /// <c>--token</c> is masked, so it stays out of captured output.
    /// </summary>
    /// <param name="url">A URL that may carry the token.</param>
    /// <param name="givenToken">The <c>--token</c> value, if any.</param>
    public static string DisplayUrl(string url, string? givenToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        return givenToken is null ? url : url.Replace("/" + givenToken + "/", "/" + SecretRedactor.Mask + "/", StringComparison.Ordinal);
    }

    /// <summary>
    /// A slim web application builder that watches no files (issue #1506) and
    /// logs to <paramref name="loggers"/> (issue #2206).
    /// </summary>
    /// <remarks>
    /// By default the host roots its content at the working directory and
    /// reloads <c>appsettings.json</c> on change, which puts a file watcher on
    /// that whole tree. On Windows a working directory given as an 8.3 short
    /// path makes that watcher throw on a rename event that arrives with the
    /// long path, on a thread pool thread, which ends the process. The servers
    /// read no configuration files, so the content root is the app's own
    /// folder and configuration doesn't reload: nothing is watched.
    /// </remarks>
    /// <param name="loggers">Where the web host and the server log; <see langword="null"/> for nowhere. The caller disposes it.</param>
    public static WebApplicationBuilder CreateBuilder(ILoggerFactory? loggers = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = ["--" + ReloadConfigOnChangeKey + "=false"],
        });
        builder.Logging.ClearProviders();
        if (loggers is not null)
            builder.Services.Replace(ServiceDescriptor.Singleton(loggers));
        return builder;
    }

    /// <summary>The host setting that turns configuration reload on change on or off.</summary>
    internal const string ReloadConfigOnChangeKey = "hostBuilder:reloadConfigOnChange";
}

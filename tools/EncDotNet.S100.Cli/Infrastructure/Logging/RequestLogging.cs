using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// Logs each HTTP request a serve command answers (issues #2205, #2206) to
/// <see cref="LogCategories.Requests"/>: its method, path, status and
/// duration, and the client's IP address when
/// <see cref="LogCategories.ClientAddress"/> is on.
/// </summary>
/// <remarks>
/// The query isn't logged. When the URLs carry an access token, the first
/// path segment is always masked, whether or not it's the right token: a
/// wrong one can be an old token, or the right one mistyped.
/// </remarks>
internal static partial class RequestLogging
{
    /// <summary>The status logged when the client left before an answer started, as nginx logs it.</summary>
    internal const int ClientClosedRequest = 499;

    /// <summary>Adds the request log. Call it before any other middleware, so it sees the final status.</summary>
    /// <param name="app">The application.</param>
    /// <param name="tokenInPath">Whether the first path segment of a URL is an access token.</param>
    public static void Use(WebApplication app, bool tokenInPath)
    {
        ArgumentNullException.ThrowIfNull(app);
        var loggers = app.Services.GetRequiredService<ILoggerFactory>();
        var requests = loggers.CreateLogger(LogCategories.Requests);
        var addresses = loggers.CreateLogger(LogCategories.ClientAddress);

        app.Use(async (context, next) =>
        {
            // Healthy checks come every few seconds from a container platform.
            var isHealth = context.Request.Path == ServeHost.HealthPath;
            if (!requests.IsEnabled(isHealth ? LogLevel.Debug : LogLevel.Information))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            // Read before the token's middleware moves it to the path base.
            var method = context.Request.Method;
            var path = isHealth ? ServeHost.HealthPath : DisplayPath(context.Request.Path, tokenInPath);
            var address = addresses.IsEnabled(LogLevel.Information) ? DisplayAddress(context.Connection.RemoteIpAddress) : null;
            var start = Stopwatch.GetTimestamp();
            var failed = false;
            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch
            {
                failed = true;
                throw;
            }
            finally
            {
                var status = context.Response.HasStarted ? context.Response.StatusCode
                    : context.RequestAborted.IsCancellationRequested ? ClientClosedRequest
                    : failed ? StatusCodes.Status500InternalServerError
                    : context.Response.StatusCode;
                var elapsed = Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 1);
                var level = isHealth && status < 400 ? LogLevel.Debug : LogLevel.Information;
                if (address is null)
                    LogRequest(requests, level, method, path, status, elapsed);
                else
                    LogRequestWithClient(requests, level, method, path, status, elapsed, address);
            }
        });
    }

    /// <summary>The path as logged: percent-encoded, so it can't break a line, with the token's segment masked.</summary>
    internal static string DisplayPath(PathString path, bool tokenInPath)
    {
        var text = path.ToUriComponent();
        if (!tokenInPath || text.Length <= 1)
            return text;
        var end = text.IndexOf('/', 1);
        return "/" + SecretRedactor.Mask + (end < 0 ? string.Empty : text[end..]);
    }

    /// <summary>The address as logged; an IPv4 client of an IPv6 socket shows as IPv4.</summary>
    internal static string DisplayAddress(IPAddress? address) =>
        address is null ? "unknown" : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();

    [LoggerMessage(EventId = 1, Message = "{Method} {Path} {StatusCode} {ElapsedMilliseconds}ms")]
    private static partial void LogRequest(
        ILogger logger, LogLevel level, string method, string path, int statusCode, double elapsedMilliseconds);

    [LoggerMessage(EventId = 2, Message = "{Method} {Path} {StatusCode} {ElapsedMilliseconds}ms client={ClientAddress}")]
    private static partial void LogRequestWithClient(
        ILogger logger, LogLevel level, string method, string path, int statusCode, double elapsedMilliseconds, string clientAddress);
}

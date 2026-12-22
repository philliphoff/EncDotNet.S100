using System.Security.Cryptography;
using System.Text;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>What one launch's endpoint checks each call against.</summary>
internal sealed record AddinHostServicesGate(AddinHostServiceCatalog Catalog, AddinCaller Caller, string Token);

/// <summary>
/// Refuses a call without the launch's token (<c>Unauthenticated</c>) and a
/// call to a service the add-in wasn't granted (<c>PermissionDenied</c>), and
/// tells the services which add-in is calling.
/// </summary>
internal sealed class AddinHostServicesInterceptor(AddinHostServicesGate gate, ILogger<AddinHostServicesInterceptor> logger) : Interceptor
{
    private readonly byte[] _token = Encoding.UTF8.GetBytes(gate.Token);

    public override Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        Admit(context);
        return continuation(request, context);
    }

    public override Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Admit(context);
        return continuation(request, responseStream, context);
    }

    public override Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        ServerCallContext context,
        ClientStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Admit(context);
        return continuation(requestStream, context);
    }

    public override Task DuplexStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        DuplexStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Admit(context);
        return continuation(requestStream, responseStream, context);
    }

    private void Admit(ServerCallContext context)
    {
        var presented = context.RequestHeaders.GetValue(AddinHostServices.TokenMetadataKey);
        if (presented is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), _token))
        {
            logger.LogWarning("Refused a call to {Method} for add-in {Id}: the token is missing or wrong.", context.Method, gate.Caller.AddinId);
            throw new RpcException(new Status(StatusCode.Unauthenticated, $"Send the token from {AddinHostServices.TokenEnvironmentVariable} as '{AddinHostServices.TokenMetadataKey}'."));
        }

        var serviceName = ServiceNameOf(context.Method);
        if (!string.Equals(serviceName, HostInfo.Descriptor.FullName, StringComparison.Ordinal)
            && gate.Catalog.Services.FirstOrDefault(s => string.Equals(s.GrpcServiceName, serviceName, StringComparison.Ordinal)) is { } service
            && !gate.Caller.IsGranted(service.Id))
        {
            logger.LogWarning("Refused a call to {Method}: add-in {Id} wasn't granted {Service}.", context.Method, gate.Caller.AddinId, service.Id);
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"The add-in wasn't granted '{service.Id}'; list it in hostServices in addin.json."));
        }

        context.UserState[AddinCallerExtensions.UserStateKey] = gate.Caller;
    }

    // "/encdotnet.s100.host.v1.OwnShip/Get" → "encdotnet.s100.host.v1.OwnShip".
    private static string ServiceNameOf(string method)
    {
        var trimmed = method.AsSpan().TrimStart('/');
        var slash = trimmed.IndexOf('/');
        return (slash < 0 ? trimmed : trimmed[..slash]).ToString();
    }
}

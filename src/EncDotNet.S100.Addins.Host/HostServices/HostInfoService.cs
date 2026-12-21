using EncDotNet.S100.Addins.Protocol.Host.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Serves <c>HostInfo</c> to one add-in: the status of each host service it declared or the host serves.</summary>
internal sealed class HostInfoService(AddinHostServiceCatalog catalog, AddinCaller caller) : HostInfo.HostInfoBase
{
    public override Task<GetServicesResponse> GetServices(GetServicesRequest request, ServerCallContext context) =>
        Task.FromResult(Describe(catalog, caller));

    internal static GetServicesResponse Describe(AddinHostServiceCatalog catalog, AddinCaller caller)
    {
        var response = new GetServicesResponse { HostName = catalog.HostName };
        var ids = caller.GrantedServices
            .Concat(catalog.Services.Select(s => s.Id))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            response.Services.Add(new HostServiceInfo
            {
                Id = id,
                Status = catalog.Find(id) is null
                    ? HostServiceStatus.NotInHost
                    : caller.IsGranted(id) ? HostServiceStatus.Available : HostServiceStatus.NotGranted,
            });
        }

        return response;
    }
}

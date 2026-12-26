using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EncDotNet.S100.ExchangeSets.Protection;

namespace EncDotNet.S100.ExchangeSets.Tests;

/// <summary>A test Scheme Administrator and a data-server certificate it issued.</summary>
internal sealed class TestScheme : IDisposable
{
    public const string SchemeAdministratorId = "TEST-SA";
    public const string DataServerId = "urn:test:data-server";

    private readonly X509Certificate2 _root;

    public TestScheme()
    {
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var rootRequest = new CertificateRequest("CN=Test Scheme Administrator", rootKey, HashAlgorithmName.SHA384);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.DigitalSignature, true));
        _root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var serverRequest = new CertificateRequest("CN=Test Data Server", serverKey, HashAlgorithmName.SHA384);
        serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        using var issued = serverRequest.Create(
            _root, _root.NotBefore.AddMinutes(1), _root.NotAfter.AddMinutes(-1), RandomNumberGenerator.GetBytes(16));
        DataServer = issued.CopyWithPrivateKey(serverKey);
        TrustAnchors = new TrustAnchorOptions { TrustedRoots = [_root] };
    }

    public X509Certificate2 DataServer { get; }

    public TrustAnchorOptions TrustAnchors { get; }

    public Part15Signer CreateSigner() => new(DataServer, DataServerId, SchemeAdministratorId);

    /// <summary>A data-server certificate for <paramref name="key"/>, without its private key.</summary>
    public X509Certificate2 Issue(ECDsa key)
    {
        var request = new CertificateRequest("CN=Test Data Server", key, HashAlgorithmName.SHA384);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        return request.Create(_root, _root.NotBefore.AddMinutes(1), _root.NotAfter.AddMinutes(-1), RandomNumberGenerator.GetBytes(16));
    }

    public void Dispose()
    {
        DataServer.Dispose();
        _root.Dispose();
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Addins.Tests;

/// <summary><see cref="AisEndpointProbe"/> against real servers on this computer.</summary>
[Collection(SampleAddinCollection.Name)]
public sealed class AisEndpointProbeTests
{
    [Fact]
    public async Task A_working_endpoint_returns_its_manifest()
    {
        var ct = TestContext.Current.CancellationToken;

        // Port 0: the add-in takes a free port itself and says which, so nothing
        // else can take the port between choosing it and listening on it.
        using var sample = Process.Start(new ProcessStartInfo("dotnet")
        {
            ArgumentList = { OutOfProcGrpcAisAddinTests.FindSampleAddinDll(), "--port", "0" },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        Assert.NotNull(sample);
        sample.BeginErrorReadLine();
        try
        {
            var ready = await sample.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(SampleAddinCollection.WaitTimeout, ct);
            Assert.NotNull(ready);
            Assert.StartsWith("READY http://127.0.0.1:", ready, StringComparison.Ordinal);
            var address = new Uri(ready["READY ".Length..]);

            var result = await AisEndpointProbe.TryAsync(address, SampleAddinCollection.WaitTimeout, ct);

            Assert.True(result.Manifest is not null, $"The probe failed: {result.Failure}, {result.Error}");
            Assert.Equal("sample.ais.simulator", result.Manifest.Id);
            Assert.Equal(2, AddinOptionSchemaMapper.ToSourceOptionFields(result.Manifest).Count);
        }
        finally
        {
            sample.StandardInput.Close();
            await sample.WaitForExitAsync(ct).WaitAsync(SampleAddinCollection.WaitTimeout, ct);
        }
    }

    [Fact]
    public async Task An_address_where_nothing_listens_is_unreachable()
    {
        var result = await AisEndpointProbe.TryAsync(
            new Uri($"http://127.0.0.1:{FreePort()}"), SampleAddinCollection.WaitTimeout, TestContext.Current.CancellationToken);

        Assert.Null(result.Manifest);
        Assert.Equal(AisConnectionFailure.Unreachable, result.Failure);
    }

    [Fact]
    public async Task A_server_that_never_answers_times_out_and_can_be_cancelled()
    {
        var ct = TestContext.Current.CancellationToken;
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var address = new Uri($"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}");

        var result = await AisEndpointProbe.TryAsync(address, TimeSpan.FromMilliseconds(200), ct);
        Assert.Equal(AisConnectionFailure.TimedOut, result.Failure);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AisEndpointProbe.TryAsync(address, cancellationToken: cancel.Token));
    }

    [Fact]
    public async Task A_certificate_this_computer_does_not_trust_is_refused_and_says_so()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "SslStream needs a persisted key on Windows.");
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var certificate = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            await using var tls = new SslStream(client.GetStream());
            try
            {
                await tls.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions { ServerCertificate = certificate, ApplicationProtocols = [SslApplicationProtocol.Http2] }, ct);
                _ = await tls.ReadAsync(new byte[1], ct);
            }
            catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
            {
                // The client refused the certificate.
            }
        }, ct);

        var result = await AisEndpointProbe.TryAsync(
            new Uri($"https://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}"), SampleAddinCollection.WaitTimeout, ct);

        Assert.Null(result.Manifest);
        Assert.Equal(AisConnectionFailure.UntrustedCertificate, result.Failure);
        await server.WaitAsync(SampleAddinCollection.WaitTimeout, ct);
    }

    [Fact]
    public async Task An_unencrypted_address_elsewhere_is_never_tried()
        => await Assert.ThrowsAsync<ArgumentException>(
            () => AisEndpointProbe.TryAsync(new Uri("http://192.0.2.1:7443"), cancellationToken: TestContext.Current.CancellationToken));

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

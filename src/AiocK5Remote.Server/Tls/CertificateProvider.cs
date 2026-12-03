// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AiocK5Remote.Server.Configuration;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Tls;

/// <summary>
/// Supplies the HTTPS certificate: a user-supplied PFX or PEM certificate, else the generated
/// <c>&lt;data&gt;/tls/server.pfx</c> while it is valid for more than 7 more days, else a newly generated self-signed
/// ECDSA P-256 certificate for this host.
/// </summary>
/// <remarks>Only the Kestrel HTTPS callback calls <see cref="GetCertificate"/>, so the test server never generates one.</remarks>
internal sealed class CertificateProvider
{
    /// <summary>The generated certificate file name inside <see cref="DataDirectory.TlsDirectory"/>.</summary>
    public const string GeneratedFileName = "server.pfx";

    /// <summary>The validity of a generated certificate (the browser maximum for public certificates).</summary>
    public static readonly TimeSpan GeneratedValidity = TimeSpan.FromDays(397);

    /// <summary>A stored certificate expiring sooner than this is regenerated.</summary>
    public static readonly TimeSpan RenewBefore = TimeSpan.FromDays(7);

    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    private readonly TlsSettings _settings;
    private readonly DataDirectory _data;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private X509Certificate2? _certificate;

    /// <summary>Create a provider.</summary>
    /// <param name="options">Server settings (the <c>Tls</c> section is used).</param>
    /// <param name="data">The data directory.</param>
    /// <param name="time">Clock for the validity checks and the generated validity period.</param>
    /// <param name="logger">Logger.</param>
    public CertificateProvider(IOptions<AiocK5RemoteOptions> options, DataDirectory data, TimeProvider time, ILogger<CertificateProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _settings = options.Value.Tls;
        _data = data;
        _time = time;
        _logger = logger;
    }

    /// <summary>Gets the path of the generated certificate.</summary>
    public string GeneratedPath => Path.Combine(_data.TlsDirectory, GeneratedFileName);

    /// <summary>Get the certificate, loading or generating it on the first call.</summary>
    /// <returns>A certificate with its private key.</returns>
    /// <exception cref="InvalidOperationException">A user-supplied certificate has no private key.</exception>
    public X509Certificate2 GetCertificate()
    {
        lock (_gate)
        {
            return _certificate ??= Load();
        }
    }

    /// <summary>Generate a self-signed server certificate.</summary>
    /// <param name="hostName">The subject common name.</param>
    /// <param name="dnsNames">Subject alternative DNS names.</param>
    /// <param name="addresses">Subject alternative IP addresses.</param>
    /// <param name="now">Start of the validity period.</param>
    /// <returns>The certificate with an exportable private key.</returns>
    internal static X509Certificate2 Generate(
        string hostName, IEnumerable<string> dnsNames, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName(hostName);
        var request = new CertificateRequest(subject.Build(), key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid)], false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        var san = new SubjectAlternativeNameBuilder();
        foreach (var name in dnsNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            san.AddDnsName(name);
        }

        foreach (var address in addresses.Distinct())
        {
            san.AddIpAddress(address);
        }

        request.CertificateExtensions.Add(san.Build());
        return request.CreateSelfSigned(now.AddMinutes(-5), now + GeneratedValidity);
    }

    /// <summary>Collect the names and addresses this host is reachable under.</summary>
    /// <returns>The host name, the DNS names (host name, FQDN, localhost) and the IP addresses.</returns>
    internal static (string HostName, IReadOnlyList<string> DnsNames, IReadOnlyList<IPAddress> Addresses) DescribeHost()
    {
        var hostName = Dns.GetHostName();
        var names = new List<string> { hostName };
        try
        {
            var fqdn = Dns.GetHostEntry(hostName).HostName;
            if (!string.IsNullOrWhiteSpace(fqdn))
            {
                names.Add(fqdn);
            }
        }
        catch (SocketException)
        {
            // Best effort: the host name alone still works on the local network.
        }

        names.Add("localhost");
        var addresses = new List<IPAddress> { IPAddress.Loopback, IPAddress.IPv6Loopback };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    // A certificate IP address has no scope: drop the zone index of link-local IPv6 addresses.
                    addresses.Add(new IPAddress(unicast.Address.GetAddressBytes()));
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Best effort: the loopback addresses are always present.
        }

        return (hostName, [.. names.Distinct(StringComparer.OrdinalIgnoreCase)], [.. addresses.Distinct()]);
    }

    private X509Certificate2 Load()
    {
        if (!string.IsNullOrWhiteSpace(_settings.CertificatePath))
        {
            var supplied = LoadSupplied();
            _logger.LogInformation(
                "Using the TLS certificate {Subject} from {Path} (expires {NotAfter:u}).",
                supplied.Subject, _settings.CertificatePath, supplied.NotAfter.ToUniversalTime());
            return supplied;
        }

        var path = GeneratedPath;
        if (File.Exists(path))
        {
            try
            {
                var stored = X509CertificateLoader.LoadPkcs12FromFile(path, null);
                if (stored.HasPrivateKey && stored.NotAfter.ToUniversalTime() > _time.GetUtcNow().UtcDateTime + RenewBefore)
                {
                    _logger.LogInformation("Using the generated TLS certificate {Path} (expires {NotAfter:u}).", path, stored.NotAfter.ToUniversalTime());
                    return stored;
                }

                stored.Dispose();
                _logger.LogWarning("The generated TLS certificate {Path} expires within {Days} days; generating a new one.", path, RenewBefore.TotalDays);
            }
            catch (CryptographicException ex)
            {
                _logger.LogWarning(ex, "The generated TLS certificate {Path} cannot be read; generating a new one.", path);
            }
        }

        var (hostName, dnsNames, addresses) = DescribeHost();
        using var generated = Generate(hostName, dnsNames, addresses, _time.GetUtcNow());
        var pfx = generated.Export(X509ContentType.Pkcs12);
        Directory.CreateDirectory(_data.TlsDirectory);
        DataDirectory.WriteFileAtomically(path, pfx);
        _logger.LogWarning(
            "Generated a self-signed TLS certificate {Path} for {Names} and {Addresses}; trust it in the browser or supply your own.",
            path, string.Join(", ", dnsNames), string.Join(", ", addresses));

        // Re-import: a key created in memory is ephemeral, and SslStream on Windows cannot use an ephemeral key.
        return X509CertificateLoader.LoadPkcs12(pfx, null);
    }

    private X509Certificate2 LoadSupplied()
    {
        var certificatePath = _settings.CertificatePath!;
        var password = string.IsNullOrWhiteSpace(_settings.CertificatePasswordEnvironmentVariable)
            ? null
            : Environment.GetEnvironmentVariable(_settings.CertificatePasswordEnvironmentVariable);
        X509Certificate2 certificate;
        var extension = Path.GetExtension(certificatePath);
        if (extension.Equals(".pfx", StringComparison.OrdinalIgnoreCase) || extension.Equals(".p12", StringComparison.OrdinalIgnoreCase))
        {
            certificate = X509CertificateLoader.LoadPkcs12FromFile(certificatePath, password);
        }
        else
        {
            using var pem = string.IsNullOrEmpty(password)
                ? X509Certificate2.CreateFromPemFile(certificatePath, _settings.KeyPath)
                : X509Certificate2.CreateFromEncryptedPemFile(certificatePath, password, _settings.KeyPath);
            certificate = X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
        }

        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new InvalidOperationException($"The TLS certificate {certificatePath} has no private key.");
        }

        return certificate;
    }
}

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Hexalith.Folders.Providers.Shared;

/// <summary>Enforces direct HTTPS and validates every address before connecting to any of them.</summary>
internal sealed class ProviderDestinationPolicy
{
    private static readonly IPNetwork[] DeniedV4 = Networks(
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "168.63.129.16/32",
        "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24",
        "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3");
    private static readonly IPNetwork[] DeniedV6 = Networks("2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20");
    private static readonly IPNetwork GlobalUnicastV6 = IPNetwork.Parse("2000::/3");
    private static readonly IPAddress CloudMetadataV6 = IPAddress.Parse("fd00:ec2::254");
    private static readonly IPNetwork[] Exceptionable = Networks(
        "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7");
    private readonly HashSet<int> _ports;
    private readonly Dictionary<(string Host, int Port), HashSet<IPAddress>> _privateDestinations = [];
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly Func<IPEndPoint, CancellationToken, ValueTask<Stream>> _connect;
    private readonly SslClientAuthenticationOptions? _testTlsOptions;

    /// <summary>Gets the default direct-connect policy with no private exceptions.</summary>
    internal static ProviderDestinationPolicy Default { get; } = new(new FoldersProviderDestinationOptions());

    /// <summary>Creates a deployment policy, with optional socket and TLS dependencies for controlled fixtures.</summary>
    internal ProviderDestinationPolicy(
        FoldersProviderDestinationOptions options,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null,
        Func<IPEndPoint, CancellationToken, ValueTask<Stream>>? connect = null,
        SslClientAuthenticationOptions? testTlsOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ports = ArePortsValid(options.AllowedPorts) ? options.AllowedPorts.ToHashSet() : [];
        _resolve = resolve ?? (static (host, token) => Dns.GetHostAddressesAsync(host + ".", token));
        _connect = connect ?? ConnectSocketAsync;
        _testTlsOptions = testTlsOptions;

        if (string.IsNullOrWhiteSpace(options.DeploymentName))
        {
            return;
        }

        foreach (ProviderPrivateDestinationException? approval in options.PrivateDestinations ?? [])
        {
            if (approval is null || !IsApprovalStructurallyValid(approval)
                || !string.Equals(approval.DeploymentName, options.DeploymentName, StringComparison.Ordinal)
                || !_ports.Contains(approval.Port)
                || !TryNormalizeHost(approval.Host, out string host, out _))
            {
                continue;
            }

            HashSet<IPAddress> addresses = [];
            foreach (string value in approval.Addresses)
            {
                if (IPAddress.TryParse(value, out IPAddress? candidate)
                    && TryNormalizeAddress(candidate, out IPAddress address)
                    && !address.Equals(CloudMetadataV6)
                    && Exceptionable.Any(network => network.Contains(address)))
                {
                    addresses.Add(address);
                }
            }

            if (addresses.Count > 0)
            {
                if (_privateDestinations.TryGetValue((host, approval.Port), out HashSet<IPAddress>? allowed))
                {
                    allowed.UnionWith(addresses);
                }
                else
                {
                    _privateDestinations.Add((host, approval.Port), addresses);
                }
            }
        }
    }

    /// <summary>Checks policy settings independently of which deployment is active.</summary>
    internal static bool AreSettingsValid(FoldersProviderDestinationOptions options)
        => ArePortsValid(options.AllowedPorts)
            && options.PrivateDestinations is { } approvals
            && approvals.All(IsApprovalStructurallyValid);

    private static bool ArePortsValid(int[]? ports)
        => ports is { Length: > 0 } && ports.All(static port => port is > 0 and <= 65535);

    private static bool IsApprovalStructurallyValid(ProviderPrivateDestinationException? approval)
        => approval is not null
            && !string.IsNullOrWhiteSpace(approval.DeploymentName)
            && approval.Port is > 0 and <= 65535
            && !string.IsNullOrWhiteSpace(approval.EgressRuleReference)
            && !string.IsNullOrWhiteSpace(approval.SecurityReviewReference)
            && !string.IsNullOrWhiteSpace(approval.ArchitectureReviewReference)
            && !string.IsNullOrWhiteSpace(approval.SponsorApprovalReference)
            && TryNormalizeHost(approval.Host, out _, out IPAddress? literal)
            && literal is null
            && approval.Addresses is { Length: > 0 } addresses
            && addresses.All(static address => IPAddress.TryParse(address, out IPAddress? candidate)
                && TryNormalizeAddress(candidate, out _));

    /// <summary>Rejects prohibited authorities in the exact profile the owner selected.</summary>
    internal bool IsProfileAllowed(
        string providerKind,
        IReadOnlyDictionary<string, string> namingMetadata,
        IReadOnlyDictionary<string, string> branchMetadata)
    {
        const string endpointKey = "authorized_base_url";
        if (!string.Equals(providerKind, "forgejo", StringComparison.Ordinal))
        {
            return true;
        }

        return IsRegisteredValueAllowed(namingMetadata) && IsRegisteredValueAllowed(branchMetadata);

        bool IsRegisteredValueAllowed(IReadOnlyDictionary<string, string> metadata)
            => !metadata.TryGetValue(endpointKey, out string? value)
                || (Uri.TryCreate(value?.Trim(), UriKind.Absolute, out Uri? uri)
                    && TryCanonicalize(uri, out Uri canonical) && canonical.Query.Length == 0);
    }

    /// <summary>Validates owner-selected Forgejo authorities and DNS before accepting a new binding.</summary>
    internal async Task ValidateProfileRegistrationAsync(
        string providerKind,
        IReadOnlyDictionary<string, string> namingMetadata,
        IReadOnlyDictionary<string, string> branchMetadata,
        CancellationToken cancellationToken)
    {
        if (!IsProfileAllowed(providerKind, namingMetadata, branchMetadata))
        {
            throw new ProviderDestinationProhibitedException();
        }

        if (!string.Equals(providerKind, "forgejo", StringComparison.Ordinal))
        {
            return;
        }

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        HashSet<string> checkedAuthorities = new(StringComparer.Ordinal);
        foreach (IReadOnlyDictionary<string, string> metadata in new[] { namingMetadata, branchMetadata })
        {
            if (!metadata.TryGetValue("authorized_base_url", out string? value))
            {
                continue;
            }

            // Revalidate the exact same authority parsing before resolving post-authorization metadata.
            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri) || !TryCanonicalize(uri, out Uri canonical)
                || !TryNormalizeHost(canonical.IdnHost, out string host, out IPAddress? literal))
            {
                throw new ProviderDestinationProhibitedException();
            }

            if (checkedAuthorities.Add(canonical.Authority))
            {
                _ = await ResolveVettedAddressesAsync(host, canonical.Port, literal, deadline.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Checks and canonicalizes an authority before it is stored or used.</summary>
    internal bool TryCanonicalize(Uri? uri, out Uri canonical)
    {
        canonical = null!;
        if (!TryCanonicalizeAuthority(uri, out Uri authority)
            || !_ports.Contains(authority.Port)
            || !TryNormalizeHost(authority.IdnHost, out string host, out IPAddress? literal)
            || (literal is not null && !IsAllowedAddress(host, authority.Port, literal)))
        {
            return false;
        }

        canonical = authority;
        return true;
    }

    /// <summary>Rejects unsafe URI syntax and normalizes the original authority without DNS.</summary>
    internal static bool TryCanonicalizeAuthority(Uri? uri, out Uri canonical)
    {
        canonical = null!;
        if (uri is not { IsAbsoluteUri: true } || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        string original = uri.OriginalString;
        const int schemeLength = 8; // "https://"
        if (!original.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || original.IndexOfAny(['\\', '#']) >= 0
            || original.Any(char.IsControl)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        int authorityEnd = original.IndexOfAny(['/', '?'], schemeLength);
        ReadOnlySpan<char> authority = original.AsSpan(schemeLength,
            (authorityEnd < 0 ? original.Length : authorityEnd) - schemeLength);
        if (authority.IsEmpty || authority.IndexOfAny('@', '%', ' ') >= 0
            || !TryNormalizeHost(uri.IdnHost, out string host, out _))
        {
            return false;
        }

        canonical = new UriBuilder(uri) { Host = host }.Uri;
        return true;
    }

    /// <summary>Compares normalized HTTPS authorities including the effective port.</summary>
    internal static bool IsSameAuthority(Uri left, Uri right)
        => TryCanonicalizeAuthority(left, out Uri canonicalLeft)
            && TryCanonicalizeAuthority(right, out Uri canonicalRight)
            && canonicalLeft.Port == canonicalRight.Port
            && string.Equals(canonicalLeft.IdnHost, canonicalRight.IdnHost, StringComparison.Ordinal);

    /// <summary>Creates the guarded direct HTTP transport. TLS still uses the original DNS authority.</summary>
    internal HttpMessageHandler CreateHandler(Uri? expectedOrigin = null)
    {
        ProviderDestinationMeterFactory meterFactory = new();
        SocketsHttpHandler sockets = new()
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            // Each request, including an admitted redirect, gets freshly vetted DNS answers.
            PooledConnectionLifetime = TimeSpan.Zero,
            // Neither the built-in HTTP span nor exported HTTP metrics may carry a private locator.
            ActivityHeadersPropagator = null,
            MeterFactory = meterFactory,
            ConnectCallback = ConnectPinnedAsync,
        };
        SslClientAuthenticationOptions tls = _testTlsOptions ?? sockets.SslOptions;
        X509ChainPolicy chain = tls.CertificateChainPolicy?.Clone()
            ?? new X509ChainPolicy { RevocationMode = tls.CertificateRevocationCheckMode };
        // Issuer discovery opens its own sockets outside this handler and its pinned DNS policy.
        chain.DisableCertificateDownloads = true;
        tls.CertificateChainPolicy = chain;
        sockets.SslOptions = tls;

        return new ProviderDestinationHttpHandler(this, expectedOrigin, meterFactory) { InnerHandler = sockets };
    }

    private async ValueTask<Stream> ConnectPinnedAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        if (!TryCanonicalize(context.InitialRequestMessage.RequestUri, out Uri uri)
            || !TryNormalizeHost(context.DnsEndPoint.Host, out string host, out IPAddress? literal)
            || !TryNormalizeHost(uri.IdnHost, out string uriHost, out _)
            || !string.Equals(uriHost, host, StringComparison.Ordinal)
            || context.DnsEndPoint.Port != uri.Port)
        {
            throw new ProviderDestinationProhibitedException();
        }

        using CancellationTokenSource? requestCancellation = context.InitialRequestMessage.Options.TryGetValue(
            ProviderDestinationHttpHandler.RequestCancellation, out CancellationToken requestToken)
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, requestToken)
            : null;
        cancellationToken = requestCancellation?.Token ?? cancellationToken;
        HashSet<IPAddress> vetted = await ResolveVettedAddressesAsync(host, uri.Port, literal, cancellationToken).ConfigureAwait(false);
        SocketException? lastFailure = null;
        foreach (IPAddress address in vetted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await _connect(new IPEndPoint(address, uri.Port), cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException failure)
            {
                lastFailure = failure;
            }
        }

        throw lastFailure ?? new SocketException((int)SocketError.HostUnreachable);
    }

    private async Task<HashSet<IPAddress>> ResolveVettedAddressesAsync(
        string host, int port, IPAddress? literal, CancellationToken cancellationToken)
    {
        IPAddress[] answers = literal is null
            ? await _resolve(host, cancellationToken).ConfigureAwait(false)
            : [literal];
        cancellationToken.ThrowIfCancellationRequested();
        if (answers.Length == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        HashSet<IPAddress> vetted = [];
        foreach (IPAddress answer in answers)
        {
            if (!TryNormalizeAddress(answer, out IPAddress address) || !IsAllowedAddress(host, port, address))
            {
                throw new ProviderDestinationProhibitedException();
            }

            vetted.Add(address);
        }

        return vetted;
    }

    private bool IsAllowedAddress(string host, int port, IPAddress address)
        => !address.Equals(CloudMetadataV6)
            && ((address.AddressFamily == AddressFamily.InterNetwork
                ? !DeniedV4.Any(network => network.Contains(address))
                : address.AddressFamily == AddressFamily.InterNetworkV6
                    && GlobalUnicastV6.Contains(address)
                    && !DeniedV6.Any(network => network.Contains(address)))
                || (_privateDestinations.TryGetValue((host, port), out HashSet<IPAddress>? allowed)
                    && allowed.Contains(address)));

    private static bool TryNormalizeHost(string? input, out string host, out IPAddress? literal)
    {
        host = string.Empty;
        literal = null;
        if (string.IsNullOrEmpty(input) || input.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        if (IPAddress.TryParse(input, out IPAddress? ip))
        {
            if (!TryNormalizeAddress(ip, out IPAddress address))
            {
                return false;
            }

            literal = address;
            host = address.ToString();
            return true;
        }

        host = input.EndsWith('.') ? input[..^1].ToLowerInvariant() : input.ToLowerInvariant();
        return host.Length <= 253 && Uri.CheckHostName(host) == UriHostNameType.Dns
            && host.Split('.').All(static label => label.Length is > 0 and <= 63
                && label[0] != '-' && label[^1] != '-'
                && label.All(static character => char.IsAsciiLetterOrDigit(character) || character == '-'));
    }

    private static bool TryNormalizeAddress(IPAddress input, out IPAddress address)
    {
        address = input.IsIPv4MappedToIPv6 ? input.MapToIPv4() : input;
        return input.AddressFamily == AddressFamily.InterNetwork
            || (input.AddressFamily == AddressFamily.InterNetworkV6 && input.ScopeId == 0);
    }

    private static IPNetwork[] Networks(params string[] values)
        => Array.ConvertAll(values, IPNetwork.Parse);

    private static async ValueTask<Stream> ConnectSocketAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        Socket socket = new(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

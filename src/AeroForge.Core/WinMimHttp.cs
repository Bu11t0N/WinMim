using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace AeroForge.Core;

public sealed record TlsDiagnostic(
    string Host,
    string Subject,
    string Issuer,
    DateTimeOffset? NotBeforeUtc,
    DateTimeOffset? NotAfterUtc,
    DateTimeOffset LocalUtc,
    SslPolicyErrors PolicyErrors,
    string[] ChainStatuses);

public sealed class OwnedHttpResponse : IDisposable
{
    private readonly HttpClient? _client;
    private readonly HttpMessageHandler? _handler;

    public HttpResponseMessage Response { get; }

    public OwnedHttpResponse(HttpResponseMessage response, HttpClient? client = null, HttpMessageHandler? handler = null)
    {
        Response = response;
        _client = client;
        _handler = handler;
    }

    public void Dispose()
    {
        Response.Dispose();
        _client?.Dispose();
        _handler?.Dispose();
    }
}

public static class WinMimHttp
{
    public static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "api.github.com",
        "github.com",
        "release-assets.githubusercontent.com",
        "objects.githubusercontent.com"
    };

    private sealed record AttemptProfile(string Name, SslProtocols Protocols, bool ForceHttp11, int DelayBeforeMs);

    private static readonly AttemptProfile[] LiveProfiles =
    [
        new("DefaultTLS", SslProtocols.None, ForceHttp11: false, DelayBeforeMs: 0),
        new("Tls12", SslProtocols.Tls12, ForceHttp11: false, DelayBeforeMs: 1200),
        new("Tls12-Http11", SslProtocols.Tls12, ForceHttp11: true, DelayBeforeMs: 2000)
    ];

    public static void ValidateApprovedUri(Uri uri, IReadOnlySet<string>? allowedHosts = null)
    {
        var hosts = allowedHosts ?? AllowedHosts;
        if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || !hosts.Contains(uri.Host))
            throw new IOException(UiText.Get("PackageCache.TheOfficialSourceRedirectedToAnUnapproved"));
    }

    public static async Task<OwnedHttpResponse> SendWithRetriesAsync(
        Uri initialUri,
        string component,
        HttpMessageHandler? transport = null,
        TimeSpan? timeout = null,
        string? acceptHeader = null,
        IReadOnlySet<string>? allowedHosts = null,
        CancellationToken token = default)
    {
        var hosts = allowedHosts ?? AllowedHosts;
        ValidateApprovedUri(initialUri, hosts);
        string userAgent = "WinMim/" + AppUpdater.CurrentVersion.ToString(3);

        if (transport is not null)
        {
            var client = CreateClient(transport, timeout ?? TimeSpan.FromSeconds(20), userAgent, acceptHeader);
            try
            {
                var response = await SendFollowingRedirectsAsync(client, initialUri, component, hosts, forceHttp11: false, tlsHolder: null, token);
                return new OwnedHttpResponse(response, client);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        Exception? lastError = null;
        TlsDiagnostic? lastTls = null;
        foreach (var profile in LiveProfiles)
        {
            if (profile.DelayBeforeMs > 0)
                await Task.Delay(profile.DelayBeforeMs, token);

            var tlsHolder = new TlsDiagnosticHolder();
            var handler = CreateLiveHandler(profile.Protocols, tlsHolder);
            var client = CreateClient(handler, timeout ?? TimeSpan.FromSeconds(25), userAgent, acceptHeader, disposeHandler: false);
            try
            {
                WinMimLog.Info(component, $"HTTPS request ({profile.Name}): {initialUri}");
                var response = await SendFollowingRedirectsAsync(client, initialUri, component, hosts, profile.ForceHttp11, tlsHolder, token);
                return new OwnedHttpResponse(response, client, handler);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                client.Dispose();
                handler.Dispose();
                throw;
            }
            catch (Exception ex) when (IsRetryableNetworkFailure(ex))
            {
                client.Dispose();
                handler.Dispose();
                lastError = ex;
                lastTls = tlsHolder.Last ?? lastTls;
                string tlsNote = lastTls is null ? "" : $" | TLS={DescribeTls(lastTls)}";
                WinMimLog.Warn(component, $"HTTPS attempt {profile.Name} failed for {initialUri}{tlsNote}", ex);

                // Deterministic clock/untrusted-root failures won't recover on HTTP/1.1 retry after TLS 1.2 already failed.
                if (profile.Name == "Tls12" && lastTls is not null && IsDeterministicCertFailure(lastTls))
                    break;
            }
            catch
            {
                client.Dispose();
                handler.Dispose();
                throw;
            }
        }

        string formatted = FormatNetworkException(lastError ?? new HttpRequestException("HTTPS request failed."), lastTls);
        throw new HttpRequestException(formatted, lastError, (lastError as HttpRequestException)?.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendFollowingRedirectsAsync(
        HttpClient client,
        Uri uri,
        string component,
        IReadOnlySet<string> allowedHosts,
        bool forceHttp11,
        TlsDiagnosticHolder? tlsHolder,
        CancellationToken token)
    {
        Uri current = uri;
        for (int redirect = 0; redirect < 5; redirect++)
        {
            ValidateApprovedUri(current, allowedHosts);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (forceHttp11)
            {
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            }
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                return response;

            Uri? next;
            using (response)
            {
                var location = response.Headers.Location ?? throw new IOException(UiText.Get("PackageCache.TheRedirectAddressIsMissing"));
                next = new Uri(current, location);
            }
            WinMimLog.Info(component, $"Redirect {redirect + 1}: {current.Host} -> {next.Host}");
            current = next;
        }
        _ = tlsHolder;
        throw new IOException(UiText.Get("PackageCache.TooManyRedirectsWhileDownloadingTheComponent"));
    }

    private static HttpClient CreateClient(HttpMessageHandler handler, TimeSpan timeout, string userAgent, string? acceptHeader, bool disposeHandler = false)
    {
        var client = new HttpClient(handler, disposeHandler: disposeHandler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        if (!string.IsNullOrWhiteSpace(acceptHeader))
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptHeader));
        return client;
    }

    private static SocketsHttpHandler CreateLiveHandler(SslProtocols protocols, TlsDiagnosticHolder tlsHolder)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = true,
            Proxy = WebRequest.DefaultWebProxy
        };
        handler.SslOptions = new SslClientAuthenticationOptions
        {
            EnabledSslProtocols = protocols,
            RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
            {
                if (sslPolicyErrors == SslPolicyErrors.None)
                    return true;
                string host = sender is SslStream stream ? stream.TargetHostName : "";
                tlsHolder.Last = CaptureTlsDiagnostic(host, certificate, chain, sslPolicyErrors);
                return false;
            }
        };
        return handler;
    }

    private static TlsDiagnostic CaptureTlsDiagnostic(string host, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors policyErrors)
    {
        string subject = "";
        string issuer = "";
        DateTimeOffset? notBefore = null;
        DateTimeOffset? notAfter = null;
        if (certificate is X509Certificate2 existingCert2)
        {
            subject = existingCert2.Subject;
            issuer = existingCert2.Issuer;
            notBefore = existingCert2.NotBefore.ToUniversalTime();
            notAfter = existingCert2.NotAfter.ToUniversalTime();
        }
        else if (certificate is not null)
        {
            using var cert2 = new X509Certificate2(certificate);
            subject = cert2.Subject;
            issuer = cert2.Issuer;
            notBefore = cert2.NotBefore.ToUniversalTime();
            notAfter = cert2.NotAfter.ToUniversalTime();
        }
        string[] statuses = chain?.ChainStatus
            .Select(s => $"{s.Status}: {s.StatusInformation.Trim()}")
            .Where(s => s.Length > 0)
            .ToArray() ?? [];
        return new TlsDiagnostic(host, subject, issuer, notBefore, notAfter, DateTimeOffset.UtcNow, policyErrors, statuses);
    }

    private static bool IsRetryableNetworkFailure(Exception ex) =>
        ex is HttpRequestException or AuthenticationException or IOException or SocketException
        || ex.InnerException is AuthenticationException or IOException or SocketException;

    private static bool IsDeterministicCertFailure(TlsDiagnostic tls) =>
        tls.ChainStatuses.Any(s =>
            s.StartsWith(nameof(X509ChainStatusFlags.NotTimeValid), StringComparison.OrdinalIgnoreCase)
            || s.StartsWith(nameof(X509ChainStatusFlags.UntrustedRoot), StringComparison.OrdinalIgnoreCase)
            || s.StartsWith(nameof(X509ChainStatusFlags.PartialChain), StringComparison.OrdinalIgnoreCase));

    private static string DescribeTls(TlsDiagnostic tls)
    {
        string validity = tls.NotBeforeUtc.HasValue && tls.NotAfterUtc.HasValue
            ? $"{tls.NotBeforeUtc:yyyy-MM-dd}..{tls.NotAfterUtc:yyyy-MM-dd} UTC (local={tls.LocalUtc:yyyy-MM-dd HH:mm} UTC)"
            : "unknown";
        string chain = tls.ChainStatuses.Length == 0 ? "none" : string.Join("; ", tls.ChainStatuses);
        return $"host={tls.Host}, errors={tls.PolicyErrors}, subject={tls.Subject}, issuer={tls.Issuer}, validity={validity}, chain=[{chain}]";
    }

    public static string FormatNetworkException(Exception exception, TlsDiagnostic? tls = null)
    {
        var chain = FlattenExceptions(exception);
        string innermost = chain.LastOrDefault(e => !string.IsNullOrWhiteSpace(e.Message))?.Message ?? exception.Message;
        bool hasAuth = chain.Any(e => e is AuthenticationException)
            || (exception is HttpRequestException hre && hre.HttpRequestError == HttpRequestError.SecureConnectionError)
            || exception.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase);

        string statuses = tls is null ? "" : string.Join(" ", tls.ChainStatuses);
        string hint;
        if (tls is not null && (statuses.Contains("NotTimeValid", StringComparison.OrdinalIgnoreCase)
            || (tls.NotBeforeUtc.HasValue && tls.LocalUtc < tls.NotBeforeUtc.Value)
            || (tls.NotAfterUtc.HasValue && tls.LocalUtc > tls.NotAfterUtc.Value)))
        {
            string range = tls.NotBeforeUtc.HasValue && tls.NotAfterUtc.HasValue
                ? $"{tls.NotBeforeUtc.Value:yyyy-MM-dd} — {tls.NotAfterUtc.Value:yyyy-MM-dd} UTC"
                : "?";
            hint = UiText.Format("Updater.SslErrorClock", $"{tls.LocalUtc:yyyy-MM-dd HH:mm} UTC", range);
        }
        else if (tls is not null && (statuses.Contains("UntrustedRoot", StringComparison.OrdinalIgnoreCase)
            || statuses.Contains("PartialChain", StringComparison.OrdinalIgnoreCase)
            || tls.PolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors)))
        {
            if (statuses.Contains("Revocation", StringComparison.OrdinalIgnoreCase)
                || statuses.Contains("OfflineRevocation", StringComparison.OrdinalIgnoreCase))
                hint = UiText.Get("Updater.SslErrorRevocation");
            else
                hint = UiText.Get("Updater.SslErrorRootCert");
        }
        else if (hasAuth || chain.Any(e => e is SocketException or IOException))
        {
            hint = UiText.Get("Updater.SslErrorTransport");
        }
        else
        {
            hint = exception.Message;
        }

        var sb = new StringBuilder();
        sb.Append(hint);
        if (!string.IsNullOrWhiteSpace(innermost) && !hint.Contains(innermost, StringComparison.OrdinalIgnoreCase))
            sb.AppendLine().AppendLine().Append(innermost);
        if (tls is not null && !string.IsNullOrWhiteSpace(tls.Issuer))
            sb.AppendLine().Append("TLS: ").Append(tls.Host).Append(" / ").Append(tls.Issuer);
        sb.AppendLine().AppendLine().Append(UiText.Format("Updater.SeeLogsHint", WinMimLog.UserDirectory));
        return sb.ToString();
    }

    private static List<Exception> FlattenExceptions(Exception root)
    {
        var list = new List<Exception>();
        var current = root;
        while (current is not null && list.Count < 8)
        {
            list.Add(current);
            current = current is AggregateException agg ? agg.InnerExceptions.FirstOrDefault() : current.InnerException;
        }
        return list;
    }

    private sealed class TlsDiagnosticHolder
    {
        public TlsDiagnostic? Last { get; set; }
    }
}

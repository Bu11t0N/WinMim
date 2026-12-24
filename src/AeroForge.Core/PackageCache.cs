using System.Security.Cryptography;

namespace AeroForge.Core;

public sealed class PackageCache(string directory, HttpMessageHandler? transport = null)
{
    private readonly string root = Path.GetFullPath(directory);
    public async Task<string> DownloadAsync(Dependency dependency, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var uri = new Uri(dependency.DownloadUrl);
        if (uri.Scheme != "https" || uri.Host != "github.com" || dependency.Sha256.Length != 64 ||
            dependency.Sha256.Any(c => !Uri.IsHexDigit(c)) || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            throw new InvalidDataException("A pinned HTTPS GitHub release with SHA-256 is required");
        string path = SafePath.Under(root, dependency.FileName);
        Directory.CreateDirectory(root);
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(path) && Hashing.File(path).Equals(dependency.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            WinMimLog.Info("PackageCache", $"Verified cache hit: {dependency.Name} ({path})");
            progress?.Report(UiText.Format("PackageCache.0VerifiedPackageFoundInTheCache", dependency.Name));
            return path;
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            WinMimLog.Info("PackageCache", $"Downloading {dependency.Name} from {uri}");
            using var lease = await WinMimHttp.SendWithRetriesAsync(
                uri,
                "PackageCache",
                transport: transport,
                timeout: TimeSpan.FromMinutes(2),
                allowedHosts: DownloadHosts,
                token: cancellationToken);
            var response = lease.Response;
            response.EnsureSuccessStatusCode();
            const long limit = 512L * 1024 * 1024;
            if (response.Content.Headers.ContentLength > limit) throw new IOException("Package exceeds 512 MiB");
            await using var src = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var dst = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                byte[] buffer = new byte[65536]; long done = 0; int read;
                while ((read = await src.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    done += read; if (done > limit) throw new IOException("Package exceeds 512 MiB");
                    hash.AppendData(buffer, 0, read); await dst.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    progress?.Report(UiText.Format("PackageCache.01F1MB", dependency.Name, done / 1048576d));
                }
                dst.Flush(true);
            }
            string actual = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (!actual.Equals(dependency.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                WinMimLog.Error("PackageCache", $"SHA-256 mismatch for {dependency.Name}: expected={dependency.Sha256}, actual={actual}");
                throw new InvalidDataException(UiText.Format("PackageCache.0SHA256MismatchThePackageWas", dependency.Name));
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
            WinMimLog.Info("PackageCache", $"Downloaded and verified {dependency.Name} -> {path}");
            return path;
        }
        catch (Exception ex)
        {
            WinMimLog.Error("PackageCache", $"Download failed for {dependency.Name}", ex);
            throw;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static readonly HashSet<string> DownloadHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "release-assets.githubusercontent.com",
        "objects.githubusercontent.com"
    };

    internal static FileStream OpenVerified(string path, string hash)
    {
        path = SafePath.Under(Path.GetDirectoryName(path)!, Path.GetFileName(path));
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.Get("PackageCache.ThePackageWasChangedSHA256Mismatch"));
            file.Position = 0;
            return file;
        }
        catch { file.Dispose(); throw; }
    }
}

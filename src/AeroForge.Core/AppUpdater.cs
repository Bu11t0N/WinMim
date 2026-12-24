using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace AeroForge.Core;

public sealed record UpdateCheckResult(
    Version CurrentVersion,
    Version LatestVersion,
    bool UpdateAvailable,
    string AssetName,
    string DownloadUrl,
    long AssetSize,
    string ReleaseNotes,
    string ReleasePageUrl,
    string AssetSha256 = "");

public static class AppUpdater
{
    public const string RepositoryUrl = "https://github.com/Bu11t0N/WinMim";
    public const string IssuesUrl = RepositoryUrl + "/issues";
    public const string ReleasesApiUrl = "https://api.github.com/repos/Bu11t0N/WinMim/releases?per_page=30";
    public const string LatestReleaseApiUrl = ReleasesApiUrl;
    private const string AllowedDownloadPrefix = "https://github.com/Bu11t0N/WinMim/releases/download/";
    private const long MaxInstallerBytes = 128L * 1024 * 1024;

    public static string UpdatesDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AeroForge", "Updates");

    public static string PreparationDownloadsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AeroForge", "Preparation", "Downloads");

    public static Version CurrentVersion
    {
        get
        {
            var info = typeof(AppUpdater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (TryParseReleaseVersion(info, out var parsed)) return parsed;
            var asm = typeof(AppUpdater).Assembly.GetName().Version;
            return Normalize(asm ?? new Version(0, 0, 0));
        }
    }

    public static bool TryParseReleaseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string text = raw.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        int cut = text.IndexOfAny(['+', '-']);
        if (cut > 0) text = text[..cut];
        if (!Version.TryParse(text, out var parsed)) return false;
        version = Normalize(parsed);
        return true;
    }

    private static Version Normalize(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    /// <summary>
    /// Removes leftover cached Setup.exe installers, partial downloads, old superseded XP pack ZIPs,
    /// and (when no appearance is currently applied) old superseded imported XP pack directories
    /// so previous versions never accumulate on disk.
    /// </summary>
    public static int CleanupOldArtifacts(
        string? updatesDir = null,
        string? downloadsDir = null,
        string? keepInstallerPath = null,
        string? importedPacksDir = null,
        string? activePackDir = null,
        bool? hasActiveRecovery = null,
        string? contentRoot = null)
    {
        int removed = 0;
        string upd = updatesDir ?? UpdatesDirectory;
        if (Directory.Exists(upd))
        {
            string? keepFull = string.IsNullOrWhiteSpace(keepInstallerPath) ? null : Path.GetFullPath(keepInstallerPath);
            foreach (string file in Directory.EnumerateFiles(upd))
            {
                if (keepFull is not null && string.Equals(Path.GetFullPath(file), keepFull, StringComparison.OrdinalIgnoreCase))
                    continue;
                string name = Path.GetFileName(file);
                bool staleInstaller = name.StartsWith("WinMim-", StringComparison.OrdinalIgnoreCase)
                    && (name.EndsWith("-Setup.exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase));
                if (!staleInstaller) continue;
                try { File.Delete(file); removed++; } catch { }
            }
        }

        string dl = downloadsDir ?? PreparationDownloadsDirectory;
        if (Directory.Exists(dl))
        {
            var pinnedHashes = ReadPinnedPackHashes(contentRoot);
            foreach (string pattern in new[] { "WinMim-XP-Pack-*.zip", "WinMim-Seven-Pack-*.zip" })
            {
                var packs = Directory.EnumerateFiles(dl, pattern)
                    .Select(p => new FileInfo(p))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .ToList();
                var keepPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pack in packs)
                {
                    if (pinnedHashes.Count > 0)
                    {
                        try
                        {
                            if (pinnedHashes.Contains(Hashing.File(pack.FullName)))
                                keepPaths.Add(pack.FullName);
                        }
                        catch { }
                    }
                }
                if (keepPaths.Count == 0 && packs.Count > 0)
                    keepPaths.Add(packs[0].FullName);
                foreach (var oldPack in packs)
                {
                    if (keepPaths.Contains(oldPack.FullName)) continue;
                    try { oldPack.Delete(); removed++; } catch { }
                }
            }
        }

        bool recoveryActive = hasActiveRecovery ?? (OperatingSystem.IsWindows() && (Classic95Setup.HasRecoveryWork || new DesktopController().HasRecoveryWork));
        if (!recoveryActive)
        {
            var cleanupPairs = importedPacksDir is not null
                ? new[] { (Dir: importedPacksDir, Active: activePackDir) }
                : new[]
                {
                    (Dir: Path.Combine(XpThemePack.UserAssets, "Imported"), Active: activePackDir ?? XpThemePack.TryGetSelectedPackDirectory()),
                    (Dir: Path.Combine(SevenThemePack.UserAssets, "Imported"), Active: SevenThemePack.TryGetSelectedPackDirectory())
                };
            foreach (var pair in cleanupPairs)
            {
                if (!Directory.Exists(pair.Dir)) continue;
                string? activeFull = string.IsNullOrWhiteSpace(pair.Active) ? null : Path.GetFullPath(pair.Active);
                foreach (string dir in Directory.EnumerateDirectories(pair.Dir, "pack-*"))
                {
                    string dirFull = Path.GetFullPath(dir);
                    if (activeFull is not null && string.Equals(dirFull, activeFull, StringComparison.OrdinalIgnoreCase))
                        continue;
                    try { Directory.Delete(dirFull, recursive: true); removed++; } catch { }
                }
            }
        }
        if (removed > 0)
            WinMimLog.Info("Updater", $"Cleaned {removed} obsolete update/pack artifact(s).");
        return removed;
    }

    private static HashSet<string> ReadPinnedPackHashes(string? contentRoot)
    {
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string root = contentRoot ?? Path.Combine(AppContext.BaseDirectory, "content");
            if (!Directory.Exists(root)) return hashes;
            foreach (string rel in new[] { "xp/pack-source.json", "seven/pack-source.json" })
            {
                string path = SafePath.Under(root, rel);
                if (!File.Exists(path)) continue;
                var descriptor = JsonFile.Read<Dependency>(path);
                if (!string.IsNullOrWhiteSpace(descriptor.Sha256) && descriptor.Sha256.Length == 64)
                    hashes.Add(descriptor.Sha256);
            }
        }
        catch { }
        return hashes;
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(
        HttpMessageHandler? transport = null,
        Version? currentOverride = null,
        string? apiUrlOverride = null,
        CancellationToken token = default)
    {
        var current = Normalize(currentOverride ?? CurrentVersion);
        Uri apiUri = new(apiUrlOverride ?? LatestReleaseApiUrl);
        WinMimLog.Info("Updater", $"Checking for updates (current={current.ToString(3)}, url={apiUri})");
        using var lease = await WinMimHttp.SendWithRetriesAsync(
            apiUri,
            "Updater",
            transport: transport,
            timeout: TimeSpan.FromSeconds(20),
            acceptHeader: "application/vnd.github+json",
            token: token);
        var response = lease.Response;
        if (!response.IsSuccessStatusCode)
        {
            WinMimLog.Warn("Updater", $"GitHub releases check returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                throw new HttpRequestException(UiText.Get("Updater.RateLimited"), null, response.StatusCode);
            throw new HttpRequestException(
                UiText.Format("Updater.CheckFailed", (int)response.StatusCode, response.ReasonPhrase ?? response.StatusCode.ToString()),
                null,
                response.StatusCode);
        }
        string json = await response.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var candidates = new List<UpdateCheckResult>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (TryParseRelease(item, current, out var parsed) && parsed is not null)
                    candidates.Add(parsed);
            }
            if (candidates.Count == 0)
                throw new InvalidDataException("No published WinMim releases were found on GitHub.");
            var chosen = candidates
                .OrderByDescending(c => c.DownloadUrl.Length > 0)
                .ThenByDescending(c => c.LatestVersion)
                .First();
            WinMimLog.Info("Updater", $"Update check complete: latest={chosen.LatestVersion.ToString(3)}, available={chosen.UpdateAvailable}, asset={chosen.AssetName}, sha256={(chosen.AssetSha256.Length == 64 ? chosen.AssetSha256[..12] + "..." : "none")}");
            return chosen;
        }

        if (TryParseRelease(root, current, out var single) && single is not null)
        {
            WinMimLog.Info("Updater", $"Update check complete: latest={single.LatestVersion.ToString(3)}, available={single.UpdateAvailable}, asset={single.AssetName}");
            return single;
        }

        string rawTag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        throw new InvalidDataException("Invalid release version tag: " + rawTag);
    }

    private static bool TryParseRelease(JsonElement release, Version current, out UpdateCheckResult? result)
    {
        result = null;
        if (release.ValueKind != JsonValueKind.Object) return false;
        if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            return false;

        string tag = release.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (!TryParseReleaseVersion(tag, out var latest))
            return false;

        string notes = release.TryGetProperty("body", out var b) ? (b.GetString() ?? "").Trim() : "";
        string htmlUrl = release.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : RepositoryUrl + "/releases";

        string assetName = "";
        string downloadUrl = "";
        long assetSize = 0;
        string assetSha256 = "";

        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                long size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long sv) ? sv : 0;
                if (name.StartsWith("WinMim-", StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith("-x64-Setup.exe", StringComparison.OrdinalIgnoreCase)
                    && url.StartsWith(AllowedDownloadPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    assetName = name;
                    downloadUrl = url;
                    assetSize = size;
                    if (asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String)
                        assetSha256 = ParseSha256Digest(d.GetString());
                    break;
                }
            }
        }

        bool available = latest > current && downloadUrl.Length > 0;
        result = new UpdateCheckResult(current, latest, available, assetName, downloadUrl, assetSize, notes, htmlUrl, assetSha256);
        return true;
    }

    public static string ParseSha256Digest(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string value = raw.Trim();
        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            value = value[7..].Trim();
        if (value.Length == 64 && value.All(Uri.IsHexDigit))
            return value.ToLowerInvariant();
        return "";
    }

    public static async Task<string> DownloadInstallerAsync(
        UpdateCheckResult update,
        IProgress<string>? progress = null,
        HttpMessageHandler? transport = null,
        string? destinationDir = null,
        CancellationToken token = default)
    {
        if (!update.UpdateAvailable || string.IsNullOrWhiteSpace(update.DownloadUrl) || string.IsNullOrWhiteSpace(update.AssetName))
            throw new InvalidOperationException("No downloadable update is available.");
        if (!update.DownloadUrl.StartsWith(AllowedDownloadPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Refusing untrusted update download URL.");

        string dir = destinationDir ?? UpdatesDirectory;
        Directory.CreateDirectory(dir);
        CleanupOldArtifacts(updatesDir: dir);

        string safeName = Path.GetFileName(update.AssetName);
        if (!safeName.Equals(update.AssetName, StringComparison.Ordinal) || !safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid installer asset filename.");

        string target = SafePath.Under(dir, safeName);
        string partial = target + ".part";
        try { if (File.Exists(partial)) File.Delete(partial); } catch { }

        try
        {
            WinMimLog.Info("Updater", $"Downloading installer {safeName} from {update.DownloadUrl}");
            using var lease = await WinMimHttp.SendWithRetriesAsync(
                new Uri(update.DownloadUrl),
                "Updater",
                transport: transport,
                timeout: TimeSpan.FromMinutes(10),
                acceptHeader: "application/octet-stream",
                token: token);
            var response = lease.Response;
            response.EnsureSuccessStatusCode();

            long? exactLength = response.Content.Headers.ContentLength;
            long total = exactLength ?? update.AssetSize;
            if (total > MaxInstallerBytes)
                throw new InvalidDataException("Installer exceeds maximum expected size.");

            string actualSha256;
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            await using (var remote = await response.Content.ReadAsStreamAsync(token))
            await using (var local = File.Create(partial))
            {
                byte[] buffer = new byte[64 * 1024];
                long readTotal = 0;
                int lastPercent = -1;
                int read;
                while ((read = await remote.ReadAsync(buffer, token)) > 0)
                {
                    readTotal += read;
                    if (readTotal > MaxInstallerBytes)
                        throw new InvalidDataException("Installer download exceeded maximum allowed size.");
                    hasher.AppendData(buffer, 0, read);
                    await local.WriteAsync(buffer.AsMemory(0, read), token);
                    if (total > 0)
                    {
                        int pct = (int)(readTotal * 100 / total);
                        if (pct != lastPercent && (pct % 5 == 0 || pct == 100))
                        {
                            lastPercent = pct;
                            progress?.Report(UiText.Format("Updater.DownloadingPercent", update.LatestVersion.ToString(3), pct));
                        }
                    }
                }
                if (readTotal < 64)
                    throw new InvalidDataException("Downloaded installer is empty or truncated.");
                if (exactLength.HasValue && readTotal != exactLength.Value)
                    throw new InvalidDataException("Downloaded installer size does not match Content-Length.");
                actualSha256 = Convert.ToHexStringLower(hasher.GetHashAndReset());
            }

            if (update.AssetSha256.Length == 64 && !string.Equals(actualSha256, update.AssetSha256, StringComparison.OrdinalIgnoreCase))
            {
                WinMimLog.Error("Updater", $"Installer SHA-256 mismatch for {safeName}: expected={update.AssetSha256}, actual={actualSha256}");
                throw new InvalidDataException(UiText.Format("Updater.Sha256Mismatch", safeName));
            }

            // Basic PE executable sanity check (MZ signature)
            byte[] header = new byte[2];
            await using (var verify = File.OpenRead(partial))
            {
                if (await verify.ReadAsync(header, token) < 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
                    throw new InvalidDataException("Downloaded update is not a valid Windows executable.");
            }

            File.Move(partial, target, overwrite: true);
            WinMimLog.Info("Updater", $"Installer downloaded and verified: {target} (sha256={actualSha256})");
            return target;
        }
        catch (Exception ex)
        {
            WinMimLog.Error("Updater", $"Installer download failed for {safeName}", ex);
            try { if (File.Exists(partial)) File.Delete(partial); } catch { }
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    public static void LaunchInstaller(string installerPath)
    {
        string full = Path.GetFullPath(installerPath);
        if (!File.Exists(full))
            throw new FileNotFoundException("Downloaded installer not found.", full);
        Directory.CreateDirectory(WinMimLog.UserDirectory);
        string logPath = Path.Combine(WinMimLog.UserDirectory, $"installer-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        WinMimLog.Info("Updater", $"Launching installer: {full} /log \"{logPath}\"");
        // Launch WiX Burn setup interactively (handles UAC + MajorUpgrade removal of previous version cleanly).
        Process.Start(new ProcessStartInfo(full)
        {
            UseShellExecute = true,
            Arguments = $"/log \"{logPath}\"",
            WorkingDirectory = Path.GetDirectoryName(full)!
        })?.Dispose();
    }
}

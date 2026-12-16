using System.Buffers.Binary;
using System.IO.Compression;

namespace AeroForge.Core;

// Only metadata is distributed. Visual styles and Windows 7 resources stay in a
// user-supplied / downloaded pack; nothing is loaded as executable code by WinMim.
public sealed class SevenPackManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string Source { get; set; } = "";
    public string License { get; set; } = "";
    public string Style { get; set; } = "";
    public string Color { get; set; } = "NormalColor";
    public string Size { get; set; } = "NormalSize";
    public string? Wallpaper { get; set; }
    public string? StartButton { get; set; }
    public Dictionary<string, string> Cursors { get; set; } = [];
    public Dictionary<string, string> Sounds { get; set; } = [];
    public List<SevenPackFile> Files { get; set; } = [];
}

public sealed record SevenPackFile(string Name, string Sha256);

public sealed class SevenThemePack
{
    public static string UserAssets => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinMim", "Packs", "Windows7");

    private static string LocalStateDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMim", "Packs", "Windows7");
    private static string Selection => Path.Combine(LocalStateDir, "selected-pack.json");
    private static string SelectionSourceHash => Path.Combine(LocalStateDir, "selected-pack-source.json");

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".msstyles", ".dll", ".mui", ".ico", ".cur", ".ani", ".wav", ".jpg", ".jpeg", ".png", ".bmp", ".json"
    };

    public static void SelectLocalManifest(string path)
    {
        string manifest = Path.GetFullPath(path);
        var pack = ReadPersonalManifest(manifest);
        string safeManifest = EnsureDwmAccessiblePack(pack, manifest);
        JsonFile.Write(Selection, safeManifest);
    }

    public static SevenThemePack ReadPersonalManifest(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
            throw new FileNotFoundException(UiText.Get("SevenThemePack.InvalidManifest"), path);
        if (file.Length > 512 * 1024)
            throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidManifest"));
        return Read(JsonFile.Read<SevenPackManifest>(file.FullName), file.DirectoryName!);
    }

    public static SevenThemePack ReadDefault(string content)
    {
        _ = content;
        if (File.Exists(Selection))
        {
            string? selected = null;
            try { selected = JsonFile.Read<string>(Selection); } catch { }
            if (!string.IsNullOrWhiteSpace(selected) && File.Exists(selected))
            {
                var pack = ReadPersonalManifest(selected);
                string safeManifest = EnsureDwmAccessiblePack(pack, selected);
                if (!safeManifest.Equals(selected, StringComparison.OrdinalIgnoreCase))
                {
                    JsonFile.Write(Selection, safeManifest);
                    return ReadPersonalManifest(safeManifest);
                }
                return pack;
            }
        }
        string userManifest = Path.Combine(UserAssets, "manifest.json");
        if (File.Exists(userManifest)) return ReadPersonalManifest(userManifest);
        throw new DirectoryNotFoundException(UiText.Get("SevenThemePack.PackRequired"));
    }

    public static SevenThemePack? TryReadDefault(string content)
    {
        try { return ReadDefault(content); }
        catch { return null; }
    }

    internal static string? TryGetSelectedPackDirectory()
    {
        try
        {
            if (!File.Exists(Selection)) return null;
            string selected = JsonFile.Read<string>(Selection);
            return string.IsNullOrWhiteSpace(selected) ? null : Path.GetDirectoryName(Path.GetFullPath(selected));
        }
        catch { return null; }
    }

    internal static void RecordOfficialPackSourceHash(string sha256, string? selectionPath = null)
    {
        if (string.IsNullOrWhiteSpace(sha256)) return;
        string target = selectionPath is null
            ? SelectionSourceHash
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(selectionPath))!, "selected-pack-source.json");
        JsonFile.Write(target, sha256.Trim().ToLowerInvariant());
    }

    public static bool NeedsOfficialPackUpdate(string contentRoot, string? selectionPath = null, string? officialRoot = null)
    {
        try
        {
            string sourcePath = SafePath.Under(contentRoot, "seven/pack-source.json");
            if (!File.Exists(sourcePath)) return false;
            var descriptor = JsonFile.Read<Dependency>(sourcePath);
            if (string.IsNullOrWhiteSpace(descriptor.Sha256)) return false;

            string selFile = selectionPath is null ? Selection : Path.GetFullPath(selectionPath);
            if (!File.Exists(selFile)) return false;
            string selectedManifest = Path.GetFullPath(JsonFile.Read<string>(selFile));

            string managedRoot = Path.GetFullPath(officialRoot ?? UserAssets).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string localRoot = Path.GetFullPath(LocalStateDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!selectedManifest.StartsWith(managedRoot, StringComparison.OrdinalIgnoreCase)
                && (officialRoot is not null || !selectedManifest.StartsWith(localRoot, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            string hashFile = selectionPath is null
                ? SelectionSourceHash
                : Path.Combine(Path.GetDirectoryName(selFile)!, "selected-pack-source.json");
            if (!File.Exists(hashFile)) return true;
            string recorded = JsonFile.Read<string>(hashFile);
            return !string.Equals(recorded, descriptor.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsInsideUserProfile(string path)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile)) return false;
        string full = Path.GetFullPath(path);
        string prefix = Path.GetFullPath(profile).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string EnsureDwmAccessiblePack(SevenThemePack pack, string manifestPath)
    {
        if (!IsInsideUserProfile(pack.DirectoryPath)) return Path.GetFullPath(manifestPath);
        string container = Path.Combine(UserAssets, "Imported");
        Directory.CreateDirectory(container);
        XpThemePack.EnsureDwmReadableDirectory(UserAssets);
        XpThemePack.EnsureDwmReadableDirectory(container);
        string hash = Hashing.File(manifestPath)[..12];
        string targetDir = Path.Combine(container, $"pack-migrated-{hash}");
        string targetManifest = Path.Combine(targetDir, "manifest.json");
        if (File.Exists(targetManifest))
        {
            try
            {
                _ = ReadPersonalManifest(targetManifest);
                XpThemePack.EnsureDwmReadableDirectory(targetDir);
                return targetManifest;
            }
            catch { }
        }
        string staging = Path.Combine(container, ".seven-migrate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var file in pack.Manifest.Files)
            {
                string dest = SafePath.Under(staging, file.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, pack.GetVerifiedFileBytes(file.Name));
            }
            JsonFile.Write(Path.Combine(staging, "manifest.json"), pack.Manifest);
            if (Directory.Exists(targetDir))
                targetDir = Path.Combine(container, $"pack-migrated-{hash}-{Guid.NewGuid().ToString("N")[..6]}");
            Directory.Move(staging, targetDir);
            XpThemePack.EnsureDwmReadableDirectory(targetDir);
            return Path.Combine(targetDir, "manifest.json");
        }
        finally
        {
            if (Directory.Exists(staging))
                try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Safely imports a Windows 7 Aero pack ZIP into a durable DWM-readable immutable directory,
    /// validates every file (PE entry point == 0, hashes, cursors, WAVs, icons), and updates
    /// selected-pack.json only after full verification.
    /// </summary>
    public static SevenThemePack ImportZip(string zipPath, string? destinationRoot = null, string? selectionPath = null)
    {
        string fullZip = Path.GetFullPath(zipPath);
        if (!File.Exists(fullZip)) throw new FileNotFoundException("Windows 7 ZIP archive not found.", fullZip);
        if (new FileInfo(fullZip).Length > 256L * 1024 * 1024)
            throw new InvalidDataException(UiText.Get("SevenThemePack.TooLarge"));

        string container = Path.GetFullPath(destinationRoot ?? Path.Combine(UserAssets, "Imported"));
        string? targetSelection = selectionPath is not null ? Path.GetFullPath(selectionPath)
            : destinationRoot is null ? Selection : null;
        Directory.CreateDirectory(container);
        string staging = Path.Combine(container, ".seven-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            long total = 0;
            int fileCount = 0;
            using (var zip = ZipFile.OpenRead(fullZip))
            {
                if (zip.Entries.Count is < 1 or > 512)
                    throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidManifest"));
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                    if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException(UiText.Get("SevenThemePack.UnsupportedType") + entry.FullName);
                    string normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                    string extension = Path.GetExtension(normalized).ToLowerInvariant();
                    if (!SupportedExtensions.Contains(extension)) continue;
                    if (entry.Length is < 1 or > 64L * 1024 * 1024 || total + entry.Length > 256L * 1024 * 1024 || ++fileCount > 256)
                        throw new InvalidDataException(UiText.Get("SevenThemePack.TooLarge"));
                    string target = SafePath.Under(staging, normalized);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var reader = entry.Open();
                    using var writer = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    byte[] buffer = new byte[65536];
                    long copied = 0;
                    int read;
                    while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        copied += read;
                        if (copied > entry.Length)
                            throw new InvalidDataException(UiText.Get("SevenThemePack.TooLarge"));
                        writer.Write(buffer, 0, read);
                    }
                    total += copied;
                }
            }

            string effectiveRoot = UnwrapSingleRoot(staging);
            string manifestPath = Path.Combine(effectiveRoot, "manifest.json");
            if (!File.Exists(manifestPath))
                throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidManifest"));
            var manifest = JsonFile.Read<SevenPackManifest>(manifestPath);
            _ = Read(manifest, effectiveRoot);

            string shortHash = Hashing.File(fullZip)[..12];
            string finalDir = Path.Combine(container, $"pack-{shortHash}-{Guid.NewGuid().ToString("N")[..8]}");
            Directory.Move(effectiveRoot, finalDir);
            if (destinationRoot is null)
            {
                XpThemePack.EnsureDwmReadableDirectory(UserAssets);
                XpThemePack.EnsureDwmReadableDirectory(container);
            }
            XpThemePack.EnsureDwmReadableDirectory(finalDir);
            string finalManifest = Path.Combine(finalDir, "manifest.json");
            var pack = ReadPersonalManifest(finalManifest);
            if (targetSelection is not null) JsonFile.Write(targetSelection, finalManifest);
            return pack;
        }
        finally
        {
            if (Directory.Exists(staging))
                try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static string UnwrapSingleRoot(string root)
    {
        string current = root;
        while (true)
        {
            var files = Directory.GetFiles(current);
            var dirs = Directory.GetDirectories(current);
            if (files.Length == 0 && dirs.Length == 1) current = dirs[0];
            else return current;
        }
    }

    public static SevenThemePack Read(SevenPackManifest manifest, string directory)
    {
        if (manifest.SchemaVersion != 1 || manifest.Files.Count is < 1 or > 256
            || manifest.Files.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Files.Count
            || string.IsNullOrWhiteSpace(manifest.Source) || string.IsNullOrWhiteSpace(manifest.License))
            throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidManifest"));

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var file in manifest.Files)
        {
            string path = SafePath.Under(directory, file.Name);
            if (!File.Exists(path))
                throw new FileNotFoundException(UiText.Get("SevenThemePack.MissingResource") + file.Name, path);
            long length = new FileInfo(path).Length;
            total += length;
            if (length is < 1 or > 64 * 1024 * 1024 || total > 256 * 1024 * 1024)
                throw new InvalidDataException(UiText.Get("SevenThemePack.TooLarge"));
            byte[] bytes = File.ReadAllBytes(path);
            if (!Hashing.Bytes(bytes).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.Get("SevenThemePack.Sha256Mismatch") + file.Name);

            string ext = Path.GetExtension(file.Name).ToLowerInvariant();
            if (ext is ".msstyles" or ".dll" or ".mui")
                XpThemePack.ValidateResourcePe(bytes);
            else if (ext == ".ico")
                XpThemePack.ValidateIcon(bytes);
            else if (ext == ".cur")
            {
                var icon = (byte[])bytes.Clone();
                if (icon.Length < 4 || icon[2] != 2 || icon[3] != 0)
                    throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidCursor"));
                icon[2] = 1;
                XpThemePack.ValidateIcon(icon);
            }
            else if (ext == ".ani")
            {
                if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !bytes.AsSpan(8, 4).SequenceEqual("ACON"u8))
                    throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidCursor"));
            }
            else if (ext == ".wav")
            {
                if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                    || !bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8)
                    || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) != bytes.Length - 8)
                    throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidWav"));
            }
            else if (ext == ".json" && file.Name.Equals("Resources/manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                using (System.Text.Json.JsonDocument.Parse(bytes)) { }
            }
            else if (ext is not (".jpg" or ".jpeg" or ".png" or ".bmp"))
            {
                throw new InvalidDataException(UiText.Get("SevenThemePack.UnsupportedType") + file.Name);
            }
            files.Add(file.Name, bytes);
        }

        if (!manifest.Style.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase)
            || !files.ContainsKey(manifest.Style)
            || (manifest.Wallpaper is not null && !files.ContainsKey(manifest.Wallpaper))
            || (manifest.StartButton is not null && !files.ContainsKey(manifest.StartButton)))
            throw new InvalidDataException(UiText.Get("SevenThemePack.IncompleteVisualStyle"));

        foreach (var pair in manifest.Cursors)
        {
            string ext = Path.GetExtension(pair.Value).ToLowerInvariant();
            if (!XpDesktopResources.CursorNames.Contains(pair.Key)
                || !files.ContainsKey(pair.Value)
                || ext is not (".cur" or ".ani"))
                throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidCursor"));
        }

        foreach (var pair in manifest.Sounds)
        {
            if (!SevenSounds.EventPaths.Contains(@"HKCU\AppEvents\Schemes\Apps\" + pair.Key.Replace('/', '\\') + @"\.Current", StringComparer.OrdinalIgnoreCase)
                || !files.ContainsKey(pair.Value)
                || !pair.Value.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.Get("SevenThemePack.InvalidWav"));
        }

        var pack = new SevenThemePack(manifest, files, Path.GetFullPath(directory));
        if (pack.IconPackDirectory is string resources)
        {
            var libraries = JsonFile.Read<PrivateIconPack>(SafePath.Under(resources, "manifest.json"));
            if (libraries.Files.Any(f => !files.ContainsKey("Resources/" + f.FileName)))
                throw new InvalidDataException(UiText.Get("SevenThemePack.MissingResource") + "Resources/*");
            _ = PrivateIconPack.Settings(resources);
        }
        return pack;
    }

    public SevenPackManifest Manifest { get; }
    private readonly Dictionary<string, byte[]> files;
    private readonly string directory;

    private SevenThemePack(SevenPackManifest manifest, Dictionary<string, byte[]> files, string directory)
    {
        Manifest = manifest;
        this.files = files;
        this.directory = directory;
    }

    public string DirectoryPath => directory;
    public string ManifestPath => Path.Combine(directory, "manifest.json");
    public string StylePath => SafePath.Under(directory, Manifest.Style);
    public string? WallpaperPath => Manifest.Wallpaper is null ? null : SafePath.Under(directory, Manifest.Wallpaper);
    public string? StartButtonPath => Manifest.StartButton is null ? null : SafePath.Under(directory, Manifest.StartButton);
    public string? IconPackDirectory => files.ContainsKey("Resources/manifest.json") ? SafePath.Under(directory, "Resources") : null;
    internal byte[] GetVerifiedFileBytes(string name) => files[name];

    public string Summary =>
        $"{Path.GetFileName(Manifest.Style)} ({Manifest.Color}) · " +
        $"cursors: {Manifest.Cursors.Count}, sounds: {Manifest.Sounds.Count}" +
        (Manifest.Wallpaper is not null ? $", wallpaper: {Path.GetFileName(Manifest.Wallpaper)}" : "") +
        (Manifest.StartButton is not null ? $", orb: {Path.GetFileName(Manifest.StartButton)}" : "");
}

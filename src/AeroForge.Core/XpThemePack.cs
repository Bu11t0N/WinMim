using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AeroForge.Core;

// Only metadata is distributed. The style and Microsoft resources stay in a
// user-supplied pack; nothing is loaded as executable code by WinMim.
public sealed class XpPackManifest
{
    public int SchemaVersion { get; set; } = 1;
    public int Build { get; set; } = 19044;
    public string Source { get; set; } = "";
    public string License { get; set; } = "";
    public string Style { get; set; } = "";
    public string Color { get; set; } = "NormalColor";
    public string Size { get; set; } = "NormalSize";
    public string? Wallpaper { get; set; }
    public string? MenuSkin { get; set; }
    public Dictionary<string,string> Icons { get; set; } = [];
    public Dictionary<string,string> Sounds { get; set; } = [];
    public Dictionary<string,string> Cursors { get; set; } = [];
    public List<XpPackFile> Files { get; set; } = [];
}
public sealed record XpPackFile(string Name, string Sha256);

public sealed class XpThemePack
{
    public const string PrivateAssets = @"C:\AeroForgeLab\PrivateAssets\WindowsXP";
    /// <summary>
    /// Machine-wide readable location for XP packs so Window Manager\DWM-1,
    /// the Themes service, and UWP apps can read .msstyles and shellstyle.dll.
    /// Storing .msstyles inside %USERPROFILE% causes DWM ACCESS_DENIED (0xe0464645) crashes.
    /// </summary>
    public static string UserAssets => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinMim", "Packs", "WindowsXP");
    private static string LegacyUserAssets => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMim", "Packs", "WindowsXP");
    private static string Selection => Path.Combine(LegacyUserAssets, "selected-pack.json");
    private static string SelectionSourceHash => Path.Combine(LegacyUserAssets, "selected-pack-source.json");

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".msstyles", ".dll", ".mui", ".skin", ".ico", ".cur", ".ani", ".wav", ".jpg", ".jpeg", ".png", ".bmp", ".json"
    };

    private static readonly string[] KnownIconRoles =
    [
        "computer", "documents", "network", "recycle-empty", "recycle-full",
        "programs", "settings", "search", "help", "run", "shutdown", "start",
        "printers", "folder-closed", "folder-open", "drive-removable", "drive-fixed",
        "drive-network", "drive-disconnected", "drive-cd", "drive-floppy", "notepad"
    ];

    public static void SelectLocalManifest(string path)
    {
        string manifest = Path.GetFullPath(path);
        var pack = ReadPersonalManifest(manifest);
        string safeManifest = EnsureDwmAccessiblePack(pack, manifest);
        JsonFile.Write(Selection, safeManifest);
    }

    public static XpThemePack ReadPersonalManifest(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
            throw new FileNotFoundException(UiText.Get("XpThemePack.InvalidPersonalXPPackManifest"), path);
        if (file.Length > 512 * 1024)
            throw new InvalidDataException(UiText.Get("XpThemePack.InvalidPersonalXPPackManifest"));
        return Read(JsonFile.Read<XpPackManifest>(file.FullName), file.DirectoryName!);
    }

    public static XpThemePack ReadDefault(string content)
    {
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
        string legacyManifest = Path.Combine(LegacyUserAssets, "manifest.json");
        if (File.Exists(legacyManifest))
        {
            var pack = ReadPersonalManifest(legacyManifest);
            string safeManifest = EnsureDwmAccessiblePack(pack, legacyManifest);
            JsonFile.Write(Selection, safeManifest);
            return ReadPersonalManifest(safeManifest);
        }
        string directory = UserAssets;
        if (!Directory.Exists(directory) && Directory.Exists(PrivateAssets))
        {
            string privateManifest = Path.Combine(PrivateAssets, "manifest.json");
            if (File.Exists(privateManifest)) return ReadPersonalManifest(privateManifest);
            directory = PrivateAssets;
        }
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException(UiText.Get("XpThemePack.APersonalLunaBluePackIsRequired"));
        return Read(content, directory);
    }

    private static bool IsInsideUserProfile(string path)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile)) return false;
        string full = Path.GetFullPath(path);
        string prefix = Path.GetFullPath(profile).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// If an XP pack lives inside %USERPROFILE% (where Window Manager\DWM-1 has no read/traverse rights),
    /// mirror its verified files into %ProgramData%\WinMim\Packs\WindowsXP\Imported with DWM-readable ACLs.
    /// </summary>
    private static string EnsureDwmAccessiblePack(XpThemePack pack, string manifestPath)
    {
        if (!IsInsideUserProfile(pack.DirectoryPath)) return Path.GetFullPath(manifestPath);
        string container = Path.Combine(UserAssets, "Imported");
        Directory.CreateDirectory(container);
        EnsureDwmReadableDirectory(UserAssets);
        EnsureDwmReadableDirectory(container);
        string hash = Hashing.File(manifestPath)[..12];
        string targetDir = Path.Combine(container, $"pack-migrated-{hash}");
        string targetManifest = Path.Combine(targetDir, "manifest.json");
        if (File.Exists(targetManifest))
        {
            try
            {
                _ = ReadPersonalManifest(targetManifest);
                EnsureDwmReadableDirectory(targetDir);
                return targetManifest;
            }
            catch { }
        }
        string staging = Path.Combine(container, ".xp-migrate-" + Guid.NewGuid().ToString("N"));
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
            EnsureDwmReadableDirectory(targetDir);
            return Path.Combine(targetDir, "manifest.json");
        }
        finally
        {
            if (Directory.Exists(staging))
                try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    internal static void EnsureDwmReadableDirectory(string directory)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(directory)) return;
        try
        {
            var info = new DirectoryInfo(directory);
            var acl = info.GetAccessControl();
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            SecurityIdentifier[] sids =
            [
                new(WellKnownSidType.BuiltinUsersSid, null),
                new("S-1-15-2-1"),  // ALL APPLICATION PACKAGES
                new("S-1-5-90-0"),  // Window Manager\Window Manager Group (DWM-1, DWM-2, ...)
            ];
            foreach (var sid in sids)
            {
                try
                {
                    acl.AddAccessRule(new FileSystemAccessRule(
                        sid, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
                }
                catch (IdentityNotMappedException) { }
            }
            info.SetAccessControl(acl);
        }
        catch (UnauthorizedAccessException) { }
    }

    public static XpThemePack? TryReadDefault(string content)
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
            string sourcePath = SafePath.Under(contentRoot, "xp/pack-source.json");
            if (!File.Exists(sourcePath)) return false;
            var descriptor = JsonFile.Read<Dependency>(sourcePath);
            if (string.IsNullOrWhiteSpace(descriptor.Sha256)) return false;

            string selFile = selectionPath is null ? Selection : Path.GetFullPath(selectionPath);
            if (!File.Exists(selFile)) return false;
            string selectedManifest = Path.GetFullPath(JsonFile.Read<string>(selFile));

            // Respect external/custom local manifests outside WinMim's managed XP pack storage.
            string managedRoot = Path.GetFullPath(officialRoot ?? UserAssets).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string legacyRoot = Path.GetFullPath(LegacyUserAssets).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!selectedManifest.StartsWith(managedRoot, StringComparison.OrdinalIgnoreCase)
                && (officialRoot is not null || !selectedManifest.StartsWith(legacyRoot, StringComparison.OrdinalIgnoreCase)))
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

    /// <summary>
    /// Safely imports a user-supplied XP pack ZIP (either with manifest.json or a raw Luna archive)
    /// into a new unique immutable directory (preserving any previously imported packs and active styles),
    /// validates all resources, and updates the selected pack pointer only after full verification.
    /// </summary>
    public static XpThemePack ImportZip(string zipPath, string? colorOverride = null, string? destinationRoot = null, string? selectionPath = null)
    {
        string fullZip = Path.GetFullPath(zipPath);
        if (!File.Exists(fullZip)) throw new FileNotFoundException("XP ZIP archive not found.", fullZip);
        if (new FileInfo(fullZip).Length > 256L * 1024 * 1024)
            throw new InvalidDataException(UiText.Get("XpThemePack.TheXPPackIsTooLarge"));

        string container = Path.GetFullPath(destinationRoot ?? Path.Combine(UserAssets, "Imported"));
        string? targetSelection = selectionPath is not null ? Path.GetFullPath(selectionPath)
            : destinationRoot is null ? Selection : null;
        Directory.CreateDirectory(container);
        string staging = Path.Combine(container, ".xp-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            long total = 0;
            int fileCount = 0;
            using (var zip = ZipFile.OpenRead(fullZip))
            {
                if (zip.Entries.Count is < 1 or > 512)
                    throw new InvalidDataException(UiText.Get("XpThemePack.InvalidPersonalXPPackManifest"));
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                    if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException(UiText.Get("XpThemePack.TheXPResourceTypeIsUnsupported") + entry.FullName);
                    string normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                    string extension = Path.GetExtension(normalized).ToLowerInvariant();
                    if (!SupportedExtensions.Contains(extension)) continue;
                    if (entry.Length is < 1 or > 64L * 1024 * 1024 || total + entry.Length > 256L * 1024 * 1024 || ++fileCount > 256)
                        throw new InvalidDataException(UiText.Get("XpThemePack.TheXPPackIsTooLarge"));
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
                            throw new InvalidDataException(UiText.Get("XpThemePack.TheXPPackIsTooLarge"));
                        writer.Write(buffer, 0, read);
                    }
                    total += copied;
                }
            }

            string effectiveRoot = UnwrapSingleRoot(staging);
            string manifestPath = Path.Combine(effectiveRoot, "manifest.json");
            XpPackManifest manifest;
            if (File.Exists(manifestPath))
            {
                manifest = JsonFile.Read<XpPackManifest>(manifestPath);
                if (!string.IsNullOrWhiteSpace(colorOverride))
                {
                    manifest.Color = colorOverride;
                    JsonFile.Write(manifestPath, manifest);
                }
            }
            else
            {
                manifest = BuildManifestFromDirectory(effectiveRoot, Path.GetFileName(fullZip), colorOverride);
                JsonFile.Write(manifestPath, manifest);
            }

            // Validate before moving into its durable unique directory.
            _ = Read(manifest, effectiveRoot);

            string shortHash = Hashing.File(fullZip)[..12];
            string finalDir = Path.Combine(container, $"pack-{shortHash}-{Guid.NewGuid().ToString("N")[..8]}");
            Directory.Move(effectiveRoot, finalDir);
            if (destinationRoot is null)
            {
                EnsureDwmReadableDirectory(UserAssets);
                EnsureDwmReadableDirectory(container);
            }
            EnsureDwmReadableDirectory(finalDir);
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

    public static XpPackManifest BuildManifestFromDirectory(string directory, string sourceLabel, string? colorOverride = null)
    {
        string root = Path.GetFullPath(directory);
        var manifest = new XpPackManifest
        {
            SchemaVersion = 1,
            Build = 0,
            Source = "User-imported XP pack: " + sourceLabel,
            License = "User-supplied personal Windows XP theme resources; not redistributed by WinMim.",
            Color = string.IsNullOrWhiteSpace(colorOverride) ? "NormalColor" : colorOverride,
            Size = "NormalSize"
        };

        var relativeFiles = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(name => !name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            .Where(name => SupportedExtensions.Contains(Path.GetExtension(name)))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var styles = new List<string>();
        var images = new List<string>();
        foreach (string rel in relativeFiles)
        {
            string full = SafePath.Under(root, rel);
            byte[] bytes = File.ReadAllBytes(full);
            string ext = Path.GetExtension(rel).ToLowerInvariant();
            if (ext == ".json" && !rel.Equals("Resources/manifest.json", StringComparison.OrdinalIgnoreCase)) continue;
            manifest.Files.Add(new(rel, Hashing.Bytes(bytes)));
            if (ext == ".msstyles") styles.Add(rel);
            else if (ext == ".skin" && manifest.MenuSkin is null) manifest.MenuSkin = rel;
            else if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp") images.Add(rel);
            else if (ext == ".ico")
            {
                string stem = Path.GetFileNameWithoutExtension(rel).ToLowerInvariant();
                if (KnownIconRoles.Contains(stem) && !manifest.Icons.ContainsKey(stem))
                    manifest.Icons[stem] = rel;
            }
            else if (ext == ".cur")
            {
                string stem = Path.GetFileNameWithoutExtension(rel);
                string? match = XpDesktopResources.CursorNames.FirstOrDefault(c => c.Equals(stem, StringComparison.OrdinalIgnoreCase));
                if (match is not null && !manifest.Cursors.ContainsKey(match))
                    manifest.Cursors[match] = rel;
            }
        }

        manifest.Style = styles.FirstOrDefault(s => s.Contains("luna", StringComparison.OrdinalIgnoreCase))
            ?? styles.FirstOrDefault()
            ?? throw new InvalidDataException(UiText.Get("XpThemePack.IncompleteXPVisualStyle"));

        manifest.Wallpaper = images.FirstOrDefault(i => Path.GetFileNameWithoutExtension(i).Contains("bliss", StringComparison.OrdinalIgnoreCase))
            ?? images.OrderByDescending(i => new FileInfo(SafePath.Under(root, i)).Length).FirstOrDefault();

        return manifest;
    }

    public XpPackManifest Manifest { get; }
    private readonly Dictionary<string,byte[]> files;
    private readonly string directory;
    public string DirectoryPath => directory;
    public string ManifestPath => Path.Combine(directory, "manifest.json");
    public string? IconPackDirectory=>files.ContainsKey("Resources/manifest.json")?SafePath.Under(directory,"Resources"):null;

    public string RetroBarTheme => Manifest.Color.ToLowerInvariant() switch
    {
        "homestead" => RetroBarHost.XpOliveThemeName,
        "metallic" => RetroBarHost.XpSilverThemeName,
        _ => RetroBarHost.XpBlueThemeName
    };

    public string OpenShellVariation => Manifest.Color.ToLowerInvariant() switch
    {
        "homestead" => "Olive Green",
        "metallic" => "Silver",
        _ => ""
    };

    public string Summary =>
        $"{Path.GetFileName(Manifest.Style)} ({Manifest.Color}) · " +
        $"icons: {Manifest.Icons.Count}, cursors: {Manifest.Cursors.Count}, sounds: {Manifest.Sounds.Count}" +
        (Manifest.Wallpaper is not null ? $", wallpaper: {Path.GetFileName(Manifest.Wallpaper)}" : "") +
        (Manifest.MenuSkin is not null ? $", menu skin: {Path.GetFileName(Manifest.MenuSkin)}" : "");

    private XpThemePack(XpPackManifest manifest,Dictionary<string,byte[]> files,string directory)
    { Manifest=manifest;this.files=files;this.directory=directory; }
    public static XpThemePack Read(string content,string directory)
    {
        string reference=SafePath.Under(content,"xp/pack-reference.json");
        if(!File.Exists(reference))throw new FileNotFoundException(UiText.Get("XpThemePack.Build19044RequiresAVerifiedPersonalLuna"),reference);
        return Read(JsonFile.Read<XpPackManifest>(reference),directory);
    }
    public static XpThemePack Read(XpPackManifest manifest,string directory)
    {
        bool validBuild = manifest.Build == 0 || (manifest.Build is >= 19041 and <= 19045);
        if(manifest.SchemaVersion!=1||!validBuild||manifest.Files.Count is <1 or >256
            ||manifest.Files.Select(f=>f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=manifest.Files.Count
            ||string.IsNullOrWhiteSpace(manifest.Source)||string.IsNullOrWhiteSpace(manifest.License))
            throw new InvalidDataException(UiText.Get("XpThemePack.InvalidPersonalXPPackManifest"));
        var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);long total=0;
        foreach(var file in manifest.Files)
        {
            string path=SafePath.Under(directory,file.Name);
            if(!File.Exists(path))throw new FileNotFoundException(UiText.Get("XpThemePack.MissingPersonalXPResource")+file.Name,path);
            long length=new FileInfo(path).Length;total+=length;
            if(length is <1 or >64*1024*1024||total>256*1024*1024)throw new InvalidDataException(UiText.Get("XpThemePack.TheXPPackIsTooLarge"));
            byte[] bytes=File.ReadAllBytes(path);
            if(!Hashing.Bytes(bytes).Equals(file.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(UiText.Get("XpThemePack.XPResourceSHA256Mismatch")+file.Name);
            string extension=Path.GetExtension(file.Name).ToLowerInvariant();
            if(extension is ".msstyles" or ".dll" or ".mui" or ".skin")ValidateResourcePe(bytes);
            else if(extension==".ico")ValidateIcon(bytes);
            else if(extension==".cur")
            {
                var icon=(byte[])bytes.Clone();if(icon.Length<4||icon[2]!=2||icon[3]!=0)throw new InvalidDataException(UiText.Get("XpThemePack.InvalidXPCursor"));
                icon[2]=1;ValidateIcon(icon);
            }
            else if(extension==".wav" && (bytes.Length<12||!bytes.AsSpan(0,4).SequenceEqual("RIFF"u8)||!bytes.AsSpan(8,4).SequenceEqual("WAVE"u8)||BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4))!=bytes.Length-8))
                throw new InvalidDataException(UiText.Get("XpThemePack.InvalidXPWAVFile"));
            else if(extension==".json" && file.Name.Equals("Resources/manifest.json",StringComparison.OrdinalIgnoreCase))using(System.Text.Json.JsonDocument.Parse(bytes)){}
            else if(extension is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".cur" or ".ani" or ".wav"))
                throw new InvalidDataException(UiText.Get("XpThemePack.TheXPResourceTypeIsUnsupported")+file.Name);
            files.Add(file.Name,bytes);
        }
        if(!manifest.Style.EndsWith(".msstyles",StringComparison.OrdinalIgnoreCase)||!files.ContainsKey(manifest.Style)
            ||manifest.Wallpaper!=null&&!files.ContainsKey(manifest.Wallpaper)||manifest.MenuSkin!=null&&(!manifest.MenuSkin.EndsWith(".skin",StringComparison.OrdinalIgnoreCase)||!files.ContainsKey(manifest.MenuSkin)))throw new InvalidDataException(UiText.Get("XpThemePack.IncompleteXPVisualStyle"));
        foreach(var pair in manifest.Icons)
            if(!files.ContainsKey(pair.Value)||!pair.Value.EndsWith(".ico",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(UiText.Get("XpThemePack.IncompleteXPIconSet")+pair.Key);
        foreach(var pair in manifest.Sounds)
            if(!XpDesktopResources.SoundEvents.Contains(pair.Key)||!files.ContainsKey(pair.Value)||!pair.Value.EndsWith(".wav",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(UiText.Get("XpThemePack.UnknownXPSound")+pair.Key);
        foreach(var pair in manifest.Cursors)
            if(!XpDesktopResources.CursorNames.Contains(pair.Key)||!files.ContainsKey(pair.Value)||!pair.Value.EndsWith(".cur",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(UiText.Get("XpThemePack.UnknownXPPointer")+pair.Key);
        var pack=new XpThemePack(manifest,files,Path.GetFullPath(directory));
        if(pack.IconPackDirectory is string resources)
        {
            var libraries=JsonFile.Read<PrivateIconPack>(SafePath.Under(resources,"manifest.json"));
            if(libraries.Files.Any(f=>!files.ContainsKey("Resources/"+f.FileName)))throw new InvalidDataException(UiText.Get("XpThemePack.TheLibraryIsMissingFromTheXP"));
            _=PrivateIconPack.Settings(resources);
        }
        return pack;
    }
    public static void ValidateResourcePe(byte[] data)
    {
        if(data.Length<64||data[0]!='M'||data[1]!='Z')throw new InvalidDataException(UiText.Get("XpThemePack.TheXPResourceIsNotAPE"));
        int pe=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(60,4));
        if(pe<64||pe>data.Length-44||BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pe,4))!=0x4550
            ||BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pe+40,4))!=0)
            throw new InvalidDataException(UiText.Get("XpThemePack.XPPacksSupportResourceOnlyPEFiles"));
    }
    public static void ValidateIcon(byte[] data)
    {
        if(data.Length<22||BinaryPrimitives.ReadUInt16LittleEndian(data)!=0||BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2))!=1)
            throw new InvalidDataException(UiText.Get("XpThemePack.InvalidXPIconGroup"));
        int count=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        if(count<1||count>256||6+16*count>data.Length)throw new InvalidDataException(UiText.Get("XpThemePack.InvalidXPICOTable"));
        for(int i=0;i<count;i++)
        {
            uint length=BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(6+16*i+8));
            uint offset=BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(6+16*i+12));
            if(length==0||offset<6+16*count||offset+(ulong)length>(ulong)data.Length)throw new InvalidDataException(UiText.Get("XpThemePack.InvalidXPICOSize"));
        }
    }
    // DWM and the Themes service must be able to read the style. Keep it in the
    // verified pack directory rather than a transient staging directory.
    public VisualStyleState Style=>new(SafePath.Under(directory,Manifest.Style),Manifest.Color,Manifest.Size);
    internal byte[] GetVerifiedFileBytes(string name)=>files[name];
    internal bool TryGetVerifiedFileBytes(string name, out byte[] bytes)=>files.TryGetValue(name, out bytes!);
    public IEnumerable<Change> Stage()=>files.Select(f=>new Change{Kind=ChangeKind.File,Target="XP/"+f.Key,Content=f.Value,Description=UiText.Get("XpThemePack.PersonalXPResource")+f.Key});
}

[SupportedOSPlatform("windows")]
public static class XpRuntime
{
    // Extracted from the hash-pinned v4.0.0 MSI; generated metadata is checked
    // against the installed DLL, rather than accepting an arbitrary patcher.
    public static void Check(string content)
    {
        if (!ThemePreparation.SecureUxReady(content))
            throw new InvalidOperationException(UiText.Get("XpThemePack.LunaRequiresThePinnedSecureUxTheme40"));
    }

    internal static void VerifyInstalled(string content)
    {
        var pins=JsonFile.Read<Dictionary<string,string>>(SafePath.Under(content,"xp/secureux-reference.json"));
        string system=Environment.GetFolderPath(Environment.SpecialFolder.System);
        foreach(var pin in pins)
        {
            if(pin.Key is not ("SecureUxTheme.dll" or "SecureUxTheme4.dll"))throw new InvalidDataException(UiText.Get("XpThemePack.InvalidSecureUxThemeChecksumReference"));
            string path=Path.Combine(system,pin.Key);
            if(File.Exists(path)&&Hashing.Bytes(File.ReadAllBytes(path))==pin.Value)return;
        }
        throw new InvalidOperationException(UiText.Get("XpThemePack.LunaRequiresThePinnedSecureUxTheme402"));
    }
}

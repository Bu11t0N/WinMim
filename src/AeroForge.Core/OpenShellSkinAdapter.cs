using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AeroForge.Core;

/// <summary>
/// Pure resource-only PE adapter for Open-Shell SKIN text and Win7 Aero glass bitmap resources.
/// Loads source skins strictly as data (LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE)
/// and never executes code.
/// </summary>
public static class OpenShellSkinAdapter
{
    private const uint LoadLibraryAsDataFileAndImage = 0x00000022;
    private const ushort LangEnglishUs = 1033;
    private static readonly IntPtr RtBitmap = new(2);
    private static readonly int[] Win7GlassBitmapIds = [1, 8, 13];

    public static string TransformXpSkinText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string updated = text
            .Replace("\"Segoe UI\"", "\"Tahoma\"", StringComparison.Ordinal)
            .Replace("Main_font=\"Tahoma\",normal,-10", "Main_font=\"Tahoma\",normal,-8", StringComparison.Ordinal)
            .Replace("Main_font=\"Tahoma\",normal,-9", "Main_font=\"Tahoma\",normal,-8", StringComparison.Ordinal)
            .Replace("Submenu_font=\"Tahoma\",normal,-10", "Submenu_font=\"Tahoma\",normal,-8", StringComparison.Ordinal)
            .Replace("Submenu_font=\"Tahoma\",normal,-9", "Submenu_font=\"Tahoma\",normal,-8", StringComparison.Ordinal)
            .Replace("Main_opacity=alpha", "Main_opacity=region", StringComparison.Ordinal)
            // Authentic Windows XP SP3 Luna Start menu body metrics calibrated from live 414 XP vs native SP3 (exact [0,260,385,738) bbox, divider x=190 exact, header 65+2, footer 41px, right step 30px).
            .Replace("Main_text_padding=2,4,34,4,100%", "Main_text_padding=2,4,19,4,100%", StringComparison.Ordinal)
            .Replace("Main2_icon_padding=6,7,6,7,100%", "Main2_icon_padding=10,7,5,7,100%", StringComparison.Ordinal)
            .Replace("Main2_text_padding=2,7,14,7,100%", "Main2_text_padding=2,3,13,3,100%", StringComparison.Ordinal)
            .Replace("Main_padding=4,67,2,43", "Main_padding=4,69,2,41", StringComparison.Ordinal)
            .Replace("Main2_padding=3,67,4,43", "Main2_padding=3,71,4,61", StringComparison.Ordinal)
            .Replace("User_frame_position=10,8", "User_frame_position=7,7", StringComparison.Ordinal)
            .Replace("User_name_position=68,15,-12,55", "User_name_position=65,17,-12,55", StringComparison.Ordinal)
            .Replace("User_font=\"Franklin Gothic Medium\",normal,22", "User_font=\"Franklin Gothic Medium\",normal,18", StringComparison.Ordinal)
            .Replace("User_glow_size=2", "User_glow_size=3", StringComparison.Ordinal)
            .Replace("Submenu_padding=7,2,2,2", "Submenu_padding=6,2,2,2", StringComparison.Ordinal);

        if (updated.Contains("Main_icon_padding=", StringComparison.Ordinal))
        {
            var iconRx = new System.Text.RegularExpressions.Regex(@"Main_icon_padding=[^\r\n]+");
            updated = iconRx.Replace(updated, "Main_icon_padding=4,4,4,4,100%", count: 1);
        }
        else if (updated.Contains("Main_text_padding=2,4,19,4,100%", StringComparison.Ordinal))
        {
            updated = updated.Replace(
                "Main_text_padding=2,4,19,4,100%",
                "Main_text_padding=2,4,19,4,100%\nMain_icon_padding=4,4,4,4,100%",
                StringComparison.Ordinal);
        }

        if (!updated.Contains("Submenu_font=\"Tahoma\",normal,-8\nSubmenu_text_padding=", StringComparison.Ordinal)
            && !updated.Contains("Submenu_font=\"Tahoma\",normal,-8\r\nSubmenu_text_padding=", StringComparison.Ordinal))
        {
            const string submenuFontKey = "Submenu_font=\"Tahoma\",normal,-8";
            int firstIdx = updated.IndexOf(submenuFontKey, StringComparison.Ordinal);
            if (firstIdx >= 0)
            {
                int insertAt = firstIdx + submenuFontKey.Length;
                updated = updated.Insert(insertAt, "\nSubmenu_text_padding=3,2,6,2,100%\nSubmenu_icon_padding=6,3,5,4,100%");
            }
        }
        return updated;
    }

    public static string TransformWin7AeroSkinText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string updated = text
            // Authentic Windows 7 SP1 Aero Start menu (REVIEW-414-Seven-Visual.md: 507x476, top=252, split=310, help y=635, search 21..292 y=686..707, no white spill past x=309, All Programs x=33 row 19px, Back y=659, search header x=18, selected x=25..484 y=299..320).
            .Replace("Main_padding=10,10,3,8", "Main_padding=10,6,1,8", StringComparison.Ordinal)
            .Replace("Main2_text_padding=1,7,8,7,100%", "Main2_text_padding=1,9,8,10,100%", StringComparison.Ordinal)
            .Replace("Shutdown_padding=0,9,0,4,100%", "Shutdown_padding=0,9,0,9,100%", StringComparison.Ordinal)
            .Replace("Search_background_padding=1,-3,1,1", "Search_background_padding=1,-1,0,1", StringComparison.Ordinal)
            .Replace("Programs_indent=-5", "Programs_indent=-2", StringComparison.Ordinal)
            .Replace("Programs_icon_padding=2,2,2,2,100%", "Programs_icon_padding=0,1,2,1,100%", StringComparison.Ordinal)
            .Replace("Programs_button_text_padding=1,5,8,5,100%", "Programs_button_text_padding=1,1,8,1,100%", StringComparison.Ordinal)
            .Replace("Main_search_padding=10,10,10,8", "Main_search_padding=10,25,21,8", StringComparison.Ordinal)
            .Replace("Main_search_indent=16", "Main_search_indent=15", StringComparison.Ordinal)
            .Replace("List_separator_text_padding=3,0,0,0,100%", "List_separator_text_padding=-9,1,0,1,100%", StringComparison.Ordinal);
        var searchPadRx = new System.Text.RegularExpressions.Regex(@"Search_padding=\d+,\d+,\d+,\d+[^\r\n]*");
        updated = searchPadRx.Replace(updated, "Search_padding=12,16,26,13,100%,100%,100%,100%");
        // Pull right-column items (Help y=639 -> 635) up 4px without altering Main_padding (y=252, h=476).
        var main2PadRx = new System.Text.RegularExpressions.Regex(@"Main2_padding=(\d+),(\d+),(\d+),(\d+)");
        updated = main2PadRx.Replace(updated, m =>
        {
            int left = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            int top = Math.Max(0, int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) - 4);
            int right = int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            int bottom = int.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
            return $"Main2_padding={left},{top},{right},{bottom}";
        }, count: 1);
        const string sepColor = "List_separator_text_color=#003399,#003399";
        if (updated.Contains(sepColor, StringComparison.Ordinal)
            && !updated.Contains("List_separator_arrow_color=", StringComparison.Ordinal))
        {
            updated = updated.Replace(
                sepColor,
                sepColor + "\nList_separator_arrow_color=#FFFFFF,#FFFFFF\nList_separator_split_arrow_color=#FFFFFF,#FFFFFF",
                StringComparison.Ordinal);
        }
        return updated;
    }

    /// <summary>
    /// Scales translucent interior Aero glass alpha pixels in a 32-bpp uncompressed RT_BITMAP DIB
    /// (leaving opaque white pane pixels A=255 and the 2px outer Aero rim untouched).
    /// </summary>
    public static byte[] ScaleWin7GlassBitmapAlpha(byte[] dibBytes)
    {
        ArgumentNullException.ThrowIfNull(dibBytes);
        if (dibBytes.Length < 40)
            return (byte[])dibBytes.Clone();
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.AsSpan(0, 4));
        int width = BinaryPrimitives.ReadInt32LittleEndian(dibBytes.AsSpan(4, 4));
        int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(dibBytes.AsSpan(8, 4));
        int height = Math.Abs(rawHeight);
        ushort planes = BinaryPrimitives.ReadUInt16LittleEndian(dibBytes.AsSpan(12, 2));
        ushort bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dibBytes.AsSpan(14, 2));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dibBytes.AsSpan(16, 4));
        if (headerSize < 40 || planes != 1 || bitCount != 32 || compression != 0 || width <= 4 || height <= 4)
            return (byte[])dibBytes.Clone();
        long pixelOffset = headerSize;
        long expectedBytes = pixelOffset + (long)width * height * 4L;
        if (expectedBytes > dibBytes.Length)
            return (byte[])dibBytes.Clone();

        byte[] copy = (byte[])dibBytes.Clone();
        for (int y = 2; y < height - 2; y++)
        {
            double tFromTop = rawHeight > 0 ? (double)(height - 1 - y) / (height - 1) : (double)y / (height - 1);
            int rowStart = (int)pixelOffset + y * width * 4;
            for (int x = 2; x < width - 2; x++)
            {
                int pxIdx = rowStart + x * 4;
                byte a = copy[pxIdx + 3];
                if (a > 0 && a < 250)
                {
                    // Darken and de-cyan interior glass pixels (BGRA) for smoky neutral slate Win7 SP1 Aero right column,
                    // with subtle brightening toward Shutdown at the bottom (tFromTop > 0.75).
                    int nb = copy[pxIdx + 0] * 22 / 100 + 20;
                    int ng = copy[pxIdx + 1] * 24 / 100 + 22;
                    int nr = copy[pxIdx + 2] * 36 / 100 + 26;
                    int na = Math.Clamp(a * 54 / 100, 1, 249);
                    if (tFromTop > 0.75)
                    {
                        double s = (tFromTop - 0.75) / 0.25;
                        nb += (int)(52 * s);
                        ng += (int)(40 * s);
                        nr += (int)(26 * s);
                    }
                    copy[pxIdx + 0] = (byte)Math.Clamp(nb, 0, 255);
                    copy[pxIdx + 1] = (byte)Math.Clamp(ng, 0, 255);
                    copy[pxIdx + 2] = (byte)Math.Clamp(nr, 0, 255);
                    copy[pxIdx + 3] = (byte)na;
                }
            }
        }
        return copy;
    }

    [SupportedOSPlatform("windows")]
    public static byte[] AdaptXpSkinBytes(byte[] sourcePeBytes) =>
        AdaptSkinResources(sourcePeBytes, [1, 2, 3], TransformXpSkinText, bitmapIds: null);

    [SupportedOSPlatform("windows")]
    public static byte[] AdaptWin7AeroSkinBytes(byte[] sourcePeBytes) =>
        AdaptSkinResources(sourcePeBytes, [1], TransformWin7AeroSkinText, bitmapIds: Win7GlassBitmapIds);

    [SupportedOSPlatform("windows")]
    public static byte[]? TryAdaptInstalledWin7AeroSkin(string? openShellSkinsDir = null)
    {
        try
        {
            string dir = openShellSkinsDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Open-Shell", "Skins");
            string source = Path.Combine(dir, "Windows Aero.skin7");
            if (!File.Exists(source))
                return null;
            return AdaptWin7AeroSkinBytes(File.ReadAllBytes(source));
        }
        catch (Exception ex)
        {
            WinMimLog.Warn("OpenShellSkinAdapter", "Could not adapt installed Windows Aero.skin7; falling back to stock skin.", ex);
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] AdaptSkinResources(byte[] sourcePeBytes, int[] resourceIds, Func<string, string> transform, int[]? bitmapIds)
    {
        ArgumentNullException.ThrowIfNull(sourcePeBytes);
        XpThemePack.ValidateResourcePe(sourcePeBytes);

        string tempDir = Path.Combine(Path.GetTempPath(), "winmim-skin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string tempPath = Path.Combine(tempDir, "skin.bin");
        try
        {
            File.WriteAllBytes(tempPath, sourcePeBytes);
            var updatedSkins = new Dictionary<int, byte[]>();
            var updatedBitmaps = new Dictionary<int, byte[]>();
            bool anyChanged = false;

            IntPtr module = LoadLibraryExW(tempPath, IntPtr.Zero, LoadLibraryAsDataFileAndImage);
            if (module == IntPtr.Zero)
                throw new InvalidDataException($"LoadLibraryExW failed for SKIN resource PE (err={Marshal.GetLastWin32Error()}).");
            try
            {
                foreach (int id in resourceIds)
                {
                    IntPtr res = FindResourceW(module, new IntPtr(id), "SKIN");
                    if (res == IntPtr.Zero)
                        throw new InvalidDataException($"SKIN resource #{id} was not found (err={Marshal.GetLastWin32Error()}).");
                    uint size = SizeofResource(module, res);
                    IntPtr loaded = LoadResource(module, res);
                    IntPtr ptr = loaded != IntPtr.Zero ? LockResource(loaded) : IntPtr.Zero;
                    if (ptr == IntPtr.Zero || size == 0 || size > 4 * 1024 * 1024)
                        throw new InvalidDataException($"SKIN resource #{id} could not be read (size={size}).");
                    byte[] raw = new byte[size];
                    Marshal.Copy(ptr, raw, 0, raw.Length);
                    string originalText = Encoding.UTF8.GetString(raw);
                    string patchedText = transform(originalText);
                    if (!string.Equals(originalText, patchedText, StringComparison.Ordinal))
                        anyChanged = true;
                    updatedSkins[id] = Encoding.UTF8.GetBytes(patchedText);
                }

                if (bitmapIds is not null)
                {
                    foreach (int bmpId in bitmapIds)
                    {
                        IntPtr res = FindResourceIntW(module, new IntPtr(bmpId), RtBitmap);
                        if (res == IntPtr.Zero)
                            continue;
                        uint size = SizeofResource(module, res);
                        IntPtr loaded = LoadResource(module, res);
                        IntPtr ptr = loaded != IntPtr.Zero ? LockResource(loaded) : IntPtr.Zero;
                        if (ptr == IntPtr.Zero || size < 40 || size > 8 * 1024 * 1024)
                            continue;
                        byte[] raw = new byte[size];
                        Marshal.Copy(ptr, raw, 0, raw.Length);
                        byte[] patched = ScaleWin7GlassBitmapAlpha(raw);
                        if (!raw.AsSpan().SequenceEqual(patched))
                        {
                            updatedBitmaps[bmpId] = patched;
                            anyChanged = true;
                        }
                    }
                }
            }
            finally
            {
                FreeLibrary(module);
            }

            if (!anyChanged)
                return (byte[])sourcePeBytes.Clone();

            IntPtr update = BeginUpdateResourceW(tempPath, false);
            if (update == IntPtr.Zero)
                throw new InvalidDataException($"BeginUpdateResourceW failed (err={Marshal.GetLastWin32Error()}).");
            bool committed = false;
            try
            {
                foreach (var (id, data) in updatedSkins)
                {
                    if (!UpdateResourceW(update, "SKIN", new IntPtr(id), LangEnglishUs, data, (uint)data.Length))
                        throw new InvalidDataException($"UpdateResourceW failed for SKIN #{id} (err={Marshal.GetLastWin32Error()}).");
                }
                foreach (var (bmpId, data) in updatedBitmaps)
                {
                    if (!UpdateResourceIntW(update, RtBitmap, new IntPtr(bmpId), LangEnglishUs, data, (uint)data.Length))
                        throw new InvalidDataException($"UpdateResourceW failed for RT_BITMAP #{bmpId} (err={Marshal.GetLastWin32Error()}).");
                }
                committed = EndUpdateResourceW(update, false);
                if (!committed)
                    throw new InvalidDataException($"EndUpdateResourceW failed (err={Marshal.GetLastWin32Error()}).");
            }
            finally
            {
                if (!committed)
                    EndUpdateResourceW(update, true);
            }

            byte[] result = File.ReadAllBytes(tempPath);
            XpThemePack.ValidateResourcePe(result);
            return result;
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindResourceW(IntPtr hModule, IntPtr lpName, string lpType);

    [DllImport("kernel32.dll", EntryPoint = "FindResourceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindResourceIntW(IntPtr hModule, IntPtr lpName, IntPtr lpType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr hModule, IntPtr hResInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr hModule, IntPtr hResInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LockResource(IntPtr hResData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr hLibModule);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr BeginUpdateResourceW(string pFileName, [MarshalAs(UnmanagedType.Bool)] bool bDeleteExistingResources);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateResourceW(IntPtr hUpdate, string lpType, IntPtr lpName, ushort wLanguage, byte[] lpData, uint cb);

    [DllImport("kernel32.dll", EntryPoint = "UpdateResourceW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateResourceIntW(IntPtr hUpdate, IntPtr lpType, IntPtr lpName, ushort wLanguage, byte[] lpData, uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndUpdateResourceW(IntPtr hUpdate, [MarshalAs(UnmanagedType.Bool)] bool fDiscard);
}

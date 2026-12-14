using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows.Forms;
using AeroForge.Core;

namespace AeroForge.App;

[SupportedOSPlatform("windows")]
internal sealed class XpDisplayPropertiesForm : Form
{
    private readonly bool russian;
    private readonly TabControl tabs;
    private readonly ComboBox themeCombo;
    private readonly ComboBox schemeCombo;
    private readonly Panel themePreview;
    private readonly Panel appearancePreview;
    private readonly TrackBar resTrack;
    private readonly Label resLabel;
    private readonly ComboBox colorCombo;
    private readonly Label displayAdapterLabel;
    private readonly List<(int W, int H)> resolutions = [];
    private int selectedSchemeIndex; // 0 = Blue, 1 = Olive, 2 = Silver
    private bool dirty;

    public XpDisplayPropertiesForm(int initialTab = 0)
    {
        russian = !UiText.Language.Equals("en", StringComparison.OrdinalIgnoreCase);

        Text = russian ? "Свойства: Экран" : "Display Properties";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Tahoma", 8.25f, FontStyle.Regular);
        ClientSize = new Size(404, 444);

        selectedSchemeIndex = DetectActiveSchemeIndex();
        LoadResolutions();

        tabs = new TabControl
        {
            Location = new Point(7, 8),
            Size = new Size(390, 396)
        };

        // Tab 1: Themes
        var tabThemes = new TabPage(russian ? "Темы" : "Themes") { UseVisualStyleBackColor = true };
        var lblThemeDesc = new Label
        {
            Location = new Point(12, 10),
            Size = new Size(358, 30),
            Text = russian
                ? "Тема — это фон рабочего стола, набор звуков, значков и других элементов, помогающих настроить внешний вид компьютера одним щелчком."
                : "A theme is a background plus a set of sounds, icons, and other elements to help you personalize your computer with one click."
        };
        var lblTheme = new Label { Location = new Point(12, 46), AutoSize = true, Text = russian ? "Тема:" : "Theme:" };
        themeCombo = new ComboBox
        {
            Location = new Point(12, 63),
            Size = new Size(216, 21),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        themeCombo.Items.AddRange(russian
            ? new object[] { "Windows XP (Синяя)", "Windows XP (Оливковая)", "Windows XP (Серебристая)" }
            : new object[] { "Windows XP (Blue)", "Windows XP (Olive Green)", "Windows XP (Silver)" });
        themeCombo.SelectedIndex = selectedSchemeIndex;

        var btnClassicPers = new Button
        {
            Location = new Point(236, 62),
            Size = new Size(134, 23),
            Text = russian ? "Персонализация..." : "Personalization..."
        };
        btnClassicPers.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:::{ED834ED6-4B5A-4bfe-8F11-A626DCB6A921}") { UseShellExecute = true })?.Dispose(); } catch { }
        };

        var lblSample = new Label { Location = new Point(12, 92), AutoSize = true, Text = russian ? "Образец:" : "Sample:" };
        themePreview = new Panel { Location = new Point(12, 110), Size = new Size(358, 246), BorderStyle = BorderStyle.Fixed3D };
        themePreview.Paint += PaintLunaPreview;

        tabThemes.Controls.AddRange([lblThemeDesc, lblTheme, themeCombo, btnClassicPers, lblSample, themePreview]);

        // Tab 2: Desktop
        var tabDesktop = new TabPage(russian ? "Рабочий стол" : "Desktop") { UseVisualStyleBackColor = true };
        var deskPreview = new Panel { Location = new Point(92, 14), Size = new Size(200, 150) };
        deskPreview.Paint += PaintMonitorGraphic;
        var lblDeskInfo = new Label
        {
            Location = new Point(14, 178),
            Size = new Size(354, 42),
            Text = russian
                ? "Настройте фон рабочего стола и системные значки (Мой компьютер, Мои документы, Сетевое окружение, Корзина)."
                : "Customize your desktop background and classic system desktop icons (My Computer, My Documents, My Network Places, Recycle Bin)."
        };
        var btnDeskIcons = new Button
        {
            Location = new Point(14, 230),
            Size = new Size(195, 24),
            Text = russian ? "Настройка рабочего стола..." : "Customize Desktop..."
        };
        btnDeskIcons.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL desk.cpl,,0") { UseShellExecute = true })?.Dispose(); } catch { }
        };
        var btnWallpaper = new Button
        {
            Location = new Point(218, 230),
            Size = new Size(150, 24),
            Text = russian ? "Фон рабочего стола..." : "Background..."
        };
        btnWallpaper.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:::{ED834ED6-4B5A-4bfe-8F11-A626DCB6A921}") { UseShellExecute = true })?.Dispose(); } catch { }
        };
        tabDesktop.Controls.AddRange([deskPreview, lblDeskInfo, btnDeskIcons, btnWallpaper]);

        // Tab 3: Screen Saver
        var tabSaver = new TabPage(russian ? "Заставка" : "Screen Saver") { UseVisualStyleBackColor = true };
        var saverPreview = new Panel { Location = new Point(92, 14), Size = new Size(200, 150) };
        saverPreview.Paint += PaintMonitorGraphic;
        var btnSaver = new Button
        {
            Location = new Point(14, 184),
            Size = new Size(180, 24),
            Text = russian ? "Настройка заставки..." : "Screen Saver Settings..."
        };
        btnSaver.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("control.exe", "desk.cpl,,1") { UseShellExecute = true })?.Dispose(); } catch { }
        };
        var btnPower = new Button
        {
            Location = new Point(206, 184),
            Size = new Size(162, 24),
            Text = russian ? "Электропитание..." : "Power..."
        };
        btnPower.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("control.exe", "powercfg.cpl") { UseShellExecute = true })?.Dispose(); } catch { }
        };
        tabSaver.Controls.AddRange([saverPreview, btnSaver, btnPower]);

        // Tab 4: Appearance
        var tabAppearance = new TabPage(russian ? "Оформление" : "Appearance") { UseVisualStyleBackColor = true };
        appearancePreview = new Panel { Location = new Point(12, 12), Size = new Size(358, 178), BorderStyle = BorderStyle.Fixed3D };
        appearancePreview.Paint += PaintLunaPreview;
        var lblStyle = new Label { Location = new Point(12, 200), AutoSize = true, Text = russian ? "Окна и кнопки:" : "Windows and buttons:" };
        var styleCombo = new ComboBox { Location = new Point(12, 217), Size = new Size(230, 21), DropDownStyle = ComboBoxStyle.DropDownList };
        styleCombo.Items.Add(russian ? "Стиль Windows XP" : "Windows XP style");
        styleCombo.SelectedIndex = 0;

        var lblScheme = new Label { Location = new Point(12, 246), AutoSize = true, Text = russian ? "Цветовая схема:" : "Color scheme:" };
        schemeCombo = new ComboBox { Location = new Point(12, 263), Size = new Size(230, 21), DropDownStyle = ComboBoxStyle.DropDownList };
        schemeCombo.Items.AddRange(russian
            ? new object[] { "По умолчанию (синяя)", "Оливковая", "Серебристая" }
            : new object[] { "Default (blue)", "Olive Green", "Silver" });
        schemeCombo.SelectedIndex = selectedSchemeIndex;

        var lblFont = new Label { Location = new Point(12, 292), AutoSize = true, Text = russian ? "Размер шрифта:" : "Font size:" };
        var fontCombo = new ComboBox { Location = new Point(12, 309), Size = new Size(230, 21), DropDownStyle = ComboBoxStyle.DropDownList };
        fontCombo.Items.Add(russian ? "Обычный" : "Normal");
        fontCombo.SelectedIndex = 0;

        tabAppearance.Controls.AddRange([appearancePreview, lblStyle, styleCombo, lblScheme, schemeCombo, lblFont, fontCombo]);

        // Tab 5: Settings (replaces Win10 UWP ms-settings:display!)
        var tabSettings = new TabPage(russian ? "Параметры" : "Settings") { UseVisualStyleBackColor = true };
        var settingsMonitor = new Panel { Location = new Point(92, 10), Size = new Size(200, 146) };
        settingsMonitor.Paint += PaintMonitorGraphic;

        var lblDispTitle = new Label { Location = new Point(12, 162), AutoSize = true, Text = russian ? "Дисплей:" : "Display:" };
        displayAdapterLabel = new Label
        {
            Location = new Point(12, 179),
            Size = new Size(358, 18),
            Text = ReadDisplayAdapterName()
        };

        var grpRes = new GroupBox
        {
            Location = new Point(12, 204),
            Size = new Size(176, 86),
            Text = russian ? "Разрешение экрана" : "Screen resolution"
        };
        var lblLess = new Label { Location = new Point(8, 22), AutoSize = true, Text = russian ? "Меньше" : "Less" };
        var lblMore = new Label { Location = new Point(124, 22), AutoSize = true, Text = russian ? "Больше" : "More" };
        resTrack = new TrackBar
        {
            Location = new Point(44, 18),
            Size = new Size(80, 32),
            Minimum = 0,
            Maximum = Math.Max(0, resolutions.Count - 1),
            TickFrequency = 1,
            AutoSize = false
        };
        int currentResIdx = FindCurrentResolutionIndex();
        resTrack.Value = Math.Clamp(currentResIdx, 0, resTrack.Maximum);
        resLabel = new Label
        {
            Location = new Point(8, 56),
            Size = new Size(160, 18),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = FormatResolution(resTrack.Value)
        };
        resTrack.ValueChanged += (_, _) =>
        {
            resLabel.Text = FormatResolution(resTrack.Value);
            dirty = true;
        };
        grpRes.Controls.AddRange([lblLess, lblMore, resTrack, resLabel]);

        var grpColor = new GroupBox
        {
            Location = new Point(196, 204),
            Size = new Size(174, 86),
            Text = russian ? "Качество цветопередачи" : "Color quality"
        };
        colorCombo = new ComboBox
        {
            Location = new Point(10, 22),
            Size = new Size(152, 21),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        colorCombo.Items.Add(russian ? "Самое высокое (32 бита)" : "Highest (32 bit)");
        colorCombo.SelectedIndex = 0;
        var colorBar = new Panel { Location = new Point(10, 50), Size = new Size(152, 22), BorderStyle = BorderStyle.Fixed3D };
        colorBar.Paint += (_, pe) =>
        {
            using var b = new LinearGradientBrush(colorBar.ClientRectangle, Color.Red, Color.Blue, LinearGradientMode.Horizontal);
            b.InterpolationColors = new ColorBlend
            {
                Colors = [Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta],
                Positions = [0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f]
            };
            pe.Graphics.FillRectangle(b, colorBar.ClientRectangle);
        };
        grpColor.Controls.AddRange([colorCombo, colorBar]);

        var btnAdvanced = new Button
        {
            Location = new Point(256, 302),
            Size = new Size(114, 24),
            Text = russian ? "Дополнительно" : "Advanced"
        };
        btnAdvanced.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "display.dll,ShowAdapterSettings 0") { UseShellExecute = true })?.Dispose(); } catch { }
        };

        tabSettings.Controls.AddRange([settingsMonitor, lblDispTitle, displayAdapterLabel, grpRes, grpColor, btnAdvanced]);

        tabs.TabPages.AddRange([tabThemes, tabDesktop, tabSaver, tabAppearance, tabSettings]);
        tabs.SelectedIndex = Math.Clamp(initialTab, 0, tabs.TabPages.Count - 1);

        themeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (selectedSchemeIndex != themeCombo.SelectedIndex)
            {
                selectedSchemeIndex = themeCombo.SelectedIndex;
                schemeCombo.SelectedIndex = selectedSchemeIndex;
                dirty = true;
                themePreview.Invalidate();
                appearancePreview.Invalidate();
            }
        };
        schemeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (selectedSchemeIndex != schemeCombo.SelectedIndex)
            {
                selectedSchemeIndex = schemeCombo.SelectedIndex;
                themeCombo.SelectedIndex = selectedSchemeIndex;
                dirty = true;
                themePreview.Invalidate();
                appearancePreview.Invalidate();
            }
        };

        var btnOk = new Button { Text = "OK", Location = new Point(161, 412), Size = new Size(74, 23) };
        var btnCancel = new Button { Text = russian ? "Отмена" : "Cancel", Location = new Point(241, 412), Size = new Size(74, 23), DialogResult = DialogResult.Cancel };
        var btnApply = new Button { Text = russian ? "Применить" : "Apply", Location = new Point(321, 412), Size = new Size(76, 23) };
        btnOk.Click += async (_, _) => { await ApplyChangesAsync(); Close(); };
        btnApply.Click += async (_, _) => { await ApplyChangesAsync(); };
        btnCancel.Click += (_, _) => Close();

        Controls.AddRange([tabs, btnOk, btnCancel, btnApply]);
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }

    public static void RenderPreview(int tabIndex, string outputPath)
    {
        using var form = new XpDisplayPropertiesForm(tabIndex);
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        bitmap.Save(outputPath, ImageFormat.Png);
    }

    private async Task ApplyChangesAsync()
    {
        if (!dirty) return;
        dirty = false;
        try
        {
            string themeName = selectedSchemeIndex switch
            {
                1 => "Windows XP (Оливковая).theme",
                2 => "Windows XP (Серебристая).theme",
                _ => "Windows XP (Синяя).theme"
            };
            string themePath = Path.Combine(XpThemesCatalog.UserThemesDirectory, themeName);
            if (!File.Exists(themePath))
            {
                string enName = selectedSchemeIndex switch
                {
                    1 => "Windows XP (Olive Green).theme",
                    2 => "Windows XP (Silver).theme",
                    _ => "Windows XP (Blue).theme"
                };
                themePath = Path.Combine(XpThemesCatalog.UserThemesDirectory, enName);
            }
            if (File.Exists(themePath) && selectedSchemeIndex != DetectActiveSchemeIndex())
            {
                Process.Start(new ProcessStartInfo(themePath) { UseShellExecute = true })?.Dispose();
                await Task.Delay(1200);
                await Classic95Setup.SyncActiveXpThemeAsync(MainWindow.FindContent());
            }

            if (resTrack.Value >= 0 && resTrack.Value < resolutions.Count)
            {
                var (w, h) = resolutions[resTrack.Value];
                var bounds = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
                if (w != bounds.Width || h != bounds.Height)
                    ApplyResolution(w, h);
            }
        }
        catch { }
    }

    private void PaintLunaPreview(object? sender, PaintEventArgs e)
    {
        if (sender is not Control panel) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = panel.ClientRectangle;

        // Sky + green hill Bliss miniature
        using (var sky = new LinearGradientBrush(new Rectangle(0, 0, rect.Width, rect.Height * 2 / 3), Color.FromArgb(0x2B, 0x71, 0xD8), Color.FromArgb(0x88, 0xC4, 0xF5), LinearGradientMode.Vertical))
            g.FillRectangle(sky, 0, 0, rect.Width, rect.Height);
        using (var hill = new LinearGradientBrush(new Rectangle(0, rect.Height / 2, rect.Width, rect.Height / 2), Color.FromArgb(0x7E, 0xB8, 0x28), Color.FromArgb(0x3B, 0x73, 0x12), LinearGradientMode.Vertical))
            g.FillEllipse(hill, -60, rect.Height / 2 + 6, rect.Width + 120, rect.Height);

        (Color capTop, Color capBot, Color border, Color btnFace) = selectedSchemeIndex switch
        {
            1 => (Color.FromArgb(0xA7, 0xB8, 0x77), Color.FromArgb(0x79, 0x8F, 0x4E), Color.FromArgb(0x6D, 0x80, 0x44), Color.FromArgb(0xF3, 0xF2, 0xE6)),
            2 => (Color.FromArgb(0xD8, 0xDA, 0xE4), Color.FromArgb(0x9C, 0x9F, 0xB3), Color.FromArgb(0x7C, 0x7E, 0x91), Color.FromArgb(0xF0, 0xF0, 0xF4)),
            _ => (Color.FromArgb(0x2B, 0x85, 0xF5), Color.FromArgb(0x00, 0x54, 0xE3), Color.FromArgb(0x00, 0x3C, 0xA8), Color.FromArgb(0xEC, 0xE9, 0xD8))
        };

        // Sample Active Window
        var win = new Rectangle(24, 34, rect.Width - 64, rect.Height - 72);
        using (var bg = new SolidBrush(btnFace)) g.FillRectangle(bg, win);
        using (var cap = new LinearGradientBrush(new Rectangle(win.X, win.Y, win.Width, 24), capTop, capBot, LinearGradientMode.Vertical))
            g.FillRectangle(cap, win.X, win.Y, win.Width, 24);
        using (var pen = new Pen(border, 2f)) g.DrawRectangle(pen, win);
        using (var f = new Font("Tahoma", 8f, FontStyle.Bold))
        using (var wb = new SolidBrush(selectedSchemeIndex == 2 ? Color.Black : Color.White))
            g.DrawString(russian ? "Активное окно" : "Active Window", f, wb, win.X + 8, win.Y + 5);

        // Red Close button on sample window
        var closeBtn = new Rectangle(win.Right - 20, win.Y + 4, 15, 15);
        using (var cb = new SolidBrush(Color.FromArgb(0xDF, 0x48, 0x2B))) g.FillRectangle(cb, closeBtn);
        using (var cp = new Pen(Color.White, 1.5f))
        {
            g.DrawLine(cp, closeBtn.X + 4, closeBtn.Y + 4, closeBtn.Right - 4, closeBtn.Bottom - 4);
            g.DrawLine(cp, closeBtn.Right - 4, closeBtn.Y + 4, closeBtn.X + 4, closeBtn.Bottom - 4);
        }

        // Inner white client area
        var client = new Rectangle(win.X + 4, win.Y + 28, win.Width - 8, win.Height - 32);
        g.FillRectangle(Brushes.White, client);
        using (var f2 = new Font("Tahoma", 8f))
            g.DrawString(russian ? "Текст окна" : "Window Text", f2, Brushes.Black, client.X + 6, client.Y + 6);
    }

    private static void PaintMonitorGraphic(object? sender, PaintEventArgs e)
    {
        if (sender is not Control panel) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var outer = new Rectangle(26, 6, 148, 110);
        using (var bezel = new SolidBrush(Color.FromArgb(0xD8, 0xD4, 0xC6))) g.FillRectangle(bezel, outer);
        g.DrawRectangle(Pens.Gray, outer);
        var screen = new Rectangle(38, 18, 124, 84);
        using (var sky = new LinearGradientBrush(screen, Color.FromArgb(0x28, 0x6E, 0xD4), Color.FromArgb(0x6D, 0xAA, 0x25), LinearGradientMode.Vertical))
            g.FillRectangle(sky, screen);
        g.DrawRectangle(Pens.DarkSlateGray, screen);
        g.FillRectangle(Brushes.Silver, 84, 116, 32, 14);
        g.FillRectangle(Brushes.Gray, 60, 130, 80, 10);
    }

    private static int DetectActiveSchemeIndex()
    {
        try
        {
            var sbPath = new System.Text.StringBuilder(512);
            var sbColor = new System.Text.StringBuilder(256);
            var sbSize = new System.Text.StringBuilder(256);
            if (GetCurrentThemeName(sbPath, sbPath.Capacity, sbColor, sbColor.Capacity, sbSize, sbSize.Capacity) == 0)
            {
                string s = (sbPath.ToString() + " " + sbColor.ToString()).ToLowerInvariant();
                if (s.Contains("homestead") || s.Contains("olive")) return 1;
                if (s.Contains("metallic") || s.Contains("silver")) return 2;
            }
        }
        catch { }
        return 0;
    }

    private void LoadResolutions()
    {
        var seen = new HashSet<(int, int)>();
        var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        for (int i = 0; EnumDisplaySettingsW(null, i, ref dm); i++)
        {
            if (dm.dmBitsPerPel >= 32 && dm.dmPelsWidth >= 800 && dm.dmPelsHeight >= 600)
                seen.Add((dm.dmPelsWidth, dm.dmPelsHeight));
        }
        resolutions.AddRange(seen.OrderBy(r => r.Item1).ThenBy(r => r.Item2));
        if (resolutions.Count == 0)
        {
            var b = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1024, 768);
            resolutions.Add((b.Width, b.Height));
        }
    }

    private int FindCurrentResolutionIndex()
    {
        var b = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1024, 768);
        int idx = resolutions.FindIndex(r => r.W == b.Width && r.H == b.Height);
        return idx >= 0 ? idx : resolutions.Count - 1;
    }

    private string FormatResolution(int idx)
    {
        if (idx < 0 || idx >= resolutions.Count) return "";
        var (w, h) = resolutions[idx];
        return russian ? $"{w} x {h} точек" : $"{w} by {h} pixels";
    }

    private static string ReadDisplayAdapterName()
    {
        try
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (EnumDisplayDevicesW(null, 0, ref dd, 0) && !string.IsNullOrWhiteSpace(dd.DeviceString))
                return dd.DeviceString;
        }
        catch { }
        return "Standard Display Adapter";
    }

    private static void ApplyResolution(int width, int height)
    {
        var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettingsW(null, -1, ref dm)) return;
        dm.dmPelsWidth = width;
        dm.dmPelsHeight = height;
        dm.dmFields = 0x80000 | 0x100000; // DM_PELSWIDTH | DM_PELSHEIGHT
        ChangeDisplaySettingsW(ref dm, 0);
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentThemeName(System.Text.StringBuilder path, int pathLen, System.Text.StringBuilder color, int colorLen, System.Text.StringBuilder size, int sizeLen);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? deviceName, int modeNum, ref DEVMODE devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsW(ref DEVMODE devMode, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? device, uint devNum, ref DISPLAY_DEVICE displayDevice, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
}

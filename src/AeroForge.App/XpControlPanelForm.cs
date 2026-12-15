using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using AeroForge.Core;
using Microsoft.Win32;

namespace AeroForge.App;

[SupportedOSPlatform("windows")]
internal sealed class XpControlPanelForm : Form
{
    private readonly bool russian;
    private readonly List<Bitmap> ownedBitmaps = [];
    private readonly List<Icon> ownedIcons = [];
    private Bitmap? card1OverhangBitmap;
    private readonly Dictionary<string, int> classicImageMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ImageList classicLargeImages = new() { ImageSize = new Size(32, 32), ColorDepth = ColorDepth.Depth32Bit };
    private readonly ImageList classicSmallImages = new() { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };

    private LunaPalette palette;
    private ViewMode currentMode;
    private string? currentCategoryId;
    private readonly List<(ViewMode Mode, string? CategoryId)> navHistory = [];
    private int navIndex = -1;
    private bool suppressNavRecord;

    private readonly MenuStrip menuBar;
    private readonly ToolStrip standardBar;
    private readonly Panel addressBand;
    private readonly ComboBox addressCombo;
    private readonly Panel searchBarPanel;
    private readonly TextBox searchBox;
    private readonly Panel splitBody;
    private readonly Panel leftPane;
    private readonly Panel contentHost;
    private readonly StatusStrip statusStrip;
    private readonly ToolStripStatusLabel statusLabel;

    private ToolStripButton btnBack = null!;
    private ToolStripButton btnForward = null!;
    private ToolStripButton btnUp = null!;
    private ToolStripButton btnSearch = null!;
    private ToolStripDropDownButton btnViews = null!;

    private bool card1Expanded = true;
    private bool card2Expanded = true;
    private bool card3Expanded = true;
    private string selectedClassicName = "";
    private string selectedClassicDesc = "";
    private string searchFilter = "";

    private ListView? classicListView;
    private View classicListViewMode = View.LargeIcon;

    private readonly IReadOnlyList<CategoryDef> categories;
    private readonly IReadOnlyList<AppletDef> applets;
    private readonly string? xpResourcesDir;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AeroForge", "xp-control-panel.json");

    private enum ViewMode
    {
        CategoryHome,
        CategoryDetail,
        Classic
    }

    private sealed record LunaPalette(
        Color Canvas,
        Color SidebarTop,
        Color SidebarBottom,
        Color SpecialHeaderLeft,
        Color SpecialHeaderRight,
        Color NormalHeaderLeft,
        Color NormalHeaderRight,
        Color NormalHeaderText,
        Color CardBody,
        Color CardBorder,
        Color LinkNormal,
        Color LinkHover,
        Color HeadingText,
        Color ToolbarBg,
        Color ToolbarBorder);

    private sealed record AppletDef(
        string Id,
        string CategoryId,
        string TitleRu,
        string TitleEn,
        string DescRu,
        string DescEn,
        string DllName,
        int ResourceId,
        string CommandFile,
        string CommandArgs,
        string? TaskTextRu = null,
        string? TaskTextEn = null,
        string? CplFallbackPath = null)
    {
        public string Title(bool ru) => ru ? TitleRu : TitleEn;
        public string Desc(bool ru) => ru ? DescRu : DescEn;
        public string TaskText(bool ru) => (ru ? TaskTextRu : TaskTextEn) ?? Title(ru);
    }

    private sealed record CategoryDef(
        string Id,
        string TitleRu,
        string TitleEn,
        string DescRu,
        string DescEn,
        string DllName,
        int ResourceId,
        string? DirectFile = null,
        string? DirectArgs = null)
    {
        public string Title(bool ru) => ru ? TitleRu : TitleEn;
        public string Desc(bool ru) => ru ? DescRu : DescEn;
    }

    private sealed class ViewPreference
    {
        public bool ClassicView { get; set; }
        public string ClassicListMode { get; set; } = "LargeIcon";
    }

    public XpControlPanelForm(bool? forceClassic = null, string? iconDirectoryOverride = null)
    {
        russian = !UiText.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        palette = PaletteForScheme(DetectActiveSchemeIndex());
        xpResourcesDir = ResolveXpResourcesRoot(iconDirectoryOverride);

        categories = BuildCategories();
        applets = BuildApplets();

        var pref = LoadPreference();
        bool startClassic = forceClassic ?? pref.ClassicView;
        if (Enum.TryParse<View>(pref.ClassicListMode, out var parsedView)
            && parsedView is View.LargeIcon or View.SmallIcon or View.List or View.Details)
        {
            classicListViewMode = parsedView;
        }

        Text = russian ? "Панель управления" : "Control Panel";
        Font = new Font("Tahoma", 8.25f, FontStyle.Regular);
        Size = new Size(820, 580);
        MinimumSize = new Size(680, 460);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = palette.ToolbarBg;
        KeyPreview = true;
        DoubleBuffered = true;

        var winIcon = ExtractXpIcon("shell32.dll", 137, 32);
        if (winIcon is not null) Icon = winIcon;

        BuildClassicImageLists();

        // Top menu bar with custom right-side XP 4-color flag box.
        menuBar = BuildMenuBar();

        // Standard Buttons toolbar.
        standardBar = BuildStandardToolbar();

        // Address bar.
        addressBand = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = palette.ToolbarBg, Padding = new Padding(6, 2, 6, 2) };
        addressBand.Paint += (_, e) =>
        {
            using var p = new Pen(palette.ToolbarBorder);
            e.Graphics.DrawLine(p, 0, addressBand.Height - 1, addressBand.Width, addressBand.Height - 1);
            e.Graphics.DrawLine(Pens.White, 0, 0, addressBand.Width, 0);
        };
        addressCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Standard,
            Font = new Font("Tahoma", 8.25f)
        };
        addressCombo.Items.AddRange([
            russian ? "Панель управления" : "Control Panel",
            russian ? "Мой компьютер" : "My Computer",
            russian ? "Рабочий стол" : "Desktop"
        ]);
        addressCombo.SelectedIndex = 0;
        addressCombo.SelectionChangeCommitted += (_, _) => NavigateFromAddressCombo();
        BuildAddressBandLayout();

        // Inline Search / Filter bar (hidden until Search button clicked or Ctrl+F).
        searchBarPanel = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = palette.ToolbarBg, Visible = false, Padding = new Padding(8, 4, 8, 4) };
        searchBarPanel.Paint += (_, e) =>
        {
            using var p = new Pen(palette.ToolbarBorder);
            e.Graphics.DrawLine(p, 0, searchBarPanel.Height - 1, searchBarPanel.Width, searchBarPanel.Height - 1);
        };
        var lblFind = new Label { Text = russian ? "Фильтр:" : "Filter:", AutoSize = true, Location = new Point(8, 7) };
        searchBox = new TextBox { Location = new Point(62, 4), Width = 280, Font = new Font("Tahoma", 8.25f) };
        searchBox.TextChanged += (_, _) =>
        {
            searchFilter = searchBox.Text.Trim();
            RebuildMainContent();
        };
        var btnClearSearch = new Button { Text = russian ? "Сброс" : "Clear", Location = new Point(350, 3), Size = new Size(72, 23), FlatStyle = FlatStyle.System };
        btnClearSearch.Click += (_, _) =>
        {
            searchBox.Text = "";
            searchBarPanel.Visible = false;
            searchFilter = "";
            RebuildMainContent();
        };
        searchBarPanel.Controls.AddRange([lblFind, searchBox, btnClearSearch]);

        // Status strip.
        statusStrip = new StatusStrip { SizingGrip = true, BackColor = palette.ToolbarBg };
        statusLabel = new ToolStripStatusLabel(russian ? "Готово" : "Ready") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        statusStrip.Items.Add(statusLabel);

        // Main body: left task pane + right content host.
        splitBody = new Panel { Dock = DockStyle.Fill, BackColor = palette.Canvas };
        leftPane = new Panel { Dock = DockStyle.Left, Width = 220, AutoScroll = true };
        EnableDoubleBuffering(leftPane);
        leftPane.Paint += PaintLeftSidebarBackground;

        contentHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = palette.Canvas };
        EnableDoubleBuffering(contentHost);
        contentHost.Paint += PaintContentCanvasBackground;

        splitBody.Controls.Add(contentHost);
        splitBody.Controls.Add(leftPane);

        // WinForms docks bottom/top in reverse order of addition relative to Fill.
        Controls.Add(splitBody);
        Controls.Add(searchBarPanel);
        Controls.Add(addressBand);
        Controls.Add(standardBar);
        Controls.Add(menuBar);
        Controls.Add(statusStrip);
        MainMenuStrip = menuBar;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5) { RefreshCurrentView(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.F) { ToggleSearchBar(); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Left && btnBack.Enabled) { GoBack(); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Right && btnForward.Enabled) { GoForward(); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Up) { GoUp(); e.Handled = true; }
        };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        NavigateTo(startClassic ? ViewMode.Classic : ViewMode.CategoryHome, null, recordHistory: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            classicLargeImages.Dispose();
            classicSmallImages.Dispose();
            foreach (var bmp in ownedBitmaps) bmp.Dispose();
            foreach (var ico in ownedIcons) ico.Dispose();
            ownedBitmaps.Clear();
            ownedIcons.Clear();
        }
        base.Dispose(disposing);
    }

    public static void RenderPreview(bool classicView, string outputPath, string? iconDirectoryOverride = null)
    {
        using var form = new XpControlPanelForm(forceClassic: classicView, iconDirectoryOverride: iconDirectoryOverride);
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, -20000);
        form.Show();
        Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        form.Hide();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        bitmap.Save(outputPath, ImageFormat.Png);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (e.Category is UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.General)
        {
            BeginInvoke(() =>
            {
                palette = PaletteForScheme(DetectActiveSchemeIndex());
                ApplyPaletteToChrome();
                RebuildAllViews();
            });
        }
    }

    private void ApplyPaletteToChrome()
    {
        BackColor = palette.ToolbarBg;
        menuBar.BackColor = palette.ToolbarBg;
        standardBar.BackColor = palette.ToolbarBg;
        addressBand.BackColor = palette.ToolbarBg;
        searchBarPanel.BackColor = palette.ToolbarBg;
        statusStrip.BackColor = palette.ToolbarBg;
        splitBody.BackColor = palette.Canvas;
        contentHost.BackColor = currentMode == ViewMode.Classic ? SystemColors.Window : palette.Canvas;
        menuBar.Invalidate();
        addressBand.Invalidate();
        leftPane.Invalidate();
        contentHost.Invalidate();
    }

    private MenuStrip BuildMenuBar()
    {
        var strip = new MenuStrip
        {
            Dock = DockStyle.Top,
            BackColor = palette.ToolbarBg,
            GripStyle = ToolStripGripStyle.Hidden,
            Padding = new Padding(4, 2, 42, 2),
            Renderer = new ClassicFlatRenderer(() => palette)
        };
        strip.Paint += (_, e) =>
        {
            // Bottom hairline divider + right-side 38px Windows XP flag box.
            using var borderPen = new Pen(palette.ToolbarBorder);
            e.Graphics.DrawLine(borderPen, 0, strip.Height - 1, strip.Width, strip.Height - 1);

            int boxW = 38;
            var flagBox = new Rectangle(strip.Width - boxW, 0, boxW, strip.Height - 1);
            e.Graphics.FillRectangle(Brushes.White, flagBox);
            e.Graphics.DrawLine(borderPen, flagBox.Left, 0, flagBox.Left, strip.Height - 1);
            DrawMiniWindowsFlag(e.Graphics, flagBox.Left + 10, (strip.Height - 16) / 2, 16);
        };

        var mFile = new ToolStripMenuItem(russian ? "&Файл" : "&File");
        mFile.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Закрыть" : "&Close", null, (_, _) => Close()));

        var mEdit = new ToolStripMenuItem(russian ? "&Правка" : "&Edit");
        mEdit.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Копировать" : "&Copy", null, (_, _) => CopySelectionToClipboard()));
        mEdit.DropDownItems.Add(new ToolStripMenuItem(russian ? "Выделить &все" : "Select &All", null, (_, _) => SelectAllClassicItems()));

        var mView = new ToolStripMenuItem(russian ? "&Вид" : "&View");
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "Вид по &категориям" : "Cate&gory View", null, (_, _) => SwitchMode(ViewMode.CategoryHome)));
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Классический вид" : "Class&ic View", null, (_, _) => SwitchMode(ViewMode.Classic)));
        mView.DropDownItems.Add(new ToolStripSeparator());
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "Кр&упные значки" : "Lar&ge Icons", null, (_, _) => SetClassicIconMode(View.LargeIcon)));
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Мелкие значки" : "S&mall Icons", null, (_, _) => SetClassicIconMode(View.SmallIcon)));
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Список" : "&List", null, (_, _) => SetClassicIconMode(View.List)));
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Таблица" : "&Details", null, (_, _) => SetClassicIconMode(View.Details)));
        mView.DropDownItems.Add(new ToolStripSeparator());
        mView.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Обновить" : "&Refresh", null, (_, _) => RefreshCurrentView()) { ShortcutKeyDisplayString = "F5" });

        var mFav = new ToolStripMenuItem(russian ? "&Избранное" : "F&avorites");
        mFav.DropDownItems.Add(new ToolStripMenuItem(russian ? "Мой компьютер" : "My Computer", null, (_, _) => LaunchExternal("explorer.exe", "shell:MyComputerFolder")));
        mFav.DropDownItems.Add(new ToolStripMenuItem(russian ? "Мои документы" : "My Documents", null, (_, _) => LaunchExternal("explorer.exe", "shell:Personal")));

        var mTools = new ToolStripMenuItem(russian ? "Сер&вис" : "&Tools");
        mTools.DropDownItems.Add(new ToolStripMenuItem(russian ? "Свойства &папки..." : "Folder &Options...", null, (_, _) => LaunchExternal("rundll32.exe", "shell32.dll,Options_RunDLL 0")));

        var mHelp = new ToolStripMenuItem(russian ? "&Справка" : "&Help");
        mHelp.DropDownItems.Add(new ToolStripMenuItem(russian ? "&Справка и поддержка" : "&Help and Support", null, (_, _) => LaunchExternal("control.exe", "/name Microsoft.Troubleshooting")));
        mHelp.DropDownItems.Add(new ToolStripSeparator());
        mHelp.DropDownItems.Add(new ToolStripMenuItem(russian ? "&О программе Windows" : "&About Windows", null, (_, _) => LaunchExternal("winver.exe", "")));

        strip.Items.AddRange([mFile, mEdit, mView, mFav, mTools, mHelp]);
        return strip;
    }

    private ToolStrip BuildStandardToolbar()
    {
        var bar = new ToolStrip
        {
            Dock = DockStyle.Top,
            BackColor = palette.ToolbarBg,
            GripStyle = ToolStripGripStyle.Hidden,
            ImageScalingSize = new Size(20, 20),
            Padding = new Padding(4, 2, 4, 2),
            Renderer = new ClassicFlatRenderer(() => palette)
        };

        var bmpBack = ExtractXpBitmap("shell32.dll", 255, 20) ?? DrawArrowBitmap(Color.FromArgb(46, 148, 46), left: true);
        var bmpFwd = DrawArrowBitmap(Color.FromArgb(46, 148, 46), left: false);
        var bmpUp = ExtractXpBitmap("imageres.dll", 175, 20) ?? DrawArrowBitmap(Color.FromArgb(46, 148, 46), up: true);
        var bmpSearch = ExtractXpBitmap("shell32.dll", 23, 20);
        var bmpFolders = ExtractXpBitmap("imageres.dll", 185, 20);
        var bmpViews = ExtractXpBitmap("shell32.dll", 160, 20);

        btnBack = new ToolStripButton(russian ? "Назад" : "Back", bmpBack, (_, _) => GoBack())
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            Enabled = false
        };
        btnForward = new ToolStripButton("", bmpFwd, (_, _) => GoForward())
        {
            DisplayStyle = ToolStripItemDisplayStyle.Image,
            ToolTipText = russian ? "Вперед" : "Forward",
            Enabled = false
        };
        btnUp = new ToolStripButton("", bmpUp, (_, _) => GoUp())
        {
            DisplayStyle = ToolStripItemDisplayStyle.Image,
            ToolTipText = russian ? "Вверх" : "Up"
        };
        btnSearch = new ToolStripButton(russian ? "Поиск" : "Search", bmpSearch, (_, _) => ToggleSearchBar())
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        };
        var btnFolders = new ToolStripButton(russian ? "Папки" : "Folders", bmpFolders, (_, _) => LaunchExternal("explorer.exe", "shell:MyComputerFolder"))
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText
        };
        btnViews = new ToolStripDropDownButton("", bmpViews)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Image,
            ToolTipText = russian ? "Вид" : "Views"
        };
        btnViews.DropDownItems.Add(new ToolStripMenuItem(russian ? "По категориям" : "Category", null, (_, _) => SwitchMode(ViewMode.CategoryHome)));
        btnViews.DropDownItems.Add(new ToolStripMenuItem(russian ? "Классический (крупные значки)" : "Large Icons", null, (_, _) => SetClassicIconMode(View.LargeIcon)));
        btnViews.DropDownItems.Add(new ToolStripMenuItem(russian ? "Мелкие значки" : "Small Icons", null, (_, _) => SetClassicIconMode(View.SmallIcon)));
        btnViews.DropDownItems.Add(new ToolStripMenuItem(russian ? "Список" : "List", null, (_, _) => SetClassicIconMode(View.List)));
        btnViews.DropDownItems.Add(new ToolStripMenuItem(russian ? "Таблица" : "Details", null, (_, _) => SetClassicIconMode(View.Details)));

        bar.Items.AddRange([
            btnBack, btnForward, btnUp,
            new ToolStripSeparator(),
            btnSearch, btnFolders,
            new ToolStripSeparator(),
            btnViews
        ]);
        return bar;
    }

    private void BuildAddressBandLayout()
    {
        var lblAddress = new Label
        {
            Text = russian ? "Адрес" : "Address",
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 88, 80),
            Location = new Point(6, 5)
        };
        var iconBox = new PictureBox
        {
            Size = new Size(16, 16),
            Location = new Point(52, 4),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = ExtractXpBitmap("shell32.dll", 137, 16)
        };
        addressCombo.Location = new Point(72, 2);
        addressCombo.Width = Math.Max(220, addressBand.ClientSize.Width - 166);
        addressCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;

        var bmpGo = ExtractXpBitmap("shell32.dll", 290, 16) ?? DrawArrowBitmap(Color.FromArgb(52, 168, 52), left: false);
        var btnGo = new Button
        {
            Text = russian ? "Переход" : "Go",
            Image = bmpGo,
            TextImageRelation = TextImageRelation.ImageBeforeText,
            FlatStyle = FlatStyle.Flat,
            BackColor = palette.ToolbarBg,
            Size = new Size(84, 21),
            Location = new Point(addressBand.ClientSize.Width - 90, 2),
            Anchor = AnchorStyles.Right | AnchorStyles.Top
        };
        btnGo.FlatAppearance.BorderColor = palette.ToolbarBorder;
        btnGo.Click += (_, _) => NavigateFromAddressCombo();

        addressBand.Controls.AddRange([lblAddress, iconBox, addressCombo, btnGo]);
    }

    private void NavigateFromAddressCombo()
    {
        int idx = addressCombo.SelectedIndex;
        if (idx == 1) LaunchExternal("explorer.exe", "shell:MyComputerFolder");
        else if (idx == 2) LaunchExternal("explorer.exe", "shell:Desktop");
        else NavigateTo(currentMode == ViewMode.Classic ? ViewMode.Classic : ViewMode.CategoryHome, null, recordHistory: true);
    }

    private void NavigateTo(ViewMode mode, string? categoryId, bool recordHistory)
    {
        currentMode = mode;
        currentCategoryId = mode == ViewMode.CategoryDetail ? categoryId : null;

        if (recordHistory && !suppressNavRecord)
        {
            if (navIndex >= 0 && navIndex < navHistory.Count - 1)
                navHistory.RemoveRange(navIndex + 1, navHistory.Count - 1 - navIndex);
            var target = (currentMode, currentCategoryId);
            if (navHistory.Count == 0 || navHistory[^1] != target)
            {
                navHistory.Add(target);
                navIndex = navHistory.Count - 1;
            }
        }

        btnBack.Enabled = navIndex > 0;
        btnForward.Enabled = navIndex >= 0 && navIndex < navHistory.Count - 1;

        var activeCat = currentCategoryId is null ? null : categories.FirstOrDefault(c => c.Id == currentCategoryId);
        Text = activeCat is not null
            ? activeCat.Title(russian)
            : (russian ? "Панель управления" : "Control Panel");
        addressCombo.Items[0] = activeCat is not null
            ? (russian ? "Панель управления \\ " : "Control Panel \\ ") + activeCat.Title(russian)
            : (russian ? "Панель управления" : "Control Panel");
        addressCombo.SelectedIndex = 0;

        RebuildAllViews();
    }

    private void GoBack()
    {
        if (navIndex <= 0) return;
        navIndex--;
        var step = navHistory[navIndex];
        suppressNavRecord = true;
        try { NavigateTo(step.Mode, step.CategoryId, recordHistory: false); }
        finally { suppressNavRecord = false; }
    }

    private void GoForward()
    {
        if (navIndex < 0 || navIndex >= navHistory.Count - 1) return;
        navIndex++;
        var step = navHistory[navIndex];
        suppressNavRecord = true;
        try { NavigateTo(step.Mode, step.CategoryId, recordHistory: false); }
        finally { suppressNavRecord = false; }
    }

    private void GoUp()
    {
        if (currentMode == ViewMode.CategoryDetail)
            NavigateTo(ViewMode.CategoryHome, null, recordHistory: true);
        else
            LaunchExternal("explorer.exe", "shell:MyComputerFolder");
    }

    private void SwitchMode(ViewMode mode)
    {
        if (mode == ViewMode.Classic)
        {
            SavePreference(true, classicListViewMode.ToString());
            NavigateTo(ViewMode.Classic, null, recordHistory: true);
        }
        else
        {
            SavePreference(false, classicListViewMode.ToString());
            NavigateTo(ViewMode.CategoryHome, null, recordHistory: true);
        }
    }

    private void SetClassicIconMode(View view)
    {
        classicListViewMode = view;
        SavePreference(true, view.ToString());
        if (currentMode != ViewMode.Classic)
            NavigateTo(ViewMode.Classic, null, recordHistory: true);
        else if (classicListView is not null)
            classicListView.View = view;
    }

    private void RefreshCurrentView() => RebuildAllViews();

    private void ToggleSearchBar()
    {
        searchBarPanel.Visible = !searchBarPanel.Visible;
        if (searchBarPanel.Visible) searchBox.Focus();
        else if (!string.IsNullOrEmpty(searchFilter))
        {
            searchBox.Text = "";
            searchFilter = "";
            RebuildMainContent();
        }
    }

    private void RebuildAllViews()
    {
        RebuildLeftPane();
        RebuildMainContent();
    }

    private void RebuildLeftPane()
    {
        leftPane.SuspendLayout();
        leftPane.Controls.Clear();

        int y = 14;
        var card1Items = new List<(string Text, Bitmap? Icon, Action Click)>();
        if (currentMode == ViewMode.Classic)
        {
            card1Items.Add((
                russian ? "Переключение к виду по категориям" : "Switch to Category View",
                ExtractXpBitmap("shell32.dll", 35, 16),
                () => SwitchMode(ViewMode.CategoryHome)));
        }
        else
        {
            card1Items.Add((
                russian ? "Переключение к классическому виду" : "Switch to Classic View",
                ExtractXpBitmap("shell32.dll", 35, 16),
                () => SwitchMode(ViewMode.Classic)));
            if (currentMode == ViewMode.CategoryDetail)
            {
                card1Items.Add((
                    russian ? "Назад к панели управления" : "Back to Control Panel",
                    ExtractXpBitmap("shell32.dll", 255, 16),
                    () => NavigateTo(ViewMode.CategoryHome, null, recordHistory: true)));
            }
        }
        card1OverhangBitmap = ExtractXpBitmap("shell32.dll", 137, 28);
        y = AddTaskCard(
            leftPane,
            y,
            russian ? "Панель управления" : "Control Panel",
            special: true,
            overhangingIcon: card1OverhangBitmap,
            expanded: card1Expanded,
            toggleExpanded: () => { card1Expanded = !card1Expanded; RebuildLeftPane(); },
            links: card1Items);

        var card2Items = new List<(string Text, Bitmap? Icon, Action Click)>
        {
            (russian ? "Обновление Windows" : "Windows Update", ExtractXpBitmap("imageres.dll", 87, 16), () => LaunchExternal("explorer.exe", "ms-settings:windowsupdate")),
            (russian ? "Справка и поддержка" : "Help and Support", ExtractXpBitmap("shell32.dll", 24, 16), () => LaunchExternal("control.exe", "/name Microsoft.Troubleshooting")),
            (russian ? "Штатная панель Windows" : "Windows Control Panel", ExtractXpBitmap("shell32.dll", 137, 16), () => LaunchExternal("explorer.exe", @"shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}\0"))
        };
        y = AddTaskCard(
            leftPane,
            y + 12,
            russian ? "См. также" : "See Also",
            special: false,
            overhangingIcon: null,
            expanded: card2Expanded,
            toggleExpanded: () => { card2Expanded = !card2Expanded; RebuildLeftPane(); },
            links: card2Items);

        if (currentMode == ViewMode.Classic)
        {
            string detailsText = string.IsNullOrEmpty(selectedClassicName)
                ? (russian ? "Выберите элемент для просмотра описания." : "Select an item to view its description.")
                : $"{selectedClassicName}\n\n{selectedClassicDesc}";
            AddDetailsCard(
                leftPane,
                y + 12,
                russian ? "Подробно" : "Details",
                detailsText,
                card3Expanded,
                () => { card3Expanded = !card3Expanded; RebuildLeftPane(); });
        }

        leftPane.ResumeLayout();
        leftPane.Invalidate();
    }

    private int AddTaskCard(
        Panel parent,
        int top,
        string title,
        bool special,
        Bitmap? overhangingIcon,
        bool expanded,
        Action toggleExpanded,
        List<(string Text, Bitmap? Icon, Action Click)> links)
    {
        int x = 12;
        int w = 196;
        int headerOffset = overhangingIcon is not null ? 8 : 0;
        int headerH = 24;

        var header = new Panel
        {
            Location = new Point(x, top + headerOffset),
            Size = new Size(w, headerH),
            Cursor = Cursors.Hand
        };
        header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, header.Width - 1, header.Height);
            using var path = RoundedTopRect(rect, 5);
            var leftC = special ? palette.SpecialHeaderLeft : palette.NormalHeaderLeft;
            var rightC = special ? palette.SpecialHeaderRight : palette.NormalHeaderRight;
            using (var brush = new LinearGradientBrush(new Rectangle(0, 0, header.Width, header.Height), leftC, rightC, LinearGradientMode.Horizontal))
                g.FillPath(brush, path);

            if (overhangingIcon is not null)
                g.DrawImage(overhangingIcon, new Rectangle(4, -headerOffset, 28, 28));

            int textX = overhangingIcon is not null ? 36 : 10;
            Color textColor = special ? Color.White : palette.NormalHeaderText;
            using (var f = new Font("Tahoma", 8.25f, FontStyle.Bold))
            using (var tb = new SolidBrush(textColor))
                g.DrawString(title, f, tb, new RectangleF(textX, 5, header.Width - textX - 24, 16));

            DrawChevronCircle(g, header.Width - 20, 4, expanded, special);
        };
        header.Click += (_, _) => toggleExpanded();
        parent.Controls.Add(header);

        if (!expanded) return top + headerOffset + headerH;

        int linkY = 10;
        int bodyHeight = 10;
        var body = new Panel
        {
            Location = new Point(x, top + headerOffset + headerH),
            Width = w,
            BackColor = palette.CardBody
        };

        foreach (var (text, icon, click) in links)
        {
            if (icon is not null)
            {
                var pIcon = new PictureBox
                {
                    Location = new Point(10, linkY),
                    Size = new Size(16, 16),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    Image = icon,
                    Cursor = Cursors.Hand
                };
                pIcon.Click += (_, _) => click();
                body.Controls.Add(pIcon);
            }
            var lnk = new Label
            {
                Location = new Point(31, linkY),
                MaximumSize = new Size(w - 38, 0),
                AutoSize = true,
                Text = text,
                ForeColor = palette.LinkNormal,
                Cursor = Cursors.Hand,
                Font = new Font("Tahoma", 8f, FontStyle.Regular)
            };
            lnk.MouseEnter += (_, _) => { lnk.ForeColor = palette.LinkHover; lnk.Font = new Font("Tahoma", 8f, FontStyle.Underline); };
            lnk.MouseLeave += (_, _) => { lnk.ForeColor = palette.LinkNormal; lnk.Font = new Font("Tahoma", 8f, FontStyle.Regular); };
            lnk.Click += (_, _) => click();
            body.Controls.Add(lnk);
            int rowH = Math.Max(18, lnk.GetPreferredSize(new Size(w - 38, 0)).Height) + 6;
            linkY += rowH;
        }
        bodyHeight = Math.Max(34, linkY + 6);
        body.Height = bodyHeight;
        body.Paint += (_, e) =>
        {
            using var pen = new Pen(palette.CardBorder);
            e.Graphics.DrawLine(pen, 0, 0, 0, body.Height - 1);
            e.Graphics.DrawLine(pen, body.Width - 1, 0, body.Width - 1, body.Height - 1);
            e.Graphics.DrawLine(pen, 0, body.Height - 1, body.Width - 1, body.Height - 1);
        };

        parent.Controls.Add(body);
        return body.Bottom;
    }

    private void AddDetailsCard(Panel parent, int top, string title, string text, bool expanded, Action toggleExpanded)
    {
        int x = 12;
        int w = 196;
        int headerH = 24;

        var header = new Panel { Location = new Point(x, top), Size = new Size(w, headerH), Cursor = Cursors.Hand };
        header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedTopRect(new Rectangle(0, 0, header.Width - 1, header.Height), 5);
            using (var brush = new LinearGradientBrush(new Rectangle(0, 0, header.Width, header.Height), palette.NormalHeaderLeft, palette.NormalHeaderRight, LinearGradientMode.Horizontal))
                g.FillPath(brush, path);
            using (var f = new Font("Tahoma", 8.25f, FontStyle.Bold))
            using (var tb = new SolidBrush(palette.NormalHeaderText))
                g.DrawString(title, f, tb, new RectangleF(10, 5, header.Width - 34, 16));
            DrawChevronCircle(g, header.Width - 20, 4, expanded, false);
        };
        header.Click += (_, _) => toggleExpanded();
        parent.Controls.Add(header);

        if (!expanded) return;

        var lbl = new Label
        {
            Location = new Point(10, 8),
            MaximumSize = new Size(w - 20, 0),
            AutoSize = true,
            Text = text,
            ForeColor = Color.FromArgb(40, 40, 40),
            Font = new Font("Tahoma", 8f)
        };
        int bodyH = Math.Max(48, lbl.GetPreferredSize(new Size(w - 20, 0)).Height + 18);
        var body = new Panel { Location = new Point(x, top + headerH), Size = new Size(w, bodyH), BackColor = palette.CardBody };
        body.Paint += (_, e) =>
        {
            using var pen = new Pen(palette.CardBorder);
            e.Graphics.DrawLine(pen, 0, 0, 0, body.Height - 1);
            e.Graphics.DrawLine(pen, body.Width - 1, 0, body.Width - 1, body.Height - 1);
            e.Graphics.DrawLine(pen, 0, body.Height - 1, body.Width - 1, body.Height - 1);
        };
        body.Controls.Add(lbl);
        parent.Controls.Add(body);
    }

    private void RebuildMainContent()
    {
        contentHost.SuspendLayout();
        contentHost.Controls.Clear();
        classicListView = null;

        if (!string.IsNullOrEmpty(searchFilter))
        {
            contentHost.BackColor = palette.Canvas;
            RenderSearchResults();
        }
        else if (currentMode == ViewMode.Classic)
        {
            contentHost.BackColor = SystemColors.Window;
            RenderClassicListView();
        }
        else if (currentMode == ViewMode.CategoryDetail && currentCategoryId is not null)
        {
            contentHost.BackColor = palette.Canvas;
            RenderCategoryDetail(currentCategoryId);
        }
        else
        {
            contentHost.BackColor = palette.Canvas;
            RenderCategoryHome();
        }

        contentHost.ResumeLayout();
        contentHost.Invalidate();
    }

    private void RenderCategoryHome()
    {
        var heading = new Label
        {
            Location = new Point(26, 18),
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = palette.HeadingText,
            Font = new Font("Tahoma", 17f, FontStyle.Bold),
            Text = russian ? "Выберите категорию" : "Pick a category"
        };
        contentHost.Controls.Add(heading);

        int colWidth = 265;
        int startX = 26;
        int startY = 66;
        int rowHeight = 68;

        for (int i = 0; i < categories.Count; i++)
        {
            int col = i / 5;
            int row = i % 5;
            var cat = categories[i];
            int x = startX + col * colWidth;
            int y = startY + row * rowHeight;

            var tile = CreateCategoryTile(cat, x, y, colWidth - 14);
            contentHost.Controls.Add(tile);
        }

        statusLabel.Text = russian ? "Выберите категорию параметров Windows XP" : "Pick a category to configure Windows";
    }

    private Control CreateCategoryTile(CategoryDef cat, int x, int y, int width)
    {
        var panel = new Panel
        {
            Location = new Point(x, y),
            Size = new Size(width, 58),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand
        };
        var pic = new PictureBox
        {
            Location = new Point(2, 5),
            Size = new Size(48, 48),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
            Image = ExtractXpBitmap(cat.DllName, cat.ResourceId, 48),
            Cursor = Cursors.Hand
        };
        var lbl = new Label
        {
            Location = new Point(58, 12),
            Size = new Size(width - 62, 42),
            BackColor = Color.Transparent,
            ForeColor = Color.White,
            Font = new Font("Tahoma", 8.5f, FontStyle.Bold),
            Text = cat.Title(russian),
            Cursor = Cursors.Hand
        };

        void Enter()
        {
            lbl.Font = new Font("Tahoma", 8.5f, FontStyle.Bold | FontStyle.Underline);
            statusLabel.Text = cat.Desc(russian);
        }
        void Leave()
        {
            lbl.Font = new Font("Tahoma", 8.5f, FontStyle.Bold);
            statusLabel.Text = russian ? "Готово" : "Ready";
        }
        void Activate()
        {
            if (cat.DirectFile is not null)
                LaunchExternal(cat.DirectFile, cat.DirectArgs ?? "");
            else
                NavigateTo(ViewMode.CategoryDetail, cat.Id, recordHistory: true);
        }

        foreach (Control c in new Control[] { panel, pic, lbl })
        {
            c.MouseEnter += (_, _) => Enter();
            c.MouseLeave += (_, _) => Leave();
            c.Click += (_, _) => Activate();
        }
        panel.Controls.AddRange([pic, lbl]);
        return panel;
    }

    private void RenderCategoryDetail(string categoryId)
    {
        var cat = categories.First(c => c.Id == categoryId);
        var items = applets.Where(a => a.CategoryId == categoryId).ToList();

        var catPic = new PictureBox
        {
            Location = new Point(26, 14),
            Size = new Size(48, 48),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
            Image = ExtractXpBitmap(cat.DllName, cat.ResourceId, 48)
        };
        var catHeading = new Label
        {
            Location = new Point(84, 24),
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            BackColor = Color.Transparent,
            ForeColor = palette.HeadingText,
            Font = new Font("Tahoma", 16f, FontStyle.Bold),
            Text = cat.Title(russian)
        };
        contentHost.Controls.AddRange([catPic, catHeading]);

        int y = Math.Max(78, catHeading.Bottom + 16);
        var pickTask = new Label
        {
            Location = new Point(26, y),
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = Color.White,
            Font = new Font("Tahoma", 9.5f, FontStyle.Bold),
            Text = russian ? "Выберите задание..." : "Pick a task..."
        };
        contentHost.Controls.Add(pickTask);
        y += 28;

        var arrowBmp = DrawGreenTaskArrowBitmap();
        foreach (var app in items)
        {
            var bullet = new PictureBox
            {
                Location = new Point(40, y + 1),
                Size = new Size(16, 16),
                Image = arrowBmp,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            var link = new Label
            {
                Location = new Point(62, y + 1),
                AutoSize = true,
                MaximumSize = new Size(500, 0),
                BackColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Tahoma", 8.5f, FontStyle.Regular),
                Text = app.TaskText(russian),
                Cursor = Cursors.Hand
            };
            void Run() => LaunchApplet(app);
            void HoverIn() { link.Font = new Font("Tahoma", 8.5f, FontStyle.Underline); statusLabel.Text = app.Desc(russian); }
            void HoverOut() { link.Font = new Font("Tahoma", 8.5f, FontStyle.Regular); statusLabel.Text = russian ? "Готово" : "Ready"; }
            bullet.Click += (_, _) => Run();
            link.Click += (_, _) => Run();
            bullet.MouseEnter += (_, _) => HoverIn();
            bullet.MouseLeave += (_, _) => HoverOut();
            link.MouseEnter += (_, _) => HoverIn();
            link.MouseLeave += (_, _) => HoverOut();
            contentHost.Controls.AddRange([bullet, link]);
            y += Math.Max(22, link.GetPreferredSize(new Size(500, 0)).Height + 7);
        }

        y += 14;
        var orPick = new Label
        {
            Location = new Point(26, y),
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = Color.White,
            Font = new Font("Tahoma", 9.5f, FontStyle.Bold),
            Text = russian ? "или выберите значок панели управления" : "or pick a Control Panel icon"
        };
        contentHost.Controls.Add(orPick);
        y += 30;

        for (int i = 0; i < items.Count; i++)
        {
            int col = i % 2;
            int row = i / 2;
            var app = items[i];
            int tx = 40 + col * 265;
            int ty = y + row * 48;

            var tile = new Panel
            {
                Location = new Point(tx, ty),
                Size = new Size(252, 42),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            var icon = new PictureBox
            {
                Location = new Point(0, 5),
                Size = new Size(32, 32),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent,
                Image = ExtractXpBitmap(app.DllName, app.ResourceId, 32, app.CplFallbackPath),
                Cursor = Cursors.Hand
            };
            var title = new Label
            {
                Location = new Point(40, 10),
                Size = new Size(206, 28),
                BackColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Tahoma", 8.25f, FontStyle.Regular),
                Text = app.Title(russian),
                Cursor = Cursors.Hand
            };
            void Run() => LaunchApplet(app);
            void HoverIn() { title.Font = new Font("Tahoma", 8.25f, FontStyle.Underline); statusLabel.Text = app.Desc(russian); }
            void HoverOut() { title.Font = new Font("Tahoma", 8.25f, FontStyle.Regular); statusLabel.Text = russian ? "Готово" : "Ready"; }
            foreach (Control c in new Control[] { tile, icon, title })
            {
                c.Click += (_, _) => Run();
                c.MouseEnter += (_, _) => HoverIn();
                c.MouseLeave += (_, _) => HoverOut();
            }
            tile.Controls.AddRange([icon, title]);
            contentHost.Controls.Add(tile);
        }

        statusLabel.Text = cat.Desc(russian);
    }

    private void RenderSearchResults()
    {
        var matches = applets.Where(a =>
            a.Title(true).Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
            || a.Title(false).Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
            || a.Desc(true).Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
            || a.Desc(false).Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
            || a.TaskText(true).Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
            || a.TaskText(false).Contains(searchFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        var heading = new Label
        {
            Location = new Point(26, 18),
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = palette.HeadingText,
            Font = new Font("Tahoma", 15f, FontStyle.Bold),
            Text = russian ? $"Результаты поиска: «{searchFilter}»" : $"Search results for \"{searchFilter}\""
        };
        contentHost.Controls.Add(heading);

        int y = 62;
        if (matches.Count == 0)
        {
            contentHost.Controls.Add(new Label
            {
                Location = new Point(28, y),
                AutoSize = true,
                BackColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Tahoma", 9f),
                Text = russian ? "Ничего не найдено." : "No matching Control Panel items were found."
            });
            statusLabel.Text = russian ? "Найдено элементов: 0" : "0 objects";
            return;
        }

        for (int i = 0; i < matches.Count; i++)
        {
            int col = i % 2;
            int row = i / 2;
            var app = matches[i];
            int tx = 28 + col * 270;
            int ty = y + row * 48;

            var tile = new Panel { Location = new Point(tx, ty), Size = new Size(256, 42), BackColor = Color.Transparent, Cursor = Cursors.Hand };
            var icon = new PictureBox
            {
                Location = new Point(0, 5),
                Size = new Size(32, 32),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent,
                Image = ExtractXpBitmap(app.DllName, app.ResourceId, 32, app.CplFallbackPath),
                Cursor = Cursors.Hand
            };
            var title = new Label
            {
                Location = new Point(40, 10),
                Size = new Size(210, 28),
                BackColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Tahoma", 8.25f, FontStyle.Bold),
                Text = app.Title(russian),
                Cursor = Cursors.Hand
            };
            void Run() => LaunchApplet(app);
            foreach (Control c in new Control[] { tile, icon, title })
            {
                c.Click += (_, _) => Run();
                c.MouseEnter += (_, _) => { title.Font = new Font("Tahoma", 8.25f, FontStyle.Bold | FontStyle.Underline); statusLabel.Text = app.Desc(russian); };
                c.MouseLeave += (_, _) => { title.Font = new Font("Tahoma", 8.25f, FontStyle.Bold); statusLabel.Text = ""; };
            }
            tile.Controls.AddRange([icon, title]);
            contentHost.Controls.Add(tile);
        }
        statusLabel.Text = russian ? $"Найдено элементов: {matches.Count}" : $"{matches.Count} objects";
    }

    private void RenderClassicListView()
    {
        var lv = new ListView
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            View = classicListViewMode,
            LargeImageList = classicLargeImages,
            SmallImageList = classicSmallImages,
            MultiSelect = true,
            HideSelection = false,
            FullRowSelect = true,
            Font = new Font("Tahoma", 8.25f)
        };
        lv.Columns.Add(russian ? "Имя" : "Name", 220);
        lv.Columns.Add(russian ? "Комментарии" : "Comments", 340);

        foreach (var app in applets.OrderBy(a => a.Title(russian), StringComparer.CurrentCultureIgnoreCase))
        {
            string key = KeyFor(app);
            int imgIdx = classicImageMap.GetValueOrDefault(key, 0);
            var item = new ListViewItem(app.Title(russian), imgIdx) { Tag = app };
            item.SubItems.Add(app.Desc(russian));
            lv.Items.Add(item);
        }

        lv.SelectedIndexChanged += (_, _) =>
        {
            if (lv.SelectedItems.Count == 1 && lv.SelectedItems[0].Tag is AppletDef app)
            {
                selectedClassicName = app.Title(russian);
                selectedClassicDesc = app.Desc(russian);
                statusLabel.Text = app.Desc(russian);
                RebuildLeftPane();
            }
            else if (lv.SelectedItems.Count > 1)
            {
                statusLabel.Text = russian
                    ? $"Выбрано элементов: {lv.SelectedItems.Count}"
                    : $"{lv.SelectedItems.Count} objects selected";
            }
        };
        lv.ItemActivate += (_, _) =>
        {
            foreach (ListViewItem item in lv.SelectedItems)
            {
                if (item.Tag is AppletDef app) LaunchApplet(app);
            }
        };

        var ctx = new ContextMenuStrip();
        ctx.Items.Add(russian ? "Открыть" : "Open", null, (_, _) =>
        {
            foreach (ListViewItem item in lv.SelectedItems)
            {
                if (item.Tag is AppletDef app) LaunchApplet(app);
            }
        });
        lv.ContextMenuStrip = ctx;

        classicListView = lv;
        contentHost.Controls.Add(lv);
        statusLabel.Text = russian ? $"Элементов: {lv.Items.Count}" : $"{lv.Items.Count} objects";
    }

    private void CopySelectionToClipboard()
    {
        if (classicListView is not null && classicListView.SelectedItems.Count > 0)
        {
            var names = classicListView.SelectedItems.Cast<ListViewItem>().Select(i => i.Text);
            try { Clipboard.SetText(string.Join(Environment.NewLine, names)); } catch { }
        }
    }

    private void SelectAllClassicItems()
    {
        if (classicListView is null) return;
        foreach (ListViewItem item in classicListView.Items) item.Selected = true;
    }

    private void LaunchApplet(AppletDef app)
    {
        if (app.CommandFile == "self")
        {
            LaunchExternal(Environment.ProcessPath ?? Application.ExecutablePath, app.CommandArgs);
            return;
        }
        LaunchExternal(app.CommandFile, app.CommandArgs);
    }

    private static void LaunchExternal(string file, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(file, arguments) { UseShellExecute = true };
            Process.Start(psi)?.Dispose();
        }
        catch { }
    }

    private void PaintLeftSidebarBackground(object? sender, PaintEventArgs e)
    {
        var r = leftPane.ClientRectangle;
        if (r.Width <= 0 || r.Height <= 0) return;
        using (var brush = new LinearGradientBrush(r, palette.SidebarTop, palette.SidebarBottom, LinearGradientMode.Vertical))
            e.Graphics.FillRectangle(brush, r);
        // Draw the overhanging 8px top sliver of the first card's Control Panel icon seamlessly.
        if (card1OverhangBitmap is not null)
            e.Graphics.DrawImage(card1OverhangBitmap, new Rectangle(16, 14, 28, 28));
    }

    private void PaintContentCanvasBackground(object? sender, PaintEventArgs e)
    {
        if (currentMode == ViewMode.Classic && string.IsNullOrEmpty(searchFilter)) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = contentHost.ClientRectangle;
        using (var bg = new SolidBrush(palette.Canvas))
            g.FillRectangle(bg, rect);

        // Subtle XP bottom-right clipboard/checkmark watermark matching Control Panel XP.
        int size = 210;
        int wx = rect.Width - size - 24;
        int wy = rect.Height - size + 18;
        if (wx > 100 && wy > 80)
        {
            Color wm = Color.FromArgb(26, 255, 255, 255);
            using var pen = new Pen(wm, 7f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var fill = new SolidBrush(Color.FromArgb(14, 255, 255, 255));
            var board = new Rectangle(wx + 24, wy + 22, 130, 155);
            using var path = RoundedRect(board, 14);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            g.DrawRectangle(pen, wx + 66, wy + 12, 46, 20);
            // Checkmark inside board
            g.DrawLines(new Pen(wm, 11f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round },
                [new Point(wx + 52, wy + 100), new Point(wx + 78, wy + 130), new Point(wx + 126, wy + 72)]);
        }
    }

    private void BuildClassicImageLists()
    {
        foreach (var app in applets)
        {
            string key = KeyFor(app);
            if (classicImageMap.ContainsKey(key)) continue;
            var bmp32 = ExtractXpBitmap(app.DllName, app.ResourceId, 32, app.CplFallbackPath) ?? new Bitmap(32, 32);
            var bmp16 = ExtractXpBitmap(app.DllName, app.ResourceId, 16, app.CplFallbackPath) ?? new Bitmap(16, 16);
            int idx = classicLargeImages.Images.Count;
            classicLargeImages.Images.Add(bmp32);
            classicSmallImages.Images.Add(bmp16);
            classicImageMap[key] = idx;
        }
    }

    private static string KeyFor(AppletDef a) => a.Id;

    private static string? ResolveXpResourcesRoot(string? overrideDir)
    {
        if (!string.IsNullOrWhiteSpace(overrideDir) && Directory.Exists(overrideDir))
            return Path.GetFullPath(overrideDir);
        if (XpThemePack.TryReadDefault("")?.IconPackDirectory is string activePackRes && Directory.Exists(activePackRes))
            return activePackRes;
        string stagedRes = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AeroForge", "Classic95", "XP", "Resources");
        if (Directory.Exists(stagedRes)) return stagedRes;
        string progDataRes = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "WinMim", "Packs", "WindowsXP", "Resources");
        if (Directory.Exists(progDataRes)) return progDataRes;
        return null;
    }

    private string? ResolveIconLibraryPath(string dllName, string? cplFallbackPath = null)
    {
        if (dllName.EndsWith(".cpl", StringComparison.OrdinalIgnoreCase))
        {
            string sysCpl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), dllName);
            if (File.Exists(sysCpl)) return sysCpl;
            if (cplFallbackPath is not null && File.Exists(cplFallbackPath)) return cplFallbackPath;
        }
        if (xpResourcesDir is not null)
        {
            string xpLib = Path.Combine(xpResourcesDir, dllName);
            if (File.Exists(xpLib)) return xpLib;
        }
        string sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), dllName);
        if (File.Exists(sys)) return sys;

        return cplFallbackPath is not null && File.Exists(cplFallbackPath) ? cplFallbackPath : null;
    }

    private Icon? ExtractXpIcon(string dllName, int resourceId, int size, string? cplFallback = null)
    {
        string? path = ResolveIconLibraryPath(dllName, cplFallback);
        if (path is null) return null;
        int idx = dllName.EndsWith(".cpl", StringComparison.OrdinalIgnoreCase) ? 0 : -resourceId;
        var ph = new IntPtr[1];
        var id = new uint[1];
        uint n = PrivateExtractIconsW(path, idx, size, size, ph, id, 1, 0);
        if ((n == 0 || ph[0] == IntPtr.Zero) && !path.EndsWith(dllName, StringComparison.OrdinalIgnoreCase))
            return null;
        if (n == 0 || ph[0] == IntPtr.Zero)
        {
            string fallbackSys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), dllName);
            if (File.Exists(fallbackSys) && !string.Equals(path, fallbackSys, StringComparison.OrdinalIgnoreCase))
                n = PrivateExtractIconsW(fallbackSys, idx, size, size, ph, id, 1, 0);
        }
        if (n == 0 || ph[0] == IntPtr.Zero) return null;
        var icon = Icon.FromHandle(ph[0]);
        var cloned = (Icon)icon.Clone();
        DestroyIcon(ph[0]);
        ownedIcons.Add(cloned);
        return cloned;
    }

    private Bitmap? ExtractXpBitmap(string dllName, int resourceId, int size, string? cplFallback = null)
    {
        var icon = ExtractXpIcon(dllName, resourceId, size, cplFallback);
        if (icon is null) return null;
        var bmp = icon.ToBitmap();
        ownedBitmaps.Add(bmp);
        return bmp;
    }

    private Bitmap DrawGreenTaskArrowBitmap()
    {
        var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new Rectangle(1, 1, 13, 13);
            using (var bg = new LinearGradientBrush(box, Color.FromArgb(148, 224, 128), Color.FromArgb(40, 146, 40), LinearGradientMode.Vertical))
                g.FillRectangle(bg, box);
            using (var border = new Pen(Color.FromArgb(24, 98, 24)))
                g.DrawRectangle(border, box);
            using var pen = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 4, 7, 10, 7);
            g.DrawLine(pen, 8, 4, 11, 7);
            g.DrawLine(pen, 8, 10, 11, 7);
        }
        ownedBitmaps.Add(bmp);
        return bmp;
    }

    private Bitmap DrawArrowBitmap(Color color, bool left = false, bool up = false)
    {
        var bmp = new Bitmap(20, 20);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(color);
            using var border = new Pen(Color.FromArgb(30, 80, 30));
            g.FillEllipse(bg, 2, 2, 16, 16);
            g.DrawEllipse(border, 2, 2, 16, 16);
            using var p = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (up)
            {
                g.DrawLine(p, 10, 14, 10, 6);
                g.DrawLine(p, 7, 9, 10, 6);
                g.DrawLine(p, 13, 9, 10, 6);
            }
            else if (left)
            {
                g.DrawLine(p, 14, 10, 6, 10);
                g.DrawLine(p, 9, 7, 6, 10);
                g.DrawLine(p, 9, 13, 6, 10);
            }
            else
            {
                g.DrawLine(p, 6, 10, 14, 10);
                g.DrawLine(p, 11, 7, 14, 10);
                g.DrawLine(p, 11, 13, 14, 10);
            }
        }
        ownedBitmaps.Add(bmp);
        return bmp;
    }

    private static void DrawMiniWindowsFlag(Graphics g, int x, int y, int s)
    {
        int half = s / 2 - 1;
        g.FillRectangle(new SolidBrush(Color.FromArgb(236, 78, 36)), x, y, half, half);
        g.FillRectangle(new SolidBrush(Color.FromArgb(124, 187, 0)), x + half + 2, y, half, half);
        g.FillRectangle(new SolidBrush(Color.FromArgb(0, 164, 239)), x, y + half + 2, half, half);
        g.FillRectangle(new SolidBrush(Color.FromArgb(255, 185, 0)), x + half + 2, y + half + 2, half, half);
    }

    private void DrawChevronCircle(Graphics g, int x, int y, bool expanded, bool special)
    {
        Color bg = special ? Color.FromArgb(30, 82, 184) : Color.White;
        Color border = special ? Color.FromArgb(150, 190, 255) : palette.CardBorder;
        Color arrow = special ? Color.White : palette.NormalHeaderText;
        using (var b = new SolidBrush(bg)) g.FillEllipse(b, x, y, 15, 15);
        using (var p = new Pen(border)) g.DrawEllipse(p, x, y, 15, 15);
        using var ap = new Pen(arrow, 1.5f);
        if (expanded)
        {
            g.DrawLines(ap, [new Point(x + 4, y + 7), new Point(x + 7, y + 4), new Point(x + 11, y + 7)]);
            g.DrawLines(ap, [new Point(x + 4, y + 11), new Point(x + 7, y + 8), new Point(x + 11, y + 11)]);
        }
        else
        {
            g.DrawLines(ap, [new Point(x + 4, y + 4), new Point(x + 7, y + 7), new Point(x + 11, y + 4)]);
            g.DrawLines(ap, [new Point(x + 4, y + 8), new Point(x + 7, y + 11), new Point(x + 11, y + 8)]);
        }
    }

    private static GraphicsPath RoundedTopRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void EnableDoubleBuffering(Control c)
    {
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(c, true, null);
    }

    private static ViewPreference LoadPreference()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<ViewPreference>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch { }
        return new();
    }

    private static void SavePreference(bool classic, string listMode)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new ViewPreference
            {
                ClassicView = classic,
                ClassicListMode = listMode
            }, JsonFile.Options));
        }
        catch { }
    }

    private static int DetectActiveSchemeIndex()
    {
        try
        {
            var sbPath = new StringBuilder(512);
            var sbColor = new StringBuilder(256);
            var sbSize = new StringBuilder(256);
            if (GetCurrentThemeName(sbPath, sbPath.Capacity, sbColor, sbColor.Capacity, sbSize, sbSize.Capacity) == 0)
            {
                string s = (sbPath + " " + sbColor).ToLowerInvariant();
                if (s.Contains("homestead") || s.Contains("olive")) return 1;
                if (s.Contains("metallic") || s.Contains("silver")) return 2;
            }
        }
        catch { }
        return 0;
    }

    private static LunaPalette PaletteForScheme(int scheme) => scheme switch
    {
        // Olive Green (Homestead)
        1 => new(
            Canvas: Color.FromArgb(0x8B, 0xA1, 0x69),
            SidebarTop: Color.FromArgb(0xB6, 0xC7, 0x95),
            SidebarBottom: Color.FromArgb(0x8B, 0xA1, 0x69),
            SpecialHeaderLeft: Color.FromArgb(0x6F, 0x87, 0x48),
            SpecialHeaderRight: Color.FromArgb(0x81, 0x9B, 0x56),
            NormalHeaderLeft: Color.FromArgb(0xFE, 0xFE, 0xF8),
            NormalHeaderRight: Color.FromArgb(0xE0, 0xE7, 0xCC),
            NormalHeaderText: Color.FromArgb(0x56, 0x66, 0x2D),
            CardBody: Color.FromArgb(0xF6, 0xF6, 0xEC),
            CardBorder: Color.FromArgb(0xFF, 0xFF, 0xFF),
            LinkNormal: Color.FromArgb(0x56, 0x66, 0x2D),
            LinkHover: Color.FromArgb(0x72, 0x92, 0x1D),
            HeadingText: Color.FromArgb(0xEF, 0xF5, 0xDF),
            ToolbarBg: Color.FromArgb(0xEC, 0xE9, 0xD8),
            ToolbarBorder: Color.FromArgb(0xD8, 0xD2, 0xBD)),
        // Silver (Metallic)
        2 => new(
            Canvas: Color.FromArgb(0x90, 0x95, 0xAB),
            SidebarTop: Color.FromArgb(0xD3, 0xD5, 0xE1),
            SidebarBottom: Color.FromArgb(0x90, 0x95, 0xAB),
            SpecialHeaderLeft: Color.FromArgb(0x6B, 0x6E, 0x82),
            SpecialHeaderRight: Color.FromArgb(0x87, 0x8A, 0xA0),
            NormalHeaderLeft: Color.FromArgb(0xFF, 0xFF, 0xFF),
            NormalHeaderRight: Color.FromArgb(0xD7, 0xD8, 0xE2),
            NormalHeaderText: Color.FromArgb(0x3F, 0x3D, 0x3D),
            CardBody: Color.FromArgb(0xF0, 0xF1, 0xF5),
            CardBorder: Color.FromArgb(0xFF, 0xFF, 0xFF),
            LinkNormal: Color.FromArgb(0x3F, 0x3D, 0x3D),
            LinkHover: Color.FromArgb(0x1E, 0x52, 0xA8),
            HeadingText: Color.FromArgb(0xFF, 0xFF, 0xFF),
            ToolbarBg: Color.FromArgb(0xEC, 0xE9, 0xD8),
            ToolbarBorder: Color.FromArgb(0xC8, 0xC4, 0xB8)),
        // Blue (NormalColor)
        _ => new(
            Canvas: Color.FromArgb(0x63, 0x75, 0xD6),
            SidebarTop: Color.FromArgb(0x7B, 0xA2, 0xE7),
            SidebarBottom: Color.FromArgb(0x63, 0x75, 0xD6),
            SpecialHeaderLeft: Color.FromArgb(0x21, 0x5D, 0xC6),
            SpecialHeaderRight: Color.FromArgb(0x25, 0x5E, 0xD0),
            NormalHeaderLeft: Color.FromArgb(0xFF, 0xFF, 0xFF),
            NormalHeaderRight: Color.FromArgb(0xC6, 0xD3, 0xF7),
            NormalHeaderText: Color.FromArgb(0x21, 0x5D, 0xC6),
            CardBody: Color.FromArgb(0xD6, 0xDF, 0xF7),
            CardBorder: Color.FromArgb(0xFF, 0xFF, 0xFF),
            LinkNormal: Color.FromArgb(0x21, 0x5D, 0xC6),
            LinkHover: Color.FromArgb(0x42, 0x8E, 0xFF),
            HeadingText: Color.FromArgb(0xD6, 0xE2, 0xFF),
            ToolbarBg: Color.FromArgb(0xEC, 0xE9, 0xD8),
            ToolbarBorder: Color.FromArgb(0xD8, 0xD2, 0xBD))
    };

    private static IReadOnlyList<CategoryDef> BuildCategories() =>
    [
        new("appearance",
            "Оформление и темы", "Appearance and Themes",
            "Изменение темы, фона рабочего стола, заставки, разрешения экрана и параметров панелей.",
            "Change the theme, desktop background, screen saver, screen resolution, and taskbar settings.",
            "imageres.dll", 197),
        new("network",
            "Сеть и подключения к Интернету", "Network and Internet Connections",
            "Настройка подключений к локальной сети и Интернету, брандмауэра и параметров обозревателя.",
            "Connect to the Internet, configure a home network, firewall, and browser options.",
            "shell32.dll", 273),
        new("programs",
            "Установка и удаление программ", "Add or Remove Programs",
            "Установка, изменение и удаление установленных программ и компонентов Windows.",
            "Install or remove programs and Windows components.",
            "shell32.dll", 271, "control.exe", "appwiz.cpl"),
        new("sounds",
            "Звук, речь и аудиоустройства", "Sounds, Speech, and Audio Devices",
            "Настройка громкости, звуковой схемы Windows XP и аудиоустройств.",
            "Change the sound scheme for your computer, or configure speaker and recording settings.",
            "shell32.dll", 277),
        new("performance",
            "Производительность и обслуживание", "Performance and Maintenance",
            "Просмотр сведений о системе, управление электропитанием, администрирование и очистка диска.",
            "Find information about your computer, change power settings, or optimize performance.",
            "shell32.dll", 275),
        new("printers",
            "Принтеры и другое оборудование", "Printers and Other Hardware",
            "Настройка принтеров, сканеров, мыши, клавиатуры, игровых контроллеров и телефонной связи.",
            "Change mouse, keyboard, printers, scanners, cameras, and game controller settings.",
            "shell32.dll", 272),
        new("users",
            "Учетные записи пользователей", "User Accounts",
            "Изменение параметров учетных записей пользователей, паролей и свойств почтовых учетных записей.",
            "Change user account settings, passwords, and login preferences.",
            "shell32.dll", 279),
        new("datetime",
            "Дата, время, язык и региональные стандарты", "Date, Time, Language, and Regional Options",
            "Установка системного времени, часового пояса, форматов чисел, дат и языков ввода.",
            "Change the date, time, time zone, language, and number/date formatting options.",
            "shell32.dll", 276),
        new("accessibility",
            "Специальные возможности", "Accessibility Options",
            "Настройка параметров экрана, клавиатуры и звука для облегчения работы с компьютером.",
            "Adjust your computer settings for vision, hearing, and mobility.",
            "imageres.dll", 86),
        new("security",
            "Центр обеспечения безопасности", "Security Center",
            "Просмотр состояния защиты компьютера, брандмауэра Windows и автоматического обновления.",
            "View your computer's security status and access Windows Firewall and Automatic Updates.",
            "imageres.dll", 78)
    ];

    private static IReadOnlyList<AppletDef> BuildApplets()
    {
        var list = new List<AppletDef>
        {
            // Appearance and Themes
            new("themes", "appearance", "Выбор темы", "Change the theme",
                "Переключение между темами Windows XP (Синяя, Оливковая, Серебристая).",
                "Switch between Windows XP themes (Blue, Olive Green, Silver).",
                "imageres.dll", 197, "self", "--display-properties 0",
                "Изменение темы рабочего стола", "Change the computer's theme"),
            new("desktop-bg", "appearance", "Рабочий стол и экран", "Desktop Background",
                "Настройка фона рабочего стола, значков, оформления и разрешения экрана.",
                "Customize desktop wallpaper, classic desktop icons, appearance, and resolution.",
                "shell32.dll", 250, "self", "--display-properties 1",
                "Изменение фона рабочего стола", "Change the desktop background"),
            new("display", "appearance", "Экран", "Display",
                "Настройка тем, рабочего стола, заставки, оформления и разрешения экрана.",
                "Changes display settings such as background, theme, screen saver, and resolution.",
                "shell32.dll", 250, "self", "--display-properties 4",
                "Изменение разрешения экрана", "Change the screen resolution"),
            new("taskbar", "appearance", "Панель задач и меню «Пуск»", "Taskbar and Start Menu",
                "Настройка внешнего вида и поведения классической панели задач и меню «Пуск».",
                "Customizes the Start Menu and the taskbar, including grouping and notification area.",
                "imageres.dll", 80, "self", "--taskbar-properties",
                "Настройка панели задач и меню «Пуск»", "Customize the taskbar and Start menu"),
            new("folder-options", "appearance", "Свойства папки", "Folder Options",
                "Настройка вида папок, отображения скрытых файлов и расширений.",
                "Customizes the display of files and folders, file associations, and behavior.",
                "shell32.dll", 210, "rundll32.exe", "shell32.dll,Options_RunDLL 0",
                "Настройка параметров отображения папок", "Customize folder view settings"),
            new("fonts", "appearance", "Шрифты", "Fonts",
                "Просмотр, добавление и управление шрифтами, установленными на компьютере.",
                "Displays and manages fonts installed on your computer.",
                "shell32.dll", 326, "explorer.exe", "shell:Fonts",
                "Просмотр и установка шрифтов", "View and manage installed fonts"),

            // Printers and Other Hardware
            new("printers-faxes", "printers", "Принтеры и факсы", "Printers and Faxes",
                "Показывает установленные принтеры и факсы и позволяет добавлять новые.",
                "Shows installed printers and fax printers and helps you add new ones.",
                "shell32.dll", 138, "control.exe", "/name Microsoft.DevicesAndPrinters",
                "Просмотр установленных принтеров и факсов", "View installed printers or fax printers"),
            new("mouse", "printers", "Мышь", "Mouse",
                "Настройка кнопок, указателей, скорости перемещения и колесика мыши.",
                "Customizes your mouse settings, such as button configuration and pointers.",
                "shell32.dll", 15, "control.exe", "main.cpl",
                "Изменение параметров мыши", "Change mouse pointers and button settings"),
            new("keyboard", "printers", "Клавиатура", "Keyboard",
                "Настройка частоты повтора символов и частоты мерцания курсора.",
                "Customizes your keyboard settings, such as cursor blink rate and repeat rate.",
                "shell32.dll", 22, "control.exe", "main.cpl,@1",
                "Настройка параметров клавиатуры", "Change keyboard settings"),
            new("game-controllers", "printers", "Игровые устройства", "Game Controllers",
                "Добавление, удаление и настройка джойстиков и геймпадов.",
                "Adds, removes, and configures game controller hardware such as joysticks.",
                "shell32.dll", 177, "control.exe", "joy.cpl",
                "Настройка игровых контроллеров", "Configure game controllers"),
            new("phone-modem", "printers", "Телефон и модем", "Phone and Modem Options",
                "Настройка правил набора номера и параметров модема.",
                "Configures your telephone dialing rules and modem properties.",
                "shell32.dll", 272, "control.exe", "telephon.cpl",
                "Параметры телефона и модема", "Configure phone and modem options"),

            // Network and Internet
            new("internet-options", "network", "Свойства обозревателя", "Internet Options",
                "Настройка параметров подключения к Интернету, безопасности и прокси-сервера.",
                "Configures your Internet display and connection settings.",
                "shell32.dll", 18, "control.exe", "inetcpl.cpl",
                "Настройка параметров подключения к Интернету", "Set up or change your Internet connection"),
            new("network-connections", "network", "Сетевые подключения", "Network Connections",
                "Подключение к локальной сети, Wi-Fi и настройка сетевых адаптеров.",
                "Connects to other computers, networks, and the Internet.",
                "shell32.dll", 273, "control.exe", "ncpa.cpl",
                "Просмотр сетевых подключений и адаптеров", "View network connections and adapters"),
            new("network-sharing", "network", "Центр управления сетями", "Network and Sharing Center",
                "Просмотр состояния сети, диагностики подключений и общих ресурсов.",
                "Checks network status, configures sharing, and troubleshoots connections.",
                "shell32.dll", 176, "control.exe", "/name Microsoft.NetworkAndSharingCenter",
                "Создание беспроводной или локальной сети", "Set up a wireless or home network"),

            // Add or Remove Programs
            new("appwiz", "programs", "Установка и удаление программ", "Add or Remove Programs",
                "Установка, удаление, восстановление программ и компонентов Windows.",
                "Installs and removes programs and Windows components.",
                "shell32.dll", 271, "control.exe", "appwiz.cpl",
                "Изменение или удаление программ", "Change or remove programs"),

            // Sounds
            new("sounds-audio", "sounds", "Звуки и аудиоустройства", "Sounds and Audio Devices",
                "Настройка звуковой схемы системы, уровня громкости и устройств воспроизведения.",
                "Changes the sound scheme for your computer, or configures speakers and recording devices.",
                "shell32.dll", 277, "control.exe", "mmsys.cpl",
                "Настройка громкости и звуковой схемы Windows XP", "Adjust the system volume or change the sound scheme"),

            // User Accounts
            new("user-accounts", "users", "Учетные записи пользователей", "User Accounts",
                "Изменение параметров учетных записей, паролей и прав пользователей.",
                "Changes user account settings and passwords for people who share this computer.",
                "shell32.dll", 279, "control.exe", "/name Microsoft.UserAccounts",
                "Изменение параметров учетной записи", "Change an account or password"),
            new("cred-manager", "users", "Диспетчер учетных данных", "Credential Manager",
                "Управление сохраненными сетевыми и веб-паролями Windows.",
                "Manages stored Windows network and web credentials.",
                "shell32.dll", 220, "control.exe", "/name Microsoft.CredentialManager",
                "Управление сохраненными паролями", "Manage saved passwords"),

            // Date, Time, Language
            new("date-time", "datetime", "Дата и время", "Date and Time",
                "Устанавливает системную дату, время и часовой пояс.",
                "Sets the date, time, and time zone for your computer.",
                "shell32.dll", 276, "control.exe", "timedate.cpl",
                "Изменение даты и времени", "Change the date and time"),
            new("regional-language", "datetime", "Язык и региональные стандарты", "Regional and Language Options",
                "Настройка форматов отображения чисел, дат, времени, валюты и раскладок.",
                "Customizes settings for the display of languages, numbers, times, and dates.",
                "shell32.dll", 171, "control.exe", "intl.cpl",
                "Изменение форматов чисел, дат и времени", "Change the format of numbers, dates, and times"),

            // Accessibility
            new("accessibility", "accessibility", "Специальные возможности", "Accessibility Options",
                "Настройка клавиатуры, экрана и звука для облегчения работы с компьютером.",
                "Adjusts your computer settings for vision, hearing, and mobility.",
                "imageres.dll", 86, "control.exe", "/name Microsoft.EaseOfAccessCenter",
                "Настройка специальных возможностей Windows", "Adjust Windows for your vision, hearing, and mobility needs"),

            // Performance and Maintenance
            new("system", "performance", "Система", "System",
                "Просмотр сведений о системе, имени компьютера, диспетчера устройств и быстродействия.",
                "Displays information about your computer and changes hardware, performance, and system settings.",
                "shell32.dll", 16, "control.exe", "sysdm.cpl",
                "Просмотр основных сведений о компьютере", "See basic information about your computer"),
            new("power-options", "performance", "Электропитание", "Power Options",
                "Настройка энергосбережения, спящего режима и времени отключения экрана.",
                "Configures energy-saving settings for your computer.",
                "imageres.dll", 109, "control.exe", "powercfg.cpl",
                "Настройка схем управления питанием", "Adjust power-saving settings"),
            new("admin-tools", "performance", "Администрирование", "Administrative Tools",
                "Средства системного администрирования, службы, просмотр событий и управление дисками.",
                "Configures administrative settings for your computer.",
                "imageres.dll", 114, "control.exe", "admintools",
                "Средства администрирования", "Open Administrative Tools"),
            new("scheduled-tasks", "performance", "Назначенные задания", "Scheduled Tasks",
                "Планирование автоматического запуска программ и задач обслуживания.",
                "Schedules computer tasks to run automatically.",
                "shell32.dll", 275, "control.exe", "schedtasks",
                "Планирование выполнения задач", "Schedule tasks to run automatically"),

            // Security Center
            new("security-center", "security", "Центр обеспечения безопасности", "Security Center",
                "Просмотр текущего состояния безопасности и оповещений компьютера.",
                "Shows current security status and alerts for your computer.",
                "imageres.dll", 78, "control.exe", "/name Microsoft.ActionCenter",
                "Проверка состояния безопасности компьютера", "Check the current security status"),
            new("windows-firewall", "security", "Брандмауэр Windows", "Windows Firewall",
                "Помогает защитить компьютер от несанкционированного сетевого доступа.",
                "Helps protect your computer by preventing unauthorized users from gaining access.",
                "imageres.dll", 106, "control.exe", "firewall.cpl",
                "Настройка брандмауэра Windows", "Configure Windows Firewall"),
            new("windows-update", "security", "Автоматическое обновление", "Automatic Updates",
                "Настройка проверки и установки обновлений системы Windows.",
                "Chooses how Windows delivers updates to your computer.",
                "imageres.dll", 87, "explorer.exe", "ms-settings:windowsupdate",
                "Включить или настроить обновления Windows", "Check for or configure Windows Updates")
        };

        // Dynamically append any additional *.cpl applets present on the target Windows machine
        // (matching classic Control Panel enumeration without duplicates).
        try
        {
            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var knownCpls = new HashSet<string>(
                list.Select(a => a.CommandArgs.Trim().ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase);
            foreach (string cplPath in Directory.EnumerateFiles(sysDir, "*.cpl"))
            {
                string fileName = Path.GetFileName(cplPath);
                if (knownCpls.Contains(fileName.ToLowerInvariant())
                    || fileName.Equals("desk.cpl", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("wscui.cpl", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("bthprops.cpl", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("irprops.cpl", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("collab.cpl", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string rawName = Path.GetFileNameWithoutExtension(fileName);
                (string titleRu, string titleEn, string descRu, string descEn) = rawName.ToLowerInvariant() switch
                {
                    "hdwwiz" => ("Установка оборудования", "Add Hardware", "Добавление и настройка новых устройств и драйверов.", "Installs and troubleshoots hardware and device drivers."),
                    "tabletpc" => ("Планшетный ПК", "Tablet PC Settings", "Настройка параметров пера и сенсорного ввода.", "Configures pen and touch input settings."),
                    _ => (rawName, rawName, cplPath, cplPath)
                };
                list.Add(new AppletDef(
                    "dyn-" + rawName.ToLowerInvariant(),
                    "performance",
                    titleRu,
                    titleEn,
                    descRu,
                    descEn,
                    fileName,
                    0,
                    "control.exe",
                    fileName,
                    CplFallbackPath: cplPath));
            }
        }
        catch { }

        return list;
    }

    private sealed class ClassicFlatRenderer(Func<LunaPalette> getPalette) : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(getPalette().ToolbarBg);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var p = new Pen(getPalette().ToolbarBorder);
            e.Graphics.DrawLine(p, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
        }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentThemeName(StringBuilder path, int pathLen, StringBuilder color, int colorLen, StringBuilder size, int sizeLen);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string path, int index, int cx, int cy, IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

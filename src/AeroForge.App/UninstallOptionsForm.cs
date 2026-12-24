using System.Runtime.Versioning;
using AeroForge.Core;
using D = System.Drawing;
using F = System.Windows.Forms;

namespace AeroForge.App;

internal enum UninstallOptionsMode
{
    Uninstall,
    InAppCleanup
}

[SupportedOSPlatform("windows")]
internal sealed class UninstallOptionsForm : F.Form
{
    private readonly F.CheckBox cbOpenShell;
    private readonly F.CheckBox cbSecureUx;
    private readonly F.CheckBox cbOpenGlass;
    private readonly F.CheckBox cbDownloaded;
    private readonly F.CheckBox cbAppData;
    private readonly F.Button toggleAll;
    private readonly F.Button primary;

    public CleanupSelection Selection => new(
        RemoveOpenShell: cbOpenShell.Enabled && cbOpenShell.Checked,
        RemoveSecureUxTheme: cbSecureUx.Enabled && cbSecureUx.Checked,
        RemoveOpenGlass: cbOpenGlass.Enabled && cbOpenGlass.Checked,
        RemoveDownloadedFiles: cbDownloaded.Enabled && cbDownloaded.Checked,
        RemoveAppData: cbAppData.Enabled && cbAppData.Checked);

    public UninstallOptionsForm(UninstallOptionsMode mode, CleanupInventory inventory, bool hasActiveAppearance)
    {
        bool isUninstall = mode == UninstallOptionsMode.Uninstall;
        Text = UiText.Get(isUninstall ? "Cleanup.UninstallTitle" : "Cleanup.InAppTitle");
        Icon = D.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? D.SystemIcons.Application;
        Font = D.SystemFonts.MessageBoxFont;
        AutoScaleMode = F.AutoScaleMode.Font;
        StartPosition = F.FormStartPosition.CenterScreen;
        FormBorderStyle = F.FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = isUninstall;
        ShowInTaskbar = true;
        Size = new D.Size(560, 420);

        var root = new F.TableLayoutPanel
        {
            Dock = F.DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new F.Padding(14)
        };
        root.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 100));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.Percent, 100));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        Controls.Add(root);

        var intro = new F.Label
        {
            Text = UiText.Get(isUninstall ? "Cleanup.UninstallIntro" : "Cleanup.InAppIntro"),
            AutoSize = true,
            MaximumSize = new D.Size(510, 0),
            Margin = new F.Padding(0, 0, 0, 8)
        };
        root.Controls.Add(intro, 0, 0);

        var warnLabel = new F.Label
        {
            Text = UiText.Get("Cleanup.ActiveThemeWarning"),
            AutoSize = true,
            MaximumSize = new D.Size(510, 0),
            ForeColor = D.Color.DarkRed,
            Visible = hasActiveAppearance && !isUninstall,
            Margin = new F.Padding(0, 0, 0, 8)
        };
        root.Controls.Add(warnLabel, 0, 1);

        var list = new F.FlowLayoutPanel
        {
            Dock = F.DockStyle.Fill,
            FlowDirection = F.FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Margin = new F.Padding(0, 4, 0, 8)
        };

        string FormatThirdParty(InstalledThirdParty? item) =>
            item is null
                ? UiText.Get("Cleanup.NotInstalled")
                : UiText.Format("Cleanup.InstalledVersion", string.IsNullOrWhiteSpace(item.Version) ? "?" : item.Version);

        bool lockMachine = hasActiveAppearance && !isUninstall;

        cbOpenShell = MakeItem(
            UiText.Format("Cleanup.OpenShellLabel", FormatThirdParty(inventory.OpenShell)),
            inventory.OpenShell is not null && !lockMachine,
            defaultChecked: false);
        cbSecureUx = MakeItem(
            UiText.Format("Cleanup.SecureUxThemeLabel", FormatThirdParty(inventory.SecureUxTheme)),
            inventory.SecureUxTheme is not null && !lockMachine,
            defaultChecked: false);
        cbOpenGlass = MakeItem(
            UiText.Format("Cleanup.OpenGlassLabel", FormatThirdParty(inventory.OpenGlass)),
            inventory.OpenGlass is not null && !lockMachine,
            defaultChecked: false);
        cbDownloaded = MakeItem(
            UiText.Format("Cleanup.DownloadedFilesLabel", ComponentCleanup.FormatSize(inventory.DownloadedFilesBytes)),
            inventory.HasDownloadedFiles,
            defaultChecked: isUninstall && inventory.HasDownloadedFiles);
        cbAppData = MakeItem(
            UiText.Format("Cleanup.AppDataLabel", ComponentCleanup.FormatSize(inventory.AppDataBytes)),
            inventory.HasAppData && !lockMachine,
            defaultChecked: isUninstall && inventory.HasAppData);

        list.Controls.AddRange([cbOpenShell, cbSecureUx, cbOpenGlass, cbDownloaded, cbAppData]);
        root.Controls.Add(list, 0, 2);

        var footer = new F.TableLayoutPanel
        {
            Dock = F.DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new F.Padding(0)
        };
        footer.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.AutoSize));
        footer.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 100));

        toggleAll = new F.Button
        {
            Text = UiText.Get("Cleanup.SelectAll"),
            AutoSize = true,
            FlatStyle = F.FlatStyle.System,
            Padding = new F.Padding(8, 3, 8, 3)
        };
        var buttons = new F.FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Anchor = F.AnchorStyles.Right | F.AnchorStyles.Bottom,
            Margin = new F.Padding(0)
        };
        primary = new F.Button
        {
            Text = UiText.Get(isUninstall ? "Cleanup.ConfirmUninstallWithExtras" : "Cleanup.ConfirmInAppRemove"),
            AutoSize = true,
            DialogResult = F.DialogResult.OK,
            FlatStyle = F.FlatStyle.System,
            Padding = new F.Padding(8, 3, 8, 3)
        };
        var secondary = new F.Button
        {
            Text = UiText.Get(isUninstall ? "Cleanup.UninstallOnlyWinMim" : "Cleanup.Cancel"),
            AutoSize = true,
            DialogResult = isUninstall ? F.DialogResult.Ignore : F.DialogResult.Cancel,
            FlatStyle = F.FlatStyle.System,
            Padding = new F.Padding(8, 3, 8, 3)
        };
        buttons.Controls.Add(primary);
        buttons.Controls.Add(secondary);
        footer.Controls.Add(toggleAll, 0, 0);
        footer.Controls.Add(buttons, 1, 0);
        root.Controls.Add(footer, 0, 3);

        F.CheckBox[] AllBoxes() => [cbOpenShell, cbSecureUx, cbOpenGlass, cbDownloaded, cbAppData];
        void UpdateButtons()
        {
            var enabled = AllBoxes().Where(b => b.Enabled).ToArray();
            bool allChecked = enabled.Length > 0 && enabled.All(b => b.Checked);
            toggleAll.Enabled = enabled.Length > 0;
            toggleAll.Text = UiText.Get(allChecked ? "Cleanup.ClearAll" : "Cleanup.SelectAll");
            primary.Enabled = isUninstall ? enabled.Any(b => b.Checked) : enabled.Any(b => b.Checked);
        }

        foreach (var box in AllBoxes())
            box.CheckedChanged += (_, _) => UpdateButtons();

        toggleAll.Click += (_, _) =>
        {
            var enabled = AllBoxes().Where(b => b.Enabled).ToArray();
            bool selectAll = enabled.Any(b => !b.Checked);
            foreach (var box in enabled)
                box.Checked = selectAll;
            UpdateButtons();
        };

        UpdateButtons();
        AcceptButton = primary;
        CancelButton = secondary;
    }

    private static F.CheckBox MakeItem(string text, bool enabled, bool defaultChecked) => new()
    {
        Text = text,
        Enabled = enabled,
        Checked = enabled && defaultChecked,
        AutoSize = true,
        MaximumSize = new D.Size(500, 0),
        FlatStyle = F.FlatStyle.System,
        Margin = new F.Padding(3, 6, 3, 6)
    };
}

using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using AeroForge.Core;
using D = System.Drawing;
using F = System.Windows.Forms;

namespace AeroForge.App;

[SupportedOSPlatform("windows")]
internal sealed class FirstRunDisclaimerForm : F.Form
{
    public FirstRunDisclaimerForm(bool requireAcceptance)
    {
        Text = UiText.Format("Disclaimer.TitleFormat", AppBuildInfo.Channel);
        Icon = D.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? D.SystemIcons.Application;
        Font = D.SystemFonts.MessageBoxFont;
        AutoScaleMode = F.AutoScaleMode.Font;
        StartPosition = F.FormStartPosition.CenterScreen;
        FormBorderStyle = F.FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        Size = new D.Size(620, 520);

        var root = new F.TableLayoutPanel
        {
            Dock = F.DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new F.Padding(14)
        };
        root.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 100));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.Absolute, 128));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.Percent, 100));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        root.RowStyles.Add(new F.RowStyle(F.SizeType.AutoSize));
        Controls.Add(root);

        var headerPanel = new F.FlowLayoutPanel
        {
            AutoSize = true,
            Dock = F.DockStyle.Fill,
            WrapContents = false,
            Margin = new F.Padding(0, 0, 0, 8)
        };
        var iconBox = new F.PictureBox
        {
            Image = D.SystemIcons.Warning.ToBitmap(),
            Size = new D.Size(32, 32),
            SizeMode = F.PictureBoxSizeMode.Zoom,
            Margin = new F.Padding(0, 2, 10, 0)
        };
        var headerLabel = new F.Label
        {
            Text = UiText.Get("Disclaimer.Header"),
            Font = new D.Font(Font.FontFamily, Font.Size + 2f, D.FontStyle.Bold),
            AutoSize = true,
            Margin = new F.Padding(0, 6, 0, 0)
        };
        headerPanel.Controls.Add(iconBox);
        headerPanel.Controls.Add(headerLabel);
        root.Controls.Add(headerPanel, 0, 0);

        var bodyBox = new F.TextBox
        {
            Dock = F.DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = F.ScrollBars.Vertical,
            Text = UiText.Get("Disclaimer.Body"),
            Margin = new F.Padding(0, 0, 0, 10)
        };
        root.Controls.Add(bodyBox, 0, 1);

        var rpHeader = new F.Label
        {
            Text = UiText.Get("Disclaimer.RestorePointHeader"),
            Font = new D.Font(Font, D.FontStyle.Bold),
            AutoSize = true,
            Margin = new F.Padding(0, 0, 0, 4)
        };
        root.Controls.Add(rpHeader, 0, 2);

        var rpBox = new F.TextBox
        {
            Dock = F.DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = F.ScrollBars.Vertical,
            Text = UiText.Get("Disclaimer.RestorePointSteps"),
            Margin = new F.Padding(0, 0, 0, 10)
        };
        root.Controls.Add(rpBox, 0, 3);
        Shown += (_, _) =>
        {
            bodyBox.SelectionStart = 0;
            bodyBox.SelectionLength = 0;
            rpBox.SelectionStart = 0;
            rpBox.SelectionLength = 0;
        };

        var helpers = new F.FlowLayoutPanel
        {
            Dock = F.DockStyle.Fill,
            AutoSize = true,
            Margin = new F.Padding(0, 0, 0, 8)
        };
        var openProtection = new F.Button
        {
            Text = UiText.Get("Disclaimer.OpenSystemProtection"),
            AutoSize = true,
            FlatStyle = F.FlatStyle.System,
            Padding = new F.Padding(8, 3, 8, 3)
        };
        openProtection.Click += (_, _) =>
        {
            try
            {
                string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "SystemPropertiesProtection.exe");
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                WinMimLog.Warn("Disclaimer", "Could not open SystemPropertiesProtection.exe", ex);
                F.MessageBox.Show(this, ex.Message, "WinMim", F.MessageBoxButtons.OK, F.MessageBoxIcon.Warning);
            }
        };
        var reportBug = new F.Button
        {
            Text = UiText.Get("Disclaimer.ReportBugGitHub"),
            AutoSize = true,
            FlatStyle = F.FlatStyle.System,
            Padding = new F.Padding(8, 3, 8, 3)
        };
        reportBug.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(AppUpdater.IssuesUrl) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                F.MessageBox.Show(this, ex.Message, "WinMim", F.MessageBoxButtons.OK, F.MessageBoxIcon.Warning);
            }
        };
        helpers.Controls.Add(openProtection);
        helpers.Controls.Add(reportBug);
        root.Controls.Add(helpers, 0, 4);

        var footer = new F.TableLayoutPanel
        {
            Dock = F.DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new F.Padding(0)
        };
        footer.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.Percent, 100));
        footer.ColumnStyles.Add(new F.ColumnStyle(F.SizeType.AutoSize));

        var buttons = new F.FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = F.FlowDirection.LeftToRight,
            Anchor = F.AnchorStyles.Right | F.AnchorStyles.Bottom,
            Margin = new F.Padding(6, 0, 0, 0)
        };

        if (requireAcceptance)
        {
            var accept = new F.CheckBox
            {
                Text = UiText.Get("Disclaimer.AcceptCheckbox"),
                AutoSize = true,
                FlatStyle = F.FlatStyle.System,
                MaximumSize = new D.Size(370, 0),
                Anchor = F.AnchorStyles.Left | F.AnchorStyles.Bottom,
                Margin = new F.Padding(0, 4, 8, 4)
            };
            var cont = new F.Button
            {
                Text = UiText.Get("Disclaimer.Continue"),
                AutoSize = true,
                Enabled = false,
                DialogResult = F.DialogResult.OK,
                FlatStyle = F.FlatStyle.System,
                Padding = new F.Padding(10, 3, 10, 3)
            };
            var exit = new F.Button
            {
                Text = UiText.Get("Disclaimer.Exit"),
                AutoSize = true,
                DialogResult = F.DialogResult.Cancel,
                FlatStyle = F.FlatStyle.System,
                Padding = new F.Padding(10, 3, 10, 3)
            };
            accept.CheckedChanged += (_, _) => cont.Enabled = accept.Checked;
            buttons.Controls.Add(cont);
            buttons.Controls.Add(exit);
            footer.Controls.Add(accept, 0, 0);
            footer.Controls.Add(buttons, 1, 0);
            AcceptButton = cont;
            CancelButton = exit;
        }
        else
        {
            var close = new F.Button
            {
                Text = UiText.Get("Disclaimer.Close"),
                AutoSize = true,
                DialogResult = F.DialogResult.OK,
                FlatStyle = F.FlatStyle.System,
                Padding = new F.Padding(10, 3, 10, 3)
            };
            buttons.Controls.Add(close);
            footer.Controls.Add(new F.Panel { Width = 1, Height = 1 }, 0, 0);
            footer.Controls.Add(buttons, 1, 0);
            AcceptButton = close;
            CancelButton = close;
        }

        root.Controls.Add(footer, 0, 5);
    }
}

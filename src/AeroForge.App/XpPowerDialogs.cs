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
internal enum XpPowerDialogMode
{
    Shutdown,
    LogOff
}

[SupportedOSPlatform("windows")]
internal sealed class XpPowerDialog : Form
{
    private readonly XpPowerDialogMode mode;
    private readonly bool russian;
    private readonly bool canStandBy;
    private readonly List<ActionButton> actionButtons = [];
    private int hoverIndex = -1;
    private int pressedIndex = -1;
    private readonly Button cancelButton;

    private sealed record ActionButton(Rectangle IconRect, Rectangle HitRect, string Label, ActionKind Kind, bool Enabled);

    private enum ActionKind
    {
        StandBy,
        TurnOff,
        Restart,
        SwitchUser,
        LogOff
    }

    public XpPowerDialog(XpPowerDialogMode mode)
    {
        this.mode = mode;
        russian = !UiText.Language.Equals("en", StringComparison.OrdinalIgnoreCase);
        canStandBy = IsPwrSuspendAllowed();

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(312, 198);
        BackColor = Color.FromArgb(0x00, 0x33, 0x99);
        Text = mode == XpPowerDialogMode.Shutdown
            ? (russian ? "Выключение компьютера" : "Turn off computer")
            : (russian ? "Выход из Windows" : "Log Off Windows");

        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1024, 768);
        Location = new Point(
            screen.Left + (screen.Width - ClientSize.Width) / 2,
            screen.Top + Math.Max(40, (int)(screen.Height * 0.25)));

        if (mode == XpPowerDialogMode.Shutdown)
        {
            AddAction(42, russian ? "Ждущий режим" : "Stand By", ActionKind.StandBy, canStandBy);
            AddAction(140, russian ? "Выключение" : "Turn Off", ActionKind.TurnOff, true);
            AddAction(238, russian ? "Перезагрузка" : "Restart", ActionKind.Restart, true);
        }
        else
        {
            AddAction(84, russian ? "Смена пользователя" : "Switch User", ActionKind.SwitchUser, true);
            AddAction(196, russian ? "Выход" : "Log Off", ActionKind.LogOff, true);
        }

        cancelButton = new Button
        {
            Text = russian ? "Отмена" : "Cancel",
            Font = new Font("Tahoma", 8.25f, FontStyle.Regular),
            Size = new Size(68, 22),
            Location = new Point(232, 166),
            UseVisualStyleBackColor = true,
            DialogResult = DialogResult.Cancel
        };
        cancelButton.Click += (_, _) => Close();
        Controls.Add(cancelButton);
        CancelButton = cancelButton;
    }

    private void AddAction(int iconLeft, string label, ActionKind kind, bool enabled)
    {
        var iconRect = new Rectangle(iconLeft, 76, 32, 32);
        var hitRect = new Rectangle(iconLeft - 28, 70, 88, 66);
        actionButtons.Add(new ActionButton(iconRect, hitRect, label, kind, enabled));
    }

    public static void ShowModal(XpPowerDialogMode mode)
    {
        using var backdrop = CaptureDesaturatedBackdrop();
        using var dialog = new XpPowerDialog(mode);
        if (backdrop != null)
        {
            backdrop.Click += (_, _) => dialog.Close();
            backdrop.Show();
            dialog.ShowDialog(backdrop);
        }
        else
        {
            dialog.ShowDialog();
        }
    }

    public static void RenderPreview(XpPowerDialogMode mode, string outputPath)
    {
        using var dialog = new XpPowerDialog(mode);
        using var bitmap = new Bitmap(dialog.ClientSize.Width, dialog.ClientSize.Height);
        dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, dialog.ClientSize));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        bitmap.Save(outputPath, ImageFormat.Png);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
            return;
        }
        if (mode == XpPowerDialogMode.Shutdown)
        {
            if (e.KeyCode == Keys.S && canStandBy) Execute(ActionKind.StandBy);
            else if (e.KeyCode == Keys.U) Execute(ActionKind.TurnOff);
            else if (e.KeyCode == Keys.R) Execute(ActionKind.Restart);
        }
        else
        {
            if (e.KeyCode == Keys.S) Execute(ActionKind.SwitchUser);
            else if (e.KeyCode == Keys.L) Execute(ActionKind.LogOff);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int found = HitTest(e.Location);
        if (found != hoverIndex)
        {
            hoverIndex = found;
            Cursor = found >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverIndex != -1)
        {
            hoverIndex = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int found = HitTest(e.Location);
        if (found != pressedIndex)
        {
            pressedIndex = found;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        int released = HitTest(e.Location);
        int wasPressed = pressedIndex;
        pressedIndex = -1;
        Invalidate();
        if (released >= 0 && released == wasPressed)
            Execute(actionButtons[released].Kind);
    }

    private int HitTest(Point pt)
    {
        for (int i = 0; i < actionButtons.Count; i++)
            if (actionButtons[i].Enabled && actionButtons[i].HitRect.Contains(pt))
                return i;
        return -1;
    }

    private void Execute(ActionKind kind)
    {
        Hide();
        try
        {
            switch (kind)
            {
                case ActionKind.StandBy:
                    Application.SetSuspendState(PowerState.Suspend, false, false);
                    break;
                case ActionKind.TurnOff:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                    break;
                case ActionKind.Restart:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                    break;
                case ActionKind.SwitchUser:
                    try
                    {
                        Process.Start(new ProcessStartInfo("tsdiscon.exe") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                    }
                    catch
                    {
                        LockWorkStation();
                    }
                    break;
                case ActionKind.LogOff:
                    ExitWindowsEx(0, 0);
                    break;
            }
        }
        finally
        {
            Close();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int w = ClientSize.Width;
        int h = ClientSize.Height;

        // Top & bottom deep Luna Blue bars (#003399)
        using (var deepBlue = new SolidBrush(Color.FromArgb(0x00, 0x33, 0x99)))
        {
            g.FillRectangle(deepBlue, 0, 0, w, 43);
            g.FillRectangle(deepBlue, 0, 155, w, h - 155);
        }

        // Center Luna Blue gradient body (#7E9EEB -> #5A7EDC with soft upper-left glow)
        var bodyRect = new Rectangle(0, 45, w, 110);
        using (var bodyBrush = new LinearGradientBrush(bodyRect, Color.FromArgb(0x7E, 0x9E, 0xEB), Color.FromArgb(0x5B, 0x7E, 0xDC), LinearGradientMode.Vertical))
        {
            g.FillRectangle(bodyBrush, bodyRect);
        }
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(-30, 28, 220, 130);
            using var glowBrush = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(60, 0xC8, 0xDC, 0xFF),
                SurroundColors = [Color.FromArgb(0, 0x7E, 0x9E, 0xEB)]
            };
            g.FillRectangle(glowBrush, bodyRect);
        }

        // Luminous 2px XP divider seam between header and body (#CFDFF6)
        using (var seamBrush = new LinearGradientBrush(new Rectangle(0, 43, w, 2), Color.FromArgb(0x52, 0x7E, 0xD6), Color.FromArgb(0x32, 0x5E, 0xC0), LinearGradientMode.Horizontal))
        {
            seamBrush.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(0x4E, 0x7B, 0xD8), Color.FromArgb(0xCF, 0xDF, 0xF6), Color.White, Color.FromArgb(0x88, 0xB0, 0xF0), Color.FromArgb(0x26, 0x54, 0xB8)],
                Positions = [0f, 0.25f, 0.45f, 0.72f, 1f]
            };
            g.FillRectangle(seamBrush, 0, 43, w, 2);
        }

        // Header title
        using (var titleFont = new Font("Arial", 13.5f, FontStyle.Regular))
        using (var white = new SolidBrush(Color.White))
        {
            g.DrawString(Text, titleFont, white, 12, 10);
        }

        // Wavy 4-color Windows XP flag in top-right corner
        DrawXpFlag(g, w - 40, 8);

        // Action buttons
        using var labelFont = new Font("Tahoma", 8.25f, FontStyle.Bold);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
        for (int i = 0; i < actionButtons.Count; i++)
        {
            var btn = actionButtons[i];
            bool hovered = i == hoverIndex;
            bool pressed = i == pressedIndex;
            DrawActionIcon(g, btn.IconRect, btn.Kind, btn.Enabled, hovered, pressed);

            var textColor = btn.Enabled ? Color.White : Color.FromArgb(0x52, 0x6F, 0xB5);
            using var textBrush = new SolidBrush(textColor);
            var textRect = new RectangleF(btn.IconRect.X - 34, btn.IconRect.Bottom + 7, 100, 32);
            g.DrawString(btn.Label, labelFont, textBrush, textRect, format);
        }

        // Crisp 1px outer frame
        using var borderPen = new Pen(Color.FromArgb(0x00, 0x1E, 0x5C), 1f);
        g.DrawRectangle(borderPen, 0, 0, w - 1, h - 1);
    }

    private static void DrawXpFlag(Graphics g, int x, int y)
    {
        DrawFlagPane(g, x, y + 3, 11, 10, Color.FromArgb(0xE8, 0x4B, 0x23));
        DrawFlagPane(g, x + 13, y + 1, 11, 10, Color.FromArgb(0x6D, 0xB8, 0x2A));
        DrawFlagPane(g, x - 2, y + 15, 11, 10, Color.FromArgb(0x1C, 0x86, 0xDE));
        DrawFlagPane(g, x + 11, y + 13, 11, 10, Color.FromArgb(0xF6, 0xBC, 0x18));
    }

    private static void DrawFlagPane(Graphics g, int x, int y, int w, int h, Color color)
    {
        using var path = new GraphicsPath();
        path.AddPolygon([
            new Point(x + 2, y),
            new Point(x + w + 1, y - 1),
            new Point(x + w - 1, y + h - 1),
            new Point(x, y + h)
        ]);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static void DrawActionIcon(Graphics g, Rectangle rect, ActionKind kind, bool enabled, bool hovered, bool pressed)
    {
        var r = pressed ? new Rectangle(rect.X + 1, rect.Y + 1, rect.Width, rect.Height) : rect;
        (Color top, Color bottom) = kind switch
        {
            ActionKind.StandBy => enabled ? (Color.FromArgb(0xF0, 0xB6, 0x3A), Color.FromArgb(0xC9, 0x7A, 0x0C)) : (Color.FromArgb(0x74, 0x91, 0xD2), Color.FromArgb(0x5B, 0x78, 0xBC)),
            ActionKind.TurnOff => (Color.FromArgb(0xEF, 0x59, 0x3C), Color.FromArgb(0xB8, 0x21, 0x0D)),
            ActionKind.Restart or ActionKind.SwitchUser => (Color.FromArgb(0x5E, 0xC6, 0x4A), Color.FromArgb(0x2B, 0x87, 0x1D)),
            ActionKind.LogOff => (Color.FromArgb(0xF0, 0xB6, 0x3A), Color.FromArgb(0xC9, 0x7A, 0x0C)),
            _ => (Color.Gray, Color.DimGray)
        };
        if (hovered && enabled)
        {
            top = ControlPaint.Light(top, 0.2f);
            bottom = ControlPaint.Light(bottom, 0.15f);
        }

        using var boxPath = RoundedRect(r, 5);
        using (var bg = new LinearGradientBrush(r, top, bottom, LinearGradientMode.Vertical))
            g.FillPath(bg, boxPath);

        // Top glass highlight
        var gloss = new Rectangle(r.X + 2, r.Y + 2, r.Width - 4, r.Height / 2 - 2);
        using (var glossPath = RoundedRect(gloss, 3))
        using (var glossBrush = new LinearGradientBrush(gloss, Color.FromArgb(enabled ? 115 : 40, Color.White), Color.FromArgb(10, Color.White), LinearGradientMode.Vertical))
            g.FillPath(glossBrush, glossPath);

        // Outer white glossy rim
        using (var rim = new Pen(Color.FromArgb(enabled ? 225 : 95, Color.White), 1.5f))
            g.DrawPath(rim, boxPath);

        // Crisp white glyph inside
        using var glyphPen = new Pen(Color.FromArgb(enabled ? 255 : 130, Color.White), 2.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var glyphBrush = new SolidBrush(Color.FromArgb(enabled ? 255 : 130, Color.White));
        int cx = r.X + r.Width / 2;
        int cy = r.Y + r.Height / 2;
        switch (kind)
        {
            case ActionKind.StandBy:
            case ActionKind.TurnOff:
                g.DrawArc(glyphPen, cx - 7, cy - 6, 14, 14, -55, 290);
                g.DrawLine(glyphPen, cx, cy - 9, cx, cy - 1);
                break;
            case ActionKind.Restart:
                g.DrawArc(glyphPen, cx - 7, cy - 7, 14, 14, 30, 275);
                g.FillPolygon(glyphBrush, [new Point(cx + 7, cy - 8), new Point(cx + 8, cy - 1), new Point(cx + 1, cy - 4)]);
                break;
            case ActionKind.SwitchUser:
                // Two opposite arrows
                g.DrawLine(glyphPen, cx - 7, cy - 4, cx + 6, cy - 4);
                g.FillPolygon(glyphBrush, [new Point(cx + 8, cy - 4), new Point(cx + 3, cy - 8), new Point(cx + 3, cy)]);
                g.DrawLine(glyphPen, cx + 7, cy + 4, cx - 6, cy + 4);
                g.FillPolygon(glyphBrush, [new Point(cx - 8, cy + 4), new Point(cx - 3, cy), new Point(cx - 3, cy + 8)]);
                break;
            case ActionKind.LogOff:
                // Classic XP key silhouette
                g.DrawEllipse(glyphPen, cx - 7, cy - 5, 8, 8);
                g.DrawLine(glyphPen, cx + 1, cy - 1, cx + 8, cy - 1);
                g.DrawLine(glyphPen, cx + 5, cy - 1, cx + 5, cy + 3);
                g.DrawLine(glyphPen, cx + 8, cy - 1, cx + 8, cy + 2);
                break;
        }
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

    private static Form? CaptureDesaturatedBackdrop()
    {
        try
        {
            var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1024, 768);
            var raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(raw))
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);

            var faded = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(faded))
            using (var attrs = new ImageAttributes())
            {
                // Soft XP msgina grayscale desaturation
                const float r = 0.299f, gr = 0.587f, b = 0.114f, sat = 0.18f, lum = 0.88f;
                float inv = 1f - sat;
                var cm = new ColorMatrix([
                    [(inv * r + sat) * lum, inv * r * lum, inv * r * lum, 0, 0],
                    [inv * gr * lum, (inv * gr + sat) * lum, inv * gr * lum, 0, 0],
                    [inv * b * lum, inv * b * lum, (inv * b + sat) * lum, 0, 0],
                    [0, 0, 0, 1, 0],
                    [0, 0, 0, 0, 1]
                ]);
                attrs.SetColorMatrix(cm);
                g.DrawImage(raw, new Rectangle(0, 0, bounds.Width, bounds.Height), 0, 0, bounds.Width, bounds.Height, GraphicsUnit.Pixel, attrs);
            }
            raw.Dispose();

            var form = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Bounds = bounds,
                ShowInTaskbar = false,
                TopMost = true,
                BackgroundImage = faded,
                BackgroundImageLayout = ImageLayout.None
            };
            form.FormClosed += (_, _) => faded.Dispose();
            return form;
        }
        catch
        {
            return null;
        }
    }

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrSuspendAllowed();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();
}

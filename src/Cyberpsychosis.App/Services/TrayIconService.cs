using System.Drawing;
using System.Drawing.Imaging;
using WinForms = System.Windows.Forms;

namespace Cyberpsychosis.App.Services;

/// <summary>System tray icon with start/stop, emergency stop and exit. Icon colour shows active state.</summary>
public sealed class TrayIconService : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _toggle;
    private readonly WinForms.ToolStripMenuItem _pause;
    private readonly Icon _activeIcon;
    private readonly Icon _inactiveIcon;

    public TrayIconService(Action showWindow, Action toggleEffects, Action togglePause, Action emergencyStop, Action exit)
    {
        var baseIcon = LoadAppIcon();
        _activeIcon = baseIcon;
        _inactiveIcon = MakeInactive(baseIcon);

        var menu = new WinForms.ContextMenuStrip { ShowImageMargin = false, BackColor = Color.FromArgb(21, 21, 28), ForeColor = Color.FromArgb(233, 230, 236) };
        menu.Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkColors());
        menu.Items.Add("Open Control Panel", null, (_, _) => showWindow());
        _toggle = new WinForms.ToolStripMenuItem("Start Effects", null, (_, _) => toggleEffects());
        menu.Items.Add(_toggle);
        _pause = new WinForms.ToolStripMenuItem("Pause Effects", null, (_, _) => togglePause()) { Enabled = false };
        menu.Items.Add(_pause);
        var stop = new WinForms.ToolStripMenuItem("EMERGENCY STOP", null, (_, _) => emergencyStop()) { ForeColor = Color.FromArgb(255, 42, 77) };
        menu.Items.Add(stop);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit CYBERPSYCHOSIS", null, (_, _) => exit());

        _icon = new WinForms.NotifyIcon
        {
            Icon = _inactiveIcon,
            Text = "CYBERPSYCHOSIS — inactive",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) showWindow(); };
    }

    public void SetActive(bool active, bool paused, string hotkey)
    {
        _icon.Icon = active && !paused ? _activeIcon : _inactiveIcon;
        var text = !active ? "CYBERPSYCHOSIS — inactive" : paused ? "CYBERPSYCHOSIS — PAUSED" : $"CYBERPSYCHOSIS — ACTIVE (stop: {hotkey})";
        _pause.Enabled = active;
        _pause.Text = paused ? "Resume Effects" : "Pause Effects";
        _icon.Text = text.Length > 63 ? text[..63] : text;
        _toggle.Text = active ? "Stop Effects" : "Start Effects";
    }

    public void Notify(string title, string message)
    {
        _icon.BalloonTipTitle = title;
        _icon.BalloonTipText = string.IsNullOrWhiteSpace(message) ? " " : message;
        _icon.ShowBalloonTip(4000);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _inactiveIcon.Dispose();
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is not null && Icon.ExtractAssociatedIcon(exe) is { } ic) return new Icon(ic, WinForms.SystemInformation.SmallIconSize);
        }
        catch (Exception) { }
        return (Icon)SystemIcons.Application.Clone();
    }

    private static Icon MakeInactive(Icon source)
    {
        using var src = source.ToBitmap();
        using var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            var cm = new ColorMatrix(
            [
                [0.30f, 0.30f, 0.30f, 0, 0],
                [0.45f, 0.45f, 0.45f, 0, 0],
                [0.15f, 0.15f, 0.15f, 0, 0],
                [0, 0, 0, 0.8f, 0],
                [0, 0, 0, 0, 1],
            ]);
            using var attrs = new ImageAttributes();
            attrs.SetColorMatrix(cm);
            g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        }
        var h = dst.GetHicon();
        using var tmp = Icon.FromHandle(h);
        var clone = (Icon)tmp.Clone();
        DestroyIcon(h);
        return clone;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint h);

    private sealed class DarkColors : WinForms.ProfessionalColorTable
    {
        public override Color MenuItemSelected => Color.FromArgb(58, 11, 21);
        public override Color MenuItemBorder => Color.FromArgb(255, 42, 77);
        public override Color MenuBorder => Color.FromArgb(74, 31, 42);
        public override Color ToolStripDropDownBackground => Color.FromArgb(21, 21, 28);
        public override Color SeparatorDark => Color.FromArgb(74, 31, 42);
        public override Color SeparatorLight => Color.FromArgb(21, 21, 28);
    }
}

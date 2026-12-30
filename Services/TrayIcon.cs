using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Turn_One_Link.Services;

/// <summary>
/// The icon by the clock. Grey while nothing is recorded, lit while recording; a yellow dot when laps wait or the
/// driver has to do something, a white one when a new version is ready.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    public enum Dot { None, Attention, Update }

    private const int Side = 32;
    private const int LongestTip = 120; // Windows cuts it at 127

    private readonly NotifyIcon _icon;
    private (bool, Dot, bool)? _drawn;
    private IntPtr _handle;

    public event Action? Opened;
    public event Action? QuitPressed;

    public TrayIcon()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => Opened?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => QuitPressed?.Invoke());
        _icon = new NotifyIcon { ContextMenuStrip = menu };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Opened?.Invoke(); };
        _icon.BalloonTipClicked += (_, _) => Opened?.Invoke();
        Show("Turn One Link", isRecording: false, Dot.None);
        _icon.Visible = true;
    }

    public void Show(string tip, bool isRecording, Dot dot)
    {
        _icon.Text = tip.Length > LongestTip ? tip[..LongestTip] : tip;
        var look = (isRecording, dot, IsTaskbarLight());
        if (_drawn == look) return;
        _drawn = look;

        var before = _handle;
        using (var picture = Draw(isRecording, dot, look.Item3)) _handle = picture.GetHicon();
        _icon.Icon = Icon.FromHandle(_handle);
        if (before != IntPtr.Zero) DestroyIcon(before);
    }

    /// <summary>Once, the first time the window closes and Link stays.</summary>
    public void Explain() =>
        _icon.ShowBalloonTip(8000, "Link is still running", "It records from here. To quit, press this icon with the right button.", ToolTipIcon.None);

    public static Bitmap Draw(bool isRecording, Dot dot, bool onLight)
    {
        var grey = onLight ? Color.FromArgb(0x6E, 0x72, 0x77) : Color.FromArgb(0x9A, 0x9E, 0xA3);
        var t = !isRecording ? grey : onLight ? Color.FromArgb(0x1B, 0x1A, 0x18) : Color.White;
        var one = isRecording ? Color.FromArgb(0xE8, 0x11, 0x2F) : grey;

        var picture = new Bitmap(Side, Side);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // The logo is 101 by 80.
        g.TranslateTransform(1, 4);
        g.ScaleTransform(30f / 101, 30f / 101);
        using (var brush = new SolidBrush(t))
        {
            g.FillRectangle(brush, 0, 0, 69, 18);
            g.FillRectangle(brush, 27, 27, 19, 53);
        }
        using (var brush = new SolidBrush(one))
            g.FillPolygon(brush, new PointF[] { new(73, 0), new(101, 0), new(101, 80), new(82, 80), new(82, 18), new(73, 18) });
        g.ResetTransform();

        if (dot == Dot.None) return picture;
        g.CompositingMode = CompositingMode.SourceCopy;
        using (var gap = new SolidBrush(Color.Transparent)) g.FillEllipse(gap, 16, 16, 16, 16);
        g.CompositingMode = CompositingMode.SourceOver;
        var fill = dot == Dot.Attention ? Color.FromArgb(0xFF, 0xC6, 0x1A) : onLight ? Color.Black : Color.White;
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, 18.5f, 18.5f, 13, 13);
        return picture;
    }

    private static bool IsTaskbarLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is 1;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_handle != IntPtr.Zero) DestroyIcon(_handle);
        _handle = IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}

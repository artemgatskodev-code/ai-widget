using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using WinForms = System.Windows.Forms;

namespace AiWidget;

/// <summary>Tray icon: show/hide, exit, and Windows notifications (balloon → toast on Win10/11).</summary>
public sealed class TrayService : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly Icon _iconImage;
    private readonly IntPtr _hIcon;

    public TrayService(Action toggleWindow, Action exit)
    {
        (_iconImage, _hIcon) = CreateIcon();
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Show / hide", null, (_, _) => toggleWindow());
        menu.Items.Add("Exit", null, (_, _) => exit());

        _icon = new WinForms.NotifyIcon
        {
            Icon = _iconImage,
            Text = "AI Widget",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) toggleWindow(); };
        _icon.BalloonTipClicked += (_, _) => { _onBalloonClick?.Invoke(); _onBalloonClick = null; };
        _icon.BalloonTipClosed += (_, _) => _onBalloonClick = null;
    }

    private Action? _onBalloonClick;

    /// <summary>Show a Windows notification; onClick runs if the user clicks it.</summary>
    public void Notify(string title, string text, Action? onClick = null)
    {
        _onBalloonClick = onClick;
        _icon.BalloonTipTitle = title;
        _icon.BalloonTipText = string.IsNullOrEmpty(text) ? " " : text;
        _icon.BalloonTipIcon = WinForms.ToolTipIcon.None;
        _icon.ShowBalloonTip(5000);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _iconImage.Dispose();
        DestroyIcon(_hIcon);
    }

    private static (Icon, IntPtr) CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(255, 32, 32, 39));
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var star = new SolidBrush(Color.FromArgb(255, 232, 135, 91));
            g.FillPolygon(star, new PointF[]
            {
                new(16, 5), new(18.5f, 13.5f), new(27, 16), new(18.5f, 18.5f),
                new(16, 27), new(13.5f, 18.5f), new(5, 16), new(13.5f, 13.5f),
            });
        }
        var h = bmp.GetHicon();
        return (Icon.FromHandle(h), h);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}

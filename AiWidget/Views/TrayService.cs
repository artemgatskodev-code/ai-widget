using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AiWidget.Views;

/// <summary>Tray icon on Windows, menu bar item on macOS: show/hide and exit.</summary>
public sealed class TrayService : IDisposable
{
    private readonly Application _app;
    private readonly TrayIcon _icon;

    public TrayService(Application app, Action toggleWindow, Action exit)
    {
        _app = app;
        var show = new NativeMenuItem("Show / hide");
        show.Click += (_, _) => toggleWindow();
        var quit = new NativeMenuItem(OperatingSystem.IsMacOS() ? "Quit" : "Exit");
        quit.Click += (_, _) => exit();

        _icon = new TrayIcon
        {
            Icon = new WindowIcon(CreateIcon()),
            ToolTipText = "AI Widget",
            Menu = new NativeMenu { Items = { show, new NativeMenuItemSeparator(), quit } },
            IsVisible = true,
        };
        // Windows: left click toggles, right click opens the menu. macOS: a click always opens the menu.
        _icon.Clicked += (_, _) => toggleWindow();
        TrayIcon.SetIcons(app, [_icon]);
    }

    /// <summary>A downloaded update: "Restart to update to X" at the top of the menu (once).</summary>
    public void OfferUpdate(string version, Action restart)
    {
        if (_icon.Menu is not { } menu || _updateItem is not null) return;
        _updateItem = new NativeMenuItem($"Restart to update to {version}");
        _updateItem.Click += (_, _) => restart();
        menu.Items.Insert(0, _updateItem);
        menu.Items.Insert(1, new NativeMenuItemSeparator());
    }

    private NativeMenuItem? _updateItem;

    public void Dispose()
    {
        _icon.IsVisible = false;
        TrayIcon.SetIcons(_app, []);
        _icon.Dispose();
    }

    /// <summary>The Claude spark on a dark disc, drawn at 32×32.</summary>
    private static Bitmap CreateIcon()
    {
        var bmp = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));
        using (var g = bmp.CreateDrawingContext())
        {
            g.DrawEllipse(new SolidColorBrush(Color.FromArgb(255, 32, 32, 39)), null, new Point(16, 16), 15, 15);
            var star = new StreamGeometry();
            using (var s = star.Open())
            {
                Point[] pts = [new(16, 5), new(18.5, 13.5), new(27, 16), new(18.5, 18.5), new(16, 27), new(13.5, 18.5), new(5, 16), new(13.5, 13.5)];
                s.BeginFigure(pts[0], isFilled: true);
                foreach (var p in pts.Skip(1)) s.LineTo(p);
                s.EndFigure(isClosed: true);
            }
            g.DrawGeometry(new SolidColorBrush(Color.FromArgb(255, 232, 135, 91)), null, star);
        }
        return bmp;
    }
}

using AiWidget.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AiWidget.Views;

/// <summary>
/// A small notification card in the corner of the screen (bottom-right on Windows, top-right on macOS), the same on
/// every platform. A click runs the toast's action; it goes away by itself after a few seconds unless the pointer
/// rests on it. Several toasts stack.
/// </summary>
public sealed class ToastWindow : Window
{
    private static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(6);
    private static readonly List<ToastWindow> Open = new();
    private const int MaxOpen = 3;

    private readonly Action? _onClick;
    private readonly DispatcherTimer _timer;
    private readonly bool _excludeFromCapture;

    private ToastWindow(string title, string text, IBrush accent, bool excludeFromCapture, Action? onClick)
    {
        _onClick = onClick;
        _excludeFromCapture = excludeFromCapture;
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Cursor = new Cursor(StandardCursorType.Hand);

        var body = new StackPanel { Spacing = 3 };
        body.Children.Add(new TextBlock
        {
            Text = title, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrWhiteSpace(text))
            body.Children.Add(new TextBlock
            {
                Text = text, Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xC0)), FontSize = 12,
                TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis,
            });

        var row = new DockPanel();
        var dot = new Border
        {
            Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = accent,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 10, 0),
        };
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(body);

        Content = new Border
        {
            Width = 320,
            Margin = new Thickness(8),
            Padding = new Thickness(14, 11),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1E, 0x1E, 0x25)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse("0 2 12 0 #80000000"),
            Child = row,
        };

        _timer = new DispatcherTimer { Interval = ShowFor };
        _timer.Tick += (_, _) =>
        {
            if (IsPointerOver) return;
            Close();
        };
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            _onClick?.Invoke();
            Close();
        };
        Opened += (_, _) =>
        {
            NativeWindow.Apply(this, _excludeFromCapture, overFullscreen: true, toolWindow: true);
            Arrange();
            _timer.Start();
        };
        // SizeToContent lands after Opened: place it again once the real size is known.
        SizeChanged += (_, _) => Arrange();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Open.Remove(this);
            Arrange();
        };
    }

    public static void Show(string title, string text, IBrush accent, bool excludeFromCapture, Action? onClick = null)
    {
        while (Open.Count >= MaxOpen) Open[0].Close();
        var toast = new ToastWindow(title, text, accent, excludeFromCapture, onClick);
        Open.Add(toast);
        toast.Show();
    }

    public static void CloseAll()
    {
        foreach (var t in Open.ToList()) t.Close();
    }

    /// <summary>Newest nearest the corner, older ones further in.</summary>
    private static void Arrange()
    {
        if (Open.Count == 0) return;
        var screens = Open[0].Screens;
        var wa = (screens.Primary ?? screens.All.FirstOrDefault())?.WorkingArea;
        if (wa is not { } area) return;

        var mac = OperatingSystem.IsMacOS();
        var offset = 0;
        for (var i = Open.Count - 1; i >= 0; i--)
        {
            var t = Open[i];
            var scale = t.DesktopScaling;
            var w = (int)Math.Round(t.Bounds.Width * scale);
            var h = (int)Math.Round(t.Bounds.Height * scale);
            if (w == 0 || h == 0) continue;
            var x = area.Right - w - (int)(8 * scale);
            var y = mac ? area.Y + (int)(8 * scale) + offset : area.Bottom - h - (int)(8 * scale) - offset;
            t.Position = new PixelPoint(x, y);
            offset += h;
        }
    }
}

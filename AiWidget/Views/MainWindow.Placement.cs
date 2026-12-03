using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace AiWidget.Views;

// Where the window sits: restored from the settings (or a default corner), and growing towards the middle of
// its screen. Positions are in screen units of the windowing system, as Avalonia's Position.
public partial class MainWindow
{
    private bool _anchorRight;
    private bool _positioned;

    /// <summary>Window width in the same units as <see cref="Window.Position"/>.</summary>
    private int PositionWidth => (int)Math.Round(Bounds.Width * DesktopScaling);

    private int PositionHeight => (int)Math.Round(Bounds.Height * DesktopScaling);

    private int Scaled(double dips) => (int)(dips * DesktopScaling);

    public void SavePosition()
    {
        _settings.Left = Position.X;
        _settings.Top = Position.Y;
        _settings.Right = _anchorRight ? Position.X + PositionWidth : null;
        _settings.Save();
    }

    private void RestorePosition()
    {
        bool OnScreen(int x, int y) => Screens.All.Any(s => s.Bounds.Contains(new PixelPoint(x, y)));

        if (_settings.Left is { } l && _settings.Top is { } t && OnScreen((int)l + 20, (int)t + 20))
        {
            Position = new PixelPoint((int)l, (int)t);
            UpdateAnchor();
            // The plate may be wider or narrower than when it was saved: keep the edge it grows away from.
            if (_anchorRight && _settings.Right is { } r && OnScreen((int)r - 20, (int)t + 20))
                Position = new PixelPoint((int)r - PositionWidth, (int)t);
            return;
        }

        // Windows: bottom-right, left of the area where toasts appear. macOS: top-right, under the menu bar.
        var wa = (Screens.Primary ?? Screens.All.FirstOrDefault())?.WorkingArea ?? new PixelRect(0, 0, 1280, 800);
        var margin = Scaled(16);
        Position = OperatingSystem.IsMacOS()
            ? new PixelPoint(wa.Right - PositionWidth - Scaled(380), wa.Y + margin)
            : new PixelPoint(wa.Right - PositionWidth - Scaled(400), wa.Bottom - PositionHeight - margin);
        UpdateAnchor();
    }

    /// <summary>On the right half of its monitor the widget keeps its right edge and grows to the left.</summary>
    private void UpdateAnchor()
    {
        var center = new PixelPoint(Position.X + PositionWidth / 2, Position.Y + PositionHeight / 2);
        var screen = Screens.ScreenFromPoint(center) ?? Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        _anchorRight = center.X > wa.X + wa.Width / 2;
        AlignCard();
    }

    private void Window_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!_positioned || !_anchorRight || !e.WidthChanged || e.PreviousSize.Width <= 0) return;
        var grew = (int)Math.Round((e.NewSize.Width - e.PreviousSize.Width) * DesktopScaling);
        Position = new PixelPoint(Position.X - grew, Position.Y);
        AlignCard();
    }

    /// <summary>The hover card hangs from the plate's left edge, or from its right edge when anchored right.</summary>
    private void AlignCard()
    {
        Card.Placement = _anchorRight ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.BottomEdgeAlignedLeft;
        // The card keeps a margin on the right for its shadow: shift it so the visible edges line up.
        Card.HorizontalOffset = _anchorRight ? CardBody.Margin.Right : 0;
    }
}

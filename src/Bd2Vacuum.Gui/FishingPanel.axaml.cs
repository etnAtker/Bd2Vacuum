using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum.Gui;

public sealed partial class FishingPanel : UserControl
{
    public FishingPanel() => InitializeComponent();
}

public sealed class FishingGauge : Control
{
    public static readonly StyledProperty<FishingState?> StateProperty =
        AvaloniaProperty.Register<FishingGauge, FishingState?>(nameof(State));
    public FishingState? State { get => GetValue(StateProperty); set => SetValue(StateProperty, value); }
    static FishingGauge() => AffectsRender<FishingGauge>(StateProperty);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        context.DrawRectangle(Brush.Parse("#EAF0EF"), null, new Rect(0, 8, width, 20), 5, 5);
        if (State is not { BarWidth: > 0 } fish) return;
        var scale = width / fish.BarWidth;
        double X(double position) => Math.Clamp(width / 2 + position * scale, 0, width);
        void Zone(float center, float size, string color)
        {
            if (size <= 0) return;
            var left = X(center - size / 2);
            context.DrawRectangle(Brush.Parse(color), null, new Rect(left, 8, X(center + size / 2) - left, 20), 3, 3);
        }
        Zone(fish.NormalCenter, fish.NormalWidth, fish.NormalLocked ? "#98A5A7" : "#6AAFC9");
        Zone(fish.WeakCenter, fish.WeakWidth, "#EFB542");
        context.DrawRectangle(Brush.Parse("#172C29"), null, new Rect(X(fish.Needle) - 2, 1, 4, 34), 2, 2);
    }
}

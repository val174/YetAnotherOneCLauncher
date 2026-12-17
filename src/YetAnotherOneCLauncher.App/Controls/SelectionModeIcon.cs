using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using YetAnotherOneCLauncher.Core.Settings;

namespace YetAnotherOneCLauncher.App.Controls;

/// <summary>Значок режима выбора: чек-лист из двух строк; в активном режиме флажки отмечены.</summary>
public sealed class SelectionModeIcon : Control
{
    private const double GridSize = 16;
    private const double PlateGlyphScale = 0.72;
    private const double PlateCornerRadius = 3.5;
    private const double PlateDarkGlyphLuminance = 0.55;

    private static readonly Geometry ListGeometry = Geometry.Parse(
        "M 1.5,4 L 5,4 L 5,7.5 L 1.5,7.5 Z M 7,5.75 L 14.5,5.75 M 1.5,9.5 L 5,9.5 L 5,13 L 1.5,13 Z M 7,11.25 L 14.5,11.25");
    private static readonly Geometry CheckGeometry = Geometry.Parse(
        "M 2.2,5.8 L 3.0,6.6 L 4.4,4.9 M 2.2,11.3 L 3.0,12.1 L 4.4,10.4");
    private static readonly IBrush DarkGlyph = new ImmutableSolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F));

    public static readonly StyledProperty<bool> ActiveProperty =
        AvaloniaProperty.Register<SelectionModeIcon, bool>(nameof(Active));

    public static readonly StyledProperty<IBrush?> SheetBrushProperty =
        AvaloniaProperty.Register<SelectionModeIcon, IBrush?>(nameof(SheetBrush));

    public static readonly StyledProperty<IBrush?> CheckBrushProperty =
        AvaloniaProperty.Register<SelectionModeIcon, IBrush?>(nameof(CheckBrush));

    static SelectionModeIcon()
    {
        AffectsRender<SelectionModeIcon>(ActiveProperty, SheetBrushProperty, CheckBrushProperty, ToolIcon.IconStyleProperty);
    }

    public bool Active
    {
        get => GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    public IBrush? SheetBrush
    {
        get => GetValue(SheetBrushProperty);
        set => SetValue(SheetBrushProperty, value);
    }

    public IBrush? CheckBrush
    {
        get => GetValue(CheckBrushProperty);
        set => SetValue(CheckBrushProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(18, 18);

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
        {
            return;
        }

        var scale = size / GridSize;
        var offset = new Point((Bounds.Width - size) / 2, (Bounds.Height - size) / 2);
        using var grid = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y));

        var sheet = SheetBrush ?? Brushes.Gray;
        var tick = CheckBrush ?? Brushes.Gray;
        if (ToolIcon.GetIconStyle(this) == IconStyle.Plate)
        {
            context.DrawRectangle(sheet, null, new RoundedRect(new Rect(0, 0, GridSize, GridSize), PlateCornerRadius));
            var glyph = GlyphOnPlate(sheet);
            var inset = GridSize * (1 - PlateGlyphScale) / 2;
            using var inner = context.PushTransform(
                Matrix.CreateScale(PlateGlyphScale, PlateGlyphScale) * Matrix.CreateTranslation(inset, inset));
            DrawGlyph(context, glyph, glyph, 1.15 / PlateGlyphScale * 0.95);
        }
        else
        {
            DrawGlyph(context, sheet, tick, 1.15);
        }
    }

    private void DrawGlyph(DrawingContext context, IBrush sheet, IBrush tick, double thickness)
    {
        context.DrawGeometry(null, CreatePen(sheet, thickness), ListGeometry);
        if (Active)
        {
            context.DrawGeometry(null, CreatePen(tick, thickness * 1.45), CheckGeometry);
        }
    }

    private static IBrush GlyphOnPlate(IBrush plate)
    {
        if (plate is not ISolidColorBrush { Color: var c })
        {
            return Brushes.White;
        }

        var luminance = ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255;
        return luminance > PlateDarkGlyphLuminance ? DarkGlyph : Brushes.White;
    }

    private static Pen CreatePen(IBrush brush, double thickness) =>
        new(brush, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
}

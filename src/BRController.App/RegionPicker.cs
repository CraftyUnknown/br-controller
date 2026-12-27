using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace BRController.App;

/// <summary>Shows a picture, zoomed with the mouse wheel, on which a box can be dragged.</summary>
public sealed class RegionPicker : Control
{
    public static readonly StyledProperty<Bitmap?> PictureProperty = AvaloniaProperty.Register<RegionPicker, Bitmap?>(nameof(Picture));
    /// <summary>The box in pixels of the picture.</summary>
    public static readonly StyledProperty<Rect> BoxProperty = AvaloniaProperty.Register<RegionPicker, Rect>(nameof(Box), defaultBindingMode: BindingMode.TwoWay);

    public Bitmap? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public Rect Box { get => GetValue(BoxProperty); set => SetValue(BoxProperty, value); }

    private static readonly IPen Outline = new Pen(Brush.Parse("#FFC629"), 2);
    private double _zoom = 1;
    private Point _corner; // picture pixel at the top left of the view
    private Point? _from;
    private Rect _drag;

    static RegionPicker() => AffectsRender<RegionPicker>(PictureProperty, BoxProperty);

    public RegionPicker() => (ClipToBounds, Cursor) = (true, new Cursor(StandardCursorType.Cross));

    private double Scale(Bitmap p) => _zoom * Math.Min(Bounds.Width / p.PixelSize.Width, Bounds.Height / p.PixelSize.Height);

    private Point ToPicture(Point view, Bitmap p)
    {
        var at = view / Scale(p) + _corner;
        return new(Math.Clamp(at.X, 0, p.PixelSize.Width), Math.Clamp(at.Y, 0, p.PixelSize.Height));
    }

    private Rect ToView(Rect box, Bitmap p) => new((box.TopLeft - _corner) * Scale(p), box.Size * Scale(p));

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PictureProperty) (_zoom, _corner, _from) = (1, default, null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Picture is not { } p) return;
        e.Handled = true;
        var view = e.GetPosition(this);
        var at = view / Scale(p) + _corner;
        _zoom = Math.Clamp(_zoom * Math.Pow(1.25, e.Delta.Y), 1, 20);
        // Keep the pixel under the pointer where it is, without leaving the picture.
        var corner = at - view / Scale(p);
        _corner = new(
            Math.Clamp(corner.X, 0, Math.Max(0, p.PixelSize.Width - Bounds.Width / Scale(p))),
            Math.Clamp(corner.Y, 0, Math.Max(0, p.PixelSize.Height - Bounds.Height / Scale(p))));
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Picture is not { } p || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _from = ToPicture(e.GetPosition(this), p);
        _drag = new(_from.Value, _from.Value);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_from is not { } from || Picture is not { } p) return;
        _drag = new Rect(from, ToPicture(e.GetPosition(this), p)).Normalize();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_from is null) return;
        _from = null;
        if (_drag.Width >= 10 && _drag.Height >= 20) Box = _drag; // anything smaller was a stray click
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Picture is not { } p) return;
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size)); // makes the empty border clickable too
        context.DrawImage(p, ToView(new(0, 0, p.PixelSize.Width, p.PixelSize.Height), p));
        context.DrawRectangle(Outline, ToView(_from is null ? Box : _drag, p));
    }
}

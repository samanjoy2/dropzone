using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dropzone.Model;

namespace Dropzone.UI;

/// <summary>One lightweight visual that shows an item's thumbnail, icon or text excerpt.</summary>
public sealed class ThumbView : FrameworkElement
{
    private static readonly Typeface Icons = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Body = new("Segoe UI");

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(ThumbView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) =>
        {
            if (e.OldValue is null && e.NewValue is not null)
                ((ThumbView)d).BeginAnimation(FadeProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }));

    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(ShelfItem), typeof(ThumbView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty FadeProperty = DependencyProperty.Register("Fade", typeof(double), typeof(ThumbView),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public ShelfItem? Item { get => (ShelfItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    public ThumbView()
    {
        Loaded += (_, _) => Theme.Changed += InvalidateVisual;
        Unloaded += (_, _) => Theme.Changed -= InvalidateVisual;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Item is not { } item || ActualWidth < 4) return;
        var box = new Rect(RenderSize);
        double fade = (double)GetValue(FadeProperty);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (Source is { } image)
        {
            dc.PushOpacity(fade);
            if (item.Category is Category.Images or Category.Media)
            {
                var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                brush.Freeze();
                dc.DrawRoundedRectangle(brush, null, box, 8, 8);
            }
            else
            {
                double k = Math.Min(box.Width / image.Width, box.Height / image.Height);
                double w = image.Width * k, h = image.Height * k;
                dc.DrawImage(image, new Rect((box.Width - w) / 2, (box.Height - h) / 2, w, h));
            }
            dc.Pop();
            return;
        }

        dc.DrawRoundedRectangle(Theme.Get("Control"), null, box, 8, 8);
        if (item.Kind == ItemKind.Text && box.Height > 50 && item.Text is { Length: > 0 } text)
        {
            var excerpt = Text(text.Length > 300 ? text[..300] : text, Body, 9.5, Theme.Get("InkDim"), dpi);
            excerpt.MaxTextWidth = box.Width - 14;
            excerpt.MaxTextHeight = box.Height - 12;
            excerpt.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(excerpt, new Point(7, 6));
            return;
        }
        var glyph = Text(item.Glyph, Icons, Math.Min(box.Height * 0.46, 30), Theme.Get("Ink"), dpi);
        dc.DrawText(glyph, new Point((box.Width - glyph.Width) / 2, (box.Height - glyph.Height) / 2));
    }

    private static FormattedText Text(string s, Typeface face, double size, Brush brush, double dpi) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dpi);
}

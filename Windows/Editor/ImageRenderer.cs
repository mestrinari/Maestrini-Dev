using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MaestriniDev.Windows;

internal static class ImageRenderer
{
    private static readonly ConcurrentDictionary<string, SolidColorBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush Brush(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("Cor inválida: vazio. Use #RRGGBB ou transparent.");
        var key = value.Trim();
        if (BrushCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(key));
            brush.Freeze();
            BrushCache[key] = brush;
            return brush;
        }
        catch { throw new InvalidOperationException($"Cor inválida: {value}. Use #RRGGBB ou transparent."); }
    }
    public static BitmapSource Raster(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }
    public static BitmapSource Render(ImageDocument document, Func<string, BitmapSource> bitmap, bool overlay,
        double scale = 1, CancellationToken cancellationToken = default)
    {
        int width = Math.Max(1, (int)Math.Round(document.Width * scale)), height = Math.Max(1, (int)Math.Round(document.Height * scale));
        var transform = new ScaleTransform((double)width / document.Width, (double)height / document.Height);
        BitmapSource? composed = null; var batch = new List<ImageItem>(); bool first = true;
        void Flush()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = composed;
            composed = Raster(width, height, dc =>
            {
                if (previous != null) dc.DrawImage(previous, new Rect(0, 0, width, height));
                dc.PushTransform(transform);
                if (previous == null && first && document.BaseAsset != null) dc.DrawImage(bitmap(document.BaseAsset), new Rect(0, 0, document.Width, document.Height));
                foreach (var item in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    DrawItem(dc, item, bitmap);
                }
                dc.Pop();
            });
            first = false; batch.Clear();
        }
        foreach (var item in document.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Kind != "Eraser") { batch.Add(item); continue; }
            Flush();
            var mask = Raster(width, height, dc => { dc.PushTransform(transform); dc.PushOpacity(item.EraserDensity); DrawStroke(dc, item, Brushes.Black); dc.Pop(); dc.Pop(); });
            int stride = width * 4;
            int totalBytes = stride * height;
            byte[] pixels = ArrayPool<byte>.Shared.Rent(totalBytes);
            byte[] coverage = ArrayPool<byte>.Shared.Rent(totalBytes);
            try
            {
                composed!.CopyPixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
                mask.CopyPixels(new Int32Rect(0, 0, width, height), coverage, stride, 0);
                for (int i = 0; i < totalBytes; i += 4)
                {
                    int erased = coverage[i + 3];
                    if (erased == 0) continue;
                    int remaining = 255 - erased;
                    pixels[i] = (byte)((pixels[i] * remaining + 127) / 255);
                    pixels[i + 1] = (byte)((pixels[i + 1] * remaining + 127) / 255);
                    pixels[i + 2] = (byte)((pixels[i + 2] * remaining + 127) / 255);
                    pixels[i + 3] = (byte)((pixels[i + 3] * remaining + 127) / 255);
                }
                composed = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
                composed.Freeze();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(pixels);
                ArrayPool<byte>.Shared.Return(coverage);
            }
        }
        Flush(); if (!overlay) return composed!;
        var result = composed;
        return Raster(width, height, dc =>
        {
            dc.DrawImage(result, new Rect(0, 0, width, height));
            dc.PushTransform(transform);
            DrawTracking(dc, document, cancellationToken);
            dc.Pop();
        });
    }
    private static void DrawStroke(DrawingContext dc, ImageItem item, Brush color)
    {
        if (item.Points.Count < 2) return;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open()) { context.BeginFigure(new Point(item.Points[0].X, item.Points[0].Y), false, false); context.PolyLineTo(item.Points.Skip(1).Select(p => new Point(p.X, p.Y)).ToArray(), true, false); }
        geometry.Freeze(); dc.DrawGeometry(null, new Pen(color, item.StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geometry);
    }
    private static void DrawItem(DrawingContext dc, ImageItem item, Func<string, BitmapSource> bitmap)
    {
        dc.PushOpacity(item.ObjectOpacity);
        if (item.Kind == "Pen") { DrawStroke(dc, item, Brush(item.Color)); dc.Pop(); return; }
        var center = ImageGeometry.Center(item); dc.PushTransform(new RotateTransform(item.Rotation, center.X, center.Y));
        if (item.Kind == "Image" && item.Asset != null) dc.DrawImage(bitmap(item.Asset), new Rect(item.X, item.Y, item.Width, item.Height));
        else if (item.Kind == "Text") dc.DrawText(ImageGeometry.Text(item), new Point(item.X, item.Y));
        else if (item.Kind is "Rectangle" or "Circle" or "Triangle" or "Line")
        {
            var shape = ImageGeometry.Shape(item);
            if (item.Kind != "Line")
            {
                dc.PushOpacity(item.Opacity); dc.DrawGeometry(Brush(item.Fill), null, shape); dc.Pop();
            }
            dc.PushOpacity(item.BorderOpacity);
            dc.DrawGeometry(null, new Pen(Brush(item.Color), item.StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, shape);
            dc.Pop();
        }
        dc.Pop(); dc.Pop();
    }
    private static FormattedText Label(string text, double size, Brush brush, bool bold = false) => new(text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, brush, 1);
    private static void DrawTracking(DrawingContext dc, ImageDocument document, CancellationToken cancellationToken)
    {
        if (document.Steps.Count == 0)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        var itemsByStep = document.TrackedItemsByStep();
        var steps = document.Steps.Where(step => itemsByStep.Contains(step.Id)).ToList();
        if (steps.Count == 0)
            return;

        double font = Math.Clamp(document.Width / 85d, 11, 20), radius = Math.Max(9, font * .9), padding = Math.Min(font, Math.Min(document.Width, document.Height) / 8d);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, document.Width, document.Height)));
        var markerBorder = new Pen(Brushes.White, 2);
        for (int index = 0; index < steps.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var step = steps[index];
            var color = Brush(step.Color);
            var number = Label((index + 1).ToString(), font, Brushes.White, true);
            foreach (var item in itemsByStep[step.Id])
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bounds = ImageGeometry.Bounds(item);
                var x = Math.Clamp(bounds.X, 0, document.Width);
                var y = Math.Clamp(bounds.Y, 0, document.Height);
                dc.DrawEllipse(color, markerBorder, new Point(x, y), radius, radius);
                dc.DrawText(number, new Point(x - number.Width / 2, y - number.Height / 2));
            }
        }
        double width = Math.Max(1, Math.Min(document.Width - padding * 2, Math.Max(240, document.Width * .4)));
        var panel = new Rect(Math.Max(0, document.Width - width - padding), padding, width, Math.Max(1, document.Height - padding * 2));
        var rows = steps.Select((s, index) => Label($"{index + 1}. {s.Label}\n{s.Description}", font, Brushes.White)).ToList();
        foreach (var row in rows) row.MaxTextWidth = Math.Max(1, width - padding * 2);
        panel.Height = Math.Min(panel.Height, rows.Sum(row => row.Height + padding) + font * 2 + padding * 2);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 10, 15, 30)), null, panel, 4, 4); dc.PushClip(new RectangleGeometry(panel));
        var title = Label("RASTREAMENTO DA EDIÇÃO", font, Brushes.White, true); title.MaxTextWidth = Math.Max(1, width - padding * 2);
        dc.DrawText(title, new Point(panel.X + padding, panel.Y + padding)); double cursor = panel.Y + padding + title.Height + padding;
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dc.DrawText(row, new Point(panel.X + padding, cursor));
            cursor += row.Height + padding;
        }
        dc.Pop(); dc.Pop();
    }
}


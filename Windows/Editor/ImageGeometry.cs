using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MaestriniDev.Windows;

internal static class ImageGeometry
{
    public static FormattedText Text(ImageItem item) => new(item.Text.Length == 0 ? " " : item.Text, CultureInfo.GetCultureInfo("pt-BR"), FlowDirection.LeftToRight, new Typeface(new FontFamily(item.FontFamily), FontStyles.Normal, item.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), item.FontSize, ImageRenderer.Brush(item.TextColor ?? item.Color), 1);
    public static Rect Bounds(ImageItem item)
    {
        if (item.Kind == "Text") { var text = Text(item); return new Rect(item.X, item.Y, Math.Max(1, text.WidthIncludingTrailingWhitespace), Math.Max(1, text.Height)); }
        if (item.Kind is "Pen" or "Eraser" && item.Points.Count > 0) { double x = item.Points.Min(p => p.X), y = item.Points.Min(p => p.Y); return new Rect(x, y, Math.Max(1, item.Points.Max(p => p.X) - x), Math.Max(1, item.Points.Max(p => p.Y) - y)); }
        return new Rect(item.X, item.Y, Math.Max(0, item.Width), Math.Max(0, item.Height));
    }
    public static Point Center(ImageItem item) { var r = Bounds(item); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
    public static Point Rotate(Point p, Point center, double degrees) => new RotateTransform(degrees, center.X, center.Y).Transform(p);
    public static Point[] Handles(ImageItem item, double offset)
    {
        var r = Bounds(item); var c = Center(item);
        Point[] points = [r.TopLeft, new(c.X, r.Top), r.TopRight, new(r.Right, c.Y), r.BottomRight, new(c.X, r.Bottom), r.BottomLeft, new(r.Left, c.Y), new(c.X, r.Top - offset)];
        return points.Select(p => Rotate(p, c, item.Rotation)).ToArray();
    }
    public static Geometry Shape(ImageItem item)
    {
        var r = new Rect(item.X, item.Y, item.Width, item.Height);
        if (item.Kind == "Circle") return new EllipseGeometry(r);
        if (item.Kind == "Line") return new LineGeometry(item.LineReverse ? r.BottomLeft : r.TopLeft, item.LineReverse ? r.TopRight : r.BottomRight);
        if (item.Kind == "Triangle")
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(r.X + r.Width / 2, r.Top), true, true);
                context.LineTo(r.BottomRight, true, false);
                context.LineTo(r.BottomLeft, true, false);
            }
            geometry.Freeze();
            return geometry;
        }
        return new RectangleGeometry(r);
    }

    public static void DrawBounds(ImageItem item, Point start, Point end)
    {
        if (item.Kind == "Circle")
        {
            var size = Math.Max(Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));
            end = new Point(start.X + (end.X < start.X ? -size : size), start.Y + (end.Y < start.Y ? -size : size));
        }
        var rect = new Rect(start, end);
        item.X = rect.X; item.Y = rect.Y; item.Width = rect.Width; item.Height = rect.Height;
        item.LineReverse = (end.X - start.X) * (end.Y - start.Y) < 0;
    }

    public static void ApplyItemGesture(ImageItem item, ImageItem? original, string gesture, int handle,
        Point start, Point position, bool snapRotation)
    {
        if (gesture == "draw")
        {
            if (item.Kind is "Pen" or "Eraser")
            {
                var last = item.Points[^1];
                if ((position - new Point(last.X, last.Y)).Length >= 0.5)
                    item.Points.Add(new ImagePoint(position.X, position.Y));
            }
            else
            {
                DrawBounds(item, start, position);
            }

            return;
        }

        if (original is null)
            return;

        var delta = position - start;
        if (delta.Length <= 0.01)
        {
            RestoreTransform(item, original);
            return;
        }

        switch (gesture)
        {
            case "move":
                item.X = original.X + delta.X;
                item.Y = original.Y + delta.Y;
                if (original.Points.Count > 0)
                    item.Points = original.Points.Select(point => new ImagePoint(point.X + delta.X, point.Y + delta.Y)).ToList();
                break;
            case "rotate":
                var center = Center(original);
                var startAngle = Math.Atan2(start.Y - center.Y, start.X - center.X);
                var endAngle = Math.Atan2(position.Y - center.Y, position.X - center.X);
                var angle = original.Rotation + (endAngle - startAngle) * 180 / Math.PI;
                if (snapRotation)
                    angle = Math.Round(angle / 5) * 5;
                item.Rotation = (angle % 360 + 360) % 360;
                break;
            case "resize":
                Resize(item, original, handle, delta);
                break;
        }
    }

    public static bool IsCompletedDrawing(ImageItem item) => item.Kind switch
    {
        "Rectangle" or "Circle" or "Triangle" => item.Width >= 2 && item.Height >= 2,
        "Line" => Math.Max(item.Width, item.Height) >= 2,
        "Pen" or "Eraser" => item.Points.Count >= 2,
        _ => true
    };

    public static bool FinishTransform(ImageItem item, ImageItem? original)
    {
        if (original is null)
            return false;

        const double tolerance = 0.000001;
        if (Math.Abs(item.X - original.X) > tolerance || Math.Abs(item.Y - original.Y) > tolerance ||
            Math.Abs(Math.IEEERemainder(item.Rotation - original.Rotation, 360)) > tolerance ||
            Math.Abs(item.FontSize - original.FontSize) > tolerance ||
            (item.Kind != "Text" && (Math.Abs(item.Width - original.Width) > tolerance ||
                                     Math.Abs(item.Height - original.Height) > tolerance)))
            return true;

        RestoreTransform(item, original);
        return false;
    }

    private static void RestoreTransform(ImageItem item, ImageItem original)
    {
        item.X = original.X;
        item.Y = original.Y;
        item.Width = original.Width;
        item.Height = original.Height;
        item.Rotation = original.Rotation;
        item.FontSize = original.FontSize;
        if (original.Points.Count > 0)
            item.Points = [.. original.Points];
    }

    public static bool Hit(ImageItem item, Point p, double tolerance)
    {
        if (item.Kind is "Pen" or "Eraser")
        {
            for (int n = 1; n < item.Points.Count; n++)
            {
                var a = new Point(item.Points[n - 1].X, item.Points[n - 1].Y); var b = new Point(item.Points[n].X, item.Points[n].Y);
                var v = b - a; var t = v.LengthSquared == 0 ? 0 : Math.Clamp(Vector.Multiply(p - a, v) / v.LengthSquared, 0, 1);
                if ((p - (a + v * t)).Length <= tolerance + item.StrokeWidth / 2) return true;
            }
            return false;
        }
        var local = Rotate(p, Center(item), -item.Rotation);
        if (item.Kind is "Line" or "Circle" or "Triangle")
        {
            var shape = Shape(item);
            return (item.Kind != "Line" && shape.FillContains(local)) || shape.StrokeContains(new Pen(Brushes.Black, item.StrokeWidth + tolerance * 2), local);
        }
        var r = Bounds(item); r.Inflate(tolerance, tolerance); return r.Contains(local);
    }
    public static void Resize(ImageItem item, ImageItem original, int handle, Vector delta)
    {
        var r = Bounds(original); var d = new RotateTransform(-original.Rotation).Value.Transform(delta);
        bool left = handle is 0 or 6 or 7, right = handle is 2 or 3 or 4, top = handle is 0 or 1 or 2, bottom = handle is 4 or 5 or 6;
        double width = Math.Max(5, r.Width + (left ? -d.X : right ? d.X : 0)), height = Math.Max(5, r.Height + (top ? -d.Y : bottom ? d.Y : 0));
        if (item.Kind == "Text") { double ratio = top || bottom ? height / r.Height : width / Math.Max(1, r.Width); item.FontSize = Math.Clamp(original.FontSize * ratio, 10, 200); var measured = Text(item); width = Math.Max(1, measured.WidthIncludingTrailingWhitespace); height = measured.Height; }
        var centerShift = new Vector(left ? (r.Width - width) / 2 : right ? (width - r.Width) / 2 : 0, top ? (r.Height - height) / 2 : bottom ? (height - r.Height) / 2 : 0);
        var newCenter = Center(original) + new RotateTransform(original.Rotation).Value.Transform(centerShift);
        item.X = newCenter.X - width / 2; item.Y = newCenter.Y - height / 2; item.Width = width; item.Height = height;
    }
}


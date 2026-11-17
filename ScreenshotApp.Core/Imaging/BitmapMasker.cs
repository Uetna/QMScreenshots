using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Core.Imaging;

/// <summary>
/// Применяет к снимку маску-полигон: пиксели вне контура становятся прозрачными.
/// Используется произвольной формой выделения.
/// </summary>
public static class BitmapMasker
{
    /// <summary>
    /// Возвращает копию снимка, в которой видимы только пиксели внутри полигона.
    /// Полигон задан в координатах изображения; заливка — even-odd (scanline).
    /// </summary>
    public static CapturedImage ApplyMask(CapturedImage source, IReadOnlyList<PixelPoint> polygon)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(polygon);

        if (polygon.Count < 3)
        {
            throw new ArgumentException("Для маски нужно не менее трёх точек.", nameof(polygon));
        }

        var width = source.Width;
        var height = source.Height;
        var target = new byte[source.Pixels.Length];

        var edges = BuildEdges(polygon);
        var intersections = new List<double>(edges.Count);

        for (var y = 0; y < height; y++)
        {
            var scanY = y + 0.5;
            intersections.Clear();

            foreach (var edge in edges)
            {
                if ((edge.Y1 <= scanY && scanY < edge.Y2) || (edge.Y2 <= scanY && scanY < edge.Y1))
                {
                    var t = (scanY - edge.Y1) / (edge.Y2 - edge.Y1);
                    intersections.Add(edge.X1 + t * (edge.X2 - edge.X1));
                }
            }

            if (intersections.Count < 2)
            {
                continue;
            }

            intersections.Sort();

            for (var index = 0; index + 1 < intersections.Count; index += 2)
            {
                // Пиксель попадает в контур, если его центр (x + 0.5) лежит между границами.
                var start = (int)Math.Ceiling(intersections[index] - 0.5);
                var end = (int)Math.Ceiling(intersections[index + 1] - 0.5);

                start = Math.Clamp(start, 0, width);
                end = Math.Clamp(end, 0, width);

                if (end <= start)
                {
                    continue;
                }

                var byteCount = (end - start) * 4;
                Buffer.BlockCopy(
                    source.Pixels,
                    (y * width + start) * 4,
                    target,
                    (y * width + start) * 4,
                    byteCount);
            }
        }

        return new CapturedImage(width, height, source.DpiX, source.DpiY, target, hasTransparency: true);
    }

    private static List<Edge> BuildEdges(IReadOnlyList<PixelPoint> polygon)
    {
        var edges = new List<Edge>(polygon.Count);

        for (var index = 0; index < polygon.Count; index++)
        {
            var current = polygon[index];
            var next = polygon[(index + 1) % polygon.Count];
            if (current.Y == next.Y)
            {
                continue;
            }

            edges.Add(new Edge(current.X, current.Y, next.X, next.Y));
        }

        return edges;
    }

    private readonly record struct Edge(double X1, double Y1, double X2, double Y2);
}

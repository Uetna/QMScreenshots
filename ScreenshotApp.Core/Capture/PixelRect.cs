namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Прямоугольник в физических пикселях экрана.
/// </summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public static readonly PixelRect Empty = new(0, 0, 0, 0);

    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static PixelRect FromEdges(int left, int top, int right, int bottom)
    {
        var x = Math.Min(left, right);
        var y = Math.Min(top, bottom);
        var width = Math.Abs(right - left);
        var height = Math.Abs(bottom - top);
        return new PixelRect(x, y, width, height);
    }

    public PixelRect Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);

    public PixelRect Intersect(PixelRect other)
    {
        var left = Math.Max(X, other.X);
        var top = Math.Max(Y, other.Y);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);

        if (right <= left || bottom <= top)
        {
            return Empty;
        }

        return new PixelRect(left, top, right - left, bottom - top);
    }

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public override string ToString() => $"({X},{Y}) {Width}×{Height}";
}

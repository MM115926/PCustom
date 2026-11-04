namespace PCustom.Core.Shell;

/// <summary>
/// Press-move-release on the move handle, in physical pixels. A press that never travels more than
/// the threshold from where it started is a click; once it does, it is a drag for the rest of the
/// gesture, even if the cursor comes back. While dragging, the handle keeps the point that was
/// grabbed under the cursor, as a fraction of its size so it survives a size change (e.g. crossing
/// onto a monitor with another scale).
/// </summary>
public sealed class DragGesture
{
    private readonly int _thresholdPx;
    private PixelPoint _start;
    private double _grabX;
    private double _grabY;

    public DragGesture(int thresholdPx) => _thresholdPx = Math.Max(0, thresholdPx);

    public bool IsActive { get; private set; }

    public bool IsDragging { get; private set; }

    /// <summary>Starts a gesture at <paramref name="cursor"/> pressed on <paramref name="handle"/>.</summary>
    public void Begin(PixelPoint cursor, PixelRect handle)
    {
        IsActive = true;
        IsDragging = false;
        _start = cursor;
        _grabX = Fraction(cursor.X, handle.Left, handle.Right);
        _grabY = Fraction(cursor.Y, handle.Top, handle.Bottom);
    }

    /// <summary>Feeds a cursor sample. Returns true while the gesture is a drag.</summary>
    public bool Move(PixelPoint cursor)
    {
        if (!IsActive) return false;
        if (!IsDragging)
        {
            long dx = cursor.X - _start.X;
            long dy = cursor.Y - _start.Y;
            IsDragging = dx * dx + dy * dy > (long)_thresholdPx * _thresholdPx;
        }
        return IsDragging;
    }

    /// <summary>
    /// Ends the gesture with a final cursor sample. Returns true when it was a drag, false for a click
    /// (or when no gesture was active).
    /// </summary>
    public bool End(PixelPoint cursor)
    {
        if (!IsActive) return false;
        var dragged = Move(cursor);
        Cancel();
        return dragged;
    }

    public void Cancel()
    {
        IsActive = false;
        IsDragging = false;
    }

    /// <summary>A <paramref name="widthPx"/> x <paramref name="heightPx"/> handle placed so the grabbed point sits under <paramref name="cursor"/>.</summary>
    public PixelRect HandleAt(PixelPoint cursor, int widthPx, int heightPx)
    {
        var left = cursor.X - (int)Math.Round(_grabX * widthPx, MidpointRounding.AwayFromZero);
        var top = cursor.Y - (int)Math.Round(_grabY * heightPx, MidpointRounding.AwayFromZero);
        return new PixelRect(left, top, left + widthPx, top + heightPx);
    }

    private static double Fraction(int v, int from, int toExclusive) =>
        toExclusive <= from ? 0.5 : Math.Clamp((double)(v - from) / (toExclusive - from), 0, 1);
}

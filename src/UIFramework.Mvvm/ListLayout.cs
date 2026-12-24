namespace UIFramework.Mvvm;

/// <summary>Visible [First, End) and buffered [Start, Limit) item indices.</summary>
public readonly struct ListRange
{
    public int First { get; }
    public int End { get; }
    public int Start { get; }
    public int Limit { get; }
    public float Extent { get; }
    public float Offset { get; }

    internal ListRange(int first, int end, int start, int limit, float extent, float offset)
    {
        First = first;
        End = end;
        Start = start;
        Limit = limit;
        Extent = extent;
        Offset = offset;
    }
}

/// <summary>Fixed cells in content pixels. Lanes count columns for vertical lists and rows for horizontal lists.</summary>
public readonly struct ListLayout
{
    private readonly int _lanes, _buffer;
    private readonly float _left, _top, _trailing;
    private readonly double _stepX, _stepY;

    public float Width { get; }
    public float Height { get; }
    public bool Horizontal { get; }
    public int Budget { get; }

    public ListLayout(float width, float height, int lanes = 1, bool horizontal = false,
        float spacingX = 0, float spacingY = 0, float left = 0, float top = 0,
        float right = 0, float bottom = 0, int buffer = 1, int budget = 32)
    {
        if (!float.IsFinite(width) || width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (!float.IsFinite(height) || height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (lanes < 1) throw new ArgumentOutOfRangeException(nameof(lanes));
        if (budget < 1) throw new ArgumentOutOfRangeException(nameof(budget));
        if (buffer < 0) throw new ArgumentOutOfRangeException(nameof(buffer));
        Nonnegative(spacingX, nameof(spacingX));
        Nonnegative(spacingY, nameof(spacingY));
        Nonnegative(left, nameof(left));
        Nonnegative(top, nameof(top));
        Nonnegative(right, nameof(right));
        Nonnegative(bottom, nameof(bottom));
        Width = width;
        Height = height;
        Horizontal = horizontal;
        Budget = budget;
        _lanes = lanes;
        _buffer = buffer;
        _stepX = (double)width + spacingX;
        _stepY = (double)height + spacingY;
        _left = left;
        _top = top;
        _trailing = horizontal ? right : bottom;
    }

    private static void Nonnegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(name);
    }

    public (float X, float Y) Position(int index)
    {
        if (_lanes == 0) throw new InvalidOperationException("List layout is uninitialized.");
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        int line = index / _lanes, lane = index % _lanes;
        return ((float)(_left + (Horizontal ? line : lane) * _stepX),
            (float)(_top + (Horizontal ? lane : line) * _stepY));
    }

    public ListRange Range(int count, float offset, float viewport)
    {
        if (_lanes == 0) throw new InvalidOperationException("List layout is uninitialized.");
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (!float.IsFinite(offset)) throw new ArgumentOutOfRangeException(nameof(offset));
        Nonnegative(viewport, nameof(viewport));
        if (count == 0) return default;

        int lines = (count - 1) / _lanes + 1;
        double step = Horizontal ? _stepX : _stepY;
        double size = Horizontal ? Width : Height;
        double leading = Horizontal ? _left : _top;
        double content = (lines - 1) * step + size + _trailing;
        var extent = (float)(leading + content);
        var maximum = Math.Max(0, extent - viewport);
        offset = Math.Clamp(offset, 0, maximum);
        if (viewport == 0) return new ListRange(0, 0, 0, 0, extent, offset);

        // Recover the exact line when a pixel offset came from Position or the scroll limit.
        double origin = offset - leading;
        double aligned = Math.Round(origin / step) * step;
        if (offset > 0 && offset == maximum) origin = content - viewport;
        else if ((float)(leading + aligned) == offset) origin = aligned;

        // A cell must end after the viewport starts and start before the viewport ends.
        int first = (int)Math.Clamp(Math.Floor((origin + step - size) / step), 0, lines);
        int end = (int)Math.Clamp(Math.Ceiling((origin + viewport) / step), 0, lines);
        int lanes = _lanes;
        int Index(long line)
        {
            return (int)Math.Min(count, line * lanes);
        }
        return new ListRange(Index(first), Index(end), Index(Math.Max(0, first - _buffer)),
            Index((long)end + _buffer), extent, offset);
    }

    public float ScrollTo(int index, int count, float viewport)
    {
        if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(nameof(index));
        var position = Position(index);
        return Range(count, Horizontal ? position.X : position.Y, viewport).Offset;
    }
}

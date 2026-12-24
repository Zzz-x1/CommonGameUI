using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class ListLayoutTests
{
    [Fact]
    public void EmptyOrCollapsedViewportHasNoActiveRows()
    {
        var layout = new ListLayout(40, 10, top: 5, bottom: 7);
        var empty = layout.Range(0, 99, 20);
        Assert.Equal((0, 0, 0, 0, 0f, 0f), (empty.First, empty.End, empty.Start, empty.Limit, empty.Extent, empty.Offset));
        var collapsed = layout.Range(9, 40, 0);
        Assert.Equal((0, 0, 0, 0, 102f), (collapsed.First, collapsed.End, collapsed.Start, collapsed.Limit, collapsed.Extent));
    }

    [Theory]
    [InlineData(-1, 0, 2, 0, 4, 0)]
    [InlineData(5, 0, 3, 0, 5, 5)]
    [InlineData(20, 2, 4, 0, 6, 20)]
    [InlineData(50000, 5000, 5002, 4998, 5004, 50000)]
    [InlineData(200000, 9998, 10000, 9996, 10000, 99980)]
    public void ExactAndPartialLinesUseAnExclusiveEnd(float scroll, int first, int end, int start, int limit, float offset)
    {
        var range = new ListLayout(40, 10, buffer: 2).Range(10000, scroll, 20);
        Assert.Equal((first, end, start, limit, offset), (range.First, range.End, range.Start, range.Limit, range.Offset));
        Assert.Equal(100000f, range.Extent);
    }

    [Fact]
    public void PaddingAndGapsNeverCountAsVisible()
    {
        var layout = new ListLayout(20, 10, lanes: 3, spacingX: 2, spacingY: 4, left: 6, top: 8, bottom: 12);
        Assert.Equal((28f, 22f), layout.Position(4));
        var top = layout.Range(8, 0, 8);
        Assert.Equal((0, 0, 0, 3), (top.First, top.End, top.Start, top.Limit));
        var gap = layout.Range(8, 18, 4);
        Assert.Equal((3, 3, 0, 6), (gap.First, gap.End, gap.Start, gap.Limit));
        var span = layout.Range(8, 17, 6);
        Assert.Equal((0, 6, 0, 8), (span.First, span.End, span.Start, span.Limit));
        var bottom = layout.Range(8, 46, 12);
        Assert.Equal((8, 8, 6, 8), (bottom.First, bottom.End, bottom.Start, bottom.Limit));
    }

    [Fact]
    public void HorizontalGridScrollsByColumnAndReclampsWhenResized()
    {
        var layout = new ListLayout(20, 10, 2, horizontal: true, spacingX: 4, spacingY: 3,
            left: 5, top: 6, right: 9, bottom: 7, buffer: 0, budget: 3);
        Assert.Equal((20f, 10f, true, 3), (layout.Width, layout.Height, layout.Horizontal, layout.Budget));
        Assert.Equal((29f, 19f), layout.Position(3));
        Assert.Equal(29f, layout.ScrollTo(3, 7, 30));
        Assert.Equal(76f, layout.ScrollTo(6, 7, 30));
        var last = layout.Range(7, 76, 30);
        Assert.Equal((6, 7, 6, 7, 106f), (last.First, last.End, last.Start, last.Limit, last.Extent));
        var resized = layout.Range(7, 76, 110);
        Assert.Equal((0, 7, 0f), (resized.First, resized.End, resized.Offset));
        Assert.Equal(0f, layout.ScrollTo(6, 7, 110));
    }

    [Fact]
    public void ScrollingToAFractionalCellDoesNotIncludeAnAdjacentSliver()
    {
        var layout = new ListLayout(40, 10.1f, top: 0.3f, buffer: 0);
        for (int i = 0; i < 200; i++)
        {
            var offset = layout.ScrollTo(i, 200, layout.Height);
            var range = layout.Range(200, offset, layout.Height);
            Assert.Equal((i, i + 1), (range.First, range.End));
        }
    }

    [Fact]
    public void LargeCountsAndBuffersCannotWrap()
    {
        var layout = new ListLayout(1, 1, lanes: 2, buffer: int.MaxValue);
        var range = layout.Range(int.MaxValue, 0, 5);
        Assert.Equal((0, 10, 0, int.MaxValue), (range.First, range.End, range.Start, range.Limit));
    }

    [Fact]
    public void InvalidLayoutIsRejectedBeforeComputingARange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(0, 20));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(5, float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(5, 20, lanes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(5, 20, spacingY: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(5, 20, left: float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(5, 20, budget: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(5, 20, buffer: -1));
        var layout = new ListLayout(5, 20);
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.ScrollTo(2, 2, 30));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.Position(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.Range(2, float.NaN, 30));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.Range(-1, 0, 30));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.Range(2, 0, -1));
        Assert.Throws<InvalidOperationException>(() => default(ListLayout).Range(2, 0, 30));
    }
}

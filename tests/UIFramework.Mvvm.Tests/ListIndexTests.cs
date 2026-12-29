using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class ListIndexTests
{
    private sealed record Item(int Id);

    [Fact]
    public void MovesAndReplacementByAnEqualInstanceUseTheLatestReference()
    {
        var index = new ListIndex<Item, int>(static item => item.Id);
        var items = new[] { new Item(11), new Item(20) };
        index.Reset(items);
        var previous = items[0];
        (items[0], items[1]) = (items[1], new Item(11));
        Assert.Same(previous, index[0]);
        index.Reset(items);
        Assert.True(index.TryFind(11, out var position));
        Assert.Equal(1, position);
        Assert.Equal(20, index.Key(0));
        Assert.Same(items[1], index[1]);
        index.Clear();
        Assert.Equal(0, index.Count);
        Assert.False(index.TryFind(11, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Key(0));
    }

    [Fact]
    public void FailedRebuildKeepsTheLastSnapshotAndLaterResetRecovers()
    {
        var failure = new IOException();
        var index = new ListIndex<Item, int>(item => item.Id < 0 ? throw failure : item.Id);
        var old = new Item(1);
        index.Reset([old]);
        Assert.Throws<InvalidOperationException>(() => index.Reset([new(4), new(4)]));
        Assert.Same(failure, Assert.Throws<IOException>(() => index.Reset([new(4), new(-1)])));
        Assert.Equal(1, index.Count);
        Assert.Same(old, index[0]);
        Assert.True(index.TryFind(1, out _));
        Assert.False(index.TryFind(4, out _));
        index.Reset([new(4)]);
        Assert.False(index.TryFind(1, out _));
        Assert.Equal(4, index.Key(0));
    }

    [Fact]
    public void InvalidSourcesFailWithoutPublishingPartialKeys()
    {
        Assert.Throws<ArgumentNullException>(() => new ListIndex<Item, int>(null!));
        var index = new ListIndex<Item, string>(item => item.Id == 0 ? null! : "item");
        Assert.Throws<ArgumentNullException>(() => index.Reset(null!));
        Assert.Throws<InvalidOperationException>(() => index.Reset([new(1), null!]));
        Assert.Throws<InvalidOperationException>(() => index.Reset([new(1), new(0)]));
        Assert.False(index.TryFind("item", out _));
    }

    [Fact]
    public void PatchesReadTheFinalRangeAndRemoveObsoletePositions()
    {
        var reads = new List<int>();
        var index = new ListIndex<Item, int>(item =>
        {
            reads.Add(item.Id);
            return item.Id;
        });
        var items = new ObservableCollection<Item>(Enumerable.Range(0, 6).Select(id => new Item(id)));
        items.CollectionChanged += (_, change) => index.Invalidate(change);
        index.Invalidate();

        void Flush(params int[] expected)
        {
            Assert.Empty(reads);
            index.Refresh(items);
            Assert.Equal(expected, reads);
            reads.Clear();
            Assert.False(index.Dirty);
            Assert.Equal(items.Count, index.Count);
            for (int i = 0; i < items.Count; i++)
            {
                Assert.Same(items[i], index[i]);
                Assert.True(index.TryFind(items[i].Id, out var position));
                Assert.Equal(i, position);
            }
        }

        Flush(0, 1, 2, 3, 4, 5);
        (items[1], items[3]) = (items[3], items[1]);
        Flush(3, 2, 1);
        items.Add(new Item(6));
        Flush(6);
        items.RemoveAt(6);
        Flush();
        Assert.False(index.TryFind(6, out _));
        items.Insert(4, new Item(7));
        Flush(7, 4, 5);
        items.RemoveAt(4);
        items.Move(3, 1);
        Flush(1, 3, 2, 4, 5);
        Assert.False(index.TryFind(7, out _));
        items.Clear();
        items.Add(new Item(8));
        Flush(8);
        Assert.False(index.TryFind(0, out _));
    }

    [Fact]
    public void RangeEventsCoverBothEndsOfMovesAndSizeChangesExtendToTheTail()
    {
        var reads = 0;
        var index = new ListIndex<Item, int>(item =>
        {
            reads++;
            return item.Id;
        });
        var items = Enumerable.Range(0, 8).Select(id => new Item(id)).ToList();
        index.Reset(items);
        void Change(NotifyCollectionChangedEventArgs change, int expectedReads)
        {
            reads = 0;
            index.Invalidate(change);
            index.Refresh(items);
            Assert.Equal(expectedReads, reads);
            for (int i = 0; i < items.Count; i++)
                Assert.Same(items[i], index[i]);
        }

        var pair = items.GetRange(1, 2);
        items.RemoveRange(1, 2);
        items.InsertRange(4, pair);
        Change(new(NotifyCollectionChangedAction.Move, pair, 4, 1), 5);
        items[4] = new Item(10);
        items[5] = new Item(11);
        var replacement = items.GetRange(4, 2);
        Change(new(NotifyCollectionChangedAction.Replace, replacement, pair, 4), 2);
        items.RemoveAt(5);
        Change(new(NotifyCollectionChangedAction.Replace, items.GetRange(4, 1), replacement, 4), 3);
        Assert.False(index.TryFind(11, out _));
        items.Add(new Item(12));
        Change(new(NotifyCollectionChangedAction.Add, items[^1]), items.Count);
    }

    [Fact]
    public void FailedPatchPreservesBothLookupsAndItsRangeUntilCorrected()
    {
        var failure = new IOException();
        var index = new ListIndex<Item, string>(item => item.Id switch
        {
            -1 => throw failure,
            -2 => null!,
            _ => item.Id.ToString()
        });
        var old = new[] { new Item(0), new Item(1), new Item(2), new Item(3) };
        index.Reset(old);
        var items = new ObservableCollection<Item>(old);
        items.CollectionChanged += (_, change) => index.Invalidate(change);
        items[1] = new Item(5);
        foreach (var invalid in new Item[] { new(0), new(3), new(5), new(-2), null! })
        {
            items[2] = invalid;
            Assert.Throws<InvalidOperationException>(() => index.Refresh(items));
            Assert.Same(old[1], index[1]);
            Assert.Same(old[2], index[2]);
            Assert.True(index.TryFind("1", out _));
            Assert.False(index.TryFind("5", out _));
        }
        items[2] = new Item(-1);
        Assert.Same(failure, Assert.Throws<IOException>(() => index.Refresh(items)));
        items[2] = new Item(6);
        index.Refresh(items);
        Assert.Equal("5", index.Key(1));
        Assert.Equal("6", index.Key(2));
        Assert.False(index.TryFind("1", out _));
    }

    [Fact]
    public void LocalMovesDoNotAllocateOrScanTheListAfterWarmup()
    {
        int reads = 0;
        var index = new ListIndex<Item, int>(item =>
        {
            reads++;
            return item.Id;
        });
        var items = Enumerable.Range(0, 10000).Select(id => new Item(id)).ToArray();
        index.Reset(items);
        index.Reset(items);
        var move = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, items[1], 2, 1);
        void Move()
        {
            (items[1], items[2]) = (items[2], items[1]);
            index.Invalidate(move);
            index.Refresh(items);
        }
        Move();
        reads = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
            Move();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1000, reads);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void RebuildingWithIntegerKeysDoesNotAllocateAfterBothSnapshotsAreWarm()
    {
        var index = new ListIndex<Item, int>(static item => item.Id);
        var items = Enumerable.Range(0, 10000).Select(id => new Item(id)).ToArray();
        index.Reset(items);
        index.Reset(items);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
            index.Reset(items);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(index.TryFind(0, out var position));
        Assert.Equal(0, position);
    }

    [Fact]
    public void RepeatedScrollReadsDoNotRecomputeKeysOrAllocate()
    {
        var reads = 0;
        var index = new ListIndex<Item, int>(item => { reads++; return item.Id; });
        var items = Enumerable.Range(0, 10000).Select(id => new Item(id)).ToArray();
        index.Reset(items);
        var layout = new ListLayout(80, 20, buffer: 2);
        int visits = 0;
        void Scroll()
        {
            var range = layout.Range(index.Count, index.Count, 400);
            for (var i = range.Start; i < range.Limit; i++)
                if (index.TryFind(index.Key(i), out var slot) && ReferenceEquals(index[slot], items[i])) visits++;
        }
        Scroll();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
            Scroll();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(10000, reads);
        Assert.Equal(501 * 24, visits);
        Assert.Equal(0, allocated);
    }
}

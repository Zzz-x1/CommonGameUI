using System.Collections;
using System.Collections.Specialized;
using NUnit.Framework;
using UIFramework.Mvvm;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TestTools;

namespace ListLab.Tests
{
    public class RangeAllocation
    {
        [UnityTest]
        public IEnumerator LocalPatchAfterWarmup()
        {
            var data = new ItemVm[100000];
            for (int i = 0; i < data.Length; i++)
                data[i] = new ItemVm(i + 1);
            var spare = new ItemVm(data.Length + 1);
            var replace = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, spare, data[100], 100);
            var move = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, data[101], 102, 101);
            int reads = 0;
            var index = new ListIndex<ItemVm, int>(item =>
            {
                reads++;
                return item.Id;
            });
            index.Reset(data);
            index.Reset(data);
            var counter = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 4);
            try
            {
                yield return null;
                var initial = counter.CurrentValue;
                var probe = new byte[4096];
                Assert.GreaterOrEqual(counter.CurrentValue - initial, 4096);
                System.GC.KeepAlive(probe);
                long total = 0;
                for (int frame = -30; frame < 180; frame++)
                {
                    yield return null;
                    (data[100], spare) = (spare, data[100]);
                    (data[101], data[102]) = (data[102], data[101]);
                    reads = 0;
                    long before = counter.CurrentValue;
                    index.Invalidate(replace);
                    index.Invalidate(move);
                    index.Refresh(data);
                    long bytes = counter.CurrentValue - before;
                    if (frame >= 0)
                        total += bytes;
                    Assert.AreEqual(3, reads);
                    Assert.AreSame(data[100], index[100]);
                    Assert.AreSame(data[101], index[101]);
                    Assert.AreSame(data[102], index[102]);
                    Assert.IsFalse(index.TryFind(spare.Id, out _));
                }
                Debug.Log($"Range patch 100000, 180 iterations, total bytes {total}");
                Assert.Zero(total);
            }
            finally
            {
                counter.Dispose();
            }
        }
    }
}

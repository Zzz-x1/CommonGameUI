using System;
using System.Collections;
using System.Collections.ObjectModel;
using NUnit.Framework;
using UIFramework.Mvvm;
using UnityEngine;
using UnityEngine.TestTools;
using Unity.Profiling;

namespace ListLab.Tests
{
    public class BoxingTests
    {
        [UnityTest]
        public IEnumerator CompareReset()
        {
            var bytes = ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame",4);
            try
            {
                long start = bytes.CurrentValue;
                var sample = new byte[65536];
                long measured = bytes.CurrentValue - start;
                GC.KeepAlive(sample);
                Assert.GreaterOrEqual(measured, 65536L);
                foreach(int n in new[]{ 1000, 10000, 100000 })
                {
                    var index = new ListIndex<ItemVm,int>(item => item.Id);
                    var cached = new ListIndex<ItemVm,string>(item => item.Code);
                    var data = new ObservableCollection<ItemVm>();
                    for (int i = 1; i <= n; i++)
                        data.Add(new ItemVm(i));
                    var integerBytes = new long[11];
                    var stringBytes = new long[11];
                    for (int i = -4; i < integerBytes.Length; i++)
                    {
                        yield return null;
                        long initial = bytes.CurrentValue;
                        index.Reset(data);
                        long mid = bytes.CurrentValue;
                        cached.Reset(data);
                        long end = bytes.CurrentValue;
                        if (i < 0) continue;
                        integerBytes[i] = mid - initial;
                        stringBytes[i] = end - mid;
                    }
                    Array.Sort(integerBytes);
                    Array.Sort(stringBytes);
                    Debug.Log($"Index trial {n} integer {integerBytes[5]} string {stringBytes[5]}");
                }
            }
            finally
            {
                bytes.Dispose();
            }
        }

        [Test]
        public void RejectBadKeys()
        {
            var index = new ListIndex<ItemVm,string>(item => item.Id == 2 ? null : item.Code);
            var a = new ItemVm(1);
            var b = new ItemVm(2);
            index.Reset(new[] { a });
            var ex = Assert.Throws<InvalidOperationException>(() => index.Reset(new[] { a,b }));
            Assert.AreEqual("Null list key at index 1.",ex.Message);
            Assert.Throws<InvalidOperationException>(() => index.Reset(new[] { a,a }));
            Assert.AreSame(a,index[0]);
            Assert.AreEqual(1,index.Count);
            var zero = new ListIndex<ItemVm,int>(item => 0);
            zero.Reset(new[] { a });
            Assert.IsTrue(zero.TryFind(0, out _));
        }
    }
}

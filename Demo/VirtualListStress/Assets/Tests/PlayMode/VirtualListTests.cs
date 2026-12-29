using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using UIFramework.Mvvm;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ListLab.Tests
{
    public sealed class VirtualListTests
    {
        private StressLab _lab;

        private IEnumerator LoadLab(bool cachedKeys = false, bool sampleEachFrame = false)
        {
            // Set the key selector after deserialization and before the scene's Start methods.
            void OnLoaded(Scene scene, LoadSceneMode mode)
            {
                _lab = UnityEngine.Object.FindObjectOfType<StressLab>();
                _lab.UseCachedStringKeys = cachedKeys;
                if (sampleEachFrame) _lab.DashboardSeconds = 0;
            }

            SceneManager.sceneLoaded += OnLoaded;
            try
            {
                yield return SceneManager.LoadSceneAsync("VirtualListStress", LoadSceneMode.Single);
            }
            finally
            {
                SceneManager.sceneLoaded -= OnLoaded;
            }
            Assert.IsNotNull(_lab);
            for (var frame = 0; frame < 240 && !_lab.Ready && _lab.Failure == null; frame++)
                yield return null;
            Assert.IsNull(_lab.Failure);
            Assert.IsTrue(_lab.Ready, "List did not finish initialization.");
            yield return null;
        }

        private static int MetricMarkers()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var phase = Array.Find(loop.subSystemList, system => system.type == typeof(PostLateUpdate));
            int count = 0;
            foreach (var system in phase.subSystemList)
            {
                if (system.type?.FullName == "ListLab.FrameMetrics") count++;
            }
            return count;
        }

        private static double Milliseconds(Text field)
        {
            StringAssert.EndsWith(" ms", field.text);
            return double.Parse(field.text.Substring(0, field.text.Length - 3), CultureInfo.InvariantCulture);
        }

        private void CheckPanel()
        {
            var panel = (RectTransform)_lab.Frame.transform.parent;
            var occupied = new List<Rect>();
            foreach (var text in panel.GetComponentsInChildren<Text>())
            {
                var rect = text.rectTransform;
                Assert.IsFalse(text.raycastTarget, text.name);
                Assert.LessOrEqual(text.preferredWidth, rect.rect.width, text.name);
                Assert.LessOrEqual(text.preferredHeight, rect.rect.height, text.name);
                Rect bounds = rect.rect;
                bounds.position += (Vector2)rect.localPosition;
                Assert.GreaterOrEqual(bounds.xMin, panel.rect.xMin, text.name);
                Assert.GreaterOrEqual(bounds.yMin, panel.rect.yMin, text.name);
                Assert.LessOrEqual(bounds.xMax, panel.rect.xMax, text.name);
                Assert.LessOrEqual(bounds.yMax, panel.rect.yMax, text.name);
                foreach (var previous in occupied)
                    Assert.IsFalse(bounds.Overlaps(previous), text.name);
                occupied.Add(bounds);
            }
        }

        [Test]
        public void FrameAllocationUsesCompletedSamplesOrConsecutiveCalibratedReadings()
        {
            Assert.AreEqual(256L, FrameMetrics.FrameBytes(100, 750, 256));
            Assert.AreEqual(0L, FrameMetrics.FrameBytes(100, 750, 0));
            Assert.AreEqual(650L, FrameMetrics.FrameBytes(100, 750, -1));
            Assert.AreEqual(-1L, FrameMetrics.FrameBytes(750, 100, -1));
            Assert.AreEqual(-1L, FrameMetrics.FrameBytes(-1, 750, -1));
        }

        [UnityTest]
        public IEnumerator DashboardCountsActualReassignmentsAndMeasuresManualDrag()
        {
            yield return LoadLab(sampleEachFrame: true);
            Assert.AreEqual(3, MetricMarkers());
            Assert.AreEqual("0.00", _lab.Recycled.text, "Initial rows are new");
            Assert.AreEqual("-", _lab.Alloc.text);
            var scroll = _lab.List.GetComponent<ScrollRect>();
            int initial = scroll.content.childCount;
            var payload = new byte[16384];
            yield return null;
            GC.KeepAlive(payload);
            var allocation = _lab.FrameAlloc.text.Split(' ');
            Assert.AreEqual(2, allocation.Length, _lab.FrameAlloc.text);
            double bytes = double.Parse(allocation[0], CultureInfo.InvariantCulture);
            if (allocation[1] == "KiB") bytes *= 1024;
            else if (allocation[1] == "MiB") bytes *= 1024 * 1024;
            else Assert.AreEqual("B", allocation[1]);
            Assert.GreaterOrEqual(bytes, payload.Length);

            var pointer = new PointerEventData(_lab.Events)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, scroll.viewport.TransformPoint(scroll.viewport.rect.center))
            };
            scroll.OnInitializePotentialDrag(pointer);
            scroll.OnBeginDrag(pointer);
            pointer.position += Vector2.up * (_lab.Canvas.scaleFactor * 5.25f * _lab.List.CellSize.y);
            scroll.OnDrag(pointer);
            yield return null;
            Assert.Greater(scroll.content.childCount, initial, "The active range should have grown");
            Assert.AreEqual("3.00", _lab.Recycled.text, "Five scrolled rows minus the two buffered rows");
            Assert.Greater(Milliseconds(_lab.Frame), 0);
            Assert.Greater(Milliseconds(_lab.MvvmCpu), 0);
            Assert.Greater(Milliseconds(_lab.CanvasCpu), 0);
            Assert.AreEqual("-", _lab.Alloc.text);
            CheckPanel();
            scroll.OnEndDrag(pointer);
            scroll.StopMovement();
            yield return null;
            Assert.AreEqual("0.00", _lab.Recycled.text, "A stationary frame must not retain the previous count");

            _lab.Top.onClick.Invoke();
            yield return null;
            _lab.Sizes[1].onClick.Invoke();
            yield return null;
            Assert.AreEqual(initial.ToString("F2", CultureInfo.InvariantCulture), _lab.Recycled.text,
                "Replacing an inventory with the same IDs reuses the physical rows");
            Assert.Greater(Milliseconds(_lab.MvvmCpu), 0);
            _lab.enabled = false;
            yield return null;
            Assert.AreEqual(0, MetricMarkers());
            _lab.enabled = true;
            yield return null;
            Assert.AreEqual(3, MetricMarkers());
            Assert.IsNull(_lab.Failure);
        }

        [UnityTest]
        public IEnumerator BenchmarkDisplaysMeasuredWorkAndRestoresManualReadings()
        {
            yield return LoadLab(sampleEachFrame: true);
            _lab.WarmupFrames = 2;
            _lab.SampleFrames = 12;
            _lab.Run.onClick.Invoke();
            bool sawReuse = false;
            for (int i = 0; i < 50 && !sawReuse; i++)
            {
                yield return null;
                if (!_lab.Progress.text.StartsWith("Scroll", StringComparison.Ordinal) ||
                    _lab.Recycled.text == "0.00" || _lab.Alloc.text == "-") continue;
                Assert.Greater(Milliseconds(_lab.MvvmCpu), 0);
                Assert.Greater(Milliseconds(_lab.CanvasCpu), 0);
                StringAssert.EndsWith("B", _lab.Alloc.text);
                StringAssert.EndsWith("B", _lab.FrameAlloc.text);
                CheckPanel();
                sawReuse = true;
            }
            Assert.IsTrue(sawReuse);
            _lab.Run.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.AreEqual("-", _lab.Alloc.text);
            Assert.IsNull(_lab.Failure);
        }

        [UnityTest]
        public IEnumerator ReuseRowsAcrossLongJumpsAndResize()
        {
            yield return LoadLab();
            var list = _lab.List;
            var scroll = list.GetComponent<ScrollRect>();
            var physical = new HashSet<int>();
            Assert.IsNotNull(list.RowPrefab);
            Assert.Greater(list.ViewportSize, list.CellSize.y);
            Assert.IsTrue(list.TryGetItemView(1, out _));
            _lab.Sizes[2].onClick.Invoke();
            yield return null;
            yield return null;
            var limit = Mathf.CeilToInt(list.ViewportSize / (list.CellSize.y + list.Spacing.y)) + 1 + 2 * list.Buffer;
            Assert.Greater(scroll.content.rect.height, 99000 * list.CellSize.y);

            // Native ScrollRect drives these jumps. Keep the framework's ordinary frame delivery.
            for (var step = 0; step < 36; step++)
            {
                var normalized = ((step * 17) % 37) / 36f;
                scroll.verticalNormalizedPosition = normalized;
                yield return null;
                yield return null;
                var range = list.Layout.Range(100000, list.Offset, list.ViewportSize);
                int visited = 0;
                list.ForEachVisibleItem((node, index) =>
                {
                    var row = node.GetRoot().GetComponent<RowDisplay>();
                    int id = index + 1;
                    Assert.AreEqual(range.First + visited++, index);
                    Assert.AreEqual("#" + id.ToString("D6"), row.Index.text);
                    Assert.AreEqual(id * 17 % 101, int.Parse(row.Stock.text));
                    Assert.AreEqual(1000 + id * 37 % 1000, int.Parse(row.Price.text));
                    Assert.IsTrue(row.gameObject.activeInHierarchy);
                    Assert.IsTrue(list.TryGetItemView(id, out var resolved));
                    Assert.AreSame(node, resolved);
                });
                Assert.Greater(visited, 0);
                Assert.AreEqual(range.End - range.First, visited);
                for (var i = 0; i < scroll.content.childCount; i++)
                    physical.Add(scroll.content.GetChild(i).GetInstanceID());
                Assert.LessOrEqual(physical.Count, limit, "Row instances were not reused.");
            }

            _lab.End.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.IsTrue(list.TryGetItemView(100000, out _));
            Assert.IsFalse(list.TryGetItemView(1, out _));
            _lab.Top.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.IsTrue(list.TryGetItemView(1, out var first));
            var display = first.GetRoot().GetComponent<RowDisplay>();
            var previous = display.Stock.text;
            _lab.Live.onClick.Invoke();
            for (int i = 0; i < 12 && previous == display.Stock.text; i++)
                yield return null;
            Assert.AreNotEqual(previous, display.Stock.text);
            _lab.Live.onClick.Invoke();

            _lab.Sizes[0].onClick.Invoke();
            yield return null;
            yield return null;
            _lab.End.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.IsTrue(list.TryGetItemView(1000, out _));
            Assert.IsFalse(list.TryGetItemView(100000, out _));
            Assert.LessOrEqual(scroll.content.childCount, limit);
            Assert.IsNull(_lab.Failure);
            Debug.Log($"36 long jumps used {physical.Count} distinct rows within a {limit}-row limit.");
        }

        [UnityTest]
        public IEnumerator WheelInputAndBenchmarkStopRestoreManualControls()
        {
            yield return LoadLab();
            var scroll = _lab.List.GetComponent<ScrollRect>();
            Assert.IsNotNull(scroll.viewport.GetComponent<RectMask2D>());
            Assert.AreEqual(600f, scroll.viewport.rect.height, 0.01f);
            Assert.AreEqual(868f, scroll.viewport.rect.width, 0.01f);
            _lab.Run.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.IsTrue(_lab.Running);
            Assert.IsFalse(_lab.Live.interactable);
            _lab.Run.onClick.Invoke();
            Assert.IsFalse(_lab.Running);
            Assert.IsTrue(_lab.Live.interactable);
            Assert.IsTrue(_lab.Sizes[1].interactable);
            Assert.IsNull(_lab.Csv);
            _lab.Sizes[1].onClick.Invoke();
            yield return null;
            var wheel = new PointerEventData(_lab.Events) { scrollDelta = new Vector2(0, -4) };
            scroll.OnScroll(wheel);
            yield return null;
            yield return null;
            Assert.Greater(_lab.List.Offset, 0);
            Assert.IsFalse(_lab.List.TryGetItemView(1, out _));
            Assert.IsNull(_lab.Failure);
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator IntegerKeyMatrix()
        {
            for (int run = 1; run <= 3; run++)
                yield return RunMatrix(false, run);
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator CachedStringKeyMatrix()
        {
            for (int run = 1; run <= 3; run++)
                yield return RunMatrix(true, run);
        }

        private IEnumerator RunMatrix(bool cachedKeys, int run)
        {
            yield return LoadLab(cachedKeys);
            if (cachedKeys)
                Assert.IsTrue(_lab.List.TryGetItemView("#000001", out _));
            else
                Assert.IsTrue(_lab.List.TryGetItemView(1, out _));
            _lab.Run.onClick.Invoke();
            Assert.IsTrue(_lab.Running);
            while (_lab.Running && _lab.Failure == null)
                yield return null;

            Assert.IsNull(_lab.Failure);
            Assert.IsNotEmpty(_lab.Csv);
            var lines = _lab.Csv.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(13, lines.Length);
            var phases = new HashSet<string>();
            for (int i = 1; i < lines.Length; i++)
            {
                var fields = lines[i].Split(',');
                Assert.AreEqual(16, fields.Length);
                Assert.IsTrue(phases.Add(fields[0] + "/" + fields[1]));
                Assert.AreEqual(_lab.SampleFrames, int.Parse(fields[2]));
                Assert.GreaterOrEqual(double.Parse(fields[8], CultureInfo.InvariantCulture),
                    double.Parse(fields[7], CultureInfo.InvariantCulture));
                Assert.LessOrEqual(int.Parse(fields[13]), 17);
                // The Editor provides the byte counter. A full setup cannot allocate zero bytes.
                Assert.Greater(long.Parse(fields[15], CultureInfo.InvariantCulture), 0L);
            }
            foreach (int size in new[] { 1000, 10000, 100000 })
                foreach (string phase in new[] { "Idle", "Scroll", "Live", "Churn" })
                    Assert.IsTrue(phases.Contains(size + "/" + phase));
            var results = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Results");
            Directory.CreateDirectory(results);
            string report = cachedKeys ? "CachedStringKeys.csv" : "VirtualListStress.csv";
            Assert.AreEqual(report, Path.GetFileName(_lab.CsvPath));
            Assert.AreEqual(_lab.Csv, File.ReadAllText(_lab.CsvPath));
            StringAssert.Contains(report, _lab.Hint.text);
            Assert.LessOrEqual(_lab.Hint.preferredWidth, _lab.Hint.rectTransform.rect.width);
            File.WriteAllText(Path.Combine(results, report), _lab.Csv);
            File.WriteAllText(Path.Combine(results, $"Run{run}-{report}"), _lab.Csv);
            Debug.Log(_lab.Csv);
        }
    }
}

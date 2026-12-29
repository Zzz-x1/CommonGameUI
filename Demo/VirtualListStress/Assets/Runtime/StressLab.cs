using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UIFramework;
using UIFramework.Mvvm;
using UIFramework.Unity;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ListView = UIFramework.Mvvm.Unity.ListView;
using Stopwatch = System.Diagnostics.Stopwatch;
using UINode = UIFramework.UINode;

namespace ListLab
{
    public sealed class StressLab : MonoBehaviour
    {
        private enum Phase { Idle, Scroll, Live, Churn }

        private static readonly int[] Counts = { 1000, 10000, 100000 };
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        [Header("Benchmark")]
        [Tooltip("Use the cached item code as the list key instead of the integer ID. Applies on scene load.")]
        public bool UseCachedStringKeys;
        [Min(1)] public int WarmupFrames = 30;
        [Min(1)] public int SampleFrames = 180;
        [Min(1)] public int ChangesPerFrame = 100;
        [Min(0.01f), Tooltip("Scroll distance in rows per benchmark frame.")]
        public float RowsPerFrame = 1.25f;
        [Min(0.05f), Tooltip("Seconds between dashboard updates.")]
        public float DashboardSeconds = 0.2f;

        [Header("Scene")]
        public Canvas Canvas;
        public EventSystem Events;
        public ListView List;
        public Button[] Sizes;
        public Button Run, Live, Top, End;
        public Text Status, Count, Range, Pool, Frame, Alloc, Progress, Hint;
        public Text MvvmCpu, CanvasCpu, FrameAlloc, Recycled;
        public Image ProgressFill;

        public bool Ready { get; private set; }
        public bool Running => _benchmark != null;
        public Exception Failure { get; private set; }
        public string Csv { get; private set; }
        private string CsvName => _stringKeys ? "CachedStringKeys.csv" : "VirtualListStress.csv";
        public string CsvPath => Path.Combine(Application.persistentDataPath, CsvName);

        private readonly InventoryVm _inventory = new InventoryVm();
        private ItemVm _spare;
        private MvvmRuntime _runtime;
        private UINode _owner;
        private Task _attachment;
        private ScrollRect _scroll;
        private CanvasGroup _input;
        private IEnumerator _benchmark;
        private bool _stringKeys;
        private bool _live;
        private float _nextDashboard, _progress;
        private readonly FrameMetrics _metrics = new();
        private ProfilerRecorder _allocations;
        private bool _countBytes;
        private long CurrentBytes => _countBytes ? _allocations.CurrentValue : 0;

        private void CalibrateAllocations()
        {
            _allocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 4);
            if (!_allocations.Valid) return;

            // Require a live counter that can see allocations within the same Update.
            long before = _allocations.CurrentValue;
            var probe = new byte[4096];
            _countBytes = _allocations.CurrentValue - before >= probe.Length;
            GC.KeepAlive(probe);
        }

        private void OnEnable()
        {
            _metrics.Attach();
        }

        private void OnDisable()
        {
            _metrics.Detach();
        }

        private void OnDestroy()
        {
            _allocations.Dispose();
        }

        private void Start()
        {
            try
            {
                CalibrateAllocations();
                var ui = UIFramework.Unity.UI.Create(Canvas, Events);
                ui.BindLifetime(gameObject);
                _runtime = ui.GetMvvm();
                _owner = new UINode();
                _scroll = List.GetComponent<ScrollRect>();
                var element = new UIElement((UIHost)ui.Host, (RectTransform)List.transform);
                _input = List.GetComponent<CanvasGroup>();
                _attachment = _owner.AttachAsync(ui.Root, "Inventory", element, initiallyVisible: true);
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private void BindRow(IUINode row, BindingSource<ItemVm> source)
        {
            RowDisplay.Bind(row, source, _metrics);
        }

        private void Initialize()
        {
            _attachment.GetAwaiter().GetResult();
            _stringKeys = UseCachedStringKeys;
            var binder = _owner.GetBinder();
            var items = _inventory.AsSource().Items;
            if (_stringKeys)
                binder.Items(List, items, static item => item.Code, BindRow);
            else
                binder.Items(List, items, static item => item.Id, BindRow);
            for (int i = 0; i < Sizes.Length; i++)
            {
                int index = i;
                Sizes[i].onClick.AddListener(() => SelectSize(index));
            }
            Run.onClick.AddListener(ToggleBenchmark);
            Live.onClick.AddListener(() => SetLive(!_live));
            Top.onClick.AddListener(() => Jump(false));
            End.onClick.AddListener(() => Jump(true));
            SelectSize(1);
            Ready = true;
        }

        private void Update()
        {
            if (Failure != null) return;
            try
            {
                if (!Ready)
                {
                    if (!_attachment.IsCompleted) return;
                    Initialize();
                }
                long completedBytes = _allocations.Valid && _allocations.Count > 0 ? _allocations.LastValue : -1;
                _metrics.BeginFrame(_countBytes ? CurrentBytes : -1, completedBytes);
                if (Time.unscaledTime >= _nextDashboard) Dashboard();
                if (Running)
                {
                    if (!_benchmark.MoveNext()) Finish(true);
                    return;
                }
                if (_live) MeasureStep(Phase.Live);
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private void SelectSize(int index)
        {
            if (Running || Failure != null) return;
            SetLive(false);
            Load(Counts[index]);
            Progress.text = "Ready";
            ProgressFill.fillAmount = 0;
            RefreshInventory();
        }

        private void Load(int count)
        {
            var data = new ItemVm[count];
            for (int i = 0; i < count; i++)
                data[i] = new ItemVm(i + 1);
            _spare = new ItemVm(count + 1);
            _inventory.Items = new(data);
            Jump(false);
        }

        private void Jump(bool end)
        {
            _scroll.StopMovement();
            if (end) List.ScrollToBottom();
            else List.ScrollToTop();
            FlushBindings();
            _nextDashboard = 0;
        }

        private void FlushBindings()
        {
            long start = Stopwatch.GetTimestamp();
            _runtime.FlushBindings();
            _metrics.Flushed(start);
        }

        private void SetLive(bool active)
        {
            _live = active;
            Live.GetComponentInChildren<Text>().text = active ? "Stop live updates" : "Start live updates";
            Status.text = active ? "Live" : "Idle";
            Hint.text = active ? "Stock and price update every frame." : "Scroll freely or run all 12 trials.";
        }

        private void ToggleBenchmark()
        {
            if (Running) Finish(false);
            else StartBenchmark();
        }

        public void StartBenchmark()
        {
            if (!Ready || Running || Failure != null) return;
            SetLive(false);
            Csv = null;
            _benchmark = Benchmark();
            _progress = 0;
            SetControls(false);
            Status.text = "Running";
            Hint.text = "Testing all three list sizes.";
        }

        private void SetControls(bool interactive)
        {
            Live.interactable = Top.interactable = End.interactable = interactive;
            foreach (var button in Sizes)
                button.interactable = interactive;
            _input.blocksRaycasts = interactive;
            Run.GetComponentInChildren<Text>().text = interactive ? "Run benchmark" : "Stop benchmark";
        }

        private void Finish(bool passed)
        {
            _benchmark = null;
            _nextDashboard = 0;
            SetControls(true);
            Status.text = passed ? "Passed" : "Idle";
            Progress.text = passed ? "Complete   12 / 12" : "Stopped";
            ProgressFill.fillAmount = passed ? 1 : 0;
            if (!passed) Hint.text = "Stopped. No results overwritten.";
        }

        private void Fail(Exception error)
        {
            Failure = error;
            _benchmark = null;
            Ready = false;
            Status.text = "Failed";
            Hint.text = "Check the Console for details.";
            Debug.LogException(error, this);
        }

        private ListRange Visible()
        {
            return List.Layout.Range(_inventory.Items.Count, List.Offset, List.ViewportSize);
        }

        private static string FormatBytes(double bytes)
        {
            if (bytes >= 1024 * 1024) return (bytes / (1024 * 1024)).ToString("F2", Culture) + " MiB";
            if (bytes >= 1024) return (bytes / 1024).ToString("F2", Culture) + " KiB";
            return bytes.ToString(bytes > 0 && bytes < 1 ? "G3" : "F0", Culture) + " B";
        }

        private void RefreshInventory()
        {
            int count = _inventory.Items.Count;
            var range = Visible();
            Count.text = count.ToString("N0", Culture);
            Range.text = (range.First + 1).ToString("N0", Culture) + " - " + range.End.ToString("N0", Culture);
            Pool.text = _scroll.content.childCount.ToString(Culture);
            for (int i = 0; i < Sizes.Length; i++)
                Sizes[i].image.color = Counts[i] == count ? new Color32(38, 80, 71, 255) : new Color32(40, 51, 66, 255);
        }

        private void Dashboard()
        {
            var window = _metrics.Take();
            if (window.Frames == 0) return;
            _nextDashboard = Time.unscaledTime + DashboardSeconds;
            RefreshInventory();
            if (Running) ProgressFill.fillAmount = _progress;
            double scale = MsPerTick / window.Frames;
            Frame.text = (window.FrameTicks * scale).ToString("F3", Culture) + " ms";
            MvvmCpu.text = (window.MvvmTicks * scale).ToString("F4", Culture) + " ms";
            CanvasCpu.text = (window.CanvasTicks * scale).ToString("F4", Culture) + " ms";
            FrameAlloc.text = window.FrameBytes >= 0 ? FormatBytes((double)window.FrameBytes / window.Frames) : "n/a";
            Alloc.text = !_countBytes ? "n/a" : window.Steps == 0 ? "-" : FormatBytes((double)window.StepBytes / window.Steps);
            Recycled.text = ((double)window.Recycled / window.Frames).ToString("F2", Culture);
        }

        private long MeasureStep(Phase phase)
        {
            long before = CurrentBytes;
            Step(phase);
            long delta = CurrentBytes - before;
            _metrics.MeasuredStep(delta);
            return delta;
        }

        // This block is timed separately from Unity's Update-to-Update interval.
        private void Step(Phase phase)
        {
            if (phase == Phase.Scroll || phase == Phase.Churn)
            {
                var step = List.CellSize.y + List.Spacing.y;
                List.Offset += step * RowsPerFrame;
                List.State.Invalidate();
            }
            if (phase == Phase.Live || phase == Phase.Churn)
            {
                var data = _inventory.Items;
                int first = Visible().First;
                if (phase == Phase.Churn)
                {
                    var previous = data[first];
                    data[first] = _spare;
                    _spare = previous;
                    data.Move(first + 1, first + 2);
                }
                int updates = Math.Min(ChangesPerFrame, data.Count);
                for (int i = 0; i < updates; i++)
                {
                    var item = data[(first + i) % data.Count];
                    item.Stock = (item.Stock + 1) % 101;
                    item.Price = 1000 + (item.Price - 1000 + 7) % 1000;
                }
            }
            FlushBindings();
        }

        private IEnumerator Benchmark()
        {
            int samples = SampleFrames;
            int warmup = WarmupFrames;
            var work = new double[samples];
            var frames = new double[samples];
            var output = new StringBuilder();
            string summary = "";
            output.AppendLine("items,phase,frames,warmup,updates_per_frame,scroll_rows_per_frame,work_mean_ms,work_p50_ms,work_p95_ms,frame_p50_ms,frame_p95_ms,work_bytes_per_frame,gc_collections,peak_rows,setup_ms,setup_bytes");
            int trial = 0;
            foreach (int count in Counts)
            {
                long initialBytes = CurrentBytes;
                long initialTime = Stopwatch.GetTimestamp();
                Load(count);
                double setupMs = (Stopwatch.GetTimestamp() - initialTime) * MsPerTick;
                long? setupBytes = _countBytes ? CurrentBytes - initialBytes : (long?)null;
                RefreshInventory();
                yield return null;
                CheckRows(0);

                foreach (Phase phase in new[] { Phase.Idle, Phase.Scroll, Phase.Live, Phase.Churn })
                {
                    Jump(false);
                    Progress.text = $"{phase}   {trial + 1} / 12";
                    for (int i = 0; i < warmup; i++)
                    {
                        MeasureStep(phase);
                        yield return null;
                    }
                    int peak = 0;
                    long bytes = 0;
                    double total = 0;
                    int collections = GC.CollectionCount(0);
                    for (int i = 0; i < samples; i++)
                    {
                        long begin = Stopwatch.GetTimestamp();
                        bytes += MeasureStep(phase);
                        work[i] = (Stopwatch.GetTimestamp() - begin) * MsPerTick;
                        total += work[i];
                        peak = Math.Max(peak, _scroll.content.childCount);
                        _progress = (trial + (i + 1f) / samples) / 12f;
                        yield return null;
                        frames[i] = (Stopwatch.GetTimestamp() - begin) * MsPerTick;
                    }
                    int gc = GC.CollectionCount(0) - collections;
                    CheckRows();
                    Array.Sort(work);
                    Array.Sort(frames);
                    int p50 = (samples - 1) / 2;
                    int p95 = (int)Math.Ceiling(samples * 0.95) - 1;
                    bool edits = phase == Phase.Live || phase == Phase.Churn;
                    bool scroll = phase == Phase.Scroll || phase == Phase.Churn;
                    double? workBytes = _countBytes ? bytes / (double)samples : (double?)null;
                    output.AppendFormat(Culture,
                        "{0},{1},{2},{3},{4},{5},{6:F6},{7:F6},{8:F6},{9:F6},{10:F6},{11:F2},{12},{13},{14:F4},{15}\n",
                        count, phase, samples, warmup, edits ? Math.Min(count, ChangesPerFrame) : 0,
                        scroll ? RowsPerFrame : 0f, total / samples, work[p50], work[p95], frames[p50],
                        frames[p95], workBytes, gc, peak, setupMs, setupBytes);
                    trial++;
                    if (trial == 12)
                    {
                        string allocation = workBytes.HasValue
                            ? FormatBytes(workBytes.Value) + " per step"
                            : "Allocation n/a";
                        summary = "100K churn   p95 " + work[p95].ToString("F2", Culture) +
                            " ms   ·   " + allocation + "   ·   Saved " + CsvName;
                    }
                    _progress = trial / 12f;
                    Dashboard();
                }
                Jump(true);
                yield return null;
                CheckRows(count - 1);
                Jump(false);
                yield return null;
                CheckRows(0);
            }
            Csv = output.ToString();
            File.WriteAllText(CsvPath, Csv);
            Hint.text = summary;
            Debug.Log("Virtual List Stress report saved to " + CsvPath, this);
        }

        // Outside the timer, compare each current data item to its actual native row.
        private void CheckRows(int expected = -1)
        {
            var range = Visible();
            if (range.First >= range.End || (expected >= 0 && (expected < range.First || expected >= range.End)))
                throw new InvalidOperationException($"Unexpected range [{range.First}, {range.End}) for {expected}.");
            int maximum = Mathf.CeilToInt(List.ViewportSize / (List.CellSize.y + List.Spacing.y)) + 1 + 2 * List.Buffer;
            if (_scroll.content.childCount > maximum)
                throw new InvalidOperationException($"Row count {_scroll.content.childCount} exceeds viewport budget {maximum}.");
            for (int i = range.First; i < range.End; i++)
            {
                var item = _inventory.Items[i];
                IUINode row;
                bool found = _stringKeys ? List.TryGetItemView(item.Code, out row) : List.TryGetItemView(item.Id, out row);
                if (!found)
                    throw new InvalidOperationException($"Missing item {item.Id} at {i}.");
                var rect = row.GetRoot();
                if (!rect.gameObject.activeInHierarchy || Mathf.Abs(rect.anchoredPosition.y + List.Layout.Position(i).Y) > 0.5f ||
                    !rect.GetComponent<RowDisplay>().Displays(item))
                    throw new InvalidOperationException($"Wrong position or stale bindings for item {item.Id} at {i}.");
            }
        }
    }
}

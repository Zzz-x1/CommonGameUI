# 虚拟列表压力测试

用 **Unity 2022.3.62f3** 打开此目录，加载 [VirtualListStress 场景](Assets/Scenes/VirtualListStress.unity) 并运行。先观察静止状态，再拖动背包列表。选择 **1K / 10K / 100K** 切换数据量。**Start live updates** 每帧修改 100 件物品的库存和价格。**Run benchmark** 依次测试静止、滚动、属性更新和混合操作。

## 读数

面板默认每 0.2 秒更新一次，显示采样期间的平均值。条目数、行对象数和可见范围为当前值。

| 指标 | 含义 |
| --- | --- |
| Frame interval | 相邻两次 Update 之间的时间，包含引擎、编辑器和等待时间。 |
| MVVM CPU | CommonGameUI 每帧的 MVVM 更新和本场景主动调用 FlushBindings 的耗时之和。 |
| Canvas CPU | Unity 对整个场景执行 PlayerUpdateCanvases 的耗时。 |
| GC per frame | Unity 记录的每帧托管分配量，包含面板自身产生的分配。 |
| GC per step | 实时更新或自动测试中一次同步操作的托管分配量。仅手动拖动时没有独立的操作样本，显示短横线。 |
| Recycled per frame | 每帧从池中取出并重新启用的行数。首次创建不计入。 |

两项 CPU 指标都用计时器测量对应阶段的耗时，已包含在帧间隔中。Canvas 指标不包含 GPU 绘制时间。分配量以字节计，有完整帧样本时直接读取，否则使用经验证的连续读数之差。计数器不可用或重置时显示 `n/a`。压测的分配量不包含初始化、刷新面板等额外工作。

## 对照测试

默认使用 `ObservableList<ItemVm>`。要测试 `ObservableCollection<ItemVm>`，在 Player Settings 的 Scripting Define Symbols 添加 `LISTLAB_OBSERVABLE_COLLECTION` 后重新编译。两种方式共用场景、预制体和绑定逻辑。在场景中选择 **Virtual list**，可在进入运行模式前切换 **Use Cached String Keys**。

关闭该工程后运行 `./run-headless.sh`。脚本通过 Unity CLI 以无图形模式执行 PlayMode 测试，结果见 `Results/`。无图形模式的帧间隔与画面渲染时不同。

# Virtual list stress test

Open this directory in **Unity 2022.3.62f3**, load [VirtualListStress](Assets/Scenes/VirtualListStress.unity) and press **Play**. Compare idle readings with a slow drag and a fast drag. Switch between **1K**, **10K** and **100K** items. **Start live updates** edits stock and price for 100 items per frame. **Run benchmark** cycles through idle, scrolling, property updates and mixed edits at each size.

## Reading the dashboard

The panel averages completed samples over each refresh period, 0.2 seconds by default. Item count, physical row count and visible range are current values.

| Reading | Scope |
| --- | --- |
| Frame interval | Elapsed time between Update calls, including engine work, Editor overhead and waits. |
| MVVM CPU | Time in CommonGameUI’s automatic MVVM update plus explicit FlushBindings calls in this scene. |
| Canvas CPU | Time in Unity’s PlayerUpdateCanvases phase across the entire scene. |
| GC per frame | Managed bytes allocated per frame as reported by Unity, including the dashboard. |
| GC per step | Managed bytes inside one synchronous live update or benchmark step. Manual dragging alone has no step sample and shows a dash. |
| Recycled per frame | Physical rows reactivated from the pool per frame. Initial creation is excluded. |

Both CPU readings are elapsed times inside the frame interval. Adding them to the frame interval would count them twice. Canvas CPU excludes GPU rendering. GC per frame uses Unity’s last completed sample or, when none is available, the difference between calibrated readings on consecutive updates. Unavailable or reset counters show `n/a`. Step allocation excludes setup and dashboard formatting.

## Comparing collections

The default is `ObservableList<ItemVm>`. To use `ObservableCollection<ItemVm>`, add `LISTLAB_OBSERVABLE_COLLECTION` to Scripting Define Symbols in Player Settings and recompile. Both variants share the same scene, row prefab and binding logic. Select **Virtual list** before Play to change **Use Cached String Keys**, workload size, warmup and sample counts.

With this project closed, run `./run-headless.sh` using Unity CLI. Set `UNITY_CLI` to the executable path if needed. The script requires batch mode, disabled graphics and a Null renderer. The PlayMode tests save NUnit XML, the Editor log and three CSV trials per key type under `Results/`. In the CSV, `work_*` covers one synchronous workload step, including its binding flush. `frame_*` includes the rest of the Editor frame. Frame timings vary with graphics and Editor settings.

## Unity 2022.3 适配包

此项目内置 [fbbd994](https://github.com/Zzz-x1/CommonGameUI/tree/fbbd99459185e7dfff14215c1c6a91d35b8a752f) 的适配器源码和 MVVM 运行时，包配置使用 uGUI 1.0.0。内置的 `UIFramework.Core.dll`、配套 PDB 和 `UIFramework.Mvvm.Generators.dll` 与仓库中的 Unity 包同步。更新这些文件时请同时更新两个项目。

## Package snapshot

This standalone Unity 2022.3 benchmark embeds the [CommonGameUI fbbd994](https://github.com/Zzz-x1/CommonGameUI/tree/fbbd99459185e7dfff14215c1c6a91d35b8a752f) adapter sources and MVVM runtime with uGUI 1.0.0. The embedded `UIFramework.Core.dll`, matching PDB and `UIFramework.Mvvm.Generators.dll` match the repository’s Unity packages. Update both copies together.

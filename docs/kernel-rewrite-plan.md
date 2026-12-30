# CommonGameUI 内核重写实施计划

让开发者可以直接用 C# 和引擎原生控件搭建页面。Core 在宿主的单一 UI 线程上管理状态、寿命、操作、原子提交和输入保护。页面内容、控件、动画和业务流程由项目决定。

**最小用法。** 拿到容器引用后即可写 `await tabs.SwitchAsync("材料")`。项目可以自己组织页面和传递引用。普通 View 无需安装 MVVM、生成器或编辑器，也无需自行驱动内核。

规划于 2026-12-16，基于 [`1c08d22`](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77)。架构与 API 见[设计决策第 47 节](design-decisions.md#47-内核与更新机制重写)。阶段 1 至 8 及 10.1、10.2 已合入 `main-dev`。10.3、10.4 从 `bec0515` 开始，处理弹窗回收时序和可选转场。10.5 在 `ef5a2de` 上简化内嵌 Tab 的初始化。阶段 9 仍待定。

**只支持单线程。** 创建 `UIContext` 的 UI 线程负责全部框架调用、状态读写、等待、回调和清理。项目将外部结果交回该线程后再使用框架。

**审查与验收。** 只评估同一 UI 线程上的实际用法。多线程和线程安全相关问题不列入报告、待办或合并条件。保留同帧多请求、回调重入、跨帧等待、取消和迟到结果的验证。

**按需增加能力。** 先把普通 View 从打开到关闭的路径跑通。保留稀疏变更、可复用提交缓冲和可重复等待的轻量操作。新增池化、调度层级或异步工具前，先给出当前写法无法满足的业务用例或可复现的性能瓶颈。

[交付顺序](#交付顺序) · [旧版基线](#旧版基线与验证重点) · [性能与可靠性验收](#性能与可靠性验收) · [验证入口](#按改动选用的验证入口) · [业务场景](#业务场景走查) · [分场景验收](#分场景验收用例) · [验证状态](#待确认事项与验证状态)

## 已批准的修订

| 场景 | 原计划 | 本次方案与取舍 |
| --- | --- | --- |
| 资源加载后切页 | 内核用锁接收跨线程回执 | 宿主只把结果交回 UI 线程。Core 只处理 UI 线程上的请求，宿主须接好外部完成与取消 |
| 第一次打开详情 | 先接生成器和层级容器组 | 直接传容器和强类型定义，手写与生成共用一种调用。项目决定如何传递引用 |
| 多步购买 | 自定义异步方法生成器、任务转换和组合 | 普通 `async Task` 直接等待窗口。交付当帧保证仅覆盖直接等待，不延伸到外层任务 |
| 点击关闭与打开 | 调用容器时立即保护输入，部分入口自行执行 | 请求只入队。内核调度时才保护输入和启动操作，详见[阶段 10.7](#107-由内核统一调度结构请求) |
| 左栈打开背包，右栈打开装备 | 任一次原生写入失败都会撤销整批操作 | 按实际操作回滚，统一发布成功的变更。装备子控件无法启用时，右栈恢复原页，背包仍可进入。一次清空或返回涉及的窗口一起处理，见[第 47.7 节](design-decisions.md#477-批量提交与异常处理) |
| 两个入口关闭同一张卡 | 关闭启动后令牌只影响等待 | 每条请求独立取消。截止前最后一条请求撤回时恢复原窗口，尚有有效请求时继续关闭 |
| 列表滚动与转场 | 控件和行 VM 同时复用，点击自动提供来源 | 自动复用控件，借用现有行 VM。项目查询行并自行实现效果 |
| 商店关闭时详情页还在转场 | 仅处理部分父子入口组合 | 交叉验证强类型与注册式父子容器的四种组合。确认缓存重开保留旧选择，已取消的子操作无法提交 |
| 取消回调抛错 | 回调异常可能打断当帧调度 | 验证记录原始异常、操作保持取消、无关请求照常完成 |
| 嵌套参数与同名带下划线参数 | 展平名称可能重复 | 对每段名称单独转义，验证同程序集及跨程序集的来源与成员访问 |

| 商店首次进入 | 父页显示后可按预算预热其他分类 | 只准备初选子树，首次请求其他分类时再创建其 View。首次切换可能需要等待 |

## 交付顺序

阶段 0 至 5 覆盖 Core 和宿主接入。阶段 6 至 9 为可选模块，按实际需要接入。阶段 10 分开验证基础安装与启用可选模块的项目。

| 阶段 | 交付结果 | 关键验收 |
| --- | --- | --- |
| [0　基线](#阶段-0-固定业务样例和测量基线) | 可控帧、测试适配器和旧版测量记录 | 相同输入可重放，区分保留和替换的行为 |
| [1　最小内核](#阶段-1-先让无动画-tab-按帧提交) | 单线程调度、操作独立回滚、跨容器统一发布、`UIOperation`、无动画 Tab | 每帧至多提交一次，直接等待者在交付帧绘制前恢复 |
| [2　最小引擎接入](#阶段-2-让两端只装-core-就能打开页面) | 打开身份、View 生命周期、可直接声明的窗口定义及两端帧入口 | 不安装生成器和 MVVM 即可编译并打开页面，异步首显无旧内容 |
| [3　容器与实例](#阶段-3-容器页面寿命与输入保护) | Panel、Stack、内嵌 Tab、缓存、异步按钮与输入保护 | 独立窗口不互相阻塞，旧操作不能写回重开的页面 |
| [4　Modal](#阶段-4-modal结果与排队) | 嵌套确认、独立作答、排队与中间弹窗取消 | 让出结构队列，只有所属容器空闲时才显示排队项 |
| [5　转场与预算](#阶段-5-转场与宿主调度) | 项目配置转场，宿主按帧限制列表缓冲工作量 | 父级关闭时子转场先停写，整组只清理一次 |
| [6　绑定编译](#阶段-6-可选-mvvm-的生成和织入) | 强类型与字符串共用成员信息，IL Weaver 织入通知 | 显式跨 VM 依赖和跨程序集注册在两端可用 |
| [7　增量刷新](#阶段-7-按变化刷新控件并管理-vm-寿命) | 来源归属、即时输入、绘制前合并与隐藏恢复 | 单项变化不遍历所有绑定，换绑后旧通知失效 |
| [8　列表与复用](#阶段-8-统一列表控件) | 两端 ListView 自动复用，项目自定义表现 | 行身份正确，可见控件数量由视口和缓冲决定 |
| [9　制作工具](#阶段-9-两端可视化制作与静态预览) | Unity 与 Godot 的可视化绑定和静态样本 | 代码与可视化结果一致，预览不执行业务 VM |
| [10　端到端交付](#阶段-10-完整接入验证与本地交付) | 两端 Demo、启用的可选模块、实际引用的程序集与中英文指南 | 复核真实业务流程、包版本匹配和性能对照，移除旧实现 |

## 验收顺序与范围边界

**先验正确性。** 用同一输入重放正常完成、取消、重入、异常和迟到回执。第一个里程碑要能说明首帧显示什么、何时可点击、回调看到哪一批状态、哪一帧恢复业务。只有这些结果可靠，性能比较才有意义。

**再验工作量。** 分开测空闲帧、局部更新、整页恢复、快速滚动和大量操作同帧结束。预热后的调度和已完成结果读取以零分配为目标，跨帧任务、多等待者和错误路径单独计量。保留多次等待的语义。没有基线时不承诺提速比例。

**同步交付。** 一项公开行为改变时，一起更新相关运行时、生成器、测试、引擎引用、受影响的 Demo 场景和中英文用法。最后一阶段做完整联调。实施期间按[工程协作约定](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/AGENTS.md)将通用契约维护在[唯一设计文档](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/design-decisions.md)，不保留旧版兼容层。

**暂缓。** 自定义异步方法生成器、框架版 `WhenAll`、通用 `Task` 转换、多级优先队列和行 VM 池均不作为交付前提。只有直接等待无法表达实际业务时才重评异步工具。用列表缓冲竞争和内存实测决定是否细分预算或复用 VM。

**范围外。** 不引入跨线程 UI API、自动推断转场来源、项目专用层级、自动控件焦点、原生动画属性自动恢复或计算属性依赖推断。实时编辑预览留作后续候选。

## 执行顺序

**先打通 Core。** 按 0 → 1 → 2 → 3 → 4 → 5 的顺序推进。阶段 1 先证明时序，阶段 2 让同一份普通 View 在两个引擎工作。转换 API 时同步修改受影响的调用方、测试和引擎使用的程序集。

**再接可选模块。** 阶段 6 依赖 2 的类型契约，7 汇合 3 和 6，8 依赖 7，9 依赖 8。阶段 10 可先验证基础包。阶段号表示依赖与验收顺序，跨程序集不可分割的修改合并交付。

**变更边界。** 每阶段先写出应保留的业务结果、要替换的旧断言和可复现的失败路径。每次修改使用一套有效的公开 API 和驱动。对照旧版时用独立基线数据，不在产品中保留旧入口、双驱动或开关。以下链接指向重写前的定位入口，文件可按新职责重组。

## 阶段 0 固定业务样例和测量基线

**起点。** 以当前工作区的实际提交为准，规划时为 `1c08d22`。先核对工作区差异、[唯一设计文档](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/design-decisions.md)、[解决方案](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/UIFramework.sln)与两端项目引用。实施时将已确认的新契约合并回设计文档，移除冲突建议，旧版发布记录只作历史。

**第一批用例。** 给 [Core 测试](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests)增加可手动推进的帧、可控完成顺序的资源与转场、记录原生写入的适配器。用现有无动画 Tab、详情返回、确认购买、关闭再重开、背包排序五个场景记下旧版结果和成本。测试时钟和调用计数只进测试工程。

**交付证据。** 保留旧版提交号、引擎与构建配置、数据规模、输入序列、帧号、写入和分配记录。将旧测试按保留、改写、删除分类。例如 [共享弹窗答案](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/ContainerSingleTests.cs#L94)与自动恢复焦点要改写，不能用旧断言决定新版行为。旧版没有的能力标明无可比基线。

### 阶段 0 实测记录

在 `c30b7de` 上添加测试。该提交相对 `1c08d22` 只改动设计与计划，运行时代码相同。macOS arm64，.NET SDK 11.0.100，Release，测试目标 net10.0，本机通过 `DOTNET_ROLL_FORWARD=Major` 使用 .NET 11.0.0。Godot Demo 引用源码项目，Unity 引用包内 Core DLL。本阶段未改产品程序集，未运行引擎。

| 输入序列 | 测试帧 | 适配器调用 / 值变化 | 同步分配（字节） | 单次耗时（微秒） |
| --- | --- | --- | ---: | ---: |
| 两个已绑定 Tab，装备 → 材料 | 1 | 20 / 4 | 8480 | 6.3 |
| 背包压入盾牌详情后返回 | 1 | 20 / 4 | 10352 | 12.0 |
| 弹出购买确认 | 1 | 16 / 2 | 11040 | 36.2 |
| 选择确认，等到弹窗关闭 | 2 | 18 / 2 | 异步，未计 | 61.9 |
| 关闭盾牌窗口进入缓存 | 1 | 12 / 2 | 6600 | 12.2 |
| 同一实例打开药水 | 2 | 10 / 2 | 6448 | 8.1 |
| 背包 100 行按 ID 逆序、还原、再逆序 | 3 | 99 次 Place，零重建 | 20672 | 120.5 |

Core 先执行一次，再用全新上下文重复，表取第二次。每个场景从帧 0 完成准备，测试显式推进输入帧。计数只覆盖页面根的显隐与交互写入。旧版切换在调用返回时已完成，依次关闭装备输入、显示材料、隐藏装备、启用材料输入。MVVM 每次快照后等待空闲，三次均有 99 次定位，表取最后一次。计时含测试适配器，分配取同步区间的当前线程差值。单次样本只用于复现量级，不代表稳定峰值或引擎耗时。旧版没有按帧统一提交、绘制前交付或虚拟列表预算的可比数据。

[Core 回放](../tests/UIFramework.Tests/KernelBaselineTests.cs)还分别控制两个容器的加载与播放。第 1、2 帧放行加载，第 3、4 帧倒序结束播放，两种加载顺序均验证输入只在各自完成时恢复。另测切换被取消后重试，旧播放迟到没有追加写入；目标显示写入抛错时保留旧页和原始异常。[列表回放](../tests/UIFramework.Mvvm.Tests/CollectionItemTests.Snapshot.cs)检查按键更新和行复用。

- 保留页面身份、参数更新、实际输入归属、正常关闭释放和失败时的原始异常。
- 改写旧版即时完成断言、`ConcurrentSingleDialogsShareTheExistingResultSession` 的共享答案和 `PageFocusTests` 的自动焦点预期，分别按阶段 1、4 和引擎焦点契约验收。
- 迁移后删除仅验证旧队列内部时序或自动选择焦点的断言。保留取消与清理场景，旧调用次数只作对照，不设为通过门槛。

在仓库根目录执行以下命令可查看每次回放的输出。本轮 Core 8 项、MVVM 1 项通过。

```sh
dotnet test tests/UIFramework.Tests -c Release --filter FullyQualifiedName~KernelBaseline --logger "console;verbosity=detailed"
dotnet test tests/UIFramework.Mvvm.Tests -c Release --filter Scenario=KernelBaseline --logger "console;verbosity=detailed"
```

## 阶段 1 先让无动画 Tab 按帧提交

**依赖 0。** 从 [UIContext](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UIContext.cs)、[操作队列](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/ContainerOperations.cs)、[Tab](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L522) 和 [UINode 状态计算](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L59)切入。首个可运行结果是纯 C#、两个已经准备好的内嵌页、一次 `SwitchAsync("材料")`，无需 MVVM 或引擎。

**第一步。** 每个容器只推进可执行的队首。UI 线程每帧固定收集一次请求与回执，核对操作与等待身份。复用槽位时核对代次，保留仍可被调用方读取的结果。内部表和槽位按实际成本选用。

**第二步。** 让容器先算目标结构。合并受影响子树，自上而下计算最终显隐、激活和输入，只写差异。同批按请求受理顺序处理，未就绪项不阻塞其他容器。整批复核通过后截止普通取消。逐项写入，失败只回滚该操作，统一发布成功的变更。逐个记录同步用户通知异常并继续，操作结果不受影响。各操作完成必要清理后恢复直接等待者，最后执行可选的绘制前刷新。

**第三步。** 保留轻量 `UIOperation` 等待器。先固定本次可交付的结果，再在 UI 线程恢复直接等待者。业务多步流程可写成 `async Task`。只有直接等待框架操作享有交付帧时序保证。带结果的类型等到窗口引用或弹窗确实需要时再加。

| 第一个验收用例 | 必须观察到的结果 |
| --- | --- |
| 调用切换，尚未调度 | `Current` 仍为装备，输入不变，不触发准备 |
| 内核启动切换，仍在准备 | `Current` 仍为装备，关联输入已保护 |
| 当帧提交与通知 | 当前页变为材料，通知看到整批最终状态，符合条件的输入已恢复 |
| 必要清理完成，直接等待者继续打开详情 | 等待者在交付帧绘制前恢复，本帧不再提交第二次 |
| 清理跨帧、无结构变化的帧也收到结果 | 无需空提交即可交付，其他可执行操作不被拖住 |
| 同一操作有两个等待者，槽位复用后再次等待 | 每位等待者只恢复一次，旧操作仍返回原结果 |

**失败验证。** 在复核前后注入取消、回调重入、迟到回执、部分原生写入失败和回滚失败。顶层或子节点写入失败且可恢复时，仅失败操作保留原状态，其他操作仍能成功。交换请求顺序，交叉验证强类型和注册式入口。验证首个通知看到最终状态、失败弹窗不占用输入、一次混合清空仍整体回滚。恢复失败仅停止受影响上下文的结构操作，仍允许清理和销毁。其他上下文继续。写入错误记录一次，失败操作收到原始异常，额外清理错误保留可查。此步未稳定前先修正调度路径。

### 阶段 1 首个内部里程碑

[纯 C# 回放](../tests/UIFramework.Tests/TabKernelTests.cs)使用真实 `UIContext`、`TabContainerNode` 与已绑定的叶页。公开入口完成初选，随后只由测试宿主推进内部 [UIKernel](../src/UIFramework.Core/UIKernel.cs)。每次 `Advance` 代表一帧，末尾回调模拟普通绑定刷新。准备与清理可通过受控回执延迟。未接入引擎帧循环、嵌套子树、动画或 MVVM。以下记录对应 `eb7c2cc`，早于单线程边界调整。

- 装备切到材料、音频切到图形。当时在调用时即保护输入，写入时仍读到两个旧选择。保护时点的修订见阶段 10.7。两种回执顺序下首条退出通知都看到两个新选择。视图与处理器分别抛错时只记日志，当帧继续。写入、通知和等待者发起的后续请求最早下一帧发布。
- 队首等待时其他容器可提交。每帧只交换一次回执缓冲，受理序号兼作槽位代次，准备与清理各有独立等待标识。覆盖取消截止前后、目标销毁、槽位复用、重复回执和等待者多次读取。
- 图形页启用输入后抛错，逆序撤销含失败笔在内的写入。第 10、12 帧各自清理结束后，在模拟刷新前收到同一原始异常。恢复失败只停止该上下文的结构工作，挂起请求仍能清理和交付。另一个上下文正常提交。

**实测。** 环境沿用阶段 0。重跑 `d2beedd` 的旧入口用例，内部路径预热 32 次后测一次装备 → 材料，包含受理、手动推进和已交付结果读取。计数覆盖两页根元素的显隐与交互。

| 路径 | 无关 Tab 容器数 | 适配器调用 / 值变化 | 当前线程分配（字节） |
| --- | ---: | --- | ---: |
| 阶段 0 公开入口 | 0 | 20 / 4 | 8480 |
| 内部按帧提交 | 0 | 4 / 4 | 280 |
| 内部按帧提交 | 100 | 4 / 4 | 280 |

两组内部回放各有 2 个页面身份被读取。另加的 200 页均无 `IUINode.Node` 读取和适配器调用。此计数不覆盖父链属性访问。预热后空闲推进加已完成结果读取 1000 次、单个准备挂起时推进 1000 帧，各分配 0 字节。两条路径的预热、准备流程与调度范围不同，数据只说明该输入的写入与分配，未测真实引擎耗时、峰值内存、多等待者或异常路径分配。

以下命令通过 40 项。已同步 Unity 引用的 Debug Core DLL 与便携 PDB，逐文件核对 SHA-256。未运行 Unity 或 Godot。

```sh
DOTNET_ROLL_FORWARD=Major dotnet test tests/UIFramework.Tests -c Release --filter 'FullyQualifiedName~Kernel|FullyQualifiedName~LifecycleTests' --logger 'console;verbosity=detailed'
```

### 阶段 1 单线程边界验证

[内部内核](../src/UIFramework.Core/UIKernel.cs)沿用宿主的 `VerifyAccess`。已挂接的节点和容器在查询状态前检查访问权限。[操作结果](../src/UIFramework.Core/UIOperation.cs)只保存所属线程编号、等待者和完成状态或原始异常，交付时清除等待者。登记等待、读取完成状态和重复读取结果都检查线程，无需持有上下文。

[手动宿主](../tests/UIFramework.Tests/TabKernelTests.cs)负责暂存跨线程信号。可取消的异步准备由宿主登记取消回调，工作线程只向宿主投递。UI 线程取回信号后才登记内核回执。正常帧只交换一次缓冲，无调度锁。只有可执行队首进入本批，复核结束前再查取消。槽位代次和等待标识阻止过期回执写回。

- 工作线程直接请求、查询、推进、投递准备或清理回执、登记等待、读取已交付结果和销毁都失败，没有额外写入、日志或业务回调。
- 移除 `SynchronizationContext` 后，工作线程取消，加载不返回。宿主转交一次即可恢复旧页输入并启动清理。一次实测中 UI、清理和交付线程编号均为 19，取消线程为 84。编号随运行变化。取消后重试、切换和销毁后的迟到回执均未改写界面。
- 最终复核期间取消可撤销先前候选，开始写入后取消不拆散本批。倒序就绪、写入回滚、逐项通知和重复等待的回放仍通过。
- 根节点开始销毁即拒绝新增结构工作。尚未提交的请求结束并执行必要清理，已发布的结果保留。停机时直接处理同步、已暂存或随后送达 UI 线程的清理回执，最后一项完成即可结束销毁，无需再推进普通帧。

**同一环境重测。** Release，当前线程分配。0 和 100 个无关容器两组均为 4 次写入、4 次值变化、280 字节。空闲推进并读取已完成结果 1000 次、挂起准备后推进 1000 帧，各为 0 字节。旧入口重放仍为 20 次写入、4 次值变化、8480 字节。

**宿主成本单测。** 手动宿主队列已有容量，复用已创建的回调。单次工作线程入队 0 字节，新令牌登记取消回调 232 字节，工作线程触发取消并入队 0 字节，UI 线程取出并执行 0 字节。各段独立计量，不含线程启动、令牌源构造、队列扩容和内核操作创建。此样本不代表实际引擎调度成本。

下列定向测试通过 76 项。已同步 Unity Debug Core DLL 和便携 PDB，SHA-256 逐文件一致。未运行 Unity、Godot。公开容器驱动、实际引擎转交、窗口重开身份和跨引擎帧序仍待后续验证。

```sh
DOTNET_ROLL_FORWARD=Major dotnet test tests/UIFramework.Tests -c Release --filter 'FullyQualifiedName~Kernel|FullyQualifiedName~LifecycleTests|FullyQualifiedName~CoreTests|FullyQualifiedName~StackLifetimeReturnTests' --logger 'console;verbosity=detailed'
```

## 阶段 2 让两端只装 Core 就能打开页面

**依赖 1。** 用 `UIContext.Root`、直接传入的容器引用、最小 Panel、`WindowRef<TView>` 和 `Self` 串起普通 View。落实 `OnCreate`、`OnSetArgs`、`OnOpen`、`Prepare`、`OnClose` 与每次打开独立的令牌。同步调用保持同步，`Prepare` 应用结果前验证本次打开仍有效。

**先跑通普通 View。** 使用已确认的[显式强类型窗口定义](design-decisions.md#4711-core-的公开-api)。在最小 Panel 中分别调用 `windows.OpenAsync(Views.Settings)` 和 `windows.OpenAsync(Views.Item, 1001)`。用返回的打开引用关闭相应窗口。再验证异步加载与初次显示。项目直接传入容器引用，基础样例不依赖层级查找或生成器。

**页面自行关闭。** 在 `OnCreate` 中调用 `BindClick(closeButton, () => this.CloseAsync())`。验证点击和外部 `window.CloseAsync()` 指向同一次打开。两者同时请求时只关闭和清理一次，按钮回调等待关闭不会阻塞关闭本身。让旧业务回调保存 `Self` 后挂起，关闭并重开窗口，再用旧引用请求关闭，验证新窗口不受影响。新窗口自己的按钮仍可关闭它。

**参数交付时序。** 按[调用顺序](design-decisions.md#panel-原位更新单实例窗口参数)首次打开物品 1001。验证 `OnSetArgs(1001)` 和 `OnOpen()` 依次读取到 `Parameters == 1001`、同一个 `Self` 和有效的 `OpenLifetime`。分别用即时和延迟加载验证 `OnOpen()` 能读到同步赋值，准备结果在它返回后才应用。无参设置页跳过 `OnSetArgs`。阶段 2 不播放动画，按[已确认的生命周期](design-decisions.md#打开与转场的调用顺序)验证准备完成后再提交，成功进入后再交付。准备失败时即使已调用 `OnOpen()` 也不发进入完成和关闭通知。

**单实例参数更新。** 再调用 `windows.OpenAsync(Views.Item, 1002)`。核对原实例、`Self` 和 `OpenLifetime` 保持不变，只调用一次 `OnSetArgs(1002)`，不再调用 `OnOpen()`。让一次更新加载失败，再取消另一次更新，并让已取消的数据在后续更新成功后才返回。验证窗口仍可用、失败或取消后 `Parameters` 恢复到上次成功的值、错误或取消可观察、迟到数据未应用。最后用第一次取得的引用关闭，核对仅在此时取消窗口令牌并调用一次 `OnClose()`。

**再验证一帧。** 核对 Unity 的 [FramePump](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/FramePump.cs)、[LifetimeRunner](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/LifetimeRunner.cs) 和 Godot 的 [场景树寿命管理](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/Lifetimes.cs)。每个宿主循环只有一处驱动同一上下文。外部加载完成后用宿主现有机制回到 UI 线程，核验打开身份后才应用数据。引擎负责时钟、资源、原生对象寿命与最终写入，焦点交给引擎和项目。

**交付证据。** 在纯 C#、Godot 4.7.2 .NET 和 Unity 基础包样例中，从手写定义打开详情、应用延迟数据并关闭。两端第一帧都不能显示旧数据。让引擎在准备中销毁对象，核对资源只归还一次、等待者有终态、停机不依赖下一次正常帧。基础样例须在没有生成器、MVVM 和织入工具时独立编译。

### 阶段 2 纯 C# 验证

[手写窗口定义](../src/UIFramework.Core/Windows.cs)按 Panel 和 View 类型区分单实例，同类型的不同定义共用当前打开。每个请求进入阶段 1 的 [UIKernel](../src/UIFramework.Core/UIKernel.cs)。Tab 与 Panel 共用队首调度、增量写入、回滚和等待者交付。宿主通过 `IUIFrameHost` 提供帧事件，并把异步完成和取消送回 UI 线程。窗口直接使用资源加载器，本阶段不做实例缓存和共享预加载。

[回放](../tests/UIFramework.Tests/WindowKernelTests.cs)验证无参设置、详情 1001 → 1002、延迟挂接、立即和延迟数据、应用失败、取消后迟到回写、旧引用与重开、按钮和外部关闭合并。最后一个等待者退出后仍完成关闭并记录清理错误。另测 Tab 与 Panel 在同一次写入故障中回滚、销毁时终止准备、迟到资源仅释放一次。未引入动画、嵌套首显或 MVVM。

以下 Release 定向测试通过 87 项。预热后原 Tab 用例仍为 4 次写入和 280 字节，未测 Panel 分配。已同步并核对 Unity Debug Core DLL 和便携 PDB 的 SHA-256。

```sh
DOTNET_ROLL_FORWARD=Major dotnet test tests/UIFramework.Tests -c Release --filter 'FullyQualifiedName~Kernel|FullyQualifiedName~LifecycleTests|FullyQualifiedName~CoreTests|FullyQualifiedName~StackLifetimeReturnTests'
```

### 阶段 2 两端基础适配验证

基础包在第一次使用内核时为上下文订阅一次帧事件，根节点销毁时解绑。Unity 在 `LifetimeRunner` 处理销毁之后由 `FramePump.Update` 转交信号并推进。Godot 由 `SceneTree.ProcessFrame` 的寿命检查入口推进，异步完成通过 `CallDeferred` 交回场景线程。两端都对普通 C# View 的显示根登记寿命，并支持在 `OnCreate` 调用 `BindClick("Close", () => this.CloseAsync())`。无须安装框架生成器、MVVM 或织入工具。

- 全部 Core 测试在 Release 通过 299 项。重新编译并同步 Debug Core DLL 和便携 PDB，逐文件核对 SHA-256。
- [Godot 4.7.2 .NET 样例](../tests/UIFramework.Godot.CoreTests/Main.cs)编译无警告，headless 运行通过。验证延迟加载时根控件隐藏，应用 1001 后才可见，更新到 1002 保留引用并恢复交互。点击后、外部调用加入前输入已保护。准备时销毁根控件会结束等待，迟到数据不再应用，资源只释放一次。上下文销毁无需再推进普通帧。
- [Unity 用例](../tests/UIFramework.Unity.Tests/NativeNodeTests.TypedPanel.cs)与基础适配器使用项目锁定的 Unity 6000.3.24f1 编辑器程序集、uGUI 和测试程序集在外部编译通过。仅有原序列化字段 `preferredFocus` 的 CS0649 警告。该编辑器因缺少有效授权返回 198，未完成导入和 Play Mode。
- 补充验证使用已授权的 Unity 2022.3.62f3 隔离工程。仅临时调整工程和包版本、uGUI 1.0.0、Test Framework 1.1.33 和 `UnityEngine.UI` 引用。相同 Core DLL、适配器及测试源码的 Play Mode 9/9 通过，含 1001 → 1002 原位更新、按钮关闭和准备中销毁。新增按钮点击后、外部关闭加入前的输入保护断言后复跑，仍为 9/9 通过。仓库仍固定 6000.3.24f1，目标版本 Play Mode 待复验。

从仓库根运行。Godot 需看到 `PASS typed Panel`，超时退出不算成功。Unity 使用已授权的编辑器、PowerShell 和 Unity CLI。测试检查控件值和可见性，未对显示器输出做逐帧截图。

```sh
dotnet build tests/UIFramework.Godot.CoreTests
godot --headless --path tests/UIFramework.Godot.CoreTests --quit-after 600
pwsh -File scripts/Test-UnityNodes.ps1 -UnityPath "<Unity 6000.3.24f1>"
```

## 阶段 3 容器、页面寿命与输入保护

**依赖 2。** 重组 [容器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs)、[生命周期](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Lifecycle.cs) 与 [资源持有](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UIResourceLease.cs)。用普通函数处理容器各自的历史和目标选择，执行阶段由统一调度器推进。优先实现无动画行为，再补原生动画。

| 用例 | 交付与验收 |
| --- | --- |
| 两张 Panel 对比卡同时关闭 | 不同卡独立推进，同一卡只执行一次关闭。取消一条请求不影响另一条，截止前全部撤回则恢复原卡。逆序完成后层级正确 |
| Stack 进入详情后连续返回 | 重开下层单实例直接返回。前序提交前取消或失败时取消依赖它的无目标返回，后续指定目标仍独立执行 |
| 内嵌 Tab 与嵌套初选 | 自动发现挂载点已有的直接子页，名称缺失或重复时报错。只等待初选子树实际创建的首批内容。其他子页在首次切换请求时准备 |
| [自定义子页](design-decisions.md#内嵌-tab-与自定义-view) | 混用普通页和自定义页。跟踪初选、首次切换、切回、空闲帧和缓存重开的回调次数。验证延迟初始化时旧页仍选中，父页关闭后迟到数据不写回 |
| 隐藏、关闭、重开 | 隐藏保留变化，默认关闭销毁，指定缓存才休眠。旧实例忙则新建，空闲才复用。旧引用不能操作新页面 |
| 普通 View 的异步按钮 | 默认保护触发按钮，允许扩展范围。业务回调可以等待自己关闭，关闭结果不等待业务回调。旧回调不能解除新绑定的保护 |

**额外检查。** 对照 [操作队列](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/OperationQueueTests.cs)、[实例缓存](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/CacheTests.cs) 与 [返回测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/ContainerReturnTests.cs)。父级关闭先撤销子准备，跨容器循环等待不能挂死。只在请求变化时调整依赖与引用，取消的排队项不因队首长期挂起而保留业务对象。

### 阶段 3 无动画实现与验证

[定义和引用](../src/UIFramework.Core/Windows.cs)、[首显与切换](../src/UIFramework.Core/WindowRequest.Pages.cs)、[内嵌分类](../src/UIFramework.Core/EmbeddedTabs.cs)和[按钮](../src/UIFramework.Core/WindowView.cs)共用 `UIKernel` 的受理、准备、统一提交、通知、清理和交付。多实例 Panel 按打开身份分别推进，单实例按类型预留。Stack 按已提交历史解析目标。队中取消会断开对应请求和连续依赖它的无目标返回，独立目标继续执行。直接等待其他 UI 操作的 `Prepare` 会检查框架能看到的依赖环，外部任务内部的其他等待仍由项目负责。

`BindTabs` 借用挂载点的直接子页。初选与父页使用同一次准备和提交。阶段 10.5 起，其他页只在收到切换请求时准备。父级退出先撤销子准备，关闭回调只分发给已准备成功的页。旧按钮回调占用缓存时另建实例，旧回调结束后再释放被淘汰的实例。Godot Demo 的[装备对比卡](../Demo/Godot/Scripts/CompareView.cs)使用普通 C# View 和多实例定义。原注册式 Stack 示例显式传入 `playAnimation: true`，无参数 `PopAsync()` 用于强类型历史。

**验证记录。** 代码快照 `d6d773b` 的 Release 测试通过 Core 320 项、MVVM 154 项、MVVM 生成器 10 项。覆盖[容器与缓存](../tests/UIFramework.Tests/TypedContainerTests.cs)、[嵌套分类和首次切换](../tests/UIFramework.Tests/EmbeddedPageTests.cs)、[事件及循环等待](../tests/UIFramework.Tests/PageActionTests.cs)。复跑阶段 1 的 `SparseReplay`，无关容器为 0 或 100 时，已准备 Tab 切换均为 4 次写入、4 次有效变化和 280 字节分配。各 1,000 帧空闲加结果重读、挂起等待均为 0 字节。该数字只适用于原有手动宿主回放，未测新建 View、强类型切换、原生布局或整帧成本。

- Godot 4.7.2 .NET 的[纯 Core 场景](../tests/UIFramework.Godot.CoreTests/Main.cs)与 Unity 的[同一玩家流程](../tests/UIFramework.Unity.Tests/NativeNodeTests.Stage3.cs)验证原生控件身份、子页按钮、无脚本分类、返回保留材料页、两张卡独立显隐和关闭、空闲缓存重开与清除。Godot headless 通过。隔离副本中的 Demo 客户端 161 项、寿命 19 项通过。写入目录的预期异常按 Windows 和 Unix 区分。故意触发的失败路径会输出日志。
- Unity 6000.3.24f1 参考程序集外部编译通过，原有 `preferredFocus` 序列化字段产生 CS0649。目标版本仍缺编辑器授权，未跑该版 Play Mode。沿用阶段 2 的临时版本与依赖调整，Unity 2022.3.62f3 隔离 Play Mode 10/10 通过。已核对随包 Core Debug DLL 和便携 PDB 分别与本地输出的 SHA-256 一致。仓库固定版本未改。
- 中英文使用说明与调用同步更新。文档检查区分源码行号和 Markdown 标题，100 个 Markdown 文件与 32 组双语页面通过。未做浏览器截图、导出或整站渲染验证。

复跑前设置 `DOTNET_ROLL_FORWARD=Major`（本机 .NET 11 运行 net10.0 测试）。引擎命令沿用阶段 2；Demo 从项目根目录按[操作说明](../Demo/Godot/README.md)运行客户端及寿命测试。

```sh
dotnet test tests/UIFramework.Tests -c Release
dotnet test tests/UIFramework.Mvvm.Tests -c Release
dotnet test tests/UIFramework.Mvvm.Generators.Tests -c Release
dotnet test tests/UIFramework.Tests -c Release --filter FullyQualifiedName~SparseReplay --logger "console;verbosity=detailed"
node scripts/Check-Docs.mjs
```

**后续范围。** 手写定义与原注册式用例分别使用各自的 Stack。Modal、转场、跨上下文共享时间预算与可选 MVVM 新流程按后续阶段推进。此处未改引擎动画实现，也未将整个客户端迁移到新入口。

## 阶段 4 Modal、结果与排队

**依赖 3。** 用 [Modal 打开和关闭](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L696)及[结果等待](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L898)核对改动。每次打开持有自己的答案、必要关闭和清理。等待玩家期间让出结构操作队列，排队请求单独保留。按提交后的有效栈计算输入和遮罩。

**可交付的流程。** 设置页直接嵌套恢复默认设置确认。强类型单实例重复提问只拒绝新请求，重开下层单实例需要显式返回。后台邀请用 `EnqueueDialogAsync` 进入同一容器的队列，轮到之前不占用窗口、输入或资源。弹窗已作答时锁定本次答案，清理成功后才交付。

**共享输入保护。** 按设计决策第 47.5、47.10 节实现 `InputGroup`。设置页有未保存内容时，关闭、返回按钮的 `BindClick` 与 `BindDismiss` 共用 `protect`。同帧正反顺序触发或同步重入都只询问一次。验证嵌套弹窗独立处理 Escape，点击遮罩期间栈顶改变不会误关下层。选择继续编辑、取消或失败后能重试，业务禁用的按钮仍不可用。独立组、整页保护及缓存重开互不误解锁。

**验收。** 让邀请在排队时、被重连提示覆盖时、玩家作答后分别过期。核对只取消对应请求、下层单独移除、重连仍可交互及已接受答案不被撤销。原生关闭或必要清理失败返回原始错误。让上层同时关闭，确认失效邀请没有激活通知。使用 [Godot 领奖](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L331)验证同一帧恢复后紧跟的奖励窗与排队邀请顺序。

### 阶段 4 无动画实现与验证

[强类型弹窗](../src/UIFramework.Core/Dialogs.cs)按打开身份持有答案与取消登记，等待作答和待显示队列均不占结构队首。重复的单实例问题只拒绝新请求。队首轮到时才预留单实例。最后一个窗口关闭、必要清理完成并恢复直接等待者后，内核复核容器是否仍空闲。定向关闭的取消规则见阶段 10.7。

[提交前复核](../src/UIFramework.Core/WindowRequest.Modals.cs)会跳过已过期的恢复目标。[帧内核](../src/UIFramework.Core/UIKernel.Modals.cs)按最终栈顶处理激活、输入和共享或独立遮罩。被覆盖的提问可独立清理。已作答的关闭写入失败时，先回滚本次关闭的显示变更，再清理无法重新作答的窗口。交付保留原始异常，附加错误通过 `UIFailure.GetSecondaryExceptions` 查看。

[输入绑定](../src/UIFramework.Core/WindowView.cs)支持单绑定、`CreateInputGroup()` 和 `protect: this`。两端在共享遮罩切换栈顶时清除按下记录。选择哪个原生按钮由项目页面处理。普通注册式窗口的无目标返回须显式传入 `playAnimation`。强类型 `CloseCurrentAsync()` 与 `CloseToAsync(reference)` 直接走本阶段内核。

**代码快照 `7eb5750` 的验证。** 复跑命令沿用阶段 3。单独回放使用 `dotnet test tests/UIFramework.Tests -c Release --filter FullyQualifiedName~ModalKernelTests`，本机使用 `DOTNET_ROLL_FORWARD=Major`。

- Release 通过 Core 349 项、MVVM 154 项、MVVM 生成器 10 项。新增[阶段 4 用例](../tests/UIFramework.Tests/ModalKernelTests.cs)29 项，覆盖同帧输入与重入、嵌套后重试、延迟清理、交易快照、队列与覆盖取消、取消截止点、重复等待、过期引用、同帧跨容器发布、原生失败、工作线程拒绝和停机。手动宿主保留一个窗口和 64 条待显示邀请，预热 128 帧后再推进 10,000 帧，当前线程分配增量为 0 字节，只加载原窗口。不含建窗、入队、回调或引擎成本。
- Godot 4.7.2 .NET headless 的[纯 Core 原生场景](../tests/UIFramework.Godot.CoreTests/Main.Dialogs.cs)通过。隔离 Demo 客户端 165 项、寿命 19 项通过，故意触发的异常会输出日志。[领奖流程](../Demo/Godot/Tests/DemoApp.Tests.cs)验证退出确认先返回任务详情，领奖后才显示同定义的排队邀请，Esc 返回拒绝。真实场景的按钮与键盘焦点由[项目页面](../Demo/Godot/Scripts/ClientModals.cs)设置。
- [Unity 原生测试](../tests/UIFramework.Unity.Tests/NativeNodeTests.Stage4.cs)覆盖组内互斥、业务禁用、遮罩按下与松开跨越栈顶更换、嵌套与队列。Unity 6000.3.24f1 参考程序集外部编译通过，保留既有 `preferredFocus` 字段 CS0649。目标版本缺匹配编辑器许可，未运行该版 Play Mode。Unity 2022.3.62f3 隔离 Play Mode 11/11 通过，临时副本只调整项目版本及依赖元数据。仓库仍固定 Unity 6000.3.24f1。随包 Debug Core DLL 和便携 PDB 的 SHA-256 已分别与本地构建输出比对。
- 中英文手册与 API 更新通过 100 个 Markdown 文件、32 组双语页面的代码、链接及锚点检查。未做整站渲染、导出或原生整帧分配测量。手写强类型路径当前无转场，完整客户端及注册式示例的后续迁移另行推进。

## 阶段 5 转场与宿主调度

**依赖 3、4。** 将 [转场流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs)与[效果声明](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Transitions.cs)分开。容器默认、页面配置、调用覆盖逐层决定一组效果，显式配置的 `shared` 段随组执行。项目通过 `WithArgs` 提供类型化参数或读取实际的 `Source` 和 `Target`，自行判断是否跳过表现。保留直接返回所需的覆盖和打开身份。Tab 只提供声明顺序。按设计决策第 47.16 节，每个进度转场系统用自己的类型化数组保存并行播放的状态和参数。View 共享系统，组持有可校验代次的句柄。

**验证转场时序。** 在阶段 2 的同一用例中加入转场。让数据准备、动画结束、转场清理和交付落在不同帧。首帧内容和布局正确，播放期间输入受保护，整组清理结束后再提交并通知进入。重复带参打开同一可见 Panel 只更新数据。退场成功提交后才取消令牌并调用 `OnClose()`。窗口准备失败或操作取消时不发进入完成通知。只有动画失败时仍应完成进入，见阶段 10.4。

**两条播放路径。** 内核更新活跃的进度回调，项目可通过异步接口交给 Unity Timeline 或 Godot 原生播放器。普通主动停播按提前完成处理。内核请求取消时先停止写入，整组结束后统一清理。项目负责恢复自己的表现属性。时长、延迟、错峰和速度由可调资源提供并标明单位。

**两端验收。** 在 [Unity 时间线](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/TimelineTransitions.cs)和 [Godot 转场](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/Transitions.cs)验证跨页来源、不同播放顺序、单段失败、外部停播、父页关闭与迟到完成。未停写前不回收参与对象。父页退场前先恢复子树已提交状态。取消期间不重复释放遮罩、实例或输入保护。

**预算。** 在同一 UI 线程优先满足当前需要，剩余时间才补列表缓冲行。按需用宿主的一个时间预算限制下一项创建，沿用已有进度。记录单次实例化超时。必要提交、清理和结果交付不受时间预算限制。

### 阶段 5 实施与验证

**接入范围。** 阶段 1 至 4 的强类型 Panel、Stack、Modal、结果弹窗和内嵌 Tab 共用 [WindowRequest](../src/UIFramework.Core/WindowRequest.Transitions.cs)。同一次打开保存选定效果和来源打开记录。导航 API 与转场上下文均不保存关联控件或定位回调。直接返回按打开记录比较，跨层或跳过已过期弹窗时重新选择。重复带参打开可见 Panel 只更新参数。注册式节点和原焦点路径留待整体迁移。

**帧与寿命。** 每个帧泵共享 [UIFrameClock](../src/UIFramework.Core/UIFrameClock.cs)，先推进全部上下文的当前工作，再按剩余时间补列表缓冲行。默认预算 1 毫秒，可用 `PrewarmBudget` 修改，`PrewarmOverruns` 记录超时步骤。父页退出前撤销子请求，等待停写、清理及预览回滚。退出期间拒绝新的子切换，包括跨层关闭的中间弹窗。整组启动或取消期间同步收到的异步回执仍留到下一次收集。

| 验证环境 | 结果 |
| --- | --- |
| .NET SDK 11.0.100，Release | Core 387 项、MVVM 154 项、MVVM 生成器 10 项通过。覆盖嵌套退出、销毁来源、同组回执重入、过期目标、失败重试和共享预算 |
| [生产代码测量](../tests/UIFramework.Tests/ProgressSystemTests.cs) | 32 段扩容分配 3552 B。容量稳定后 3200 次预留与释放共 0 B，单段连续 512 帧含采样共 0 B。未计入创建窗口和效果配置 |
| [独立原型](../tests/TransitionSystemProbe/Probe.cs) | 32 段预热后 0 B。三轮各 100000 次播放、300000 次 Process，均为 0 B |
| Godot 4.7.2 .NET | 本次无头原生套件通过。此前客户端 166 项、寿命 19 项通过 |
| Unity | 6000.3.24f1 引用编译 0 错误，保留已有 `preferredFocus` 的 CS0649。未安装对应编辑器。隔离项目使用 2022.3.62f3，原生 Play Mode 12 项、客户端 5 项通过。仅客户端测试副本使用匹配 Mono.Cecil 0.11.4 的 Weaver |

移除导航定位参数后，[共享段回归](../tests/UIFramework.Tests/TypedContainerTests.cs)用结构体携带物品 ID，验证直接返回保留参数、换绑后跳过绘制，以及取消后重试。方法组转换检查实际签名。两端原生用例用 AnimationPlayer 和 PlayableDirector 验证主动停播、异步段迟到、取消、失败、直接返回和父页退出。两端对比卡共用进度系统，关闭左卡后再打开会复用空位。

## 阶段 6 可选 MVVM 的生成和织入

**可选窗口生成。** 基于阶段 2 的定义验证[窗口生成器](../src/UIFramework.Generators/UIResourceGenerator.cs)。独立验证无参、带参、带结果的定义与手写定义共用同一套调用。在 Godot 及 Unity 实际编译器中验证可独立安装，无需引用 MVVM。

**可选 MVVM，依赖 2。** 对照 [绑定计划](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingPlans.cs)、[控件生成器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Generators/ControlAdapterGenerator.cs) 和 [Weaver](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Weaver/ViewModelWeaver.cs)，先约定来源类型、属性、动作和方向的描述。C# 使用生成的强类型成员，编辑器保留稳定字符串路径。两个入口解析到同一成员和执行路径，场景不保存构建内编号。

**编译顺序。** MVVM 生成器先产生绑定成员，为固定实例、显式可替换来源和窗口参数提供强类型路径。编译完成后 IL Weaver 注入属性通知、显式依赖和静态注册。核对 [Godot 编译目标](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/build/UIFramework.Mvvm.targets)、[Unity IL 后处理器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Unity/Editor/CodeGen/MvvmILPostProcessor.cs)和依赖程序集注册。计算属性只使用显式依赖，覆盖跨 VM 路径，不推断 getter，也不引入专门 Analyzer。

**验收。** 同一报价和按钮用强类型、字符串分别绑定，逐项核对结果。缺失成员、类型错误和依赖环必须暴露。用 [跨程序集样例](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.ProviderFixture)覆盖玩家 VM 在独立程序集、页面在主工程的情况。验证增量重编译不重复织入、各引擎注册不丢失、Core 独立项目不加载 Weaver。

### 阶段 6 实施顺序与验收

依据[设计决策 47.11 和 47.13](design-decisions.md#4713-mvvm-的数据来源与刷新)。阶段 6 交付可编译、可执行的生成与织入链路。每项先在对应测试项目重现缺口，再完成最小改动、复测并提交。复用已有运行时验证绑定，完整的刷新调度与可见性管理在阶段 7 验收。

- [x] **独立窗口生成。** 在 `tests/UIFramework.Tests/GeneratorTests.cs` 编译无参、带参和结果弹窗的消费代码。扩展 `src/UIFramework.Generators`，由 `[Window("UI/Item")]` 生成与手写定义相同的 `Views.Item`。无 MVVM、无 Weaver 的项目也能独立使用，验证资源、签名及调用。
- [x] **生成绑定来源。** 在 `tests/UIFramework.Mvvm.Generators.Tests` 编译使用方，覆盖 `vm.AsSource()`、`BindingSource<TVm>`、`this.ArgsSource()`、嵌套 VM 和结构体参数。结构体来源的声明方式见下文的统一规则。扩展 `src/UIFramework.Mvvm.Generators` 与 `src/UIFramework.Mvvm`，验证一至三个输入的 `Bind.Apply`、只读标量 `args.ItemId`、同类型的两个 VM 和错误类型拒绝。运行时禁用反射、动态委托调用和按字段装箱。
- [x] **通知与依赖。** 在 `tests/UIFramework.Mvvm.Tests` 和 `tests/UIFramework.Mvvm.ProviderFixture` 验证强类型与字符串访问一致。更新 `src/UIFramework.Mvvm.Weaver`，织入显式依赖、通知和静态注册，检查跨程序集、重复织入、依赖环、成员缺失及相等但引用不同的 VM。
- [x] **窗口交付。** 在现有窗口参数提交边界验证整组通知。一次成功换参只让该窗口的参数绑定失效一次，包含未变化字段的绑定，多个路径共用一个处理函数。失败或取消不发布。只改 VM 内部成员仍按成员通知。禁止参数逐字段比较、逐成员通知、独立队列或 `ArgumentChanges`。Core 不引用 MVVM。
- [x] **交付验证。** 运行下文的 Core、MVVM 与生成器测试，检查 Unity 与 Godot 的实际生成和织入链路、同步程序集、两端示例以及双语指南。记录真实执行结果、未覆盖项和审查修复。

### 阶段 6 补充 · 类与结构体共用 `[ViewModel]`

背包和商店可共用同一个 `EquipmentArgs`。需要用 `this.ArgsSource()` 绑定它时，在声明该结构体的程序集中引用 MVVM、启用生成器并标记 `[ViewModel]`。仅通过 `Parameters` 或 `OnSetArgs` 读取的普通窗口仍可只安装 Core。详见[结构体参数示例](design-decisions.md#公开-api--可替换的绑定来源)。

- [x] **生成一次。** [来源生成器](../src/UIFramework.Mvvm.Generators/BindingSources.cs)在声明类型的命名空间中生成来源和扩展，沿用类型的有效可见性。删除根据窗口及调用点推断结构体来源的逻辑。用两个功能程序集验证它们共享同一公开类型，调用方即使没有启用生成器也能使用该扩展。
- [x] **分开验证值和引用。** [Weaver](../src/UIFramework.Mvvm.Weaver/ViewModelWeaver.cs)仅织入类 VM。验证结构体字段和属性只读、嵌套 VM 可观察和双向编辑、换参成功后切换来源、失败时保留原来源。未标记的参数不生成来源。
- [x] **迁移和验证。** 只迁移使用结构体绑定的声明。同步双语示例及 Unity 包内的 MVVM、生成器和 Weaver。验证跨程序集编译、运行时绑定及引擎接入，Unity 仅用 `-batchmode -nographics`。

**补充验证。** Release 通过 Core 413 项、MVVM 336 项、生成器 23 项。独立编译 Contracts、Bag、Shop 和 Game，只有 Contracts 启用生成器，三个消费项目共同使用它公开的 `ItemArgsSource`。验证未标记参数、文件局部类型及其嵌套类型均不生成来源。包内 MVVM、Weaver 的 DLL 和 PDB 及生成器 DLL 与 Release 产物逐字节一致。

Unity 和 Godot 的装备对比用例分别核对两张卡的内容与位置。Unity 2022.3.62f3 隔离副本通过 Play Mode 15 项，日志确认 `-batchmode -nographics` 和 `Renderer: Null Device`。仅测试副本适配旧版包依赖及 Mono.Cecil 0.11.4。Godot 4.7.2 .NET 无头运行通过客户端 193 项、寿命 19 项。未验证 Unity 6、GPU 画面及导出包。

### 阶段 6 实施记录

**发布与首读。** 窗口仅公开候选参数 `Parameters`。参数声明程序集生成的 `ArgsSource()` 通过静态选择器读取结构体字段、属性和嵌套 VM，直接 VM 路径在 MVVM 内部读取。每个窗口保留一份内部提交快照，沿用原有回滚与发布时机。Core 在 `FinishArgs(true)` 保存强类型快照，所有窗口发布后才在通知阶段触发回调。首次打开时声明的固定来源、可替换来源和窗口来源一起等到准备成功。空的显式来源等待首次赋值。绑定通过现有刷新队列合并，参数没有逐字段比较或独立队列。相同参数再次成功提交也发一次通知。普通 VM 成员继续按路径刷新。完整隐藏、休眠、输入批处理与订阅数组优化留在阶段 7。

**审查修复。** 回归覆盖同批窗口中即时处理函数抛错、失败或取消后旧参数仍可用、迟到完成、相同参数重交、多个输入共用一条绑定、首次赋值前已有待刷新项、回调重入时命令重新定位、A → B → A 的旧连接失效。织入时拒绝数组中间路径与声明环，订阅时检查实际对象组成的间接循环。

**验证记录。** 本阶段独立基于 `main-dev` 的 `ee77d79`，未引入阶段 5。SDK 11 Release 通过 Core 350 项、MVVM 172 项、MVVM 生成器 15 项。Godot 4.7.2 .NET 的独立窗口生成用例通过，客户端织入 10 个 VM，功能 165 项、寿命 19 项通过。文档检查覆盖 100 个 Markdown 文件和 32 组双语页面。

**Unity 验证边界。** 6000.3.24f1 的 Core 适配器与原生用例引用编译通过（已有 CS0649 一条），未安装该版编辑器。阶段 6 的最终程序集在隔离的 2022.3.62f3 中运行 Play Mode，独立窗口生成与 Core 原生用例 11/11、客户端 5/5。场景准备、Core 和客户端独立日志均记录 `-batchmode`、`-nographics`、`NullGfxDevice` 与 `Renderer: Null Device`。首轮客户端 3/5，Game View 无法初始化且默认 640×480 下设置按钮越界。无图形模式下测试改用 CanvasScaler 的 Expand 适配屏幕，保留射线命中与点击断言。未验证 GPU 绘制。仅客户端测试副本使用匹配 Mono.Cecil 0.11.4 的 Weaver。

**阶段 5 集成。** 与阶段 5 的 `ce1d9b6` 做 `git merge-tree` 检查，仅 Core DLL/PDB 出现冲突。集成后应从合并源码重新生成程序集，并核对转场首帧与绑定首读顺序。两条分支仍独立，未验证组合行为。

## 阶段 7 按变化刷新控件并管理 VM 寿命

**依赖 3、6。** 从 [运行时](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/MvvmRuntime.cs)、[绑定作用域](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.cs)、[刷新逻辑](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingUpdates.cs) 和 [帧入口](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/MvvmFrameDriver.cs)改造。按[第 47.13 节](design-decisions.md#4713-mvvm-的数据来源与刷新)接入固定实例、`BindingSource<TVm>` 与 `this.ArgsSource()`。普通 C# 绑定直接指定来源，业务维护 VM 实例。窗口参数更新沿用既有准备与提交边界。

**同步路径。** 首次绑定读取当前值。依赖变化只登记受影响的绑定。输入事务结束统一刷新交互状态，普通展示在绘制前合并，按用途给默认值并支持显式覆盖。完全隐藏的页面只记变化，重新可见前增量补齐，休眠实例停止订阅。两个 UIContext 共用运行时时只刷新一次。

**寿命路径。** 以实例身份重接跨 VM 依赖。显式替换时立即使旧连接失效，窗口参数来源随成功提交切换，取消或失败保留原连接。绑定不接管业务 VM 的释放责任。完成事件驱动任务观察，结果已处理就解除跟踪。关闭时回调独立收尾，异常仍由原操作观察。

**验收。** 数量连续修改、余额变动、双向输入一次写两个值、setter 写入后抛错、替换值相等的不同 VM、回调自行关闭及快速重开逐一测试。核对计算次数、控件写入、可用状态、错误身份和订阅数。重新覆盖 [绑定暂停](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/BindingPauseTests.Frame.cs)、[命令与寿命](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs) 的相关路径。

**已知回归风险。** 把四个问题固定为独立测试。玩家已作答时取消不能留下无响应的弹窗。集合局部构建失败后，下一次有效变更仍能同步。更换来源后，旧集合晚到的通知不污染新列表。值相等的不同 VM 不能共用命令忙碌状态。前两条分别在阶段 4 和 8 检查，后两条在阶段 7 与 8 联合检查。

### 阶段 7 实施清单

**依据与边界。** 遵循[设计决策第 47.13 节](design-decisions.md#4713-mvvm-的数据来源与刷新)，从阶段 6 的 `48ad9b6` 开始，目标分支 `main-dev`。复用现有可选 MVVM、宿主帧入口及 UI 线程约定。框架运行时禁止反射。保留普通 C#、生成成员和引擎适配，暂缓 unsafe、混合存储和阶段 8 虚拟列表。每项先添加可重现的测试，再实现、回归、审查并提交。

- [x] **成员通知与订阅。** 在 `src/UIFramework.Mvvm.Weaver/ViewModelWeaver.cs`、`src/UIFramework.Mvvm/Notifications.cs`、`BindingScope.Typed.cs` 和生成成员入口按引用身份及成员编号连接。用可复用的索引双向链表、空闲槽和绑定持有的位置完成直接删除。稳定路径复用订阅，保留外部通知和跨程序集依赖。以 `DependencyTests`、`TypedSourceTests` 和织入测试核对重复路径、继承、旧分支与 A → B → A、首末观察者及无关成员零回调。
- [x] **刷新与回收。** 在 `BindingUpdates.cs`、`MvvmRuntime.cs`、`MvvmFrameDriver.cs` 中只处理受影响的绑定，复用带版本的双缓冲。按声明顺序读取最终值，避免遍历回调期间重入。用 `BindingPauseTests.Frame.cs` 验证跨来源去重、刷新中追加、注销并复用同一槽、异常隔离、空帧及两上下文共用运行时。
- [x] **通用双向输入。** 在 `Binder.cs`、`BindingSources.cs`、生成器、`BindingScope.Callbacks.cs` 及两端适配中实现 `TwoWay`。自动 setter 和显式提交共用调度。支持一至三个输入、不同编辑类型及订阅返回解除操作。原有输入走相同提交边界。用 `CallbackInputTests` 和强类型用例核对区间两次写入只读最终值、只读参数拒绝写回、校正回显、回显防重入、提交中销毁、setter 改值后抛错与原始异常优先。
- [x] **可见性和寿命。** 在 `MvvmModule.cs`、`BindingScope.cs` 和命令执行路径接入已提交的显隐与关闭状态。验证隐藏页补齐、可见模态背景、休眠重开、失败换参、主动释放、过期编辑与旧异步结果。命令按 VM 身份隔离，执行前检查资格。完成驱动的观察替代逐帧任务快照，结束后解除跟踪。覆盖 `RuntimeTests`、暂停及快速重开测试。
- [x] **实测与交付。** 在正式运行时对照稀疏变化、高频重接、空帧和重复编辑，记录遍历、实际控件写入和预热后分配。单独说明首次连接与容量增长成本。同步两端示例、双语文档和引擎实际引用的程序集。运行 Core、MVVM、生成器 Release 测试、文档检查和 Godot 无头验证。Unity 只在隔离项目用 `-batchmode -nographics` 运行，核验每次启动日志中的空图形设备和测试 XML。独立审查修复后提交，PR 标明阶段 6 依赖、实测范围及剩余风险。

### 阶段 7 交付记录

- **范围。** 保留 Core 可选扩展和宿主帧入口。每个运行时按 VM 引用和成员编号复用上游监听，订阅使用索引双向链表。原有字符串入口与强类型入口共用带版本的刷新队列。只对本批待刷新的绑定排序。强类型双向输入默认即时，旧入口保留原有默认值。任务完成线程只投递回执，UI 线程处理已完成项。显式等待和关闭才允许任务快照。
- **寿命。** 隐藏页增量补齐，模态下仍可见的背景照常更新。缓存时撤销展示、断开监听，重开按已提交参数读一次。动态集合重开重建，保留阶段 8 对局部失败恢复、排序、增量列表和虚拟化的工作。命令用 VM 身份和命令名区分忙碌状态，多个命令等待同一强类型窗口关闭时可延后释放 VM。
- **审查与修复。** 补测 Tab 首显和首次切换失败、旧输入跨休眠、换源时首个回调修改旧实例、跨 VM 多条计算依赖命中同一绑定，以及刷新中槽位复用。命令资格要求公开布尔通知属性。继承可沿用原成员，显式声明依赖的只读重写使用派生类型编号。同名隐藏或可写重写在构建时拒绝，避免通知误投和重复织入。
- **实测。** 在 .NET 11 SDK、Release、net10.0 测试项目上运行 `RuntimeCostTests`，按当前线程统计托管分配。1,027 条实际强类型绑定含 1,024 条无关展示，某次首次连接及扩容合计 857,936 B，受共享元数据预热影响。预热后各 1,000 次操作的数据如下。销毁节点后订阅数由 1,027 降为 0。另有 `IndexedNotificationTests` 的 501 次写入只命中 1,002 条相关边，无关边访问为 0。独立原型数据见第 47.13 节。

| 场景 | 新增控件写入 | 预热后分配 |
| --- | --- | --- |
| 空帧 | 0 | 0 B |
| 改金币并逐帧刷新 | 即时 1,000、展示 1,000、无关 0 | 0 B |
| 连续编辑后刷新一次 | 即时 1,000、展示 1、无关 0 | 0 B |
| 两个已有观察者的 VM 逐帧切换 | 1,000 | 0 B |
| 其中一个 VM 每次离开都失去最后一名观察者 | 1,000 | 128,000 B |

- **验证。** Release 下 Core 350、MVVM 210、生成器 15 项通过。Godot 4.7.2 .NET 无头运行 Core 场景、客户端 168 项和生命周期 19 项通过。Unity 仅在隔离副本通过 2022.3.62f3 Play Mode 核心 11 项、客户端 5 项。资源准备和每次测试日志均含 `-batchmode`、`-nographics`、`NullGfxDevice` 和 `Renderer: Null Device`。本机无 Unity 6 编辑器，6000.3.24f1 引用编译仅覆盖 Core 适配和测试，有原有 CS0649 警告。隔离客户端用 Mono.Cecil 0.11.4 重新编译同源 Weaver，交付程序集仍用 0.11.5。未验证图形输出或导出。
- **集成。** 本分支叠在阶段 6 的 `48ad9b6` 上，目标为 `main-dev`。阶段 5 单独评审。与阶段 5 集成时需按合并后的源码重新生成 Core DLL 和 PDB。

## 阶段 8 统一列表控件

**依赖阶段 7。** 从 `080f9d3` 开始，向 `main-dev` 提交独立 PR。依据[统一列表控件](design-decisions.md#4714-统一列表控件)和[行身份与自定义表现](design-decisions.md#4715-行身份与自定义表现)。保持可选 MVVM，复用阶段 7 的来源、订阅和绘制前刷新。阶段 5 单独评审。列表无需改动窗口导航或接管项目效果。

- [x] **布局和复用。** 在 `tests/UIFramework.Mvvm.Tests` 先覆盖空、首尾、部分可见、横竖网格、窗口缩放与大跨度滚动。在 `src/UIFramework.Mvvm` 按最终视口和缓冲量计算范围，稳定键匹配，先回收再补建，验证预算用尽与中间请求被替代。
- [x] **强类型绑定。** 扩展 `Binder` 和集合绑定，提供 `Bind.Items(list, vm.Items, key: ..., setup: ...)`。每个原生行只设置一次。覆盖同键新 VM、移动、增删、重置、旧来源回调、重复键、首显等待、局部失败恢复、隐藏、休眠、释放和换绑期间的输入。
- [x] **原生控件。** 在 `src/UIFramework.Mvvm.Unity/Runtime` 和 `src/UIFramework.Mvvm.Godot` 各提供一个 `ListView`。验证原生行模板、尺寸和布局、实际滚动、两端定位、按键等待、可见行遍历及带代次的查询。用 A → B → A 复用验证旧图标、过期点击和项目效果均不能污染新绑定。
- [x] **使用示例。** 在 `Demo/Unity`、`Demo/Godot` 与中英文指南中展示实际控件、固定绑定和业务提供的不同动作。验证详情中取消收藏、筛选、移除与返回。项目可选效果通过原生控件实现，不冻结列表，不引入动画专用入口。
- [x] **成本与交付。** 比较 1,000 和 10,000 项，视口 20 格，缓冲共 4 格。区分空闲、少量属性变化、滚动复用、索引及 VM 观察者开销。记录活动行、订阅、耗时和分配。同步发布程序集，审查并回归 Release 测试、文档、Godot 无头和隔离 Unity `-batchmode -nographics` 测试。记录未覆盖项。

### 阶段 8 后续整合

- 列表绑定只维护一个运行时。代码通过 `Binder.Items` 连接数据与控件。编辑器保留 Collection 配置，指向同一 `ListView`，用生成的成员访问器读取来源和行键。移除按条目创建独立目标的旧接口、工厂和来源映射。
- Unity 的 `RowPrefab` 与 Godot 的 `RowTemplate` 由控件持有。行内使用 `Item` 和父级已有的来源名。模板差异由行内子控件表达。商店、背包、示例与静态预览使用同一套行复用规则。
- 高频滚动复用排序比较器和生成通知监听器。仅在换源或挂接命令时创建回调。验证单监听器复用、外部多播、手写事件、解绑失败、回调内重新订阅、旧 VM 释放及 A → B → A。
- 新建列表默认推荐 `ObservableList<T>`，按值报告集合变化。需要标准集合通知或 `ApplySnapshot` 时使用 `ObservableCollection<T>`。两者都支持代码绑定和编辑器绑定。Unity 2022.3.62f3 无图形 PlayMode，10 万项、整数键、滚动并修改 100 个 VM、替换一项再移动相邻项。预热后，每步分配从 `3567661` 的 1,723 B 降至标准集合的 312 B，换用 `ObservableList<T>` 为 0 B。仅计滚动、数据修改和同步绑定刷新，不含渲染、创建 VM 或扩容。
- 同一刷新内只记录一个变化区间，刷新时按最终集合更新键索引。等量替换和移动只处理覆盖范围，增删及不等量替换处理后缀，重置、未知位置或换集合才要求全量重建。验证覆盖按区间读取、预热后局部移动零分配、隐藏期间合并、键冲突、失败重试及读取时再次修改。
- 回归检查覆盖来源 A → B → A、迟到加载、重复键、换行后的命令参数、预览、隐藏、释放和重新打开。只允许当前来源的行响应输入。同一键只能对应一个活动行。核对两个引擎的真实控件及现有代码绑定的分配测试。

本次整合在 `6ac5900` 上验证。Release 测试通过 Core 665、MVVM 355、生成器 23 项。Godot 4.7.2 无头运行通过客户端 201、MVVM 37、生命周期 19 项以及编辑器配置和预览检查。Unity 使用隔离的 2022.3.62f3 工程和随包 MVVM 程序集，以 `-batchmode -nographics` 通过 47 项 PlayMode 测试、编辑器预览及 WebGL 示例逻辑测试。未验证 Unity 6000.3、浏览器导出或 IL2CPP。回归期间发现已缓存背包重新打开后按钮不响应，休眠逻辑已限定到尚未分配条目的序列化行。

### 阶段 8 交付与验证

- `Binder.Items` 支持生成的 `ObservableList<T>` 及 `ObservableCollection<T>` 属性。每个视口一个绑定，行只借用 VM，物理行按峰值保留。普通节点初始化只等可见区。无动画的强类型窗口在参数提交后的绘制前刷新挂接行，异步行可用性通过定位等待或查询确认。带动画的首帧时序见阶段 10.2。后续整合已将两端商店和背包迁移到统一列表。项目自行决定效果和筛选。
- 复审修复暂停期间清空后残留的滚动范围、旧集合回调、手动滚动后先到的加载回执、同键旧行失败误伤新请求、缓冲失败阻断首显、隐藏时完成加载、Unity 父层准备参数期间新行的输入恢复。Godot 飞行效果只保留几何快照，检查代次、筛选与位置，跳过失效返回点。时长由详情场景按秒配置。
- Release 实测使用 `OnlyBufferedItemsAreLiveAndIdleFramesDoNotAllocate`，SDK 11，UI 线程，真实 MVVM 与测试视口，单列 20 个可见格、每侧 2 个缓冲格。两组均创建及设置 24 行，活动订阅 25 条（含集合属性），释放后为 0。下表为同次运行预热后的每次耗时（微秒）和线程分配（字节），不含引擎绘制。普通项各 1,000 次，移动 20 次。耗时仅作本机样本。

| 项数 | 空闲 | 可见及屏外各改一个属性 | 往返滚动一格 | 边界 VM 已有其他观察者时滚动 | 末尾移动并刷新 |
| --- | --- | --- | --- | --- | --- |
| 1,000 | 0.029 / 0 | 0.613 / 0 | 3.893 / 264 | 3.549 / 32 | 35.900 / 72 |
| 10,000 | 0.057 / 0 | 0.499 / 0 | 4.000 / 264 | 4.005 / 32 | 108.165 / 72 |

- 滚动只核对缓冲范围，不扫描所有 VM。额外观察两个边界 VM 仅用于对照首次订阅及最后解绑成本，生产代码不持有离开的 VM 观察者。上表记录的是引入增量更新前按 O(N) 重建键索引的结果。首次索引分配 38,136 / 362,136 B，两份可复用快照累计 76,272 / 724,272 B。重复键不发布部分索引。
- Release 测试 Core 350、MVVM 245、MVVM 生成器 15 全通过。Godot 4.7.2 .NET 无头原生 Core 场景通过，客户端 188、生命周期 19 全通过。Unity 2022.3.62f3 隔离 Play Mode 通过 Core 11/11、客户端 8/8。包括资产准备在内的启动日志均有 `-batchmode -nographics`、`NullGfxDevice` 和 `Renderer: Null Device`。客户端隔离副本仅为旧版编辑器适配依赖和 Weaver（Mono.Cecil 0.11.4），发布文件仍取正式构建。Unity 6000.3.24f1 仅编译 Core 适配器及测试引用，已有 CS0649 一条。未在 Unity 6 编辑器、图形设备或导出包中验证。
- 集成时以 #4（含 #2、#3）和 #1 为基础，合并设计记录并重建 Core DLL/PDB。#5 完成了入场时序调整，详见阶段 10。

## 阶段 9 两端可视化制作与静态预览

**待定。** 以下范围仅供讨论，本次集成不实施。

**依赖 7、8。** 在 [Unity 编辑器](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Unity/Editor) 用 UI Toolkit 和 UXML 描述布局，用 C# 处理绑定与交互，在 [Godot 插件](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Godot/Editor)提供同等配置。用独立样本保存预览值。移除运行时 ScriptableObject 与 Resource VM 实例来源和克隆流程，保留引擎资源对控件和样本的描述。

**验收。** 同一张物品卡分别由代码与可视化配置，绑定同一数据并核对显示和点击行为。检查保存重开、撤销重做、实例覆盖、路径失效提示和退出预览后的控件恢复。预览不得构造业务 VM、执行命令或污染运行数据。实时预览留待后续评估。

## 阶段 10 完整接入、验证与本地交付

### 10.1 集成演练

- [x] 在独立分支合入阶段 8 的 `40ed2a5`（含阶段 6、7）和阶段 5 的 `446c150`，以 `bc40141` 单独记录集成基线。合并两份设计和交付记录，保留无来源参数的导航接口和项目自行实现的列表效果，按合并源码重建 Unity Core DLL/PDB。时间预算测试改用宿主时钟。基线通过 Core 388、MVVM 247、生成器 17 项。
- [x] 阶段 9 仍待定。此次只验证已实现模块的组合和下述时序，未执行其余清理或发布工作。

### 10.2 分离入场显示与窗口提交

- [x] 复现首次打开和缓存重开先播放后写入内容。将进入页及选中子页的局部刷新放在异步准备完成后、布局与动画开始前。保留无动画路径、可见 Panel 原位换参及窗口外的整批发布语义。提交时去掉重复首读。
- [x] 按窗口引用区分本次参数交付与其他来源变化。直接 VM、结构体标量、嵌套 VM 和行内父窗口参数共用该规则。保留普通来源签名，结构体来源需用配套生成器重新编译。
- [x] 布局后按剩余预算复核可见行，处理折叠视口、等待期间的成员变更和延迟行失败。仅对进入页和可见行补刷，不刷新无关页面。缓冲行不阻塞开播。
- [x] 覆盖播放中取消、异常、销毁、迟到完成、重新打开及旧输入回调。取消后立即断开候选写入，等待原生播放停写再释放。取消返回保留隐藏页和已就绪行。

**本轮验证。** Release 通过 Core 388、MVVM 263（新增 16）、MVVM 生成器 17 项。转场系统探针预热后三轮各 100,000 次播放、300,000 次 Process 调用均分配 0 B。该数字只覆盖播放系统。文档检查通过 100 份 Markdown 和 32 对双语页面。

两端用原生列表检查缓存重开，首个动画样本中的文本从 Shield 换成 Sword，行实际可见、有布局宽度且输入受保护，提交后可点击。Godot 4.7.2 .NET 无头 Core 场景通过，客户端 192 项、寿命 19 项通过。Unity 2022.3.62f3 隔离 Play Mode 通过 Core 12/12、客户端 9/9。资产准备和测试均核对 `-batchmode`、`-nographics`、`NullGfxDevice`、`Renderer: Null Device`。仅隔离副本调整旧版包依赖及客户端 Weaver（Mono.Cecil 0.11.4）。Unity 引用的 Core、MVVM DLL/PDB 及生成器与正式 Release 产物逐字节相符。未安装目标 Unity 6 编辑器，未进行图形设备、像素画面或导出包验证。

### 10.3 窗口移除前统一检查子操作

关闭上层提示时，另一个页面的校验错误可能通过同步日志回调取消下层邀请。此时邀请的 Tab 动画仍可能写入控件。旧逻辑在准备结束时检查子操作，随后才在最终校验中决定移除哪些弹窗，两次判断之间可能发生新的取消。

**共用检查。** [#6](https://github.com/Zzz-x1/CommonGameUI/pull/6) 修复了校验期间的弹窗过期，[#7](https://github.com/Zzz-x1/CommonGameUI/pull/7) 补充了上层返回被取消的处理。在 `988dc81` 上将同一条[移除规则](design-decisions.md#父页退出时取消子转场)应用于强类型 Panel 关闭、Stack 返回或回到已有窗口、Modal 关闭和过期。沿用 `WindowRequest` 的移除集合和内核的等待机制，无需新增公开 API。

- 退出前仍提前撤销已知的子操作，避免父页动画采到未恢复的画面。最终校验可能触发业务回调，回调结束后由容器确定本次实际移除的窗口。统一检查这些窗口的子操作，保留页和仅隐藏的窗口不进入回收流程。
- 若有子页仍能写入，暂缓相关请求，保持输入保护。收到完成回执后重新核对移除范围，覆盖连带取消和多个子页先后结束的情形。等待期间不逐帧轮询，不重做准备或重播退场。提交后沿用现有的通知、缓存或销毁和结果交付顺序。
- 覆盖单窗关闭、一次返回多层、缓存重开和独立弹窗过期。确认未停写时不会调用 `OnClose` 或交付关闭结果，停写后各窗口只移除一次。验证上层返回取消时，下层已过期的邀请仍能独立结束。
- 在 [EmbeddedPageTests](../tests/UIFramework.Tests/EmbeddedPageTests.cs) 中暂停邀请的子动画，让校验错误回调取消邀请。确认子动画收到取消请求，邀请尚未缓存，问答和上层关闭均未交付。允许子动画结束后，验证问答取消、关闭成功、只回收一次且不重播上层退场。无关操作继续推进。

**统一检查复验。** 以 `988dc81` 为基线，新增 9 项均先失败，修改后全部通过。8 项从内核队列注入子操作，单独验证提前撤销之后的最后一道检查，覆盖两层子动画按不同顺序停写、保留目标继续切换和无关窗口照常提交。另 1 项通过公开生命周期回调验证缓存弹窗重开时若同时移除过期邀请，后续退出不会误报缓存复用。原有公开入口的校验回调、连带取消、上层返回撤销和写入期间取消用例一并通过。

- Release 通过 Core 458 项、MVVM 346 项、生成器 19 项。文档检查覆盖 100 个 Markdown 文件、32 对双语页面。
- Unity 2022.3.62f3 在新隔离副本中通过 Core 12 项和客户端 47 项。资源生成及两次测试日志均确认 `-batchmode -nographics`、`NullGfxDevice` 和 `Renderer: Null Device`。包内及两个副本的 Core DLL、PDB 与 Release 输出逐字节一致。仅测试副本适配 Unity 2022 依赖、UI 引用和客户端 Weaver。
- Godot 4.7.2 .NET 以 `--headless` 通过 Core 场景、客户端 192 项和寿命 19 项。未验证 Unity 6、图形效果或导出包。

### 10.4 可选转场的失败隔离

打开物品详情时，飞行图标失败仍应完成详情淡入并进入页面。沿用现有调用方式，不增加开关、公开状态或备用动画。行为边界见[设计决策](design-decisions.md#可选转场的失败隔离)。

**当前版本的验收范围。** 按[自定义转场的职责](design-decisions.md#原生动画的表现由项目自行管理)，在参与的 View 内或已有独立特效层内创建和清理临时效果。核对框架在正常结束、取消和效果失败后仍能恢复自身调整的顺序，保持其他遮层的相对顺序。自定义效果插入窗口同级节点，或自行修改窗口的父节点、同级顺序和显隐，均超出本版支持范围。本次只明确约定，不增加运行时检查或修改恢复逻辑。

- 强类型窗口、内嵌 Tab 和注册式容器采用相同规则。分别让选择、创建、准备、采样及异步播放出错。核对原始异常送达宿主，其他效果正常启动或继续，成功进入只通知一次。效果自身取消不代表窗口取消。
- 保持一个健康效果未完成，确认输入仍受保护。所有效果停写后逐项清理一次，包括部分准备的效果。项目表现清理出错仍继续其他清理。
- 另测撤销窗口操作、父页退出、销毁、迟到回执和缓存重开。真实取消仍要求所有相关效果停写。窗口资源、必要布局、原生显隐或排序恢复失败仍走框架错误路径。
- 更新受影响的中英文用法和引擎实际加载的包。验证 Release 回归、Unity 隔离项目无图形批处理及 Godot 无头场景。单独记录未覆盖的环境和场景。

### 10.3 与 10.4 验证记录

- 基线 `bec0515` 的 766 项 Release 测试通过，新增的最终校验取消用例失败。修复后，覆盖弹窗在子动画播放中、同批结束、连带取消和移除判断之后才收到取消等情形。检查未停写时不得提前缓存或交付，关闭上层提示时退场只播放一次。
- 注册式父窗退出前取消未完成的子页切换，等子动画停写并清理后才允许缓存。重开商店时仍选中“装备”，上一次的“材料”页不会在重开后生效。临时置顶只还原框架移动的元素，取消或单个效果出错均不改变其他遮层的顺序。
- 等待期间若隐藏面板被销毁或返回目标失效，本次关闭取消。若子页无法恢复原生层级顺序，重试关闭仍须保留原错误，不得把异常页面放入缓存。
- 完整 Release 回归通过 Core 443 项、MVVM 334 项、生成器 19 项。两条窗口路径均覆盖单个效果失败时其他效果继续。遮罩动画失败时仍须恢复正确的原生显隐。恢复本身失败时，先让关联的播放停止，再回滚并保留原错误。
- Unity 2022.3.62f3 隔离项目以 `-batchmode -nographics` 运行，逐次检查空渲染设备。Play Mode 通过 Core 12 项和客户端 47 项。客户端首次运行的三项失败中，两项重播检查计入了上一次取消日志，另一项在未改动的基线上复现。分别验证后台线程被拒绝、主线程记录原始异常，以及重播完成后没有新增错误。
- Godot 4.7.2 .NET 无头 Core 场景、客户端 192 项和寿命 19 项通过。两份 Unity 测试副本与包内的 Core DLL、PDB 均和 Release 产物逐字节一致。仅测试副本适配 Unity 2022 的包版本和客户端 Weaver。未验证 Unity 6、实际画面或导出包。

### 10.5 内嵌 Tab 按需创建

商店初选装备时，玩家可能从未访问材料或礼包。按[内嵌 Tab 的初始化](design-decisions.md#内嵌-tab-的初始化)移除 `EmbeddedTabs.Prewarm(string)`，迁移时删除对应调用，保留 `BindView` 和实际切换入口。

- 删除 Tab 后台请求、队列、标记、预算暂停和选择接管路径。沿用父页打开及切换请求准备嵌套初选子树。原生子节点已存在，未请求的页面隐藏且不可交互。即使连续空闲或缓存重开，也不创建其 C# View、不执行回调、不登记绑定。
- 核对首次切换、切回、关闭和重开。每个实例只执行一次 `OnCreate`。覆盖首显同步、`Prepare(load, apply)` 加载失败后重试时再次执行 `OnOpen`、关闭取消、迟到输入和写入。复验 10.3 的校验期间连带取消与 10.4 的可选效果失败隔离。补测等待子页停写时撤销上层返回，确保下层过期请求仍能独立完成。独立移除写入失败时销毁过期实例并交付原始异常。
- 保留资源预加载及列表共享预算。验证多上下文先补可见行再补缓冲行，零预算下可见行和选页继续推进。
- 同步中英文示例与 Unity 包内 Release 程序集和符号。运行 Core、MVVM、生成器和文档检查。Unity 仅在新隔离副本用 `-batchmode -nographics` 运行并核对空图形设备，Godot 用 `--headless`，两端均覆盖 Demo。

**10.5 验证记录。** 在 `ef5a2de` 上复验。下层过期与上层返回按两种顺序入队，撤销返回后上层恢复输入。上下层同时过期时，栈顶由自己的关闭请求处理。两个下层弹窗独立移除遇到写入错误时，首个销毁挂起期间两者都已隐藏，清理后各交付一次原异常。

- Release 全套通过 Core 449 项、MVVM 335 项、生成器 19 项。文档检查覆盖 100 个 Markdown 文件及 32 对双语页面。
- MVVM 的 `AncestorCancellationReachesItsCommandBeforeWaitingForChildren` 一次遇到 `ObjectDisposedException`，全套重跑及单独复跑 5 次通过。前置版本同一测试复跑 20 次有 2 次遇到 `ArgumentException`。此次未调整命令执行逻辑。
- Unity 2022.3.62f3 原生 12 项、客户端 47 项通过。资源生成和两次测试日志均确认两个无头参数及空渲染设备。包内 7 个程序集及符号文件与 Release 输出逐字节一致。仅隔离副本适配旧版包依赖、UI 引用与客户端 Weaver。Godot 4.7.2 .NET 无头 Core 场景、客户端 192 项和寿命 19 项通过。未验证 Unity 6、图形效果或导出包。

### 10.6 统一控件输入判定

**场景。** 商店内嵌确认框时，框架绑定的购买操作必须停止接收新输入，确认框和遮罩仍能响应。详情换参期间，显示的物品和待交付的参数可能不同，暂停该页的新操作。隐藏一个独立窗口时，其他窗口仍能使用。完整规则见[输入保护](design-decisions.md#输入保护)。

**原生输入边界。** 按[引擎与项目管理控件焦点](design-decisions.md#引擎与项目管理控件焦点)验收。项目负责键盘与手柄导航、原生焦点选择和恢复。直接监听 Unity `Button.onClick`、Godot `Pressed` 或自定义事件时，由项目在操作前检查所属 View 的 `IsInteractive`。保留适配器现有保护，不新增控件扫描或焦点系统。

**评审归类（`6ac5900`）。** Unity 用例向背景按钮直接注入 Submit，未验证键盘导航。Godot 用例注入 Tab 和 Enter 后，焦点移到背景按钮并触发原生事件，按钮状态改变，框架绑定的操作次数仍为零。这两项原生行为属于已说明的限制。若框架错误授予输入，或 `BindClick`、`BindDismiss`、MVVM 命令、双向写回绕过保护，仍按缺陷处理。

**跨容器验收。** 商店打开确认框后隐藏。没有其他弹窗时，重新显示商店应恢复原确认框的输入与焦点。若根容器已打开重连提示，Esc 和遮罩点击只交给重连提示。分别在商店隐藏和重新显示后取消未作答的确认框，清理后等待方应收到 `OperationCanceledException`，重连提示保留输入与焦点。验证两套接口仍拒绝在未激活或其他容器占用输入时打开新弹窗，已有弹窗的 `CloseAsync`、取消、过期和销毁仍遵守栈顺序和生命周期，且不会激活隐藏的容器。

- [x] **Core。** 公开的 `IsInteractive` 表示节点能否通过框架输入开始新操作。内部 `CanRouteInput` 保留通往子页的原生输入通路。隐藏父窗口时保留未作答的弹窗，同时释放输入。重新显示时尊重当前弹窗归属。已覆盖[嵌套弹窗、遮罩和原生恢复失败](../tests/UIFramework.Tests/ModalKernelTests.cs)。
- [x] **View 与 MVVM。** 框架绑定的点击、命令和双向编辑共用 `IsInteractive`。删除 `AllowsControlInput()` 及换参期间的输入例外。保留预览、隐藏和行复用检查。需要接收输入的测试节点显式显示，同时验证[隐藏节点拒绝输入](../tests/UIFramework.Mvvm.Tests/ModalInputTests.cs)。
- [x] **操作边界。** 换参期间拒绝新命令和编辑。失败或取消时，在[原生输入恢复前还原参数](../tests/UIFramework.Tests/TypedContainerTests.cs)。注册式窗口只保护目标实例，[同级窗口可发起关闭](../tests/UIFramework.Tests/OperationQueueTests.cs)。已有操作、按钮组和弹窗作答按原有时序结束。
- [x] **交付。** `bec0515` 上独立验证本节改动。Release 通过 Core 423、MVVM 339、生成器 19 项。Godot 4.7.2 .NET 无头 Core 场景、客户端 192 项和寿命 19 项通过。Unity 2022.3.62f3 隔离兼容工程 Play Mode 通过 Core 12 项、客户端 47 项，含对工作线程调用在写入或记录日志前即被拒绝的检查。所有启动均核对 `-batchmode -nographics` 和空渲染设备。包内 Core、MVVM 的 DLL 与 PDB 和 Release 产物逐字节一致。未验证 Unity 6、图形渲染或导出包。

### 其余阶段 10 工作

**基础验收依赖 4、5。** 两端先用普通 View 验证打开、返回、确认与关闭。启用列表和编辑器时再纳入 8、9 的用例。 前面每步都同步相应调用方与资源。最后串联两端的登录、设置、商店购买、奖励、背包排序返回、对比卡、邀请取消和缓存重开。对照 [Godot Demo 测试](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests) 与 [Unity 流程测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Tests/ClientFlowTests.cs)。验证从普通 View 逐页采用可选 MVVM，不需要修改已经可用的普通页面。

**移除旧路径。** 检查旧队列、分散的逐帧观察、自动控件焦点、旧运行时 VM 模板、过期 API、自动生成代码、引擎序列化引用和 Demo 脚本。仅删除已被本次契约替换的实现。测试与文档示例同时改成新调用，旧测试数不能作为新版正确性的证明。

**项目交付。** 统一 [中文指南](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/docs/site)和[英文指南](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77/docs/site/en)、示例工程、安装说明与 Demo 操作步骤。按工程约定检查差异和暂存区，只提交本次已完成且经过相应验证的改动，明确列出未运行的验证项。引擎真正引用的包内程序集属于交付内容，排除普通构建目录、工具和缓存。本轮用独立分支提交到 `main-dev` 的 PR，由仓库所有者审核和合并。

### 10.7 由内核统一调度结构请求

**内核与两端已接入。** 采用[请求驱动的单线程内核](design-decisions.md#472-内核架构与执行时序)。容器只入队，内核在宿主帧统一调度，启动操作时才保护输入，按操作隔离写入失败，按上下文统一发布成功的结构变更。普通结构请求统一按第 47.7 节截止点处理取消。

**统一两套提问接口。** 按[结果弹窗的作答、排队与取消](design-decisions.md#结果弹窗的作答排队与取消)核对注册式 `ShowDialogAsync<T, TResult>` 和强类型 `ShowDialogAsync(window, ...)`。房间结束时，玩家已确认的答案不能因取消房间令牌而丢失，也不能留下无法再次作答的弹窗。

- `Complete` 在 UI 线程立即检查令牌。已取消时按取消处理，否则立即记录首次有效答案。结果确定后忽略重复作答。
- 内核按原打开身份调度必要关闭，保留寿命和停机保护。与进行中的关闭协调，避免重复退场、通知或释放。普通关闭请求仍可独立撤回，框架的必要清理不随调用方令牌撤销。
- 依据有效栈移交输入，保留适配器的焦点处理，清理完成后才交付答案或取消。关闭或必要清理失败时交付原始异常。所有操作均在同一 UI 线程执行。

**现状复现。** 在 `main-dev`（`bec0515`）、#8（`30cea63`）、#10（`07ecb7b`）的独立源码副本上，以纯 C# 手动推进帧，资源已就绪，未启用动画。注册式 Panel 在打开、关闭调用各自返回时均已完成。强类型 Panel 的关闭在下一次 Tick 前已禁用原生控件，两次无令牌关闭还返回同一个对象。该结果仅记录旧行为。

- [x] **先固定调用边界。** 用手动帧对照两类入口。检查调用返回、第一次推进、异步回执、提交和交付五个时点。即使资源命中缓存，从入队到调度前也没有加载、创建、生命周期回调、原生写入、输入占用、子工作撤销或结果交付。启动前取消、目标已关闭和运行时拒绝均由内核交付。
- [x] **收拢执行入口。** 将 [UIKernel](../src/UIFramework.Core/UIKernel.cs) 的输入保护、关闭登记、模态预留和子操作撤销移到调度阶段。移除[注册式队列](../src/UIFramework.Core/ContainerOperations.cs)在调用栈内启动 `DrainAsync` 的路径。保留的入口都接到 `UIFrameClock`，测试宿主显式推进。禁止通过 `await`、资源回调或取消回调自行推进结构操作。
- [x] **固定一帧的范围。** `Advance` 开始时一次交换待收和本批缓冲。按入队顺序处理可执行队首，独立容器仍能同批提交。复用现有代次、唤醒和稀疏提交记录，不扫描挂起队列。验证冷加载、无动画同帧完成、停机无下一帧和空闲帧开销。
- [x] **分开请求与执行。** 每次调用保留独立结果，支持取消的请求保留各自的令牌。普通关闭和重叠关闭统一按请求取消。没有必须执行的弹窗清理时，截止前撤回最后一条请求须保留原窗口。按打开身份复用实际关闭，按[剩余请求](design-decisions.md#返回和定向关闭重叠)复核移除范围。覆盖播放中取消、子操作停写期间取消、最终复核前后取消、写入失败和旧实例重开。每次打开最多关闭一次，失败保留原始异常。
- [ ] **跨分支集成复验。** 对照 #6 的转场、#7 的按需 Tab、#10 的子操作停写和 #8 的输入路由。#9 的参数源保持独立，仅回归换参时序。合并文档时保留弹窗过期与子操作停写规则，将原位换参保护和最终写入期间的新请求统一到本节的启动时点。先跑相关纯 C# 用例，再核对两端帧入口和 Demo。Unity 仅运行 `-batchmode -nographics`，Godot 用 `--headless`。

| 重点验收 | 预期 |
| --- | --- |
| 同一帧发出两次关闭、两次多实例打开或两次无目标返回 | 入队时零额外保护。相同打开身份只退场一次。多实例分别打开，两次返回逐次退一层 |
| 同一次打开的两个普通关闭请求，且无弹窗清理 | 取消任意一条，另一条仍能完成。截止前两条都撤回则恢复原窗口，保留原身份和输入，不发关闭通知。截止后取消不改变结果 |
| 父页关闭在收集前或收集后入队 | 前者获准启动时撤销未提交的子工作。后者不干预当前批次，下一帧再判断 |
| 调度到未激活容器的新弹窗或排队提问 | 加载前拒绝，不占用遮罩和输入。发布前复核。已有弹窗的关闭、取消与过期清理仍能执行 |
| 写入、通知或直接等待者再次打开窗口 | 只入队，本次提交照常恢复交互。下一帧先处理直接打开的奖励，再检查排队邀请 |
| 栈 A → B → C，`PopToAsync(A)` 期间场景销毁页面 | 两类入口均对照正常返回。播放中或最终复核前销毁 B，C → A 只播放一次且不中断。成功后仅 A 留在栈中并恢复交互，B 无重复通知或释放。本次返回回滚时 B 不再出现 |
| `PopToAsync` 的目标有效性 | 调用时已失效或属于其他栈的目标报错。原 A 在首次 Tick 前、排队中或播放中被引擎销毁，均取消返回，不改选同类型的新实例 |
| 返回期间源页或容器销毁，或调用方撤回请求 | C 销毁时按剩余历史返回原 A。容器销毁或截止前撤回请求时取消返回。详见[外部销毁规则](design-decisions.md#跨层返回期间的外部销毁) |
| Modal A → B → C，返回 A 与定向关闭 B、C 重叠 | 只撤回返回则关闭 B、C。再撤回关闭 B 则仅关闭 C。全部撤回则历史不变。逐项核对结果、回调、输入归属和资源清理 |

**本分支验收。** [强类型用例](../tests/UIFramework.Tests/RequestSchedulingTests.cs)和[注册式用例](../tests/UIFramework.Tests/RegisteredSchedulingTests.cs)覆盖入队、执行、撤回、回滚与结果交付。两类入口共用宿主帧、受理顺序、最终写入检查和原生写入回滚记录。注册式保留原有生命周期和 Task 接口。启动导航的自定义宿主需实现 `IUIFrameHost`，在 UI 线程每帧推进 `Clock.Advance(deltaSeconds)`。附加节点和绑定已有 Tab 仍是初始化操作。

**调度初验。** 调度提交 `6b99d14` 的独立快照，Release 通过 Core 447、MVVM 334、MVVM 生成器 19 项。另用 22 个独立用例复核重叠请求、两套入口交错提交及写入失败。Godot 4.7.2 .NET 无头原生场景通过，客户端 192 项、寿命 19 项通过。Unity 2022.3.62f3 隔离 Play Mode 通过 Core 12 项和客户端 47 项，全程 `-batchmode -nographics`，日志核对 Null 设备。只在隔离副本调整旧版包依赖和 Weaver。未验证 Unity 6、图形效果和导出包。#6 至 #10 未合入本分支，合并后的联合回归另行记录。

### 10.8 精简公开接口

**已确认 A 至 F。** 本次直接更新源码调用、两端 Demo、测试及中英文指南。保留注册式和强类型两套导航入口，G 暂不实施。下游项目升级时需重新编译。

| 项 | 调用方迁移 | 回归重点 |
| --- | --- | --- |
| A | Tab 改用 `SwitchAsync(name)` | 同一 View 类型可以有多个名字，找不到名字仍报错 |
| B | 两端统一用 `UIFramework.Transitions.Select` | 引擎继续提供各自的效果工厂 |
| C | 在 `ui.GetMvvm()` 上调用 `RegisterFactory` | 注册与创建使用同一运行时 |
| D | 无动画用 `Transitions.None`，要求运行对象时用 `Transitions.None.Create(context)` | 即时运行仍遵守取消令牌 |
| E | 通过 `node.TransitionState` 读取阶段和进度，保留 `IsTransitioning` | 仅播放中有当前阶段，无快照时进度为零，终态保留最后进度 |
| F | 容器仅保留 `DefaultTransition` | 请求指定效果优先，其次是 View、直接容器和上下文。上下文默认 `Transitions.None`。显式 None 终止继承，注册式保留 `playAnimation: false` |

**迁移注意。** 过去只配置上下文默认效果的项目，强类型窗口也会继承该效果。需要保持即时显示的窗口可指定 `Transitions.None`。直接返回仍复用配对效果，返回请求可显式覆盖。详见[转场指南](site/manual/transitions.md)。

**最终复验。** 加入无目标返回依赖、A 至 F 和自定义容器通知时序后，Release 通过 Core 463、MVVM 334、MVVM 生成器 19 项，另有 22 个独立调度用例通过。Core 示例 18 项、Godot 教程 13 项通过。两端按 10.7 同样的无头配置复跑，Unity 12 + 47 项、Godot 原生场景及 19 + 192 项通过。包内 Core、MVVM DLL 和 PDB 与对应 Release 产物一致。静态检查覆盖 100 份 Markdown 和 32 对双语页面。

**集成顺序。** 本分支以 `bec0515` 为基线。#9（`57b6bf4`）源码合并演练通过 463 + 336 + 23 项 .NET 测试。实际合入时应从合并后的源码重建 MVVM DLL 和 PDB。#6、#7、#10 属于同一组叠加改动，需统一处理转场、Tab 和移除前子操作检查。#8 需保留输入路由及未激活容器保护。上述分支仍由仓库所有者审核，尚未在同一版本完成联合验收。

### 10.9 窗口操作与缓存归属

[设计与场景](design-decisions.md#49-窗口操作与生命周期归属)已确认。按以下场景验收。

| 操作 | 验收 |
| --- | --- |
| `room.HideAsync()`、`room.ShowAsync()`、`room.CloseAsync()`、`this.CloseAsync()` | 请求先入队。隐藏保留身份，关闭后旧引用不能控制新窗口。同步迁移示例和两端调用。 |
| Tab 页显隐 | 在 `EmbeddedTabs` 和 `TabContainerNode` 上验证选中页和未选中页直接调用 Show／Hide 均在执行时返回 `InvalidOperationException`，包括状态相同的请求。选择、显隐与输入保持不变。`tabs.SwitchAsync(name)`、`tabs.HideAsync()` 和普通子节点显隐仍可用。 |
| `CloseAllAsync()` | Panel、Stack、Modal 仅提供无参入口。调用只入队，调用方不能取消。覆盖空容器、隐藏窗口、容器销毁、上下文关闭与原始异常。验证同一 Panel 内强类型和注册式窗口一起关闭或回滚，清理只执行一次，其他容器不受影响。 |
| 同帧请求打开背包、清空、打开结算页和通知 | 按受理顺序取消清空之前尚未提交的背包请求。验证等待方收到 `OperationCanceledException`，取消本身不产生错误日志，独立的清理失败仍有报告。交换后续强类型和注册式请求顺序，验证结算页慢加载时清空可先完成。后续打开可分别取消，覆盖单方失败和双方失败。验证各请求分别完成清理、交付结果，冲突调度、整批提交和输入规则保持不变。 |
| 匹配成功 | 独立加载层持有输入。测试原场景初始化和切换场景，成功后交给战斗页面，失败时允许业务重试或返回。 |
| `UIContext` 缓存 | 两端逻辑和原生层级一同移至隐藏的 `CacheRoot`。销毁原容器后在同一上下文重新挂载，清理时每个实例只释放一次。 |
| `node.DestroyAsync()` 与 `IsNested` | 拒绝单独释放父资源内嵌的节点。验证随父缓存和释放，保留外部资源内的原生子对象。 |

## 旧版基线与验证重点

### 帧时序与调度

**验证时序。** 区分请求入队、内核启动、转场首帧、稳定状态提交和任务完成。比较资源已就绪、异步加载、有无转场、清理跨帧时的延迟与单帧开销。现有 [Unity](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Unity/Runtime/MvvmObserver.cs#L24) 和 [Godot](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Godot/MvvmObserver.cs#L20) 已有 MVVM 更新点，新版结构提交的时序仍待验证。

**验证重点。** [现有操作队列测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/OperationQueueTests.cs#L129)覆盖父级操作子容器及跨容器循环等待。增加初选子树与父页面同批提交的场景，分别控制同步完成、异步完成、重复回执、取消与失败。记录操作表占用、就绪队列访问量、转场更新次数及每帧托管分配。

### 无动画 Tab 切换的重复工作

**现有源码的正常路径。** 两个内嵌页已就绪，从装备切到材料，无动画、无额外回调修改、无模态变化。沿 [SwitchCoreAsync](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L522) 静态计数，进出两页各自的根节点都执行 5 次 `ApplyState()`。阶段 0 实测这两个根节点合计 20 次适配器写入，4 次改变值。引擎原生开销仍待测。

| 调用位置 | 装备页根节点 | 材料页根节点 |
| --- | --- | --- |
| [受理后锁定容器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L192) | 1 | 1 |
| [无动画时预先应用显隐](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs#L74) | 1 | 1 |
| [分别提交两页状态](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L228) | 1 | 1 |
| [提交时解锁容器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L231) | 1 | 1 |
| [正常结束后再次解锁](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L204) | 1 | 1 |

**层级深度放大计算量。** [当前属性](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L59)逐层回查父级。以包含 Root 的 d 层链为例，全部可见、可交互、无模态且没有输入保护。叶节点的一次 `IsInteractive` 查询在每层计算 `IsActive`，后者又在每层计算 `CommittedVisible`。按源码递归展开，最后一个属性共求值 d(d+1)(d+2)/6 次。5 层为 35 次，10 层为 220 次。建议在受影响子树内自上而下传递已算好的父级结果，公开属性直接读取最近发布的值，临时输入保护独立生效。

**局部更新可能误解锁子控件。** [Core 会递归应用状态](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L276)，[Godot](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/UIElement.cs#L49) 还逐个写入后代控件，[Unity](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UIElement.cs#L58) 会搜集下层 CanvasGroup。若仅在 Core 跳过无变化子节点，Godot 父区域解除保护时可能顺带恢复仍在异步忙碌的子按钮。建议明确各原生控件由哪一层写入，合并重叠范围。父级写入若覆盖子级，必须同时保留仍有效的子级限制。无动画切换合并重复显隐和解锁，由内核在实际启动操作时保护关联输入。

### 并行关闭与资源释放

**现有实现对照。** [Unity 的返回操作](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L149)和 [Godot 的关闭操作](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L280)都通过 `Task.WhenAll` 等待多张对比卡关闭。[现有容器队列](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/ContainerOperations.cs#L164)逐个等待整个操作，第一张卡的退出和清理会推迟第二张卡的退出。

**验证场景。** 延迟 A 的退出，验证 B 可先提交。同批关闭两张对比卡时，在第一条退出通知中读取已打开的窗口数。[Godot 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L57)依赖窗口数量决定比较按钮是否可用，而现有 [Children](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L380) 在销毁后期才移除节点。新内核应从已提交的窗口记录查询，排除仍在清理的旧实例。

**现有用例。** [Unity 返回操作](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L149)等全部对比卡关闭后刷新比较按钮。[Godot 页面跳转](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L83)等对比卡关闭后继续导航。[Godot 测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.FrameworkTests.cs#L13)同时打开两张卡并按传入顺序取回实例。随后三次关闭请求中有两次指向同一张卡。

### 动画、提交故障与集中交付

**性能验证。** [Unity 帧等待](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/FramePump.cs#L12)和 [Godot 帧等待](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/Lifetimes.cs#L77)每次调用都创建一个 `TaskCompletionSource`。建议用活跃转场表批量推进内置动画。对照多组并行动画，测量每帧托管分配、CPU 耗时、首次绘制和取消至恢复的延迟。当前没有新版实测。

**验证要求。** 在测试适配器部分写入后主动抛错。分别覆盖可恢复与不可恢复的路径，检查本批及排队任务有明确结果、清理错误可观察、同宿主其他 UIContext 继续工作。停止结构操作本身无法保证故障控件已停止接收原生输入。

**集中交付的性能风险。** 同一操作的多个直接等待者 都要在交付当帧恢复。恢复后同步执行的业务代码会推迟绘制前刷新。建议先固定本批结果与等待者，再迭代派发，避免回调反复进入结构调度。单独统计结算、业务续接、绑定刷新各自的峰值耗时，不把已承诺当帧恢复的等待者移入列表缓冲预算。

**任务观察成本。** [帧驱动](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/MvvmFrameDriver.cs#L28)逐帧调用 [ObserveTasks](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/MvvmRuntime.cs#L191)。现有实现遍历所有绑定作用域，任务非空时每帧复制任务数组，完成后再逐个从列表移除。建议框架任务在完成时登记一次，由所属运行时按批消费。外部回执遵守固定收集点，内核本批已确定的结果仍可当帧交付。固定挂起而无新增完成结果时，单独验证访问量与托管分配。

### 窗口定义、生命周期与 MVVM

**现有调用的缺口。** [Unity 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ItemView.cs#L19)使用整数 ID，[Godot 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L13)使用字符串 ID。[现有 PushAsync](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L398)用 `object` 接收参数，传错类型也可能通过编译。两端的[Unity 确认框](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ConfirmView.cs#L17)和 [Godot 确认框](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ConfirmView.cs#L12)都要在运行时检查文案类型。

**现有生命周期的缺口。** [退出通知](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L104)在被覆盖、隐藏或切换时也可能发生。已隐藏的 [Panel 窗口关闭](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L369)会直接释放或缓存。[缓存测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/CacheTests.cs#L89)验证实例的 `Lifetime` 仍有效。仅依赖 `OnExited` 或实例销毁无法覆盖每次真正关闭。

**现有资产与新方案的区别。** [Godot 玩家资源](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Assets/Mvvm/Player.tres#L5)预填了 12,000 金币，[启动代码](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L51)得到共享实例后立即按实际数据刷新。[Unity 玩家 VM](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientPlayerVm.cs#L7)目前继承基于 ScriptableObject 的[全局 VM](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Unity/Runtime/GlobalViewModel.cs#L7)。新版中预览可保留 12,000 金币，玩家实际余额为 0 时，游戏首帧必须显示 0。

**现有更新路径。** [Unity 购买页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L23)的 `CanBuy` 显式依赖 `Quantity`。[原 Weaver](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Weaver/ViewModelWeaver.cs#L207)按属性名发送变更与依赖通知。[命令绑定](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.cs#L561)订阅整个 VM，收到任一属性通知都会更新命令。[帧末合并](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingUpdates.cs#L15)只覆盖排队的展示绑定。

**现有流程的缺口。** [Unity 购买页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L23)手动监听商店事件、转发通知和解绑。[报价控件](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/PurchaseView.cs#L31)可直接绑定玩家金币，但[现有 Weaver](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm.Weaver/ViewModelWeaver.cs#L151)只按本类型和继承成员校验计算依赖。新版拟在织入时逐段校验可通知路径。普通业务服务继续通过明确的事件接入。

## 性能与可靠性验收

**比较方法。** 下列规模是建议的测试输入。旧版与新版使用相同机器、引擎版本、构建配置、资源、视口、输入回放和预热条件。分别记录首次与稳定运行的样本量、耗时中位数、P95、P99、最大值、分配字节和对象持有量。单独列出框架计算、业务回调、引擎写入与布局。不同构建之间不直接比较耗时。

| 负载与变量 | 需要验证的结果 |
| --- | --- |
| 预热后空闲 1,000 帧，再挂起 1、100、1,000 个无回执操作 | 调度器每帧新增 0 B 为目标。无回执时不扫描等待表，未完成数量增加时不按其总量轮询 |
| 固定 4 个活跃转场，逐步增加隐藏窗口数 | 只推进 4 个，单段一帧至多一次。分开报告原生寿命观察与 Core 成本 |
| 同一 Tab 来回切换，页面深度 5 与 10，增加无关兄弟页 | 单上下文每帧最多提交一次。记录状态求值与原生写入次数，无关子树不因局部变更重写 |
| 100、1,000、10,000 条绑定，分别改变 1 条和全部 | 单条修改只触达依赖项。一个双向输入提交只做一轮即时合并。记录全量变化与恢复首帧峰值 |
| 1,000 与 10,000 件物品，视口 20 格，缓冲 4 格 | 稳态活动格子约 24 个，随可见范围变化。区分原始数据索引、借用的行 VM、忙碌实例与活动控件 |
| 1、100、1,000 个操作同帧完成 | 直接等待者在交付帧各恢复一次。记录等待者派发、业务续接与刷新三项峰值 |
| 反复关闭、取消、换源与重开，再让所有旧任务结束 | 非缓存实例、临时引用、令牌注册与旧订阅回到稳定水平。单列显式缓存、保留容量和调用方仍持有的结果 |

**解释目标。** 同步成功、转发现有操作、重复读取成功结果和预热后的调度循环以零分配为目标。跨帧完成记录、多等待者、取消和异常逐项给实测值。不要为压低分配复用仍可被读取的完成结果。

**判定。** 执行时序、输入归属、过期写入、重复结算、原始异常和资源泄漏属于正确性要求。发现偏差先用最小用例复现并修正。尚无目标设备基线的毫秒数不设硬阈值。出现性能回退要复测并给出归因及取舍，不能只报告平均值。

## 按改动选用的验证入口

下列是仓库现有入口，需要随重写更新。局部改动选最小相关检查，大阶段才运行跨模块场景。下面的命令和路径供实施时使用，这些验证尚未执行。

### 纯 C# 与编译工具

```sh
dotnet test tests/UIFramework.Tests/UIFramework.Tests.csproj --nologo
dotnet test tests/UIFramework.Mvvm.Tests/UIFramework.Mvvm.Tests.csproj --nologo
dotnet test tests/UIFramework.Mvvm.Generators.Tests/UIFramework.Mvvm.Generators.Tests.csproj --nologo
```

用 `--filter FullyQualifiedName~OperationQueueTests` 等过滤器定位相关测试。[Test.ps1](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Test.ps1)包含 Core、MVVM 与 Godot 路径，未覆盖独立 MVVM 生成器测试及 Unity。新增窗口定义消费测试、确定性帧测试与分配测试分别报告。编译器能生成代码还要用真实消费者编译并调用。

### Unity 基础包和可选包

**独立接入。** 更新 [Test-UnityNodes.ps1](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Test-UnityNodes.ps1)，先检查无生成器时的窗口调用，再独立测试可选生成器。该脚本目前会把 Release Core DLL 写入包目录。改为隔离测试产物或在检查完成后恢复正式配置，防止包中 DLL 与 PDB 不匹配。

**完整接入。** 更新 [Prepare-Mvvm.ps1](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Prepare-Mvvm.ps1) 使可选窗口生成器能独立分发。检查 Unity 项目真实解析的包、生成代码、IL 后处理与原生控件。执行 [Run-UnityDemo.ps1](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Run-UnityDemo.ps1) 的 Play Mode 验证。跨程序集注册和编辑器导入改变时，加测[注册与转换器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Test-MvvmConverters.ps1)。涉及裁剪、AOT 或交付路径时，用 [WebGL 样例](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Test-MvvmWebGL.ps1) 做针对性验证。

```powershell
./scripts/Run-UnityDemo.ps1 -Configuration Debug -SelfTest
./scripts/Prepare-Mvvm.ps1 -Configuration Debug
```

**交付复核。** 按[仓库发布约定](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/design-decisions.md?plain=1#L2661)在可能覆盖包的脚本之后核对 Debug Core、MVVM、Weaver DLL 和对应便携 PDB，窗口及绑定生成器、`.meta` 与实际安装位置。逐项比对产物与包内散列，分别检查基础包、基础包加窗口生成器和启用 MVVM 的项目。测试工程的输出不能替代引擎引用的 DLL。

### Godot 与双语文档

**接入。** [Godot Demo 工程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/HierarchyDemo.csproj)直接引用 Core、Godot 基础适配和窗口生成器，另导入 MVVM 构建目标。[Run-Demo.ps1](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Run-Demo.ps1)先[同步插件源码](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/scripts/Prepare-GodotMvvm.ps1)，再构建和导入。同步时只清除本插件已废弃文件，检查干净导入及已有场景升级后的引用。

```powershell
./scripts/Run-Demo.ps1 -Headless -SelfTest -GodotPath $env:GODOT_PATH
./scripts/Run-Demo.ps1 -Headless -LifetimeTest -GodotPath $env:GODOT_PATH
```

**观察。** `GODOT_PATH` 指向所用的 Godot .NET 可执行文件。涉及存档再单独执行 `-VerifySave`。两端在有渲染的运行环境核对首帧、动画停止、遮罩、输入、布局和编辑器静态预览。无画面测试无法证明视觉时序正确。

**文档。** 检查 `docs/examples` 的编译、代码与资源对应关系。按 [站点脚本](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/site/package.json) 在 `docs/site` 运行适用检查，整体验收使用 `npm run docs:build`，浏览器操作或示例导航变化时再用 `npm run docs:test:browser`。中英文都要检查入口、术语和示例。

## 每次交付保留的证据

| 记录项 | 内容 |
| --- | --- |
| 范围 | 阶段、提交号、影响的程序集、场景与公开行为 |
| 正确性 | 实际执行的用例、期望与观察到的帧顺序、失败与修复情况 |
| 性能 | 同口径基线、采样环境、工作量计数、分配和峰值耗时 |
| 交付物 | 引擎实际引用的版本和散列、更新的文档与资源 |
| 缺口 | 未运行项、原因、可能影响以及补验入口 |

## 业务场景走查

### 商店选购与返回

**核对范围。** 以 [Unity 购买流程测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Tests/ClientFlowTests.cs#L164)和 [Godot 订单测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.Tests.cs#L165)为依据，按新版契约推演一次取消、一次成功购买和下一次打开。以下是设计复核，示例方法名与绑定签名仍是草案，尚未编译或运行。

#### 玩家看到的过程

**玩家从大厅进入商店，点击古木手杖。** 使用 [Unity 新档与商品表](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientStore.cs#L11)，初始 12,000 金币，持有 2 件，单价 180。价格和库存由项目管理。用余额临时变为 359 的测试步骤，核对即时交互和绘制前刷新。

| 玩家操作或数据变化 | 界面和业务结果 | 框架负责的工作 |
| --- | --- | --- |
| 大厅进入商店 | 列表中展示古木手杖和单价 | Stack 打开商店，等待实际创建的首批内容。共用物品行绑定 `Item.Select` |
| 点击商品 | Modal 显示购买页，初始数量为 1 | 将商品 ID 交给 `OnSetArgs`。创建新实例时只执行一次 `OnCreate` |
| 数量改为 2，余额降到 359 | 购买按钮立即禁用，报价在绘制前显示总价 360、还差 1 | 同步写回数量，重新判断可用性，普通展示合并刷新 |
| 恢复余额，立即点击购买 | 确认文案使用 2 件、360 金币 | 读取当前订单。确认框接管输入，重复点击不排队 |
| 首次选择取消 | 金币和库存不变，数量仍为 2 | 关闭确认框，交付 `false`，保留购买页的打开身份 |
| 再次购买并确认 | 交易成功一次，余额 11,640，库存 4，显示入包结果 | 负责确认结果、输入保护、奖励窗和数据刷新。项目负责校验和扣款入包 |
| 关闭奖励再退出购买页 | 先回原购买页，数量仍为 2。再回原商店列表 | 按 Modal 顺序恢复交互，恢复时不重跑 `OnOpen` |
| 点击另一件商品 | 新订单数量为 1 | 新打开执行 `OnSetArgs` 和 `OnOpen`。复用时不重复注册按钮和绑定 |

#### 编写页面和绑定

**从列表进入购买页。** 项目向商店与购买页提供同一个玩家 VM，本例由 `store.Player` 取得。项目把页面栈 `pages` 和模态容器 `dialogs` 直接传给需要它们的页面。两条请求来自不同的玩家操作。商品行只接受本次物品和动作，商店注入打开购买页的动作，省去[逐行改写绑定](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ShopView.cs#L27)。

```csharp
// 大厅的商店入口
await pages.PushAsync(Views.Shop);

// 商品行的选择动作
await dialogs.OpenAsync(Views.Purchase, itemId);
```

**购买页。** `OrderVm` 是项目的普通 C# 对象。`SelectItem` 根据 ID 读取商品并重置数量。`Total` 显式依赖单价和数量，`CanBuy` 显式依赖总价和玩家余额。绑定可通过编辑器配置或在 `OnCreate` 声明一次，避免同一目标绑定两次。下例 `Bind.TwoWay`、带可用条件和保护范围的 `Bind.Click` 是便于检查业务写法的候选签名。`protect: this` 表示仅保护这张购买页及其关联的返回入口。控件、`store` 及商品查询由项目提供。

```csharp
private OrderVm Order { get; } = new();

protected override void OnCreate()
{
    var order = Order.AsSource();
    Bind.TwoWay(quantityPicker, order.Quantity);
    Bind.Text(quoteLabel, order.QuoteText);
    Bind.Click(buyButton, BuyAsync, order.CanBuy, protect: this);
}

protected override void OnSetArgs(int itemId)
{
    Order.Player = store.Player;
    Order.SelectItem(itemId);
}
```

**对照可视化配置。** 数量控件双向绑定 `Order.Quantity`，报价文本绑定 `Order.QuoteText`。按钮可用条件取 `Order.CanBuy`，业务动作在代码里注册，或通过已声明的 VM 命令绑定。Unity 下拉框索引从 0 开始，[对应的数量转换](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/PurchaseView.cs#L21)要明确配置。Godot 数量输入直接使用业务数量。两端均需验证绑定初始化与数据回显不会造成二次输入。

**点击购买。** 本例按 Unity 的顺序处理。确认前固定本次商品、数量与价格。确认文案和实际扣款使用同一份数据，不能在等待后取当前控件的数量。示例沿用项目固定价格表。[Store.Buy](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientStore.cs#L61)会再次检查余额并完成扣款、入包和数据通知。余额不足或保存出错时不能继续打开奖励。若项目有动态定价，还须由业务核对确认的报价是否仍有效。

```csharp
private async Task BuyAsync()
{
    var id = Order.ItemId;
    var name = Order.Name;
    var count = Order.Quantity;
    var total = Order.Total;
    var message = $"花费 {total} 金币购买 {name} × {count}？";

    if (!await dialogs.ShowDialogAsync(Views.Confirm, message))
        return;

    store.Buy(id, count);
    await dialogs.OpenAsync(Views.Reward, $"{name} × {count} 已存入背包");
}
```

**确认框与结果展示。** 普通确认框在 `OnCreate` 绑定 `Complete(true)` 和 `Complete(false)`，用 `OnSetArgs` 接收本次文案。玩家提交答案时确定结果，关闭和必要清理完成再交付。奖励窗只报告已经完成的交易，关闭或展示失败都不能再次发奖。`OpenAsync` 只等窗口打开，玩家后续关闭窗口是另一项操作。

#### 走查中发现的时序和接口问题

**确认框退出与交易生效是两个时点。** [Unity 购买命令](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L35)先等结果再扣款。确认框清理失败时上面的 `store.Buy` 不运行。[Godot 购买命令](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientItemVm.cs#L42)在确认页复核余额并购买，然后[关闭确认页并展示奖励](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L318)。后者在确认框关闭失败时交易也可能已完成。两种顺序都用现有 Modal 和业务代码表达。若要在确认期间直接显示余额不足，可以让业务确认页绑定当前余额。无需给内核增加购买专用 API。

**过渡期间的输入。** 设确认框在第 N 帧提交关闭，购买页恢复符合条件的交互。必要清理可能到之后的帧才结束。购买按钮在回调完成前仍受保护，数量和返回操作默认可能已经可用。建议该流程将异步按钮保护范围配置为购买页，含关联的返回入口，确认框和奖励窗仍可交互。已有保护范围足以表达这个需求。`await` 在交付帧恢复。若关闭提交和交付都在第 N 帧，奖励窗最早在第 N+1 帧提交。

**绑定可用性不能覆盖输入保护。** 购买按钮的最终状态同时取决于当前命令可用性、按钮任务、页面激活和模态输入。余额恢复只更新其中一项。不能因为 `CanBuy` 变为 `true` 就解除正在执行的购买操作的保护。缓存重开或换行后，旧完成信号只结算原绑定。

**业务手动保存的 VM 引用。** `Order.Player = Player` 只在打开时传入当前实例。玩家对象内余额变化会沿显式依赖更新。若在页面存活期间替换整个账号，业务属性不会自动收到新引用。项目需要结束旧订单或重新注入相应玩家，跨账号的交易由业务层拒绝。框架只自动切换按来源建立的绑定。

**事件和命令使用普通 C#。** 同步回调直接返回，异步回调返回 `Task`。沿用 [Unity 按钮](../Demo/Unity/Assets/Scripts/ClientViews.cs#L25)与 [Godot 按钮](../Demo/Godot/Scripts/ClientView.cs#L24)的任务观察方式，异步期间保护关联输入。业务可在方法内部直接等待窗口操作。只有该次直接等待享有交付帧保证，外层任务按 C# 与宿主的调度规则恢复。

**保存按钮。** 仅转发已有的 `Task` 时直接传方法组。业务服务负责存档，宿主在 UI 线程处理其结果和按钮状态。

```csharp
BindClick(saveButton, saves.SaveAsync);
```

### 背包与详情

**真实操作。** 玩家进入背包，切换分类，按物品名称或收藏状态筛选，滚动到某件装备后打开详情。详情里能更改收藏，也能打开两张对比卡。关闭对比卡后返回背包，再点另一件物品。参考 [Godot 背包与详情测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.Tests.cs#L146)、[筛选和排序](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L205)与[详情中的收藏操作](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L39)。以下为源码走查和新版契约推演。

| 时机 | 页面业务 | 框架职责 |
| --- | --- | --- |
| 打开背包 | 声明默认分类、条目模板和绑定 | 准备初选 Tab 和进入首批的物品，按身份等待就绪 |
| 筛选或排序 | 提供最新业务结果和稳定物品 ID | 复用匹配条目，更新可见范围的绑定 |
| 滚动 | 点击动作只使用当前物品 ID | 优先换绑离开屏幕的格子，按统一预算补建控件 |
| 打开详情 | 传入物品 ID，按需选择带项目参数的效果 | 保护关联区域，内容和布局就绪后启动转场 |
| 在详情中取消收藏 | 业务修改收藏状态 | 已完全隐藏的列表只记录变化，重新显示前再同步 |
| 返回原列表 | 保留分类与筛选条件 | 按最新顺序核对物品身份并恢复滚动位置 |
| 打开另一件物品 | `OnSetArgs` 选择新物品 | 空闲时复用缓存详情，旧实例忙时新建，首次可见内容必须属于新物品 |

**仅在点击时打开详情。** 项目通过效果参数传递物品 ID。若需等待服务校验，恢复到 UI 线程后核对物品和绑定。普通转场省略共享段。

```csharp
private async Task OpenItemAsync(int itemId)
{
    var args = new IconArgs(itemId, settings.FlightSeconds);
    var open = Transitions.Group(enter: slideDetails, shared: flyIcon.WithArgs(args));
    await pages.PushAsync(Views.ItemDetails, itemId, transition: Transitions.Pair(open, fadeDetails));
}
```

**不能把格子当成物品。** [Godot 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L187)通过行索引保存 `SelectedIcon`，[关联转场](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemPartnerTransition.cs#L14)再用这个控件计算位置。虚拟列表把原格子从 A 换绑为 B 后，控件仍可能有效。返回必须按 A 的业务 ID 和本次绑定重新确认目标，避免动画飞向 B。

**两种更新需要分开计量。** [背包刷新](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L121)会更新两个分类。[`UpdateInventory`](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L167)先生成有序数组，再按键刷新每个匹配行的文字、图标和数据。[`ApplySnapshot`](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/CollectionSnapshotExtensions.cs#L21)每次创建集合和数组，在顺序变化时逐个查找与移动。单纯滚动不应反复做这些工作。筛选和排序本身可能需要读取全部业务数据，单独计量。

## 分场景验收用例

### 窗口定义与生命周期

- **窗口定义与调用。** 阶段 2 用手写定义验证无参设置页、Unity 整数物品 ID 和 Godot 字符串物品 ID。分别验证定义与 View 不匹配、把字符串参数放宽为 `object`、漏传参数、传错参数、额外传参和打开引用类型不匹配时无法编译。单独测试资源地址错误和资源根节点类型错误。后续加入 Stack 和 Modal 时，再验证返回背包保留原打开记录、确认框接收文案并返回布尔结果。
- **可选窗口定义生成。** 分别用特性里的地址和编辑器关联的资源打开同一类窗口，验证两种配置能产生相同的强类型调用。覆盖跨命名空间同名页面、替换资源、缺失或重复配置，以及不安装 MVVM 的项目。
- **容器引用。** 由项目传入当前页面栈与弹窗容器，验证打开详情、对比卡及重新登录。新页面使用新栈，旧引用不能操作新栈。若项目启用层级查找，再测最近父级、缺失与跨分支访问。
- **生命周期入口。** 对照[缓存重开测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.Tests.cs#L159)，先打开 A、覆盖后返回、关闭后空闲复用打开 B。核对 `OnCreate()` → `OnSetArgs(A)` → `OnOpen()` → `OnClose()` → `OnSetArgs(B)` → `OnOpen()`，两次 `OnOpen()` 分别读到 A 和 B。首次打开与重开各选择一次物品，重开首轮绑定和转场首帧均为 B。旧回调和旧结果不能影响新请求。
- **本次打开的取消。** 分别验证关闭已隐藏的 Panel、跨多层返回、退出准备失败、缓存重开、[打开准备失败](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/CacheTests.cs#L196)和提前销毁。旧令牌不能取消新任务。未读取令牌的打开不创建取消源。让同步关闭通知抛错，核对记录原始异常后继续清理，关闭结果不受影响。另测必要清理失败，调用方收到原始错误。关窗前启动的预览响应取消，关窗后奖励流程仍能继续。
- **异步准备。** 验证 `OnSetArgs` 和 `OnOpen` 同步返回后，未完成的 `Prepare` 仍阻止首显，应用结果在 UI 线程执行。覆盖多项加载倒序完成、加载后才创建首批条目、应用失败和加载失败。用忽略取消的加载器模拟 A 取消后 B 已打开，A 的数据最后才返回。确认 A 的应用函数未调用，B 的数据和事件不受影响，资源按所有权释放，原始错误可观察。

### 绑定、来源与静态预览

- **绑定成员选择。** 用强类型 C#、字符串重载和可视化配置分别绑定同一个物品标题和点击动作。验证三者首次显示、局部刷新和换绑后的点击结果一致。修改名称时只刷新标题。改名后，旧强类型引用编译失败，旧配置在预览或绑定时明确报错。检查来源缺失、目标类型不符、错误成员种类。分别统计同型行首次创建与后续更新时的路径解析次数、耗时及分配。
- **来源声明、缓存与替换。** 对照固定实例与显式可替换来源。业务字段保存 A，来源切换为 B。固定实例继续跟随 A，可替换绑定和输入改用 B。虚拟行换绑后首次点击操作新物品。
- **窗口参数。** 对照[失败和取消的参数更新](../tests/UIFramework.Tests/WindowKernelTests.cs#L253)。首次绑定在参数可用后读取。单实例 Panel 更新准备期间展示仍跟随原 VM，拒绝新的命令和编辑。成功时跟随新 VM，失败、取消和迟到结果不能串到新绑定。结构体只换一个字段时所有参数绑定均刷新一次，独立来源保持不变。验证只读标量、两个同类型成员、同时替换两个成员、互换左右及指向同一实例。即时和普通组合绑定都不应读到新旧混合的参数。
- **VM 所有权。** 对照[共享来源替换](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L176)和[缓存重开](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L207)。替换来源后，旧操作完成不改变新按钮状态。覆盖失败、取消、重复设置、缓存重开和销毁。绑定释放时只解除其订阅，业务 VM 仍由提供者管理。
- **跨页面共享。** 让商店、商品行与购买弹窗共享一个玩家实例或可替换来源。核对余额同步、不同订单互相独立、替换账号、隐藏恢复及休眠重开。页面销毁不释放共享实例，未显式共享的页面保持隔离。
- **静态样本与运行时隔离。** Unity 和 Godot 两端用样本展示“可购买”和“余额不足”。验证预览期间业务 VM 的构造、getter、setter 和命令调用次数均为零，退出时恢复控件及列表。实际玩家余额为 0、样本为 12,000 时，游戏首帧必须显示 0。缺失运行时来源时明确报错。实时预览不作为验收条件。
- **可靠性。** 将审查发现的四条风险转为回归用例。提交答案后取消不能遗留占用输入的弹窗，集合重建失败后可恢复同步，旧集合事件不会污染新集合，等值的不同 VM 不共享命令状态。

### 弹窗与交易

- **弹窗作答。** 两套入口均在 UI 线程上验证。复现 `6ac5900` 的时序，调用 `Complete(true)`，先处理已投递的回调，再在下次内核推进前取消房间令牌。另测作答前取消、回调执行前取消、退场中取消和重复作答。先作答只返回首次答案，先取消只交付取消。暂停清理时等待方仍不应恢复。
- **弹窗清理。** 与外部关闭重叠时分别让普通关闭完成或撤回，检查只关闭原窗口一次。缓存复用后交付旧结果，新提问仍可交互且尚未作答。对已作答和已取消的提问分别注入关闭和清理错误，核对原始异常、输入归属与焦点。
- **重复提问和主动排队。** 对照同一份操作多次等待、两次 `ShowDialogAsync` 和主动 `EnqueueDialogAsync`。强类型重复单实例提问只拒绝新请求，注册式重复无参提问共享已打开单实例的结果。覆盖同帧受理、甲准备中或已显示时乙入队、延迟甲的必要清理、乙排队过期后丙接续、取消与失败。核对甲的关闭可执行、每次作答只交给所属请求、等待期间无窗口创建和额外输入保护、无非预期重复提交。
- **覆盖期间取消。** 甲未作答时打开独立重连提示，再取消甲。让重连一直保持打开，核对下一次安全提交只移除甲，重连保持原输入和遮罩。延迟甲的清理，验证清理后交付一次取消，重连仍在显示。另测同批关闭上层、批量返回撤销、超过取消截止点、上下文停止及先作答后取消。核对最终恢复目标、通知次数与答案归属。
- **等待显示与嵌套确认。** 在设置页中排入邀请，直接发起恢复默认设置确认。验证确认结束而设置仍在时不显示邀请。覆盖两者窗口定义相同和不同、上层重连仍在、队首过期、跨类型排队与容器间独立调度。等待期间不创建实例，不阻挡当前窗口或预占单实例。
- **任务详情关闭后打开奖励。** 让任务详情成为唯一弹窗并排入邀请。分别让关闭清理当帧完成或跨帧完成，直接 `await` 关闭后立即打开奖励。按空闲检查提案，核对正常路径为任务详情、奖励、邀请，中间没有邀请的初始化或输入保护。对照等待者不再打开窗口以及再次异步挂起的路径。统计结构提交次数和队首复核次数。
- **购买全流程。** 验证从原商店打开购买页、数量修改、额度不足、取消、再次确认、余额和库存变化、奖励关闭、再次购买。人为延迟确认框清理并快速点击购买和返回，核对受保护的操作、订单快照和交易次数。验证确认框关闭失败与奖励窗打开失败的业务结果各自正确。

### 命令、分配与数据依赖

- **按钮与命令。** 覆盖同步方法、返回 `Task` 的方法组、直接等待窗口操作的异步方法。验证异常、取消、重复点击和换绑，不允许异步结果被同步委托丢弃。先验普通 View，启用 MVVM 时再验命令。
- **外部任务。** 在不同帧向 UI 线程交付加载成功、失败和取消的结果。销毁后迟到的结果不得触碰已释放的 UI，错误仍由任务所有者观察。
- **异步清理。** 让第一个 VM 的清理跨帧完成，分别验证成功与失败。由原宿主在同一 UI 线程持续处理回调和 MVVM 回执。分别检查作用域内其余 VM 的释放、运行时对下一个作用域的清理，以及 Core 后续的节点 `OnDisposeAsync` 和原生资源释放均在该线程执行。首项失败也要完成其余清理，保留首个原始异常和后续错误。
- **分配测量。** 在可控宿主和两端目标运行环境预热并固定容量。分别检查空闲帧、固定挂起数量、转场推进、直接转发、同步成功、已完成的成功结果反复读取时框架新增分配是否为 0 B。单独记录创建、首次挂起、额外等待者、取消、失败及扩容的字节数。对照真实业务流程与固定数据测试，区分调度、VM、文案、图标及控件开销。内存不能随已结束且不再被业务持有的操作数持续增长。
- **计算依赖。** 给总价公式增加折扣并补充声明，逐一修改输入，检查总价、购买资格和报价。核对同一通知经多条路径到达同一命令时只更新一次，修改无关属性时不重新求值。覆盖错误成员、依赖循环、继承和跨程序集。用业务用例检测公式漏写依赖。
- **IL 织入。** 检查自定义 setter 逻辑、校正后值不变、异常传播及手动通知。重复织入后通知次数保持不变，调试符号可用。验证 Unity、Godot 实际运行的程序集都包含预期通知逻辑，并核对只接入 Core 的项目无需安装 MVVM 工具。
- **跨 VM 依赖。** 针对两个控件观察同一计算属性、解绑其中一个、切换值相等的不同玩家、A → B → A 后旧通知迟到、跨程序集路径和运行期循环，检查监听数量、刷新次数、旧来源释放和命令状态。分别覆盖完全隐藏、缓存休眠与重开。
- **多属性输入。** 用直接写回和自定义提交分别验证校正值回显与事件返回时机。区间由 1–8 改为 10–20 时，其他即时绑定和按钮只收到 10–20，普通展示留到绘制前。同帧两次独立编辑各自生效。另测写入中换绑或释放、第二次赋值失败、setter 修改数据后抛错、回显再次失败、控件回显引发事件以及回调产生新的有效写入。

### 缓存、列表与恢复

- **缓存休眠与重开。** 休眠期间修改集合，验证无控件写入、条目创建或布局，空闲重开首帧显示最新数据。让 A 的按钮回调关闭自身并立即打开同类页面 B，B 先关闭并进入缓存，再让 A 的回调完成。验证没有循环等待，A 只释放一次，下一次复用 B。补测新建失败和旧清理失败，记录打开延迟及并存实例数。
- **隐藏后恢复。** 隐藏期间对同一商品多次改价并调整顺序。验证隐藏页面不写控件，其他可见页面正常更新。恢复时按最新值和位置更新受影响的内容，返回动画首帧不读取旧图标。
- **自动复用。** 固定可见范围改变数据量，对照实例数和订阅数。测试大跨度滚动、排序、显式定位和恢复。项目效果期间列表可继续变化，旧回执和清理只能作用于对应绑定。测量单帧耗时、可见区填满时间和滚动中的占位数量。
- **背包与行数据成本。** 绑定已有行 VM 集合，只复用格子。固定可见范围后扩大总量，分别统计原生格子、行 VM、活动订阅、委托和图标。核对首显、滚动复用、倒序、移除原项、取消收藏返回、缓存重开及点击。借用的 VM 不由行控件释放，同一物品的 VM 保持身份。迟到的通知和图标不可落到其他物品。
- **行数据变更。** 同一批将 A 的数量从 2 改到 3 再到 4，核对可见 A 只显示最后的 4 一次，范围外的 A 进入时才读取最新值。再将属性通知与排序后的集合变更按相反顺序送入同一批，验证最终内容、位置与点击身份一致。反转 100 行保持可复用的显示对象，参考[既有用例](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/CollectionItemTests.Snapshot.cs#L8)。
- **筛选后返回。** 验证在普通背包与只看收藏下取消收藏，分别得到更新单项和移除单项的结果。原格子换绑为 B 后，A 的迟到图标、点击和关联动画都不可误用 B。另测最后一件收藏被移除、目标仍在但未就绪、真实加载失败及转场取消。

### 转场与焦点

- **转场选择与输入范围。** 分别验证只有容器默认、页面提供配置、调用时覆盖三种情况。离开页和进入页同时配置时只选择目标页整组效果。将详情页换到另一容器，确认页面配置随页面复用。覆盖不改变下一次独立打开，资源错误不得触发默认动画。奖励窗与背包返回同批提交时，确认输入不能触发背景页的框架绑定操作。
- **返回转场。** 验证项目参数、等待后复核绑定和省略共享段。以详情页配置图标展开、某次打开改用淡入淡出为例，验证直接回原页面使用淡出，返回请求显式指定其他效果优先。覆盖单实例自动返回、原引用返回、取消后重试、缓存重开与同类型不同打开记录。跨层返回只涉及实际首尾页面，不能播放中间页的关联动画。原物品被筛掉、格子换绑或中途取消时清理临时表现。
- **Tab 转场。** 装备、材料、礼包按序声明。打乱初始化完成顺序，验证从装备直接切到礼包时只提供 `0 → 2`。继续排入切到材料的操作，前一次已提交时（包括仅动画出错）为 `2 → 1`，页面准备失败且当前项保持装备时为 `0 → 1`。明确覆盖本次切换后，再次切换仍按目标页和容器配置重新选择。只在项目动画测试中判断左右方向。
- **原生动画与整组清理。** 验证适配器解除自身订阅，框架不回写项目动画属性。先完成飞行图标，再让详情淡入分别成功、提前停止、取消或失败。在剩余段确认停写前不执行转场清理。再注入清理异常、对象销毁和迟到回执，核对每项清理只执行一次，失败不跳过其他清理，错误保留原始身份。验证保留原生终态、移除临时图标和停止粒子由项目控制。
- **混合驱动与独立播放状态。** 用可控时钟把进度回调和异步播放放入同一组，交换结束顺序。核对每段有独立状态、进度段每帧最多采样一次、异步段只启动一次、整组停写后才清理。模拟准备中途失败，验证部分创建的临时对象得到清理，原始异常可见。扩展[共用配置先后打开两个窗口的测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/TransitionBackdropTests.cs#L311)，让两张对比卡并行入场。取消左卡并重开，注入旧回执，检查右卡和新左卡的画面、完成结果与清理次数。直接返回和缓存重开时复核目标和初值。准备或清理抛错也要释放播放行，下一次播放不得读到上次的状态和引用。
- **系统持有播放数组。** 用同一系统同时播放 32 段，覆盖扩容、中间行停止、多段同帧完成和槽位复用。验证换入行不漏采、不重复采样，已结束的行等待整组清理期间不再更新，旧句柄不能停止或释放新播放。验证不同系统互不干扰，回调期间不能重入修改数组，释放后不持有控件。分别记录扩容与预热后的托管分配。
- **原型验证范围。** 在仓库根目录运行 `dotnet run -c Release --project tests/TransitionSystemProbe`，查看[独立测试](../tests/TransitionSystemProbe/Probe.cs)的正确性和分配结果。阶段 5 的 Core 集成测试另行验证不同入退场效果交替播放、曲线采样、整组取消及按受理顺序提交。
- **原生焦点与项目自定义。** 用两端项目回调验证确认框可自主选择取消按钮，原生导航仍工作。具体控件由项目选择和恢复。分别记录原生事件、控件状态和框架回调次数，核对项目回调抛错时的隔离。

### 提交、首显与性能

- **执行时序。** 用可控的异步完成顺序，验证返回大厅并发出通知后，挂起旧页清理仍能打开商店。随后让清理成功或失败，确认原任务结果、商店的激活状态和输入保护正确。覆盖取消重开、重入、场景销毁、共享运行时和无操作帧。用可控时钟验证多个列表先补可见行，再按共享预算跨帧补缓冲行。预算为零时，初选与切换仍能准备目标页。
- **最终写入期间的重入。** 在[内存适配器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/CoreTests.cs#L6)分别于最终复核前、通过后尚未写入时、两项写入之间、发布后投递普通取消。覆盖无原生差异的提交。只有截止前的普通取消能撤销操作。第一项写入时取消第二项不得拆散本批。另测同步查询、关闭父页、写入失败与销毁，核对状态一致、输入保护未丢失、任务结果正确且没有重复提交。对照[提交前取消](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/ContainerReturnTests.cs#L157)和[提交后取消](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/WindowStackTests.cs#L262)。
- **重复写入与恢复峰值。** 固定切换的两页，分别增加节点深度、不相关分支数量与同帧等待者数。记录逻辑访问、适配器遍历、实际原生写入、主线程时间和托管分配。让子按钮先进入异步忙碌，再锁定并恢复父区域。核对鼠标及键盘不能提前触发框架绑定操作，其他可交互控件正常恢复。分别测量空续接和真实页面回调，核对直接等待在当帧绑定刷新之前恢复。
- **父页关闭。** 分别在材料页准备中、切换动画进行到一半时发起商店关闭。验证子切换取消、无材料页激活通知、父页退出首帧显示已恢复的装备页。覆盖关闭成功、退出失败、迟到资源和动画完成回调。核对输入保护持续到正确时点，每份资源只释放一次。
- **业务负担。** 普通 View 无需手写事件解绑和逐帧任务检查。快速点击两次“培养”只扣一次资源，其他未关联控件仍可使用。配置范围后验证关联控件一起受保护。验证容器已提交但回调未结束、余额不足、缓存重开、取消和失败，确保无重复回调、残留保护或未观察的异常。
- **转场结果。** 在 Unity 和 Godot 分别验证自然结束、业务直接停止、父页取消后收到停止信号、重复或迟到的完成回调和播放故障。核对单段故障只记日志、操作取消停止整组、必要恢复失败仍可观察。逐项核对提交结果、输入归属和清理次数。
- **调度成本与归属。** 固定活跃转场数量，分别增加休眠页面和挂起操作，核对每帧转场访问与操作推进次数。分别测量适配器寿命检查、局部提交、模态切换、集中完成和清理的耗时及托管分配。模拟同一依赖重复通知、旧槽位被复用后收到回执，验证不会重复唤醒、提交或释放。
- **首显时序。** 用可控帧时钟让结果分别在收集前、内核推进中和提交后到达。验证多层初选无需逐层等帧，收集前完成最后一项准备能赶上本帧。交换 A 的完成与 A 被 B 替换的顺序，补测同帧 A → B → A、旧回执重复和父页取消。核对等待只结算一次，首批不会重新扩大，旧动作不可用，资源与错误均有归属。
- **切换首帧与结果交付。** 材料页隐藏时把数量从 3 改为 8，分别核对转场第一帧和无动画提交当帧的显示。记录结构提交、必要清理、结果交付、直接等待恢复与普通绑定刷新帧号。让宿主延迟普通 `Task` 续接，检查框架直接等待仍在交付当帧的刷新前恢复。覆盖失败和取消时的 `catch`、`finally`、连续请求、自关闭、无新提交时旧清理完成、无 MVVM 与宿主停机。单独测量单个和多个直接等待者的分配。

### 等待、取消与资源释放

- **重复等待。** 让两张对比卡逆序完成。对同一操作登记两个直接等待者，槽位复用后再等一次。验证每次等待只恢复一次，保留原始异常，退场与清理各执行一次。完成记录不再持有临时回调和资源。
- **定向关闭。** 令牌预先取消或排队时取消均不启动退场。分别让 A、B 先撤回，另一条请求仍关闭一次。再在退场中撤回全部请求，确认停写前保护持续，恢复后原窗口可交互，未发布关闭或释放实例。覆盖单请求、同帧多请求、最终复核前后及必要清理期间取消。
- **后续请求。** 当 A、B 已取消而 C 仍要求关闭时，C 取得真实结果，A、B 各自收到取消。若全部撤回后已完成恢复，再发起关闭可以重新退场。复用实例重开后，旧回执不得影响新窗口。
- **自关闭与循环等待。** 对照[单个自关闭命令](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L420)、[直接销毁节点](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L435)和[跨容器检查](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/OperationQueueTests.cs#L152)。挂起业务回调和界面清理，先完成必要的界面清理，核对 `CloseAsync` 此时交付且回调仍可独立结束。覆盖直接等待、加入已有关闭、跨容器相互等待。验证仅一次退场、迟到错误归属原操作、旧绑定不会写入新页面。区分普通关闭与整个上下文销毁。
- **关闭后的资源和失败。** 让业务工作忽略取消，关闭 A 并打开 B，再让 A 的业务回调和延后释放分别失败。核对 A 的关闭结果不变、原始错误可观察、B 的输入和绑定不变。重复正常关闭、取消、错误与缓存重开，测量已处理的失败任务是否随次数积累。停机时不得依赖下一次正常帧才能观察清理结果。
- **打开身份与 `Self`。** 核对调用方拿到的打开引用与 View 的 `Self` 指向同一次打开。覆盖或隐藏后恢复仍沿用它。让 A 保存 `Self` 后异步等待，B 分别在发出关闭前或排队期间覆盖 A。验证执行时 B 仍在顶层则定向关闭失败，不会关掉 B。再让 A 关闭后空闲复用，核对旧引用不能访问或操作新窗口，固定事件读取新的 `Self`。无目标返回仍按原有队列依赖退一层。重复打开下层单实例背包只返回一次，重复打开下层设置应报错且保留上层确认框，显式 `CloseToAsync` 可返回。
- **排队返回。** 在详情加载期间排入连续两次返回，分别让详情成功、失败、提交前取消、提交后通知或清理失败。另测第一条返回尚在排队时取消、两条请求之间插入有效或已失效的指定目标、取消交付后重新请求，以及未作答的上层弹窗。核对各自的操作结果、最终历史和输入保护。验证未依赖该操作的请求仍然执行。对合并关闭分别撤回一条和全部请求，验证后续返回仍取决于实际结构结果。挂起队首并连续撤销排队项，检查取消交付后仍被队列引用的请求、令牌注册和业务对象数量。

## 待确认事项与验证状态

- **范围与设计。** 阶段 10.7 已确认单线程统一调度和[按请求取消](design-decisions.md#同一窗口的定向关闭与取消等待)。本文标注为提案的内部数据布局、命名、辅助 API 和调度细节可由实现验证后调整。会改变已确认的可见行为时需重新讨论。
- **验证状态。** 阶段 0 的旧版回放见[实测记录](#阶段-0-实测记录)。阶段 1 已验证[内部提交时序](#阶段-1-首个内部里程碑)，并通过[单线程边界验证](#阶段-1-单线程边界验证)。阶段 2 见[两端基础适配验证](#阶段-2-两端基础适配验证)。后续验证原有容器迁移、峰值开销和两端渲染顺序。生成器与织入兼容性单独验证。

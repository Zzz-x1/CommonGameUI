# Changelog

## 未发布 / Unreleased

- 关闭缓存窗口时，内核会取消未提交的子操作。重开窗口只恢复已提交的页面。取消回调抛错时，框架记录异常并继续取消。
- Closing a cached window cancels pending child operations. Reopening preserves the last committed pages. A throwing cancellation callback is logged and cancellation continues.
- **生成器兼容性**　生成的绑定来源名称用 `_0` 表示类型名中的下划线。引用这些生成类型的项目请按[升级说明](docs/site/api/mvvm.md#生成的绑定成员)重新编译。
- **Generator compatibility**　Generated binding source names now encode literal underscores as `_0`. Rebuild projects that reference affected types using the [migration notes](docs/site/en/api/mvvm.md#generated-binding-members).

- 同帧的独立操作分别处理写入失败。子节点启用交互失败且可恢复时，原窗口和历史保持不变，其他成功的操作照常发布。一次清空或返回涉及的窗口仍一起提交或回滚。
- Independent operations in the same frame now handle write failures separately. A recoverable failure while enabling a child keeps the previous page and history intact. Other successful operations still publish together. A single clear or return still succeeds or rolls back as a unit.

- **破坏性变更**　列表统一使用 `ListView`。旧代码用 `Binder.Items` 替换 `BindCollection`。已有场景需将 Collection 目标改为 `ListView`，在控件上设置行模板并指定唯一键。参见[列表迁移](docs/site/manual/mvvm.md#列表迁移)。
- **Breaking change**　Use `ListView` with `Binder.Items` in place of `BindCollection`. Retarget saved Collection bindings to a `ListView`, move the row template to the control and specify a unique key. See [Migrating lists](docs/site/en/manual/mvvm.md#migrating-lists).

- `PreloadAsync` 继续只加载资源。可在资源句柄上调用 `PrewarmInstance()`，提前创建一个关闭的 Unity 预制体或 Godot 场景实例，首次打开时复用。
- `PreloadAsync` still loads resources only. Call `PrewarmInstance()` on the lease to create an inactive Unity prefab or detached Godot scene for the next open.

## [v0.1.0-beta.3](https://github.com/Zzz-x1/CommonGameUI/compare/v0.1.0-beta.2...v0.1.0-beta.3)

### 窗口与交互 / Windows and input

- 用 `Window<TView, TArgs>` 声明窗口，通过 `OnSetArgs` 接收参数。入场前刷新绑定并准备布局。内嵌 Tab 可按需创建独立 View。
- 窗口操作由宿主逐帧调度。多个请求可共用退出动画，提交前各自取消。最后一个请求取消时恢复窗口。
- `InputGroup` 让按钮、Escape 和背景点击共用输入保护。隐藏容器可关闭已有弹窗，无需抢占当前弹窗的输入。
- Declare windows with typed arguments. Bindings and layout are prepared before entry playback. Embedded tabs support lazy Views.
- The frame host schedules window requests. Callers can share one exit animation and cancel independently up to the commit check. Canceling all close requests restores the window.
- Use one `InputGroup` for clicks and dismiss actions. Hidden modal containers can close existing dialogs while the active dialog keeps input.

### 转场与绑定 / Transitions and binding

- `TransitionSystem<TState, TArgs>` 管理播放状态并接收类型化参数。`PopToAsync` 返回时，中间页被外部销毁不会重启动画。
- 在 VM 类或参数结构体上声明 `[ViewModel]`，由类型所在程序集生成绑定源。支持 `ArgsSource()`、双向绑定和两端的虚拟化 `ListView`。
- Transition systems own playback state and accept typed arguments. Losing an intermediate page during `PopToAsync` preserves the running transition to the original destination.
- The assembly that declares a `[ViewModel]` class or argument struct generates its binding source. Use `ArgsSource()`, two-way bindings and virtualized lists in Unity and Godot.

### 迁移 / Migration

| beta.2 | beta.3 |
| --- | --- |
| `SwitchAsync<T>()` | `SwitchAsync(name)` |
| `ui.RegisterViewModelFactory(factory)` | `ui.GetMvvm().RegisterFactory(factory)` |
| `ChildTransition` | `DefaultTransition` |
| `new InstantTransition()` | `Transitions.None` |
| `CurrentTransitionPhase`, `TransitionProgress` | `IsTransitioning`, `TransitionState` |
| `UIFramework.Unity.Transitions.Select`, `UIFramework.Godot.Transitions.Select` | `UIFramework.Transitions.Select` |

类型化窗口也继承全局默认转场。显式传入 `Transitions.None` 可禁用动画。请同步升级 Runtime、Weaver 和生成器。已知问题见[发布说明](RELEASE-NOTES.md)。

Typed windows now inherit the global default transition. Pass `Transitions.None` to opt out. Upgrade the runtime, Weaver and generator together. See the [release notes](RELEASE-NOTES.md) for known issues.

## [v0.1.0-beta.2](https://github.com/Zzz-x1/CommonGameUI/compare/v0.1.0-beta.1...v0.1.0-beta.2)

### 新增 / Added

- Stack 和 Modal 遵守 Single 注册。可用 `await view.WaitForCloseAsync()` 等待本次打开结束及清理完成。资源可以按类型列表预加载。
- Unity 和 Godot 支持声明控件属性与命令，代码和编辑器共用定义。可扩展已有适配，绑定自定义控件输入，组合多项 VM 属性，并通过 `NotifyChanged` 主动刷新只读数据。
- Unity 两个 Git 包包含调试程序集和符号。MVVM 包还包含控件适配生成器。

### 变更 / Changed

- 属性绑定默认在帧末合并刷新。依赖同步读回的绑定需显式使用 `BindingUpdateTiming.Immediate`。控件绑定迁移到 `slider.Bindable().Value` 等生成成员。
- 集合按键应用快照，保留未变化的行。VM Provider 使用静态注册，运行时和预览共享绑定规则。

### 修复 / Fixed

- 当前页被原生引擎销毁后恢复历史页。弹窗关闭时按页面打开会话恢复焦点，避免把输入交给已失效的页面。
- 修复节点初始化时注册生命周期回调、生成的 Dialog 调用传参和已完成 MVVM 命令的清理。异步任务在观察及释放时保留原始异常。

### English

- **Added** single-instance support in stacks and modals, per-opening close waits including cleanup, type-list preloading, declarative control adapters for both engines, custom two-way input, multi-property callbacks and explicit VM notifications. Unity Git packages include debug binaries and symbols.
- **Changed** property updates now coalesce at frame end. Select `BindingUpdateTiming.Immediate` for synchronous readback and migrate to generated members such as `slider.Bindable().Value`. Keyed snapshots retain unchanged rows. Providers register statically and previews share runtime binding rules.
- **Fixed** history recovery after native destruction, modal focus restoration, lifecycle registration during initialization, generated dialog arguments and completed command cleanup. MVVM task observation and disposal preserve original failures.

## [v0.1.0-beta.1](https://github.com/Zzz-x1/CommonGameUI/releases/tag/v0.1.0-beta.1)

首个公开测试版，包含 Core、Unity 和 Godot 适配、可选 MVVM 与客户端示例。

First public beta with Core, Unity and Godot adapters, optional MVVM and client demos.

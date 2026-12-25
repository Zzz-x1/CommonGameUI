# v0.1.0-beta.3

打开背包详情时，可以把物品编号和 VM 一起传给类型化窗口。入场动画第一帧就能显示新数据。关闭按钮、Escape 和背景点击可以共用一个 `InputGroup`，避免重复弹出确认框。

**从 beta.2 升级**　窗口请求在宿主帧中调度。多个关闭请求可共用一次动画，每个请求可在提交检查前独立取消。自定义宿主请接入 `IUIFrameHost`。Tab 按名称切换，窗口继承全局转场。请同时更新 Runtime、Weaver 和生成器，重新编译 VM 和参数类型。详见[迁移表](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/CHANGELOG.md)、[窗口示例](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/docs/site/manual/panels.md)和[绑定指南](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/docs/site/manual/mvvm.md)。

## 下载与安装

- **Unity 6000.3**　在 Package Manager 用 **Add package from tarball** 先安装 `com.ui-framework.unity-0.1.0-beta.3.tgz`，再按需安装 `com.ui-framework.mvvm.unity-0.1.0-beta.3.tgz`。两个包已包含调试程序集和符号。
- **.NET**　`CommonGameUI-0.1.0-beta.3-dll.zip` 的 `runtime/` 提供 .NET Standard 2.1 Core、MVVM 和匹配的 Debug PDB。`tools/` 中的 Weaver 和生成器供构建时使用。
- **Godot 4.7.2 .NET**　下载本标签源码，参照 [Godot 入门](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/docs/site/getting-started/godot.md)。框架采用 MIT，Demo 资源另见[素材署名](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/Demo/Godot/Assets/SOURCES.md)。

## 验证与已知问题

仓库内 959 项 .NET 测试通过。Godot 无窗口运行通过原生场景、19 项生命周期检查和 193 项客户端检查。Unity 2022.3.62f3 在隔离环境下以无图形模式运行，61 项 Play Mode 测试通过。测试使用发布版 Core 和 MVVM 运行库，临时调整了包依赖、程序集引用并为该编辑器单独编译 Weaver。未验证 Unity 6000.3 原包安装或平台导出。

合并审查的 30 项额外用例中，12 项复现以下六个问题。本预发布版仍包含这些问题。

1. 启用子节点输入时若引擎抛错，批次失败后两个栈的历史都可能已改变。
2. 缺少同步上下文时，后台完成可能让节点停留在初始化状态、掩盖原始错误或使后续回调在后台线程执行。
3. 缓存的父窗口重开后，涉及类型化导航的旧子栈请求可能再次打开详情。
4. 取消回调抛出的异常可能传出 `Tick`。
5. 同批次中，注册式窗口的入场通知可能早于先提交请求的类型化窗口。
6. 嵌套类型和含下划线的类型可能生成同名绑定源，引发 CS0101 或 CS0433。

## English

A typed window can receive an item ID and a VM together. Its bindings and layout are ready for the first frame of the opening animation. Share an `InputGroup` across the close button, Escape and background clicks to avoid duplicate confirmation dialogs.

**Upgrading from beta.2**　The frame host schedules window requests. Multiple callers can share an exit animation and cancel independently before the commit check. Integrate `IUIFrameHost` in custom hosts, switch tabs by name and check inherited transitions. Upgrade the runtime, Weaver and generator together and recompile your VMs and argument types. See the [migration table](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/CHANGELOG.md), [typed windows](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/docs/site/en/manual/panels.md) and [MVVM guide](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/docs/site/en/manual/mvvm.md).

**Installation**　For Unity 6000.3 install the base tarball first, then the optional MVVM tarball. Both include binaries and symbols. The standalone ZIP contains .NET Standard 2.1 libraries with Debug symbols in `runtime/` and build tools in `tools/`. For Godot 4.7.2 .NET use the tagged source and [setup guide](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/docs/site/en/getting-started/godot.md). See the [demo asset credits](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.3/Demo/Godot/Assets/SOURCES.md) for separate licenses.

**Verification**　All 959 checked-in .NET tests passed. Headless Godot passed the native scenario, 19 lifetime checks and 193 client checks. All 61 headless Unity Play Mode tests passed on 2022.3.62f3 using the shipped Core and MVVM runtime binaries with temporary dependency and assembly reference changes and a Weaver built for that editor. Unity 6000.3 package installation and platform exports remain unverified.

**Known issues**　During merge review, 12 of 30 additional cases reproduced six issues that remain in this prerelease.

1. A native failure enabling child input can leave both stack histories changed after a failed batch.
2. Without a synchronization context, worker completion can leave a node initializing, mask the original error or invoke an entry callback on the worker.
3. A stale nested request involving typed navigation can open a detail page after its cached parent reopens.
4. A throwing cancellation callback can escape `Tick`.
5. A registered entry notification can precede an earlier typed request in the same batch.
6. Nested and underscore-separated type names can produce conflicting binding source names (CS0101 or CS0433).

---

# v0.1.0-beta.2

商店里同时更新单价、数量和余额时，绑定现在默认在帧末显示最终报价。Unity 和 Godot 的代码与编辑器共用控件声明，项目可为自定义控件添加双向输入。Stack 和 Modal 支持单实例复用，普通窗口可用 `await view.WaitForCloseAsync()` 等待本次关闭和清理完成。

**从 beta.1 升级**　需要在赋值后立即读取控件值时，指定 `BindingUpdateTiming.Immediate`。将控件绑定迁移到 `slider.Bindable().Value` 等生成成员。一起更新 Runtime、Weaver 和生成器，重新编译 VM。详见[变更记录](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.2/CHANGELOG.md)和[绑定指南](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.2/docs/site/manual/mvvm.md)。

## 下载与安装

- **Unity 6000.3**　在 Package Manager 选择 **Add package from tarball**，先安装 `com.ui-framework.unity-0.1.0-beta.2.tgz`，再按需安装 `com.ui-framework.mvvm.unity-0.1.0-beta.2.tgz`。两包已带预编译文件，无需再导入 DLL 压缩包。
- **.NET**　`CommonGameUI-0.1.0-beta.2-dll.zip` 含 .NET Standard 2.1 Core、MVVM 和匹配的 Debug PDB。Weaver 和控件生成器仅供构建工具使用。
- **源码和 Demo**　下载本标签的 Source code ZIP 或 tar.gz。Godot 4.7.2 .NET 用户请按 [Godot 入门](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.2/docs/site/getting-started/godot.md)接入。框架采用 MIT，Demo 素材另见[署名记录](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.2/Demo/Godot/Assets/SOURCES.md)。

本次重新生成了 Debug 程序集，10 项 MVVM 控件生成器测试通过。未重跑全量回归、引擎原生测试或平台导出。

## English

Property bindings now coalesce changes at frame end. Use `BindingUpdateTiming.Immediate` where code reads a control back synchronously. Migrate to generated members such as `slider.Bindable().Value` and rebuild VMs with the matching runtime, Weaver and generator. Unity and Godot share control declarations between code and editor workflows. Stacks and modals honor single-instance registrations. Use `WaitForCloseAsync()` to await cleanup for one opening.

For Unity 6000.3, install the base tarball first and optionally add the MVVM tarball. Both contain binaries. The separate DLL ZIP provides .NET Standard 2.1 runtime libraries and Debug symbols, with build tools in a separate directory. For Godot 4.7.2 .NET, use the tagged source and [setup guide](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.2/docs/site/en/getting-started/godot.md).

Debug builds and all 10 MVVM generator tests passed. Full regression, native engine tests and platform exports were not repeated. See the [changelog](https://github.com/Zzz-x1/CommonGameUI/blob/v0.1.0-beta.2/CHANGELOG.md) for details.

---

# v0.1.0-beta.1

CommonGameUI 首个公开 Beta，采用 MIT 协议。API 尚未稳定，后续调整不保留历史兼容层。

## 本版能力

- 渲染无关 Core，Unity uGUI 与 Godot Control 适配。
- Panel、Stack、Tab、Modal／Dialog，页面历史、嵌套弹窗和关闭后实例缓存。
- 生命周期、资源管理、条件转场、Unity Timeline／Animation 与 Godot AnimationPlayer。
- 可选 MVVM：属性通知、双向绑定、命令参数、异步集合条目、转换器和编辑器配置。
- Unity 全局 SO VM：Provider 名称查找、按需初始化、Context 共享与异步释放。
- Timeline 主动停止／暂停按正常结束处理，资产被替换或无效播放图仍明确报错。
- 两端客户端 Demo、中英文教程与 API 文档。

## 安装

Unity 6000.3：下载 Release 附件中的 `.tgz`，在 Package Manager 使用 **Add package from tarball**。先安装 `com.ui-framework.unity`，再按需安装 `com.ui-framework.mvvm.unity`。两包包含 Debug DLL 和匹配 PDB；调试须使用本标签源码。MVVM 包依赖 Unity Mono.Cecil 包。

Godot 4.7.2 .NET：下载本标签源码，按照 [Godot 入门](docs/site/getting-started/godot.md) 接入。源码仓库中的 Unity DLL 是生成产物，源码安装须运行 `scripts/Prepare-Mvvm.ps1 -Configuration Debug`。

## 验证与边界

此前已完成 51 项相关核心／Weaver／集合测试、Unity MVVM 原生与编辑器专项及客户端购买流程验证。本次新增 Modal 逐级返回专项通过，Debug DLL／PDB 重新生成，差异检查通过。未重新执行全量回归、Godot 原生运行或 WebGL／IL2CPP 导出；本版不声明全平台验收完成。

Unity SO VM 必须继承 `GlobalViewModel`，独立窗口和条目使用普通 C# VM。第三方项目需要按当前 API 迁移，不提供旧接口兼容。Demo 素材不统一适用 MIT，见 [素材记录](Demo/Godot/Assets/SOURCES.md)。

---

First public Beta of CommonGameUI (MIT). APIs may change without compatibility shims.

Renderer-independent Core with Unity uGUI and Godot Control adapters; panels, stacks, tabs, modals/dialogs, instance caching, lifecycle, resource management, conditional transitions and engine timeline support. Optional MVVM includes notifications, two-way bindings, commands, asynchronous collection items, converters and editor configuration. Bilingual guides and client UI demos are included.

For Unity 6000.3, install the base `.tgz` through Package Manager's **Add package from tarball**, then optionally install the MVVM `.tgz`. Both include Debug DLLs and matching PDBs; use the tagged source for debugging. For Godot 4.7.2 .NET, follow the [getting started guide](docs/site/en/getting-started/godot.md) from the tagged source.

Previous targeted Core, Weaver, collection, Unity native/editor and client-flow checks passed. This release adds a passing modal-return check and rebuilt Debug binaries. Full regression, Godot native execution and WebGL/IL2CPP exports were not repeated. Unity SO VMs must derive from `GlobalViewModel`; independent VMs remain ordinary C# objects. Demo assets have separate licenses.

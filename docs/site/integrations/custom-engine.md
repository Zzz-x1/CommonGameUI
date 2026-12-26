# 自定义引擎适配

实现以下接口，将 Core 接入其他 C# 引擎或项目资源后端。

## 接口职责

- IUIHost：UI 线程检查与焦点恢复。
- IUIElement：显隐、输入、绘制顺序和实例释放。
- IUIResourceLoader／IUIResource：加载资源、创建实例、归还持有。
- IUILog：记录原始异常。

原生对象有层级关系时实现 `IUIElementHierarchy`。将隐藏的缓存挂点放在待替换的界面树之外。移动窗口根对象时保持资源内嵌的子对象、绑定和生命周期完整。

```csharp
public interface IUIElement : IAsyncDisposable
{
    void SetVisible(bool visible);
    void SetInteractive(bool interactive);
    void BringToFront();
    object CaptureOrder();
    void RestoreOrder(object order);
}
public interface IUIElementHierarchy : IUIElement
{
    bool IsNestedIn(IUIElement parent);
    IUIElement CreateCacheRoot();
    void Reparent(IUIElement? mount);
}
public interface IUIResourceLoader
{
    Task<IUIResource> LoadAsync(string resource, CancellationToken cancellationToken);
}
public interface IUIResource : IDisposable
{
    IUIElement Instantiate(IUIElement? mount);
}
public interface IPrewarmableUIResource : IUIResource
{
    void PrewarmInstance();
}
public interface IUIHost
{
    void VerifyAccess();
    object? CaptureFocus();
    bool ContainsFocus(IUIElement scope, object target);
    bool TryFocus(IUIElement? scope, object? target);
    void ClearFocus();
}
public interface IUILog
{
    void Error(string message);
    void Exception(Exception exception, string context);
}
```

要支持 `lease.PrewarmInstance()`，资源实现 `IPrewarmableUIResource`，创建并保留一个未挂载的关闭实例。`Instantiate` 取走副本并挂到指定位置。释放资源时一并销毁未使用的副本。仅实现 `IUIResource` 仍支持纯资源预加载，显式实例预热会抛出 `NotSupportedException`。

## 接入

```csharp
var ui = new UIContext(host, loader, logger);
var pages = new StackContainerNode();
await pages.AttachAsync(ui.Root, "Pages", mountElement);
ui.Register<LobbyView>("lobby");
await pages.PushAsync<LobbyView>();
await ui.DisposeAsync();
```

host、loader、logger、mountElement 是项目实现。

## 转交异步结果

从创建到销毁，`UIContext` 只在同一 UI 线程上使用。宿主在该线程交付外部结果。若没有 UI 线程的 `SynchronizationContext` 且需要转交回调，宿主须实现 `IUIFrameHost`。

通过 `IUIFrameHost.Observe` 将任务完成回调交回创建 `UIContext` 的 UI 线程，成功、失败和取消都要转交。`RegisterCancellation` 的唤醒回调也在该线程执行。框架在此处理结果并[继续调用生命周期回调](../manual/async-and-errors.md#在-ui-线程继续执行)。

没有 `SynchronizationContext` 时，等待或关闭期间仍要在该线程处理**同一宿主**的回调，直到清理结束。启用 MVVM 后也要继续调用下方的 `frames.Tick()`。同步阻塞该线程会使清理无法继续。

## 驱动可选的 MVVM 模块

宿主接入 MVVM 时，在游戏逻辑更新后、UI 布局前提供一个固定提交点。下面的 `BeforeUILayout` 是示例引擎的主线程事件，暂停菜单打开时也应触发。为该引擎循环注册一次驱动。

```csharp
var frames = new MvvmFrameDriver();
MvvmModule.RegisterAdapter(typeof(GameUIHost), assets, findBindings, frames.Attach);
gameLoop.BeforeUILayout += frames.Tick;
```

`Attach` 会对共享 Runtime 去重。每次 `Tick` 刷新排队的属性绑定并观察异步错误。Unity 和 Godot 适配器自动完成此接入。[MVVM API](../api/mvvm.md)

## 必须保证

- 实例化在 UI 线程进行，起始隐藏；借用实例不销毁父资源。
- 输入锁保留业务按钮状态；绘制顺序和焦点能够恢复。
- 加载窗口、应用必要布局或恢复原生状态失败时，传播原异常并释放原生对象。操作取消时等待播放器停写。
- 一个实例关闭不能释放其他实例仍持有的资源。

自定义动画实现 IUITransition／IUITransitionRun；遮罩实现 IUIBackdropFactory／IUIBackdrop，并观察 dismiss 返回的任务。接口见 [Core API](../api/core.md)。

用真实引擎验证加载、取消、输入、焦点、动画恢复和资源释放；核心测试不替代引擎测试。

Error 记录错误文本，Exception 记录原始异常及操作上下文。Unity 适配的异常入口使用 Debug.LogException；普通操作错误仍向调用者传播。[可选转场](../manual/transitions.md)出错时，由框架记录异常并继续窗口操作。

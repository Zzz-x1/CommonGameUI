# TabContainerNode：内嵌分类切换

用于设置里的音量／画面、背包里的装备／材料分类。所有页预先放在同一资源中，运行时切换已存在的节点。Tab 不记录切换历史；返回上一个历史页面使用 [Stack](stacks.md)。

`EmbeddedTabs` 和 `TabContainerNode` 都用 `tabs.SwitchAsync(name)` 选择页面，用 `tabs.HideAsync()` 清空选择。直接调用 `page.ShowAsync()` 或 `page.HideAsync()` 时请求先入队，内核执行时以 `InvalidOperationException` 拒绝。即使页面已选中或显隐状态已符合请求也一样。页内普通子节点仍可按原有规则控制显隐。

已绑定的内嵌 Tab 满足 `IsNested == true`，只能随所属页面一起释放。所属页面进入缓存时，保留 Tab 和当前选择。

## 自动发现强类型窗口中的分类

在预制体或场景的 Body 下直接放置 Equipment、Materials。EquipmentButton、MaterialsButton 和 Back 放在 Body 外，Sort 放在 Materials 内。适配器沿用原生控件，需要自定义逻辑时按子节点名指定 View。

```csharp
public sealed class InventoryView : WindowView
{
    protected override void OnCreate()
    {
        var tabs = BindTabs("Body", initial: "Equipment");
        tabs.BindView<MaterialsView>("Materials");
        BindClick("MaterialsButton", () => tabs.SwitchAsync("Materials"));
        BindClick("EquipmentButton", () => tabs.SwitchAsync("Equipment"));
        BindClick("Back", () => this.CloseAsync());
    }
}

public sealed class MaterialsView : TabView
{
    public bool SortByCount { get; private set; }

    protected override void OnCreate()
    {
        BindClick("Sort", () => SortByCount = !SortByCount);
    }
}
```

Equipment 无需脚本。背包与初选页及其嵌套初选项一起准备和提交。Materials 的原生子节点已存在，保持隐藏且不可交互。`BindView` 只登记工厂。首次请求切到 Materials 时才创建其 C# View、绑定 Sort 并开始准备。即使有空闲帧或从缓存重开背包，也不会初始化从未请求的页面。

- 每个 View 实例执行一次 `OnCreate`，每次父窗口打开中首次准备时执行 `OnOpen`。首显需要的数据可在 `OnOpen` 中通过 `Prepare(load, apply)` 登记。
- 等待期间 `CurrentName` 仍是已提交的选择。若 `Prepare(load, apply)` 的数据加载失败，保留原选择。再次切换会重跑 `OnOpen` 加载数据。切回复用已准备的页面，重复选择当前项不重复通知。
- 关闭父窗口会取消未完成的准备，并对每个已成功准备的子页调用一次 `OnClose`。
- 缺失挂载点、重名、选择不存在的名称或重复绑定 View 都会报错。

以下示例使用显式绑定的注册式节点。

## 资源结构

```text
Settings                  ← 父业务资源
├─ CategoryButtons        ← 分类按钮
└─ Body                   ← TabContainerNode 挂载
   ├─ Audio               ← 已有页面控件
   └─ Graphics            ← 已有页面控件
```

Body 作为分类页挂载，按钮放在它之外。页面可以是基础控件，也可以挂业务 UINode 脚本；不要求每页都有 View 类。

## 用法

下例放在父窗口的初始化／分类操作中。settings 是已挂载的父节点；Godot 使用 Control，Unity 使用 RectTransform。

```csharp
var tabs = await settings.CreateContainerAsync<TabContainerNode>("Categories", bodyControl);
await tabs.BindAsync("Audio", audioControl);
await tabs.BindAsync("Graphics", graphicsControl);
await tabs.SwitchAsync("Audio", playAnimation: false);
await tabs.SwitchAsync("Graphics");
await tabs.HideAsync();
await tabs.SwitchAsync("Audio");
string? category = tabs.CurrentName;
```

SwitchAsync("Graphics") 隐藏 Audio、显示 Graphics，两个实例都保留。HideAsync 收起当前分类并清空 CurrentName；再次 SwitchAsync 可以恢复保留的页面。

## 行为与边界

- Bind 不加载或克隆资源；分类页无需自定义 View。
- Switch 保留未选页，Hide 清空选择但保留全部实例。
- 绑定名称重复、切换名称缺失仍报错；切换当前项或收起未选中容器正常完成，不重播通知和动画。
- 分类按钮在 Body 外时，切换期间由项目同时禁用选择与关闭入口。
- Switch 不会加入历史；若需要“返回之前访问的分类”，该业务记录由项目提供，或将流程改用 Stack。

[容器选择](concepts.md#按流程选择容器) · [Godot 教程](../getting-started/godot.md) · [输入](input-and-focus.md)

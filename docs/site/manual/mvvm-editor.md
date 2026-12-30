# MVVM 编辑器

在界面根节点添加 `MvvmBindings`。Unity 打开 **Window → UIFramework → View Bindings**；Godot 启用插件后使用底部 **View Bindings** 面板。

## 1. 配置 VM 来源

**Unity**：通过 Create → UIFramework → MVVM → Global ViewModel Catalog 创建目录 SO，保存到 `Assets/Resources/UIFramework/Mvvm/`。将继承 GlobalViewModel 的 SO VM 拖入目录的 ViewModels 列表，其他 SO 类型不能选择。框架创建 Context 时自动读取所有目录并注册资产，首次使用时克隆；同一 Context 共用实例，不同 Context 默认独立。

窗口不再保存 ViewModels 列表，也不选择 Creation。左侧 Global Viewmodels 只浏览目录中的资产；拖动成员到绑定表，只保存 `资产名.成员`。绑定详情可选择 Provider 名称或直接填写来源路径。运行时先使用本地注入的实例，没有本地实例时查询 Provider；无需全局／本地开关。名称区分大小写，目录中同名资产直接报错；重命名后须更新绑定路径。

集合条目填写 `Item.Title`；`Item` 由列表在每次分配行时提供。业务对象也使用本地来源，在初始化中调用 `SetViewModel`。本地来源不保存资产或类型引用，运行时由注入对象提供成员。没有预览来源时，编辑器明确显示“缺少预览来源”。

**Godot**：继续添加具名来源，选择 Resource 和 CreateInstance／Manual／SharedAsset。Manual 实例在初始化中由业务提供。VM Resource 使用 `[Tool]`，普通 C# VM 通过代码创建和绑定。

## 2. 建立 View Bindings

选控件和目标属性，再拖入成员或填写路径，例如 `Player.Gold`。

| 场景 | 配置 |
|---|---|
| 金币文本 | OneWay，FormatNumber |
| 音量滑杆 | TwoWay，分别选择需要的正向／反向转换 |
| 购买按钮 | Command，`Shop.Buy` |
| 背包列表 | Collection，目标 `ListView`，来源 `Inventory.Items`，条目键 `Id` |

例如配置音量时，选择滑杆、Unity 的 `value` 或 Godot 的 `Value`、来源 `Settings.Volume` 和方向 `TwoWay`。这和代码里的 `slider.Bindable().Value` 使用同一份定义。标签的文本只提供 OneTime／OneWay；滑杆的值提供变化通知，因此也能选 TwoWay 或 OneWayToViewModel。旧行保存了不支持的方向时，面板会显示原因，需手动选定有效方向。

来源为 VM 的 OneWay／TwoWay 属性行可以设置**刷新时机**。金币或报价使用默认 `EndOfFrame`，每个 UI 帧合并刷新；需要在输入回调结束前改变的控件状态选择 `Immediate`。打开预览时首次值直接显示。

转换器按输入、输出类型筛选。格子尺寸、间距、滚动方向和缓冲量在 `ListView` 上设置。

绑定表支持搜索、删除和重排。Unity 搜索结果中禁用重排；清除搜索后调整完整顺序。Unity 控件 Inspector 有绑定入口，Godot 常见控件属性下有绑定按钮。

在商品行模板上配置一次 `Item.Price`。只需为可见区和缓冲区准备控件，复用后价格标签会连接到新商品。

## 配置转换器

例如把 `Player.Gold` 的整数显示为金币文本：选择 **OneWay → 正向转换 → FormatNumber**。输入绑定到 `Player.Gold`，金币变化时自动更新文本。

选择转换函数后，详情显示输入和输出类型。**转换器输入**有两种配置：

- **ViewModel**：填写来源成员路径，支持嵌套成员和对象替换。
- **Constant**：填写输入常量，例如 `125`。按转换函数的输入类型解析，不需要创建 VM。支持文本、布尔、数字和枚举；数字使用小数点，不使用千位分隔符。

常量用于 OneWay／OneTime。TwoWay 的正向输入来自 VM，反向输入来自控件，分别选择转换函数；框架不会推断逆转换。错误常量、丢失函数和转换异常直接报错。

项目自定义函数使用 `[Converter]` 标记的静态方法，接受一个参数并返回一个结果；由 Cecil 生成直接调用入口。列表只显示类型匹配的函数。预览和运行时执行同一转换配置。

## 3. 预览初始值

点击 **预览初始值**。预览在临时 VM 上校验保存的绑定方向、转换类型和命令参数。双向滑杆显示 VM 初始值，拖动滑杆不会写回；仅向 VM 回写的控件保留原值。按钮不连接业务命令。结束预览后恢复控件与列表。如果某行出错，日志指出节点、来源和目标，框架撤销本次已连接的绑定。

Unity 全局预览从 Provider 目录取得模板并独立克隆；本地来源没有样本时禁用预览。Godot Manual 来源仍使用显式引用的预览资产，运行时必须由业务调用 `SetViewModel`。

## 保存

Unity 配置保存在组件中，随 Prefab／场景保存，支持 Undo 和 Prefab Override。Godot 场景组件保存绑定 Resource 和原生控件引用数组，编辑器同步修改两者，支持原生 Undo。控件引用不依赖框架维护的层级路径；重命名、换父节点及保存重开保持引用。

保存会写入当前配置。要检查整张绑定表，请用有样本的 VM 运行预览。仅在运行时传入的 Manual VM，在界面连接该实例时校验其成员。

预览不保存场景。编辑配置前先结束预览，避免展示值与编辑值混在一起。

相关：[入门与实例方式](mvvm.md) · [API](../api/mvvm.md)

## 命令与集合配置

命令选择无参数、常量或来源路径；编辑器显示业务参数类型并检查匹配。无业务参数的命令不显示参数字段。

新建 `Inventory.Items` 来源时，默认推荐使用 `ObservableList<ItemVm>`。现有的 `ObservableCollection<ItemVm>` 来源使用相同的 **Collection** 配置。

1. 添加 `ListView`。Unity 指定 `RowPrefab`，在预制体根上挂 `MvvmBindings`。Godot 指定 `RowTemplate`，在场景根下直接添加一个 `MvvmBindings` 子节点。
2. 在父级绑定表中选择 **Collection**，目标选择 **ListView** 控件，来源填 `Inventory.Items`。**条目键**填写行 VM 的成员名，例如 `Id` 或 `InstanceId`。该成员需可通过生成的访问器读取，例如 `[FieldNotify] public int Id { get; set; }`。集合内每个键都应稳定、唯一且非空。手动提供的来源应在 `OnInitializeAsync` 中设置，之后可再替换。
3. 行内标签绑定 `Item.Title`。按钮可使用父级命令 `Inventory.Select`，参数来源填 `Item.Id`。预览显示示例数据，跳过命令执行和反向写入。

项目用 `[BindProperty]` 追加的成员，也会在编译后出现在属性列表中。例如 Unity 的 `slider.Bindable().MinValue()` 在这里选 `minValue`。面板保存原生控件引用与区分大小写的成员名，预览直接使用同一份属性定义。见[声明控件绑定](mvvm.md#声明控件绑定)。

将命令改为无业务参数的方法时，通过编辑器提供的操作明确清除旧参数配置。

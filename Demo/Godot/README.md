# 星庭远征 · Godot Demo

Godot 4.7.2 .NET / .NET 10 的纯 UI 客户端，包含本地业务与存档。

## 业务脚本

每个窗口脚本单独保存在同名文件，并直接挂载在窗口资源根节点上。继承 `UIFramework.Godot.UINode`，参数窗口使用 `UINode<TArgs>`，确认窗口使用 `DialogNode<TResult>`。注册从资源取得脚本实例；确认文本在注册配置回调中赋值，脚本构造函数不注入服务。

## 运行

从仓库根目录执行：

```powershell
./scripts/Run-Demo.ps1
```

运行脚本会准备可选 MVVM 插件源码。也可先执行 `./scripts/Prepare-GodotMvvm.ps1`，再导入本目录 project.godot，构建 C#，运行 Scenes/Client/Main.tscn。布局基准 1600×900。

鼠标操作，Tab 移动焦点，Enter 确认；Esc 依次返回弹窗、对比窗、页面、大厅。左上游戏名打开素材署名。

## 功能

| 入口 | 可以做什么 |
| --- | --- |
| 标题 | 打开本地档案。进入时预加载外壳资源并在场景树外创建隐藏大厅，外壳就绪后挂载同一实例 |
| 大厅 | 切换六名看板角色，查看资源、可领取任务与邮件，进入所有模块 |
| 角色 | 查看六名同行者，进入档案；选择／卸下装备，消耗金币与经验手记培养，观看成长演出 |
| 背包 | 装备／材料分类，搜索、排序、收藏；点击物品连续展开图片；装备可打开对比窗并选择第二件装备 |
| 编队 | 四个槽位，选择、替换、清空角色；已经入队的角色不可重复选择 |
| 冒险 | 六个剧情关卡与四个挑战；查看目的地、队伍、出战确认；结束于 UI 确认，不进入战斗、扣体力或发战斗奖励 |
| 商店 | 装备、材料、礼包；选择数量、确认订单、购买、奖励演出；返回原商品详情，物品进入背包 |
| 任务／成就 | 各十二项；登录、购买、培养、装备、编队等行为推进目标；完成后领取一次性奖励 |
| 邮件 | 八封来信；阅读、单封／批量领取附件、确认删除已领取邮件 |
| 好友 | 六名模拟联系人，搜索、收藏、资料与移除确认；没有在线状态或聊天 |
| 活动 | 庆典、签到、采购三个固定活动；目标可以收起／展开，领取状态保存；签到每个档案一次，不做日历或服务器重置 |
| 资料 | 修改昵称，选择头像与看板角色，查看本地行为统计 |
| 设置 | 声音／画面／演出内嵌页面；音量作用于音频总线，窗口模式实际切换，画质只是 UI 偏好模拟；恢复默认需确认 |
| 返回／退出 | 左上返回或 Esc；大厅确认后回标题，窗口关闭请求需确认退出 |

存档：user://client-save.json。写入成功后刷新 UI；损坏或写入失败直接报错。初始资源足够体验购买、装备、培养与领取奖励。

## 推荐动画路径

| 路径 | 演出 |
| --- | --- |
| 标题→大厅 | 幕帘、背景推镜、立绘与入口错峰入场 |
| 角色→详情→培养 | 星阵、闪光、光带与成长结果 |
| 商店→购买→奖励 | 星阵与奖励卡时间轴 |
| 背包↔商店 | 根据来源选择方向；返回使用短动画 |
| 邮件→单封领取 | 同一奖励窗口使用短揭开 |
| 背包→物品详情 | Partner 图片连续展开 |

设置→演出开启完整模式；长演出可跳过。Lobby、Training、Reward 等场景中的 AnimationPlayer 轨道可在编辑器预览。动画只控制表现，跳过不重复提交业务。

设置／确认等模态窗口与新遮罩同时入场；关闭最后一层时窗口与遮罩同时退出，两者结束后才恢复输入。嵌套窗口复用的 Shared 遮罩不重复播放。

背包的「装备」「材料」与商店的「装备」「材料」「礼包」均使用原生 `ScrollContainer` 上的 `ListView`。在 `Scenes/Client/Inventory.tscn` 里选择 `Pages/装备`，可调整行场景 `RowTemplate`、格子尺寸、间距、内边距和列数。打开 `Horizontal` 后，`Lanes` 表示行数。缓冲量 `Buffer` 按视口两侧各自多准备的行或列计算，`Budget` 限制每帧新建的格子数。

可在列表的 Theme Overrides 中设置 `panel` 样式的上下边距，滚动到末尾确认最后一张卡片完整可见。启用 `DrawFocusBorder` 时，每侧使用 `panel` 和 `focus` 较大的边距。无需在 `Padding` 重复填写主题边距。

打开装备详情并收藏，返回背包后选择「仅收藏」。再次进入详情取消收藏，返回后这张卡片会移出列表。清除筛选，再滚动或更换排序。点击移动过的卡片，详情应对应卡片当前的物品。

`ClientPage.SetupCard` 在每张原生卡片创建时执行一次。标题、图标和 `Select` 命令随当前 VM 切换。业务通过 `ClientInventoryItemVm.Open` 指定动作。背包按物品 ID 调用 `TryGetItemView` 取得详情入口图标。转场记录物品、位置和绑定代次。进入详情前核对卡片代次，返回时核对当前筛选、排序和滚动位置。物品已移除或卡片已换绑时，跳过飞回动画。时长在 `ItemDetails.tscn` 根节点的 `PartnerDurationSeconds` 中设置，单位为秒。飞行图使用详情 VM 的贴图，筛选或滚动时原卡片可以继续复用。异步加载后需再次核对原生行及绑定代次。测试中同一张卡片用于记录选择，并验证按下后滚走再滚回不会触发旧点击。

`ItemPartnerTransition` 示例把飞行图直接挂在页面容器下，与窗口同级。这种挂载方式超出当前版本的支持范围。项目可复用图标定位和插值逻辑，把临时图标放到参与转场的 View 内或已有的独立特效层中。详见[自定义转场可以修改什么](../../docs/site/manual/transitions.md#自定义转场可以修改什么)。

需要主动定位时用 `await list.ScrollToAsync(id)`。物品被筛掉或删除时返回 `false`。可用 `ScrollToTop()` 和 `ScrollToBottom()` 回到两端，`ForEachVisibleItem` 只访问已就绪的可见行。

## 代码与资源

- Scenes/Client：界面与内嵌页面；Themes/Client.tres：样式。
- DemoApp：初始化、返回、输入范围与任务观察。
- ClientData：独立模型与存档；ClientViews／ClientModals：业务界面。
- ClientTransitions／ItemPartnerTransition：来源分支与连续转场。
- Tests／Tools：隔离自测与截图。

转场和资源接入见[用户文档](../../docs/site/index.md)，素材见[来源记录](Assets/SOURCES.md)。

## 验证

```powershell
./scripts/Run-Demo.ps1 -SelfTest -Headless
./scripts/Run-Demo.ps1 -VerifySave -Headless
./scripts/Run-Demo.ps1 -Capture -Resolution 1280x720
```

SelfTest 使用隔离档案，VerifySave 在独立进程检查重启状态。Capture 输出各模块和过场帧，可选 1600x900／1920x1080；截图保存在忽略的 artifacts。完整检查使用 scripts/Test.ps1。

[实现与验收记录](../../docs/design-decisions.md)

生命周期：客户端 Context 绑定主场景节点；绑定与清理回归位于 Tests/DemoApp.LifetimeTests.cs。使用方法见[生命周期指南](../../docs/site/manual/lifecycle.md)。

在仓库根目录运行 `./scripts/Run-Demo.ps1 -LifetimeTest -Headless`，使用独立档案验证生命周期。背包用例会打开材料详情，将详情绑定到被查看的 Godot 节点，再销毁该节点。测试检查是否回到原背包、保留材料分类与条目，以及条目能否重新获得键盘焦点。

## MVVM 示例

创建 UIContext 即自动启用 MVVM，关闭 Context 时自动清理；Demo 不创建或释放 Runtime。

大厅金币使用 Shared Asset 克隆；设置和装备详情使用节点独立实例；背包使用 `ObservableCollection<T>`，通过 `ApplySnapshot` 同步筛选和排序结果。购买确认由单个命令提交业务、等待关闭自身确认窗口，再展示奖励；VM 在命令完成后释放。背包和商店共用 `InventoryCard.tscn`，用 `Binder.Items` 绑定各页的数据。编辑器底部 View Bindings 仍可编辑序列化示例 `InventoryRow.tscn`，原始玩家模板位于 Assets/Mvvm。

在设置窗口拖动音量滑杆时，`this.GetBinder().TwoWay(volumeSlider, vm.AsSource().Volume)` 将输入写回 `Settings.Volume`。若改用 View Bindings，先移除代码绑定，再选择滑杆的 `Value` 和 `TwoWay`。代码补全依照控件的声明类型显示成员，例如 `HSlider` 可选 `Value`，`Label` 可选 `Text`，按钮命令使用 `button.Bindable().Click`。

[模块入门与 GUI](../../docs/site/manual/mvvm.md)。

角色培养：进入角色详情并点击培养，先保存等级和属性，再暂停 Hero.Power 绑定播放战力／攻击数值增长，动画完成后显式 ResumeBinding 同步最新值。简化演出使用较短计数动画。

打开商店并切换到「礼包」。该页使用新建列表默认推荐的 [`ObservableList<ClientInventoryItemVm>`](../../docs/site/manual/mvvm.md#自动复用的物品卡)，装备页和材料页继续使用 `ObservableCollection<ClientInventoryItemVm>`。三页共用 `Binder.Items` 和同一套商品卡绑定。商店为每个商品指定打开购买详情的动作。卡片复用时，标题、图标和点击动作随当前商品切换。卡片颜色同时绑定商品 ID 和玩家金币。余额不足时卡片变暗，仍可点击查看详情。入场动画对整个 Pages 区域淡入，滚动复用不依赖固定的卡片节点名。

打开商店并选择商品，在数量框调整数量。`this.GetBinder().TwoWay` 监听数量框的浮点事件，提交时转为整数，写入当前订单的 `Quantity`。报价默认使用 `EndOfFrame`，同一帧的数量和余额变化只计算一次。数量框默认立即回显，确认按钮显式使用 `Immediate`，金币不足时立刻禁用确认。余额足够时点击「确认订单」，下一层使用刚刚提交的数量。

在编辑器的 **View Bindings** 中选择 OneWay 或 TwoWay 属性行，可用「刷新时机」设置相同的策略。首次显示和动画结束后调用 `ResumeBinding` 都立即读取当前值。

## 关闭后缓存

背包与装备详情启用 KeepAlive：回大厅后重开背包保留分类／筛选；详情关闭后再选择另一件装备复用实例并刷新 VM。确认框每次打开更新文本并创建独立结果会话。`UIContext` 用隐藏的 `CacheRoot` 持有已关闭实例。销毁原外壳后仍可在同一上下文复用，释放上下文时清空缓存。

在任务或成就页打开已达成的目标。详情中的「返回」、右上角关闭和 Esc 共用一个输入组。领取时先关闭详情，随后打开奖励。按 Esc 或点「收下奖励」返回。详情由 `Goal.tscn` 提供，业务见 `Scripts/ClientModals.cs`。自动测试在详情显示期间模拟一条组队邀请，验证奖励关闭后才显示邀请，Esc 对这次提问返回拒绝。

任务和成就的详情、奖励及邀请使用无动画的强类型 Modal 接口。项目在激活回调里选择按钮。其他使用注册式接口的窗口沿用 UIContext 上的 0.2 秒遮罩淡入／淡出。

在装备详情点击「对比」，再点一次选择第二件装备。两张卡共用手写的 `CompareView.Card` 多实例定义，各自的关闭按钮只关闭本次打开。Esc 调用 `await Floating.CloseAllAsync()`，一次清空对比层。两张卡共用一个 `CardSlide` 系统，分别从左右滑入，单独关闭时按各自方向滑出。在主场景 Main 的 Comparison cards 组调整打开和关闭时长（秒）以及位移（像素）。背包与详情的原生转场仍沿用原流程。

容器挂载：客户端保留场景中显式配置的内容区和绘制层序。简单全区域容器可用 `await ui.Root.CreateContainerAsync<PanelContainerNode>("Windows")` 自动创建挂载；完整示例见 `docs/examples` 两端入门工程。

强类型 Modal 的下层单实例用 `CloseToAsync` 显式返回。当前注册式 Stack 示例再次打开历史中的背包会返回原实例。Godot 通用 ClientModalView 承载不同参数菜单，显式注册 Multiple；需要同时存在不同内容的项目类型也应使用 Multiple。

等待本次窗口关闭：打开返回后调用 `await window.WaitForCloseAsync(token)`。返回或关闭完成（包括进入缓存）后继续，隐藏／覆盖不结束等待；取消等待不关闭窗口。

物品详情通过 `vm.AsSource()` 生成的成员绑定标题和说明。打开背包并选择另一件物品，可检查详情是否随当前数据更新。对比卡的 `CompareArgs` 是标有 `[ViewModel]` 的只读结构体。每张卡通过 `this.ArgsSource()` 绑定自己的物品和位置。只在 `OnSetArgs` 中读取的参数无需标记。

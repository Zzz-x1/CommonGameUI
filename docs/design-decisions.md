# UI 管理框架设计文档

2026-12-24 更新。实例预热见[第 48 节](#48-资源预加载与实例预热)。新版设计见[第 47 节](#47-内核与更新机制重写)，工作顺序和验收见[内核重写实施计划](kernel-rewrite-plan.md)。已发布版本的用法见[用户文档](site/index.md)。历史版本验收保留其当时状态。

## 目录

1. [约束与范围](#1-约束与范围)
2. [概念与职责](#2-概念与职责)
3. [API 场景与归属](#3-api-场景与归属)
4. [待定设计与调研](#4-待定设计与调研)
5. [版本开发文档入口](#5-版本开发文档入口)
6. [当前实际契约](#6-当前实际契约)
7. [V2 生命周期契约](#7-v2-生命周期契约)
8. [V3 功能覆盖方向](#8-v3-功能覆盖方向)
9. [V4 候选范围与 USN 对照](#9-v4-候选范围与-usn-对照)
10. [V5 实现与后续候选](#10-v5-实现与后续候选)
11. [动画能力](#11-对比-usn-补齐动画能力2026-10-02)
12. [资源迭代与 USN 覆盖](#12-下一版候选与当前-usn-覆盖结论2026-10-02)
13. [Godot 客户端](#13-星庭远征完整重建客户端-demo2026-10-03已确认)
14. [Unity 适配与 Demo](#14-unity-适配与原生-demo2026-10-03)
15. [框架审核](#15-框架代码审核)
16. [中英文用户文档](#16-中英文用户文档2026-10-05)
17. [引擎生命周期绑定](#17-引擎生命周期绑定2026-10-05)
24. [关闭后实例缓存](#24-关闭后实例缓存2026-10-07已确认)
25. [Modal 显示与遮罩首帧](#25-modal-显示与遮罩首帧2026-10-07)
26. [Context 默认遮罩](#26-context-默认遮罩2026-10-07已确认)
42. [容器状态、页面焦点与 MVVM 绑定](#42-容器状态页面焦点与-mvvm-绑定)
43. [游戏 UI 场景覆盖评估](#43-游戏-ui-场景覆盖评估)
44. [MVVM 自定义控件输入与回调](#44-mvvm-自定义控件输入与回调)
45. [MVVM 属性绑定的刷新时机](#45-mvvm-属性绑定的刷新时机)
46. [MVVM 内置控件的声明式适配](#46-mvvm-内置控件的声明式适配)
47. [内核与更新机制重写](#47-内核与更新机制重写)
48. [资源预加载与实例预热](#48-资源预加载与实例预热)
49. [窗口操作与生命周期归属](#49-窗口操作与生命周期归属)

## 阅读约定

- **已确认**：用户明确提出或确认的要求，后续工作必须遵守。
- **建议**：设计候选，不代表已获用户确认。
- **待定**：尚不能作为实现依据的具体契约或语义。

第 1–5 节保留设计阶段的概念与候选；第 6 节起按版本记录实现与验收，历史记录不代表最新 API。当前用法见[用户文档](site/index.md)，实际签名以源码为准。新决定更新本文并同步相关指南。

## 1. 约束与范围

### 1. 目标（已确认）

基于 C# 的渲染无关 UI 管理框架，可集成到使用 C# 的游戏引擎。开箱即用、简单易上手、API 简洁，支持快速原型、复杂项目与高扩展性。

**仅支持单线程使用。** 框架从创建到销毁只在所属 UI 线程上运行。异步操作可以跨帧，多条请求可以同时等待，所有框架调用仍由同一 UI 线程执行。多线程使用和线程安全不属于设计、验收或缺陷审查范围。详见[第 47.2 节](#472-内核架构与执行时序)。

新引擎需要相应适配器，不能承诺未经适配即可运行。

长期 Demo（已确认）：Godot 项目作为本工程持续维护的 Demo，也是实际验证/测试载体。Demo 随框架已实现功能更新迭代，不是一次性验证项目，维护范围不限于 V1。初版已创建于 `Demo/Godot`，采用 Godot 4.7.2 .NET。V1 交付安排维护在 V1 开发文档。

Demo 美术方向（已确认，2026-10-03）：按用户批准的重建计划，当前 Demo 为原创中文奇幻二次元客户端「星庭远征」，采用浅色面板、金色装饰、六名角色立绘与幻想背景，替代此前 Kenney Adventure 木框方案。素材及字体来源集中于 Demo 的 Assets/SOURCES.md，样式集中于 Themes/Client.tres，不进入渲染无关核心契约。此前版本章节中的旧场景、素材与验收属于历史记录，当前实施见第 13 节。

版本管理（已确认，2026-10-02）：工程初始化本地 Git 仓库，后续修改完成并执行适用验证后自动提交相关代码、Demo 与文档。提交前检查变更范围和暂存内容；构建产物、工具、缓存及截图输出不入库。阶段性提交必须如实记录未完成/未验证状态。当前仅管理本地仓库，远程推送或改写历史需另有用户授权。

设计演进规范（已确认，2026-10-02）：发现功能设计存在缺陷或不合理时，优先提出解决方案并重构，不以围绕原设计局部修补为默认路线。所有改动不考虑历史版本兼容，可以直接调整或删除旧类型、API 和行为；不引入兼容层、旧入口转发、双轨钩子或旧行为开关。重构须同步迁移工程内调用方、生成器、适配器、Demo、测试和文档，保持新设计完整可验证。此规范不取消原始异常传播、资源清理及用户已确认的其他要求。

代码简洁规范（已确认，2026-10-02）：始终保持代码逻辑简洁清晰，后续所有开发按此要求执行。用明确的类型、资源结构、生命周期和直接的业务流程实现功能，以适用测试保证正确性；不堆叠重复检查、保底分支、无实际用途的抽象或诊断代码。正常 Demo 不捕获和手工处理运行异常，不包装异常、不自定义错误退出或降级；同步错误直接抛出，异步任务必须被观察并让原始异常直接交给宿主报错。测试断言与预期异常验证集中在测试代码，不混入业务。框架必要的日志与失败清理仍按原始异常契约执行；这不是取消异步观察或吞掉错误。

场景驱动与避免过度设计（已确认，2026-10-02）：所有功能设计必须从游戏开发中实际可能使用的场景出发，禁止凭空编造需求、为展示 API 倒推业务场景，或为理论完整性与假想扩展增加功能。设计顺序为：具体游戏业务流程与预期行为 → 现有能力能否满足及缺口 → 框架还是项目应承担职责 → 最小必要 API → 对应业务 Demo 与适用验证。场景可以来自用户需求、本工程实际业务流程或可核对的成熟项目实践，不要求已经上线，但推测不能表述为事实。现有能力或简单项目代码足以表达的需求，不另建框架机制；涉及资源、生命周期、输入和异常一致性的真实公共缺口，则由框架负责。

成熟方案用于核对处理方式和取舍，不把其功能清单直接变成本工程需求。没有充分场景支撑的功能暂缓，不先增加通用策略系统、扩展接口或版本承诺。“支持复杂项目”不等于提前实现所有可能操作，“完整栈流程”也不等于理论栈操作全集。待定建议不自动纳入实现范围；所有新旧候选都适用本规范。

错误责任边界（已确认，2026-11-23）：不对任何用户使用导致的错误进行兜底。审查与实现以调用方遵守已公开契约为前提；不得因非法参数、错误配置、释放后继续使用或超出支持范围的类型而增加自动纠正、默认值、重试、降级或防御性兼容逻辑。错误直接暴露；框架在合法使用中的资源所有权、必要清理与原始异步异常传播仍须满足既有契约。不能将误用触发的问题直接列为需要扩展框架的设计缺陷。

### 2. 模型与 API（已确认）

- 框架以层级节点 Node 建模，业务类可以使用 InventoryView 等名称。
- Container 是 Node，通过继承扩展不同能力的节点类型。
- 不强制业务 UI 继承 Page、Sheet、Modal 三种基类。
- 具体容器直接提供操作，不暴露 Navigation / Selection 中间对象。
- SwitchAsync 只属于 Tab 容器；通用基类不能集中暴露所有操作。
- 通过类型契约排除不支持的操作，不制造 Push / Switch 混合语义。
- 不提供 HUD、Content、Overlay 等默认节点、层级预设或固定枚举。
- 项目自行定义节点名称与结构，后续可以通过编辑器配置。
- 框架默认包含结构性 Root，不创建项目业务节点；当前通过 UIContext.Root 获取。

### 3. 工具范围

**已确认**：可引入 Source Generator 减少编码；当前不引入 Analyzer、专门诊断分析系统或编译期诊断功能，待框架完善后再考虑。

**建议**：生成器优先自动注册及类型化调用，后续考虑引用、绑定和订阅生成。生成代码调用核心统一逻辑，保留手写入口；通过类型契约或显式声明识别节点，不依赖 View / Node 后缀。

诊断延期不取消运行时异常、基础日志及正确性测试。编辑器配置格式和实现尚未确定。

异步范围（已确认，2026-10-02）：不滥用异步方法。纯构造、注册、查询、配置和即时状态修改采用同步 API；需要等待资源、生命周期、转场、弹窗结果或清理时才使用异步契约。方法仅转发下层任务时直接返回 Task，不额外使用 async/await，不用 Task.Run 包装即时操作，不用 Wait/Result/GetAwaiter().GetResult 将异步操作伪装成同步 API（Demo 的帧入口观察已完成任务的结果除外）。

### 4. 异常与日志（硬性要求）

用户原话：

> 遇到问题直接抛出原始异常和打印日志，禁止做任何保底跳过，隐藏错误

适用于核心、适配器及生成代码：

- 记录失败上下文并传播原始异常。
- 捕获后使用 `throw;`，保留原始堆栈；禁止 `throw ex;` 或统一异常包装。
- 禁止吞异常、静默跳过、默认值保底、占位替代、自动降级或伪造成功。
- 禁止隐式自动重试，业务需要时由业务显式实现。
- 异步失败必须可被调用方观察，不能遗失内部任务异常。
- 必要清理仍执行；清理失败必须暴露，不能覆盖或隐藏原始失败。
- 非法状态直接抛明确异常。
- 日志包含节点类型、实例标识、操作与生命周期阶段，避免重复记录同一异常。

用户取消可以是业务结果，技术失败不能转换为用户取消。调用取消应明确传播取消状态。

主操作与清理同时失败使用 UIFailure.GetSecondaryExceptions 暴露附加原异常，详见第 7 节。

### 5. 范围建议

核心管理节点、层级、生命周期及容器流程；控件、布局、绘制及命中测试由后端负责，具体引擎类型不进入核心契约。

优先管理逻辑跨引擎复用。统一界面文件跨引擎显示需要统一控件、布局、字体、样式与资源格式，尚未确认纳入范围。MVVM、绑定、DI 建议可选。

## 2. 概念与职责

已确认方向与具体实现分开描述。类型名称、成员、状态及运行时规则尚未定稿。

### 1. 类型关系与运行时结构

Container 是 Node，能力通过派生类型扩展。候选继承关系：

```text
UINode
├── InventoryView（业务类示例）
└── ContainerNode
    ├── StackContainerNode
    └── TabContainerNode
```

继承决定类型能力，运行时父子关系决定实例归属。InventoryView 可以包含 TabContainerNode 子节点，不必继承 TabContainerNode。

### 2. Node（节点）

**定义（已确认）**：框架管理 UI 的基础概念，参与层级结构，可以派生出提供不同能力的类型。

**职责（建议）**：实例身份、父子关系、公共生命周期、节点状态、自身数据及资源所有权。

**边界（建议）**：普通 Node 不提供所有导航操作，不负责 GPU 绘制。可以承载实际界面，也可以仅组织子节点；不要求每个按钮或文本都成为管理节点。

父节点退出对子节点的影响、重挂载和状态传播规则待定。

### 3. View（业务命名）

**定义（已确认）**：业务类的命名方式，如 InventoryView、SettingsView；在框架内部仍是 Node，不是另一套基础模型。

**职责（建议）**：业务数据展示、交互和生命周期逻辑，组合业务需要的子节点或容器。

**边界**：View 后缀不决定能力，不作为生成器识别依据；不必另设 UIView 核心基类。

### 4. ContainerNode（容器节点）

**定义（已确认）**：一种 Node，通过派生容器类型提供不同子节点管理能力。

**职责（建议）**：容器共享的子节点管理、操作协调及挂载接入；具体类型管理自己的流程与状态。

**边界（已确认）**：不能集中暴露所有操作，不暴露 Navigation / Selection 中间对象。公共成员及是否需要独立 ContainerNode 基类待定。

### 5. StackContainerNode（栈式容器）

**定义**：提供栈式进入与返回能力的容器，名称为候选。

**职责（建议）**：直接提供 PushAsync 和出栈操作，维护历史与当前项，协调进入、退出、转场和恢复。

**边界**：不提供 Tab 的 SwitchAsync。历史顺序与 Children 归属分别记录，不能以全部子节点顺序替代历史。

出栈名称、历史项保存形式、实例保留与多层返回规则待定。

### 6. TabContainerNode（标签容器）

**定义（已确认方向）**：具有 Tab 切换能力的容器；SwitchAsync 仅属于此类型。

**主要工作流（已确认偏好）**：类似 UMG WidgetSwitcher 的使用方式，优先使用父 View 资源中内嵌的页面。父资源实例化后绑定既有页面对象，切换时复用，不能再次加载或克隆页面。

**项类型与名称（已确认）**：Tab 页面可以只是基础 Node，不要求具体业务 View 实现。TabContainer 必须提供 `SwitchAsync(string name)`，按当前容器内的项名称定位并切换；泛型调用可以保留为可选便利方式，不能成为唯一入口。

名称规则建议：使用容器局部唯一的项名称，不是资源路径或全局节点查找路径；显式绑定名称，也可由项目配置指定。名称比较规则尚待确定；找不到名称、重复注册或归属冲突直接抛异常并打印日志，不回退到首项或其他项。同类型多个基础 Node 以名称区分，泛型调用不能隐式挑选第一个。

**职责（建议）**：维护内嵌切换项及当前项，直接提供 SwitchAsync，协调旧项退出与新项进入，不建立栈式历史。运行时通常只显示一个当前项；有转场时两项是否暂时同时显示仍需约定。

**边界**：不通过运行时模式变成栈式容器。主要能力是切换已绑定项，不承担通用资源加载器角色。独立资源动态 Tab 是后续扩展候选，不作为 V1 默认路径。页面声明、初始项、重复切换和状态保留规则待定。

### 7. Hierarchy（逻辑层级）

**定义**：运行时节点实例的父子结构，UIHierarchy 为候选管理名称。

**职责（建议）**：维护归属、查询与组合，并约束单父归属及无循环结构。

**边界**：不等于类型继承、历史或显示顺序，不必镜像引擎控件树。

### 8. Root / Context（根与上下文）

**Root 定义（已确认）**：框架默认包含的结构性根节点，用户可通过 API 获取，作为项目节点层级的起点。候选获取形式为 `ui.Root`，具体名称尚未定稿。

**Context 定义（建议）**：节点层级所需的运行环境。默认存在 Root 不表示已经确认全局静态单例、多上下文或额外 Root 创建能力。

**职责（建议）**：实例注册、后端服务、作用域与统一退出入口。

**边界（已确认）**：不能自动创建 HUD、Content、Overlay 等项目节点。根和上下文是否合并、Root 所支持的公共操作、初始化/销毁时机及具体名称待定；不能因 Root 存在而在其上暴露所有容器操作。

### 9. 后端显示对象与 Adapter

**显示对象**：后端真实创建的显示实例，例如 GameObject、VisualElement、Godot Control、GObject；这些不进入核心依赖。

**Adapter 职责（建议）**：把管理请求转为后端创建、挂载、显隐、排序、交互、焦点及销毁操作，接入宿主线程调度。

**边界**：后端负责控件、布局、绘制和命中测试；适配器不重新定义导航语义。接口和后端能力差异处理待定。

初始化便利 API（已确认方向，2026-10-02）：引擎适配层封装重复的服务构造、显示句柄包装与挂载初始化，减少接入代码；保留底层 API 供自定义。封装不向纯核心引入引擎类型，不自动创建项目节点，不改变容器能力或异常传播规则。Godot 首版便利 API 的具体实现见第 6 节。

### 10. Mount Target（挂载目标）与显示顺序

**挂载目标（建议）**：显示对象实际放置的位置。是否允许与逻辑父节点分离尚待确认。

**显示顺序**：真实绘制的前后关系，由适配器执行项目排序配置。

**边界**：归属决定管理关系，挂载决定显示位置，排序决定遮挡。不能用导航历史隐式替代这三个概念。

### 11. 生命周期、可见与激活

**生命周期（建议）**：实例从创建到销毁的管理过程。

**可见**：是否参与显示。**激活（建议）**：是否参与当前交互。被覆盖不自动等于销毁。

**职责边界（建议）**：容器协调时序，Node 承载公共生命周期，Adapter 应用后端状态。状态表、回调、关闭与销毁区别、父状态传播待定。

### 12. 模态、焦点与转场

| 概念 | 定义 | 建议职责与边界 |
| --- | --- | --- |
| 模态 | 阻断指定范围其他 UI 交互的显示行为 | 不天然等于全局最高层或栈式历史 |
| 焦点 | 键盘/手柄等输入的当前目标 | 核心协调交接与恢复，适配器实施后端操作 |
| 转场 | 进入、退出或切换的可等待显示过程 | 容器协调完成状态，后端执行显示变化 |

弹窗结果、模态能力的类型归属、焦点范围、转场接口待定；当前不新增已确认的 ModalContainer 类型。

### 13. 创建与资源概念

| 概念 | 定义与建议职责 | 边界 |
| --- | --- | --- |
| 注册描述 | 节点类型与创建配置的关联 | 不等于活跃实例 |
| 工厂 | 创建节点及接入依赖 | 不假设无参构造；DI 可选 |
| 资源提供方 | 加载、持有、释放后端资源 | 资源与节点不是同一对象，所有权待定 |
| 实例引用/句柄 | 定位具体运行实例 | 多实例不能仅以类型定位；是否另设句柄类型待定 |
| 缓存 | 为复用显式保留实例或资源 | 不是失败兜底，默认策略待定 |

### 14. Source Generator 与项目配置

**Source Generator**：编译时减少重复编码的工具，不是运行时管理器。生成代码复用核心规则，范围见 [约束与范围](#1-约束与范围)。

**项目配置**：项目定义的节点名称、类型、结构及显示/资源配置。后续编辑器可以生产此配置，但不改变类型能力约束；格式及加载流程待定。

## 3. API 场景与归属

以下是调用形态草案，不是现有实现；签名、初始化和返回值待定。已确认：具体容器直接提供操作，SwitchAsync 只属于 Tab，不出现 Navigation / Selection 中间对象。

### 1. 操作归属

| 类型 | 候选 API | 状态 |
| --- | --- | --- |
| Node | 公共生命周期成员 | 范围待定 |
| ContainerNode | 共享子节点管理成员 | 不集中暴露全部操作 |
| StackContainerNode | PushAsync、PopAsync | 直接栈操作方向已确认，出栈名称待定 |
| TabContainerNode | SwitchAsync | 已确认只属于 Tab 类型 |
| 独立显示/弹窗能力类型 | OpenAsync、ShowDialogAsync 等 | 类型归属待定，不放入万能基类 |

### 2. 栈式导航

项目提供强类型的栈容器引用：

```csharp
await stack.PushAsync<InventoryView>(inventoryArgs);
await stack.PushAsync<ItemDetailsView>(itemArgs);
await stack.PopAsync(); // 返回背包，出栈命名待定。
```

stack 不提供 SwitchAsync。历史和实例复用的精确规则待定。

### 3. Tab 切换

所有 Tab 都按容器内已绑定的名字切换。同一个 View 类型可用于多个项。

```csharp
await tabs.SwitchAsync("Graphics");
await tabs.SwitchAsync("Audio");
```

Graphics / Audio 是项目绑定的容器内项名称，相应页面可以只是基础 Node。无需为调用切换而定义空的业务 View 类。

tabs 不提供 PushAsync。项声明和初始项规则待定。

### 4. 节点组合

```text
项目定义的栈容器
└── InventoryView
    └── 项目定义的 Tab 容器
        ├── EquipmentView
        └── MaterialsView
```

外部栈负责背包进入与返回，内部 Tab 负责标签切换。能力分别属于不同对象，不存在同一对象上的 Push / Switch 混合语义。父节点退出对子树的影响需要统一生命周期规则。

### 5. 业务命名

```csharp
public partial class InventoryView : UINode<InventoryArgs>
{
}
```

仅示意 View 与 Node 的关系；是否提供泛型 Node 待定。生成器按契约识别身份，不按名称后缀。

### 6. 暂不定稿的 API

独立多实例显示、弹窗结果、关闭实例、节点查找、挂载覆盖及初始化注册，在能力归属明确后再设计。不得重新引入通用容器同时公开所有操作的旧草案。

## 4. 待定设计与调研

### 1. 待定契约

| 主题 | 需要确定的问题 |
| --- | --- |
| 类型体系 | 命名、公共成员、继承扩展规则 |
| 层级 | 单父归属、循环检测、重挂载、查询与身份 |
| 生命周期 | 打开/关闭/销毁区别、回调与提交顺序、父子处理 |
| 状态 | 可见、激活、被覆盖及父状态传播 |
| Stack | 历史形式、Push/Pop 时序、出栈命名、多层返回、重复进入 |
| Tab | 项声明、创建、重复切换、数据更新与保留 |
| 其他容器 | 独立多实例显示、弹窗与结果能力的类型归属 |
| 异步 | 并发排序、跨容器并行、重入、取消与作用域退出 |
| 资源 | 所有权、预加载、销毁、缓存与预算 |
| 后端 | 挂载、排序、线程调度、适配契约 |
| 输入与转场 | 阻断范围、返回、焦点恢复、可等待转场 |
| 失败传播 | 主操作和清理同时失败的完整暴露协议 |
| 工具链 | C#/.NET 目标、引擎生成器兼容性 |
| 编辑器 | 项目节点配置、强类型引用、加载格式 |

### 2. 候选功能与验证

基础功能候选：注册与工厂、实例管理、生命周期、栈导航、Tab 切换、模态结果、排序、输入、异步取消、转场、资源、显式缓存、作用域退出、订阅清理、基础日志、无引擎测试。这不意味着全部进入同一个基类。

建议验证：重复请求、加载中关闭、加载/转场失败、嵌套模态焦点恢复、缓存旧订阅、外部线程调度、后端意外销毁、父节点退出、清理同时失败。失败必须可观察，不能以保底跳过通过测试。

### 3. 建议实施顺序

1. 明确节点、容器类型、生命周期及失败契约。
2. 内核、基础日志、假后端及行为测试。
3. 自动注册与类型化 API 生成器。
4. 完整适配器、模板及运行示例；节点配置属于示例项目。
5. 第二个不同架构后端，验证核心独立性。
6. 按需扩展缓存、绑定、输入、编辑器与生成能力。
7. 框架完善后再考虑诊断工具和 Analyzer。

建议验收目标：快速运行栈导航和 Tab 示例；直接容器调用；业务命名自由；不修改核心即可接新后端；核心流程与失败路径可在普通 .NET 环境验证。

### 4. 调研参考

调研日期：2026-10-02。依据官方文档或项目仓库，未做集成实测。版本可能变化，实现前重新核验；参考方案不是既定依赖。

| 方案 | 借鉴点 | 来源 |
| --- | --- | --- |
| UnityScreenNavigator | 容器、历史、转场与异步生命周期 | [仓库](https://github.com/Haruma-K/UnityScreenNavigator) |
| QFramework UIKit | 简洁调用、类型化数据及代码生成工作流 | [文档](https://qf.readthedocs.io/en/latest/QFramework_v1.0_Guide/03_toolkits/06_uikit.html) |
| CommonUI | 激活、输入、焦点、显示栈和转场 | [激活控件](https://dev.epicgames.com/documentation/unreal-engine/API/Plugins/CommonUI/UCommonActivatableWidget)、[栈](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/CommonUI/UCommonActivatableWidgetStack)、[转场](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/CommonUI/UCommonAnimatedSwitcher)、[输入](https://dev.epicgames.com/documentation/en-us/unreal-engine/commonui-input-technical-guide-for-unreal-engine) |
| FairyGUI | 跨引擎工作流、组件、转场、虚拟列表；候选后端 | [仓库](https://github.com/fairygui/FairyGUI-unity) |
| NoesisGUI | Framework/Integration API 边界 | [文档](https://www.noesisengine.com/docs/Gui.Core.WPFComparison.html) |
| UI Toolkit | 后端已有绑定与焦点能力 | [绑定](https://docs.unity.com/en-us/engine/6000.5/manual/uitoolkits/uielements/uie-data-binding) |
| Avalonia | 绑定、模板与开发体验，诊断后续参考 | [文档](https://docs.avaloniaui.net/) |
| Dear ImGui | 核心、平台及渲染后端分离 | [后端文档](https://github.com/ocornut/imgui/blob/master/docs/BACKENDS.md) |

UnityScreenNavigator 没有固定 HUD/Content/Overlay 全局层：容器位于 Unity 显示树中，可嵌套；容器之间依赖 Unity 排序，容器内部管理自己的历史或堆叠。转场可指定 Rendering Order，最新 Modal 在前。Page/Sheet/Modal 是行为分类，不是固定全局渲染层。

CommonUI 同样提供栈式返回和动画切换，不能仅凭显示栈推断持久化路由历史或销毁页面重建协议。

优先借鉴 UnityScreenNavigator 的操作时序、CommonUI 的输入与激活、QFramework 的开发体验；本框架使用 Node 及派生容器，不复制三类业务视图体系。

### 5. 内嵌 Tab 资源工作流（建议）

已确认偏好：Tab 更倾向直接使用父 View 资源中内嵌的页面，类似 UMG WidgetSwitcher 的使用体验，设计时通过显隐预览。内嵌绑定是主要路径；独立资源动态创建仅保留为后续扩展候选，不是 V1 默认路径。不是所有节点都要求独立资源。

内嵌方式建议流程：父资源实例化后，根据显式声明/引用绑定已有子页面，创建或关联其逻辑 Node，注册到 TabContainer，然后按明确默认项统一设置显示和交互状态。SwitchAsync 复用绑定实例，不再次加载或克隆。编辑器预览显隐不隐式决定运行时当前项。

页面绑定/初始化只执行一次；每次切换执行进入/退出，默认保留数据状态。绑定时不通过后端引擎 Enter/Ready 自动判定框架激活，也不扫描任意控件作为页面。引用缺失、重复身份或归属冲突直接记录并抛错。

资源所有权建议：父资源拥有内嵌显示对象，框架管理子 Node 的状态和订阅清理。最终显示树销毁由后端按父资源统一执行，避免对子资源重复卸载/释放。单独移除内嵌页面的能力和生命周期精确顺序待定。

建议的候选绑定为 `tabs.Bind("Equipment", existingNode)` 后调用已确认的 `tabs.SwitchAsync("Equipment")`，或为有业务类型的项提供泛型便利入口。Bind 名称、是否异步及输入类型尚未定稿。existingNode 可以是基础 Node；后端具体显示对象不进入纯核心，适配层负责绑定或构造显示句柄。

UnityScreenNavigator 对照：所核对的 SheetContainer 源码公开 Register 接收资源键，LoadSheet 调用 Instantiate；没有直接接收已有 Sheet 实例的注册入口。PreloadedAssetLoader 提供已持有的资源引用，不能据此当成现有实例接管机制。来源：[SheetContainer](https://raw.githubusercontent.com/Haruma-K/UnityScreenNavigator/master/Assets/UnityScreenNavigator/Runtime/Core/Sheet/SheetContainer.cs)、[PreloadedAssetLoader](https://raw.githubusercontent.com/Haruma-K/UnityScreenNavigator/master/Assets/UnityScreenNavigator/Runtime/Foundation/AssetLoader/PreloadedAssetLoader.cs)。

## 5. 版本开发文档入口

V1 范围建议、默认规则、开发阶段及验收标准统一维护在 [V1 开发文档](v1-development.md)。本设计文档维护通用概念与已确认约束，不重复保存版本开发清单。

用户已指定 V2 主要补全生命周期相关能力，开发范围、阶段、迁移与验收集中维护在 [V2 开发文档](v2-development.md)。V2 已完成，具体生命周期契约见第 7 节，容器与适配器公共入口见第 6 节。

## 6. 当前实际契约

本节记录实现采用的契约，不表示把所有历史草案改为用户已确认要求。前文尚未定稿的示例用于解释概念；使用代码以本节和工程 README 为准。

| 对象 | 已实现 API 与责任 |
| --- | --- |
| UIContext | 构造时创建唯一实例 Root；提供 Register<T>、工厂注册和 DisposeAsync；没有全局静态实例 |
| UINode / UINode<TArgs> | Id、Name、Parent、Children、Context、Element、State、Lifetime；AttachAsync、GetChild、DisposeAsync；可选类型化参数 |
| ContainerNode | 容器共享异步操作控制，不公开 Push / Switch / Open |
| PanelContainerNode | OpenAsync<T>(args = null, playAnimation = true, cancellationToken = default)、TryGet<T>、CloseAllAsync。注册模式决定容器内 Single/Multiple，窗口引用负责隐藏、显示和关闭 |
| StackContainerNode | PushAsync<T>(args = null, playAnimation = true, cancellationToken = default)、PopAsync、PopToAsync、CloseAllAsync、Current、History。覆盖保留，返回恢复原实例，移除项按配置缓存或销毁 |
| TabContainerNode | BindAsync(name, node, embeddedElement, token)、SwitchAsync(name, playAnimation = true, cancellationToken = default)、Items、CurrentName；仅绑定既有项 |
| ModalContainerNode | OpenAsync<T>、CloseAllAsync()、CloseToAsync(target)、ShowDialogAsync<T,TResult>；单步关闭或一次返回下层实例，持有输入并恢复焦点；ConfigureBackdrop、RequestDismissAsync、CurrentBackdrop 管理遮罩 |
| DialogNode<TResult> | 可选结果契约，Complete(result)；普通模态窗口仍可为一般 UINode，不要求继承此类 |
| GodotUIElement | owned 动态场景与 borrowed 内嵌 Control 句柄；显隐、输入、排序及按所有权销毁 |
| Source Generator | UIResource 特性生成模块注册、容器直接调用、类型化参数及弹窗结果便利 API |

所有实际转场操作均支持默认 true 的 playAnimation，准确签名和选择配方契约见 10.6。

NodeState 为 Detached、Initializing、Ready、Disposing、Disposed；可见和交互是独立的局部状态，经祖先状态及输入拥有者计算有效状态。生命周期已重构为第 7 节中的前置/完成、状态通知及处理器契约，旧 OnEnterAsync/OnExitAsync 已删除。容器内部执行进入/退出，业务使用相应容器 API，不公开万能节点导航入口。

名称采用 StringComparer.Ordinal；Tab 项容器内唯一，未知名、重复名、重复切换当前项、泛型匹配多项直接抛错。Node 子节点允许同类型多实例，GetChild(name) 必须唯一，否则抛错，关闭使用具体实例。

同容器结构操作 FIFO 排队；生命周期中请求当前操作容器或祖先仍直接抛错。销毁取消进行中的操作，等待其协作结束，然后按逆序销毁子树。生命周期内销毁当前操作所属节点或祖先直接报错以避免等待自身。回调和自定义资源加载器必须配合 CancellationToken。

故障后执行一致性清理并重新抛出原异常，不把清理当成业务成功或降级。额外清理异常保留在主异常 Data 的 UIFramework.SecondaryExceptions 中，提供 UIFailure.GetSecondaryExceptions 获取，单独记录日志；主异常不包装，使用 throw 或 ExceptionDispatchInfo 保留原堆栈。

Godot owned 场景通过 QueueFree 延迟到引擎帧末物理释放；逻辑清理任务完成表示已结束管理并请求释放。立即重新绑定同一借用挂载时须先等待引擎处理已排队释放的子场景，不能把仍在树中的待释放控件当作新的内嵌资源。

Godot 调用必须在场景线程；GodotUIHost.VerifyAccess 校验，初版不自动跨线程调度。场景加载采用同步 ResourceLoader.Load；异步接口表达可等待生命周期和取消协议，不宣称已经实现后台资源加载。隐藏页面不会自动停掉业务任务，业务订阅和任务由生命周期回调及 Lifetime 管理。

Root 无具体引擎显示对象，不自动创建项目容器。Demo 自行在 Root 下附加菜单、场景、卡片及模态节点。资源文件、样式和控件是后端能力，未引入统一跨引擎资源格式。

Godot 初始化便利 API（2026-10-02 已实现）：

| API | 职责 |
| --- | --- |
| GodotUI.Create(owner, loader?, logger?) | 从已进入场景树的 Godot Node 构造宿主、默认场景加载器及日志服务，返回 UIContext；可显式替换加载器/日志，不注册业务类型、不自动创建项目容器 |
| parent.CreateContainerAsync<T>(name, mount, token) | 创建指定 ContainerNode 派生类型并挂载到已有 Control；支持自定义派生容器，名称与层级由项目指定 |
| node.AttachToAsync(parent, name, control, token) | 将已有逻辑节点绑定到已有 Control，直接返回核心 AttachAsync 的初始化任务，不另建异步状态机或返回已有节点，适合自定义构造/依赖注入 |
| tabs.BindAsync(name, pageControl, token) | 自动创建基础 UINode，绑定既有内嵌 Control；不加载或克隆 |
| tabs.BindAsync(name, node, pageControl, token) | 为内嵌页面绑定项目提供的逻辑节点 |
| node.GetControl() / GetControl<T>(path) | 获取节点显示 Control 或指定路径的类型化子控件，避免业务重复转换显示句柄 |

上述扩展方法只在 Godot 适配器中提供。Create 应从场景线程调用；显示 Control 必须仍有效并在场景树中，核心继续验证节点状态、归属、并发与取消。AttachToAsync、CreateContainerAsync、Control 版 BindAsync 使用 borrowed 所有权，逻辑节点销毁不会释放父场景中的 Control。项目自行创建且需由框架释放的显示根仍显式使用 `new GodotUIElement(control, owned: true)` 配合底层 AttachAsync。挂载失败仍执行核心清理并原样抛出；重复项、缺失控件或类型不匹配均报错，不隐式选择其他控件。创建的 UIContext 必须由调用方 DisposeAsync，便利 API 不隐藏任务观察或自动销毁流程。

AttachToAsync / BindAsync / CreateContainerAsync 保留可等待契约，是因为挂载会执行可异步的 OnInitializeAsync，失败时还要等待清理；并非仅包装 Control 就必须异步。CreateContainerAsync 需要等初始化成功后才能返回新容器；AttachToAsync 与 Control 版 BindAsync 只直接转发核心任务。当前不新增仅适用于部分节点的同步 Attach/Bind 旁路，以免跳过生命周期或遇到异步初始化时隐式阻塞。

### 生命周期完整性审查（2026-10-02）

V1 审查发现前后阶段、原因、稳定激活和处理器组合缺失，且完成时序先于容器提交。V2 已重构这些职责，以下保留调研来源。

官方源码对照：[IPageLifecycleEvent](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/IPageLifecycleEvent.cs)、[IModalLifecycleEvent](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Modal/IModalLifecycleEvent.cs) 区分 Will/Did 与 Push/Pop；[ISheetLifecycleEvent](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Sheet/ISheetLifecycleEvent.cs) 提供 WillEnter/DidEnter、WillExit/DidExit。Will、Initialize、Cleanup 使用协程或可选 Task，Did 为同步 void。[Page](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/Page.cs) 还支持 AddLifecycleEvent/RemoveLifecycleEvent 和处理器优先级。此调研核对源码，未集成运行 UnityScreenNavigator。


## 7. V2 生命周期契约

本节记录 V2 实现选择，属于实际契约；用户已确认的约束优先。删除 V1 覆写点，不提供兼容层。未增加 OnInitialized/OnDisposed：初始化任务和销毁任务本身表达完成，暂时没有独立通知场景。

### 7.1 阶段与职责

| Node 覆写 | 处理器方法 | 职责 |
| --- | --- | --- |
| OnInitializeAsync(token) | InitializeAsync(node, token) | 每实例一次；取得引用、订阅和初始化子节点 |
| OnEnteringAsync(context, token) | EnteringAsync(context, token) | 每次显示前准备，之后执行进入转场 |
| OnEntered(context) | Entered(context) | 容器提交后的同步通知 |
| OnExitingAsync(context, token) | ExitingAsync(context, token) | 正常退出显示前准备，之后执行退出转场 |
| OnExited(context) | Exited(context) | 显示退出提交后的同步通知，不代表已销毁 |
| OnActivated(context) | Activated(context) | 有效业务激活恢复 |
| OnDeactivated(context) | Deactivated(context) | 有效业务激活失去 |
| OnVisibilityChanged(context) | VisibilityChanged(context) | 有效显隐改变 |
| OnDisposeAsync() | DisposeAsync(node) | 最终清理；包括部分初始化失败，不模拟正常退出 |

仅准备、转场、初始化与清理可等待。同步阶段没有 Async 镜像，普通同步处理器返回 Task.CompletedTask 即可。

### 7.2 上下文与状态

`LifecycleContext` 不可变，含 Node、Container（可空）、Reason、Source/Target（可空）和 IsFirstEnter。原因枚举为 Initialization、Open、Show、Hide、Push、Covered、Switch、Return、Close、Modal、Ancestor、Disposal；Show/Hide 在 V3 加入，不包含项目层级名称。IsFirstEnter 在本次上下文创建时取值；节点提交显示后 HasEntered 为 true，完成通知失败也不重置。首次 Tab 显示与再次显示均为 Switch，用 IsFirstEnter 区分。

`StateChangeContext` 含 Operation、Node、Previous/Current。直接参与操作的源/目标保留各自原因；后代因祖先变化使用 Ancestor；模态造成其他节点激活变化使用 Modal。初始化和销毁可无 Source/Target。

- IsVisible 是本地显示意图与祖先可见的合成结果，转场可有临时显示。
- IsActive 是已提交可见、本地激活意图、祖先激活和模态输入范围的合成结果，尚未提交的转场不改变业务激活。
- IsInteractive 进一步包含本节点和祖先的临时输入锁，表示后端实际输入资格。
- 临时输入锁不会发 Activated/Deactivated；稳定状态变化在提交点发布。转场期间显隐查询可能反映临时显示状态，Current/History 仍是此前提交状态。

状态通知先提交整棵树的有效状态快照，然后发通知：失去按后序（兄弟按挂载逆序），每节点先 Deactivated 后 VisibilityChanged(false)；获得按前序（兄弟按挂载顺序），每节点先 VisibilityChanged(true) 后 Activated。只通知实际变化。父隐藏不会重跑子节点初始化、Entering/Entered 或动画；未选中 Tab 不重复失活。结构性容器初始化完成可激活，Root 从构造时就可见/激活。

父 View 初始化中可以选中内嵌 Tab，其局部进入已提交，但有效可见/激活仍受尚未显示的父 View 限制；父 View 显示时才传播有效状态通知。

### 7.3 容器提交与失败边界

统一顺序：操作守卫 → 捕获模态原焦点（如适用） → 临时输入锁 → 前置回调与转场 → 检查取消 → 提交 Current/History/显隐与模态输入所有者/焦点 → 解除临时锁 → 状态变化通知 → 源 Exited → 目标 Entered → 解除守卫。通知中能查询提交状态和可交互性，但不能修改层级或重入操作。

Panel 独立打开/关闭，V3 增加单实例与隐藏恢复；Stack Push 将旧项退出并保留，新项入历史，Pop 移除栈顶并以 Return 恢复旧实例，PopTo 一次返回更早实例；Tab 切换既有项；Modal 覆盖旧项只导致失活，不重放旧项退出/进入。正常显示项 Close/Pop 先发 Exited，再销毁目标，外层任务等清理完成；隐藏窗口 Close 仅清理，不重复退出。

提交前失败或取消恢复框架状态并清理新实例，不发本次成功完成或临时显隐通知，不重执行业务准备；业务前置回调的外部副作用由业务负责。源实例先恢复，再清理失败新实例，避免清理发布临时隐藏。V4 的转场由 IUITransition.Create 创建独立 IUITransitionRun，执行对象以同步 Restore() 归还所修改的表现状态；不重播动画或换用默认转场。动画与窗口的结果分别处理，见[可选转场的失败隔离](#可选转场的失败隔离)。准备与并行动画的实际时序见 9.5。

提交后同步通知失败保持已提交状态，操作任务以原异常失败；不回滚、重试或重播。常规通知链停止，后续完成阶段不执行；异常日志与测试明确阶段。关闭流程仍清理已关闭节点。后端提交/恢复失败同样可观察，不能保证故障后端实际显示成功。

强制 Dispose：取消本节点操作并等待协作结束 → 隐藏/失活通知 → 逆序销毁子节点 → Node 清理 → 已开始初始化的处理器逆序清理 → 显示资源释放 → 从父移除 → Disposed。不调用 Exiting/Exited，不播放退出动画。直接销毁当前模态会归还输入所有者和焦点并通知恢复；销毁 Root 不会恢复已隐藏子树的激活。

强制清理中状态通知或清理失败继续必要步骤；首个原异常向上传播，其他原异常写入 UIFailure.GetSecondaryExceptions 并记录日志。每节点/处理器清理至多一次。根/父销毁仍需调用方观察之前启动的操作任务，不能遗失取消或原始失败。

### 7.4 独立处理器、顺序与重入

`INodeLifecycle` 是纯核心接口，`NodeLifecycle` 提供空默认实现。Node 继续可继承覆写。每阶段 Node 覆写优先，处理器按注册顺序；清理为 Node 优先、已开始初始化的处理器逆序。

```csharp
var page = new UINode();
page.AddLifecycle(new InventoryPreviewBehavior()); // 挂载前，或初始化期间、处理器开始初始化前
await tabs.BindAsync("Equipment", page, equipmentDisplay);
await tabs.SwitchAsync("Equipment");
```

AddLifecycle 同步，Detached 或初始化期间、处理器开始初始化前可调用；处理器循环开始后注册报错。重复实例注册、空处理器报错。已注册的处理器在 Node 初始化成功后依次初始化，开始执行就加入清理所有权，部分失败仍清理。Node 自身初始化失败时不启动尚未执行的处理器。旧版工厂曾在 Initializing 期间登记处理器。工厂已移除，当前仍支持在处理器循环开始前登记。

RemoveLifecycle 同步，禁止节点操作、初始化、派发和销毁中修改；缺失处理器报错。移除只停止后续通知，已初始化处理器的资源仍由节点最终清理，移除不异步释放、不补播过去阶段。处理器不应跨节点共享拥有资源的实例。

同步通知允许读取状态，禁止上下文内操作、注册、挂载、销毁或修改处理器；同容器前置阶段重入也直接失败。异步准备/清理中禁止销毁当前操作节点或祖先，避免等待自身。业务在生命周期结束后由外部事件显式发起下一操作，无自动队列。

### 7.5 Demo 的项目职责

Demo 是虚构冒险游戏 WAYFARER 的纯 UI 原型：营地主菜单、偏好、背包/材料、物品详情与收藏、独立藏品比较、设置/画质和嵌套确认。不含角色移动、战斗或其他 Gameplay。页面文本使用游戏业务语言；生命周期日志输出到宿主，计时表示本地物品预览更新，不作为专门诊断面板。GameUiState 保存项目 UI 会话偏好和收藏，独立于页面实例；本版不接入真实渲染设置或磁盘存档。

内嵌页面使用基础 Node；背包更新仅在选中页面有效激活时执行，详情覆盖、父隐藏及模态阻挡均暂停，恢复后继续。仅用于打印/计数的 PageActivity 已在 Demo 简化中移除，见 11.8。素材继续使用已本地化的 Adventure/Nunito 及原许可；本版没有新增外部素材。
## 8. V3 功能覆盖方向

### 8.1 版本方向（用户已确认）

V3 优先补齐功能特性，以覆盖绝大多数常见游戏 UI 管理需求为目标。此前提出的“业务接入与交互闭环”、控件绑定生成和减少编码，不作为 V3 的主要目标；易用性仍是实现约束，工具增强服从功能覆盖。

用户进一步指定：优先窗口与实例管理、完整栈流程；先参考其他成熟方案的处理方式，再决定具体设计。下面的调研结论和 API 建议不代表实现授权或已确认契约。

覆盖对象是 UI 管理：页面、窗口、弹窗、提示、输入、显示顺序、资源和作用域。列表虚拟化、布局、绘制、文本编辑、拖拽控件和 Gameplay 本身仍由引擎或项目实现，不能把管理框架的功能覆盖表述为完整控件库。

### 8.2 功能范围建议（尚未确认或实现）

本节为早期候选汇总；2026-10-02 重新审计后的可选清单、建议和延期项以 **8.8** 为准，不将本表的 P0/P1 直接转为 V3 范围。

| 优先级 | 功能组 | 建议范围 | 游戏场景 |
| --- | --- | --- | --- |
| P0 | 实例与显示管理 | 明确单实例/多实例打开策略；实例查询；显示、隐藏、再次显示；刷新参数/数据入口；批量关闭。重复请求的处理必须由显式策略定义，不隐式挑选实例或忽略错误 | 背包、地图、任务、商店反复打开；同时比较多个物品窗口 |
| P0 | 栈流程扩展 | 返回指定历史实例、返回根页、清空/重置历史；定义中间项的退出与销毁时序；Replace 暂缓，见 8.6 | 主菜单→存档→角色创建；商店多级界面；结算后回主菜单 |
| P0 | 显示排序与模态范围 | 项目定义容器显示顺序、窗口置前；明确多个容器的模态优先关系；全局与局部输入阻挡；遮罩点击关闭等项目可配置行为 | 聊天与背包共存；暂停菜单；加载界面覆盖其他窗口；局部选择弹窗 |
| P0 | 返回与焦点 | 顶层返回请求分发、业务拦截/消费、明确处理顺序；初始焦点、页面焦点记忆与恢复；适配键盘/手柄返回入口 | Esc 逐层返回；未保存设置确认；返回背包后继续选中原物品 |
| P0 | 资源与实例复用 | 根据真实加载需求评估可等待的加载、预加载、取消与释放；区分资源缓存和实例保留；隐藏保留由 Hide/Show 表达；关闭后复用采用第 24 节 KeepAlive；自动实例池暂缓 | 首次打开大型商店；高频背包；退出游戏会话后释放 |
| P0 | 项目作用域 | Root 下由项目组织菜单/游戏会话等子树；统一关闭和释放一个作用域、取消其未完成操作、限制跨作用域残留；保持全局项目 UI 的生命周期 | 主菜单进入游戏会话；返回登录界面；切换存档；全局提示持续存在 |
| P1 | 短暂与附着 UI | 在已有 Node/容器能力上验证限时提示、显式提示排队/替换规则、Tooltip 随目标失效关闭；位置和屏幕边缘约束由适配器处理 | 道具获得提示、错误提示、奖励通知、鼠标/手柄物品 Tooltip |
| P1 | 内嵌 Tab 完整管理 | 项查询、可用状态与绑定移除；当前项不可用时要求项目明确选择目标；内嵌资源继续为默认路径，不据此引入动态资源 Tab | 根据角色权限显示设置页；不同商店页签；页面内容改变后维护选择 |

以上功能需要先检查现有模型能否完整承载，存在职责缺陷时重构，不机械地在通用 Container 上添加全部操作。单实例策略不能替代多实例身份；实例复用不能成为失败兜底；资源缓存不等于实例池。多个容器的显示顺序、输入优先级和逻辑归属需要分别定义。

本表是需求调研候选，不是版本承诺；P0/P1 为此前建议排序，不代表所有项目需求已经核实。按场景驱动规范重新审视，本轮只优先确定窗口/实例与栈流程。排序、输入、作用域、资源和提示等其他组先检查现有实现与项目代码，明确缺口后再定范围。

### 8.3 验收方向建议

Demo 根据最终选中的能力扩展实际业务流程，优先复用现有背包、详情、设置和比较窗口。不预先承诺增加登录、地图、任务、商店、Tooltip、奖励与结算等整套界面；只有被选中的能力确需对应场景时才扩展。不含 Gameplay；每个场景必须对应框架能力和核心测试，不能只增加界面外观。

先研究并确定窗口/实例管理与完整栈流程，其他功能组后续安排。正式 V3 开发清单及 API 契约尚未制定。Source Generator 增强、编辑器、MVVM、Analyzer 与第二引擎适配器不作为本轮功能覆盖主线。

### 8.4 窗口、实例与栈流程调研（2026-10-02）

本次核对官方公开源码和 API 文档，未安装运行这些方案。GitHub 来源为核对当日 master；Epic 页面为当前在线 API 文档，不能据此宣称其他历史版本行为完全一致。

| 方案 | 核对到的处理方式 | 本工程可借鉴的部分 |
| --- | --- | --- |
| UnityScreenNavigator PageContainer | Push 创建新实例，以 pageId 维护有序历史；被覆盖的历史页保留；支持按数量或目标 pageId 返回，移除页最终清理、销毁并释放资源 | 历史保存实例、目标使用实例身份、批量返回只呈现当前源和最终目标的转场 |
| UnityScreenNavigator SheetContainer | Register 加载并初始化实例；Show/Hide 切换已注册项，Hide 不注销；UnregisterAll 才释放 | 实例存续与显示分离；但 Sheet 是互斥显示，不等于多个独立窗口共存 |
| FairyGUI Window | Show/Hide/BringToFront 操作具体窗口实例；隐藏不销毁，Dispose 独立；初始化与每次显示/隐藏回调分开 | 高频窗口隐藏后再显示，保留同一实例；并未自动保证同类型单实例 |
| QFramework UIKit | OpenPanel 默认 Single，也支持 Multiple；Single 找到已有实例后重新传入数据并显示；提供显示、隐藏、关闭及批量操作 | 单实例入口、重复打开时的数据更新需求、多实例必须有明确身份 |
| Unreal CommonUI | Stack 仅显示并激活栈顶；栈顶失活会移除并恢复前项；AddWidget 可创建或从 inactive pool 取实例 | 栈顶和历史的状态区别、实例池与业务历史分开定义；不直接复制其“失活即出栈”规则 |

来源：[USN PageContainer](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/PageContainer.cs)、[SheetContainer](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Sheet/SheetContainer.cs)、[FairyGUI Window](https://github.com/fairygui/FairyGUI-unity/blob/master/Assets/Scripts/UI/Window.cs)、[QFramework UIManager](https://github.com/liangxiegame/QFramework/blob/master/QFramework.Unity2018%2B/Assets/QFramework/Toolkits/UIKit/Scripts/UIManager.cs)、[CommonUI Stack](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/CommonUI/UCommonActivatableWidgetStack)、[CommonUI AddWidget](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/CommonUI/UCommonActivatableWidgetContaine-/AddWidget)。

需要避免的语义误读：

- USN 的 `Push(..., stack: false)` 标记新页在下一次 Push 时不保留，不是立即替换旧栈顶。例如先有 A，再推入不保留的 B，此时仍可返回 A；随后推 C 才移除 B，成为 A→C。[PagePushContext](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/PagePushContext.cs) 判断的是退出页此前的保留标记。真正 Replace 应独立定义。
- QFramework 的 [UIPanelStack](https://github.com/liangxiegame/QFramework/blob/master/QFramework.Unity2018%2B/Assets/QFramework/Toolkits/UIKit/Scripts/UIPanelStack.cs) 保存 PanelInfo；Push 关闭并移出管理表，Pop 根据资源、类型和数据重新 Open。不能把这种重开历史当作原实例恢复；本工程 V2 已采用实例历史。
- CommonUI 的池化是物理实例复用，不代表同类型业务单实例，也不保证保留上一轮业务状态。其 [AddWidgetInstance](https://dev.epicgames.com/documentation/unreal-engine/API/Plugins/CommonUI/UCommonActivatableWidgetContaine-/AddWidgetInstance?lang=en-US) 不参与池化，所有权仍归原创建者。本轮不据此引入自动实例池。
- USN Pop 启动后台清理协程，转场句柄不等待全部释放；其批量返回对被移除的隐藏项也执行退出回调。本工程要求清理失败可观察，且 V2 覆盖时已完成显示退出，不能直接照搬这两个时序。
- QFramework 部分 Show/Hide 对找不到实例不执行操作、部分查询采用首项或末项；本工程不得将它们作为缺失实例和多实例歧义的处理方式。

### 8.5 结合当前模型的建议（尚未确认或实现）

本节保留初步 API 讨论，具体名称和策略仍未定稿；本轮是否需要实现以 8.8 的场景审计及用户后续选择为准。

#### 窗口与实例

建议扩展现有独立窗口容器的职责，仍以普通 Node 为内容，不要求业务继承新的 Window/View 基类。是否把 PanelContainerNode 改名为 WindowContainerNode 待定。

将实例存续和显示状态分开：隐藏的实例仍归原容器管理，保持逻辑 Parent、子节点和已初始化状态；再次显示不重新初始化。Hide 执行显示退出和失活，Show 执行显示进入；Close 执行必要的退出并最终销毁。关闭已隐藏实例直接清理，不重复退出。容器销毁负责包括隐藏项在内的全部实例。

API 候选按场景区分，不增加 Navigation/Selection 中间对象：

```csharp
var inventory = await windows.OpenAsync<InventoryView>(); // 候选：取得或创建单实例并显示
await inventory.HideAsync();                       // 保留实例与页面状态
await inventory.ShowAsync();                       // 显示同一实例
await inventory.CloseAsync();                      // 最终销毁

var left = await windows.OpenNewAsync<ItemDetailsView>(leftItem);
var right = await windows.OpenNewAsync<ItemDetailsView>(rightItem);
await left.CloseAsync();                           // 操作具体实例，不按类型猜测
```

倾向显式入口区分取得/创建单实例与创建新实例，避免频繁传策略枚举；也可以采用注册时声明实例策略，最终选择待定，不同时引入互相矛盾的两套规则。单实例身份建议限定在容器内，不强制全局唯一；按类型、注册资源还是业务键识别仍需确定。同类型存在多个实例时，查询须返回集合或要求 Id/实例，唯一查询遇到歧义报错。构造、配置、查询保持同步。

重复 Open 的行为必须明确：隐藏实例可重新显示；已显示实例不能重新初始化或伪造一次退出/进入。携带新数据时如何刷新、是否置前，以及同一容器并发请求如何处理仍待定；不隐式丢参数、不静默跳过、不自动合并失败任务。刷新职责与初始化、显示生命周期分别定义，不直接照搬 UIKit 每次 Open 的回调时序。

`CloseAllAsync()` 等待所有目标完成必要清理。清理失败时继续处理其余目标，传播首个原异常并保留其他异常。`HideAsync()` 保留当前打开。关闭后能否复用实例由[缓存策略](#24-关闭后实例缓存2026-10-07已确认)决定。

#### 完整栈流程

建议保持 V2 的实例历史：Push 创建新页；覆盖页留在历史中，返回恢复指定原实例，移除项按策略释放或缓存。栈上的单实例复用与独立窗口复用不能直接混用，一个节点不能重复占据多个历史位置。

| API 候选 | 示例（左侧为栈底） | 语义建议 |
| --- | --- | --- |
| PushAsync<T> | [A,B] → [A,B,C] | 创建并推入新实例 |
| PopAsync / PopAsync(count) | [A,B,C,D] → [A,B] | 移除指定数量，恢复最后保留项 |
| PopToAsync(instance) | [A,B,C,D] → [A,B] | 返回具体 B 实例，销毁其上全部项 |
| PopToRootAsync | [A,B,C] → [A] | 返回最早历史页；这里的根页不是 UIContext.Root |
| ClearAsync | [A,B,C] → [] | 退出当前页、清理全部历史，保留可再次使用的容器 |
| ResetAsync<T> | [A,B,C] → [D] | 准备新页并一次提交新历史，不拆成先 Clear 后 Push |

返回目标建议使用实例或 Id；相同类型可多次入栈，不能按类型默认找到最近/最早项。目标缺失、归属不符直接报错；空栈 Pop、目标已是当前项正常完成（第 27 节）。

批量返回只让当前可见源页退出、最终目标进入；已被覆盖并完成 Exited 的中间页不补播进入/退出或转场，仅按栈顶向下清理。Clear 不恢复中间页；候选 Reset 先准备目标，提交前失败保持原历史并清理新实例；提交后清理失败不回滚已提交历史，任务仍失败。所有操作均等待其负责的清理，不启动无法由调用方观察的后台释放。

新增操作需要补充相应生命周期原因与 Source/Target 语义；上面是方向建议，不能把现有 Reason 枚举硬套为已实现支持。多页清理顺序、通知失败后的必要清理、取消边界要在正式开发清单中给出验收用例。

#### 本轮建议验证场景

场景须随用户选择的能力确定：窗口候选为背包隐藏后重开保留当前内嵌 Tab 与选中物品、重复打开不增加单实例、同类型两个详情窗口分别关闭；如选批量关闭，再验证隐藏窗口清理。栈候选为背包→详情→进一步查看后直接回到原背包；不默认要求 Reset 或新的角色创建流程。对选定能力的新页准备失败、返回目标缺失、多实例歧义和清理失败补核心测试。Demo 展示业务流程，不能以 API 按钮面板替代。

### 8.6 其他方案如何实现 Replace（调研补充，非已确认设计）

这里的 Replace 严格指 `[A,B,C] → [A,B,D]`：B 不暂时恢复，C 不留在返回历史中；新页准备失败时尽量保持 C。以下区分公开 API 可组合的流程与需要扩展框架的方案；没有运行验证这些组合。

- **UnityScreenNavigator**：核对的 PageContainer 没有直接 Replace 入口。顺序等待 `Pop(false)` 再 `Push("D", true)` 可以得到目标历史，但 Pop 仍会恢复 B 并调用其生命周期，关动画不能取消这些回调；Push 失败时 C 已移除。这是两个操作，不是一次替换。若 C 当初以 `stack: false` 推入，下一次推 D 会移除 C，可达成相同历史结果；已正常入栈的 C 不能通过给 D 设置 `stack: false` 追溯改变。任意栈顶的完整替换需要扩展源码，在一次操作中加载 D、转场 C→D、替换历史并清理 C，不能从外部修改只读历史或直接 Destroy C 绕过管理器。
- **CommonUI**：核对的容器公开 GetActiveWidget、AddWidget、RemoveWidget，没有独立 Replace 契约。基于这些 API 的组合建议是保存旧顶 C，添加 D，待 D 成为显示项且转场结束后移除已隐藏 C；结果可为 `[A,B,D]`。这是 API 层面的推导，具体版本的转场完成、重入和释放时序需集成验证，不能宣称自带事务替换。先让 C Deactivate 会自动出栈并恢复 B，不满足“不激活中间页”的要求；不可移除的 RootContent 也不能套用该组合。
- **QFramework UIKit**：其 UIPanelStack 保存已关闭页面的 PanelInfo，而不是当前显示项组成的完整实例栈。若当前页 C 尚未压入该历史，关闭 C 后直接打开 D、不要保存 C，便可保持此前返回记录。若已把 C 保存为历史，需扩展历史管理移除该记录。关闭再打开并非原子操作，D 创建失败无法自动保留 C；实例状态恢复也不是该栈的保证。
- **FairyGUI**：Window 是窗口显示能力，不是内置页面历史。项目可自行准备 D、隐藏/销毁 C 并显示 D；如果还需要 `[A,B,D]` 的返回关系，历史、转场协调和失败恢复均由项目的页面管理器负责，不能仅把窗口切换称为栈 Replace。

来源沿用 8.4 的官方源码，并核对 [CommonUI ContainerBase](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/CommonUI/UCommonActivatableWidgetContaine-) 的公开操作。上述记录说明技术上怎样组合或扩展，不作为本工程需要实现 Replace 的依据。

**需求审视（2026-10-02）**：用户指出多数被调研框架没有直接提供 Replace，质疑其有意义的使用场景。当前调研样本不能证明所有框架均不提供，也不能证明这种操作不存在场景；但本工程尚未找到足以将它列为基础 API 的具体业务需求。修订建议：从本轮优先范围与 Demo 验收中移除 Replace，保留调研记录，暂缓设计与实现。该修订是建议调整，不把用户的疑问记为永久禁止该 API 的确认决定。

已有场景优先按职责处理：设置→画质→返回设置使用 Push/Pop；同一详情面板切换物品更新数据或切换内嵌内容；登录完成或结算回主菜单评估整个流程的关闭/重置，而不是为了栈顶替换构造业务。后续若真实项目需要保留更早历史、移除当前项并直接进入新项，再验证是否有必要增加 Replace。Reset、批量返回等其他候选也应按真实业务需求和组合成本评估，不因“完整栈流程”而机械补全所有栈操作。

### 8.7 按实际游戏场景审视当前候选（建议，非开发清单）

| 场景与预期行为 | 现有能力与缺口 | 建议 |
| --- | --- | --- |
| 背包关闭显示后再打开，保留页签和选中项；重复点击入口不增加背包实例 | Panel 当前每次 Open 创建、Close 销毁，缺少容器管理的隐藏保留与单实例入口 | 优先设计窗口实例身份和 Hide/Show；不据此引入自动池化 |
| 同时比较两个物品详情，分别关闭 | 当前 Panel 已能创建多实例、按实例关闭 | 保留现有能力；是否新增 OpenNew 名称取决于单实例入口选择，不视为新的业务能力 |
| 设置→画质→返回设置，恢复原设置页 | 现有 Stack Push/Pop 已能表达 | 不新增 API；继续验证现有流程 |
| 多级商店页面直接返回原商品列表，保留列表状态 | 单次 Pop 已有，重复 Pop 会恢复中间页；缺少一次返回指定历史实例的流程 | 优先评估目标返回，跳过中间显示但完成必要清理 |
| 返回已在历史中的主菜单 | 可由返回指定实例表达 | 返回根页是否保留独立便利方法按调用易用性评估，不重复建立机制 |
| 离开一个 UI 流程，释放其页面 | 现有父节点 DisposeAsync 已能释放子树；保留容器并清空历史的需求需单独核实 | 区分作用域销毁与栈清空，不能直接推导需要两个新系统 |
| 结束流程后打开新的入口页 | 项目可销毁旧流程并打开新流程；尚未明确必须在同一栈内一次重置的需求 | Reset 保持待定，不作为已确认的本轮功能；先核实资源准备和失败保持要求 |

先验证已有业务场景，再为明确缺口安排实现和 Demo。Replace 继续暂缓；其余候选也不能仅靠命名、抽象栈示例或外部框架有同名功能获得必要性。

### 8.8 V3 重新审计与用户选择清单（2026-10-02，已选择 1、2、3）

依据当前 Containers、UINode、UIContext、Godot 适配器、Demo 业务代码及已有测试审查。本次是代码与文档审计，未运行新测试、未实现候选功能；V2 验证记录不算候选能力的验收。用户随后选择 **1、2、3**，范围已经确认；4—9 不纳入本轮。具体实现方案与 API 为 8.9 的建议，不能将范围确认等同于逐项 API 契约确认。

#### 建议优先选择

| 编号 | 功能 | 实际游戏场景与现有缺口 | 最小范围建议 | 取舍与工作量 |
| --- | --- | --- | --- | --- |
| 1 | 单实例窗口打开与识别 | 多次点击背包/任务入口应使用同一窗口；Panel 当前每次 Open 均创建新实例。项目虽能自己保存引用，但各入口须维护存续和归属 | 明确容器内单实例身份、重复打开行为；保留多实例路径；提供支撑该流程的同步查询，不建立全局索引/新句柄系统 | 建议纳入；中等。不能默认挑选同类型多实例中的某一个；重复打开的参数行为须定稿 |
| 2 | 窗口隐藏与再次显示 | 暂时关闭背包显示，再打开时保留原页签、滚动与选中项；当前 Panel Close 销毁，公共容器缺少 Hide/Show | 隐藏保留原 Node/子树，恢复同一实例；关闭仍销毁；隐藏/显示接入 V2 生命周期和失败恢复；容器释放包括隐藏项 | 建议纳入；中等。不增加自动实例池、Close 保留策略或默认缓存淘汰 |
| 3 | 一次返回指定历史实例 | 背包进入详情、再查看进一步信息后直接回到原背包；当前只能逐次 Pop，会恢复中间页 | 按实例/Id 返回；仅源与目标转场；移除项逆序清理；保留目标及更早历史 | 建议纳入；中等。先完成目标返回，不必同时增加按类型猜测、Pop(count)、PopToRoot 等多个入口 |

1 和 2 可以分别选择：单实例并不意味着关闭后永远保留，隐藏保留也不自动保证只有一个实例。窗口基本多实例创建/精确关闭已经存在，不能算新增交付。

#### 可选，按本轮需求取舍

| 编号 | 功能 | 实际游戏场景与现状 | 最小范围建议 | 审计建议与工作量 |
| --- | --- | --- | --- | --- |
| 4 | 清空栈但保留容器 | 离开一个多级菜单，清除本次页面；下一次仍使用场景中同一挂载容器。现有 Pop 可清空，但多次执行会恢复中间页；Dispose 可释放整个容器 | 一次清理全部历史，当前页正常退出，隐藏项直接清理；容器可再次 Push | 可纳入；中等。如果项目本来会销毁整个流程，现有 Dispose 即可，不需要 Clear |
| 5 | 批量关闭独立窗口 | 退出背包/商店交互时关闭所属详情与比较窗口，保留窗口容器 | 对容器当前管理实例执行正常关闭，包含隐藏项；等待清理并暴露全部失败 | 可选；中等。项目顺序关闭已能表达；父容器销毁已有。仅凭少写循环不足以建立更大关闭策略系统 |
| 6 | 窗口置前的直接入口 | 点击被另一张比较窗口遮挡的详情，将其移到前面 | 在容器上对所属实例进行同步置前；Godot 使用既有 MoveToFront | 可选；小。Element.BringToFront 已存在；项目可接点击事件。收益是调用便利，不是新增排序能力，不引入层级预设 |
| 7 | 页面进入焦点与栈返回焦点 | 键盘/手柄从背包物品按钮进入详情，返回时继续选中原按钮 | 明确项目指定初始焦点与历史页焦点恢复，复用 IUIHost；适配器负责真实控件 | 可选；中等。现有焦点交接主要用于 Modal，Stack/Tab 未实现同等恢复；不扩展为完整跨引擎控件导航系统 |
| 8 | Esc/返回键的 UI 处理 | 画质页按 Esc 回设置，设置首页按 Esc 关闭，确认框先处理最上层返回 | 引擎适配器接输入；项目明确处理目标，顶层弹窗优先；必要时提供最小处理契约 | 建议后续或本轮可选；中等。Demo 当前主要按钮调用；项目代码可以处理。要先决定自动分发是否必要，不引入路由器/通用命令系统 |
| 9 | Godot 实际异步资源加载 | 首次打开较大 UI 时让既有界面继续响应，取消时释放准备资源 | 保留核心加载器协议，改进 Godot 资源加载；场景实例化/挂载仍遵守引擎线程要求 | 建议后续；中等至较大。核心已支持等待加载器，Godot 目前同步加载；Demo 尚无加载卡顿的测量证据，不额外加入预加载/缓存预算系统 |

工作量为相对评估，包括正常流程、失败/取消和 Demo，不是工期承诺。7 如与 3 同选，目标页恢复焦点统一验收；4/5 如与 2 同选，必须验证隐藏实例清理；6 只在同一挂载范围内置前，跨容器显示层级仍由项目决定。

#### 已有能力，不计为 V3 新功能

- 多实例创建与按对象关闭：Panel OpenAsync/CloseAsync，Compare relics 已演示。
- 历史页实例保留、覆盖暂停与单步返回：Stack PushAsync/PopAsync，背包与详情已演示。
- 内嵌 Tab、基础 Node、字符串切换、项查询：Tab BindAsync/SwitchAsync/Items/Current；已绑定实例切换保留。
- 单个模态容器内嵌套弹窗、输入阻挡、结果与焦点恢复：Modal/ShowDialogAsync，设置和嵌套确认已演示。
- 父节点整树释放、操作取消和子资源清理：DisposeAsync；不因此再增加通用 Scope 系统。
- 基础身份与层级查询：Id、Name、Parent、Children、GetChild；集合过滤可由项目代码完成，1 的查询只补必要入口。
- 一般业务数据更新：业务 View 可提供普通同步方法或订阅模型；不要求统一刷新接口或重新初始化。

#### 本轮建议不纳入

| 候选 | 暂缓理由 |
| --- | --- |
| Replace、Reset、任意删除/重排历史、跨会话历史 | 没有当前业务必须依赖这些独立机制的证据；关闭流程、返回目标及项目代码应先评估 |
| 自动实例池、通用资源缓存/预热/淘汰系统 | 高频窗口先由隐藏保留解决；实际资源性能需求与释放边界尚未验证 |
| 跨容器排序策略、多容器模态调度、局部模态 | 本轮 Demo 使用一个全局 Modal 容器和项目挂载顺序；不能把现有单 InputOwner 当成多容器仲裁支持。出现相应项目需求再设计，不宣称已覆盖。HUD/Overlay 等默认层级预设仍按已确认要求禁止内置 |
| 新作用域类型或管理系统 | 已有节点子树与销毁能力；暂无必须新增独立类型的缺口 |
| Tab 可用状态系统、自动选择、动态资源 Tab | 查询与按名切换已具备；项目可决定显示哪些标签；新运行时增删需求未确定，不自动选替代项 |
| 通用 Tooltip/Toast/提示队列 | 此类 UI 有游戏用途，但显示与计时可由现有 Node、容器及引擎控件完成；本工程尚无明确公共缺口 |
| 统一 Refresh API、业务键单例、持久化窗口状态 | 普通业务方法和模型先满足数据展示；不因单实例打开一次性引入所有数据策略 |
| 新 Source Generator 功能、编辑器、MVVM、第二适配器、Analyzer | 服从已确认功能主线，诊断分析仍延期；不以工具数量替代功能缺口 |

#### 用户选择与交付要求

用户已选择 **1、2、3**：单实例窗口管理、窗口隐藏与恢复、返回指定历史实例。4—9 不纳入 V3；若后续调整，由用户另行指定。下节提出具体实现与 API 建议。

每项选中能力同时更新核心、适配器/生成调用（受影响时）、现有游戏 Demo、操作说明和适用测试；日志与原异常、生命周期提交边界、并发/取消和清理规则为既有要求，不作为另一个需选择的功能包。当前范围确认和方案制定不等于实现完成；具体 API 建议仍须与已确认范围区分，不新建未由用户指定的 V3 开发文档。

### 8.9 V3 窗口与栈 API 实际契约（已实现）

用户已授权开始实现 V3，本节方案已落实到核心、生成器与 Demo，取代 8.5 的 Open/OpenNew 初步建议。以下描述实际契约。保留 PanelContainerNode 名称，不新增 WindowNode/View 基类；窗口仍是普通 UINode，单实例只约束某个 Panel 容器，不是全局单例。不把窗口操作加入 Stack/Tab/Modal。

#### A. 注册决定窗口实例模式

已增加 `WindowInstanceMode.Single/Multiple`，作为节点注册描述的一个配置项；默认 Single。配置仅影响 PanelContainerNode.OpenAsync，Stack Push 和 Modal Open 继续创建新实例。同一注册类型在不同窗口容器中各有自己的单实例。

```csharp
// 手写注册；构造、注册均同步。
ui.Register<InventoryView>("res://Scenes/Inventory/Inventory.tscn");
ui.Register<ItemDetailsView>("res://Scenes/Inventory/Details.tscn",
    windowMode: WindowInstanceMode.Multiple);

// 使用已有生成注册工作流时，属性将同一配置传给 Register。
[UIResource("res://Scenes/Inventory/Card.tscn", WindowMode = WindowInstanceMode.Multiple)]
public class CardView : UINode<CardArgs> { /* 业务实现 */ }
```

统一 OpenAsync，不让同一类型通过 Open/OpenNew 两个入口混用实例语义。生成器仅迁移现有注册和调用模板，不新增 Analyzer、业务生命周期生成或新配置系统。现有比较窗口迁移为显式 Multiple；初始化和业务资源由项目决定。

#### B. 窗口 API 与参数

```csharp
// 公开签名；泛型方法约束 where T : UINode。
Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default);
bool TryGet<T>(out T? node);
UIOperation CloseAllAsync();

// IUINode 扩展方法
static UIOperation HideAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default);
static UIOperation ShowAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default);
static UIOperation CloseAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default);
```

| 操作 | 实际行为 |
| --- | --- |
| Open Single，不存在 | 根据注册创建并初始化，准备进入，提交后返回新实例 |
| Open Single，已有隐藏实例 | 显示原实例，重新进入但不初始化、不替换子树 |
| Open Single，已有显示实例 | 验证访问、状态、取消和操作守卫后返回原实例；没有新的显示变化，不重播生命周期/动画、不自动置前 |
| Open Multiple | 每次创建新实例，业务保存返回对象以便操作 |
| TryGet<T> | 在当前容器中查找已提交、仍存续的注册类型 T 实例，含隐藏项；零个返回 false，一个返回 true，多个报歧义错误，不默认选一个 |
| Hide | 本地显示中的所属窗口退出显示、失活，保留实例和资源 |
| Show | 本地隐藏的所属窗口准备进入并恢复显示，不重新初始化 |
| Close | 显示项先退出，隐藏项跳过重复的 Exiting/Exited。按配置缓存或销毁并等待必要清理 |

TryGet 是明确的存在性查询，false 表示正常的“不存在”，不是异常兜底。多实例集合仍可用 Children，具体对象已有 Id，不新增句柄或全局查询系统。查询不能返回正在初始化/准备进入、尚未提交的新实例，也不能返回已从管理表移除但正在清理的实例。

注册式 Panel 将非 null 的 args 作为**创建参数**。已有单实例时再次提供参数直接报错。可用核心泛型入口省略 args 取回已打开的单实例。新建或从关闭缓存重开时仍校验参数。参数化节点的生成方法要求传入业务参数，详见第 10 节。后续数据更新由业务 View 的普通方法或模型订阅负责。

```csharp
var inventory = await windows.OpenAsync<InventoryView>();
var same = await windows.OpenAsync<InventoryView>(); // 同一对象，不是第二个窗口
await inventory.HideAsync();
var restored = await windows.OpenAsync<InventoryView>(); // 自动显示原对象
await restored.HideAsync();
await restored.ShowAsync(); // 已持有引用时直接恢复
await restored.CloseAsync(); // 释放；下次 Open 创建新对象

var left = await windows.OpenAsync<CardView>(leftArgs);   // Card 注册为 Multiple
var right = await windows.OpenAsync<CardView>(rightArgs);
await left.CloseAsync(); // 不影响 right
```

Hide 已隐藏、Show 已显示正常完成；操作其他容器节点或已销毁目标仍报错（正常关闭后的重复 Close 除外）。判断使用窗口本地已提交显示状态，不用有效 IsVisible 推断：父隐藏不意味着窗口已执行 Hide；窗口本地隐藏时，即使父恢复也不得自动显示。Open 已显示单实例的“取得现有对象”属于明确成功语义，不是忽略非法状态；并发结构请求按提交顺序排队，同一次打开的重复 Close 共享执行结果（第 27 节）。

#### C. 窗口内部实现与生命周期

注册类型作为容器局部身份；注册描述与创建流程需保留类型键及 WindowMode，不按实例 GetType、资源路径、名称或类型继承猜测。维护仅包含已提交窗口的内部表，记录创建注册键和本地显示状态；Single 类型附加唯一索引。Children 继续表示逻辑归属，表表示由窗口操作管理的已提交实例，不维护另一棵层级树。

新建在进入准备成功后发布实例记录；提交后通知失败时记录保留，使后续查询/关闭仍可找到已提交实例。Hide/Show 修改显示记录及本地节点状态，不改变 Parent、Id、Lifetime 或已初始化处理器；Close 在提交时移除记录，然后等待清理。直接强制 Dispose 也经 OnChildRemoved 清除索引，容器 Dispose 继续处理全部子节点，包括隐藏项。

新增生命周期原因为 Show/Hide；首次 Open 使用 Open，已有隐藏实例经 Open 恢复使用 Show。Hide：Exiting(Hide)→退出转场→提交隐藏→状态通知→Exited(Hide)。Show：Entering(Show)→进入转场→提交显示→状态通知→Entered(Show)。首次进入通过 IsFirstEnter 判别。隐藏项 Close 不重复显示退出，只执行最终销毁协议。

全部复用 V2 前置准备、提交、状态通知和失败边界：提交前取消/失败恢复本地状态和转场表现，不重新创建替代实例；提交后通知失败保持已提交状态、原异常向上传播。Close 已提交后通知失败仍清理目标，不留下已移出管理表的资源。不直接调用 Element.SetVisible 绕过核心激活/可见传播。

#### D. 栈返回 API 与实现

```csharp
Task PopToAsync(UINode target, CancellationToken cancellationToken = default);

var inventory = await stack.PushAsync<InventoryView>();
await stack.PushAsync<ItemDetailsView>(itemArgs);
await stack.PushAsync<ItemPreviewView>(previewArgs);
await stack.PopToAsync(inventory); // 恢复原背包，清理详情和预览
```

仅增加实例目标入口，不同时提供 Id/类型/名称/数量/根页重载。历史已有实例引用与 Id，项目如持有 Id 可先在 History 显式解析。目标必须属于当前栈、Ready 且仍在历史；当前目标正常完成，缺失、外部和已销毁目标仍报错。

实施步骤：

1. 在同一操作守卫内验证目标，捕获源、目标及从栈顶到目标之上的移除项列表。
2. 当前源执行 Exiting(Close)，目标执行 Entering(Return)，只对它们播放转场；隐藏中间项已在 Covered 时退出，不重复显示生命周期。
3. 检查取消后一次提交历史截断和源/目标本地状态，Current 为 target；发布 V2 状态变化与源 Exited、目标 Entered。目标及更早历史保留原实例与业务状态。
4. 按原栈顶向下销毁全部移除项；方法等待清理完成。即使完成通知或某项清理失败，也继续必要清理；首个原异常传播，其余原异常通过 UIFailure 暴露。

提交前失败恢复源显示、目标隐藏及原历史；提交后失败不回滚截断历史。提交后清理不因调用方取消而遗弃；转场成功的状态已生效，但清理失败仍使任务失败。实际显示资源的最终物理释放继续遵守 Godot QueueFree 的帧末语义。

重构现有 PopAsync 与 PopToAsync 共用内部返回实现，不将 PopTo 包装成循环 Pop。保留单步 Pop 最后一项可返回空栈的既有行为；这是内部共享时需支持的边界，不额外暴露 Clear API。生命周期内重入继续禁止，不引入并行动画或操作队列。

#### E. 实施与验收方案

实施顺序：注册描述及生成模板迁移→窗口已提交实例表与查询→单实例 Open→Hide/Show/Close→共享栈返回流程与 PopTo→业务 Demo 与回归。所有阶段遵守无兼容层要求，变更旧 Open 默认语义时同步迁移所有调用。

Demo 复用现有界面：使用可隐藏恢复的单实例背包窗口外壳，内部 Stack 管理背包页及多级查看页，背包页继续包含内嵌 Tab；隐藏外壳保留完整子树，PopTo 返回内部原背包页。窗口实例与栈页是不同节点，不把同一个对象同时挂到两个容器，不向 Panel 添加栈操作。比较藏品继续 Multiple。分别验证窗口恢复与栈返回时的页签/选中项状态，不增加 Gameplay、API 按钮展台或新的全套菜单。

核心验收包括：同容器重复打开为同对象，不同容器各自单实例；隐藏后恢复不加载/初始化；关闭隐藏项不重复退出；父隐藏与本地 Hide 的区别；传参重开严格报错；多实例查询歧义；查询不发布未提交实例；直接销毁移除索引；PopTo 不进入中间页、保留目标及选中状态、按序释放全部移除项；前置失败/取消保留原状态，提交后通知/多项清理失败不丢资源和原异常。同一场景对应 Godot 实际验证；未运行部分如实记录。

注册配置、Open 的重开参数限制、TryGet 的精确注册类型语义、Show/Hide 严格状态及 PopTo 的目标边界均已实现并验证。未添加兼容层、OpenNew、Clear、Reset 或 Replace。TryGet 的 true 分支通过 NotNullWhen 注解表达非空结果。

### 8.10 V3 交付与验证记录（2026-10-02）

已完成注册控制 Single/Multiple、已提交实例查询、重复打开、隐藏恢复与关闭、按实例 PopTo 和单步返回。Panel 默认 Single，比较窗口和多实例测试明确配置 Multiple。生成器支持属性 WindowMode。

Demo 的背包窗口外壳、内嵌背包 Tab、详情、物品手记组成实际游戏 UI 流程：重复打开不重建，收起再打开恢复当前历史及页面选择，从手记直接回到原背包。窗口释放和再次创建通过自测验证；普通界面不增加技术清理按钮。仍不含 Gameplay，不新增 4—9 或此前暂缓的机制。

素材：用户再次明确可自行从网络补齐所需素材；本版新增资源复用已本地化的 Adventure/Nunito，未下载新素材，原来源/许可见 Demo/Assets/SOURCES.md。以后实际新增时继续记录可分发许可、来源与必要署名。

验证环境沿用 Windows 11、.NET SDK 10.0.400、Godot 4.7.2 .NET：

- 解决方案与 Demo 构建 0 警告、0 错误；核心/生成器 **59 项测试通过**，包含 18 项 V3 窗口/栈专项测试，以及更新的生成结果编译测试。
- Godot **headless 与原生 OpenGL 自测均通过 9 场景**，包括重复打开、实际控件不克隆、隐藏子树暂停/恢复、PopTo 跳过中间页及隐藏项关闭后重建。
- **12 个独立故障用例均退出 1** 并暴露异常日志：原 8 项加 window-parameters、window-state、stack-target、return-cleanup。测试夹具中的预期取消与原始失败仍打印日志，不伪造运行成功。
- 原生背包与物品手记截图已目视检查；修正新增外壳后页签标题重叠和检查按钮越界，紧凑布局保持原素材风格。截图和故障日志位于被忽略的 artifacts，不纳入 Git。

未验证其他引擎、导出平台、所有分辨率和实体手柄。Godot 加载器仍同步加载，QueueFree 物理释放仍在帧末；隐藏实例持有资源直到显式关闭或父节点销毁，不宣称自动内存回收或实例池。本记录仅覆盖当前代码和上述场景，不把功能覆盖描述为已经满足所有游戏项目。

## 9. V4 候选范围与 USN 对照

### 9.1 依据与状态（2026-10-02）

用户要求制定 V4，并明确可以参考 UnityScreenNavigator 补齐功能特性。用户已选择 **1、2：完整转场能力、模态遮罩管理**；3—6 不纳入 V4。用户随后已授权开始实现；具体 API 与执行契约现已落实，见 9.5、9.6；不把 V3 未选项自动纳入 V4，不创建未经用户指定的独立 V4 开发文档。

本轮核对 USN 官方 README 与当前工程代码，未运行 Unity 集成。参考：[转场](https://github.com/Haruma-K/UnityScreenNavigator#screen-transition-animation)、[生命周期](https://github.com/Haruma-K/UnityScreenNavigator#lifecycle-events)、[资源加载](https://github.com/Haruma-K/UnityScreenNavigator#loading-screen-resources)、[其他功能](https://github.com/Haruma-K/UnityScreenNavigator#other-features)。README 是功能依据，不视为每项内部失败语义的源码验证；实施选中项前还须核对相关源码。

| USN 能力 | 本工程现状 | V4 判断 |
| --- | --- | --- |
| Push/Pop、多页返回 | Stack 已有 Push/Pop/实例目标 PopTo | 已覆盖主要场景，不追加数量/Id/类型重载 |
| Sheet 切换与状态保留 | Tab 绑定内嵌实例，Panel 隐藏恢复 | 已有对应能力，不复制 Sheet 基类或独立资源默认工作流 |
| 前置/完成生命周期及外部处理器 | V2 已实现，V3 增加 Show/Hide | 不重复建设；容器操作观察与节点生命周期需区分 |
| 通用、单界面及伙伴界面相关转场、绘制顺序 | 每 Node 可设置 IUITransition；仅收到 element、entering，Godot 只有 Fade | 优先补齐原因/源目标上下文与易用动画配置 |
| 遮罩资源覆盖、点击关闭及多弹窗遮罩策略 | Demo 各弹窗自带 ColorRect；核心无遮罩管理 | 优先统一遮罩的归属、排序、嵌套与业务关闭请求 |
| 可替换资源加载及预加载/释放 | 已实现可替换 loader、Godot 同步资源加载及独立资源持有凭据 | 实际契约见 10.4；区分资源持有和节点实例保留 |
| 不加入返回历史的临时页 | 当前每次 Push 都保留历史 | 仅在确有临时页面流程时考虑，不借此恢复 Replace |
| 容器操作前后回调 | 节点有上下文和处理器，无独立容器操作观察入口 | 可选；需先证明节点处理器/项目协调代码不足 |

USN 还公开转场期间交互控制及动画进度等选项。本工程已有输入锁、操作守卫与失败恢复；不为了选项数量新增全局配置矩阵、进度诊断系统或允许生命周期重入。

### 9.2 已确认 V4 范围：1、2（方案说明，实际契约见 9.5、9.6）

#### 1. 转场能力与配置

实际场景：背包→详情与详情→背包使用相反的滑动方向；设置窗口淡入，确认弹窗缩放出现；项目统一设置默认动画，个别界面覆盖。当前 PlayAsync 只有 entering，无法从其参数得知 Push/Return/Switch 或伙伴节点，业务需为动画额外保存这些信息。

建议重构 IUITransition，以不可变转场上下文传入节点、容器、源/目标、生命周期原因和进入/退出阶段；优先复用现有上下文信息，不建立第二套历史。配置使用同步 API，执行和取消仍可等待。Godot 适配层提供可直接使用的淡入淡出、滑动、缩放及引擎动画接入；核心只定义流程和契约，不实现 Tween、坐标或引擎动画资源。

未配置时使用 `Transitions.None`，转场失败时保留原始异常。V4 不做伙伴名称正则匹配、动画组合语言或通用 Timeline 编辑器。绘制先后按具体转场需要处理，不内置项目层级枚举；Godot Container 的布局约束需在滑动实现中考虑，不能直接移动受布局控制的根而宣称通用。

实际采用 `node.Transition = ...` 直接配置；`IUITransition.Create(TransitionContext)` 创建独立执行对象，执行对象的 PlayAsync/Restore 替换旧契约。提交前失败/取消恢复动画实际修改的透明度、位置、缩放及临时排序；恢复失败保留原异常。V4 并行播放源/目标动画，不开放同容器操作并发或操作排队。

Demo：详情前进/返回、内嵌 Tab 切换、设置与确认弹窗分别体现适合业务的动画。验收原因和源目标正确，PopTo 不动画播放中间页，取消/失败恢复原表现，输入解锁与生命周期提交时序一致。

#### 2. 模态遮罩管理

实际场景：设置窗口打开半透明遮罩，再打开确认弹窗；项目希望嵌套确认期间背景暗度固定，也可以明确选择逐层加深；点击设置外部可关闭，确认框外部是否取消由业务决定。当前 SettingsWindow 和 Confirm 各带遮罩，嵌套默认叠加且颜色/点击接入分散。

建议由 ModalContainer 管理独立遮罩显示对象，适配器负责创建、挂载、排序、点击和动画；弹窗内容资源不再重复自带全屏遮罩。单个容器支持明确配置的共享遮罩或每层遮罩，先覆盖这两个实际行为，不复制 USN 所有策略开关。共享遮罩位于当前弹窗下方，打开/关闭/直接销毁/失败恢复均保持正确的所有权和排序。

遮罩点击只是当前弹窗的关闭请求，项目决定执行 CloseAsync、Dialog.Complete(false) 或不允许关闭；不能统一把 Dialog 强制关闭而令等待者收到技术取消。未开启点击关闭时正常阻挡输入，并非吞异常。没有默认 HUD/Overlay 节点；遮罩是容器管理的显示资源，不是项目层级预设。渲染无关核心不包含 ColorRect、颜色和纹理。

API 方向：容器同步配置遮罩提供方及共享/逐层方式；业务声明外部点击行为，异步请求必须由调用方或适配入口观察失败。具体名称及是否需要纯核心遮罩接口待定，不能为缩短 Demo 初始化把 Godot 类型塞入核心。

本项要明确单模态容器的嵌套输入协议。多个模态容器的仲裁是当前另一个缺口，不能宣称本项自动支持；若选择同时解决，需单列真实使用场景和范围。Demo 验证设置→确认→恢复设置、遮罩不重复变暗、点击结果语义、输入阻挡、焦点恢复，以及遮罩加载/转场/释放失败的原异常和必要清理。

### 9.3 V4 后仍延期的候选

**3. 后台资源加载（当前未实现）。** 资源预加载和显式持有已在 V4 实现；Godot 默认 loader 当前在场景线程同步调用 `ResourceLoader.Load<PackedScene>`，`LoadAsync` 返回已完成的 Task。Godot 4.7.2 .NET 的线程加载路径在 Demo 退出时产生 RefCounted 泄漏警告，因此本次改回同步加载。同步加载期间不能中断；若此时收到取消，会在加载返回后观察并传播取消。只有出现可复现的加载卡顿，并能在目标 Godot 版本验证无泄漏后，才重新评估后台加载；实例化和场景树操作仍留在场景线程。不默认增加 LRU、内存预算或实例池。

**4. 容器操作观察。** 项目侧面包屑/标题需要一次观察源与目标时可评估；目前节点处理器已有 Source/Target，能完成的场景直接使用现有机制。若确有公共缺口，只增加提交前/后明确观察契约，不把观察者变成隐式导航控制器或错误包装器。

**5. 临时页不保留历史。** 适用于加载/连接等完成后不应返回的独立页面；当前 Demo 没有该流程，且许多加载表现可以作为临时覆盖完成。先判断覆盖是否足够；只有页面确实属于同一栈时，才考虑 USN 式 Push 的历史保留选项。移除时点及清理规则必须明确，不等同 Replace，不作为本轮默认范围。

**6. 返回请求和页面焦点。** 从当前 Demo 可直接验证：Esc 关闭顶层确认或退回设置/背包详情，返回后继续选中原物品。当前只有 Modal 捕获/恢复焦点，Stack/Tab/Panel 未协调页面焦点。属于本工程自身缺口；本轮核对的 USN 文档没有提供其对应通用返回/焦点契约的依据，不能说是照搬 USN 功能。建议单独迭代或由用户选择纳入，不与动画/遮罩顺带捆绑。

### 9.4 范围边界与交付要求

用户已确认 V4 只包含 1、2。预加载与显式资源持有随后已实现；Godot 后台资源加载仍延期。容器操作观察、临时页历史选项、返回请求与页面焦点均延期；工具增强、编辑器、Analyzer、Replace、自动实例池、全局路由和项目默认层级继续不纳入。用户随后已授权实施，核心、适配器、Demo 与测试已同步迁移，交付见 9.6。

建议实施顺序：确定转场上下文、配置优先级和表现恢复协议 → 重构核心转场契约与 Godot 动画适配 → 确定遮罩提供、共享/逐层、点击请求及所有权协议 → 实现模态遮罩管理 → 迁移 Demo 弹窗资源并补齐业务流程与故障验证。整体遵守无历史兼容要求，不保留旧转场接口或资源自带遮罩的双轨默认行为。

选中项实施前确定最小 API 与失败边界；实现同步更新适配器、受影响生成调用、游戏 Demo、操作说明和测试。验收包括实际业务流程及取消/故障路径；多容器仲裁、实体手柄、性能和导出平台未验证时如实标注，不把一个 Godot Demo 等同所有引擎适配完成。

### 9.5 V4 转场使用与执行契约（已实现）

用户要求从使用者角度明确第 1 项的实现与调用方式。建议保持 PushAsync/PopAsync/PopToAsync/SwitchAsync/OpenAsync 等业务入口不变，动画通过同步配置自动参与这些操作，调用方 await 同一个操作即可等待准备、动画、提交及必要清理，不另调用 Play。

#### 配置与常用调用

实际 API（GodotTransitions 属于 Godot 适配器，非纯核心）：

```csharp
ui.DefaultTransition = GodotTransitions.Fade();
inventoryStack.DefaultTransition = GodotTransitions.SlideHorizontal();
settingsBody.DefaultTransition = GodotTransitions.Fade();
modals.DefaultTransition = GodotTransitions.ScaleFade();

await inventoryStack.PushAsync<ItemDetailsView>(itemArgs);
await inventoryStack.PopAsync();
await settingsBody.PushAsync<GraphicsView>();
await tabs.SwitchAsync("Materials");
```

强类型和注册式使用同一优先级。依次取请求显式配置、View 的 `Transition`、直接容器的 `DefaultTransition`、上下文的 `DefaultTransition`。上下文初值是 `Transitions.None`。显式指定 `Transitions.None` 即停止继承。注册式调用的 `playAnimation: false` 直接跳过动画。容器配置仅针对直接管理的子项，不影响自身和后代容器。

单界面覆盖放在构造或初始化中，在首次进入前完成：

```csharp
public SettingsView()
{
    Transition = GodotTransitions.Fade(duration: 0.18);
}

public ConfirmView()
{
    Transition = GodotTransitions.ScaleFade(duration: 0.14, fromScale: 0.96);
}

public StaticPanelView()
{
    Transition = Transitions.None;
}
```

配置变化只影响后续转场；进入/退出准备前捕获所用配置，准备与动画中不替换正在执行的配方。参数非法直接报错。配方可以复用，但不能在配方实例上存当前 Node、Tween 或动画前状态，防止多个容器或实例共享配置时互相污染。

#### 前进、返回与显示对象

Stack Push：源向左退出、目标从右进入；Pop/PopTo：源向右退出、目标从左进入。初次 Push 无源，仅播放目标进入；最后一次 Pop 无目标，仅播放源退出。PopTo 只涉及当前页与目标页，中间历史项直接清理。方向由容器操作提供，不根据类型名、资源名或调用方维护的布尔值猜测。SlideHorizontal 是栈前进/返回预设，非栈使用需要固定方向的滑动预设或自定义动画；Tab 默认示例用 Fade，不自行推断页签顺序。Modal 打开只动画新弹窗，底层弹窗仅失活，不强制离场；Panel Hide/Show 分别退出/进入，已显示 Single 的重复 Open 不重播。

Godot 默认目标为 Node 的显示对象；滑动/缩放若根由布局 Container 控制，项目资源提供独立的内容包装层。候选 `targetPath` 参数可指定该包装层，例如 `GodotTransitions.ScaleFade(duration: 0.16, fromScale: 0.94, targetPath: "Window")`；相对 Node 显示根解析。路径缺失/类型不匹配报错。其他引擎提供自己的配置入口，核心不解析引擎控件路径。窗口内容与模态遮罩独立动画，不能把遮罩一起缩放。

#### 执行与自定义扩展

核心提供不可变 TransitionContext，包含当前 Node/Element、Container、Source/Target、生命周期原因、进入/退出阶段和容器给出的方向；尽量复用 LifecycleContext，不重复维护导航状态。IUITransition 表示可复用配方，以同步 Create(context) 创建 IUITransitionRun；执行对象提供 PlayAsync(token) 和同步 Restore()，Restore 同时归还表现并清理播放状态。逐次状态由执行对象持有，不能在共享配方内保存。

正常业务只使用预设；特殊动画实现转场配方与执行对象即可，取得源/目标后可控制伙伴相关效果，业务仍调用容器 API。Godot AnimationPlayer 接入使用指定进入/退出动画及明确的表现恢复约定；不能宣称框架能自动恢复任意脚本/音频/方法轨道副作用。动画查找失败直接报错，不退回 Fade；标准预设负责保存其修改的颜色/位置/缩放等原值。

V4 已将旧“准备退出并播动画，再准备进入并播动画”重构为：操作守卫和输入锁 → 源退出准备 → 目标进入准备 → 建立各自执行对象并捕获原表现 → 源/目标动画同时播放 → 全部完成后一次提交 → 解锁并发送完成通知 → 必要清理。两项的准备仍依序执行；动画重叠不开放容器操作并发。转场临时绘制顺序由容器处理：Push 目标在前，Return 源在前；与最终排序区分，失败恢复原排序，不添加全局层级预设。

每项动画的任务都要观察。效果出错时记录原异常，其余效果继续。操作取消时请求全部停写，后续恢复和必要清理不被同一取消令牌跳过。退出项在恢复动画基线前临时隐藏，随后由容器统一提交最终显隐。详见[可选转场的失败隔离](#可选转场的失败隔离)。

本节记录用户授权实施后的实际契约，取代此前建议。Source Generator 调用入口未变；旧 IUITransition.PlayAsync(element, entering, token)、Restore(element, visible) 与 GodotFadeTransition 已删除，工程内所有实现同步迁移。

### 9.6 V4 模态遮罩实际契约与交付记录（2026-10-02）

用户已授权实现 V4 的 1、2，两项均已落实。遮罩配置为同步 `ConfigureBackdrop(IUIBackdropFactory factory, ModalBackdropMode mode = Shared)`，要求没有打开项且不在操作中；Shared/PerModal 两种模式。`CurrentBackdrop` 查询当前项的遮罩。未配置提供方的纯核心可以管理无显示的逻辑模态，不自动创造后端显示；Godot 项目显式接入默认可用提供方：

```csharp
modals.ConfigureBackdrop(GodotBackdrops.Dim(Track), ModalBackdropMode.Shared);
// 或明确使用 PerModal；Dim 可配置颜色与独立的淡入/淡出时长。
```

IUIBackdropFactory.CreateAsync(mount, requestDismiss, token) 返回容器独占管理的 IUIBackdrop。提供方负责失败前尚未移交对象的释放；成功返回后容器负责显示、排序和销毁。IUIBackdrop 提供 ShowAsync/HideAsync、同步 Restore(visible)，以及 IUIElement 显隐、输入、排序与 DisposeAsync 契约。Godot Dim 是 owned ColorRect，不是逻辑层级中的项目节点。弹窗资源移除全屏遮罩，仅保留内容；根和全屏布局允许鼠标穿透，内容面板阻挡输入，动画指定 Center 包装层。

Shared 首次打开创建并淡入一张遮罩；再次打开复用并放到当前弹窗下、旧弹窗上，不重复加深背景。关闭顶层时遮罩重新排到恢复项下，最后一层关闭才淡出并释放。PerModal 每层独立创建，排序为遮罩/内容交替，关闭只释放该层。强制节点/容器销毁也等待必要遮罩清理；内容清理失败仍释放遮罩。物理释放沿用 Godot QueueFree 帧末语义。

遮罩动画与窗口动画独立并行（2026-10-07 更新）：先完成窗口资源创建、初始化、遮罩创建与窗口进入准备，再启动新遮罩和窗口入场动画；关闭时先完成退出准备，再并行播放窗口与需要移除的遮罩退出动画。共享遮罩仍被下层弹窗使用时不退出，嵌套开关不重复播放遮罩动画。整个操作等待两侧结束才提交输入／焦点或销毁资源。窗口动画与遮罩动画互不取消。单项表现出错时记录异常，仍须正确设置遮罩的显隐和输入拦截。playAnimation:false 对窗口和遮罩一致生效，不新增公开动画编排 API。

并行时序验证（2026-10-07）：核心／生成器 173 项通过，新增 8 项覆盖准备完成后启动、两侧完成前不提交／释放、窗口或遮罩失败后的同伴取消与收尾、调用取消及容器销毁。原有 Shared／PerModal、关闭返回、结果等待和无动画流程继续通过。两端共用核心实现，Demo 操作说明与中英文指南同步；全仓库链接／锚点、32 组双语示例检查通过。本轮未启动 Unity／Godot，未新增原生动画验收结论。

`UINode.DismissRequested` 为可选 `Func<CancellationToken, Task>` 业务处理器。普通设置配置为 this.CloseAsync(cancellationToken: token).AsTask()，Confirm 配置为 Complete(false) 并返回已完成任务。`RequestDismissAsync(token)` 返回 Task<bool>：处理器缺省是明确的“不允许外部点击关闭”，返回 false；已处理返回 true；不存在模态、失去输入、操作中或重复并发请求直接报错。异步业务失败原样传播，不转换为 false。该入口只用于模态外部点击，不扩展为未选择的 Esc/返回路由系统。

GodotBackdrops.Dim 要求提供 `Action<Task>` 观察入口。Demo 使用已有 Track，任务由应用持有，在帧入口直接读取已完成任务的结果，原始异常交给 Godot 报错，不手工捕获、包装或强制退出；即使遮罩已 QueueFree 也不丢弃任务。没有 async void、后台任务或遮罩自身销毁时停止观察的机制。没有处理器时遮罩仍拦截鼠标，不穿透背景。

模态准备与转场期间使用计数式上下文临时输入锁，阻挡背景键盘/鼠标而不提前改变 IsActive；在提交或失败结束时归还，容器单独销毁导致操作取消也归还锁。稳定 InputOwner 与生命周期仍在提交点变化。普通 Stack/Tab/Panel 继续只锁其操作容器。祖先显隐与临时输入锁传播到遮罩显示与点击资格。不同模态容器同时争用输入尚无仲裁协议，在捕获焦点/加锁前与提交前都明确检查并报错，不覆盖另一个容器的输入所有者。

IUIElement 增加 CaptureOrder/RestoreOrder，捕获不透明排序快照，Godot 使用兄弟索引；所有后端实现须同步迁移。转场临时排序在成功或失败后恢复，当前模态最终排序由容器负责。节点移除增加可等待的后端附属资源清理阶段，不丢弃遮罩 DisposeAsync 任务。所有附加清理原异常仍通过 UIFailure.GetSecondaryExceptions 暴露。

Demo 已迁移：项目默认 Fade；背包详情/手记栈 SlideHorizontal 自动反向返回；设置内部页面 Fade；设置/确认 ScaleFade 只作用于内容包装层。设置外部点击关闭，确认外部点击为正常取消；日常演示默认共享遮罩，自测同时覆盖 PerModal。资源与素材复用原 Adventure/Nunito，无新增下载或 Gameplay。

验证：构建 0 警告/0 错误；核心与生成器 **86 项测试通过**（V3 的 59 项 + 27 项 V4 用例）。Godot headless 与原生 OpenGL 自测 **12 场景通过**；适配器专项断言覆盖滑动方向、原 tint/alpha/位置/缩放/pivot 恢复、取消、AnimationPlayer 接入；模态专项覆盖共享/逐层排序、真实 GuiInput 信号回调、正常 false 结果、设置关闭、强制释放与焦点恢复。这里的 GuiInput 回调验证不等于完整的实体鼠标输入设备测试。

**15 个独立故障夹具均退出 1 并记录异常**：原 12 项加 transition-target、backdrop、backdrop-dismiss。设置与嵌套确认原生截图已目视检查，顶部内容清晰且共享遮罩只加深一次背景；截图与日志在被忽略的 artifacts，不入库。未验证全部分辨率、实体手柄、导出平台或其他引擎；AnimationPlayer 任意业务脚本/方法/音频轨道副作用需项目恢复，未承诺自动撤销。Godot 资源加载仍同步，预加载及返回/页面焦点扩展不属于 V4。

## 10. V5 实现与后续候选

### 10.1 方向与依据（2026-10-02）

用户确认优先覆盖 UnityScreenNavigator（USN）的能力，并授权实现能力清单中的 6、7、8：单次动画开关，以及统一的上下文动画选择。7、8 合并为同一能力，只保留一个同步选择包装函数 `Transitions.Select(Func<TransitionContext, IUITransition>)`。实际契约见 10.6，验收见 10.7；其他候选尚未授权实施。不新建未指定的 V5 开发文档。

覆盖指解决相同游戏 UI 需求，不要求照搬 Page/Sheet/Modal 基类、Unity 组件或全部方法重载。Node 模型、直接容器 API、内嵌 Tab、无历史兼容、原异常传播和同步/异步边界继续有效；不因参考 USN 而引入 Replace。

依据：[USN 官方 README](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md) 与 [PageContainer 源码](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/PageContainer.cs)，2026-10-02 核对 master；属于文档/源码审计，未运行 USN 项目。

### 10.2 USN 能力覆盖审计（补充核对）

此前五项是 V5 优先候选，不是全部剩余差距。不能把“存在自定义扩展接口”写成“开箱即用能力已经完整覆盖”。本次按 README 功能章节、Page/Sheet 实现与本工程实际代码核对，分为已有对应能力、缺口及实现方式差异；不宣称穷尽 USN 的每个内部 API、发行版本和 Unity 插件组合。

#### 已有主要对应能力

| USN 能力 | 本工程实际对应 | 限制 |
| --- | --- | --- |
| Page 历史、逐层返回、返回指定历史项 | Stack Push/Pop/PopTo | 使用具体实例，未复制数量/字符串 ID 全部重载 |
| 基础 Modal 嵌套和关闭 | Modal Open/Close/CloseTo，额外支持结果等待 | 已支持返回具体下层实例，实际契约见 10.4 |
| 页面生命周期及外部处理器 | V2 生命周期、AddLifecycle/RemoveLifecycle | 外部处理器执行顺序仍有差距，见 15 |
| 通用、逐页和自定义转场 | Context/Container/Node 配方继承及自定义执行对象 | 6—11 动画能力已由 V5 与本轮补齐；后端编辑器配置仍待规划 |
| 伙伴页面参与动画 | TransitionContext.Source/Target、V5 Transitions.Select | 已支持同一函数按阶段、来源/目标和业务状态选择配方 |
| 编辑器动画接入 | Godot AnimationPlayer | 属于 Godot 对应方案，未实现 Unity Timeline 适配 |
| 基础模态遮罩和外部点击 | 工厂、Shared/PerModal、DismissRequested | 不等同 USN 全部策略与时序，见 13 |
| 内嵌页面复用和互斥切换 | Tab Bind/Switch | 符合已确认默认工作流；隐藏当前项和动态资源项另列 |
| 页面数据和创建定制 | 创建参数、类型工厂、初始化生命周期 | 没有照搬 onLoad 回调或特定 DI 系统 |
| 销毁清理、容器子树释放 | Node/Context DisposeAsync | 不复制 USN 后台未等待清理；本工程必须观察失败 |

#### 剩余能力与配置差距清单

编号 1—5 延续此前候选，6—16 为本轮补充。缺失配置能力不等于完全无法自定义实现；以下明确区分。

| 编号 | 能力 | 当前差距 | 游戏使用场景 |
| --- | --- | --- | --- |
| 1 | 资源取得、实例创建分离；异步加载与释放 | 已实现 IUIResourceLoader → IUIResource → IUIElement；Godot 同步取得资源，独立归还持有 | 大型界面按需加载和关闭后归还资源 |
| 2 | 预加载与显式释放 | 已实现 Context.PreloadAsync<T> 与 UIResourceLease.Dispose | 菜单预备背包/商店资源 |
| 3 | Modal 一次返回指定下层实例 | 已实现 CloseToAsync(target)，一次提交，不逐层激活 | 商品确认后直接回商店 |
| 4 | 临时页不保留历史 | 每次 Push 都保留 | 资源准备页不出现在返回路径 |
| 5 | 容器整体操作前后回调 | 只有节点生命周期与状态通知 | 外壳统一同步标题/返回按钮 |
| 6 | 单次操作选择是否播放动画 | V5 已实现容器操作的 playAnimation 选项，生成 API 和遮罩同步透传 | 首次恢复菜单立即显示，之后操作正常动画；不临时改共享配方 |
| 7、8 | 根据转场上下文选择动画 | V5 已实现 Transitions.Select 与 TransitionContext.Phase | 阶段、来源/目标等条件由同一函数判断，覆盖推进/返回差异和不同来源的进入表现 |
| 9 | 转场绘制顺序配置 | 本轮补齐 Node.TransitionOrder；高值在转场中置前，同值保留原推进/返回默认 | 旧页覆盖新页退出，而不是始终由新页盖住旧页 |
| 10 | 动画参数配置 | 本轮补齐 Godot Simple 起止帧、延迟、Tween 缓动，预设支持同样时序配置 | 美术调整移动与淡入节奏，不为每套参数写自定义配方 |
| 11 | 转场状态、类型、进度及变化通知 | 本轮补齐 Node 状态/阶段/进度和 TransitionChanged，配方可报告进度 | 窗口动画期间协调外壳装饰/按钮状态；这是运行能力，不能自动视为诊断系统 |
| 12 | 转场输入控制策略 | 普通容器固定锁局部，模态临时锁全局；普通容器不能选择锁整个 Context | 全屏菜单切换/准备期间同时阻挡独立侧栏入口；普通局部切换仍允许其他容器交互 |
| 13 | 更多遮罩策略及时序 | Shared 会移到顶层下，PerModal 每层创建；没有始终位于首层下及动画前/后重排的全套选项 | 某项目希望嵌套弹窗不再暗化底层弹窗，或旧弹窗退出后才移动遮罩 |
| 14 | 隐藏当前 Tab 项并进入无选中状态 | 已实现 HideAsync，清空 Current/CurrentName，保留绑定页面 | 某互斥侧栏收起当前页面，但保留外壳和全部页面实例 |
| 15 | 外部生命周期处理器顺序 | 业务虚方法先执行，处理器按注册顺序；不能声明先于业务/后于业务及优先级 | 通用数据准备行为先于 View 进入，另一个行为在业务处理后执行 |
| 16 | 独立资源动态 Tab 项 | 当前 Bind 采用既有实例，没有从注册资源创建项的直接入口 | 项目扩展页面来自独立资源；内嵌 Tab 仍是默认，不替换已有工作流 |

来源：[USN 转场章节](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md#screen-transition-animation) 对应 7—10；[其他功能](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md#other-features) 对应 3、4、11—13；[SheetContainer 源码](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Sheet/SheetContainer.cs) 对应 6、14、16；[Page 源码](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/Page.cs) 对应 7、11、15；资源和回调依据见 10.4。这里只记录差距，不据此授权全部实现。

补充语义：14 是隐藏当前项、Current 变为无选中，区别于父容器整体隐藏。16 指加载资源并实例化后纳入 Tab，不把 USN PreloadedAssetLoader 解释成接管已挂载的场景实例。13 的 USN Only First Backdrop 与本工程 Shared 重排并不相同。12 的允许交互不意味着同一容器允许并发操作，USN 也禁止同一容器转场中再次切换。

**15 的 USN 源码补充（2026-10-02，master，仅静态核对）：** [Page.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/Page.cs) 提供 `AddLifecycleEvent(IPageLifecycleEvent lifecycleEvent, int priority = 0)` 与 RemoveLifecycleEvent，Page 自身在 AfterLoad 以 priority 0 纳入同一个集合；[PageExtensions.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/PageExtensions.cs) 还支持仅注册指定阶段的委托，不要求完整处理器实现。README 中 Modal/Sheet 也有对应接口。它同时支持继承业务回调和外部生命周期组合，AddLifecycle 概念不是本工程独有。

[CompositeLifecycleEvent.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/CompositeLifecycleEvent.cs) 的 Task/IEnumerator 阶段按 priority 从小到大执行，各组完成后才执行下一组；同一 priority 组内并发启动，不保证完成顺序。因此负值在 Page 的可等待阶段之前、正值之后，不应照搬为本工程的注册顺序语义。其同步 Action 重载直接遍历 Dictionary.Values，没有显式按 priority 排序；当前源码不能据此保证 Did 等同步通知也遵循数值优先级。未运行 USN，不据此宣布所有版本有同样表现或引入本工程新 API。本工程 BeforeNode/AfterNode 仍为建议，尚未授权实施。

#### 配置便利、后端特性和有意采用不同方式的部分

| USN 功能/方式 | 本工程差异 | 处理判断 |
| --- | --- | --- |
| 每个容器覆盖资源加载器 | 目前只在 UIContext 配置 Loader | 有需要时纳入 1 的资源来源协议；不默认增加多套资源缓存 |
| 直接注册已加载 Prefab 引用 | 内嵌 Element 可绑定；资源注册仍使用字符串，Godot 未提供 PackedScene 引用注册便利入口 | 与资源预加载不同，可作为后端便利能力；不要误称已完整提供 |
| Inspector 配置动画、遮罩、加载器 | 当前以 C# 配置和 Godot 场景资源为主 | 编辑器配置是易用性差距，后续独立规划；不把 Unity Inspector 放进核心 |
| Container.Of/Find、全局 Instances | Root/Parent/GetChild、项目持有引用 | 层级定位可实现；缺少直接查祖先/深层名称的便利 API，但不因此引入全局静态注册表 |
| 按数量/ID 返回、指定字符串实例 ID | 当前主要通过具体实例定位 | 功能需求可对应，全部重载不是必须补齐的功能 |
| 同步资源加载选项 | Godot 默认 loader 同步加载；公共容器流程仍需等待生命周期/转场 | 资源是否同步与整个开窗 API 是否同步是两件事，不能为方法数量而增加同步阻塞入口 |
| Container 内容裁剪、布局填充 | Godot 资源设置 ClipContents/锚点；Demo 已使用包装层和裁剪 | 引擎适配/资源职责，不新增渲染无关核心的矩形裁剪系统 |
| Coroutine/Task/完成回调多种等待方式 | C# Task/ValueTask 和应用任务观察 | 当前足以观察结果/异常，不必复制 Unity 协程句柄 |
| Resources/Addressables、Timeline、ScriptableObject | 目前 Godot 实现；Unity 专用适配未实现 | 不能宣称支持 Unity 后端；属于后续引擎适配交付，不是核心流程缺失 |
| Pop 后实例复用/实例池 | 本工程 Stack/Modal 关闭后销毁；Panel Hide 和 Tab 保留 | USN 也不复用已 Pop 项；实例池不是 USN 缺口，不自动新增 |

所以不能概括为“仅剩五项”。后续规划同时保留完整差距清单与每版优先范围；不把所有差异都认定为必须照搬的设计。

### 10.3 当前范围与其他候选

| 编号 | 功能 | 实际游戏场景 | 建议 |
| --- | --- | --- | --- |
| 1 | 资源加载与实例创建分离；持有/释放；Godot 真正异步加载 | 较大的背包、商店按需加载，关闭后正确归还资源 | 持有/释放已实现；后台加载暂缓，见 10.4 |
| 2 | 预加载与显式释放 | 主菜单提前准备设置/背包，进入详情前准备下一页 | 推荐，依赖 1 |
| 3 | 弹窗一次返回指定下层实例 | 商店→商品详情→购买确认，完成后直接回商店，避免逐层闪现 | 推荐 |
| 4 | 临时栈页面不保留历史 | 菜单→资源准备页→目标页面，返回时跳过准备页 | 次优先，可选 |
| 5 | 容器整体操作回调 | 背包外壳统一更新详情/手记标题与返回按钮，子页面不重复通知 | 次优先，可选 |

上表保留此前 1—5 的候选用途，不代表当前执行顺序。用户已指定先实现 **6、7、8**，实际契约见 10.6；1—5 尚未授权实施。

### 10.4 实现与 API 方向

资源流程 1、2、Modal 返回 3 与 Tab 收起 14 已由用户选择并实施；其余为候选，名称、签名及细节在用户选择后定稿。

#### 1、2. 资源流程与预加载（已实现）

[USN 资源加载](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md#loading-screen-resources) 支持替换加载器与资源释放；[预加载](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md#preloading) 提供 Preload/ReleasePreloaded。此前加载接口直接返回实例，无法表达纯资源预加载；已替换该接口，不保留兼容入口。

流程为“取得可实例化资源 → 同步创建/挂载实例 → 节点初始化 → 容器流程”。后端实现资源句柄，核心不依赖 PackedScene/GameObject。普通 Open/Push 自动取得所需资源，使用者继续使用已有容器 API，不为普通开窗增加手动资源管理。

预加载只持有资源，不调用节点工厂、不创建显示实例、不执行生命周期。公开入口如下，普通项目只需使用第一个入口和返回的句柄；清单驱动的批量预载使用非泛型重载，两者语义相同：

```csharp
Task<UIResourceLease> UIContext.PreloadAsync<T>(CancellationToken cancellationToken = default)
    where T : class, IUINode;
Task<UIResourceLease> UIContext.PreloadAsync(Type nodeType, CancellationToken cancellationToken = default);

// 适配器协议：加载不实例化，实例化不异步。
Task<IUIResource> IUIResourceLoader.LoadAsync(string resource, CancellationToken cancellationToken);
IUIElement IUIResource.Instantiate(IUIElement? mount);
void IUIResource.Dispose();
void UIResourceLease.Dispose();

// 菜单预备资源；窗口创建成功后可以归还预加载持有。
var prepared = await ui.PreloadAsync<InventoryWindowView>();
var backpack = await windows.OpenAsync<InventoryWindowView>();
prepared.Dispose();
// backpack 仍可显示、隐藏、恢复；关闭时归还实例自己的持有。
await backpack.CloseAsync();
```

非泛型重载按注册类型解析资源路径，接受手写 `Type[]` 清单；空类型报 `ArgumentNullException`，未注册类型与无资源节点沿用与泛型重载相同的错误。

容器销毁时释放仍由它持有的实例和资源。已关闭且由 `UIContext` 缓存的实例可跨容器复用。切换场景时，保留同一上下文才能保留这些实例。仅需保留资源时，由调用方持有预加载句柄。只预加载资源时，实例化与节点初始化仍在首次打开时发生。需要提前创建显示实例时见[第 48 节](#48-资源预加载与实例预热)。

句柄同步、幂等释放；只能在宿主 UI 线程操作。未注册类型、没有资源的结构性类型、已销毁 Context 均明确报错，不返回空凭据。最后一个持有释放后移除资源记录，下一次显式请求重新取得；不缓存没有持有者的已完成资源。

同一 Context 内按注册资源字符串（Ordinal 精确匹配）合并正在加载的请求和仍有持有者的资源；不同类型注册相同路径也共享。每个等待者先独立保留一次持有，成功后转为句柄/实例持有。取消等待立即结束该调用，只归还自己的保留，不取消共享加载；即使最后等待者取消，也将已经开始的加载收尾并归还结果。Context 销毁先取消节点/预加载等待，随后取消底层加载、等待收尾、释放所有剩余句柄；外部保留的句柄之后再次 Dispose 不重复释放。

加载/创建/清理失败记录并传播原始异常，不包装、不缓存失败为成功、不自动重试。取消后的无人等待加载仍可能失败：立即记录原异常，由 Context.DisposeAsync 传播无人观察的失败，不遗失后台错误。正常调用已观察到的加载失败不在 Context 销毁时重复抛出。清理失败保留首个异常并按既有 UIFailure 契约附加其他异常。资源持有在显示实例清理之后归还；显示清理失败也执行资源清理。

Godot 默认 loader 在场景线程调用 `ResourceLoader.Load<PackedScene>`，再以已完成的 Task 返回 `IUIResource`；因此 `LoadAsync` 不代表后台加载。加载无法中断，但返回后会再次检查取消令牌。`Instantiate`/`AddChild` 同样留在场景线程。Godot 4.7.2 .NET 的 `LoadThreadedRequest`/`LoadThreadedGet` 路径在完整 Demo 退出时产生 RefCounted 泄漏警告；改为同步加载后，完整自测不再出现 ObjectDB 或资源仍在使用警告。缺失资源仍抛出明确 `IOException`，已有 C# 异常原样传播。依据：[Godot ResourceLoader](https://docs.godotengine.org/en/stable/classes/class_resourceloader.html)。

Godot 资源释放清空此持有对象的 PackedScene 引用，不对引擎可能共享的托管 PackedScene 包装对象调用 Dispose，不强制 GC。这里只保证归还框架引用；实际内存/显存回收受实例、其他使用者、引擎缓存及托管 GC 影响。借用的内嵌 Tab 不另行加载或持有资源，仍由其父场景拥有。

Demo 菜单初始化时预加载背包外壳，首次开窗成功后释放预加载句柄；内部背包页/详情仍按需加载，Hide 保留实例与资源。主菜单没有缓存按钮或诊断面板，正常流程不人工延时；延时加载仅用于显式取消测试。实例池、LRU、内存预算不在本次范围。

#### 3. 弹窗一次返回指定实例（已实现）

[USN 多层返回](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md#pop-multiple-screens-at-once) 同时支持 Page/Modal。本工程 Stack 使用 PopTo，Modal 使用 CloseTo；没有照搬数量/ID 等多个重载。

```csharp
Task ModalContainerNode.CloseToAsync(UINode target, bool playAnimation = true,
    CancellationToken cancellationToken = default);

await modals.CloseToAsync(shop); // 保留这个商店实例，移除其上的弹窗。
```

目标必须是同一容器中仍存活的具体实例；当前顶层正常完成。null、其他容器的节点、已移除/销毁节点仍直接报错。不按类型猜测，不使用全局 ID。CloseAsync 仍仅关闭当前项，和 CloseTo 共用关闭范围的实现，不通过循环调用 Close 模拟批量返回。

快捷返回（2026-10-07）：新增 `ModalContainerNode.CloseCurrentAsync(bool playAnimation = true, CancellationToken cancellationToken = default)`，供堆叠菜单的返回按钮／Esc 关闭当前顶层，无需项目先查询 `Current`。复用现有关闭范围、容器操作锁、遮罩、焦点、结果等待与清理协议；空容器直接抛 `InvalidOperationException`，不静默跳过。Unity／Godot 共用核心方法。

只有当前顶层执行 Exiting/退出动画/Exited；LifecycleReason.Return、Source=原顶层、Target=保留实例，动画 Phase.Exit、Direction.None。中间项暂时隐藏，逐层遮罩同步隐藏，避免顶层淡出时露出被跳过页面；它们不重新激活、不执行 Entering/Entered 或 Exiting/Exited，只在提交后的可见性变化和销毁流程中通知/清理。保留项仅恢复有效激活状态，不重播进入生命周期和动画。

一次提交最终模态列表和输入所有者；焦点采用紧邻目标的被移除项入场前捕获值，直接恢复到目标原来的焦点。准备期取消/失败恢复全部原弹窗可见性、遮罩和原输入所有者，不修改列表。提交后不回滚，结束通知或清理失败仍清理所有移除项，按首个原异常及 UIFailure 附加异常契约传播。提交后的必要清理不会被调用者取消而跳过。

Shared 遮罩保留并移到目标下；PerModal 仅最顶层遮罩播放隐藏动画，被移除的中间遮罩直接隐藏并释放，目标自己的遮罩保留。普通关闭最后项仍隐藏并释放其遮罩。显示和资源持有按节点销毁契约归还。

**结果等待。** 注册式与强类型提问都遵循[第 47.5 节](#结果弹窗的作答排队与取消)。未作答的弹窗被单独关闭、批量移除或销毁时，`ShowDialogAsync` 在必要清理完成后交付取消。若外部关闭失败且未作答的弹窗已恢复，玩家仍可继续作答。已受理答案或取消的弹窗在关闭或清理失败时交付原始错误。

Demo 使用商店 → 商品详情 → 确认订单 → 原商店的纯 UI 流程，无 Gameplay。确认页使用普通业务 Node，显式调用 CloseTo 后更新保留商店的订单展示，不强制所有确认 UI 都是结果弹窗。结果等待语义由核心及真实引擎自测另外覆盖。

#### 4. 临时页不保留历史

[USN 不保留历史](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md#dont-stack-pages-in-history) 用于加载页：显示时仍为当前页，推进下一页后才移除，返回时跳过。

候选 `stack.PushAsync<LoadingView>(retainInHistory: false, cancellationToken: token)`，生成器同步支持选项。A→临时 B→C 后历史为 A/C；进入 C 失败时 B 仍是当前页，不能提前销毁。属于 Push 的历史选项，不增加 Replace，不立即替换 A。

尚未推进下一页时仍能正常返回 A；连续临时页、初始临时页、取消和提交后清理失败须明确。若选中，Demo 以实际资源准备页衔接菜单/背包，不制造假网络或 Gameplay 场景。

#### 5. 容器整体回调

USN README 的生命周期章节为 Page/Modal/Sheet 提供容器 Before/After 回调，区别于外部节点生命周期。候选同步注册观察器，回调携带操作种类、Source/Target 与移除项；外壳在提交后根据当前页更新标题与返回按钮。

等待页面准备继续使用已有异步生命周期，不另建异步消息总线、否决守卫、操作队列或诊断系统。开始与成功提交通知点明确，不把失败报告为成功。回调异常记录并原样传播；提交后回调失败不回滚已提交页面，调用方必须能判断状态。订阅可明确移除并随宿主销毁解绑。

### 10.5 边界与交付

焦点记忆、返回输入路由、窗口置前、多个模态容器仲裁、编辑器与绑定生成不作为此次主范围。动态资源 Tab、12/13 的输入和遮罩策略仍保留为后续差距；6—8 已由 V5 实现，9—11 的后续补齐见第 11 节。内嵌 Tab 不因 USN 的动态 Sheet 工作流而被替代。Analyzer、诊断分析和 Replace 仍不引入。

用户选择后：定稿选中契约 → 重构核心与 Godot → 迁移受影响的生成器入口 → 更新游戏 UI Demo/操作说明 → 核心行为与故障测试、引擎验证 → 更新本文并自动本地提交。不保留旧加载接口转发兼容层。

本轮已同步修改核心、生成器、Godot 适配器与 Demo。V4 的 86 项测试与 12 场景保留为历史记录，V5 验收独立记录于 10.7。

### 10.6 实际契约：6、7、8 转场 API

本轮实现两项：6 的单次动画开关，以及 7、8 合并后的上下文动画选择。只保留一个同步选择包装函数；不引入阶段配置集合或规则 DSL。调用直接位于对应容器，不增加 Navigation/Selection 对象。未授权的资源重构、绘制顺序配置、缓动/进度、输入策略等不混入本次。

#### 6. 单次操作动画开关

所有实际执行进入/退出的容器操作增加 `bool playAnimation = true`，放在业务参数之后、CancellationToken 之前。平常调用不增加编码；需要瞬间显示时使用命名参数。

```csharp
await pages.PushAsync<ItemDetailsView>(args, playAnimation: false);
await pages.PopAsync(playAnimation: false);
await pages.PopToAsync(itemList, playAnimation: false);
await tabs.SwitchAsync("Graphics", playAnimation: false);
await windows.OpenAsync<InventoryWindow>(playAnimation: false);
await inventory.HideAsync(playAnimation: false);
await modals.OpenAsync<SettingsView>(playAnimation: false);
await settings.CloseAsync(playAnimation: false);
```

影响 Panel Open/Show/Hide/Close、Stack Push/Pop/PopTo、Tab Switch（名称和类型入口）、Modal Open/Close/ShowDialog。构造/注册/Attach/Bind/Dispose 不新增动画开关；显式销毁保持清理语义，不变成自动播放退出动画。未来新增操作若包含转场再遵循相同约定。

实际主要签名：

```csharp
// Panel 与 Modal 的 Open 统一形状，各自在自己的容器类型上声明。
Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true,
    CancellationToken cancellationToken = default) where T : UINode;
Task<T> PushAsync<T>(object? args = null, bool playAnimation = true,
    CancellationToken cancellationToken = default) where T : UINode;
Task PopAsync(bool playAnimation = true, CancellationToken cancellationToken = default);
Task PopToAsync(UINode target, bool playAnimation = true,
    CancellationToken cancellationToken = default);
Task SwitchAsync(string name, bool playAnimation = true,
    CancellationToken cancellationToken = default);
// Show/Hide/Close 同样采用 (node, playAnimation = true, cancellationToken = default)。
```

注册式 Panel 的核心 `OpenAsync<T>` 在省略 args 或显式传 null 时取回已打开的 Single。首次打开和从关闭缓存复用时仍需传入节点要求的参数。生成器为参数化节点只提供带业务参数的签名，防止 `bool args` 与 `bool playAnimation` 产生重载歧义。例如 `OpenShopViewAsync(false)` 将 `false` 作为业务参数，`OpenAsync<ShopView>(playAnimation: false)` 可恢复已隐藏的单实例。

`false` 仅取消该次操作的框架转场表现：不调用动画选择函数、不创建/播放节点动画执行对象、不进行只为动画服务的临时排序。模态遮罩同样即时达到所需显隐状态；必要创建/重排/释放仍执行。IUIBackdrop 的 ShowAsync/HideAsync 也接收相同开关，由后端显式即时设置最终表现，不利用 Restore 冒充正常进入/退出，Restore 继续表达失败恢复。

资源等待、初始化、Entering/Exiting、提交、Entered/Exited、输入/焦点交接及清理完整执行，失败继续传播。调用仍可能需要等待，保留 Async；不能提供阻塞式同步 Open。业务自己在生命周期内执行的动画不受此开关自动控制，也不尝试暂停任意引擎动画。

`true` 采用已配置的配方，其中明确配置的 `Transitions.None` 仍是即时表现；该参数不是强制所有项必有动画。Panel 已显示 Single 的重复 Open 仍返回现有实例，不因 true 重播。ShowDialog 的该参数覆盖它所管理的开场和最终关闭；Complete(result) 保持同步结果提交，不新增动画控制。等待取消后的必要关闭也沿用这次调用的开关并继续观察异常。

Source Generator 类型化入口同步增加并传递 `playAnimation`，包括自动对话框调用；业务参数仍保持生成的具体类型。旧签名调用点、Demo 和测试同步迁移，不留兼容转发重载。此次只有一个操作选项，不预建装满未来字段的 Options 类型，也不增加逐次传入源/目标配方的第二套配置。

#### 7、8. 统一的上下文动画选择

阶段、来源/目标和业务状态都是选择动画的输入，统一由普通 C# 函数表达。新增且只新增一个选择包装入口：

```csharp
public static class Transitions
{
    public static IUITransition Select(
        Func<TransitionContext, IUITransition> select);
}
```

Transitions 位于纯核心，不依赖 Godot/Unity；包装对象是内部实现，用户只接触现有 IUITransition。Select 同步创建包装配方，不执行选择函数、不创建动画运行对象，也不需要 await。固定动画直接赋值；需要动态选择时才包装：

```csharp
var fade = GodotTransitions.Fade();
var slide = GodotTransitions.SlideHorizontal();
var scale = GodotTransitions.ScaleFade();

ui.DefaultTransition = fade;

pages.DefaultTransition = Transitions.Select(context => context.Phase switch
{
    TransitionPhase.PushEnter => slide,
    TransitionPhase.PushExit => fade,
    TransitionPhase.PopEnter => fade,
    TransitionPhase.PopExit => slide,
    _ => fade
});
```

同一函数可以同时处理阶段、来源、目标和业务状态，不需要区分“阶段配置”与“条件配置”：

```csharp
// 放在详情页构造或 OnInitializeAsync 中，首次进入即生效。
Transition = Transitions.Select(context => context.Phase switch
{
    TransitionPhase.PushEnter when context.Source is ItemListView => slide,
    TransitionPhase.PushEnter when context.Source is CodexView => scale,
    TransitionPhase.PopExit => fade,
    _ => fade
});

// 基础 Node 按名称选择，不要求具体 View 类型。
tabs.DefaultTransition = Transitions.Select(context =>
    context.Phase == TransitionPhase.Enter &&
    context.Source?.Name == "General" && context.Target?.Name == "Graphics"
        ? scale
        : fade);
```

ItemListView/CodexView 是示例业务类型，不是内置节点。复杂分支可以写 if/switch、模式匹配和项目纯查询，也可直接传方法 `Transitions.Select(ChooseTransition)`，方法签名 `IUITransition ChooseTransition(TransitionContext context)`。预设在配置时创建并复用，选择函数只返回配方；真正自定义动画表现仍实现已有 IUITransition/IUITransitionRun。

固定动画使用 `node.Transition = fade`。无需 TransitionSet、With、When、阶段槽、规则优先级、默认配方参数或额外的公开选择器接口。之前阶段专用配置和条件选择的两套 API 已由本节完全取代，不保留旧候选设计并行路径。

#### 转场上下文与阶段

TransitionContext 增加只读 `Phase`，继续提供 Node、Element、Container、Source、Target、Direction、Reason 和 Lifecycle。公开枚举仅描述实际执行的阶段，不再表达可继承的配置槽：

```csharp
public enum TransitionPhase
{
    Enter, Exit,
    PushEnter, PushExit,
    PopEnter, PopExit
}

// TransitionContext 中新增：
public TransitionPhase Phase { get; }
```

| 操作 | 退出项阶段 | 进入项阶段 |
| --- | --- | --- |
| Stack Push | 原当前页 PushExit | 新页 PushEnter |
| Stack Pop/PopTo | 原当前页 PopExit | 恢复页 PopEnter |
| Tab Switch | 旧项 Exit | 新项 Enter |
| Panel Open/Show | 无 | 目标 Enter |
| Panel Hide/Close | 目标 Exit | 无 |
| Modal Open | 无（底层只失活） | 新弹窗 Enter |
| Modal Close | 顶层 Exit | 无（下层恢复输入，不重播入场） |

阶段由容器提供的方向和进入/退出信息计算，不根据名称猜测。首次 Push 只有 PushEnter，最后 Pop 只有 PopExit，PopTo 中间项仅清理。PushEnter/PopEnter 不自动改成 Enter，项目需要通用进入判断可使用 context.Entering；同理退出。返回恢复与新建进入不因此新增生命周期回调。

Source 是该操作切换的起点，Target 是将显示/恢复的项；两侧动画取得相同的 Source/Target，Node 表示当前动画所属项。无源/目标时保持 null。Modal Close 的 Target 可以是下层弹窗，不意味着为它重播进入动画。

#### 配置继承、解析和异常

`UIFramework.Transitions.Select` 由 Core 提供。两端使用各自的效果工厂，选择器共用同一个入口。请求、节点和直接容器的 null 表示继承。显式指定 `Transitions.None` 跳过播放。实现 `IUITransition.Create` 需要返回即时运行对象时使用 `Transitions.None.Create(context)`。

选中普通配方就直接执行；选中 Transitions.Select 包装配方，则用本动画项的上下文同步求值一次，冻结返回的具体配方。没有函数规则列表、阶段槽查找或跨层合并。项目在函数里明确写默认分支，如 `_ => fade`；包装函数没有自动默认配方参数。无动画场景返回明确的 `Transitions.None`。

`Select` 的委托参数为 `null` 属于配置错误。执行选择函数时抛错、返回无效效果或创建执行对象失败，记录原始错误并略过相应效果，不再查找其他配方。`playAnimation: false` 直接跳过动画选择与播放。

选择函数应同步、只读，不负责资源加载、等待或播放；异步准备保留在生命周期。禁止在解析时改变框架配置、操作容器或发起嵌套变更，现有修改守卫需覆盖该阶段。包装配置可复用，但闭包中的业务状态可能变化，框架不复制闭包；每次操作解析后不再因为业务状态变化重新选择。

如果返回值是另一个 Select 包装配方，使用同一上下文继续解析，各个包装函数每项调用一次；重复遇到同一包装引用直接报循环配置错误，不无限递归。没有为组合增加第二种公开 API，也不接受 null 表示继续搜索。

#### 流程、验收和 Demo

playAnimation 与方向/阶段在操作开始时固定；新实例初始化后、Entering/Exiting 准备前，捕获源/目标所用配置并求出选择结果。准备之后才调用具体配方 Create，捕获动画表现基线。预设、自定义配方和选择包装最终进入同一个执行流程；配置变更仅影响后续操作。

保持 V4 源/目标并行动画、一次提交、各自报告错误、操作取消时共同停写并恢复表现的契约。false 仍等待资源、生命周期和清理；模态遮罩即时显隐。生成器只需透传动画开关，动画选择由项目配置，不为函数生成独立注册系统。

验收至少包括：默认/false 不污染其他调用；false 同时即时处理遮罩且生命周期仍等待/报错；实际 Phase 和四种 Stack 阶段及首次/末次/PopTo；Panel/Tab/Modal 阶段；固定配方与 Select 同一流程；Source/Target 的类型/名称/业务状态分支；函数每项仅求值一次且发生于准备前；异常/null 不改用其他配方；三层整套继承、共享配置和选择结果冻结；嵌套包装及循环错误；取消/动画失败恢复；生成器完整透传。

Demo 使用已有设置内嵌页面验证名称选择与单次即时切换，背包列表/详情/手记验证推进/返回阶段和来源选择；普通打开保持自然动画。具体业务路径与资源布局实施时核对，不为选动画创建不存在的图鉴页面或技术展台，不用历史 V4 验收宣称新能力已验证。

### 10.7 V5 验收记录（2026-10-02）

- 解决方案构建 0 警告、0 错误；核心与生成器共 108 项测试通过。覆盖六种 Phase、来源/目标、三层继承、准备前冻结、包装组合及循环、原始异常/null、只读变更守卫、逐次开关、资源/生命周期等待与失败、结果弹窗取消清理和遮罩开关。生成器测试编译并执行生成 API，验证业务参数、动画开关、CancellationToken 和结果透传。
- Godot 4.7.2 .NET 的 headless 与原生 OpenGL 自测均通过 15 场景。新增偏好名称选择、背包阶段/类型选择与即时返回清理、两种即时遮罩及生成对话框流程；既有 12 场景继续通过。
- 18 个独立故障夹具均记录异常并退出 1；新增 selector、selector-null、selector-cycle。异常路径不回退到其他配方或跳过失败。
- Demo 的内页初始化使用 playAnimation:false；偏好 Audio→Graphics 的进入使用缩放淡入，其他切换淡入淡出；背包列表/详情按推进和返回阶段组合滑动/淡入淡出，涉及手记时淡入淡出。自测验证即时切换，日常交互保留动画，不添加技术按钮。
- 偏好与手记原生截图已目视检查，无新增素材；复用既有已许可资源。日志与截图保存在被忽略的 artifacts，工具和构建产物不入库。
- 未验证全部分辨率、实体手柄、导出平台与其他引擎。Godot 资源加载仍同步；预加载、动态 Tab、其他 USN 差距继续待定。本次只读守卫约束框架变更，不能阻止闭包直接修改项目自己的状态，选择函数应保持纯查询。

## 11. 对比 USN 补齐动画能力（2026-10-02）

用户授权先对比 USN 补全动画能力。本轮已实现 9、10、11，继续沿用已实现的 6、7、8 和自定义配方、Godot AnimationPlayer 接入。输入策略（12）、更多遮罩策略（13）、生命周期处理器顺序（15）及资源流程等继续待定，不因本次授权混入。实际验收见 11.5，不新建未指定的版本文档。

### 11.1 调研与取舍

核对 USN master 的 [README](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/README.md)、[Page.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/Page.cs)、[SimpleTransitionAnimationObject.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/SimpleTransitionAnimationObject.cs)、[SimpleTransitionAnimationBehaviour.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/SimpleTransitionAnimationBehaviour.cs) 和 [SheetAlignment.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/SheetAlignment.cs)。只作官方文档/源码审计，未运行 USN 项目。

| USN 动画能力 | 本工程对应 |
| --- | --- |
| 默认、逐页、阶段和伙伴页面选择 | 既有 Context/Container/Node 配方继承与唯一 Transitions.Select；不复制配置槽或正则规则表 |
| playAnimation 单次开关 | 既有容器及生成 API，false 不选择/创建/播放配方 |
| RenderingOrder | 新增 Node.TransitionOrder，转场期间比较源/目标优先级并在结束恢复原显示顺序 |
| 简单动画的 Delay/Duration/Ease、Before/After 位置/缩放/透明度 | GodotTransitionFrame + GodotTransitions.Simple；预设同样接受 delay/transition/ease |
| Left/Top/Right/Bottom/Center 对齐 | RelativeOffset 使用目标原始 Size 的倍数，任意二维位置即可覆盖五种方向，无需再建立枚举；Godot 向下为正 Y |
| IsTransitioning、动画类型、进度与通知 | Node 的 IsTransitioning、TransitionState 和 TransitionChanged |
| 自定义伙伴动画与 Timeline | IUITransition/IUITransitionRun + Source/Target，自定义进度通过 context.ReportProgress；Godot AnimationPlayer 是当前后端的编辑器动画对应能力 |

SimpleTransitionAnimationObject 当前源码 Duration 返回 _duration，而 Behaviour 返回 _delay + _duration，二者不一致；不照搬这个细节。本工程等待总时长严格为 delay + duration。Unity Inspector/Timeline 组件与完整 Unity 适配不在交付范围，不能宣称所有 USN 编辑器功能已覆盖。Godot 使用 [Tween.InterpolateValue](https://docs.godotengine.org/en/stable/classes/class_tween.html#class-tween-method-interpolate-value) 计算缓动，不为同一 Control 属性并行创建多个引擎 Tween。

### 11.2 绘制顺序

`UINode.TransitionOrder` 为同步可配置 int，默认 0；源/目标值不同，高值临时置前，相同时保持 Stack Push 目标置前、Pop/PopTo 源置前、Tab 目标置前的现有行为。值与配方一样在进入/退出准备前冻结。单侧转场没有另一侧可比较，Modal 的稳定叠层与遮罩顺序不因此改变。它只解决转场重叠表现，不建立全局 UI 层级、项目固定枚举或永久绘制优先级。playAnimation:false 不捕获/修改/恢复仅用于动画的临时顺序。

例如详情页配置 TransitionOrder=10，手记页默认 0，详情推进手记时详情保持在上方淡出，露出已经准备的手记；动画结束恢复原 sibling 顺序。效果异常按[可选转场的失败隔离](#可选转场的失败隔离)处理。框架恢复原生排序失败仍须传播。

### 11.3 Godot 简单动画

`GodotTransitionFrame` 为不可变记录，包含 Offset（像素偏移）、RelativeOffset（目标当前 Size 倍数）、Scale（Vector2，默认 One）、Alpha（默认 1）。位移对捕获的原四边锚点偏移量加同一向量，并恢复原偏移量，不保存/恢复可能仍受布局调整的绝对 Position；RelativeOffset 和中心 pivot 使用当前 Size，跟随布局/窗口尺寸变化，避免动态 VBoxContainer 在首帧布局未稳定时漂移或扩张。缩放/透明度乘以原 Scale/Modulate.A，保留美术资源原值；Scale 改变时临时采用中心 pivot，结束恢复原 pivot。Offset 与 RelativeOffset 可以叠加；没有改变的属性轨道不写入，避免影响布局或业务 tint。

```csharp
var neutral = new GodotTransitionFrame();
var enter = GodotTransitions.Simple(
    neutral with { Offset = new Vector2(0, 16), Scale = Vector2.One * .96f, Alpha = 0 },
    neutral, duration: .20, delay: .03, targetPath: "Center",
    transition: Tween.TransitionType.Quart, ease: Tween.EaseType.Out);
var exit = GodotTransitions.Simple(neutral, neutral with { Alpha = 0 }, duration: .12, targetPath: "Center");
node.Transition = Transitions.Select(c => c.Entering ? enter : exit);
```

Simple 的 from/to 明确表达时间起止，不自动根据 Entering 反转；阶段分支仍由唯一 Select 表达。Fade/SlideHorizontal/ScaleFade 保留便捷调用，追加 delay、transition（默认 Cubic）、ease（默认 InOut）；SlideHorizontal 继续要求 Stack 方向，Simple 则可用于任意容器的上下/左右移动。选择所需 Tween 枚举属于后端参数，不进入渲染无关核心。

时长/延迟必须有限且非负，总和有限；零时长也等待明确的延迟，然后到达终点。帧参数必须有限，Alpha 在 0..1，Scale 允许零或负值表达折叠和镜像；路径/缓动枚举无效直接报错。缓动可能合法越过端点（如 Back/Elastic），动画进度仍按时间单调报告；不以缓动值作为进度。移动/缩放目标不能直接受 Godot Container 布局控制，仍需包装层。自定义终点是临时动画表现，框架完成和失败时都恢复捕获基线，不用它永久修改资源样式。

AnimationPlayer 继续要求非循环、未被其他播放占用的动画，新增正且有限的 SpeedScale 校验、进度报告和 AnimationFinished 完成确认。播放中被停止、换片段或速度非法直接失败，不把提前停止当成功。副作用仍由项目 restore 回调处理，不承诺自动撤销方法/音频轨道。

### 11.4 运行状态与观察

Node 提供 `bool IsTransitioning`、`TransitionState? TransitionState` 和同步 `event Action<TransitionState> TransitionChanged`。快照包含 Context、Stage、Progress、IsRunning。Stage 为 Preparing、Playing、Completed、Canceled、Failed；阶段仍使用已有六种 TransitionPhase。没有进度条服务或诊断分析系统。

进入和退出准备前发布 `Preparing(0)`。开始播放时发布 `Playing(0)`，后端按时间报告进度。正常结束发布 `Completed(1)`。效果失败时保留最后进度，发布 `Failed`。窗口操作取消时发布 `Canceled`。快照描述这一侧的动画，窗口操作的结果由调用方等待容器 API 取得。例如详情淡入失败，详情仍可成功打开。

playAnimation:false 仍有 Preparing→Completed，以便外部观察切换准备；没有 Playing 或中间动画进度，必要生命周期仍可等待。没有显示变化的已显示 Single 重开不发布新转场。终态保留最后快照/进度供查询，`IsTransitioning` 为 false。仅在 `state.IsRunning` 时用 `state.Context.Phase` 读取进行中的阶段，进度用 `node.TransitionState?.Progress ?? 0`；新一轮重新从 0 开始。

自定义 IUITransitionRun 使用 `context.ReportProgress(float)` 报告 0..1 的有限单调时间值，不得在选择/准备/终态后报告。未报告中间值的自定义配方只提供开始和最终完成，不伪造平滑进度；框架管理的上下文在结束后拒绝过期报告。手动构造 Context 用于独立执行配方时，没有框架状态观察者，但参数与宿主访问仍校验。

`TransitionChanged` 观察回调同步读取状态，可以更新项目的渲染装饰，不能改框架配置或嵌套容器操作。观察回调抛错时向宿主报告原异常，播放和窗口操作继续。各动画项分别报告进度，不合并两个并行效果或资源等待的进度。

### 11.5 Demo 与验收

Demo 使用真实设置、偏好、背包与手记流程：设置采用上移/缩放/淡入组合与短延迟；Audio→Graphics 使用 Back Out 缓动；详情保持在手记上方淡出，手记轻微上移淡入；背包外壳 Hint 随详情动画进度淡化，终态恢复。无新技术按钮、诊断面板或 Gameplay，复用既有已许可素材。

- 解决方案构建 0 警告、0 错误；核心与生成器 **127 项测试通过**（原 108 项 + 19 项运行状态、进度、观察失败和绘制顺序用例）。覆盖状态重置、取消/准备/播放/恢复失败、原始异常及附加清理失败、只读观察守卫、非法/倒退/过期进度、源/目标排序与冻结、false 不操作临时顺序。
- Godot 4.7.2 .NET 的 headless 与原生 OpenGL 自测均通过 **19 场景**（原 15 + 4 动画流程）。实际断言像素/相对偏移、起止缩放/镜像与 alpha、零时长加延迟、线性/Quart Out 采样、中间状态、AnimationPlayer 进度、延迟取消恢复、兄弟顺序和外壳装饰恢复；无效时长/延迟/枚举/帧参数直接记录并抛出。
- **22 个独立故障夹具**均记录预期异常并退出 1；原 18 项加 animation-parameters、animation-progress、animation-observer、animation-interrupted。分别覆盖无效配置、非法报告、观察回调原始 IOException 和编辑器动画提前停止；没有默认配方回退、静默成功或无观察的异步失败。
- 原生截图检查发现动态 VBoxContainer 的位移动画曾因保存绝对 Position 破坏锚点布局，已按 11.3 重构为锚点偏移播放/恢复，并加入手记位置归零、大小与挂载匹配的实际引擎回归断言。设置、手记、偏好最终原生截图已目视检查；截图、日志、构建产物和工具不入库。
- 仅核对 USN 官方文档/源码，未运行其 Unity 项目；没有交付 Unity Timeline/Inspector 适配。未验证所有分辨率、实体手柄、导出平台或其他引擎；不将 Godot 验收当作所有后端能力已完成。资源加载仍同步。

### 11.6 USN Partner Screen 原理与场景调研（2026-10-02）

Partner Screen 表示本次转场中当前动画节点的另一侧页面，由容器流程传递，不是永久绑定的父节点或另一个独立屏幕类型。Page A 推进 B 时，B 入场的伙伴是 A，A 退场的伙伴是 B；返回时交换进入/退出角色。无对应页面时伙伴为 null。Modal 也传递伙伴，但不能据此推断双方都播放动画：Modal.cs 中 Push 仅新弹窗播放入场，Pop 仅关闭弹窗播放退场，底层弹窗仍可提供几何参照。

能力分为两层：

- 条件选择：使用伙伴 Identifier 选择本节点动画，默认标识来自 prefab 名称，也可显式设置；USN 配置支持伙伴标识正则，多个条目自上而下匹配。同一详情页从列表进入或从其他页面进入，可选择不同表现。
- 跨页面动画：播放前调用 SetPartner，再 Setup 本节点；自定义 TransitionAnimationObject/TransitionAnimationBehaviour 通过 PartnerRectTransform 访问对方根 RectTransform，自行寻找需要的子元素并计算动画。官方 README 演示前一弹窗的角色图片放大并连续过渡到下一弹窗。USN 不会仅凭伙伴引用自动匹配图片、转换子元素坐标或完成共享元素动画；这些表现由项目自定义实现。

游戏场景包括角色列表头像展开到角色详情、背包物品图标展开到物品详情，以及详情关闭时缩回来源卡片。前两者是对官方图片连续过渡机制的项目应用建议，不是新增通用业务节点或本次实现范围。实际实现需要在统一坐标系采样两侧元素位置/大小，处理重复图片显隐，并在结束、取消、失败时恢复自定义动画改动。

本工程已有 TransitionContext.Source/Target/Node/Element，可取得另一侧 `ReferenceEquals(context.Node, context.Source) ? context.Target : context.Source`；Transitions.Select 承担条件选择，自定义 IUITransition/IUITransitionRun 承担跨节点表现。当前未内置自动共享元素匹配/插值系统，也不因本次问答新增 PartnerScreen 类型或第二套选择 API。

来源：[USN 条件选择说明](https://github.com/Haruma-K/UnityScreenNavigator#change-transition-animation-according-to-partner-screen)、[伙伴交互动画说明](https://github.com/Haruma-K/UnityScreenNavigator#implement-interactive-animation-with-partner-screen)、[Page.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/Page.cs)、[Modal.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Modal/Modal.cs)、[TransitionAnimationObject.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/TransitionAnimationObject.cs)。本次为官方文档与源码静态核对，未运行 USN；README 所链 CharacterImageModalTransitionAnimation 示例源码当前返回 404，未将其作为已审计实现引用。

### 11.7 独立分支中的 Partner Screen Demo（2026-10-02）

用户要求创建独立分支并在 Demo 复刻伙伴图片连续转场，已在 `demo/partner-screen-transition` 实现。具体游戏路径是 Backpack 物品格 → 物品详情 → 返回原格；Equipment/Materials 每项使用对应图标，Inspect 按钮从自身图标展开，保留收藏过滤、Tab、手记与单实例窗口行为。本次是基于现有契约的 Demo 实现，不新增 PartnerScreen 类型或共享元素注册/匹配 API，不改核心或 Godot 适配器。

ItemPartnerTransition 从 Source/Target 获取另一侧 InventoryView，详情在 Entering 准备名称、描述与同一图像纹理。动画用临时 TextureRect 在共同 BodyMount 中插值来源 56px 与详情 176px 的位置/大小，每帧读取两侧实际矩形；原控件不克隆、不重挂载，SelfModulate alpha 隐藏原图但保留布局。临时图像忽略输入，置于内容上方，取消/失败/成功均恢复原表现并立即从树中移除。等待新页面延迟布局期间仍显示来源图像的临时实例，避免空白闪帧；列表与详情文字分阶段淡化。项目示例使用既定无旋转场景；类型、纹理和布局由资源、业务准备与实际引擎测试保证，不在每帧重复诊断，不降级为普通淡入。

验证：解决方案构建 0 警告、0 错误；核心/生成器既有 127 项测试通过；Godot 4.7.2 .NET headless 与原生 OpenGL 均通过 21 场景（既有 19 + Partner 展开/返回、恢复两类）。新增实际矩形插值、不同物品纹理、无重复图像/输入截获、进入与返回取消、原始 IOException 传播、失败后的历史恢复与即时操作断言。四张原生流程截图已目视检查；发现的 VBoxContainer 最小高度溢出通过列表精简与详情图文并排解决。

新增 12 张 game-icons.net SVG（Lorc/Delapouite，CC BY 3.0），透明化背景并统一颜色，来源、作者、原许可说明与修改记录在 Demo Assets/SOURCES.md，菜单提供可见署名。只提交本地素材、Godot 导入描述与脚本 UID，不提交导入缓存、截图、日志、构建产物或工具。未运行 USN、未验证所有分辨率/旋转布局/实体输入设备/导出平台，未合并回主分支或推送远程。

### 11.8 Demo 简化与持续代码规范（2026-10-02）

按用户要求清除混入业务的诊断逻辑。DemoApp 从 941 行缩减至 144 行，负责初始化、菜单业务、任务观察与退出资源释放；实际引擎自测移至 Demo/Godot/Tests/DemoApp.Tests.cs，显式截图工具移至 Tools/DemoApp.Development.cs。移除 Demo 的 22 种故障注入启动分支、FailureView 及 Run-Demo 的 -Failure 参数，不保留旧入口转发；此前故障夹具验收仅为历史记录。保留核心错误契约测试与引擎自测的预期取消/异常断言。

业务 View 移除 EnterCount/ActivationCount/DeactivationCount/InitializeCount、生命周期调试日志与仅用于打印/计数的 PageActivity，基础 Tab 直接绑定 Node。测试检查实际实例、转场快照、激活状态、准备后的业务文本与控件值，而不是为测试给业务类加计数器。物品图标初始化时按 Tab/物品名建立引用，点击直接使用对应元素，不重复扫描并添加可见性保底。

伙伴动画直接使用既定业务类型和场景引用，去掉类型、同纹理、有限值、正尺寸和旋转的重复检查。临时图像在创建运行实例时就已创建并归属挂载，播放前隐藏；Restore 直接移除、释放并恢复原表现，无空对象跳过、手工异常列表或自定义日志兜底。正常 Demo 同步事件直接调用业务，已完成的异步任务在帧入口直接读取结果；不 catch 后打印、包装或强制退出。取消检测与场景切换并发约束属于真实操作逻辑，继续保留。

验证：构建 0 警告、0 错误，核心/生成器 127 项测试通过；Godot headless 与原生 OpenGL 均通过 22 场景（原 21 + 异步任务原始异常直接从帧入口传播）。正常脚本目录无 catch、诊断断言与生命周期计数；Partner 原生截图已检查，效果与交互保持。未验证全部分辨率、实体输入设备或导出平台；未修改框架核心异常清理契约。

## 12. 下一版候选与当前 USN 覆盖结论（2026-10-02）

用户先选择第 1 项，再确认第 2、3 项；资源流程、Modal 返回和 Tab 收起已实施，其他差距继续待定，不新建版本文档。基于当前 demo/partner-screen-transition 分支代码、USN master README、PageContainer.cs 与 ScreenContainerTransitionHandler.cs 静态核对；未运行 USN。以最小场景/API 和代码简洁规范执行，不为填平功能表自动加入全部候选。

结论：常用页面历史、内嵌切换、嵌套弹窗、生命周期和动画主干已有对应能力；尚不能宣称完整覆盖 USN，资源主流程已补齐，容器边界操作及后端便利能力仍有差距。Partner Demo 验证的是现有上下文支持项目自定义伙伴动画，不代表新增自动共享元素系统。Unity Inspector、Timeline、Addressables 没有交付对应 Unity 适配，Godot AnimationPlayer 是不同后端的对应能力；不按方法数量计算覆盖百分比。

当前未完成项继续沿用 10.2 编号：4 不保留历史的临时页；5 容器整体操作通知；12 输入策略；13 更多遮罩策略/时序；15 生命周期处理器顺序；16 独立资源动态 Tab。除此之外还有后端编辑器配置、已加载 PackedScene 引用便利注册等接入差异。1/2/3、6—11、14 已实现，不再重复列为缺失。

上一轮评估的三项范围及当前状态：

1. **已实施：资源加载与预加载作为同一完整能力交付。** 场景是主菜单提前取得背包/商店资源，玩家打开时再创建页面；加载期间逐帧等待，实例化/初始化仍可能消耗主线程时间，不宣称全部开窗步骤无成本。实际接口、共享/取消/释放及 Godot 限制见 10.4，不新增实例池、LRU、缓存预算或多套策略。
2. **已实施：Modal 返回指定下层实例。** 商店弹窗→商品详情→购买确认，完成后直接回原商店；CloseToAsync 一次提交并清理跳过项，实际契约见 10.4。
3. **已实施：Tab 隐藏当前项。** 任务/地图互斥页面收起内容，保留外壳与内嵌页面；HideAsync 清空 Current/CurrentName，没有当前项正常完成，实际契约见 12.2／27。

以上三项分两轮实施。临时历史页、容器通知、输入/遮罩策略、处理器顺序、动态 Tab 与编辑器配置继续待定；不将伙伴动画通用化或 Analyzer/诊断系统作为默认范围。

调研来源：[资源加载](https://github.com/Haruma-K/UnityScreenNavigator#loading-screen-resources)、[预加载](https://github.com/Haruma-K/UnityScreenNavigator#preloading)、[多层返回](https://github.com/Haruma-K/UnityScreenNavigator#pop-multiple-screens-at-once)、[Sheet 的隐藏](https://github.com/Haruma-K/UnityScreenNavigator#create-sheet-and-transition)、[其他特性](https://github.com/Haruma-K/UnityScreenNavigator#other-features)、[PageContainer.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Page/PageContainer.cs)、[ScreenContainerTransitionHandler.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/ScreenContainerTransitionHandler.cs)。初次评估只记录候选；用户随后确认第 1 项，其实施验收如下。

### 12.1 第 1 项实施与验收（2026-10-02）

- 核心增加 IUIResource 与 UIResourceLease，加载器改为取得资源，实例化同步执行；普通容器/生成 API 的调用保持原用法，内嵌 Tab 不变。节点销毁在显示清理后归还资源，失败仍继续必要清理并保留原始异常。Context 收尾全部加载和剩余资源，无旧接口兼容层。
- 同路径请求合并，独立持有、取消隔离、最后引用释放、重新显式取得与无人观察的后台错误收尾均纳入核心测试。追加 11 项有实际资源行为的测试，总计核心/生成器 138 项通过；构建 0 警告、0 错误。
- Godot headless 与原生 OpenGL 自测均通过 23 场景并退出 0；新增实际适配器资源共享/纯预加载/显式及 Context 释放验证，保留无晚到实例的取消测试。预期错误均明确断言，不由业务捕获或隐藏。
- Demo 菜单预备背包外壳，开窗后释放预加载持有，保留窗口和历史；内部页面按需加载。即时转场测试先预备所需资源，再验证不等待动画；不能把 playAnimation:false 当作同步资源加载保证。原生 Partner 四阶段截图生成成功，详情布局已目视检查。
- 未运行 USN、实测大资源帧耗时/加载性能、验证全部分辨率、实体手柄、导出平台或其他引擎。Godot 无底层中止接口、实际内存回收边界按 10.4；未增加池化/LRU/缓存预算/编辑器/诊断机制，也未实施本节第 2、3 项。

### 12.2 容器收起与返回（已确认并实现）

用户在资源迭代后确认实施上一轮剩余的两项容器能力，不新建版本文档。Modal 实际流程集中于 10.4；Tab 实际流程及本轮验收如下。

| 优先级 | 实际场景与此前缺口 | 实际 API |
| --- | --- | --- |
| 主项 | 商店弹窗 → 商品详情弹窗 → 购买确认，完成后直接恢复原商店。此前循环 Close 会逐层恢复中间弹窗的输入、焦点及遮罩 | ModalContainerNode.CloseToAsync(UINode target, bool playAnimation = true, CancellationToken cancellationToken = default) |
| 小项 | 任务/地图等互斥页面：点击当前标签收起内容，保留外壳与所有内嵌页面，之后按名称展开。隐藏父容器仍保留 Current，不能表达无选中状态 | TabContainerNode.HideAsync(bool playAnimation = true, CancellationToken cancellationToken = default) |

Modal 和结果等待契约见 10.4 第 3 项。CloseAsync 与 CloseToAsync 共用范围关闭，结果等待共享关闭结果；没有循环关闭、旧接口兼容层或默认业务结果。

Tab.HideAsync 只退出当前项，LifecycleReason.Hide、Source=当前项、Target=null、Phase.Exit。准备/动画成功后清空 Current/CurrentName，发布退出与有效状态通知，保留全部绑定项、控件和资源。之后继续使用 SwitchAsync(string) 重新展开原实例，重新执行进入生命周期，不重复初始化。无当前项时正常完成；prepare/播放失败或提交前取消恢复原选中，提交后的通知失败保留无选中状态并传播原异常，不回滚或静默成功。没有空白页面、历史或第二套选择对象。

Demo 增加 Merchant 和 Journal 入口。Shop/ShopItem/Purchase 为独立场景、业务 Node；Journal 父资源内嵌 Map/Tasks 基础 Node。重复点击当前日志标签明确选择 Hide，否则 Switch，重复 Switch 当前项按第 27 节正常完成。任务备注/勾选、地图缩放在页面收起和切换期间保留，离开日志窗口按普通关闭重建；不是跨窗口或磁盘存档。订单只更新保留商店里的 UI 展示，不接入真实交易、背包或 Gameplay。不增加技术按钮、故障吞错或业务诊断计数。

验收：构建 0 警告、0 错误；核心/生成器 152 项通过（新增 14 项，包含两种遮罩），覆盖无效目标、原实例/资源持有、无中间激活/动画、准备取消恢复、提交后清理/通知失败、结果等待/已提交结果/关闭失败后继续回答、Tab 保留与失败边界。Godot headless 与原生 OpenGL 均通过 25 场景并退出 0，验证两种遮罩仅保留目标层、原焦点/商店备注、结果等待结束、日志控件值及实例保持。任务/收起/购买确认/返回商店四张原生截图已目视检查，菜单采用紧凑排布避免新增入口越界；素材复用原已许可资源。截图、日志、导入缓存和构建产物不入库。未运行 USN，未验证所有分辨率、实体手柄、导出平台或其他后端。

临时历史页、整体操作回调、输入/遮罩新策略、处理器顺序、动态 Tab、编辑器、池化和诊断继续待定，不随本轮默认加入。

### 12.3 输入阻挡范围的必要性复核（2026-10-03，建议待确认）

容器返回/收起交付后曾建议优先补第 12 项，用户要求核对必要价值与其他框架处理方式。复核结论：转场期间限制交互属于基础能力，本工程已经具备；普通容器可选择全 Context 阻挡属于有实际用途的便利配置，但不是当前必需缺口。此前优先级建议过高，现改为建议暂缓，仍待用户决定，不授权实现或删除现有能力。

当前普通容器在操作期间锁自身及后代，其他独立区域仍可交互；Modal 在准备/转场期间临时锁 Root，稳定后限制输入归属到当前弹窗；同容器结构请求按第 27 节排队。这三种机制已有明确职责。新增候选只解决普通容器操作期间同时禁止其他区域交互，不解决跨容器事务、操作排队、脚本调用互斥或 Gameplay 输入。

真实适用场景是全屏菜单切换会同时更新内容、独立侧栏及外壳状态，需要这些入口在整段准备/转场期间共同停止接收用户操作。仅切换局部物品详情时，其他区域可以继续交互，现有局部锁已经足够。把侧栏与内容组织到共同业务外壳、在项目操作方法中禁用相关入口，通常也能解决前一场景；不要求框架立即增加全局策略。直接修改后端交互状态应由项目统一归属，不能与框架状态写入互相覆盖。若多个容器反复需要相同规则，且项目开始重复维护等待、取消、失败和重叠锁释放，才有足够理由由框架统一承担。

| 方案 | 官方处理方式 | 可借鉴点与边界 |
| --- | --- | --- |
| UnityScreenNavigator | UnityScreenNavigatorSettings 的 EnableInteractionInTransition 默认 false，ControlInteractionsOfAllContainers 默认 true；可允许交互或只阻挡正在转场的容器。源码 Begin/End 修改已登记 Page/Modal/Sheet 容器的 Interactable，全部转场结束才统一恢复 | 证明范围选择有成熟先例；配置属于全局设置，而非逐容器策略。锁全部已登记容器不等于拦截整个引擎输入或不归属容器的 UI。同容器重复转场仍抛异常，允许交互不代表允许并发 |
| Unreal CommonUI | 激活 Widget 树和 Action Router 根据当前活动根、层级与输入处理决定输入接收者；未激活 Widget 不参与动作路由 | 借鉴激活与输入归属。官方输入指南描述的是路由机制，不能据此断言其提供与 USN 一样的全局/局部转场锁开关；本次没有核验完整 CommonUI 转场源码 |
| Unity uGUI | CanvasGroup.interactable 控制组内控件交互，blocksRaycasts 控制图形射线检测是否考虑该组 | 项目可以在合适的公共外壳控制交互。blocksRaycasts=false 会令射线忽略该组，可能穿透到下层，不能当成全局禁输入；这类基础属性本身不管理异步操作和锁持有 |

若后续确认框架化，先选择最小统一阻挡机制或局部/Context 两档配置，不直接承诺逐容器策略、可不阻挡模式、操作队列或键位系统。必须明确阻挡涵盖加载/准备/转场，以及完成、取消、失败、销毁和重叠持有的释放边界；普通代码主动调用其他容器的 API 仍受各自操作契约约束，UI 输入锁不会自动禁止这些调用。

其他候选仍按具体需求选择：整体操作通知先判断 await 后更新外壳是否足够；动态 Tab 用于大型独立资源页面，但保持内嵌默认；临时历史页先判断普通加载面板是否足够；更多遮罩、处理器顺序与编辑器不捆绑实现。此次为官方文档与 USN 源码静态核对，没有运行其他框架；只修改调研记录，不改变核心、适配器或 Demo，不重复执行运行测试。

来源：[USN 交互配置](https://github.com/Haruma-K/UnityScreenNavigator#enable-interaction-during-transitions)、[USN ScreenContainerTransitionHandler.cs](https://github.com/Haruma-K/UnityScreenNavigator/blob/master/Assets/UnityScreenNavigator/Runtime/Core/Shared/ScreenContainerTransitionHandler.cs)、[CommonUI 输入技术指南](https://dev.epicgames.com/documentation/en-us/unreal-engine/commonui-input-technical-guide-for-unreal-engine)、[Unity CanvasGroup](https://docs.unity3d.com/cn/6000.0/ScriptReference/CanvasGroup.html)。

## 13. 星庭远征：完整重建客户端 Demo（2026-10-03，已确认）

用户批准在当前 `demo/partner-screen-transition` 分支重建全部 Demo，不保留旧菜单、场景或兼容入口，不合并、不推送。目的为验证框架在完整游戏客户端 UI 中的实际使用，不借此增加新的框架功能。原创中文奇幻二次元客户端「星庭远征」采用浅色面板、金色装饰、角色立绘和幻想背景，基准 1600×900，验收窗口 1280×720、1600×900、1920×1080。鼠标与键盘焦点可操作，确认弹窗 Enter 确认，Esc 按层级返回；不包含网络、Gameplay、聊天、战斗奖励或服务器时间。

### 13.1 模块与业务闭环

| 模块 | 当前实现 |
| --- | --- |
| 标题／大厅 | 本地档案、实际资源预备后进入；玩家资源、六名看板角色切换、活动轮播、任务可领取与邮件提示，全部模块入口 |
| 角色／装备 | 六名角色、属性与资料；选择可用装备、卸下、金币与材料培养，属性随装备与等级更新；重复装备当前物品不推进目标 |
| 背包 | 十二件装备、八类材料，内嵌分类、搜索、收藏过滤、名称／属性／数量排序、详情；可选不同装备开两张对比浮窗 |
| 编队 | 四个槽位，选择、替换、清空；禁止重复角色，已入队项禁用 |
| 关卡 | 六个剧情关卡、四个挑战条目、目的地详情与队伍出战确认；确认后结束 UI 流程，不扣体力或发战斗奖励 |
| 任务／成就 | 各十二个行为目标，购买、培养、装备、编队、邮件等操作推进，达标后只能领取一次 |
| 商店 | 装备、材料、礼包，数量与费用、购买确认、奖励展示；扣金币与增加全部礼包物品属于一次保存 |
| 邮件 | 八封来信，正文、已读、附件、单封／批量领取、确认删除已领取邮件；已领取附件不可重复获取 |
| 好友 | 六名本地联系人，筛选、资料、收藏和移除；无聊天或在线服务 |
| 活动 | 庆典、签到、采购三个固定活动；签到每个档案一次，采购目标由购买推进，无日历重置；目标可收起再恢复 |
| 资料／设置 | 昵称、头像、看板与行为统计；音量写音频总线，窗口／全屏实际切换，画质为偏好模拟；完整／简化演出、确认恢复默认、素材署名 |
| 返回／退出 | 优先顶层弹窗，再关闭对比浮窗，再返回页面历史；大厅确认回标题，窗口关闭请求显示退出确认；重启读本地档案 |

预设档案提供 12,000 金币、600 星石、50 徽章，每件装备两份，每类材料 24 份。金币用于购买／培养，星石为活动奖励资源，徽章只作展示。没有充值或真实支付。业务限制用禁用按钮与文字说明表达；直接绕过业务条件调用仍明确报错，不以默认结果保底。所有入口有实际可操作内容，无技术菜单或诊断面板。

### 13.2 框架职责与资源结构

单个 UIContext，默认 Root 下挂项目 Client、Comparison、Dialogs。Client 使用 PanelContainerNode 保留单实例标题和外壳；Shell 自己包含 StackContainerNode，业务页面按资源加载。返回使用 PopAsync，回大厅使用 PopToAsync 原 Lobby 实例，不用重新创建首页代替返回。Comparison 为最多两张明确多实例浮窗；Dialogs 使用共享遮罩 ModalContainerNode。商店详情 → 购买确认完成后 CloseToAsync 原详情，再显示奖励，关闭奖励恢复原详情。等待确认使用 DialogNode<bool>。

分类页及设置页均在父 `.tscn` 中预置，绑定既有 Control，按中文名称 SwitchAsync(string)，不克隆分类资源；基础分类不要求业务 View。Events 的目标页 HideAsync 后 Current 为空，恢复同一实例。所有正常交互控件预置于场景，业务只填充数据、绑定事件，避免运行时新增控件越过适配器输入快照。场景集中于 `Demo/Godot/Scenes/Client`，可直接在编辑器调整。

DemoApp 负责初始化、资源预备、项目操作期间禁用外壳入口、返回和任务观察；ClientData 负责目录、模型与保存；ClientViews 负责页面；ClientModals 负责弹窗及表现。Source Generator 注册业务资源，不新增路由或 Navigation／Selection 对象。沿用容器操作锁，复杂演出使用项目输入门，只允许跳过；不引入核心全局输入策略。测试和截图工具分别置于 Tests、Tools，不混入玩家界面。

### 13.3 本地状态与异常

统一 PlayerState 保存货币、物品、角色等级／装备、队伍、行为目标／已领取集合、邮件、好友、资料和设置。View 不单独持有业务真相。ClientStore 每次复制当前快照，执行整项修改与验证，同步写 `user://client-save.json.tmp`，替换正式 `user://client-save.json`，成功后才发布新状态与刷新事件。写入失败不发布部分状态；不自动清空临时文件来掩盖失败。

首次正式文件不存在才使用预设档案；存档 JSON 要求全部字段，禁止未知字段，验证项目 ID、数量、等级与队伍等真实模型约束。损坏、缺字段、非法状态或文件写入失败直接传播原始异常，不重置、不恢复备份、不默认返回空数据。暂未实现存档迁移、云同步或跨进程写入。存档更新同步执行，资源加载、生命周期、转场、弹窗结果及清理保留必要异步。

正常业务不 catch，异步任务集中由 DemoApp 帧入口观察并抛原始异常；框架保留既有日志与清理契约。预期错误断言只在自测代码。自测与截图分别使用 `user://client-test`、`user://client-capture` 隔离档案，不修改玩家档案。

### 13.4 动画分工与生命周期

| 方式 | 场景与职责 |
| --- | --- |
| 场景 AnimationPlayer | Lobby 立绘／欢迎／任务／活动分层入场，Training 成长立绘／结果／星光，Reward 外壳／光效／最多三张实际奖励卡错峰出现，所有常规模块的卡片／格子／列表入场。原生 `.tscn` 轨道，可编辑器预览 |
| GodotTransitions | 页面推入／返回、分类切换、弹窗内容缩放淡入与遮罩，沿用已有动画等待／恢复能力 |
| Tween／自定义 | 按钮悬停反馈、运行时看板淡出换人再淡入；ItemPartnerTransition 用实际矩形让背包物品连续展开／缩回详情 |

普通转场约 0.12–0.28 秒，物品连续过渡约 0.48 秒；大厅、培养、奖励完整演出约 2 秒，常规模块入场约 1.05 秒，活动／关卡约 1.2–1.4 秒。CinematicTransition 为项目代码，通过已有 GodotTransitions.Animation 接入等待，捕获轨道原属性用于结束／取消／失败恢复，不增加核心动画编排系统。轨道没有方法调用业务，没有购买、扣款、发奖或存档；奖励先保存一次，再显示演出。跳过只推进 AnimationPlayer 到终帧，不重新执行业务。框架恢复表现快照，项目解除输入门并停止临时粒子。

复杂入场期间只允许跳过，键盘焦点移到跳过按钮，Esc 和窗口关闭请求不启动其他流程；正常动画结束后由框架恢复控件输入。看板切换禁用对应按钮与外壳入口，避免重复点击。页面有效失活时大厅持续装饰与轮播暂停，恢复继续；简化演出以五倍速度播放复杂时间轴，并关闭粒子与持续装饰。按钮 Tween 在页面销毁时停止并解绑；伙伴动画的临时图像立即清理，源／目标显示恢复。伙伴样式仅匹配背包与物品详情；直接回大厅明确选择普通转场，不通过失败后降级。

### 13.5 本轮发现的适配器错误

连续关闭／开窗时，Godot QueueFree 在帧结束前保留旧兄弟节点，下一转场捕获旧 sibling index，待释放后恢复顺序出现引擎越界错误。GodotUIElement 销毁拥有的场景根时先 RemoveChild，再 QueueFree，让逻辑销毁与挂载层级一致；不钳制索引或吞掉引擎错误。实际 Godot 自测验证关闭／取消后挂载无残留、快速连续返回、原实例与焦点恢复。渲染无关核心 API 未改，也没有顺带实施第 12.3 节待定输入策略。

### 13.6 素材与验收

六名成人幻想角色透明立绘、大厅及活动背景由 imagegen 为本项目原创生成，原文件已本地化，实际提示记录于 `Demo/Godot/Assets/SOURCES.md`。十二张既有 game-icons.net SVG 继续使用，作者 Lorc／Delapouite，CC BY 3.0，保留许可与修改说明；中文字体从官方 Noto CJK 仓库取得，SIL OFL 1.1。自制星形与光晕 SVG 无外部依赖。移除未使用的 Adventure／Nunito 旧素材与样式，游戏内署名入口提供作者与许可证信息。

验收：解决方案构建 0 警告、0 错误；核心／生成器 152 项测试通过。Godot headless 与原生 OpenGL 客户端／适配器自测各 78 项通过，另以独立 headless 进程通过 4 项重启存档检查。覆盖所有模块进入／返回、购买取消／余额不足、礼包单次提交、装备属性／任务／成就奖励闭环、重复奖励限制、邮件批量领取、编队重复限制、设置恢复、实例／历史／焦点、动画完成／跳过／取消／销毁／原始异常传播与清理；存档缺字段、未知条目和写入失败均报错。旧 Demo 的实际适配器测试迁移到 Tests/DemoApp.FrameworkTests.cs，继续验证借用控件所有权、自定义服务、原生转场方向／tint／scale／pivot 恢复、加载取消无晚到实例、资源共享／纯预加载／实例持有／最终释放、初始化／转场回滚的原异常，以及 Partner 进入／返回取消、原异常清理和即时无动画流程。预期故障仍输出框架原始错误日志，并由测试明确断言；业务不捕获，不能将未断言的错误当作成功。

1280×720、1600×900、1920×1080 原生渲染各生成并目视检查 25 张截图（共 75 张），涵盖全部模块、设置三个分类、角色／物品详情、双装备对比、购买确认、培养／奖励／伙伴转场中间帧与终态，未发现缺字、遮挡或布局越界。截图工具按实际 PNG 尺寸记录，使用隔离档案。运行脚本执行构建与资源导入，自测总脚本另启动独立进程验证存档。没有把时间轴异常日志当作成功，也不使用强制帧数退出代替完成自测。

未运行 USN，未验证其他引擎、导出平台、实体手柄、跨设备性能或联网；音量已接音频总线但没有新增音乐资产，设置自测检查保存／恢复状态，不能据此宣称验证所有显示设备的全屏行为。日志、截图、隔离存档、生成工具、构建产物和 Godot 缓存不入库。

### 13.7 标题页鼠标点击修复（2026-10-03）

用户反馈标题页无法点击继续。Main.tscn 中 ShellMount／FloatingMount／ModalMount 是结构挂载，但使用了 Control 默认 MouseFilter.Stop；空的浮窗和弹窗挂载仍铺满窗口，位于标题按钮上方，阻挡鼠标命中。三个挂载改为 MouseFilter.Ignore，具体页面按钮、模态遮罩及复杂演出输入门继续承担实际输入职责，不修改核心输入策略或添加保底。

此前自测直接调用 EnterAsync 或发送按钮 Pressed 信号，没有验证 GUI 命中，因此不能证明鼠标可以进入。现在自测从标题按钮中心向 Viewport 推送实际鼠标按下／释放事件，等待事件触发的业务任务进入大厅，再用相同路径点击商店与回大厅；不以调用 EnterAsync 代替点击。修改前明确复现“鼠标点击未到达”，修改后验证标题与大厅入口可以命中。该回归验证纳入长期自测；更新场景后需重启已运行的 Demo 才会使用新挂载配置。

验证：构建 0 警告、0 错误；Godot headless 和 1280×720 原生 OpenGL 自测各通过 79 项并正常退出，包含上述鼠标命中回归和既有框架／业务测试。没有修改渲染无关核心，因此本轮未重复运行核心测试，也未重拍全部模块截图。

### 13.8 游戏客户端演出扩充（2026-10-03）

用户要求大量不同的华丽过渡，且复杂过场必须实际使用时间轴编排。围绕现有游戏操作扩充项目表现，不增加核心 API、动画编排系统或技术展示菜单。

| 游戏操作 | 实际演出 |
| --- | --- |
| 标题进入大厅 | 双侧幕帘、庭院字幕、背景推镜、立绘滑入、欢迎及功能卡错峰落位，2 秒 |
| 角色培养 | 深色帷幕、立绘扫入、旋转星阵蓄光、闪光与金色横向光带、属性结果收束，2 秒 |
| 购买／领取奖励 | 星阵扩散、光带、面板弹入、最多三张实际奖励卡依次跃出、结果和关闭按钮最后出现，2 秒 |
| 角色／好友 | 卡片旋转扇形进入；角色详情菱形金边展开 |
| 背包／商店 | 物品格子波纹式缩放弹入；背包分类斜向擦除，商店分类及购买窗卷帘展开 |
| 编队／任务／成就／邮件 | 编队槽位上升，目标行交错滑入，邮件行纵向展开；邮件详情金边斜向揭开 |
| 活动／关卡 | 插画推镜、标题升起、分类和内容分阶段进入 |
| 资料／确认／出战／装备对比 | 资料弹性缩放、确认上升、出战横移、两张对比卡分别从两侧进入 |

以上时间轴均在对应 `.tscn` 的 AnimationPlayer 内，直接在编辑器预览 `enter`／`exit`；持续装饰仍由页面激活状态控制。ClientTransitions 是项目配方，使用已有 Transitions.Select、GodotTransitions.Simple 和 IUITransitionRun；GildedRevealTransition 使用同一独立 ShaderMaterial 让页面及子控件按屏幕位置连续揭开，播放后恢复每个节点原材质引用。取消和失败也恢复，原异常直接传播；不补默认材质或降级淡入。时间轴在布局完成后设置实际中心 pivot，播放结束恢复轨道属性和 pivot。星阵为本项目自制 SVG，轨道不触发业务。

截图发现初版大厅在 Shell.OnInitializeAsync 中进入并播放，但父外壳尚未显示，导致长演出期间只有输入门可见。重构为先打开外壳，再由 EnterLobbyAsync 推入大厅；不手动强制显示未完成初始化的父节点。截图工具采样实际 AnimationPlayer 时长，每个常规模块五帧、主要演出十帧，并记录 Shader 与 Partner 中间帧；使用隔离档案。

查看完整效果需启用设置→演出→完整演出与装饰动画。简化模式保持明确的五倍时间轴速度及短淡入，关闭粒子和持续装饰；两种模式都使用原业务流程。复杂演出只允许跳过，跳过不重复扣款或发奖。

#### 条件与来源分支

同一页面从大厅 PushEnter 进入时播放完整时间轴；从另一功能页进入时按项目入口顺序决定滑动方向（背包→商店从右进入，商店→背包从左进入）；PopEnter／PopExit 使用短返回，避免返回时反复播放长演出。简化演出直接选择短淡入。背包↔物品详情优先保持 Partner 所需稳定几何位置。全部由 ClientTransitions.Page 的一个 Transitions.Select(Func<TransitionContext,IUITransition>) 读取 Source、Target、Phase 和设置表达，不新增来源枚举或框架状态机。

同一个 RewardView，从商店详情等来源进入采用星阵和奖励卡时间轴；从邮件详情进入采用短金边揭开，适合连续领取附件。Presentation 配方直接匹配 context.Source 的 ClientModalView.Parameters.Kind，不在 View 中保存上一页面名称。关闭阶段单独选择缩放淡出。只有业务本身需要区分流程的入口参与分支，没有为了演示编造随机条件。

复现路径：大厅→背包→商店→背包→返回；分别可见完整入场、两个方向的横移及短返回。邮件→单封正文→领取附件与商店→礼包→确认购买，展示同一奖励窗口按来源选择不同动画。截图和真实容器测试验证这些路径。

邮件单封领取现在保留正文窗口：提交附件后在其上显示奖励，关闭奖励恢复同一正文并显示已领取／删除操作。这既保留阅读上下文，也让 Source 真实指向邮件窗口；不是通过虚构来源标签选择动画。批量领取流程仍返回邮件列表。

本轮验证：解决方案构建 0 警告、0 错误；核心／生成器 152 项通过；Godot headless 与 1280×720 原生窗口各 97 项通过，独立进程重启检查 4 项通过，均正常退出。新增检查覆盖奖励时间轴中间阶段与跳过后的 scale／pivot／星阵／输入恢复；三种 Shader 完成、取消、原异常传播和材质引用恢复；真实页面不同 Source／Pop Phase 分支；真实单封邮件领取的来源分支与正文恢复。原有框架／业务覆盖继续保留。1280×720、1600×900、1920×1080 各生成 112 张实际 PNG，检查全部修改模块终态及幕帘、星阵、奖励卡、卷帘、菱形和来源切换中间帧，没有发现布局越界或残留效果。截图与 GIF 预览不纳入提交。核心 API 未改变；未增加性能基准或其他平台验证。

### 13.9 Godot 动画首帧时序修复（2026-10-03）

用户反馈动画开始闪烁。审核确认三处首帧时序问题：AnimationPlayer.Play 只安排后续轨道求值，没有立即应用起点；项目 CinematicTransition 在节点已显示后先等待布局帧；GildedRevealTransition 在等待布局后才安装遮罩材质。后两者会在等待期间暴露资源中用于编辑预览的最终状态，随后跳到动画起点。

GodotTransitions.Animation 在 Play 后同步 Advance(0)，确保首次让出执行前已经采样轨道起点。CinematicTransition 在等待布局前将进入页面根节点的 Modulate alpha 设为零，布局完成后恢复原颜色并立即启动、采样时间轴，中间不等待帧；保持 Visible 使 Container 正常参与布局。完成、取消或失败时恢复原颜色、轨道属性与输入门。GildedRevealTransition 在首次等待前安装独立材质并设置进入 progress=0／退出 progress=1，布局完成后再计算实际屏幕矩形并推进动画；继续恢复每个控件原材质引用，不降级或隐藏异常。

核心 TransitionFlow 从显示节点到调用转场之间没有异步让出；资源加载器在挂载前已隐藏实例；普通 Tween 和模态遮罩在首次等待前已应用起点。Partner 转场在等待布局前隐藏原图和进入页面，以已布局的源图矩形安放飞行图，再采样实际目标矩形，无同类首帧暴露，不增加额外延时或核心 API。

验证：构建 0 警告、0 错误；Godot headless 自测 102 项通过并正常退出。新增回归验证原生 AnimationPlayer 调用后立即采样起点、复杂演出布局等待期间 alpha 遮挡及恢复显示时的首帧、三种 Shader 在首次等待前同步应用遮罩。既有跳过、取消、销毁、原异常传播与清理检查继续通过。渲染无关核心没有修改，本轮没有重复运行核心测试；为避免干扰用户窗口，没有启动原生窗口或重新截图，因此没有新增原生视觉验收结论。

### 13.10 Godot 输入、反馈与结果通知审核（2026-10-03）

继续审核 Godot 客户端及共用核心的初始化、转场、输入、异步任务观察、资源持有和生命周期清理。当前批次修复以下实际问题，不引入新 API 或全局输入策略。

- ClientView 的悬停 Tween 原先和时间轴同时写按钮 Modulate，且离开时强制写白色，会覆盖表现透明度与颜色。反馈改写 SelfModulate，并乘以资源原色；离开时恢复原 SelfModulate。时间轴继续负责 Modulate，反馈不再写其属性。回归检查时间轴隐藏按钮、轨道恢复，以及已有非白色／半透明表现不被悬停与离开覆盖；没有新增原生视觉验收结论。
- Esc 和窗口退出请求原先只检查 Busy／复杂演出门，弹窗开关通常不设置 Busy，因此转场期间可以提交重入操作。新增 headless 检查在修复前明确复现“global input cannot reenter modal opening”失败。项目入口现在依次检查退出状态、Busy、演出门及现有容器／当前层的 IsInteractive；初始化尚未完成、弹窗或浮窗开关、页面转场期间不接收这些输入，当前模态层可交互时继续优先处理模态。非法调用和生命周期重入仍抛出原异常；正常并发结构请求现按第 27 节排队，不添加业务 catch 或错误保底。
- DialogNode.Complete 原先遗漏 Context.VerifyMutation，可从只读生命周期通知提交结果，违反第 7.4 节契约。新增核心测试在修复前明确失败：Activated 中 Complete 未报错。现在复用已有守卫；通知失败保持已经提交的模态与交互状态，不发布结果，通知之外的事件仍可正常 Complete 和关闭。

验证：scripts/Test.ps1 完整通过，核心／生成器 153 项、Godot headless 客户端 109 项、独立进程存档重启 4 项，构建 0 警告、0 错误，进程正常退出。新增检查涵盖悬停／时间轴属性独立、既有透明度与颜色保持、弹窗打开／关闭及页面转场中的全局输入门控、只读通知结果守卫；既有资源、Partner、取消／异常恢复及业务闭环继续保留。本轮没有启动原生窗口、截图或调用 Unity。

分类切换输入范围的后续审核与修复已完成，见第 13.11 节；测试通过不等于整个工程不存在其他错误。

### 13.11 Godot 分类及资源准备期间的输入范围（2026-10-03）

审核确认分类内容与分类按钮、筛选框、外壳返回不在同一个物理挂载：Tab 容器锁内容区，外部选择控件仍能收到下一次操作。设置分类的关闭按钮、活动页的收起按钮也在内容挂载外。登录准备资源时尚未进入容器转场；大厅角色切换只禁用该按钮和外壳，其他大厅入口仍可触发 Busy 重入错误。这些是项目输入范围的问题，不修改核心容器的锁或添加全局策略。

DemoApp 增加项目内部 RunAsync(UINode owner, Func<Task> action) 重载，沿用 Busy 与外壳入口禁用，并使用既有 GodotUIElement 输入门暂时禁用 owner 的完整界面。结束时按 owner.IsInteractive 恢复资源输入配置，并恢复可用的原焦点；不覆盖 Button.Disabled 等业务条件。owner 已在销毁时不访问其原生控件；子容器仍由核心负责取消、恢复与清理。无捕获、重试、操作队列或保底动画，直接调用非法重入仍报错。

背包等页面的 SelectTabAsync、设置分类、活动 SelectAsync／FoldAsync、登录 EnterAsync 和大厅 SwitchHeroAsync 使用该范围。初始化绑定和默认分类选择仍走原核心流程，不在初始化时进入项目操作锁；已选择的分类仍是业务上的无变化选择。FoldAsync 直接 Hide／Switch，同一操作不再嵌套调用另一层项目 RunAsync。

验证：本轮 scripts/Test.ps1 通过核心／生成器 153 项、Godot 123 项与存档重启 4 项；追加页面销毁检查后，最终 Godot headless 124 项及独立进程重启 4 项通过，均正常退出，构建 0 警告、0 错误。新增 15 项覆盖分类按钮、筛选及外壳禁用；真实鼠标重复点击与 Esc／关闭请求；完成后的焦点和输入恢复；原异常身份、取消后的原选择；设置分类与关闭／跨层返回互斥；活动收起／恢复保留实例；重新登录等待资源时的重复点击；子操作中销毁页面后无原生节点或残留 Busy／入口锁。既有大厅角色切换检查扩充为验证其他大厅入口同时禁用。测试使用隔离档案，不改正常玩家存档。

本次 Godot 相关审核检查了初始化与动画首帧、核心容器流程及结果通知、适配器资源持有／输入与焦点、Demo 操作期间的输入范围及清理，并完成已确认问题的回归验证。没有启动原生窗口或截图，因此不新增像素层视觉验收；没有调用 Unity，也不将第 14 节待验证的 Unity 演出登记为完成。

## 14. Unity 适配与原生 Demo（2026-10-03）

用户确认增加 Unity 适配和 Unity Demo，通过 Unity CLI 操作普通编辑器，不使用 BatchMode。开发期间不得反复聚焦或切换到 Unity 窗口；重编译使用 focus=false，已连接的项目不重复 open，Game View 分辨率工具不请求焦点。

用户再次反馈后台 CLI 仍干扰窗口后，停止全部主动 Unity 编辑器调用，包括重编译、Play Mode、测试、截图及切换编辑器页面。当前只进行文件修改；不得仅因设置 focus=false 就认为操作不会抢焦点。后续原生验证暂缓，不能将未验证修改登记为完成。

### 14.1 依赖与职责

`src/UIFramework.Unity` 是本地 UPM 包 `com.ui-framework.unity`，当前使用 Unity 6000.3.24f1、uGUI 2.0.0 和原生 Animation 模块验证。纯 C# 核心仍是 netstandard2.1，未改为 Unity 专属代码。运行脚本构建核心 DLL 到包内 Runtime/Plugins；DLL 和缓存不入库，首次打开前必须准备。没有声称验证其他 Unity 版本、移动端、IL2CPP 或 Unity 内 Source Generator；Demo 采用普通 C# 注册。

UnityUIHost 提供主线程检查、帧等待、EventSystem 焦点快照和日志。UnityFramePump 用 MonoBehaviour.Update 完成帧等待，禁用时让未完成等待明确失败；不后台轮询 Unity 对象。UnityUIElement 适配 RectTransform，拥有的 Prefab 根销毁前先失活／脱离父级，再 Destroy，避免延迟销毁造成兄弟顺序不一致；内嵌节点借用已有 RectTransform，不销毁项目控件。

CanvasGroup 门控不覆盖 Button.interactable 等业务限制。锁定时让子 CanvasGroup 不忽略父级门控，恢复时采用原资源设定。空结构挂载不创建可射线命中的 Image，不能挡住标题按钮；实际模态遮罩负责屏蔽下层输入。运行期间新增跨越已有输入快照的控件不属于本 Demo 工作流。

Unity 遮罩颜色（2026-10-07）：ModalBackdrop 的 Button 仅用于点击关闭请求，显式设置 `Selectable.Transition.None`，避免默认 Color Tint 在悬停／按下／禁用状态下修改 Image 的渲染颜色。遮罩颜色由配置的 Image.color 决定，淡入／淡出只修改 CanvasGroup.alpha。本次小改动仅核对源码与差异，未构建或运行原生验证。

### 14.2 使用 API

```csharp
using UIFramework;
using UIFramework.Unity;

var ui = UnityUI.Create(canvas, eventSystem);
ui.Register<InventoryView>("UI/Inventory"); // Resources 相对路径，无扩展名。
var pages = await ui.Root.CreateContainerAsync<StackContainerNode>("Pages", pageMount);
pages.DefaultTransition = UnityTransitions.SlideHorizontal();
await pages.PushAsync<InventoryView>();

var dialogs = await ui.Root.CreateContainerAsync<ModalContainerNode>("Dialogs", modalMount);
dialogs.ConfigureBackdrop(UnityBackdrops.Dim(observeTask), ModalBackdropMode.Shared);

var tabs = await parent.CreateContainerAsync<TabContainerNode>("Categories", embeddedMount);
await tabs.BindAsync("装备", equipmentRect);
await tabs.BindAsync("材料", materialsRect);
await tabs.SwitchAsync("材料");
```

Create 不创建 HUD／Overlay 等默认业务层。挂载和绑定有生命周期，保留异步；组件查询、配置和注册同步。GetRect／GetComponent<T>(path) 获取真实 Unity 控件，路径或组件缺失明确报错，不生成默认控件。所有异步操作须等待或由项目帧入口观察原始异常。关闭项目时先 await ui.DisposeAsync，再销毁 Canvas／EventSystem；编辑器强制停止不等于可等待的正常业务关闭。

### 14.3 资源与转场

默认 UnityPrefabLoader 使用 Resources.LoadAsync<GameObject>，要求 RectTransform 根。Unity ResourceRequest 不可取消，因此取消取得时先等待请求结束，检查取消后不创建晚到实例。资源与实例保持核心既有持有关系；PrefabResource.Dispose 释放适配器引用，实例 Dispose 销毁 GameObject。Resources 的引擎缓存由 Unity 管理，不能将引用释放说成立即卸载纹理／GPU 内存；项目可注入自己的 IUIResourceLoader 管理 Addressables 等资源，本轮不实现该加载后端。

UnityTransitions 提供 Fade、ScaleFade、SlideHorizontal、Simple 帧参数和 Animation。简单转场保存 RectTransform 位置／scale 及 CanvasGroup alpha，完成、取消、失败均恢复。Animation 等待原生非循环 legacy AnimationClip，以未缩放时间设置 time 并 Sample；保存／恢复 speed、time 和 wrapMode，timeScale=0 时可以正常展示 UI。项目提供轨道属性恢复函数，不把业务提交放入时间轴。未播放完成却被外部 Stop 时明确报错，不能将中途停止当成功。

条件与来源依然只有 Transitions.Select(Func<TransitionContext,IUITransition>)。Unity Demo 同一功能页从大厅进入缩放、背包→商店向左侧移动旧页并从右进入新页、商店→背包反向、返回用短横移、简化模式短淡入；同一个 RewardView 从 PurchaseView 进入播放完整奖励时间轴，其余来源使用短缩放，简化模式也用短缩放。直接读取 Source／Target／Direction／Entering 和玩家设置，不保存额外“上一入口”状态，也不新增核心机制。

### 14.4 Demo 范围与验收

Unity Demo 保持原创中文「星庭远征」美术和真实游戏操作：本地标题／大厅、六角色属性／装备／培养、八件装备背包与内嵌材料页、四槽编队、商店数量与确认购买、单次任务奖励、双对比浮窗、嵌套画质设置及演出偏好。十五个业务 Prefab、测试共用的 ClientRoot Prefab、原生场景和四个 AnimationClip 保存于 Assets，可直接编辑；正常运行加载资源而非重建所有控件。未移植 Godot 的邮件／活动／关卡等模块，未接 Gameplay 或联网。两端范围和动画表现不能混用验收结论。

ClientStore 独立于 View，统一存储货币、库存、等级、装备、编队、购买计数、任务领取与设置。复制快照并验证，同步写临时文件和替换正式文件，成功后发布；损坏或写入失败原异常直接传播。存档位于 Application.persistentDataPath/unity-client-save.json。自测使用隔离 GUID 档案，不读写玩家档案。

UnityClient 管理单个 UIContext、项目 Stack／Panel／Modal 挂载、外壳入口锁、返回和异步任务观察；无全局输入策略或诊断菜单。模态层还原、双比较数量限制与状态刷新使用直接项目逻辑。核心 API 未修改，Godot Demo 未迁移或删除。

当前阶段状态：此前 16 项原生测试通过，三种分辨率各生成 19 张截图；但进一步检查发现入场轨道没有完整持久化，之前仅检查完成／恢复不足以证明复杂演出有效。已调整创作脚本为全部轨道编排结束后创建动画资产，并增加实际中间属性断言。这次修正尚未重新构建资源或完成原生验证，现存 `.anim` 不能视为已完成交付。遵照用户停止窗口干扰要求，后续验证暂缓。Unity 适配和 Demo 尚未记录为全部完成。

只读查看最后一次测试输出文件，确认新增断言后为 15 项通过、1 项失败；失败为 Lobby 中间立绘位置应处于 506–759，实际为 505，验证了缺失轨道问题。没有重新调用编辑器取得该结果。运行脚本无操作开关时仅准备核心 DLL，避免默认进入编辑器流程；即便 focus=false，也不承诺 Unity 自身测试／播放流程不会抢焦点。

离线源码检查：使用本地 Unity 6000.3.24f1 引擎／编辑器／uGUI 程序集和 netstandard2.1 核心 DLL，以 C# 9 编译全部适配器、Demo 业务及编辑器创作脚本，0 警告、0 错误；仅运行 dotnet 编译器，不运行 Unity 引擎方法。PowerShell 运行脚本语法检查通过。该检查证明源码类型及 API 引用可以编译，不证明时间轴资源已生成或实际播放正确；离线检查工程及输出位于忽略的 artifacts 中。

## 15. 框架代码审核

本轮审核核心销毁与生命周期、资源释放、生成器、Godot 输入与焦点，以及 Unity 遮罩和转场。修复已复现或源码能够直接确认的问题，不新增功能、诊断系统或兼容入口。

- UINode 原先先执行 DisposeCoreAsync 再缓存任务；Lifetime.Cancel 的同步回调可以再次发起销毁，导致重复清理。现在先发布共享任务，再开始取消与清理。整个清理过程保持生命周期执行范围，继续禁止在节点自己的生命周期中销毁自己或祖先。正常外部重复请求共享同一个任务、完成状态和原始异常；任务代理通过 Unwrap 保留取消状态，不把取消转换为普通失败。
- UIContext 原先在资源释放开始后才缓存销毁任务；资源释放回调再次请求销毁时，可能取得成功任务，而外层实际释放失败。现在执行资源清理前发布共享任务，重复请求观察同一失败；资源和节点仍只清理一次。
- Source Generator 原先把所有类型化方法放在同一个命名空间；Game.Lobby.SettingsView 与 Game.Battle.SettingsView 会产生重复方法，导致整个工程无法编译。类型化方法现在生成到节点所属业务命名空间，全局命名空间节点的方法也位于全局命名空间。注册仍集中在 UIFramework.Generated.GeneratedUIRegistration。使用方导入节点命名空间即可调用 OpenSettingsViewAsync 等方法；同时导入两个同名节点所在命名空间时，使用 Game.Lobby.GeneratedUICalls.OpenSettingsViewAsync(container) 或核心泛型 API 明确目标。不生成别名、不跳过节点、不保留旧位置转发。
- Godot RestoreFocus 原先可将焦点恢复到已经 Disabled 的按钮。现在与初始焦点选择一致，只恢复仍可用的按钮；失效目标不抢走当前焦点。
- Unity 模态遮罩 Hide 原先只将 alpha 动画到零，随后恢复 alpha，没有实际隐藏节点。现在成功结束时提交 show 对应显隐；取消或失败恢复先前显隐和透明度，传播原异常。
- Unity Animation 转场原先先等待一帧才播放，会暴露资源预览状态。现在播放后同步设置 time=0 并 Sample，在首次等待之前应用轨道起点；取消、清理和原属性恢复继续沿用既有契约。

验证：scripts/Test.ps1 通过核心／生成器 157 项、Godot headless 客户端 126 项、独立进程存档重启 4 项。回归包括同步取消回调重入、清理取消状态及异常身份、资源释放失败共享、不同命名空间同名节点的编译与实际调用、禁用按钮焦点恢复。构建 0 警告、0 错误。

Unity 适配器、Demo、创作脚本及测试使用本地引擎程序集离线编译，0 警告、0 错误；新增遮罩显隐／取消和时间轴首帧两项原生测试，但未运行。没有启动 Unity 编辑器或原生 Godot 窗口，不新增视觉验收结论；第 14 节 Unity 资源轨道问题及原生验证仍待处理。此次测试通过不代表框架不存在其他错误。

## 16. 中英文用户文档（2026-10-05）

用户确认建立可在 GitHub 阅读并构建为静态站点的中英文文档，以 Netick 的 Getting Started、Manual、Samples 与 API Reference 为目录层次参考。用户文档置于 docs/site，中文默认、英文镜像 en；每种语言 29 页，另有双语文档维护说明。此次明确允许按使用主题拆分用户教程；内部通用决策、待定范围和验收仍集中于本文，不另建主题设计文档。

使用 VitePress 1.6.4，锁定 npm 依赖，配置双语侧栏、页内目录、本地搜索、代码复制、语言切换和前后篇导航。Markdown 正文使用相对 .md 链接，在 GitHub 不依赖站点插件即可阅读。根 README 改为产品能力、双语入口、运行步骤、支持边界与维护者记录；不把历史候选作为用户功能清单，也不虚构公开包、远程地址、下载版本或框架许可证。

Getting Started 以 Godot 和 Unity 的“创建一个简单窗口”为第一条可操作路径：手工制作场景资源／Prefab，编写窗口 UINode 与原生宿主脚本，再挂载宿主并连接资源。Godot 提供可编辑资源、教程工程和独立 headless 自测；Unity 明确给出 Prefab 与 Inspector 步骤。示例手写注册，不依赖生成器；按钮异步任务由帧入口观察并直接传播原异常。首课只展示单实例打开、关闭和再次打开，复杂菜单、Tab、确认及退出流程留给 Manual 与 Samples。

Manual 以背包保留、页面返回、设置画质弹窗、购买结果、双对比卡、活动收起和来源动画分支说明实际能力。API 索引按源码核对签名、默认参数与所有权；引擎配方分开描述，不把 Godot 的 delay／Tween 参数写成 Unity 能力。明确手写 Register 不读取 UIResource 属性，生成器把属性路径传给注册；类型化调用位于业务命名空间。AddLifecycle 限挂载前，空闲状态可 RemoveLifecycle 取消通知，已初始化行为仍需最终清理。

GitHub Actions 的 Documentation 工作流仅在 PR 构建检查和手动 workflow_dispatch 时运行；只有手动运行部署 Pages。configure-pages 输出决定部署 base，不写死仓库名。当前仓库无远程配置，未推送、未实际发布，也未验证真实 GitHub Actions 执行。操作要求集中于 docs/site/README.md。

验证：29 对页面的对应关系、相同 C#／XML 示例、全部站内文件链接与教程代码同步检查通过。根路径和 /UI-Framework/ 子路径站点构建通过；独立 headless Chromium 检查桌面侧栏、中文／英文搜索、同页切换语言、真实代码复制、390px 窄屏菜单及资源响应，没有页面异常或失败请求。检查桌面、英文和窄屏截图，目录与正文清晰可读；截图输出不纳入 Git。

核心文档场景可编译并运行，15 项检查通过；Godot 教程构建 0 警告、0 错误，14 项 headless 检查通过，包含初始菜单、真实按钮开关、分类实例值保留、返回后键盘焦点恢复、明确取消／确认、结果清理与关闭。Unity 教程和适配源码使用本地 6000.3.24f1 程序集离线编译，0 警告、0 错误，未执行原生运行；第 14 节待验证状态继续保留。没有启动引擎 GUI 或操作用户窗口，未修改核心 API、游戏 Demo 业务及无关未跟踪资源。

### 16.1 用户文档写作规范

用户要求描述清晰、易懂、精简、抓重点。后续文档先说明用途，再给操作和必要规则；删去重复限制、维护过程和无实际用途的示意代码。入门按实际操作顺序组织，场景资源与字段明确对应，完整源码可折叠，避免大段代码打断步骤。中英文同步维护，重要行为不能因精简而省略。

本轮重写 Unity Getting Started 为准备、安装、场景、三个 Prefab、接入、运行六步；Manual 精简为用法和要点，保留实际契约。双语与链接检查、站点构建、浏览器六步顺序和源码展开检查通过；教程源文件与框架 API 未改变。

### 16.2 全仓库文档审核（2026-10-05）

覆盖 68 个 Markdown 文件：中英文用户指南、API、Demo 操作说明、素材记录及维护者文档。用户指南先说明场景，再给必要代码与限制；删除重复说明，历史计划标明阅读范围。Godot 入门统一为六步，完整宿主代码折叠展示。

修正 Node 可为纯结构节点的定义；Core API 按所属容器分组；参数与生命周期示例改为实际控件绑定、数据刷新和装饰暂停；统一装备参数示例。修正奖励流程描述、对比窗返回列表维护，以及转场示例中的返回动画。保留完整素材许可和原生验证限制。

验证：全仓库本地链接／标题锚点、29 组双语代码和教程源码一致性通过；VitePress 根路径及 /UI-Framework/ 子路径构建通过，两种路径的 59 页浏览器检查通过（搜索、语言切换、复制、窄屏目录及布局）。核心文档示例 15 项、Godot headless 入门 14 项通过；修改后的节点参数、生命周期及生成器示例编译通过。未启动引擎 GUI；Unity 原生行为和时间轴待验证项仍保留在适配说明。

### 16.3 容器场景与使用说明（2026-10-07）

用户要求容器文档具体说明定义、使用场景和操作方式。概念页按“独立窗口、单窗口历史、内嵌分类、叠层模态”提供容器选择表；Panel／Stack／Tab／Modal 各章给出资源结构、实际代码和实例保留／销毁行为。侧栏显示容器名称，下一步与游戏场景提供直接入口，中英文同步。

明确当前行为：Modal.Open 保留下层显示，只将输入交给顶层；Stack 的稳定状态只显示当前窗口，Push 保留隐藏历史、Pop 每次销毁顶层并恢复一个历史实例。多级模态菜单用一个 Modal 外壳承载 Stack，窗口可以是独立资源，不引入新的容器模式。文档展示设置→画质→高级画质、逐级返回、首页关闭整个流程及两端挂载。转场可能短暂同时显示源／目标；不宣称当前提供串行退出再进入策略。修正旧指南“Pop 必须存在更早页面”的错误描述：最后一项可以 Pop，之后栈为空。

验证：核对当前容器、生命周期与适配扩展源码；文档检查覆盖 74 个 Markdown、32 组双语页面，示例代码镜像、教程源码、内部链接与标题锚点通过。本次只修改用户文档与站点导航，未构建或启动引擎，未执行新增示例的原生运行验证。

## 17. 引擎生命周期绑定（2026-10-05）

用户确认补全 Unity／Godot 生命周期绑定，以同步扩展方法快速配置。实际场景：退出关卡或销毁关卡对象时，关闭所属游戏 UI、窗口及弹窗，不影响其他逻辑子树；绑定不负责返回主菜单或加载场景。

- Unity：UINode／UIContext.BindLifetime(GameObject) 或 BindLifetime(Scene)。场景绑定创建场景内的生命周期管理 GameObject，HideInHierarchy 隐藏；共享观察与帧泵对象同样隐藏并跨场景存活。管理对象只属于绑定，不改动传入 GameObject 的层级、显隐或所有权。停用和从未激活的对象也能在销毁后完成清理。
- Godot：UINode／UIContext.BindLifetime(Godot.Node)，场景使用场景根节点。由 SceneTree 帧信号观察，不增加场景节点；禁用、暂停、隐藏或移出树不代表销毁，Free／QueueFree 才触发结束。
- Node 绑定调用节点的共享 DisposeAsync，清理其子树；Context 或 Root 绑定调用 Context.DisposeAsync，继续归还资源。绑定仅接受已挂载、正在初始化或 Ready 的节点，每个节点同时允许一个显式绑定。Unity 强类型窗口自动观察根 RectTransform，原生业务脚本自动观察自身组件。自动观察独立于显式绑定。销毁窗口根、销毁显式绑定的对象或卸载绑定场景都触发同一次节点清理。解除显式绑定后仍保留自动观察。
- 返回 UnityLifetimeBinding／GodotLifetimeBinding。Completion 等待实际清理并保持原始失败与取消状态；框架观察同一个 Completion，不遗留无人观察的代理任务。Dispose 仅解除绑定，不关闭节点、不销毁传入对象；Unity 会移除自己创建的场景管理对象。主动节点销毁也会结束绑定。祖先清理过程中解除子绑定不会重复完成任务。
- 自动结束不播放退场动画；正在进行的框架操作沿用 Lifetime 取消和清理。销毁后的原生表面没有属性可恢复，仅在绑定触发的终结流程中停止写入这些表面；未绑定的外部销毁仍明确报错，已 Dispose 的显示对象仍不能继续操作。不包裹异常，不把业务回调失败降级为成功。
- 两端帧等待独立于场景对象。GodotUIHost.NextFrameAsync 公开给项目自定义动画；等待后检查取消 token，避免控件释放使信号等待永不完成。Demo 自定义过场已迁移；拥有原生场景的 Demo 节点由引擎释放原生信号与节点绑定 Tween，业务 OnDispose 只清理模型订阅及持有。
- 清理回调不依赖已经销毁的控件；需要读取控件或播放退场时，先主动等待关闭，再卸载场景。项目仍观察自己的操作任务；应用退出前等待 Context 清理，不能依赖已停止的引擎主循环。

验证：核心／生成器 157 项通过，Godot 客户端 headless 139 项通过，存档重启 4 项通过；新增生命周期专项 13 项单独通过，包含真实设置与对比窗口的外部销毁、项目时间轴／Shader 过场清理及材质释放、异步清理、重叠绑定和原始异常。Unity 6000.3.24f1 隔离 batchmode Play Mode 7 项通过，涵盖隐藏场景管理对象、场景卸载、资源与多层遮罩、未激活对象、解除绑定、重叠绑定、淡入与 AnimationClip 取消、原始错误及未绑定销毁报错。新增 scripts/Test-UnityLifetimes.ps1 和 Run-Demo.ps1 -LifetimeTest 可重复运行专项；测试存档／隔离工程／日志均在忽略目录。

适配器、Demo、测试离线编译无警告无错误。中英文指南、两端 API 与 Demo 操作说明同步更新；68 个 Markdown 的链接、标题锚点、29 组双语代码一致性及站点构建通过，59 页浏览器检查通过。此前 Unity 教程及完整 Demo 时间轴资源的待验证范围不因本次专项验证而自动宣称完成。未推送、未发布网站。

## 18. 可选 MVVM 模块（2026-10-05，已实现）

采用独立运行时、Mono.Cecil Weaver、Unity／Godot 适配和编辑器模块。普通 VM 无需框架基类；类型使用 ViewModel 标记，逐属性 FieldNotify，计算属性声明依赖，Command 标记业务方法。运行时属性和命令访问由织入代码直接调用，不使用动态代码或反射调用业务方法。

Runtime 的创建与释放现由框架内部自动管理，可跨多个 UIContext（见 18.4）。Create Instance 每个界面独立创建；Manual 接受借用实例；Shared Asset 对每个原生 VM 资产克隆一次，同一 Runtime 共享，原始资产不参与运行时写入。Unity 资产为 ScriptableObject，Godot 为 Resource。安装模块后自动启用；Core 提供渲染无关的 Context 和节点扩展生命周期。

支持四种绑定方向、嵌套路径重新订阅、显式空值表现、静态转换函数、同步／Task 命令与 CanExecute，以及 ObservableCollection／INotifyCollectionChanged 增量列表。默认错误必须抛出，缺失成员、类型错误不得变为空值表现。首版无虚拟化或额外对象池。

两端 GUI 参考 UE Viewmodels、View Bindings、控件属性入口；Unity 使用 UXML／USS，不使用 IMGUI，运行时保持 uGUI。支持原生资产发现、三种来源、拖放搜索、方向与转换、列表条目资源、保存／Undo／Prefab override，以及独立临时 Runtime 安全预览；预览不执行命令、不写原资产。Manual 无预览工厂时明确显示缺少预览来源。

验收包含两端真实游戏 UI 示例、核心和织入回归、Godot headless、Unity 原生编辑器／Play Mode、隔离 WebGL IL2CPP 示例。阶段验证后本地提交，不推送。当前已完成节点扩展和通知／访问 Weaver 初始接入：原有核心 157 项、织入后运行测试 5 项通过（setter 副作用与相等值、计算依赖、继承通知、直接命令与异常身份、双向归一化、嵌套替换与解除订阅）；列表、完整错误边界、两端适配／GUI／预览、Demo 和 AOT 验收仍在实施，不能据此宣称模块完成。

### 18.1 运行时与两端接入阶段

运行时现已包含三种来源的所有权、跨 Context 共享、带循环引用的资产克隆、绑定清理、嵌套路径替换、双向归一化、集合增量操作、共享命令忙碌状态和取消等待。Weaver 生成直接访问入口及成员描述，计算依赖通过虚方法覆盖支持继承。Cecil 固定为 0.11.5，与 Unity 的官方 Mono Cecil 包保持一致；仅构建工具引用，不进入游戏运行时。

Unity 通过 ILPostProcessor 处理项目程序集及 Portable PDB，注入 Preserve 入口供后续裁剪验证。Godot GUI 插件以源码安装到 addons，确保原生场景能保存 C# 脚本引用；Prepare-GodotMvvm.ps1 从模块源码安装，Demo 内生成副本不重复维护。代码绑定可用 UseMvvm；原生配置和帧观察分别通过 UseUnityMvvm／UseGodotMvvm 一次接入。

两端编辑器已具备数据源、绑定表、成员拖放、转换器筛选和属性入口。Unity 使用 UXML／USS；Godot 使用 EditorDock／Inspector 插件及原生 Undo 管理器。初始值预览使用独立 Runtime 克隆来源，禁用命令与反向写入，退出时恢复显示值。完整 GUI 操作验证仍在继续。

本阶段验证：核心／生成器 157 项，MVVM 织入后运行测试 13 项通过；Godot 原生 headless 14 项通过，覆盖资产不变、循环引用、原生类型数组独立、双向编辑、命令、清理、预览恢复和场景配置保存重开。Unity 真实 ILPP 编译与原生 Play Mode 1 项资产／绑定流程通过。Godot 插件启用后的 headless 编辑器导入通过。游戏 Demo 业务迁移、完整 GUI Undo／Prefab 验收、双语用户文档和 WebGL IL2CPP 尚未完成，模块仍处于实施中。

### 18.2 客户端迁移与实际流程修正

两端客户端接入可选模块：玩家资产由 Runtime 克隆并共享；设置和装备详情通过 CreateViewModel 建立节点独立实例；购买使用命令；背包通过 ObservableCollection 和原生条目资源绑定，条目采用 Manual / Item，不需要业务 View 类。项目代码继续负责布局、筛选、排序、确认和奖励演出。运行时增加同步 CreateViewModel、共享资产获取及 WhenIdleAsync，代码创建与 GUI 来源使用同一所有权逻辑。

动态列表暴露了适配器静态捕获控件树的问题。输入控制现在遍历当前原生子树，保留各控件的原始输入配置；合法增加、删除列表条目不会留下过期引用，新增条目也参与输入锁。逻辑节点根对象被无绑定销毁仍直接报错，不增加跳过或降级分支。

Unity 已重新保存编排器生成的真实 AnimationClip 轨道，替换旧的仅根透明度资源。Native Play Mode 的游戏客户端、适配、时间轴及生命周期共 26 项通过；客户端测试按约定 16:9 Game View 执行，浮点恢复使用 .001 精度检查。Godot 客户端 139 项、MVVM 原生 14 项通过。Weaver／Runtime 当前 19 项通过，包括不支持声明构建失败、抽象基类、重复织入和 Portable PDB。

隔离 WebGL IL2CPP 高裁剪示例已实际构建并在 Chromium WebGL 中通过 14 项。该流程发现 TaskCompletionSource 的 RunContinuationsAsynchronously 可使单线程 WebGL 清理停滞。核心和 Unity 生命周期共享任务采用直接发布；弹窗结果通过 Context 捕获的 SynchronizationContext 延后发布，普通 CLR 无上下文时使用其默认线程池。已接受结果有独立状态，批量关闭仍优先保留确认结果；不依靠线程池保持 UI 调用次序。核心 157 项回归通过。

双语用户文档新增 MVVM 入门、GUI 操作和 API 三组页面，链接／双语代码检查及站点构建通过。Unity 编辑器实际验证数据源编辑、Undo、Prefab Override、预览与恢复；Godot 编辑器验证来源编辑、原生 Undo、属性绑定入口及配置恢复。最终回归已完成：核心 157、MVVM 19、Godot 客户端 139、存档重启 4、原生 MVVM 14、Unity Play Mode 26、WebGL IL2CPP 高裁剪 14 项通过；74 个 Markdown、32 组双语页面检查及站点构建通过，65 页浏览器检查通过。检查了 MVVM 文档页面截图。最后修复 Godot 删除／重排撤销在切换选择后引用错误界面的问题，新增原生编辑器回归；Manual 缺少预览工厂时在面板显示来源名称。仅本地提交，未推送或发布。

当前使用边界：首版 GUI 的显式空值内容采用文本，带业务参数的命令通过代码绑定。Unity Getting Started 脚本已在 batchmode 编译，教程 UI 仍未原生运行验证。

### 18.3 命令发起关闭的生命周期重构

“购买确认后关闭确认窗口”是正常客户端流程，原实现让节点清理与发起关闭的命令互相等待。移除该使用限制，不要求项目把关闭移到另一个回调。

命令在执行前登记，使用异步执行上下文识别销毁的发起命令。节点 Lifetime 结束时按实际销毁调用链决定是否取消。外部销毁在等待子节点前即可取消父节点命令，并等待全部命令及 VM 清理。命令发起自身销毁时，先解除绑定，取消并等待其他命令。发起销毁的命令继续执行，独立 VM 在全部所属命令结束后释放。隐藏和关闭后进入 KeepAlive 缓存均保留绑定、运行中的命令与 VM。

Runtime 同样区分结束绑定和完整释放：命令内等待 Runtime 关闭先完成结束绑定，之后由 Runtime 持续观察该命令及延迟释放；外部 DisposeAsync 等待完整释放。WhenIdleAsync 持续收集命令运行期间新增的释放任务，即使命令失败也先等待清理，然后传播原始异常；释放失败记为原始异常的附加清理错误。私有 VM 与共享资产均不在所属任务结束前释放。

Godot 购买确认改为单个命令执行购买、CloseToAsync、奖励展示，移除按钮的第二个表现回调；Unity 购买窗口关闭按钮直接绑定 VM 命令并等待关闭自身，不改变其购买确认与奖励窗口组合。

验证：核心 157、MVVM 31（新增 12 项）、Godot 客户端 139、存档重启 4、Unity 原生 Play Mode 26、WebGL IL2CPP 高裁剪 17 项通过；新增 WebGL 检查实际等待自身窗口关闭、命令继续执行时 VM 存活及最终释放。中英文文档链接／代码检查、站点构建通过。首轮 Godot 139 项业务检查通过但进程退出时出现一次原生 finalizer 访问异常；随后重建并两次完整重跑均以 0 退出，未复现；保留原始日志，不在业务代码添加捕获或降级。

### 18.4 MVVM 初始化与释放由框架托管（已确认）

用户要求 MVVM 生命周期作为内部黑盒执行，不由业务创建、启用或释放。Core 增加 Context 扩展生命周期：Context 构造时初始化，Root 和资源结束后清理扩展，失败保留原始异常并继续必要清理。Core 不引用 MVVM、Cecil 或引擎程序集，未安装模块时不增加服务。

安装模块后自动为 Context 创建 Runtime、配置节点扩展并接入引擎任务观察。普通 .NET 的项目启动入口由 Weaver 注入注册调用；Godot 源码插件通过模块入口注册宿主适配，Unity 通过原生运行时／编辑器加载入口注册。重复注册幂等，重复织入不重复添加启动调用。

**直接构造独立 VM。** 背包界面通过 `CreateViewModel<T>` 或编辑器的 Create Instance 创建 VM 时，构造失败需保留业务抛出的原始异常。Weaver 在定义 VM 的程序集中为带公开无参构造的非抽象 `[ViewModel]` 类生成直接构造工厂，沿用程序集启动入口一次登记，直到请求创建时才执行构造。普通 C# 和 Godot `Resource` 共用此路径，运行时不反射构造。结构体参数和 Unity `ScriptableObject` 不生成独立工厂。

创建先遵守引擎资产策略。有模板时克隆模板；无模板时优先使用当前 Runtime 的 `RegisterFactory`，其次由支持该类型的原生适配器创建，其余使用生成的工厂。缺少公开无参构造时，项目可通过 `RegisterFactory` 传入业务依赖。Unity 全局 VM 仍通过已登记的模板共享。

项目只使用节点绑定和 `ui.GetMvvm().RegisterFactory(...)`、`ui.GetSharedViewModel(...)` 和 `ui.WhenMvvmIdleAsync()`。跨 Context 共享使用 second.ShareMvvm(first)，需在创建节点前配置；引用计数由内部维护，最后一个 Context 自动释放 Runtime。ConfigureMvvm 保留给模块适配、隔离预览及低层测试，不作为入门初始化步骤。

两端 Demo 移除 Runtime 构造、启用和释放；项目订阅节点仅负责自身模型事件，不再承担 MVVM 生命周期。验证：核心 157、MVVM 34（包括无 VM 声明时的启动织入、自动初始化／释放、共享 Context 最后释放）、Godot 客户端 139、原生 MVVM 14、Unity Play Mode 26、WebGL IL2CPP 高裁剪 17 项通过。Godot 编辑器来源／Undo／配置恢复，Unity 编辑器 Undo／Prefab Override／预览恢复通过。源码构建无警告无错误，中英文文档链接／代码一致性及站点构建通过。

### 文档快捷启动

新增根目录 Open-Docs.cmd 与 scripts/Open-Docs.ps1：双击启动 VitePress 并打开网页；已运行服务直接复用，端口占用其他站点明确报错。服务在后台隐藏启动，首次缺少依赖时执行锁定依赖安装。默认 4173，Port 可指定，NoBrowser 用于不打开窗口的验证。

## 19. Unity Timeline 转场适配（已确认）

大厅多元素入场、奖励演出需要 Unity Timeline 原生多轨编排，现有 legacy AnimationClip 适配不能替代 Timeline。新增 UnityTransitions.Timeline(enterDirectorPath, exitDirectorPath, restore)，路径相对节点根，分别引用 Prefab 中两个 PlayableDirector；项目在资源中配置资产和绑定，不新建 Core 动画编排机制。

要求组件启用、关闭 Play On Awake、资产时长有限且 Director 无既有播放图。框架用 Manual 更新和未缩放时间采样，首帧等待前应用起点，报告单调进度。结束、取消或失败后停止图、恢复时间／更新模式／结束模式，并恢复项目声明的所有表现属性。playAnimation:false 沿用直接跳过；来源和阶段分支沿用 Select。Director 被无关代码提前停止、暂停或替换资产直接报错；已有生命周期绑定触发销毁时按取消处理，不写入销毁对象。轨道不执行业务或修改框架根节点显隐。

Runtime 仅新增 Director 引擎模块依赖；Demo 用 Package Manager 安装 Timeline 1.8.13，保存真实多轨 .playable、子 AnimationClip、Animator 与 Director 绑定。大厅和购买奖励迁移到 Timeline，其他来源及简化演出保留已有轻量分支。AnimationClip 是独立有效能力，专项测试迁至 LegacyLobby 测试资源；没有旧业务入口。

专项验证发现转场原本只监听容器 Lifetime，子节点绑定销毁不会取消动画。Core 转场现在同时链接容器及进入／退出节点 Lifetime，防止已释放节点继续播放；新增核心与原生销毁回归。验证：核心 158、MVVM 34、Godot 客户端 139、Unity 原生 Play Mode 31 项通过。Unity 新增 5 项 Timeline 专项，覆盖首帧采样、Time.timeScale=0、完成及退出、跳过、取消后重播、外部停止、原始通知异常、错误配置和绑定销毁；原有客户端来源／简化演出分支同步验证。两种语言的 API、资源结构和使用代码检查及站点构建通过。未推送、未发布。


## 20. Getting Started 从第一个窗口开始（2026-10-05）

用户要求教程手把手从创建简单窗口开始，覆盖引擎资源、脚本编写和宿主挂载。原有教程一开始要求读者搭建主菜单、设置 Tab 与确认退出；这会让初次接入同时处理多个容器能力和业务流程，现改为 HelloWindow。

Godot 与 Unity 教程顺序一致：准备项目和依赖、建立窗口资源、编写普通 C# UINode、创建 Main 场景宿主、挂载并指定资源，最后运行检查。窗口启动时显示；Open 使用默认单实例，Close 销毁，之后再次打开创建新实例。文档澄清 UINode 是框架逻辑节点，不作为 Godot Node 或 Unity MonoBehaviour 附加到窗口资源；引擎宿主脚本才挂在 Main／Canvas。

`docs/examples` 的两个引擎教程源码随页面同步。Godot 场景和 smoke 检查同步缩小到首次加载、实际按钮关闭／重开、单实例复用与 Context 清理。文档检查逐文件对比 `HelloWindow.cs`、`TutorialHost.cs` 与两种语言的代码块；站点首页和下一步链接由首个窗口场景引导到正式 Manual。

验证：文档链接、标题锚点、32 组双语代码与两个窗口源码同步检查通过；VitePress 站点构建通过，Chromium 检查 65 页、搜索、语言切换、复制、窄屏导航与六步目录。Godot 教程工程构建无警告，通过 8 项 headless 检查；Unity 示例脚本由 Unity 6000.3.24f1 batchmode 编译，未执行原生 UI。检查了桌面教程截图。未修改核心 API 或游戏 Demo 业务。


## 21. 原生业务节点与引擎 MVVM 适配重构（已实现）

用户要求业务 UI 直接继承对应引擎的节点基类，挂载在 Prefab／场景上，使用原生序列化字段、编辑器配置和引擎能力。已确认完整迁移 Unity、Godot 的适配、生成器、MVVM、Demo、测试和全部用户文档。Core 保持渲染无关，结构 Root 和逻辑容器仍由 Core 管理；业务节点由资源实例化取得，不通过普通 C# 构造函数建立原生对象。

两端适配类型和方法采用统一名称，通过 UIFramework.Unity／UIFramework.Godot 隔离；MVVM 适配通过 UIFramework.Mvvm.Unity／UIFramework.Mvvm.Godot 隔离。原生业务基类均命名 UINode、UINode<TArgs> 和 DialogNode<TResult>，不使用 Unity／Godot 前缀。共同能力的 API 名称与共同参数保持一致，真实引擎类型及专有能力允许差异。混合引用 Core 和适配时用命名空间别名解决同名歧义，不保留旧名称转发。

用户同时要求 MVVM 针对原生 UI 工作流优化：配置与 UI 资源一起编辑保存，支持原生控件选择和引用，完善项目可引用 VM 资产的发现及引用，并覆盖 Global VM 的编辑器发现／查找。Unity 编辑器继续使用 UXML／USS 与 UI Toolkit，Godot 使用原生编辑器插件；Undo、Prefab Override、场景保存重开和独立预览恢复属于验收范围。GUI 与代码绑定继续使用同一执行逻辑，Runtime 初始化和释放继续由框架托管。

原 21 阶段 Global VM 仅指编辑器发现项目内可直接引用的 VM 资产；Unity 当前重构已由第 30 节替代。该阶段定义为：Unity ScriptableObject 和 Godot Resource；不发现或选择普通 C# 对象类型，不增加运行时具名全局 VM 注册或查找。GUI 保存引擎原生资产引用，由资产取得 VM 类型和成员描述；移除 GUI 来源配置中的类型名称／程序集限定名称，不用字符串类型引用或重命名保底维持旧配置。资产搜索支持搜索、筛选、选择引用和定位来源；预览继续使用资产克隆，不修改原资产。普通 C# VM 仍支持运行时代码创建和绑定，不进入 GUI 资产发现工作流。

Godot GUI 和运行时代码创建能力继续保留；Unity GUI 不再选择三种创建方式，采用第 30 节的全局目录与本地注入。原 GUI 的来源类型由引用资产确定；Manual 的资产引用用于声明来源类型及显式提供预览样本，运行时实例必须由业务提供，不能因为缺失而自动使用资产实例。Shared Asset 仍在所属 Runtime 内缓存共享实例，跨 Context 共享沿用现有显式共享配置。用户要求绑定目标按原生控件引用保存，不以节点名称或 UI 层级路径作为绑定身份。Unity 使用 Component 引用；Godot 改为由场景维护的原生控件引用，并按引擎可序列化的能力调整配置载体，不继续在 ViewBindingResource 中保存手工 NodePath 再 GetNode 查找目标。引擎内部序列化的引用表示与框架手工路径关联区分：框架不要求用户维护路径，运行时直接使用已解析的目标对象。目标字段、属性和命令的成员名称仍用于选择绑定成员，不与控件层级身份混用。

控件重命名、移动到其他父节点后，同一控件的绑定应保持有效；保存重开、Undo／Redo、Prefab Override、PackedScene／Prefab 克隆及多个实例必须验证引用正确指向各自实例，不交叉引用其他窗口或模板控件。删除控件或真正丢失引用时直接报错，不按旧路径、同名节点或其他控件保底重绑，不以每帧扫描维持引用。

本节是当前设计契约，实施与验证结果见 21.1–21.5。第 20 节为旧教程阶段记录；当前 Getting Started、Manual、Demo 与 API 使用原生业务脚本工作流。


### 21.1 Core 身份与创建阶段（阶段记录）

Core 增加 IUINode，业务对象通过一个 Core UINode 执行状态与清理。容器泛型、查询、历史和输入所有者返回业务身份；生命周期和转场 Node／Source／Target 同样保留实际业务对象。资源原生业务节点通过 IUIResourceNodeProvider 取得；注册配置回调在 Context 与参数建立后、MVVM／业务初始化前执行。纯 Core／自定义后端使用显式工厂，生成器对 Core 类生成工厂，对原生资源节点使用资源注册；不反射构造引擎脚本。

本阶段 Core 构建无警告，核心／生成器 163 项、MVVM 34 项通过。新增 5 项验证资源业务身份、单实例重开、配置与参数顺序、来源历史身份、原生结果弹窗以及配置失败的原始异常与资源释放、工厂返回空时不转用资源脚本。两端原生类、Demo、编辑器和用户示例仍在迁移，尚未完成本次整体重构或引擎验收。

用户进一步要求编辑器可配置转换器，参考 [UE MVVM 工作流](https://dev.epicgames.com/documentation/en-us/unreal-engine/umg-viewmodel-for-unreal-engine)。绑定行支持类型筛选的转换函数选择；选择后显示函数参数配置，遵循 UE 一个输入、一个返回值的转换函数范围，输入可来自明确常量或 VM 成员，成员变更触发重新求值；本轮不添加多输入转换机制。双向绑定的正向和反向分别配置，不能猜测逆转换。沿用显式 Converter 标记与 Cecil 直接调用，不增加运行时反射业务调用或新 Analyzer；GUI 配置、预览和运行时使用同一转换执行逻辑，错误原样传播。

### 21.2 原生基类与资源阶段（阶段记录）

两端业务基类已改为原生组件：Unity UINode 继承 MonoBehaviour，Godot UINode 继承 Control。资源注册从 Prefab／PackedScene 根节点取得实际业务脚本，配置回调在 Context 与参数建立后执行，框架初始化前完成 Awake／_Ready；原生回调仅负责本地控件准备，Context 业务使用框架初始化。GetRoot 与 GetControl 使用统一名称；业务脚本可直接序列化原生控件引用。Godot 的原生 Name／IsVisible 与逻辑命名冲突，因此两端业务基类统一暴露 UIName／IsUIVisible，IUINode 接口仍使用 Name／IsVisible。

原生节点自动绑定组件生命周期，显式绑定其他对象不覆盖自动绑定。Unity 原生测试发现销毁时释放显示对象早于转场恢复；现由节点取消 Lifetime，并等待参与转场完成恢复后再释放。新增回归验证原始取消异常及无额外清理错误。

验证：核心／生成器 164 项、Unity 原生节点 7 项通过；Godot 首个窗口教程 8 项 headless 通过；Unity 教程及两端适配构建无警告无错误。首个窗口中英文教程已同步原生脚本挂载和控件引用。游戏 Demo、完整 MVVM 编辑器和其余用户文档仍在迁移，本阶段不代表整体重构完成。

### 21.3 转换器编辑与验证（2026-10-06）

两端绑定详情现可选择转换函数，显示输入／输出类型，并将单个输入配置为来源成员或常量。VM 成员沿用 Source 路径与通知，常量使用函数输入类型解析，支持文本、布尔、数字、枚举，数字采用不变区域的小数点格式。常量只支持 OneWay／OneTime，不能伪装为可写 VM 成员；TwoWay 正向来自 VM，反向来自控件，分别选择函数。配置使用 Converters.Configure，预览与运行时共用；静态函数仍由 Weaver 生成直接调用。失效函数、错误常量和转换错误直接抛出。

Godot 编辑配置后保留选中绑定并重建详情；选择转换函数后可继续配置参数。Godot VM 资产需要 Tool 才能在编辑器执行其 C# 属性和预览；无 Tool 的原生资源在编辑器不具备该行为，不进行类型名称保底。

验证：核心 164、MVVM 41 项通过。Unity 原生编辑器验证 GUI 参数、独立预览及恢复、原始资产不变、Prefab 保存重开、控件引用映射、Undo；Godot 原生 headless 验证场景保存重开与实例预览，原生编辑器验证参数 GUI、选中行保留、Undo、预览恢复。脚本 scripts/Test-MvvmConverters.ps1 在隔离项目重复验证上述流程，中英文操作／API 文档及站点构建通过。Unity UXML／USS 使用原生编辑器导入，无 IMGUI。此阶段完成转换器配置，两端完整资产发现、控件引用和游戏 Demo 的原生节点迁移仍在实施。

### 21.4 游戏 Demo 原生脚本阶段（2026-10-06）

两端业务窗口均继承引擎原生 UINode／参数节点／结果弹窗，独立脚本与资源根节点对应；Core 工厂仅用于结构节点和隔离适配测试。Godot 确认窗口使用独立 Confirm.tscn，不再与业务 Modal 的根脚本混用同一场景。确认文本通过 Register 配置回调赋值，移除引擎脚本的业务构造参数。Unity 窗口 Prefab 已通过原生 Editor API 挂载对应组件，资源编排器同步生成原生业务脚本；控件查询使用统一 GetControl，列表所属节点采用 IUINode。

两端 Demo 构建无错误。Godot 完整客户端 139 项、Unity 原生 Play Mode 31 项通过，Godot 生命周期独立检查 13 项通过。Godot 退出仍出现少量 RefCounted 引用计数为零的 ObjectDB 警告（完整客户端 3 个，独立生命周期 2 个），尚未定位，不标为已解决，不在业务添加 GC 或降级掩盖。完整资产发现、原生绑定目标引用及其余用户文档仍在迁移。

### 21.5 原生 MVVM 配置与用户文档（2026-10-06）

两端来源配置仅保存 VM 资产引用，删除 TypeName，不再列出普通 C# 类型。编辑器按 ViewModel 的显式标记发现 ScriptableObject／Resource 资产，提供搜索与定位。Manual 资产声明类型并提供明确预览样本；预览独立克隆，运行时仍必须由业务提供实例。列表 Item 来源由条目节点直接提供，项目普通 C# 条目不保存类型引用；无需另外声明 Item 来源资产。

Unity 的 MvvmBindings 继续保存组件引用与数据列表，所有 GUI 配置通过 SerializedObject／SerializedProperty 写入，支持 Undo／Prefab 修改；控件 Inspector 的绑定入口按需通过 Undo 添加可选组件。Godot MvvmBindings 同时保存原生 Control 引用数组和绑定 Resource，新增、删除、移动及 Undo 同步修改两组数据；ViewBindingResource 移除 Target NodePath，运行时不按控件路径解析。真正丢失引用直接报错。

此阶段两端在 GetOptions 中校验原始转换配置，再将预览设为只更新显示。该内部入口后来由第 42.6 节的共享绑定计划替代，避免掩盖无效反向函数或常量写回。先完成配置校验再连接控件事件，失败不残留订阅。可复用 NodeLifecycle 的初始化和清理统一接受 IUINode，传入实际业务身份；新增回归。节点扩展仍面向 Core 状态，负责框架模块的低层接入。

全站更新统一适配名称、原生业务基类与资源挂载、注册回调依赖注入、生命周期身份及资产配置说明。Core／生成器 165、MVVM 41、Godot 客户端 139、原生 MVVM 14、Unity Play Mode 31 项通过。两端原生编辑器验证转换器参数、Undo、预览恢复、Manual 样本、资源保存重开及控件重命名／换父节点／克隆后的引用映射；验证脚本可重复运行。WebGL IL2CPP 高裁剪示例实际构建并在 Chromium 通过 17 项，结果弹窗改为原生组件。用户文档链接／双语代码、站点构建、65 页浏览器检查及 15 项无引擎示例通过；参数与生命周期原生示例编译无警告无错误。Godot 退出 RefCounted 警告继续如 21.4 保留记录，尚未定位。

最终补验：Godot 原生首个窗口教程 8 项、Unity 原生节点 7 项通过；Unity 的转换配置 SerializedProperty 修改产生 Prefab Override，Undo 恢复原始配置。转换器、原生绑定引用和资产来源阶段已完成并验证；Godot SDK 退出时 RefCounted 警告作为明确未解决项保留。

## 22. MVVM 属性绑定暂停／恢复（2026-10-06，已确认）

新增同步扩展 PauseBinding(IUINode node, string propertyName)／ResumeBinding(IUINode node, string propertyName)。字符串指定 VM 属性；简写按来源路径末端成员匹配，对应多个不同来源路径时报歧义错误，调用方须给出 Source.Member 完整路径。同一来源路径的所有属性绑定一起处理，只限当前节点，不递归子节点，不处理命令、集合和显式常量输入。代码与 GUI 属性绑定共用同一执行逻辑。

暂停保留订阅和嵌套路径跟踪，停止 VM 到控件更新及控件到 VM 回写；恢复读取 VM 最新值并执行原有转换／空值规则，OneTime 也同步一次，随后保持其原有模式。先验证整组状态，再改变暂停标记；重复暂停、未暂停恢复、缺失绑定、已释放节点直接报错，不引入嵌套计数。恢复时尝试同步整组，失败记录并传播原始首个异常，其他失败按既有清理契约关联，不隐藏失败或保底显示。

用户负责动画播放、停止、清理与恢复时机。节点隐藏和关闭后缓存均保留绑定，销毁时解除绑定。两端 Demo 在角色培养提交存档后，以 Hero.Power 暂停／恢复配对播放数值增长，其他 UI 属性继续更新，恢复后使用最新 VM 状态。

验证：核心／生成器 165、MVVM 52、Godot 客户端 140、Godot 原生 MVVM 16、Unity Play Mode 31 项通过；WebGL IL2CPP 高裁剪构建与浏览器运行 19 项通过。用户文档链接／双语检查和站点构建通过。新增测试覆盖四种绑定模式、同源多控件、来源歧义、嵌套对象替换、配对错误、转换异常身份、双向抑制及节点清理。Godot 退出的既有 ObjectDB 警告仍按 21.4 保留，未标为解决。

用户确认：小改动不需要构建验证，以源码检查为主；不因小的可逆调整追加构建或重复全量验证。2026-10-07 再次明确：不执行完整验证测试，规则写入 AGENTS.md；未解决的运行问题只做必要的最小针对性检查。生成并同步引擎使用的 DLL 属于交付步骤，不能以跳过验证为由保留旧程序集。

Unity 程序集同步（2026-10-07）：用户反馈 Modal 并行动画修改未生效。实际运行项目引用本仓库本地 UPM 包，但加载的 Core DLL 仍为 2026-10-06 版本；核心测试只更新 Debug 输出，Unity 包内的 DLL 未更新。Prepare-Mvvm 现在一次编译后同时复制 Core、MVVM 和 Weaver DLL；Run-UnityDemo 复用该准备流程，不重复编译 Core。修复交付时同步运行程序集，不以源码测试结果代替实际加载版本。

本次只进行程序集交付与版本核对：Core／MVVM 与 Unity 包 DLL 的文件散列一致；刷新后，当前 Unity 加载的 Core MVID 与新 Release 输出一致，转场入口包含并行播放参数，节点扩展接口为 AfterInitializeAsync。未运行 Play Mode、完整测试或动画视觉验收，未修改使用方项目的业务源码与场景。

## 23. 迁移项目 MVVM 缺口补齐（2026-10-06，已确认）

针对 Fruit-platter 迁移报告 F-01～F-06，统一补齐两端属性目标扩展、运行／预览共用解析、命令参数及异步集合工厂。I-01～I-06 属于现有扩展点或项目集成规则，不另建 Addressables、业务导航或状态作用域机制。生命周期通知继续只读，不放宽结构重入保护。外部项目不修改。

属性目标通过程序集 BindingTargetProvider 标记的 IBindingTargetProvider 提供强类型 BindingTargetDefinition。第 46 节的声明式适配自动生成该 Provider，手写 Provider 可用于动态定义。运行时与编辑器共用 BindingTargetRegistry，发现成员不创建绑定、不订阅事件；基类定义适用于派生组件，同成员优先最具体定义，重复／歧义直接报错。双向及 View→VM 要求目标声明通知。Unity 增加 enabled／color／alpha，Godot 增加 Modulate／SelfModulate；其他自定义属性显式注册，不反射调用业务成员。Unity ILPostProcessor 保留提供者和方法，沿用 IL2CPP 强类型调用。

阶段一：MVVM 54 项通过，包含无订阅发现、派生定义优先、通知解绑及不可观察目标拒绝双向。两端 GUI 与预览已迁移注册表；原生编辑器和 IL2CPP 验证在本轮后续集成阶段集中执行，尚未计为通过。

命令配置增加 None／Constant／SourcePath。固定参数 API 保留，CommandBindingOptions 提供动态来源，点击时读取最新值并严格校验类型；序列化常量按命令类型解析，不保存类型字符串。MvvmMember.ParameterType 对外明确命令业务参数；Weaver 既有 Type 已生成业务参数并排除 CancellationToken，无需重复生成。两端 GUI 显示参数类型并检查常量／来源类型，预览不执行命令。阶段二 MVVM 56 项通过。

**历史实现。** 以下集合工厂及 23.1 的逐项等待策略已由[统一列表控件](#4714-统一列表控件)取代。

集合由 CollectionTargetBase 同步维护逻辑槽位、异步创建和释放实例。ICollectionItemFactory 使用 CollectionItemContext.CreateAsync／LoadAsync 创建一个条目，默认从资源取得原生业务脚本，没有脚本时使用 Core 结构节点。Item 默认注入；GUI 父来源→条目来源映射借用父实例，创建时取值，不隐式克隆或跟随父来源替换。自建条目 VM 可在配置回调中通过 CreateViewModel 创建并由节点拥有。映射名称唯一，Item 为保留来源。运行时工厂可选择不同资源；GUI 使用原生工厂组件／节点引用，不保存类型名。预览运行相同工厂并提供 IsPreview，默认只初始化展示用结构节点及属性／集合绑定，不执行业务脚本初始化或命令。

MVVM 内部增加条目初始化回调，在来源创建后、业务初始化前执行。Core AttachAsync 新增可选 initiallyVisible，集合传入 true，让原生脚本与结构条目一致地在准备完成后显示，不直接操作 Core 内部状态。绑定目标如支持 IAsyncDisposable，关闭先解除集合订阅，再等待目标及条目任务；其他同步目标保持 IDisposable。移动保留实例，删除／替换／Reset／关闭立即取消对应槽位，晚到资源只释放。预期的条目取消在清理成功后结束其内部任务；业务失败或取消伴随清理失败仍记录并传播原始异常，不自动重试。Core 的取消日志继续保留。

两端商店迁移到动态商品列表、共享 Player／Shop 来源、点击时读取 Item.Id 的参数命令及异步资源准备。金币影响商品颜色，原有确认、扣款和奖励流程保留。原生列表不再 new 引擎 UINode。项目布局监听 CollectionTarget.Changed，确保异步条目就绪后布局更新。I-01 Addressables 继续实现 IUIResourceLoader；I-02 正常取消日志由注入 IUILog 决定；I-03／I-04 业务状态和导航由项目管理；I-05 生命周期通知保持只读；I-06 资产打包依赖由资源加载器／项目作用域保活，不因模板跨页面引用自动扩展寿命。

命令常量可显式选择 null，仅允许可接收空值的类型；None 只适用于无业务参数命令。新增循环资产容器测试验证 Godot 独立复制的容器在释放时清空并释放，不触及原资产；只记录 Remap 创建的副本，失败时不清空尚未复制的原资产容器。Runtime 与集合目标完成清理后移除任务引用，避免完成任务继续持有条目图。

验证结果：核心／生成器 165、MVVM 61、Godot 客户端 140、原生 MVVM／条目 22 项通过。Unity 31 项既有回归通过，新增异步原生条目专项及资产绑定专项 2 项通过。两端原生编辑器验证自定义强类型成员、预览恢复与原资产不变、命令常量 GUI、来源映射、Prefab／场景保存重开、Undo 与 Prefab Override。WebGL IL2CPP 高裁剪构建并在 Chromium 通过 26 项，涵盖自定义提供者、结构体目标、enabled、动态参数与异步列表移动／Reset。双语文档及链接检查通过。

未解决项如实保留：Godot 完整客户端退出本轮报告 6 个 ObjectDB 实例；新增类型化 Resource 集合的隔离检查退出还报告 ConverterVm.cs 的 1 个 CSharpScript 资源引用。容器清理与原资产完整性断言通过，但退出警告尚未完全定位，不能宣称无残留资源。没有通过 GC、业务异常捕获或降级掩盖。

集合取消回调、布局回调或分离实例失败时仍安排所有条目的清理，并传播原始首个错误；增加取消回调抛错仍释放迟到显示实例的回归。

### 23.1 初始异步集合与窗口显示同步（2026-10-07）

用户指出集合条目创建只被观察、未纳入窗口初始化等待。节点模块的初始化后阶段改为 `Task AfterInitializeAsync(UINode node, CancellationToken token)`，Core 在业务初始化与处理器结束后等待模块准备，再将节点设为 Ready；不保留旧同步回调。MVVM 先应用 GUI 绑定，再等待本节点在 Initializing 期间由 CollectionTargetBase 登记的创建／移除收尾任务。代码绑定、两端内置目标、自定义布局包装和嵌套条目采用同一流程，完成初始条目及布局后才开始窗口入场。

等待不使用 Runtime.WhenIdleAsync，不包含命令、一般 ObserveMvvmTask 或其他节点的任务；显示后的集合变化仍为增量异步更新。取消初始化会退出等待并通过节点清理取消所有条目，底层不响应取消的加载仍等待收尾、释放资源，不显示迟到条目。失败阻止窗口显示，清理后传播原异常。CollectionItemContext 在取得显示对象所有权后、绑定到节点前检查取消，避免已取消条目尝试附加到销毁中的父节点。

验证：MVVM 67 项通过（新增 6 项），覆盖代码／GUI 初始等待、嵌套集合、与无关后台任务隔离、显示后的增量更新、调用取消／容器销毁及初始失败的原始异常与资源释放。核心／生成器 173 项回归通过，双语代码、站内链接与标题锚点检查通过；未启动引擎，两端原生窗口与编辑器预览未新增运行验收。

## 24. 关闭后实例缓存（2026-10-07，已确认）

注册 `NodeCacheMode.KeepAlive` 后，Panel Close、Stack Pop／PopTo、Modal Close／CloseTo 使用统一归还流程；默认 None 仍销毁。替代此前“只用 Hide 表达实例保留、不加 Close 保留策略”的候选建议。LRU、容量预算、通用对象池列为后续计划，不在本轮实现。

- 每个 `UIContext` 通过隐藏的 `CacheRoot` 持有已关闭的实例。提交时从原容器的 `Children`、历史与输入记录移除，同时迁移逻辑与原生子树。缓存期间 `IsCached` 对整个子树有效，保留资源和内嵌内容。另一容器可在同一上下文复用匹配的实例。原容器销毁不影响缓存。
- 初始化与注册配置只执行一次；复用先重新设置参数，再执行入场。LifecycleContext.IsCacheReuse 标识缓存重开，IsFirstEnter 仍表示该实例首次进入。保留整个子树、Tab、内部历史、VM、绑定；缓存不取消 Lifetime 或自动取消命令，业务负责在退出／失活时停止只在显示期运行的任务和动画。
- Dialog 按每次打开创建独立结果会话。关闭取消未回答会话；已接受结果保持有效。等待与延后发布捕获原会话，原关闭记录不会作用于新会话。Modal 遮罩独立释放，缓存窗口不得持有旧遮罩；出入场仍与遮罩并行。
- `ui.ClearCacheAsync<T>()` 按类型清理，`ui.ClearCacheAsync()` 清理整个上下文的缓存。二者均保留打开和隐藏的窗口。上下文最终释放时清空缓存。复用准备失败或取消时释放该实例并传播原始错误。
- 两端 Demo 缓存背包、装备详情和确认框。内容更新迁至每次入场，订阅不重复初始化。LRU、容量预算和通用池不添加预留接口。

验证：核心／生成器 193 项、MVVM 69 项通过，包含延后结果在旧 Dialog 关闭并重开后才发布的确定性测试；Godot 4.7.2 .NET headless 客户端 143 项通过，构建无警告、退出无 ObjectDB／资源持有警告。Unity 6000.3.24f1 后台 Play Mode 的 TabsComparisonSettingsAndTeamRestrictions 通过，涵盖缓存身份、Tab 保留、新详情参数及设置确认；首次无图形执行因测试初始化 Game View 失败，改用后台图形模式后通过。两端消费的 Core／MVVM 程序集已更新。中英文 32 对页面的代码／本地链接／锚点检查通过。本轮未做全量 Unity 测试、IL2CPP 导出或三种分辨率视觉审核，未修改外部 Fruit-platter 业务或场景。

## 25. Modal 显示与遮罩首帧（2026-10-07）

Core 在进入准备完成后同步显示窗口，并在同一调用帧启动窗口与新遮罩动画。Unity Simple／Fade／ScaleFade／Slide 原先在 PlayAsync 首行等待 NextFrameAsync，导致窗口已激活、遮罩已启动，但窗口仍保留默认姿态一帧。现在先同步更新 Canvas 布局，在当前帧写入动画起点，再等待后续帧推进。Godot Simple 和 AnimationPlayer、Unity legacy Animation 和 Timeline 原本就先应用起点再等待，不需加入额外延迟。

同帧指 GameObject／Control 显示与动画起点；框架的交互激活、输入所有者与焦点仍在双方动画完成后提交。自定义动画若自行在起点前等待，不由框架隐式修改。

验证：Unity 6000.3.24f1 原生 Play Mode 的 ModalWindowAndBackdropStartInTheSameFrame 单项通过，同时记录窗口 Playing 帧、原生 activeInHierarchy、窗口／遮罩首帧 alpha 及输入未开放状态；打开与关闭均同帧开始。只做此运行问题所需的单项验证和相关源码／差异检查，不重复完整构建或跨引擎回归。

## 26. Context 默认遮罩（2026-10-07，已确认）

新增同步 UIContext.DefaultBackdropFactory，默认 null；项目统一配置引擎 Backdrops.Dim 的颜色和动画时长，Modal 容器默认继承。ConfigureBackdrop 提供容器覆盖；DisableBackdrop 明确禁用；UseDefaultBackdrop(mode = Shared) 清除覆盖／禁用，恢复继承。两端使用相同核心 API，不增加独立遮罩动画策略系统。

优先级为明确禁用、容器覆盖、Context 默认；无配置则无显示遮罩，既有模态输入策略不变。容器配置只允许在无打开窗口且无操作时修改。每次打开在异步创建窗口前捕获 Factory；全局改变只影响后续新建遮罩，已有 Shared 实例继续使用到最后一层关闭。流程起初没有遮罩、中途首次创建 Shared 时，让仍存在的下层窗口共同持有，防止返回后遮罩无人拥有或最后关闭不释放。创建失败传播原异常，不换用其他 Factory。

两端客户端将默认遮罩统一配置为 .2 秒，移除各容器重复配置；原来的并行动画和首帧契约保持不变。

验证：遮罩专项 41 项通过，包含继承／覆盖／禁用／恢复、Context 隔离、Shared 已存在时改变／清空默认、中途首次创建、PerModal 新配置及原始失败、操作中禁止配置。此次不追加全量回归或两端原生测试；Unity 包内 Core／MVVM DLL 已按交付流程更新，Core 与 Release 输出哈希一致；Godot Demo 编译输出已刷新，0 警告、0 错误。修改页面的中英文代码块一致，相关源码与差异检查通过。

## 27. 容器操作协调重构（2026-10-08，已确认）

游戏里的并行业务入口可能同时打开奖励、等待提示，或关闭多张浮窗。容器不再用 busy 锁把正常并发视为错误：结构操作按容器 FIFO 提交，每个任务等待自身的资源、生命周期、转场和清理；不同容器独立。空队列先结束再发布请求结果，紧接着的操作同帧开始并立即使用既有输入锁。不新增用户队列 API、全局输入机制、后台线程或帧延迟。查询／配置仍同步；容器配置在执行及排队期间禁止修改。

- 重复 Hide／Show、Switch 当前 Tab、PopTo／CloseTo 当前目标、未选中 Tab.Hide 和空栈 Pop 正常完成，无额外通知／动画。连续 Pop 保持逐步返回，不合并；Multiple Push 和多实例 Open 保持独立。已有 Panel Single 带新参数仍报错，防止丢弃业务数据。
- 同一次打开的重复 Close 共享一次执行。首个请求决定动画和执行取消；后续 Token 只取消自己的等待。正常关闭后 Close 成功；准备失败可显式重试，提交／清理失败不转成成功。Modal 仍只允许关闭顶层。
- 内部记录每次打开的身份；带实例目标的请求提交时捕获该身份。旧关闭请求不会关闭缓存重开的实例，旧 Hide／Show／CloseTo 目标失效报错。PopTo 调用时已失效的目标报错，入队后被引擎销毁的原目标按[外部销毁规则](#跨层返回期间的外部销毁)取消返回。不公开结果会话或导航对象；重开后才触发的旧业务回调由项目负责。
- 排队取消立即结束等待，不执行请求；进行中取消等待恢复／清理。请求关联容器及祖先 Lifetime；父级／Context 销毁取消并等待队列，再释放子树。ShowDialog 等待答案不占队列；MVVM 命令中关闭自身保持支持。
- 普通操作失败只结束该请求，后续请求按执行时状态校验。恢复显示、输入锁或绘制顺序失败时保留原异常并停止队列后续操作，直到显式销毁；不自动恢复、重置或保底跳过。
- 同步生命周期通知保持只读；活动生命周期不能请求自身操作容器或祖先，允许初始化并等待子容器。每个请求保存提交方 ExecutionContext，在原 UI 线程执行时恢复，保留 MVVM 命令自关闭身份等 AsyncLocal 状态；不从队列首项继承后续请求的上下文。操作上下文结束后失活，避免延后回调被误判。内部请求依赖检查发现跨容器循环等待时直接报错；不声称解决项目任意锁或任务的死锁。不用未观察任务绕开生命周期等待约定。

两端 Demo 离开装备对比时调用 `CloseAllAsync()`，由 Panel 一次清空对比层。测试覆盖 FIFO、失败后续、独立容器、取消、重复关闭、缓存旧目标、幂等边界、子容器初始化、失活上下文、循环依赖、销毁等待与恢复失败。验证：核心／生成器 213、MVVM 70、Godot 客户端 headless 145 项通过；Unity QueuedNativeWindows 原生 Play Mode 单项通过，确认多实例排队打开、重复关闭及全部清理。文档 74 页／32 双语对应检查通过。两端实际引用的 Core DLL 已同步，Unity 包与 Release、Godot 输出与 Debug 文件散列分别一致。本轮未执行完整 Unity 原生套件、WebGL／IL2CPP 导出或整站浏览器验收。

## 28. 发布名称（2026-10-08，已确认）

正式名称为 Common Game UI Framework，简称及 GitHub 仓库名为 CommonGameUI。根 README、双语文档首页和站点标题使用发布名称。本次发布基于当前已提交的实现；现有源码程序集及 API 命名空间仍为 UIFramework，安装示例以实际源码为准。

发布许可（2026-10-08，已确认）：框架源码采用 MIT License，根目录 LICENSE 使用 GitHub 标准 MIT 文本，版权署名为发布账号 Zzz-x1。第三方 Demo 素材仍遵循各自原有许可和署名记录，不改为项目代码许可。

## 29. 可选容器挂载（2026-10-09，已确认）

两端 CreateContainerAsync<T>(name, mount = null, token = default) 允许省略挂载。省略时查找最近逻辑祖先的显示对象，创建铺满父区域的专属空挂载；结构 Root 使用 UIHost.RootMount。Unity UI.Create 使用 Canvas；Godot UI.Create 使用 Control owner，非 Control owner 可显式提供 rootMount。没有可用挂载直接报错，不猜测场景根。自动挂载由容器释放；显式挂载保持借用，不随容器销毁。不新增默认项目节点、Canvas 或绘制层级策略。入门示例使用自动挂载，客户端已有分区与层序继续显式挂载。

验证：Godot 入门 headless 13 项检查、Unity AutomaticContainerMounts 单项 Play Mode 通过，覆盖 Root 自动挂载、跨结构节点查找、铺满布局及自有／借用挂载释放。Godot Demo 重新生成成功，0 警告、0 错误；Unity 适配源代码由原生测试重新编译。中英文教程代码和链接检查通过。未运行全量回归或完整客户端验收。

## 30. Unity 全局 VM Provider 与目录（2026-10-09，已确认）

Unity MvvmBindings 移除窗口级 ViewModels 列表及 Creation 配置。新增 GlobalViewModelCatalog SO 维护 SO VM 引用，保存到 Resources/UIFramework/Mvvm 目录；Unity 默认 GlobalViewModelProvider 读取所有目录，由适配器在 Context 初始化时自动注册。登记定义不创建实例；首次使用时克隆原资产，同一 Context 默认共享，不同 Context 独立，Context 清理释放克隆。目录和原资产只提供引用及初始值，不参与业务写入。显式 ShareMvvm 仍代表项目主动共用 Runtime，不改变默认隔离。

Core MVVM 提供 IGlobalViewModelProvider（ViewModels、Assets）与 GlobalViewModelProviderAttribute；框架初始化自动注册程序集标记的项目 Provider 和适配器默认 Provider。Provider 不持有运行时实例，重复定义或不合法 VM 直接报错。自定义 Provider 无参构造入口需按引擎裁剪规则保留。用户无需手动初始化或释放 Runtime。

Unity 每行 ViewBindingData 仅保存 Source 字符串，不保存 IsGlobal 或 VM 资产／类型引用。Provider 提供名称→资产定义字典，默认 Unity Provider 以资产名为键；名称区分大小写，禁止空名及点号，同名登记直接报错。来源路径为名称与成员（Player.Gold），按第 32 节统一解析。原生资产引用只保留在目录。GUI 浏览目录及成员，拖放只保存来源路径；改名需更新路径，不按旧名称或资产身份保底。Item 和业务本地来源通过 SetViewModel 注入，不查询全局目录。目标控件继续保存组件引用。全局预览从目录取得资产并独立克隆；本地来源无样本时明确显示缺少预览来源，绑定行不再存预览资产。Undo、Prefab Override 和 UI Toolkit 工作流保留。

本轮仅迁移 Unity 来源 GUI；Godot 保留既有 Resource 来源配置。两端共享的 Runtime 接口和程序集同步更新。无旧 Unity 来源类型或兼容读取层。

验证：核心 GlobalProviders 专项 1 项、Unity 原生 MVVM 2 项及默认目录自动注册 1 项通过，包含同 Context 共享、不同 Context 隔离、模板不变、窗口关闭保留、Context 释放和集合注入。Unity 编辑器实际执行 Undo、Prefab Override、局部／全局资产预览及恢复检查通过。中英文教程／代码／链接检查通过；Unity 包内 MVVM DLL 与 Release 输出 SHA256 一致，Godot Demo 已重新生成，0 警告、0 错误。未运行全量回归、Godot 原生 GUI 或 WebGL／IL2CPP 导出。

## 31. 错误与异常日志分离（2026-10-09，已确认）

IUILog 提供同步 Error(string message) 与 Exception(Exception exception, string context)。Error 记录普通错误文本；框架报告失败时调用 Exception 传递原始异常，保持上下文、去重、附加清理失败及原始异常传播。Unity Error 使用 Debug.LogError，Exception 先记录操作上下文，再使用 Debug.LogException(exception)，不把异常转成普通错误字符串或包装新异常。Godot 与控制台同步实现两种入口，项目日志实现、测试与中英文接口说明同步迁移，不保留旧 Error(Exception, context) 重载。

交付检查：Core／MVVM 生成成功，Unity 实际引用 DLL 已同步且 Core SHA256 与 Release 一致；Godot Demo 重新生成成功，0 警告、0 错误；Unity 批处理编译无 C# 错误。只进行接口迁移、调用点与差异检查及必要程序集交付，不执行全量测试。

错误信息修订（2026-10-09）：全局 VM 未注册异常必须包含资产的原生文本身份（Unity 为资产名及类型）、完整 VM 类型，以及初始化请求的节点名、业务类型和来源别名；直接查询标明 direct lookup。空引用、重复注册与非法资产标明具体 Provider 或资产。仍在原失败位置创建对应异常，不包装、吞掉或默认补注册。

修订检查：缺失全局 VM 信息专项测试通过，确认异常包含 VM 类型、MainMenu 节点及 Player 来源；Unity 本地包 MVVM DLL 与 Release 输出已同步，Godot Demo 已重新生成。未跑全量回归，未修改 Fruit-platter 业务配置。


名称解析修订（2026-10-09）：移除 Unity 绑定行 VM 引用，统一 Provider 字符串查找。此规则替代第 31 节旧资产身份查找描述；缺失名称异常包含确切名称、节点、业务类型及来源，非法／重复目录项包含资产或 Provider。无需用户管理 Runtime。两端共享接口同步迁移，Godot 既有来源配置保持不变。

修订检查：名称解析／Context 隔离及缺失名称信息 2 项核心专项通过，Unity 原生资产绑定与清理 1 项通过（绑定行不含 VM 引用）。Unity 批处理编译无 C# 错误；实际引用 MVVM DLL 与 Release SHA256 一致，Godot Demo 已重新生成。修改页中英文代码一致。未执行全量回归、编辑器交互／预览验收、Godot 原生测试或 IL2CPP 导出。


## 32. VM 来源自动解析（2026-10-10，已确认）

ShopContent 初始化直接获取 Shop，却因没有绑定行预先登记来源而失败。代码 GetViewModel、属性／命令／集合路径和 GUI 配置现共用解析：先使用当前节点显式创建／注入的本地来源，没有时按名称取得 Provider 的 Context 共享实例。查询全局实例不写入本地来源表，不转移所有权；后续 SetViewModel 可提供同名本地实例，既有绑定解除全局订阅并改为跟踪本地实例。已有本地实例类型错误直接报错，不查全局替代。Item 为集合／业务注入来源，缺失时直接报错，不自动从 Provider 取得。

移除 Unity ViewBindingData 和共享 ViewModelSource 的 IsGlobal，不保留旧开关或转发。Unity GUI 只配置来源路径，Provider 选择器只帮助填写名称；预览从目录查找模板并独立克隆，缺少本地样本仍明确提示。Godot 保留 Resource 来源的三种创建配置，未显式提供来源时同样支持注册 Provider 的名称解析。业务 Prepare、服务注入及模块初始化由项目执行，框架不隐式调用业务方法。缺失来源异常含节点、业务类型、名称和请求类型。类型错误保持原异常类型并说明实际类型。

验收：5 项核心专项、Unity 原生资产绑定与清理 1 项通过；共享 Provider 实例不会因节点关闭释放，本地替换可更新已有订阅。两端实际使用的程序集已刷新，Unity MVVM DLL 与 Release SHA256 一致；Godot Demo 生成成功，0 警告、0 错误。修改页中英文代码块一致。未执行全量回归、编辑器交互／预览验收、Godot 原生测试或 IL2CPP 导出。未修改 Fruit-platter；其业务源码对旧 ViewModelSource.IsGlobal 的判断须迁移为显式业务模块初始化。


## 33. Unity DLL 调试交付（2026-10-10，已确认）

不新增源码包即可调试现有包：Prepare-Mvvm.ps1 增加 Configuration（Debug／Release，默认 Release），生成并同时复制 Core、MVVM 和 Weaver 的 DLL 与匹配 portable PDB。Debug 沿用 SDK 非优化编译；源码与符号保持同次编译对应。Run-UnityDemo.ps1 转发配置，避免调试准备后再次生成 Release。原有安装目录、API 和默认 Release 流程不变；PDB 和 DLL 均为忽略的生成产物，不纳入 Git。中英文 Unity 适配文档提供 VS 附加调试、源码匹配及修改后重新生成的步骤。

交付核验：Debug 构建成功，0 警告、0 错误。三组 DLL／PDB 与 Debug 输出文件散列一致，程序集 DebuggableAttribute 均确认 DisableOptimizations。只进行交付、脚本／双语示例和差异检查，未运行完整回归或实际 VS 附加断点验证，未切换用户窗口。


## 34. Unity SO 初始化接口阶段（已由第 35 节替代）

此前 IViewModelInitialize 实现完成了自动回调与预览隔离的 2 项核心、1 项 Unity 专项验证。用户后续明确 SO 只用于全局共享，因此删除这一接口，改用第 35 节的 GlobalViewModel 基类；本节仅保留实施历史，不作为当前 API 契约。

## 35. Unity 全局 SO ViewModel（2026-10-10，已确认）

Unity SO VM 统一继承 UIFramework.Mvvm.Unity.GlobalViewModel。提供 protected 同步 OnInitialize 和 ValueTask OnDisposeAsync，框架调用内部入口，用户不管理初始化或释放。首次按 Provider 名称查询／绑定时创建 Context 共享克隆，完成初始数据和嵌套引用准备后初始化；成功后返回。关闭、隐藏、缓存不重建或销毁共享 VM；Context 最终释放等待回调再销毁原生对象。不同 Context 默认隔离；ShareMvvm 沿用共享 Runtime 的既有所有权。原资产与编辑器预览不执行业务回调，预览仍销毁临时原生实例。初始化失败保留原异常并清理部分初始化实例，不作为可用实例发布。

普通 C# VM 用于独立窗口、购买流程与列表条目；不要求引擎基类。Unity 拒绝独立 SO 创建、SO 工厂结果、未登记模板的直接共享获取及原资产／外部 SO／其他 Runtime 实例的借用；SetViewModel 可借用当前 Runtime 持有的共享克隆，包括集合来源映射。目录为 List<GlobalViewModel>，编辑器仅发现该基类资产。移除 Unity 资产直接共享扩展和 IViewModelInitialize，不保留兼容入口。

Cecil 自动识别 GlobalViewModel 业务派生链，不要求额外 ViewModel 属性；框架原生基类自身不织入，普通 C# VM 的显式属性标记保持原工作流。Core 通过可选 IViewModelAssetLifecycle／IViewModelAssetPolicy 接入，不依赖 Unity。Godot 的 Resource 来源创建方式本轮不变。Unity Demo 玩家 VM 的业务事件订阅与释放改在基类回调中完成；独立 VM 继续为 C# 对象。

本轮仅框架、Demo、测试及用户文档，不迁移 Fruit-platter；该项目现有独立 SO 用法需单独迁移，不增加兼容放行。

Unity 依赖映射修订：直接遍历 Unity 已复制实例的序列化字段，不依赖 VM 属性可写性，也不反射调用业务 getter／setter。覆盖私有字段、只读属性背后的引用、数组／列表及 SerializeReference 对象图；资源对象继续共享，原始模板不写入。初始化准备中的实例不能通过查询或借用提前发布。

验收：核心 Runtime／Weaver／集合相关 51 项通过；Unity MVVM 4 项原生测试通过，补验共享 Runtime、异步清理、部分初始化失败、预览隔离、私有序列化只读引用与循环图的专项通过。客户端购买→装备→培养→任务→重启单项原生回归通过，玩家全局 VM 自动订阅及最终解除订阅正常。编辑器实际验证 Undo、Prefab Override、预览与恢复通过。Unity 与 Godot 编译生成成功，Debug DLL／PDB 已刷新并核对 Unity MVVM DLL 与输出 SHA256 一致。中英文修改页代码一致，源码／差异检查通过。未执行全量框架或引擎测试、Godot 原生运行、WebGL／IL2CPP 导出，也未修改 Fruit-platter。

## 36. 首个公开 Beta（2026-10-10）

用户授权提交本地变更、推送远端并发布首个 Beta。版本为 v0.1.0-beta.1，Unity 两个包与 .NET 程序集版本同步；发布当前分支和标签，不合并 main、不覆盖历史。GitHub Release 标记 prerelease，附带从提交代码生成的 Unity Debug 安装包及匹配 PDB；源码由标签提供。发布说明记录已有验收与本轮未运行项，不宣称完成全平台验证。

本地改动纳入发布：Modal CloseCurrentAsync 及双语用法、Backdrop 继承挂载层、Godot 场景／主题／UID 与 Unity 符号 meta。Timeline 播放中断的静默返回恢复为明确异常，遵守原错误契约。本轮逐级返回专项 1 项通过，Debug 程序集生成成功并复制至引擎包；源码／差异检查通过。未执行全量测试或原生平台导出。LRU、容量预算与对象池仍是后续候选。

错误边界修订：用户明确非程序错误的正常控制不随意抛异常。Unity Timeline 主动 Stop／Pause 视为转场提前结束，执行既有 Restore，不强制播放到结尾；取消 Token 保留取消语义。播放资产被替换、运行中播放图无效仍是配置／状态错误，明确报错。此规则替代上述将所有播放中断视为异常的描述。


## 37. 容器统一实例唯一性（2026-10-13，已确认）

BattlePass 等弹窗从多个入口重复打开，以及大厅再次进入历史中的背包，都需要容器内唯一实例。WindowInstanceMode 对 Panel、Stack、Modal 均生效，默认 Single；本节替代旧的仅 Panel 去重、Stack／Modal 无条件新建规则。唯一身份为同一容器中的注册类型，不是原生类型、参数值、资源路径或 Context 全局身份。Multiple 保留每次创建独立历史项／弹窗的能力。

Panel 恢复隐藏的已有实例；Stack 当前实例直接返回，历史项按 PopTo 流程关闭上层并返回原实例；Modal 顶层直接返回，下层按 CloseTo 流程关闭上层并恢复原实例、输入与焦点。返回流程沿用原有转场、失败／取消、缓存及清理，不在同一历史中重复插入节点，不额外嵌套提交容器操作。已打开 Single 再传创建参数仍明确报错，更新内容通过业务方法。已关闭缓存仍按原 Acquire 更新参数并重开，与实例去重独立。

ShowDialog 重复打开 Single 时接入当前结果会话，不重建等待结果；重复关闭沿用现有协调。某个调用的取消清理会关闭共享会话，要求互不影响的确认流程使用 Multiple。真正首次打开或缓存重开才创建新会话。

Godot ClientModalView 承载不同参数的菜单内容，显式 Multiple，避免混淆类型唯一性与业务键。两端 Demo 的保留实例用例补充背包当前／历史返回与设置弹窗去重；中英文 Stack、Modal、API 及 Samples 指南同步解释注册策略、参数与关闭缓存区别。

验证：8 项新增 Single 用例通过，覆盖首次加载期间的排队去重、注册类型而非派生类型、顶层／历史复用、参数拒绝、容器隔离、Multiple 与共享 Dialog 结果；相关容器／缓存／转场／身份测试共 187 项通过。Unity Debug DLL／PDB 已重新生成并复制，Core DLL 与输出 SHA256 一致；Godot Demo 编译生成成功，0 警告、0 错误。修改页中英文代码及差异检查通过。两端原生 Demo 新增用例尚未执行，不运行全量原生测试、站点构建或平台导出。本轮自动本地提交，不推送或覆盖已发布 Beta。


## 38. 等待本次窗口关闭（2026-10-13，已确认）

游戏流程打开普通页面 A，等待玩家关闭后继续后续代码，不应为了等待而改成结果 Dialog。Core 提供 UINodeExtensions.WaitForCloseAsync(this IUINode node, CancellationToken cancellationToken = default)，两端通过 using UIFramework 直接调用，不增加引擎专属 API 或要求继承 Dialog。

等待在调用时捕获 Panel／Stack／Modal 的当前打开会话，不占容器操作队列、不提交关闭。完成时包含退出动画、通知、窗口及子树清理、缓存归还和该关闭操作的资源／遮罩清理。Hide、覆盖和失活不结束会话；关闭进 KeepAlive 会完成。Single 重复打开共享原会话，缓存重开创建新会话，旧等待不追随新打开。关闭前调用捕获当前会话，关闭后但尚未重开调用取得已结束会话的原结果。

取消仅终止这次等待，不关闭页面或影响其他等待。关闭准备失败仍保留打开状态和等待，可明确重试；关闭提交后的失败／取消原样传播给等待者。直接销毁或父级／Context 销毁在该节点清理结束后完成等待，缓存最终释放不改写之前关闭的结果。无打开会话的结构节点不能等待；相关活动生命周期内等待自身关闭会形成循环依赖，直接报错，不用延迟或未观察任务绕开。

PresentationSession 统一记录结束任务与关闭信号，容器提交关闭时指向所属操作任务；未正常关闭而直接销毁时指向节点销毁任务。已结束会话不覆盖任务，保持缓存和旧等待身份。结果 Dialog 保持原有结果与取消语义，不由这个纯关闭等待代替。

验证：新增关闭等待 12 项及相关缓存／容器返回／操作队列／生命周期共 83 项通过，覆盖退出动画、销毁等待、隐藏与历史覆盖、缓存会话、取消等待／清理中取消、直接及父级销毁、关闭准备失败和清理异常身份。Unity Debug DLL／PDB 已生成并复制，Core DLL 与输出散列一致；Godot Demo 编译生成成功，0 警告、0 错误。中英文修改页 C# 示例和源码差异检查通过。两端 Demo 用例已补充等待关闭，未运行原生 Demo、全量回归、站点构建或平台导出。本轮本地提交，不推送。

## 39. MVVM 活动命令追踪（2026-11-23）

长期存活或缓存页面不保存全部成功命令历史。BindingScope 与 Runtime 在帧观察、空闲等待结束及下一次命令启动时移除已完成命令；Scope 同时清除成功观察任务。失败和取消任务独立保留供原有异常观察与最终清理传播，不因移除活动记录丢失异常。自关闭命令仍等待其完成后释放 VM，不引入事务系统或用户误用兜底。

验证：RuntimeTests 32 项通过，新增长期存活节点执行 100 次命令及任务后无历史记录积累检查；既有自关闭、外部取消、缓存和失败传播测试通过。Unity Debug DLL/PDB 与 Godot 实际输出同步；未运行两端原生 Demo 或全量回归。仅内部追踪实现变化，无公共 API 或 Demo 操作变化。

## 40. MVVM 绑定静态注册（2026-11-24）

创建商店列表时，同类型控件只解析一次成员定义，每行分别持有控件、订阅与解绑操作。目标注册表按控件类型与成员名缓存，新增定义会清空解析缓存。按名称索引的转换器在注册时检查重名，异常列出两个来源。全局 Provider 只登记工厂，每个 Context 建立自己的 Provider。三条运行时路径均取消程序集扫描和反射构造。

Cecil 为带 Provider 标记或转换函数的程序集生成直接注册入口。Unity 在编辑器加载和游戏启动时调用，并让裁剪器处理只有注册入口的程序集。Godot／.NET 在模块初始化中直接调用复制到输出的已织入依赖库入口。重复织入和重复启动不会重复登记。内置控件的属性 Provider 从第 46 节的适配声明生成，沿用同一注册入口。

Godot／.NET 的织入目标使用 MSBuild 返回的本次工具产物路径。重定向输出目录时不能读取默认目录中的旧 Weaver。常规 MVVM 回归使用独立的 `--artifacts-path` 验证此路径。

现有业务绑定、控件引用和字符串路径沿用原配置。普通 VM 默认构造、Unity SO 序列化字段重映射和编辑器 VM 成员浏览沿用现有实现。

验证：89 项 MVVM 测试通过，包括未被业务代码直接引用的类库、定义缓存失效、条目独立解绑及重复织入。Godot headless 绑定与编辑器预览、Unity 编辑器预览和禁用 Domain Reload 的连续两次 Play Mode 通过。Unity WebGL IL2CPP 高裁剪样例在浏览器通过 26 项检查，其中自定义转换器位于独立 asmdef。Unity 两个本地包中的三组 Debug DLL／PDB 已与编译输出逐一核对。完整 Godot Demo 自测在返回转场断言失败，修改前提交 258c316 同样复现。

## 41. 页面恢复、绑定更新与异步错误（2026-11-25）

| 游戏流程 | 框架行为 |
| --- | --- |
| 隐藏带有确认弹窗的商店，或切换到另一页 | 父级可见性提交时重新确定模态输入归属。隐藏子树保留弹窗历史并释放输入。返回时优先保留当前可见弹窗的输入和焦点，待其关闭后，已恢复可见的弹窗可以接手。取消隐藏操作保留原来的归属。 |
| 详情页绑定的场景对象销毁 | 栈移除该页。若它是栈顶，立即恢复上一页实例、可见性与激活状态。强制恢复直接通知状态变化，跳过准备、返回动画和进入通知。释放整个父级时直接清理历史。 |
| 背包中更换选中的装备 | 以具名来源过滤绑定刷新。嵌套 VM 被替换时重连变动的路径。集合仍是同一实例时保留已加载和正在加载的条目，更换集合或收到 Reset 时重建。 |
| 商店批量创建商品行 | 普通挂载及销毁仅检查相应子树的可见性和激活变化。模态输入归属变化时检查整个 Context。每行就绪只放置该行，移动只调整被移动行，清空非空集合只通知一次布局刷新。 |
| 多项异步准备或清理同时失败 | 等待所有任务完成后传播原始异常。可从 `UIFailure.GetSecondaryExceptions` 读取其余失败，同一异常对象只记录一次。 |
| 使用生成方法打开需要商品参数的确认弹窗 | 生成的 `Show…Async` 接收 `IParameterizedNode<TArgs>` 声明的参数并传给该次弹窗，返回类型沿用 `IDialogNode<TResult>`。 |

验证通过：Core 与生成器相关测试 162 项、MVVM 测试 99 项、Unity Play Mode 专项 5 项、Godot headless 生命周期专项 17 项。Unity 验证了隐藏父窗口后大厅按钮的交互与焦点，以及重开时的遮罩恢复。Godot 验证了释放详情绑定节点后返回原背包，保留材料分类和条目实例。

在同一 .NET Release 空节点挂载用例中，连续挂载 512 个节点的托管分配从 31.49 MiB 降至 0.50 MiB。100 行集合用例中，创建调用 100 次原生定位接口，移动一行再调用一次，清空不产生定位调用。这些数据只覆盖框架操作，未测量引擎渲染帧耗时。

已按 SHA256 核对 Unity 包内 Core、MVVM、Weaver 和 Godot Demo 输出内 Core、MVVM 的 Debug DLL 与 PDB。本轮未执行全平台导出或完整客户端自测。

## 42. 容器状态、页面焦点与 MVVM 绑定

**2026-11-25 · 已确认并实施 A–D。** 本节记录四项实际契约和验收结果。42.7 的触屏交互返回（E）仍是候选设计。

### 42.1 用户工作流与模块边界

玩家在背包选中装备，打开详情，确认出售，再回到原分类。框架负责历史、实例、输入、焦点和资源；项目负责能否出售、扣除物品以及售出后显示什么。业务代码继续使用各容器已有的方法。

```csharp
// 背包中的装备按钮。
Task OpenDetailsAsync(int equipmentId) => pages.PushAsync<ItemDetailsView>(equipmentId);

// 详情页的出售按钮。
async Task SellAsync(int equipmentId)
{
    if (!await dialogs.ShowDialogAsync<ConfirmSaleView, bool>(equipmentId)) return;
    await inventory.SellAsync(equipmentId);
    await pages.PopAsync();
}
```

示例由项目外壳协调出售和主动返回，出售期间不会接受另一个详情跳转。可独立卸载的场景还需结束所属页面流程；出售成功与否由业务层记录。

| 模块 | 单一职责 | 对外变化 |
| --- | --- | --- |
| Core 容器 | 管理每次打开的身份、稳定记录、转场、输入归属和关闭结果 | 常用窗口 API 原样使用 |
| Unity / Godot 适配 | 捕获和校验原生焦点、应用视觉状态 | 两端原生节点都能配置首选焦点 |
| 可选 MVVM | 按键更新 VM 集合，解析和执行属性、命令、列表绑定 | 增加一个集合扩展；现有绑定及资产继续使用 |
| 待定触屏扩展 E | 用手势预览并决定一次出栈 | 候选 Stack 功能，尚未交付 |

### 42.2 容器的稳定记录与打开身份

节点负责实例生命周期。一次打开单独记录所属容器、节点和关闭任务。历史、排队请求、关闭等待、弹窗结果均引用这一次打开。缓存槽只拥有已关闭的实例。

| 容器 | 稳定记录 | 从记录得到的结果 |
| --- | --- | --- |
| Panel | 已打开的条目及各自显示标记 | 可同时显示多个窗口。Hide/Show 保留条目 |
| Stack | 有序打开条目 | 稳定时仅栈顶显示；PopTo 直接恢复目标 |
| Modal | 有序弹窗条目、每次打开前的焦点、结果及遮罩归属 | 同容器下层保留显示，顶层接收模态输入；共享遮罩可跨条目使用 |
| Tab | 按名称绑定的内嵌实例及可空的当前项 | 切换只改变当前项；Hide 清空选择 |

`Single` 命中沿用当前打开身份和参数规则。`Multiple` 每次打开建立新条目。`KeepAlive` 关闭结束旧会话；再次打开同一个节点时创建新会话，重新应用参数。覆盖、隐藏和切 Tab 均不结束会话。项目继续自行定义层级和跨页面业务流程。

`WaitForCloseAsync()` 在调用时捕获会话，直到此次关闭的动画、通知和资源收尾结束。需要等待 A，即在 A 打开时取得该任务。`node.CloseAsync()` 针对调用时的打开；已提交的关闭请求捕获相应条目。注册式窗口返回节点本身。如果业务在缓存重开后才发起旧回调，应在项目端取消旧工作或校验业务身份。

### 42.3 一次变更如何完成

沿用每个容器自己的 FIFO。容器决定增删哪些条目，共用执行逻辑负责四个阶段。只保存受影响的条目、原生顺序及视觉初值，避免为每次点击复制整棵树。

1. **准备。** 解析目标、取得或创建实例、设置参数，等待节点初始化和首批集合条目。根据实际参与的打开条目执行已有退出／进入准备。准备期间查询到的 `Current`、`History`、`InputOwner` 仍属于已提交状态，临时输入锁立即生效。
2. **播放。** 引擎可以同时显示两页。Modal 在同一调用帧应用窗口和新遮罩的动画起点，启动两侧播放，等待双方完成。下层仍需共享遮罩时保留它。`IsVisible` 可以反映转场中的临时显示。
3. **提交。** 在 UI 线程的同一段同步代码内更新历史、稳定显隐和模态归属，应用可交互状态、解析焦点，再发布通知。使先提交的所有状态对首个通知可见。子节点先收到退出状态通知，父节点先收到进入状态通知。批量返回只激活最终目标。
4. **收尾。** 按注册策略缓存或销毁退出实例，释放本次遮罩、资源和会话。等待者取得本次操作的真实结果。出售、发奖等业务动作由业务调用一次，视觉撤回不逆转已经完成的业务操作。

| 事件 | 决定 |
| --- | --- |
| 窗口准备失败或提交前取消 | 撤回临时视觉和顺序，释放本次新建或从缓存取出的实例。原窗口继续工作，调用者收到原失败或取消 |
| 仅转场效果出错 | 记录原异常，其他效果继续。停写并完成必要恢复后，窗口正常提交 |
| 下一页仍在加载，原栈顶先被销毁 | 销毁立即生效。加载后以当前幸存栈顶作为进入来源；转场已开始且参与条目消失时取消该次转场 |
| `PopToAsync` 执行中场景销毁页面 | 跳过已销毁的中间页。源页销毁时按剩余历史重新判断，目标销毁时取消。详见[跨层返回期间的外部销毁](#跨层返回期间的外部销毁) |
| 场景销毁导致栈顶被移除 | 直接显示幸存上一页并通知真实显隐和激活变化。跳过正常返回动画和 Entering/Entered |
| 已提交后通知或清理失败 | 保留已提交历史，完成剩余必要清理，传播首个原始异常；其余见 `UIFailure.GetSecondaryExceptions`。原生显示或输入无法恢复时停止该容器接单 |
| 页面隐藏后又恢复，其间别的弹窗已取得输入 | 保留现有可见弹窗归属；待其关闭再解析可接手的可见弹窗。隐藏弹窗保留记录，停止遮罩拦截 |

同一次关闭请求仍合并。两个 Pop 仍按顺序返回两步。Dialog 被外部关闭时，未回答会话以取消结束；缓存重开不能完成旧结果。生命周期回调沿用现有只读通知和重入规则，队列继续允许不同容器并行。

### 42.4 页面首选焦点

以下记录注册式适配器已有的焦点辅助行为。具体控件的选择、导航与恢复由引擎和项目管理，统一边界见[第 47 节](#引擎与项目管理控件焦点)。

Unity 原生节点基类提供可序列化的 `Selectable` 引用，Godot 原生节点基类提供 `[Export] Control` 引用。Inspector 中直接拖控件即可。基类默认返回该引用；动态页面可覆写同名同步方法。Core 和项目业务均无需通过字符串路径查找焦点。

```csharp
// Unity UINode / DialogNode<TResult>，cancelButton 是该弹窗中的按钮。
protected override Selectable GetPreferredFocus() => cancelButton;

// Godot 的等价覆写。
protected override Control? GetPreferredFocus() => cancelButton;
```

**归属先于选择。** 可见模态的顶层优先。Stack 首次显示时，在没有其他页面有效焦点时接管；推入／返回时，若焦点在离开页内或已经失效，由进入页接管。切 Tab 时，焦点原在内容区域才跟随切换，仍在分类按钮上就保留。普通 Panel、HUD 的显示不自动夺取焦点。显式指定首选控件只决定该页接管后选谁。

**选择顺序。** 从当前页离开前记录原生焦点及所属打开条目。返回优先恢复该条目仍有效的原控件，其次选择页面声明的目标，再按现有引擎顺序选择第一个可用控件。首次打开没有历史候选。缓存重开不继承旧打开的历史焦点。所有候选均须位于接管页面的有效输入范围内、可见、启用且可聚焦；已售出条目或暂时禁用的按钮自然失去候选资格。静态配置引用越过页面范围属于配置错误。没有可用控件时释放离开页面的失效焦点。

Core 保存不透明的原生焦点引用，并由宿主在给定页面内尝试恢复。Unity 使用 EventSystem 与 Selectable，Godot 使用 Viewport 与 Control。解析在输入状态提交后、生命周期通知前执行一次。Demo 的确认框移除 `OnEntered` 中的手工选中。

宿主继续提供 `CaptureFocus()`。新的宿主契约用 `bool ContainsFocus(IUIElement scope, object target)` 判断归属，用 `bool TryFocus(IUIElement? scope, object? target)` 尝试选择明确候选（目标为 null 时选页面内首个可用控件；范围为 null 时只允许在宿主范围内恢复一个已知控件），用 `void ClearFocus()` 清除本宿主焦点。原 Focus/RestoreFocus 调用点迁入同一个决策流程。Core 只在当前焦点仍属于离开范围且没有其他合法目标时清除；宿主须遵守所属 Context／Viewport／EventSystem 范围。自定义引擎适配器随此次接口变更迁移。

### 42.5 按业务键同步列表

工具位于 `UIFramework.Mvvm`，同步更新现有 `ObservableCollection<TRow>`。由 VM 选择唯一键，代码和 GUI 绑定共用的 ListView 通过标准集合通知跟踪变化。

```csharp
public static void ApplySnapshot<TRow, TData, TKey>(
    this ObservableCollection<TRow> rows, IReadOnlyList<TData> snapshot,
    Func<TRow, TKey> rowKey, Func<TData, TKey> dataKey,
    Func<TData, TRow> create, Action<TRow, TData> update)
    where TRow : class where TKey : notnull;

// 示例：两把同型号的剑各有一个装备实例 ID。
Equipment.ApplySnapshot(sortedItems, row => row.InstanceId, item => item.InstanceId,
    item => new EquipmentRowVm(item), (row, item) => row.UpdateFrom(item));
```

- 在第一次修改前采集两侧键，按 `EqualityComparer<TKey>.Default` 分别检查非空、唯一。两个选择器允许数据与行 VM 具有不同类型。
- 移除缺失键；按目标顺序移动已有行、插入新增行。`create` 仅用于新键，创建时填写初值并核对生成行的键；`update` 仅刷新保留行。键保持稳定，回调不得重入修改同一集合。相同顺序和键不会产生结构通知。
- 移动保留 VM、原生行、订阅和正在加载的条目；删除走原有取消和释放流程。模板种类可变化时将 `(InstanceId, LayoutKind)` 作为键。筛除后重新加入建立新行。该工具没有 VM 销毁所有权。
- 快照不发 `Reset`。调用者主动更换集合或发送普通 `Reset` 仍按原契约重建。回调或集合订阅者执行中抛错时传播原异常，保留已经生效的变更。项目在 UI 线程调用。虚拟化与跨窗口对象池不属于此更新流程。

### 42.6 编辑器和运行时共用绑定计划

适配器从 Unity 序列化记录、Godot Resource 取得配置和原生引用，转换为统一的绑定行描述。共享 MVVM 层解析、验证和执行这些描述。Cecil 继续提供直接的属性读写与命令调用。

| 位置 | 保存的内容 | 生命周期 |
| --- | --- | --- |
| 原生资产或场景 | 已有绑定方向、来源字符串、成员、转换器、参数、条目键及原生引用 | 沿用 Prefab／场景的保存方式，支持 Override 与 Undo |
| 可复用的计划 | 属性／命令／集合类型、路径分段、成员与转换定义、参数规则、目标槽位和条目键 | Runtime 内共享；按配置内容、运行类型和注册定义代次区分 |
| 每个绑定实例 | 具体 VM 与控件、列表控件持有的行模板、订阅、暂停状态、命令执行、预览前原值 | 由该节点的绑定作用域持有和释放 |

相同商品行模板的 30 个节点复用解析结果，分别连接自身的原生目标。替换控件引用须读取新实例槽位，即使两个控件类型相同。配置变化时重新生成受影响的描述；注册定义变更使后续解析使用新定义，已连接实例按原绑定工作至解除。不同类型的 Manual Item 和嵌套 VM 在取得实际类型时分别解析受影响的路径段。缓存随 Runtime 释放。代码绑定复用同一解析规则；捕获业务对象的转换委托由该次绑定持有。

编辑器根据已知来源类型展示成员、参数和转换器，保存原生引用与配置。完整校验在预览或运行时连接时执行，使用实际 VM 和控件类型；Manual 来源也在取得实例时校验。预览验证原配置的方向，但只从临时 VM 更新控件；命令不执行、控件不回写。退出预览断开订阅并恢复原控件和列表。连接某一行失败时逆序释放本次已连接的行，报告节点、来源及目标并传播原异常。两端沿用原生引用，运行时不增加程序集扫描、业务成员反射或用户初始化步骤。

### 42.7 候选触屏扩展：手势预览与提交

以下 API 为提案，当前版本尚未提供。应用场景限于已有上一页的 Stack。侧滑识别、阈值、速度与松手判定属于项目。Core 提供一次手势对应的一次出栈。普通 `PopAsync` 保留原来的程序式播放。

```csharp
// StackContainerNode 新入口；以下为目标签名。
bool TryBeginInteractivePop(out InteractivePop? gesture);

// InteractivePop : IAsyncDisposable
bool TrySetProgress(float progress);
Task CommitAsync(CancellationToken cancellationToken = default);
ValueTask DisposeAsync();
```

按下时项目尝试接管；成功则在手势识别器保存 gesture。移动事件调用 `TrySetProgress`，松手确认时等待 `CommitAsync`。取消、页面失焦或手势结束时等待 `DisposeAsync`。空闲手势释放等同取消；已开始提交的手势释放等待同一个提交结束。项目观察终止任务及其异常。

| 阶段 | 行为 |
| --- | --- |
| 接管 | 主线程同步检查栈空闲、两条就绪历史、祖先可交互、模态输入归属、两侧条件配方均支持采样。栈处于当前模态内部可接管；若要离开的页内有优先处理的模态则拒绝。条件不满足返回 false，不排队、不占锁；选择配方出错传播原异常 |
| 预览 | 保留两次打开的身份、视觉初值、绘制顺序及原焦点，占用同一容器操作位置；其他正常请求仍进 FIFO。手势输入由项目手势区域接收，页面控件受现有输入门保护。进度为有限数值 0～1，可从 0.6 回到 0.2。无效数值报参数错误，过期手势更新返回 false |
| 确认 | 冻结当前预览，执行正常返回的退出／进入准备各一次，从当前进度完成视觉，再提交一次历史和焦点并等待清理。重复确认共享同一任务。执行直接使用已占用的位置，不再次调用排队的 `PopAsync` |
| 取消 | 释放未提交的手势立即恢复初值、显隐和顺序并归还操作位置。预览没有触发框架业务进入／退出通知或发布关闭结果。普通播放进度的单调契约保持不变；原生显示对象可能经历临时可见性回调 |
| 外部中断 | 参与页或祖先销毁、新的模态接管输入时，框架主动撤回尚未提交的预览，按幸存条目和当前模态重算显隐及焦点，释放锁。旧手势不能使新窗口返回；之后确认返回已取消任务。提交阶段沿用普通返回的提交边界和失败规则 |

配方显式声明可采样能力：在创建运行对象之前即可判断支持程度；运行对象提供同步绝对位置采样、从当前位置异步播放至终点、恢复初值。两侧任一配方不支持就不接管。首批提供恒等、淡变和平移。既有 Timeline、AnimationPlayer、自定义 Tween 继续走正常播放；含方法、信号、音频或外部副作用的轨道不能因引擎支持 Seek/Evaluate 自动获得资格。本方案不要求编写新的时间轴编辑器。

```csharp
public interface ISampledTransition : IUITransition
{
    ISampledTransitionRun CreateSampled(TransitionContext context);
}

public interface ISampledTransitionRun
{
    void Sample(float progress);
    Task PlayToEndAsync(CancellationToken cancellationToken);
    void Restore();
}
```

每次新建的运行对象只持有这一次的原生初值。`Sample` 用绝对进度写入纯视觉状态，重复采样同一进度产生相同画面。核心为两侧分别创建运行对象，同帧应用各自的零点；确认时并行执行 `PlayToEndAsync`，最后恢复临时修改，再按容器稳定状态显示目标页。部分创建、播放或恢复失败沿用第 42.3 节的清理与异常规则。

### 42.8 实施顺序、迁移与验收

| 交付 | 主要修改 | 通过条件 |
| --- | --- | --- |
| A. 容器 | 先将 Stack 的 Push、PopTo、直接销毁迁入统一提交点，再迁入 Modal、Panel、Tab 的各自记录；复用现有队列、动画及资源加载。先覆盖现有契约测试，再移除重复恢复分支 | 测试轮流打断加载、进场、提交后清理；验证历史／输入／打开会话一致。覆盖 Single/Multiple、缓存连续重开、命令中关闭自身、两类遮罩并行及焦点冲突 |
| B. 焦点 | 复用现有容器提交点和栈顶外部销毁恢复路径；迁移两端及内存测试宿主、Demo 确认框和背包。用原生 Inspector 引用配置候选 | Unity EventSystem、Godot Viewport 直接断言实际焦点。返回背包自动选中原行；已出售选分类；首次确认框可选取消；HUD 不抢焦点。测试本身不得调用选中 API 帮助通过 |
| C. 稳定键集合 | 独立于 A/B；替换 Demo 背包的手写增删移动循环。已有使用标准集合的项目无需迁移 | 100 行反序时零行创建／销毁；同键新数据刷新原行；重复键在修改前报错；待加载行移动后顺序正确、删除后迟到完成只释放；两端商品按钮仍命中当前物品 |
| D. 绑定计划 | 提取两端配置读取与绑定执行的共同部分；迁移一个完整商店模板，再迁入属性、命令、集合及预览的全部入口。既有序列化资产无需转换 | 30 个同型商品行共用已解析规则，分别持有值和订阅；移除一行其余仍可更新。覆盖动态类型替换、转换器、参数、暂停恢复、Undo／Prefab Override、Godot 保存重开、预览先于 Play 和 IL2CPP 裁剪 |
| E. 可交互返回 | 独立选配，依赖 A/B；在两端背包 → 详情接入同一交互协议。项目选择输入方式 | 测试拖至 60%、退至 20% 后取消，焦点和关闭等待保持；确认仅出栈一次。在拖动时销毁详情或打开重连弹窗，验证无残留画面或输入锁。实际触屏体验与无图形契约测试分别验收 |

A–D 已分别实现。自定义引擎宿主需迁移焦点接口；自定义容器通过 `IsPresented` 从自己的稳定记录计算可见性。Unity Prefab、Godot 场景继续使用原有绑定配置。

| 验证 | 本次结果 |
| --- | --- |
| 托管契约 | Core 与生成器 260 项、MVVM 114 项通过。覆盖回滚、打开会话、装载期间外部销毁、缓存跨次打开、快照反序和绑定失败清理 |
| Godot 4.7.2 .NET | headless 客户端 154 项、重启读档 4 项、生命周期 19 项、MVVM 场景 24 项通过。真实 Control 上验证原行返回、禁用行改选分类和确认框默认选中取消 |
| Unity 6000.3.24f1 | D3D11 后台 Play Mode 全部 41 项通过，包括等待弹窗没有按钮时清空原生选中、关闭后恢复，以及商店首次推入与复用历史的动画分支 |
| 绑定编辑器与裁剪 | Unity 预览、Undo、Prefab Override 和重载，Godot 预览、Undo 和场景重开通过。关闭 Domain Reload 后连续两次 Play 通过。WebGL 高裁剪 IL2CPP 产物在浏览器内通过 26 项 |
| 文档与调试符号 | 32 对中英文页面的示例、链接、锚点和 VitePress 构建通过，Core 文档示例 15 项通过。Unity 包 Core／MVVM／Weaver 与 Godot Demo 使用的 Core／MVVM DLL 和 portable PDB 已对齐 Debug 输出 |

30 个同型商品行的托管用例只读取一次 VM 类型描述，移除一行后其余行仍然独立更新。原生编辑器用例分别创建并释放 30 行，本机单次预览打开耗时 Unity 15.71 ms、Godot 8.47 ms。两端都未做与旧版的同条件对照，不能据此判断提速幅度。焦点断言读取真实 EventSystem／Viewport，未做实体手柄验收。

## 43. 游戏 UI 场景覆盖评估

**评估基线：2026-11-25，提交 `0259275`。** 共列 11 类、119 个需求场景。依据当前 Core、可选 MVVM、两端适配器、已有测试和 Demo 静态评估。下表保留该提交当时的结论和统计。实施 A–D 后的变化见第 42 节及 43.13，尤其是返回焦点、按键更新集合及绑定计划。Godot 客户端覆盖的模块多于 Unity；游戏服务、主机／手机适配不能从桌面 Demo 反推。

**结论。** 对菜单型游戏客户端，框架足以承担窗口组织、异步进入与退出、数据绑定和转场。接入项目要设计数据模型、跨层返回及弹窗展示策略。对手柄优先、超长列表、独立多玩家输入和严格加载帧预算的项目，选型前应先验证对应流程。

| 判定 | 数量 | 读法 |
| --- | ---: | --- |
| 直接 | 25 | 当前公共 API 已覆盖该行的交互保证。仍要制作界面资源 |
| 组合 | 60 | 使用现有 API、原生控件和项目代码可以完成；最后一列说明要写什么 |
| 扩展 | 5 | 有接入点，须实现适配器、目标或转场等扩展 |
| 缺口 | 6 | 该行明确要求的默认机制或保证当前缺失；其中部分有项目级替代 |
| 外部 | 16 | 主要能力由游戏、引擎、后端或平台提供；框架可承载其界面 |
| 待验 | 7 | 有接入思路，但缺少该设备、时钟或输入组合的专项证据 |

每行按最影响选型的条件给出一个主判定；数量是本清单的分布，不能换算成“覆盖所有游戏的百分比”。每组附核对入口；“Demo 有”表示仓库中有对应实现，其他组合是依据现有契约的设计判断。本轮未重新运行客户端或做设备、负载测试。

### 43.1 入口、导航与窗口身份

核对依据：[容器 API](../src/UIFramework.Core/Containers.cs) · [单实例测试](../tests/UIFramework.Tests/ContainerSingleTests.cs) · [等待关闭测试](../tests/UIFramework.Tests/WaitForCloseTests.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 大厅 → 背包 → 详情，逐页返回 | 直接 | Stack.Push/Pop 保留原背包实例；PopTo 可直接回大厅。 |
| 多个入口打开同一 BattlePass | 直接 | 同一容器注册 Single；顶层复用，下层按历史返回。已打开时再次传创建参数会报错。 |
| 同型物品详情同时打开，或同一物品只开一份 | 组合 | Multiple 提供多实例；按装备实例 ID 去重、比较卡最多两张由项目管理。 |
| 背包暂时隐藏，再显示原分类 | 直接 | Panel.Hide/Show 保留窗口记录、VM 和控件状态；隐藏不完成关闭等待。 |
| 设置关闭后重开保留滚动和分类 | 直接 | KeepAlive 在原容器按类型保留一个已关闭实例，重开应用本次参数。 |
| 暂停 → 设置 → 画质，每次只显一页 | 组合 | 一个 Modal 外壳内挂 Stack，Esc 先退内部历史，首页再关外壳。单用 Modal 会保留下层可见。 |
| 内嵌页签、折叠活动说明 | 直接 | 父资源内绑定已有节点，用 SwitchAsync(name) 切换，HideAsync 收起；标签无需业务脚本。 |
| 每个主 Tab 有独立历史，比如商店和背包各有详情 | 组合 | 每个内嵌页各挂一个 Stack，项目选择再次点当前 Tab 是否回到首页。 |
| 等普通教程页关闭后解锁下一个步骤 | 直接 | 打开后捕获 WaitForCloseAsync；Hide、覆盖不算关闭，关闭进缓存算。 |
| 从邮件、任务追踪或推送直达某个关卡 | 组合 | 项目解析业务 ID、检查解锁，再调用已有容器 API；需定义返回原入口还是回大厅。 |
| 首次登录弹签到、公告、礼包，按顺序看完 | 组合 | 业务调度器逐项等待关闭或 Dialog 结果。容器 FIFO 只等打开操作完成。 |
| 进程被杀后恢复多级菜单 | 外部 | 保存可重建的页面标识、参数与草稿，由项目重放；活节点、未结束 Dialog 和历史任务不能持久化。 |

### 43.2 启动、档案与跨系统流程

核对依据：[Godot 客户端入口](../Demo/Godot/Scripts/DemoApp.cs) · [客户端数据模型](../Demo/Godot/Scripts/ClientData.cs) · [返回用法](site/manual/input-and-focus.md)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 启动画面 → 本地档案 → 大厅 | 组合 | 项目准备实际依赖后允许进入，Stack 管切换；Demo 有本地登录。账号登录不在示例内。 |
| 服务器选择、实名／家长同意、第三方登录、账号切换 | 外部 | 界面能等待结果，认证 SDK、地区规则、系统回调和凭据存储属于平台／业务。 |
| 新建角色多步向导，回上一步保留外观草稿 | 组合 | Stack 管步骤，局部 VM 保存未提交选择；最终一次创建角色，取消由业务丢弃草稿。 |
| 多存档选择、覆盖／删除确认、云存档冲突 | 组合 | 面板与 Dialog 可承载，存档写入和冲突取舍由项目实现；云同步需外部服务。 |
| 更新下载进度、版本过低强制更新、维护公告 | 组合 | 以 VM 展示来自更新器的真实状态；Preload 句柄不能提供 CDN 字节进度。 |
| 场景加载切屏，出现错误后重试或返回标题 | 组合 | Loading Panel、场景生命周期和异步任务能配合；世界场景加载、重试规则与进度源由引擎和业务决定。 |
| 骨架占位、空背包、超时错误、局部内容渐进显示 | 组合 | 项目定义 Loading/Empty/Error/Ready。要先显示页面再加载推荐区，可在就绪后单独启动可观察任务。 |
| 动态赛事新增页签，赛事过期移除 | 组合 | 能 Bind 已有项或显式挂载、销毁相应节点；当前 Tab 以嵌入资源为主，无配置驱动的动态目录／自动选中规则。 |
| 大厅与独立 Overlay 必须作为一个变更整体提交／撤销 | 缺口 | 单容器有 FIFO、准备与提交边界；跨容器没有原子提交。常规业务用外壳协调，只有明确要求全有或全无时才遇到此限制。 |

### 43.3 弹窗、浮层与多流程并发

核对依据：[模态输入测试](../tests/UIFramework.Tests/ModalOwnershipTests.cs) · [遮罩测试](../tests/UIFramework.Tests/TransitionBackdropTests.cs) · [队列测试](../tests/UIFramework.Tests/OperationQueueTests.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 二次确认、是／否、物品选择 | 直接 | Dialog<TResult> 交付本次结果。点击取消可返回业务值；未回答被外部关闭是任务取消。 |
| 商店详情叠确认框，关闭后回原详情 | 直接 | 同一 Modal 容器可叠加、逐层 Close 或 CloseTo；下层保留显示，但只有上层可交互。 |
| 共享暗幕、逐窗加深、强制阅读不可点暗幕退出 | 直接 | 全局或容器遮罩设置、Shared/PerModal、DismissRequested；窗口与新遮罩同帧起播。 |
| 返回键依次关确认、比较卡、页面，最后询问退出 | 组合 | 项目定义跨层返回优先级，并先检查当前输入层；框架分别提供关闭与返回操作。 |
| 编辑昵称或编队，离开前提示未保存 | 组合 | 项目按钮、快捷键和系统返回汇入同一离开流程，先等确认再关闭。外部场景销毁不能等玩家否决。 |
| 获得物品 Toast、连杀播报、多个提示合并 | 组合 | 非模态 Panel 或原生控件承载；展示时间、合并键、数量、优先级由项目定。 |
| 鼠标悬停提示、右键菜单、长按物品操作 | 组合 | 浮窗可由 Panel 承载；跟随目标、防越界、点击空白关闭与触摸阈值由引擎或项目处理。 |
| 新手引导挖孔，只放行指定按钮 | 组合 | 普通模态可封锁背景；局部穿透、命中区域、目标跟随和“完成教学”判定另做。 |
| 掉线提示覆盖普通弹窗后恢复 | 组合 | 在共享 Modal 容器协调显示，或由外壳管理冲突；每个 Context 同时只有一个模态输入归属。 |
| 两个独立模态域在同一 Context 同时接收输入 | 缺口 | 现有归属为单一所有者；需要独立交互域，单纯新增一个容器无法满足。 |
| 加载中连续点击打开，或连续两次返回 | 组合 | 同容器结构请求 FIFO，Single 可复用；两次 Pop 会退两步。要求一次手势只退一步时由输入端去重。 |
| 多个请求重叠显示 Loading，最后一个结束才关闭 | 组合 | 操作串行化已有；遮罩的业务请求计数由项目持有。打开成功不代表所有请求结束。 |

### 43.4 场景、生命周期、资源与故障

核对依据：[资源指南](site/manual/resources.md) · [栈顶外部销毁测试](../tests/UIFramework.Tests/StackLifetimeReturnTests.cs) · [Godot 生命周期用例](../Demo/Godot/Tests/DemoApp.LifetimeTests.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 退出战斗回大厅，一次清掉暂停菜单、战报和提示 | 组合 | 将战斗 UI 放在绑定场景生命周期的子树；常驻大厅／系统提示放在外面。错误归属的兄弟窗口不会随战斗清掉。 |
| 详情绑定的对象销毁，显示原背包 | 直接 | 外部销毁当前栈顶会恢复幸存上一页；销毁中间页只移除该条历史。 |
| 跨关卡常驻聊天、音乐控制或下载队列 | 组合 | 使用长寿命宿主和项目挂载；场景私有部分单独释放，跨场景服务寿命由项目管理。 |
| 窗口出现前预热资源，多入口共用加载 | 直接 | PreloadAsync 及资源句柄提供共享和独立持有；释放最后一个持有不等于 GPU 当帧归还内存。 |
| 从 Addressables、DLC 或补丁目录取得 UI | 扩展 | 实现 IUIResourceLoader/IUIResource，适配真实句柄、实例化与释放；版本、下载和校验归资源系统。 |
| Godot 首开大活动页要求加载期间主线程可继续绘制 | 缺口 | 默认 loader 在主线程同步 Load；可替换为后台加载适配，再在主线程实例化。现状不能承诺无掉帧。 |
| 退出正在加载的窗口、取消动画或销毁 Context | 直接 | 有令牌、操作收尾与原异常传播；底层工作不支持取消时仍需等它结束并释放。 |
| 短暂切后台、恢复后刷新赛季时间／活动状态 | 组合 | 节点显隐和激活有通知；应用挂起、联网校时及回前台的数据刷新由项目接入平台回调。 |
| 缓存中旧详情的下载晚到，不能覆盖新物品 | 组合 | KeepAlive 的节点 Lifetime 跨重开；业务须按请求或物品身份取消／校验，关闭等待只能标识捕获时的会话。 |
| 低内存时按预算自动淘汰多个缓存窗口 | 缺口 | 可显式 ClearCacheAsync；现有策略由上下文按类型管理，无 LRU、预算或通用窗口池。 |
| 网络失败后保留页面，展示错误与“重试” | 组合 | 异常可观察，取消可区分。错误面板、退避、重试与是否允许离线由项目定义。 |

### 43.5 背包、商店与数据密集型列表

核对依据：[集合测试](../tests/UIFramework.Mvvm.Tests/ListViewTests.cs) · [背包 VM](../Demo/Godot/Scripts/ClientInventoryVm.cs) · [客户端存档和规则](../Demo/Godot/Scripts/ClientData.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 装备分类、品质筛选、按战力排序、收藏 | 组合 | Tab 和集合绑定负责显示；筛选排序由 VM 计算。Godot 背包已有同类流程。 |
| 列表追加、删除、替换和移动单行 | 直接 | 按稳定键核对可见区和缓冲区，复用仍在范围内的行。 |
| 服务器返回完整背包快照，选中行和焦点要保留 | 组合 | 用 ApplySnapshot 按键更新集合。由项目按实例 ID 记录选中项和焦点。 |
| 普通商品、限时礼包和未解锁行使用不同资源 | 组合 | 行内根据数据切换内容。需要特殊布局时实现 IListViewport。 |
| 首次开商店，不能先出现空列表再突然补齐 | 直接 | 入场播放前等待可见行完成准备。业务另行加载的图标需自行管理。 |
| 排行榜数万行、聊天历史无限滚动 | 扩展 | 默认复用可见区和缓冲区的等尺寸行。分页、反向加载锚点和变高行测量由项目处理。 |
| 双装备对比、更换、卸下和培养联动属性 | 组合 | 多实例浮窗和绑定承载；装备槽、属性公式、成本及提交属于业务。Demo 有装备和培养。 |
| 格子背包拖拽、堆叠拆分、跨容器转移 | 组合 | 操作弹窗和数据显示可复用；拖动命中、占格、冲突预览、转移原子性需项目实现。 |
| 商店改数量、费用联动、余额不足禁用、确认后弹奖励 | 组合 | 双向绑定、CanExecute、Dialog 和演出可组合；余额计算、扣款与入库属于业务。 |
| 列表行按钮点击时取得最新商品 ID | 直接 | 命令支持固定参数和动态来源路径；同一 VM 上同一执行中命令可联动禁用，逐商品并发需设计 VM 身份。 |
| 真实支付、取消支付、恢复购买、防止重复发货 | 外部 | 框架只承载确认和结果界面；平台回执、服务端验单、幂等键与补发须由交易系统保证。 |
| 抽卡十连、批量开箱、跳过动画后仍能查看结果 | 组合 | 先提交并保存抽取结果，再呈现卡片和汇总；概率、保底和跳过业务流程归项目。 |
| 合成配方、升阶预览、材料不足跳转获取途径 | 组合 | MVVM 可显示材料差额和确认结果；配方依赖、来源路径和跳转后的返回位置由项目定义。 |

### 43.6 成长、内容、社交与多人服务

核对依据：[游戏 Demo 覆盖范围](site/samples/index.md) · [Godot 业务验收用例](../Demo/Godot/Tests/DemoApp.Tests.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 角色档案、装备页和看板角色切换 | 组合 | Stack/Tab 和共享 VM 足以承载；模型预览、换装和灯光属于引擎。 |
| 编队换位、角色选择、职业限制、禁止重复 | 组合 | 选择弹窗或内嵌列表可复用；合法性和保存由队伍模型控制。Demo 有四槽编队。 |
| 任务追踪、成就红点、单项／一键领奖 | 组合 | 属性与命令可绑定；完成条件、去重、红点聚合和批量规则由业务维护。 |
| 剧情章节、难度选择、出战前确认 | 组合 | 页面历史与确认流程已具备；解锁和消耗规则归项目。Demo 出战确认仅结束 UI 流程。 |
| 战令、赛季通行证、免费与付费奖励轨 | 组合 | 分类、滚动行与确认可组合；赛季时钟、付费资格、补领和领取凭据由业务提供。 |
| 每日签到、限时活动、活动面板收起再展开 | 组合 | Tab/Panel 可保留界面状态；Demo 展示固定活动。线上跨日、时区和刷新由服务处理。 |
| 邮件详情、未读、单封／批量领取和删除 | 组合 | Godot 有本地流程；线上附件幂等、合并推送和过期竞态须另接服务。 |
| 好友列表、名片、收藏、拉黑、搜索与邀请 | 组合 | Demo 涵盖本地联系人操作；在离线状态、邀请回复和黑名单同步由项目实现。 |
| 组队房间、准备状态、角色冲突、开始倒计时 | 组合 | 共享 VM 更新槽位，Dialog 承载邀请；席位所有权、超时和断线重连由房间服务确定。 |
| 匹配中允许取消，匹配成功弹“接受” | 组合 | Panel、Dialog 和倒计时可组合。项目处理取消与服务器成功同时到达、后台回前台等竞争。 |
| 公会聊天、跨服频道、离线消息和内容举报 | 外部 | 历史列表和输入框可接入；消息序列、审核、屏蔽、重发、语音及举报回执归外部服务。 |
| 拍卖行报价、玩家交易双方锁定 | 组合 | 显示和确认足够；实时更新时按业务 ID 绑定目标，成交价格与锁单必须由权威服务确认。 |
| 卡组构筑、技能树、科技树与天赋重置 | 组合 | 卡牌列表和重置确认可复用；连线布局、费用曲线、前置依赖和合法性由游戏定义。 |

### 43.7 对局 HUD、世界交互与类型化玩法

核对依据：[引擎适配职责](site/integrations/custom-engine.md) · [节点生命周期](site/manual/lifecycle.md)。此组主要为组合推演，Demo 不含 Gameplay。

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 血量、护盾、经验、弹药、Boss 阶段条 | 组合 | 共享或局部 VM 通知原生控件；高频数值、插值、刷新节流依据目标帧率设计。 |
| FPS 准星、命中方向、屏边伤害指示 | 外部 | 相机方向与投影、输入延迟和绘制属于玩法与引擎；框架可管理 HUD 启停。 |
| 技能栏、Buff 图标、冷却和公共 CD | 组合 | 集合管理增删，时间源、径向填充及预测纠正归项目。无需每帧重建集合。 |
| 大量怪物名牌、伤害飘字、掉落标记 | 外部 | 世界到屏幕投影、遮挡、合批、池化属渲染方案；不宜凭空节点分配数据推断可承载数量。 |
| 小地图、战争迷雾、战术地图缩放、任务寻路 | 外部 | 页面和图例可纳入节点；地图渲染、坐标变换、多指缩放、导航查询另做。 |
| 计分板、击杀播报、观战目标切换 | 组合 | Panel 加列表／显示队列；比赛统计、重放时钟、数据订阅和排序属于对局系统。 |
| 暂停、死亡、复活倒计时和结算 | 组合 | 场景子树和 Modal 可承载；停止 Gameplay、联机是否允许暂停、复活权威状态由项目决定。 |
| 视觉小说分支选项、打字机、对话历史 | 组合 | Dialog 可返回分支 ID；对白脚本、快进、回顾记录、配音和存读档由叙事系统维护。 |
| Roguelike 三选一、肉鸽商店、结算带入下一局 | 组合 | Dialog 返回所选项，等待关闭后继续流程；候选生成、局内外状态和存档归项目。 |
| RTS 框选单位、建造轮盘、格点蓝图；策略游戏科技连线 | 外部 | 节点可承载工具栏，命中、空间布局、地图操作和快捷指令由游戏或引擎实现。 |
| 节奏判定、QTE、回放进度和照片模式 | 外部 | 控制条与提示可组合；音频时钟、逐帧采样、相机和截图不在窗口转场契约内。 |

### 43.8 动效、过场与视觉反馈

核对依据：[条件转场](site/manual/transitions.md) · [时间轴](site/manual/timeline-animation.md) · [Partner 示例](../Demo/Godot/Scripts/ItemPartnerTransition.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 页面淡入、弹窗缩放、横向切页和立即切换 | 直接 | 节点／容器／Context 配置转场；playAnimation=false 跳过表现，准备和清理照常。 |
| 同一背包从商店进入横移，从大厅进入淡入，返回另配 | 直接 | Transitions.Select 按来源、目标、Phase、Direction 和项目设置选择配方。 |
| 策划用编辑器时间轴编排多轨演出 | 直接 | Unity 支持 Timeline、legacy Animation；Godot 支持 AnimationPlayer。各自使用原生资产，不跨引擎复用时间轴。 |
| 奖励卡错峰翻开、点击跳过、减少动态效果 | 组合 | Demo 有演出和跳过策略；项目落实最终画面，不重发已保存奖励。没有任意业务演出的一键通用跳过。 |
| 背包图标飞到装备详情，返回时飞回原行 | 扩展 | 通过自定义转场读取原生矩形，Godot 有 Partner 示例；通用配对、裁剪及目标已离屏的表现需定义。 |
| 血量数字临时由动画接管，结束后回到最新 VM 值 | 直接 | PauseBinding/ResumeBinding 按属性或完整来源路径操作；动画取消和恢复时机由调用者控制。 |
| 侧滑返回，拖到 60% 再退到 20%，松手撤销 | 缺口 | 当前播放进度单调，普通取消不等于可逆采样；第 42 节 E 是提案。 |
| 游戏时间倍率为零，暂停菜单与遮罩仍正常播放 | 待验 | 两端时钟和原生播放器的暂停策略不同；须分别验证时间倍率、SceneTree 暂停与真实平台。 |
| 界面模糊、背景景深、粒子、3D 模型预览和换肤 | 外部 | 可在原生场景／Prefab 中编排；Shader、相机、材质、光照及设备兼容归引擎。 |

### 43.9 输入、焦点、表单与可访问性

核对依据：[输入与焦点](site/manual/input-and-focus.md) · [Unity 宿主](../src/UIFramework.Unity/Runtime/UIHost.cs) · [Godot 宿主](../src/UIFramework.Godot/UIHost.cs)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 弹窗打开锁背景点击，关闭后回到仍有效的原控件 | 组合 | 框架阻止背景页通过托管回调发起业务操作。原生焦点与直接事件由引擎和项目处理。 |
| 手柄返回背包自动选中原装备；装备已售出选分类 | 缺口 | 当前可手动记录和选中。跨 Stack 的条目焦点和声明式候选尚未统一；第 42 节 B 针对此项。 |
| 删除存档默认选“取消”，焦点在页签标题时切页 | 组合 | 可用引擎初始焦点和页面钩子实现；需按窗口区分默认按钮，不能依赖资源中控件排序。 |
| 鼠标、手柄、键盘混用，热键提示换图 | 组合 | 原生导航和项目操作映射生成事件；输入设备切换、图标、键位重绑、冲突检测由项目定。 |
| 设置音量／画质／键位，应用、取消或恢复默认 | 组合 | 双向绑定与 Dialog 适用；预览、草稿回滚及写配置由业务实现。Demo 展示部分设置。 |
| 昵称、密码、礼品码、搜索框，失焦校验和防抖 | 组合 | 原生文本控件接绑定或自定义目标；校验、敏感词、异步搜索防止旧结果覆盖新结果由项目维护。 |
| 手机软键盘顶起输入框、中文 IME 合成、粘贴／系统返回 | 待验 | 接平台和引擎文本输入；需要目标机型验收合成文字、键盘遮挡、返回优先级。 |
| 本地双人两支手柄同时选角，各自打开确认框 | 待验 | 可划分 UIContext 和原生输入域；一套 Context 不能提供两个焦点。设备路由及隔离需原生用例。 |
| 读屏朗读控件名和奖励、焦点读序、字幕和色盲模式 | 外部 | 需语义标签、平台桥接与项目表现策略；只有键盘可导航不能证明读屏可用。 |
| 单手模式、长按替代连打、震动反馈、陀螺仪或 VR 射线 | 外部 | 控件可触发业务，输入识别、设备 API、触觉与空间命中归平台。 |
| 多选道具、框选、拖动重排、触控滚动与点击区分 | 组合 | 项目识别手势并映射到选择与集合 Move；自动滚屏、手势抢占、撤销策略需自行处理。 |

### 43.10 设备布局、本地化与平台边界

核对依据：[Unity 接入](site/integrations/unity.md) · [Godot 接入](site/integrations/godot.md) · [引擎接口](site/integrations/custom-engine.md)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 大厅适配常规横屏分辨率、宽高变化 | 组合 | 用 Canvas、Control、锚点和容器布局；Godot Demo 有横屏设计记录，其他页面与比例需单独检查。 |
| 刘海安全区、折叠屏、横竖屏切换、超宽屏 | 待验 | 框架挂载在宿主区域；读取安全区、重排、保留滚动与焦点须在产品布局和目标设备验证。 |
| 国际化、RTL、长文本、多币种和复数形式 | 外部 | VM 可发布新文案；译文、字体回退、双向排版及文化格式由本地化系统负责。 |
| 运行时切换主题、字号、图标密度和高对比度 | 组合 | 项目更新原生 Theme／Prefab 样式或绑定目标；需复测布局及动画锚点。 |
| 电视远距 UI、掌机和主机平台系统弹窗 | 待验 | 大字号、安全边界、平台控制器与系统覆盖层的焦点交接，需平台 SDK 和实机验收。 |
| 双屏显示、独立窗口、直播观战屏与主屏并存 | 待验 | 可用多个宿主，显示器、窗口生命周期、跨屏焦点和资源共享策略需项目验证。 |
| 世界空间商店面板、驾驶舱仪表、XR 双眼 UI | 外部 | 引擎负责空间 Canvas／Viewport、指针和相机；复用节点逻辑不保证显示或输入适配。 |
| 移动端、微信小游戏、WebGL、主机或 XR 发版 | 待验 | 已有 Unity WebGL IL2CPP 样例记录，不能外推到完整客户端、微信、移动端或主机。 |
| 同一管理逻辑接入其他 C# 引擎 | 扩展 | 实现宿主、显示、资源、日志接口，再验显隐、输入、转场和清理；Unity Prefab 与 Godot 场景不能直接互换。 |

### 43.11 内容制作、编辑器与发布

核对依据：[绑定编辑器](site/manual/mvvm-editor.md) · [Source Generator](site/manual/source-generator.md) · [设计与验证记录](#40-mvvm-绑定静态注册2026-11-24)

| 玩家或开发者需要什么 | 判定 | 当前做法与边界 |
| --- | --- | --- |
| 美术拖入原生控件配置绑定，之后调整 UI 层级 | 直接 | Unity/Godot 绑定保存控件引用。删除控件需重配；改 VM 来源名或成员名也需同步字符串路径。 |
| 编辑器配置转换器、常量／动态命令参数和列表模板 | 直接 | 原生编辑器已有对应配置；预览临时克隆来源，恢复显示并禁止命令产生业务效果。 |
| 全局玩家资产与每行独立 Item，多个页面共享余额 | 直接 | Unity 有 GlobalViewModel 及 Provider；Godot Resource 按创建方式解析。Manual 行模型由业务注入。 |
| 第三方控件、特殊色值或项目专属转换器 | 扩展 | 注册强类型目标／转换器；双向写回需目标变更通知，并按对应构建链生成注册代码。 |
| 设计师预览样本、Undo、Prefab Override 或 Godot 场景重开 | 直接 | 已有相应配置流程与历史用例；Manual 缺少样本需提供真实预览来源。 |
| 30 个相同商品行共用模板，数据各自独立 | 组合 | 独立绑定和目标定义缓存已有；完整绑定计划复用是第 42 节 D。现无证据表明已有明显帧率瓶颈。 |
| 自动注册、类型化打开和调试引擎 DLL | 组合 | .NET/Godot 可引用生成器，Unity 生成器工作流尚未接入；Unity 包有 Debug DLL/PDB 交付流程。 |
| 运营改活动配置、A/B 入口、热更新素材或灰度回滚 | 外部 | 窗口接受参数或加载资源；实验分桶、远程配置、签名、版本和分发由产品工程负责。 |
| 埋点、性能采样、UI 自动截图与平台认证 | 外部 | 生命周期／转场可作为项目观测点，仓库有测试和 Demo；产品遥测、性能预算和合规验收仍由项目建立。 |

### 43.12 三个容易做错的业务流程

**逐条公告。** 下例由一个登录流程持有这些窗口。等待 OpenAsync 只说明该窗口打开完毕；要等玩家读完，应等待本次打开的关闭任务。要获得玩家的选择则改用 Dialog。

```csharp
foreach (var notice in notices)
{
    var window = await modals.OpenAsync<NoticeView>(notice);
    await window.WaitForCloseAsync();
}
```

**多级弹窗每次只显示一页。** 一个 Modal 管理遮罩及背景输入，设置窗口内部的 Stack 管理两个页面。首页处理返回时关闭 Modal，画质页处理返回时只 Pop 内部栈。

```csharp
var settings = await modals.OpenAsync<SettingsFlowWindow>();
// SettingsFlowWindow 初始化时已将设置首页推入自己的 Pages。
await settings.Pages.PushAsync<GraphicsSettingsView>();
await settings.Pages.PopAsync();        // 恢复原设置页
await settings.CloseAsync();      // 此时才释放遮罩
```

**背包排序后保留装备行。** A–D 实施后，对绑定集合调用 `ApplySnapshot`，装备实例 ID 相同的行会移动并更新。移除的装备走原有释放流程。示例见 [Godot 背包](../Demo/Godot/Scripts/ClientPage.cs)。

### 43.13 审计后决定

用户确认实施 A–D。以下是相对 43.1–43.11 审计基线的变化。

| 决定 | 对游戏流程的影响 |
| --- | --- |
| A · 容器状态 | 页面加载失败、批量返回、场景销毁共用已提交的窗口记录。打开、等待关闭和返回沿用现有业务 API |
| B · 焦点 | 手柄从详情返回恢复原装备行，原行不可用时选择页面指定的分类。覆盖审计表 43.9 的焦点缺口 |
| C · 集合快照 | 背包和商店可按业务键应用整批快照，保留同键行和待加载条目。超长列表虚拟化仍须另行评估 |
| D · 绑定计划 | 同型商品行复用解析结果。预览和运行时验证同一份配置，各行独立持有控件及订阅 |
| **触屏手势（E）按产品选择** | 普通手机返回按钮可直接组合；需要可反悔侧滑预览时才有引入价值。需验证取消过程中历史、焦点及关闭等待保持原值 |
| **第 42 节之外的风险** | 聊天／榜单先用目标数据量测首屏、滚动帧耗、内存和滚动锚点；大活动场景分别测加载和实例化；本地多人先用两支手柄在两个原生域同时打开弹窗。三者需要不同的解决方案 |
| **已报告的迁移场景** | Fruit-platter 的 2026-10-13 接入记录曾列出 Loading/Waiting 重叠、BattlePass 关闭后续流程及微信端验证。当前 Core 有 FIFO、Single 和关闭会话测试；该项目锁定版本、业务重入、真机结果仍须在其工程复验。旧记录不作为现版本缺陷结论 |

对于本地单玩家、桌面鼠标为主的菜单客户端，可直接以现有框架开发。手柄 RPG 优先验精确焦点；实时服务型游戏优先验整批快照、超长列表与断线重入；移动端优先验首开、软键盘、安全区和返回手势；分屏、主机或 XR 产品应先完成原型的设备级验证。

## 44. MVVM 自定义控件输入与回调

战斗服务持有血量时，VM 可通过只读属性读取服务值，并在服务事件到达 UI 线程后调用 `this.NotifyChanged(nameof(Health))`。显式通知与 setter 复用织入的属性及传递依赖分派。显式调用每次发布，setter 仍只在成功且值变化时发布。来源必须是 VM，名称必须指向本 VM 的可通知属性；手写 `IMvvmObject` 须实现同一入口。更新 Runtime 和 Weaver 后重新编译项目 VM。

商店报价可以同时读取商品单价、购物车数量和玩家余额。代码绑定按路径顺序读取 1～3 个来源并调用同步 `Action`；给定现有 `IBindingTarget` 时，可把 2～3 个来源投影为一个目标值。首次立即显示；替换具名来源或中间 VM 后重新连接，同一条绑定每次通知最多重绘一次。以任一来源暂停整条绑定，恢复时读取全部最新值。节点隐藏或缓存保留绑定，销毁或提前释放时解除全部订阅。

自定义输入使用 `BindTwoWay<T>(path, apply, subscribe)` 直接写回当前可写属性。使用业务提交重载时，1～3 个可通知属性负责显示，`commit(TEdit)` 负责一次完整的编辑。例如价格范围滑杆在松手时才提交上下限。显示来源可以跨 VM，输入类型由控件决定。

绑定先以 VM 值初始化控件，随后订阅一次输入。初始化和回显时同步产生的输入不写回。一次提交中，仅当前绑定延后重绘，按第 45 节选定的时机重读最终值一次，包含 setter 校正后的值。其他订阅者照常接收通知并按各自时机显示。提交失败也尝试读取并显示已生效的值一次，解除重入保护，传播原始提交异常。暂停期间继续跟踪路径，忽略输入，恢复时仅重绘最新值。提前释放绑定或销毁节点均解除输入订阅。

本次验证覆盖 260 项核心及生成器测试、138 项 MVVM 测试。Unity Play Mode 通过购买与重启、资产绑定与节点清理两项流程。Godot headless 通过 159 项客户端检查、4 项重启检查和 24 项 MVVM 检查。两端 Demo 使用已校验的 Debug DLL／PDB，双语文档站点构建通过。

## 45. MVVM 属性绑定的刷新时机

商店同步一份新报价时，单价、数量和余额可能在一帧内先后变化。报价只需展示这批修改的最终结果。数量选择器则适合在输入时立即显示 setter 校正后的数量。这两条绑定可以同时使用同一份购物车数据。

默认时机为 `BindingUpdateTiming.EndOfFrame = 0`，需要同一调用栈内更新控件时显式选 `Immediate = 1`。现有目标绑定、泛型回调、投影和 `BindTwoWay` 在末尾接受可选参数 `timing`。使用 `BindingOptions` 的重载通过 `UpdateTiming` 配置。Unity 和 Godot 编辑器的 OneWay／TwoWay 属性绑定行提供同一选项，存入 `BindingRule`。省略参数的代码和未配置时机的现有资产都采用帧末刷新。OneTime 首次读取、纯输入、命令、集合增删移动沿用已有语义。

```csharp
this.Bind("Cart.Quantity", "Offer.UnitPrice", "Player.Gold", quoteLabel.Bindable().Text,
    (int quantity, int price, int gold) =>
    {
        long total = (long)quantity * price;
        return gold >= total ? $"合计 {total}" : $"还差 {total - gold}";
    });
```

默认值改变的是通知之后 VM → 控件的可见时机。设置 VM 后立即读取标签，可能仍得到旧文本；需要当场依据文本测量弹窗布局时，为该标签选择 `Immediate`。同一帧多次增加金币时，余额标签只显示最终余额；每笔奖励都要播放的飞字应由发奖事件触发。

商店购买按最新 VM 计算资格。Godot 商品详情用默认绑定合并报价，独立的 `Immediate` 绑定同步更新确认按钮。Unity 购买界面用 `Immediate` 回显数量，默认绑定合并数量与余额变化后显示报价。命令在执行时检查 `CanExecute`。

- **刷新单位。** 每个 Runtime 按绑定实例记录待刷新项。同一条绑定收到任意次数的通知，在本次提交点只从当前 VM 读取每条不同来源路径的最终值一次，随后执行一次转换／投影和一次显示；重复路径共用读取结果。分开声明的绑定各自刷新。此约定只计算绑定对展示值的读取，setter 比较和业务读取仍照常执行。
- **嵌套路径。** 具名来源或中间对象替换时使旧路径失效，解绑旧后代。延迟绑定在刷新时从最新根重建失效的订阅分支并取值。已经排队的绑定可以覆盖新分支在此期间发生的变化。双向输入始终同步解析当前实例并写回或执行业务 `commit`，显示 setter 校正值遵循该绑定的时机；即使 setter 没有发出变化通知，输入也会请求一次回显。
- **首显和生命周期。** 首次绑定立即显示。暂停时撤销待刷新项并忽略输入；显式恢复时立即读最新值一次并消费待刷新项。首显与恢复是独立的同步操作。隐藏和 KeepAlive 保留正常更新，释放绑定、节点或 Runtime 时移除队列引用。编辑器首次预览立即呈现。
- **提交点。** Unity 在 PlayerLoop 的 `PostLateUpdate.PlayerUpdateCanvases` 之前提交，Godot 使用暂停时也运行的主线程 `_Process` 节点，处理优先级为 `int.MaxValue`。两个适配器均自动驱动。`MvvmFrameDriver` 按 Runtime 去重，`ShareMvvm` 的多个 Context 共用一次提交。自定义引擎在 UI 帧边界调用 `Tick()`；托管测试可调用 `runtime.FlushBindings()`。每个 Runtime 按首次入队顺序处理本批。回调产生的新通知如命中仍在本批等待的绑定，则在本批读取最新值；首次入队、正在刷新或已刷新过的绑定留到下一次提交。
- **异常。** 输入提交错误从输入调用点原样抛出；已生效的值按所选时机回显。延迟读取、转换或显示失败，由帧驱动记录节点与来源路径，处理完其他待刷新项后传播首个原始异常，同时保留其他异常。失败项等待后续真实变更再次入队。

验收以只读 getter 和显示回调计数，覆盖重复来源、替换嵌套 VM、提交期间再次写入、暂停与销毁、输入后立即购买和共享 Runtime。

验证通过：核心与生成器 260 项、MVVM 152 项；Godot headless 客户端 160 项、重启 4 项、MVVM 30 项。Unity Play Mode 41 项通过，编辑器验证了 Undo、Prefab Override、预览恢复及关闭 Domain Reload 后连续进入两次。最终 Debug 程序集另经 Unity 商店与 MVVM 专项 5 项复核。两端实际使用的 DLL 和 PDB 已核对 SHA-256，中英文站点构建通过。

## 46. MVVM 内置控件的声明式适配

设置页的音量滑杆既可在代码中绑定，也可在编辑器配置。两个入口从同一份声明取得原生属性、无通知写入方法及变化事件。每个滑杆实例独立接收和释放输入；单向显示和预览只更新画面。

- **主适配与追加。** 在独立声明类使用 `[ControlAdapter(typeof(TControl))]`，每个原生控件类型只有一个主适配。生成 `control.Bindable()`，成员采用 PascalCase 属性，例如 `slider.Bindable().Value` 和 `button.Bindable().Click`。项目使用 `[ExtendControlAdapter(typeof(TControl))]` 为已有适配追加扩展方法，例如 `slider.Bindable().MinValue()`。声明命名空间控制扩展方法的可见性，变量的静态类型控制编译期可访问的包装成员；派生包装继承已适配基类的成员。
- **读写与输入。** 类级 `[BindProperty]` 默认直接读写原生成员，可显式指定 `Read`、`Write` 和 `Changed`。变化事件通知框架重读属性。Unity 的 `Slider.value` 用 `SetValueWithoutNotify` 写入；Godot 的 `Range.Value` 用静态读写方法维持对外的 `float`，写入 `SetValueNoSignal`。OneTime／OneWay 支持纯显示目标，OneWayToViewModel／TwoWay 要求目标可通知。运行时校验实际绑定方向，GUI 按同一规则列出选项，打开不支持的旧配置时显示原方向及原因。
- **命令。** `[BindCommand("Click", Factory = nameof(CreateClick))]` 的工厂为指定按钮生成 `ICommandTarget`。代码和 GUI 按钮命令通过同一工厂连接业务回调。命令事件和属性输入按各自接口执行。
- **序列化。** GUI 继续保存原生控件引用与已注册属性名。C# 属性 `Value` 对应 Unity 键 `value`、Godot 键 `Value`；开关分别为 `isOn` 和 `ButtonPressed`。运行时按真实控件类型、原始键和最近的适配基类解析。动态成员可通过 `BindingTargets.Property(control, member)` 创建。预览使用相同属性定义，并恢复控件原值。
- **生成与分发。** Roslyn 从独立声明生成包装、扩展方法与强类型属性 Provider。Cecil 继续生成 VM 通知、读写、命令和程序集注册入口。Unity 可选 MVVM 包交付带 `RoslynAnalyzer` 标签的生成器 DLL；普通 uGUI 的代码入口位于 `UIFramework.Mvvm.Unity`，TMP_Text 和 TMP_InputField 位于 `UIFramework.Mvvm.Unity.TMP`，仅使用 TMP 的业务程序集另行引用 `Unity.TextMeshPro`。Godot／.NET 的 `build/UIFramework.Mvvm.targets` 引入生成器并执行织入。Core 及节点资源的可选生成器独立于 MVVM 控件适配。

用户用法见[控件声明和项目扩展](site/manual/mvvm.md#声明控件绑定)。

验证通过：生成器专项 10 项、共享 MVVM 测试 154 项、Godot headless MVVM 检查 34 项、Unity 原生 MVVM Play Mode 测试 5 项。两端编辑器均验证了绑定配置。Unity 还验证了只包含追加声明的程序集在预览前注册、Prefab Override、Undo 和结束预览后恢复控件。WebGL 示例与 TMP 成员已使用 Unity 引擎程序集离线编译，本轮未执行 WebGL 导出。Unity 包中的生成器、Debug MVVM DLL 与 PDB 已比对散列，中英文站点构建通过。

Godot 编辑器检查通过时仍会报告旧主题 `Themes/Adventure.tres` 引用的 9 张缺失贴图和 1 个字体；这些资源引用在本次重构前已经存在。

### Unity Git 包发布

主分支 main 和自 v0.1.0-beta.2 起的发布标签随两个包提供 MIT 许可证、Unity .meta、Debug Core／MVVM／Weaver DLL 及配套的可移植 PDB，另附 MVVM 控件适配生成器。项目在 manifest.json 中以同一完整提交 SHA 指定两个 Git 依赖，并提交 packages-lock.json 保持版本一致。

## 47. 内核与更新机制重写

本节记录 2026-12-16 的重写方案。阶段依赖、验证方法和交付范围见[内核重写实施计划](kernel-rewrite-plan.md)。涉及重写的设计以本节为准，前文保留既有版本的行为和验收记录。文中的实现提案、API 草案和测量目标仍需验证。

源码与测试链接固定在[重写前的基线 1c08d22](https://github.com/Zzz-x1/CommonGameUI/tree/1c08d220ce4b9382b774388dad37038f09aaad77)。示例展示计划中的写法，当前版本的调用方式见[用户指南](site/index.md)。

**本节导航**

- **内核**　[定位与范围](#471-定位与范围) · [内核架构与执行时序](#472-内核架构与执行时序) · [首显准备与工作预算](#473-首显准备与工作预算) · [数据布局与每帧工作](#474-数据布局与每帧工作)
- **调度**　[结果弹窗与排队](#475-结果弹窗与排队) · [容器调度与父子操作](#476-容器调度与父子操作) · [批量提交与异常处理](#477-批量提交与异常处理) · [UIOperation 与当帧恢复](#478-uioperation-与当帧恢复) · [打开身份与关闭行为](#479-打开身份与关闭行为)
- **开发接口**　[模块边界与事件](#4710-模块边界与事件) · [Core 的公开 API](#4711-core-的公开-api) · [组件复用](#4712-组件复用) · [MVVM 的数据来源与刷新](#4713-mvvm-的数据来源与刷新) · [统一列表控件](#4714-统一列表控件)
- **业务场景**　[行身份与自定义表现](#4715-行身份与自定义表现) · [转场与引擎职责](#4716-转场与引擎职责)

### 47.1 定位与范围

- **轻量、快速、易维护。** Core 用纯 C# 管理 UI 状态、寿命、操作、原子提交和输入保护。开发者可以直接传容器引用，在普通 C# 方法中等待操作，自由组合原生控件和业务代码。
- 允许重新设计公开 API、内部实现和资源格式。旧版本兼容性和迁移成本不约束方案。
- 从零评估每项功能的必要性。现有功能、制作工具和 Demo 都可作为场景证据，是否纳入新版逐项判断。
- **UI 管理**涵盖页面组织与导航、生命周期与资源、弹窗、输入范围与转场协调。
- **表现层采用可选的 MVVM。** VM 统一使用普通 C# 对象。开发者通过 VM 的属性和命令驱动控件。MVVM 提供自动绑定、增量同步、自动复用行控件的 ListView，编辑器独立保存预览数据。
- **工具按需安装。** 普通 View 可独立运行。窗口生成器、MVVM 和编辑器按需接入。Unity 和 Godot 的可选编辑器使用静态样本，运行时与代码配置共用相同定义。

### 47.2 内核架构与执行时序

**已确认采用请求驱动的单线程内核。** 容器 API 只把结构请求入队，每次调用保留独立结果。宿主推进帧时，内核统一决定哪些请求可以执行、哪些请求可以共用一次操作。操作启动时才保护输入。每个 `UIContext` 每帧最多统一发布一次成功的结构变更。独立操作分别承担写入失败，通知回调看到本帧最终结果。

**一个宿主 UI 线程拥有全部 UI 工作。** 从创建到销毁，`UIContext`、节点、容器、View、绑定和 `UIOperation` 都只在所属 UI 线程使用。请求、查询、推进、登记等待、读取结果、提交、通知、取消处理、清理及恢复等待者均遵循此规则。入口沿用宿主访问检查，错误线程在访问状态或调用用户代码前明确失败。已完成的操作也不例外。

**宿主负责交付外部结果。** 外部任务只提供数据或完成信号。宿主在创建 `UIContext` 的 UI 线程交付结果，框架在该线程处理成功、失败和取消，继续清理或调用下一个生命周期回调。等待和关闭期间，宿主持续在该线程处理回执，直到清理完成。

**业务代码负责在 UI 线程恢复。** 例如收到网络响应后，项目先把数据交回 UI 线程，再更新已绑定的 VM 或打开结果页。框架不接受跨线程调用。

**取消能唤醒挂起操作。** `CancellationToken.Register` 可能在发出取消的线程同步执行。可跨线程触发的注册由宿主或适配器接收，回调只转交信号，不能从工作线程调用内核回执、访问操作记录或修改控件。只在 UI 线程取消的令牌可以直接在该线程登记。待处理取消须能独立唤醒挂起项，无需等待资源完成或逐帧扫描。复核时在 UI 线程最后检查一次普通取消，按第 47.7 节截止。

**业务可见的时序。** 内核受理结构请求只代表已入队。宿主推进时才开始执行和保护输入。目标页在转场第一帧就显示准备好的内容。业务在 UI 线程直接 `await` 尚未完成的框架窗口操作时，结果交付当帧就会在普通绑定刷新前恢复执行。开发者无需安排 Tick、手动刷新绑定或额外等一帧。

**统一调度，分开管理结构和表现。** 引擎适配器接入宿主帧循环。Core 按 UIContext 立即受理请求，每帧最多统一提交一次结构变更。可选的 MVVM 在绘制前对共享运行时合并一次普通展示更新。内嵌 Tab 只准备初选或请求切换的页面。虚拟列表先处理可见行，再用宿主剩余预算补缓冲行。

**控件焦点完全交给引擎和项目。** Core 统一提交可交互范围、模态隔离与输入保护。框架和引擎适配器都不选择、记忆或恢复具体控件。项目可以在已有页面生命周期回调中调用原生接口。

1. 业务调用只在所属 UI 线程入队。每帧开始结构处理时，`UIKernel.Advance()` 一次取出本批请求和外部回执，核对取消、打开身份与对象寿命。
2. 按入队顺序和依赖选择能启动的操作。内核在启动时保护相关输入，再开始准备。等待资源、首批列表、生命周期准备或转场时，挂起依赖该结果的操作。背包等待子 Tab 初始化时，子 Tab 和其他容器仍可推进。拒绝循环等待。回到 UI 线程后只登记完成信息。
3. 同一个 UIContext 将本批就绪且相互兼容的结构变更一起提交。整批最终复核通过后、首次最终写入前，普通取消截止。在 UI 线程确定最终历史、显隐、激活、输入归属，解除本次操作的输入保护，立即恢复符合条件的交互。准备失败的操作单独恢复。
4. 按最终状态通知，逐个记录同步用户通知异常，继续派发。通知结束后让出队首，后继操作在下次调度时推进。原操作完成必要清理后交付结果，框架失败时保留首个原始异常及后续错误。UI 线程上直接等待的业务代码在交付当帧恢复，后续请求不能递归推进整轮调度。
5. 在独立的绘制前更新点，合并本批待刷新的普通绑定、列表行与布局。已处理或正在处理的绑定再次变化留给下一批。首显、恢复和立即交互需要的更新按各自时机完成。

**按实际访问组织数据。** 稳定对象保留节点和本次打开的身份。只处理受影响的节点和可推进的操作，复用提交缓冲。用普通函数固定每帧顺序。复用调度记录时防止旧回执写回，扩展池化前先衡量分配和维护成本。

#### 已确定的调度边界

**调用只入队，输入保护也等内核调度。** 例如商店同时收到关闭按钮和快捷键的两次 `CloseAsync`。两次调用各自返回待完成的结果。容器未改变窗口的交互状态，没有设置关闭标志，也没有修改原生控件。内核在下一次调度时处理两条请求，若指向同一次打开，只执行一次退场。

| 时点 | 结构请求的处理 |
| --- | --- |
| 调用 API | 检查 UI 线程和不依赖页面状态的参数。记录容器、操作、显式打开身份或目标定义、参数、转场、令牌和入队顺序。`this.CloseAsync()` 捕获调用时的打开身份 |
| 尚未轮到 | 请求不改变输入、历史或子操作。无额外防重标志，不预留单实例或遮罩，不取缓存、不加载、不执行生命周期回调 |
| 内核选中队首 | 按已提交状态解析目标、校验资格和依赖。已取消、被拒绝或已满足的请求直接进入结果处理。实际启动时才保护输入、撤销冲突的子工作并准备界面 |
| 最终复核与提交 | 核对本批候选和取消，合并兼容变更。成功后统一发布，再通知、清理和分别交付结果。准备失败或取消须撤回临时表现并释放所属保护 |

**适用入口。** 强类型和注册式容器的打开、显示、隐藏、关闭、入栈、返回、切换，以及直接和排队提问都遵守此边界。等待结果不会驱动内核。宿主销毁与停机须能独立收尾，即使没有下一帧也能清理。

**业务观察方式。** 打开背包时，`PushAsync` 返回任务后、提交前的 `Current` 仍指向大厅。调用返回时大厅输入不变。即使资源已就绪且没有动画，也要等到调度点才能打开背包。提交后通知看到一致的新状态。业务用 `await` 等待操作完成，无需自行等待一帧或判断缓存。

**内嵌 Tab 声明初选项，框架自动准备。** 父页提供初选项、数据和动作。框架等待初选子树与本次实际创建的首批内容就绪，父页、初选项和输入范围同批对外生效。嵌套多层时，业务无需逐层等待切换。

**跨批次规则。** 当帧收集前入队的请求可以赶上本帧。收集后到达的新请求和普通外部回执留给下一帧，包括准备、原生写入、通知、清理及直接等待者恢复时发起的请求。本批内部同步完成的步骤可以连续推进。最终复核仍检查本批已知令牌，见第 47.7 节。

**需要验证的成本。** Godot 设置弹窗有六个外层页面和三个内层分类。若每次绑定和初选都单独等一帧，串行等待可能占用 11 帧，未计创建容器、加载或动画。这是按现有调用顺序的推演。对照热缓存、延迟加载与多层内嵌页，分别测量首显、交互和任务完成所需的帧数。

#### 单帧调度

**每个 UIContext 每帧最多一次统一结构提交。** 已就绪且相互兼容的操作可同批提交。资源命中缓存、初选子树同步就绪时可以在同一次调度完成准备和提交。没有就绪变更时不做空提交。

**确认购买后打开奖励。** [Unity 购买流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L35)等待确认结果，再购买并打开奖励。[Godot 的购买流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L318)先等待关闭，再发起奖励请求。两个操作有业务先后关系，分别提交。假定无动画且资源已就绪，若关闭在本帧提交，奖励最早在下一帧提交。

**驱动顺序提案。** 适配器先处理宿主销毁与异步结果，推进就绪操作。绘制前提交结构并派发通知，再由可选的 MVVM 对每个共享 Runtime 合并一次普通展示更新。首显、交互和输入校正遵守各自的时序。

#### 异步结果进入本帧的时点

**以回执到达内核的时点划分批次。** [Unity 资源加载](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UIResourceLoader.cs#L18)逐帧检查完成状态，[Godot 原生动画](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/Transitions.cs#L204)由结束信号设置标记，等待循环随后才读取。引擎已完成的工作可能稍后才交给内核。两端真实回调与新调度点的先后仍须实测。

**每帧结构处理开始时固定收集一次。** 收集前收到的请求和普通回执进入本批，收集结束后到达的留给下一帧。内核在本批同步获得的结果直接推进已有依赖，提交前不再补收外部回执。每个 UIContext 每帧仍最多统一提交一次。

| 第 N 帧发生的事 | 内核处理 | 最早可见的结果 |
| --- | --- | --- |
| 收集前收到最后一项加载成功回执 | 本帧核对归属并推进 | 其余条件满足时，第 N 帧可提交 |
| 收集后收到最后一项外部加载回执 | 留在待收缓冲区 | 第 N+1 帧推进 |
| 本轮预算内同步创建完最后一行 | 就绪队列依次推进列表、初选 Tab 与父页 | 其余条件满足时，第 N 帧可提交 |
| 收集前已入队的父页关闭获准启动 | 先撤销未提交子操作的资格，等待其停止写入 | 子页不再提交，必要恢复和清理可跨帧 |
| 收集后才请求关闭父页 | 只入队，本批不改变子操作资格或输入 | 子页本帧仍可提交。下一帧从届时的已提交状态关闭父页 |

**单线程缓冲。** UI 线程复用待收与本批两个缓冲区，每帧只交换一次。即使回调在同一线程同步重入，也只向待收区登记新请求和外部结果。旧操作、旧等待或失效绑定的结果不再写入 UI。销毁和取消分别标记，最终复核只检查本批候选。

### 47.3 首显准备与工作预算

#### 已确定的首显边界

**等待本次初始化实际创建的内容就绪。** 框架自动跟踪页面、初始绑定、首批条目及其嵌套内容。以背包为例，初始化实际创建 20 行就等待这 20 行，不因数据源有更多记录而预先创建全部条目。

**首显等待按初始物品身份固定。** 初始化登记结束时确定首批实际创建的条目。只要仍需要这些条目，就继续等待它们和所需的嵌套内容。物品被删除或被另一件物品替换时撤销旧等待，替换和追加的物品按后续更新处理。普通后台任务不延长首显。仍属首批的必要内容失败时不入场，清理并传播原始异常。

#### 首次可见与切换完成

**目标页第一次被玩家看到时就应显示正确内容。** [现有切换](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L529)等待转场准备与播放后才更新选中项。[转场流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs#L71)会更早创建动画并显示目标页。[Godot 分类切换](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L108)在等待后调用 `Refresh()`，父页此前也已刷新过数据。改为按需初始化后，不能依靠这次后续刷新补齐首帧。

**按目标页局部同步。** 首次进入读取已提供的当前数据，再次显示只同步隐藏期间变化的绑定。普通 View 需要计算或加载内容时，可以在[进入准备回调](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L244)中提供。用切换目标准备数据，`Current` 仍指向已提交的旧页。内核等待仍有效的首批依赖，完成必要布局，再允许转场读取控件或页面变得可见。准备失败则保留原页并传播异常。

| 从装备切到材料，隐藏时数量由 3 变为 8 | 应看到的结果 |
| --- | --- |
| 创建转场前 | 材料页已同步为 8，所需的控件和布局可供转场读取 |
| 有动画时的首次可见画面 | 玩家已看到 8。动画期间继续同步可见内容的普通属性。列表正常同步，项目自行验证效果使用的行身份 |
| 无动画时 | 准备就绪后，在同一可用提交点完成切换，首次绘制显示 8 |
| 状态提交与通知 | 当前项和输入范围按最终状态生效。通知内同步产生的普通展示变更进入当帧绘制前刷新 |

**更新成本。** 只处理目标子树的首显依赖和待同步绑定。记录已应用的数据版本，绘制前跳过没有新变化的项。仅当数据再次变化时才再次更新。其他页面仍按共享运行时合并普通刷新，每帧最多一次结构提交。

#### 内嵌 Tab 的首次选中

**已有流程中的依赖。** [Unity 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/InventoryView.cs#L23)在等待装备页切换后创建 ViewModel 并添加八条数据。[旧版切换](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L519)会写入当前项并通知。若父页初始化继续等待正式切换完成，同时子页要求与父页一起提交，双方会互相等待。这是组合新旧规则时的风险。

**初选与运行期切换分开。** 父页在初始化时声明初选项，完成数据和动作配置后返回。框架自动准备初选子树。已显示页面的 `SwitchAsync` 继续表示一次正式切换。建议允许从资源配置、代码或本次打开参数指定初选项，名称缺失或重复时直接报错。

| 背包操作的推进 | 对应的工作记录 | 已提交的页面 |
| --- | --- | --- |
| 请求打开背包 | 建立打开记录和操作记录，空闲的 Stack 队首进入就绪队列 | 大厅 |
| 登记装备和材料，初选装备 | 背包等待装备子树，材料只登记。装备页向列表提供数据和动作 | 大厅 |
| 例如八行中六行同步就绪，两行跨帧 | 列表剩两项等待。上层仍只等待所属子树，背包操作暂时离开就绪队列 | 大厅 |
| 最后一项就绪 | 如果各层登记均已结束，列表、装备页和背包依次就绪。完成必要布局与转场后进入提交候选 | 大厅 |
| 本批提交并通知 | 同批发布背包、装备页及其输入状态。通知后让出 Stack 队列，清理并交付后回收操作记录 | 背包，选中装备 |

**分层跟踪就绪的提案。** Core 只记录每一层的父级标识、登记是否结束、未完成的直接依赖数和终止状态。MVVM 跟踪具体行的业务键及绑定身份，只向上报告列表整体的结果。每层登记结束且必要依赖全部完成后只向上报告一次。若某行又创建嵌套内容，由它自己等待，避免同步回调让上层过早就绪。必要依赖失败时撤销提交资格，清理并传播原始错误。

**同帧唤醒提案。** 已收集的回执和本轮预算内完成的本地工作可以唤醒父级。通过就绪队列迭代推进本批已有的准备工作，直到遇到确实需要等待的资源、转场或下一帧预算。若本帧提交前已完成必要布局和转场，整棵初选子树可同帧提交。

#### 首批条目准备期间的数据变化

**已有场景。** [Godot 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L185)按物品 ID 更新集合。[快照测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/CollectionItemTests.Snapshot.cs#L33)在两项创建尚未完成时移动一项并删除另一项，[替换测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/CollectionItemTests.cs#L227)覆盖同一位置换成新条目后收到旧结果。下述首显时序是新版设计推演。

**按身份维护等待，按绑定判断写入。** 物品移位时保留原等待，数量变化只更新相应绑定。建议由 MVVM 在行记录上保存业务键、本次绑定标识和可选的首批等待标识。首批登记结束后无需额外复制整份列表。Core 只接收列表整体的就绪或失败结果。

| 第八格发生的变化 | 首批等待 | 控件和动作 |
| --- | --- | --- |
| A 排序后移到第二格 | 保留 A 尚未完成的等待 | 按新位置显示，仍操作 A |
| A 被 B 替换 | 撤销 A 的等待一次。B 作为后续更新，其他七项就绪即可继续入场 | 立即移除 A 的内容和动作。建议 B 未就绪时留空并禁止点击 |
| B 完成后 A 的旧结果才收到 | 不再扣减计数，不重新唤醒父页 | 保持 B 的内容和动作，释放旧结果持有的资源，观察原始异常 |

**同帧交错提案。** 解绑时立即让旧绑定标识失效，撤销尚未结算的等待。若 A 已经准备好，再换成 B 时只清除 A 的表现与动作。若旧回执还在队列，消费时按绑定标识拒绝写入。即使 B 再次换回同一业务键 A，也不能让第一次 A 的回执写入新绑定。写入前复核当前归属，控件布局可合并到本批末尾。

#### 内嵌 Tab 的初始化

**只为初选或实际请求切换的页面创建 View（阶段 10.5）。** 商店只打开装备页时，材料页和礼包页无需业务实例、绑定或数据请求。原生子节点随父资源存在，登记时隐藏并禁用输入。`BindView` 只记录工厂。父页有空闲帧或从缓存重开，都不会为从未请求的页创建 C# `TabView`、运行回调或登记绑定。[预加载资源](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/ResourceTests.cs#L17)仍只负责资源。

**绑定归属。** 父页可以共享 ViewModel 和业务动作，各子页持有自己的控件绑定、列表和布局。已准备的隐藏页记录后续变化，显示前增量同步。

**商店示例。** 假设把[商店](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L51)的分类绑定放在各自子页，初选装备。

| 时机 | 装备 | 材料 | 礼包 |
| --- | --- | --- | --- |
| 商店首显前 | 创建并等待初选子树就绪 | 仅登记 | 仅登记 |
| 商店显示后空闲 | 继续响应操作 | 仅登记 | 仅登记 |
| 玩家首次请求切到材料 | 切换提交前保持选中 | 创建 View，绑定并准备首批内容 | 仅登记 |

**准备归属。** 初选由父页的打开操作推进，其他子页由 `SwitchAsync` 推进。首次切换可能需要等待。若 `Prepare(load, apply)` 的数据加载失败，保留装备页并传播原异常。再次请求切换时重新执行 `OnOpen` 加载数据。父页开始关闭时取消未完成的子操作，等子页停写后再回收，避免旧结果写入重开的页面。

#### 宿主的分帧预算

**时间预算的边界。** [Godot 加载器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/UIHost.cs#L64)可同步加载和实例化，[Unity 预制体实例化](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UIResourceLoader.cs#L32)也占用主线程。单次原生调用或业务回调无法中途暂停。建议合并[逐条触发的商店布局](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L157)，核对单帧耗时、首次切换等待、创建次数和布局次数。

**列表缓冲。** 同一帧泵上的 UIContext 共用 `UIFrameClock.PrewarmBudget`，默认每帧 1 毫秒。开始补下一条缓冲行前检查余量，`PrewarmOverruns` 累计耗尽余量的同步创建次数。预算为零时暂停补缓冲行。Tab 选择、必要提交、清理、结果交付与交互均照常推进。

**可见行优先。** 宿主有已绑定的列表时，绘制前先让各 Runtime 核对已有行、补建可见行，再用剩余时间补建视口外缓冲行。结构推进之后发生的滚动和尺寸变化也参加这次刷新。两个入口之间的非 UI 等待不计入预算。时间耗尽只推迟补缓冲行，可见行仍按各列表的 `Budget` 推进。

| 商店示例 | 本帧安排 |
| --- | --- |
| 装备页需要补建可见格子和缓冲行 | 假设预算为 2 毫秒，已用掉 1.5 毫秒，剩余 0.5 毫秒可用于缓冲行 |
| 预算耗尽时玩家选中材料页 | 装备页推迟补缓冲行，材料页照常开始准备 |

**实现依据。** [Unity](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UI.cs#L18)默认通过同一个运行器取得帧入口，[Godot](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/Lifetimes.cs#L69)按场景树驱动。[现有 MVVM 驱动](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/MvvmFrameDriver.cs#L12)按运行时去重。宿主帧时钟统一计时。示例数值仅用于解释预算，单次同步调用可能超出剩余预算。

#### 输入保护

**框架通过 `IsInteractive` 判断所属节点能否开始新操作。** 商店内弹出确认框后，商店的 `IsInteractive` 为 `false`，绑定的购买操作不能再触发。已完成入场且未受保护的确认框仍可交互。Core 内部的 `CanRouteInput` 保留经过祖先到达确认框的原生通路。模态期间，只有 `UIContext.InputOwner` 指向的弹窗及其子树可以接受新的框架输入。

**事件归属。** `BindClick`、`BindDismiss`、MVVM 命令和双向写回遵守框架输入保护。直接注册的 Unity `Button.onClick`、Godot `Pressed` 和自定义按键处理由项目负责。建议使用 `BindClick`，或在原生回调执行操作前检查所属 View 的 `IsInteractive`。引擎仍可能派发原生事件或改变控件状态，详见[输入与焦点](site/manual/input-and-focus.md)。

**Godot 滚动条。** 每次页面进入输入保护时，适配器在现有遍历中分别保存 `ScrollContainer` 两条内部滚动条当前的 `MouseFilter` 和 `FocusMode`，再将其设为 `Ignore` 和 `None`。重复加锁保留本次保护前的设置。子页面仍被锁定时，父页面解锁或弹窗返回不会提前恢复滚动条。子页面解锁时恢复本次保存的设置，项目在两次保护间做的调整会保留。布局遍历和原生事件的责任边界保持不变。

**打开新弹窗前检查容器激活状态和输入归属。** 强类型与注册式弹窗在容器的 `IsActive` 为 `false` 或其他 Modal 容器已占用输入时，以 `InvalidOperationException` 失败，不加载资源、不创建遮罩、不占用输入。`EnqueueDialogAsync` 在轮到本次请求时检查。

**隐藏商店时保留未作答的确认框。** 商店隐藏后，确认框和遮罩一起让出输入。商店重新显示时，若其他弹窗已取得输入，保持其归属。否则原确认框重新接收输入。可见性、遮罩和输入归属一起提交，原生写入失败时维持原有状态。

**已有弹窗的清理不要求容器激活或持有输入。** 容器隐藏或其他容器占用输入时，业务仍可用 `CloseAsync` 关闭本栈栈顶。取消、过期和销毁也按原有顺序和生命周期处理。清理不激活隐藏的容器，也不改变其他弹窗的输入与焦点。

**输入保护只阻止新操作。** 普通 View 和 MVVM 在回调入口读取同一属性。已开始的回调按原有寿命规则收尾，允许持有本页按钮保护的回调完成弹窗作答。隐藏节点不接受新命令或编辑。列表行另行检查当前绑定是否有效，避免复用前的输入写到新商品上。

**容器操作默认自动保护关联区域，允许项目配置范围。** 框架按容器和页面关系确定作用范围。项目可以把层级外的返回按钮和快捷键入口关联到同一导航区域。内核启动操作时建立保护，入队或等待队首期间不额外占用输入，无关区域保持交互。

例如，背包切换分类时保护分类按钮、内容、筛选和关联的返回入口。独立聊天窗口可继续使用。同一上下文的模态弹窗打开时，背景仍受模态规则约束。

**区分业务按钮和容器操作。** 两次输入在收集前都可能发出请求。两次多实例打开应创建两个窗口，两次无目标返回应按顺序各退一层。`BindClick` 和 `InputGroup` 仍可按已有规则保护正在执行的业务回调。容器 API 不借用它们提前拦截输入。

**独立窗口分别保护。** 隐藏背包期间，同一个 Panel 容器内的聊天窗口仍能发起关闭。结构请求按容器的既有规则排序。多个操作重叠时，各自只释放自己的保护，恢复时仍须满足可见性、模态归属和其他输入限制。

**内核提案。** 输入保护归属于具体操作和区域。区域内的当前页被销毁时，接替页面继承仍然有效的保护。多个操作重叠时，各自只释放自己的保护，按当前业务可用性、可见性和模态归属重新计算交互。仅在有效状态变化时写入原生控件。程序提交的容器请求单独排序。

**状态提交后立即恢复交互。** 从详情返回背包时，背包在提交后即可接受输入。若仍有其他保护或模态窗口，继续遵守对应限制。`PopAsync` 等待通知和旧页清理结束，向调用方交付本次操作的结果。

### 47.4 数据布局与每帧工作

#### 内核的混合存储

**页面实例、一次打开和一次操作各有自己的寿命。** [Unity 背包与详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L59)都启用了缓存。同一实例可以先后显示不同物品，旧打开记录的清理可能与新页面的准备重叠。稳定对象保存节点和打开身份，紧凑工作表存放操作与活跃转场数据。下列名称和具体字段为实现提案。

| 记录 | 主要字段 | 访问与释放 |
| --- | --- | --- |
| 节点实例 `UINode` | 父子关系、原生对象、已提交的显隐和激活状态、实例资源 | 结构变化时访问受影响的分支。缓存休眠时保留实例 |
| 打开记录 `OpenEntry` | 所属容器、实例、本次参数、按需创建的本次打开取消源、来源打开身份、转场组引用及弹窗结果 | 新建窗口或关闭后重开时创建。隐藏与覆盖期间保留。关闭提交后只供原操作收尾和识别原结果 |
| 操作记录 `Operation` | 操作类型、受理顺序、串行队列、目标、阶段、未完成依赖数 | 就绪队列保存操作标识。参数、完成任务、异常和临时资源按需访问。通知后让出队列，必要清理结束后释放记录 |

**容器队列负责先后顺序，就绪队列负责本帧执行。** Stack、Modal、Tab 各有一条先进先出的结构操作队列，Panel 以窗口身份分别排队。只有可执行的队首进入就绪队列，同一操作在队中最多出现一次。挂起时保留对应的串行顺序，其他队列仍可推进。登记跨容器依赖时检查循环等待。

**统一取消。** 打开、显隐、切换、返回和定向关闭都按请求取消。整批最终复核通过前，撤回一条请求后根据其他有效请求决定继续、调整或停止操作，见第 47.9 节。没有剩余请求时清理临时内容，恢复仍存活的原页。结果弹窗按结果弹窗一节的作答时点处理调用方取消。退出失败保留原始错误，释放本次输入保护，避免已作答的弹窗继续占用输入。场景销毁优先终止依赖原生对象的工作，迟到回执只参与清理。

#### 工作表与单帧执行提案

**按访问方式安排存储。** 每个 UIContext 独占操作记录、就绪队列、异步回执、活跃转场与提交缓冲区。宿主负责帧时钟和分帧预算。可选的 MVVM 按共享运行时维护待刷新的绑定。Core 无需了解绑定类型。

| 阶段 | 读取与写入 | 执行边界 |
| --- | --- | --- |
| 入队 `Enqueue` | 保存请求、顺序和独立结果 | 调用时只登记。新请求不得参与正在进行的提交或影响其输入恢复 |
| 收集 `CollectSignals` | 在 `Advance` 开始时交换请求和回执缓冲，处理销毁、取消与已完成的依赖 | 只唤醒条件满足的操作，作答沿用首次有效受理顺序 |
| 调度 | 将本批请求按序交给对应容器队列，核对已在执行的操作、队首资格和依赖 | 尚未启动的请求不占用输入。只有获准启动的操作才取得保护 |
| 推进 `AdvanceReady` | 取出就绪项，准备页面、绑定和首批内容，登记依赖 | 同步完成的步骤可连续执行。需要等待时保存阶段并交还控制权。可分帧创建共用宿主预算 |
| 转场 `TickTransitions` | 顺序访问需要内核驱动的活跃转场，写入临时表现 | 每段每帧最多推进一次。单段结束后停止更新，整组停写并完成必要清理后，所属操作才可进入本帧提交候选。原生自主动画由回执唤醒 |
| 提交 `CommitOnce` | 合并受影响的子树，计算最终结构、显隐、激活与输入范围。整批最终复核通过后截止普通取消，逐项写入差异，统一发布成功的变更 | 一个上下文每帧至多提交一次。无候选则跳过。模态归属变化时将受影响的背景一并计算 |
| 通知与清理 `NotifyAndRelease` | 按最终差异派发通知，随后让出容器队列，原操作保留清理责任 | 回调独立处理异常。新请求只入队，最早下一帧启动。清理完成后登记原结果 |
| 交付与恢复 `ResumeWaiters` | 先固定本批结果，再在 UI 线程恢复直接等待的业务代码 | 恢复到下次真正挂起或返回。只标记待复核的 Modal 容器，下一次调度再选队首。同一帧内不重复提交结构 |
| 绘制前 `FlushBindings` | 按共享运行时合并待刷新的普通绑定、行与布局 | 首显与恢复所需的同步已在准备阶段完成。普通表现更新不触发第二次结构提交 |

**挂起与唤醒。** 操作保留当前阶段、未完成依赖数和各自的等待标识。UI 线程登记结果并核对操作与等待标识，再由所属模块核对当前绑定。完成和撤销都只能结算同一份等待一次。最后一项必要依赖结束且登记已完成时唤醒父级。失效结果仍需清理并观察异常。

**操作记录按需复用。** 操作和本次等待的身份必须可核对。已有 Tab 实现用槽位和受理序号识别操作，其他路径可直接使用独立记录。以下只适用于复用槽位的路径。通知后让出容器队列，原操作仍保留自己的记录直到必要清理和结果交付完成。清除持有的引用后回收槽位，再次使用时更换代次。跨帧、扩容或调用业务回调后按标识重新取记录，旧回执不能写入新操作。

**逐帧成本。** 活跃转场用连续表记录操作标识、进度和效果引用，遍历时固定本批范围，结束后移除已完成项。回执和通知缓冲区复用容量，出队时清掉已释放的引用。适配器仍须覆盖原生对象失效，单独核算 [Unity](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/LifetimeRunner.cs#L39) 和 [Godot](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/Lifetimes.cs#L89) 的寿命检查。原生引擎要求轮询的对象仍计入每帧成本。

**背包从详情 A 返回后又打开详情 B。** 假设所需资源已就绪且没有转场。第 N 帧提交返回，Stack 历史只剩背包。通知后让出队列，A 的操作仍等待自己的清理。第 N+1 帧玩家打开 B，若 A 仍忙则创建新实例与新打开记录。A 的清理随后完成，只能结束原返回任务，不能覆盖 B 的缓存或输入保护。

重写前的调用次数和适配器写入风险见[旧版基线与验证重点](kernel-rewrite-plan.md#旧版基线与验证重点)。

### 47.5 结果弹窗与排队

#### 阶段 4 · Escape、遮罩与关闭按钮

**已落地的强类型路径。** [弹窗定义与会话](../src/UIFramework.Core/Dialogs.cs)使用 `Window<TView, TArgs, TResult>` 和 `Dialog<TArgs, TResult>`。固定问题可用 `Dialog<TResult>` 和 `Window<TView, ValueTuple, TResult>`，调用时省略参数。[显示与交付](../src/UIFramework.Core/UIKernel.Modals.cs)复用现有 UI 线程帧内核。`CloseCurrentAsync()` 操作强类型历史。注册式窗口可通过 `playAnimation` 控制转场，两套接口共用下文的作答、取消和清理规则。同一已打开的栈使用同一套接口。

**已确定由 View 决定如何响应。** 玩家按 Escape 或点击弹窗外的遮罩时，View 可以提交答案、取消本次提问，或保持打开继续等待。以恢复默认设置为例，Escape 可以等同于点“否”，而误点遮罩仍保留问题。这里处理玩家输入，调用方取消、程序关闭和销毁沿用各自的生命周期规则。

**已选用 `BindDismiss`。** View 在 `OnCreate` 绑定同步或返回 `Task` 的处理方法。回调可直接返回以保留窗口，也可等待嵌套确认。框架负责观察任务。

**已确认使用 `InputGroup` 共享输入保护。** `BindClick` 负责各个按钮，`BindDismiss` 区分 `Escape` 和 `Backdrop`。在 `OnCreate` 里用 `CreateInputGroup()` 创建一个属于当前 View 的组，把同一个组传给各绑定的 `protect` 参数。组内可以绑定不同的方法。是否互斥由显式传入的组决定，无需按委托或方法名推断。

例如，假设在[设置页](../Demo/Unity/Assets/Scripts/SettingsView.cs)增加一个底部返回按钮。有未保存的草稿时，按 Escape、点右上角关闭或底部返回都应询问是否放弃修改。下例中 `_modals` 由项目传入，`_dirty` 表示有未保存的草稿，关闭页面即丢弃草稿。

```csharp
protected override void OnCreate()
{
    var leave = CreateInputGroup();

    BindClick("Panel/Close", TryCloseAsync, protect: leave);
    BindClick("Panel/Back", TryCloseAsync, protect: leave);
    BindDismiss(HandleDismissAsync, protect: leave);
}

private Task HandleDismissAsync(DismissSource source)
{
    return source == DismissSource.Escape
        ? TryCloseAsync()
        : Task.CompletedTask;
}

private async Task TryCloseAsync()
{
    if (_dirty)
    {
        var lifetime = OpenLifetime;
        bool discard = await _modals.ShowDialogAsync(
            Views.Confirm, "放弃未保存的修改？", cancellationToken: lifetime);

        if (!discard || lifetime.IsCancellationRequested)
            return;
    }

    await this.CloseAsync();
}
```

**重复输入的处理。** UI 线程在调用业务方法前立即占用该组。回调结束前组内的后续输入直接消费，不排队。同步返回立即解除保护，异步处理则沿用按钮的任务观察和异常记录，在成功、取消或失败时释放本次占用。只解除本组施加的限制，保留业务设置的不可用状态。等待期间让出容器结构操作队列。嵌套确认独立接收输入，原页面仍遵守模态遮挡和关闭规则。旧回调不能解除新一次打开的保护。

**验收。** 同帧以不同顺序触发关闭、返回和 Escape，或在回调中同步重入，均只发起一次确认。两个按钮继续可见时均受保护。未入组的操作只受自身和容器输入规则限制。确认窗可独立接收 Escape。选择保留修改后，原设置页可再次提问。选择放弃后只关闭一次。取消或失败后可重试。

**调研记录 · 多个输入触发异步操作。** 以下对照用于评审共享保护的范围和解除时机。

| 场景 | 其他框架的做法 | 对当前提案的启发 |
| --- | --- | --- |
| 多个按钮共用执行状态 | Unity 的 [UniRx 示例](https://github.com/neuecc/UniRx#reactivecommand-asyncreactivecommand)让不同异步命令共享可执行状态。[实现](https://github.com/neuecc/UniRx/blob/master/Assets/Plugins/UniRx/Scripts/UnityEngineBridge/ReactiveCommand.cs)先检查并占用，再调用业务代码，执行结束后释放。 | 保护放在回调入口，按钮仍能触发原生事件时也要防重入。 |
| 连点或同时按键 | [R3](https://github.com/Cysharp/R3/blob/main/README.md#interoperability-with-asyncawait) 的 `AwaitOperation.Drop` 在异步工作期间丢弃新事件，默认的 `Sequential` 则排队。[订阅实现](https://raw.githubusercontent.com/Cysharp/R3/main/src/R3/Operators/SubscribeAwait.cs)为每个订阅创建处理对象。 | 同一组的判断必须共享。玩家选择继续编辑后，不应重放之前的第二次关闭请求。 |
| 保护解除时仍有按钮不可用 | [Qt 的 QAction](https://doc.qt.io/qt-6/qaction.html)可由快捷键、菜单或工具栏触发。[QActionGroup](https://doc.qt.io/qt-6/qactiongroup.html#enabled-prop)恢复时保留显式禁用的动作。 | 只撤销当前组施加的限制，保留业务、页面和模态遮挡的限制。 |
| 关闭来源与未保存的修改 | [Godot AcceptDialog](https://raw.githubusercontent.com/godotengine/godot/master/scene/gui/dialogs.cpp)将关闭快捷键、窗口关闭请求和取消按钮汇入取消处理，并安排隐藏。[Flutter Form](https://api.flutter.dev/flutter/widgets/Form/canPop.html)允许先阻止返回，再询问是否放弃修改。 | 设置页在作答前保持打开，关闭按钮和 Escape 可以调用同一业务方法。 |
| 点击遮罩期间栈顶变化 | [React Aria 的 useOverlay](https://raw.githubusercontent.com/adobe/react-spectrum/main/packages/react-aria/src/overlays/useOverlay.ts)记录点击开始时的顶层浮窗，结束时再次核对。 | 建议补测在确认窗遮罩上按下、确认窗因其他原因退出、在设置页遮罩上松开。设置页应保持打开。 |

**同步示例。** 沿用 [Godot 确认窗](../Demo/Godot/Scripts/ConfirmView.cs) 的控件路径。

```csharp
public sealed class ConfirmView : Dialog<string, bool>
{
    protected override void OnCreate()
    {
        BindClick("Center/Confirm", () => Complete(true));
        BindClick("Center/Cancel", () => Complete(false));
        BindClick("Center/Close", Cancel);
        BindDismiss(HandleDismiss);
    }

    protected override void OnSetArgs(string message)
    {
        this.GetControl<Label>("Center/Pages/Text/Body").Text = message;
    }

    private void HandleDismiss(DismissSource source)
    {
        if (source == DismissSource.Escape)
            Complete(false);
    }
}
```

点“否”或按 Escape 得到正常结果 `false`。点关闭按钮调用 `Cancel()`，等待方在关闭和必要清理成功后收到 `OperationCanceledException`。两种操作都由框架发起关闭，无需再调用 `this.CloseAsync()`。点击遮罩时等待继续，输入不会传给下层。

**输入路由。** 宿主在 UI 线程将一次按键交给持有输入的容器，通过 `modals.RequestDismiss(DismissSource.Escape)` 请求关闭。适配器只在实际点中遮罩时传入 `Backdrop`。两种请求只向已提交、持有输入且可交互的栈顶 View 投递一次。Modal 占用输入时返回 `true`。忽略、输入受保护或正在退场时仍消费输入，禁止同一事件落到下一层。首次受理答案或取消后停止投递。没有 Modal 占用输入时返回 `false`，宿主可继续处理返回操作。

#### 结果弹窗的作答、排队与取消

**一次打开只接受一个结果。** 注册式 `DialogNode<TResult>` 的 `ShowDialogAsync<T, TResult>(...)` 与强类型 `Dialog<TArgs, TResult>` 的 `ShowDialogAsync(window, ...)` 遵循同一规则。排队提问 `EnqueueDialogAsync` 显示后也适用。

**先确定结果，再交付。** 在 UI 线程调用 `Complete(value)` 时，若调用方令牌已经取消，即使取消回调尚未执行，也按取消处理。否则第一次有效作答立即记入本次打开，早于任何异步回调或交付。答案或取消一旦确定，忽略本次后续作答。已经接受的答案不会因之后取消而改变。`ShowDialogAsync` 等关闭和必要清理成功后才交付答案或取消。若关闭或必要清理失败，向调用方传播原始异常。

**以确认购买为例。** [购买流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L35)收到肯定答案后才继续。即使退场动画期间调用方取消，只要关闭及清理成功，调用方仍收到 `true`。业务自行判断此时是否仍满足购买条件。弹窗只负责交付选择。

| 同一次弹窗的时序 | 调用方收到的结果 |
| --- | --- |
| 调用方先取消，随后在同一帧调用 `Complete(true)` | 正常关闭和清理后交付取消 |
| 未作答的弹窗被独立弹窗覆盖时受理取消 | 下一次安全提交只移除原弹窗，必要清理结束后交付取消，无需等待上层关闭 |
| 商店打开确认框后隐藏，根容器显示重连提示，此时取消未作答的确认框 | 确认框清理后交付取消，重连提示保留输入与焦点。即使取消前已重新显示商店，结果也相同 |
| 玩家点“取消”，弹窗接受 `Complete(false)` | 正常关闭和清理后，返回 `false` |
| 接受 `Complete(true)` 后，同帧又调用 `Complete(false)` 或取消令牌 | 正常关闭和清理后，返回 `true` |
| 已接受答案或取消，关闭或必要清理失败 | 传播原始异常，保留后续清理错误 |
| 弹窗已经重开，旧答案才送达 | 旧结果只交给上次的等待者，新弹窗继续等待自己的答案 |

**关闭归属。** 确定答案或取消后，框架通过现有内核排队关闭这一次打开，保留容器寿命和停机保护。已有关闭正在进行时协调同一次退场和清理，关闭通知和释放各执行一次。业务发起的普通关闭仍可独立撤回。撤回普通请求不能撤销框架必须完成的清理。旧请求不能关闭后来打开的弹窗，即使复用了同一个实例。提交时按有效栈恢复输入归属，保留适配器已有的焦点处理，清理被覆盖的弹窗不得抢走上层弹窗的输入或焦点。

**线程边界。** 在所属 UI 线程作答或取消。宿主在该线程交付取消信号，内核负责调度关闭、调用生命周期回调和交付结果。

**强类型 Modal 提供两种提问方式。** `ShowDialogAsync` 可直接发起嵌套确认，默认拒绝重复的单实例提问。`EnqueueDialogAsync` 等同一个 Modal 容器空闲后再显示。两者使用同一份强类型窗口定义，每次调用返回独立的 `UIOperation<TResult>`。

| 同一容器中的调用 | 已有同一单实例弹窗等待作答时 | 答案归属 |
| --- | --- | --- |
| `ShowDialogAsync` | 只拒绝新请求，原问题仍可作答 | 原请求独享本次答案，重复调用收到错误 |
| `EnqueueDialogAsync` | 按受理顺序排队，整个容器空闲后才显示 | 每个请求只得到自己那次提问的结果 |
| 多次等待已取得的 `UIOperation<TResult>` | 不再发起提问 | 所有等待者读取同一个结果 |

**重复提问与重复作答。** 强类型入口可通过共享同一个操作等待同一答案。[注册式单实例](../tests/UIFramework.Tests/ContainerSingleTests.cs)沿用当前打开，重复无参调用共享该次结果。两套入口均忽略已确定结果后的重复作答。若一个业务动作只允许执行一次，由一个入口负责提问和执行，其他入口可以等待整个业务操作。

**如何选择。** [设置页恢复默认值](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/SettingsView.cs#L26)使用 `ShowDialogAsync`。同一按钮的重复点击由输入保护处理。下一个问题取决于上一个答案时，直接在 `await` 之后决定是否发起下一次调用。

**独立请求按需排队。** 玩家查看甲的组队邀请时又收到乙的邀请。两个入口各自等待本次请求，后来的入口无需持有甲的操作。同一 Modal 容器内的排队请求按受理顺序逐个显示，不同窗口类型也共用这条队列。其他容器各自调度。邀请过期时，项目取消对应令牌。下例中的 `invite` 是项目提供的邀请数据。

```csharp
bool accepted = await modals.EnqueueDialogAsync(
    Views.Confirm, invite.Message, cancellationToken: invite.ExpirationToken);
```

| 时机 | 甲的邀请 | 乙的邀请 |
| --- | --- | --- |
| 甲正在显示，乙入队 | 可继续作答和关闭 | 仅保留请求数据，不创建窗口，不获取输入保护 |
| 甲已作答但关闭清理尚未完成 | 答案已确定 | 继续等候，取消只影响乙 |
| 甲完成必要清理并交付 | 只有甲收到自己的答案 | 容器空闲且乙仍有效时才打开。若重连提示仍在，乙继续等待。过期取消不等于玩家拒绝 |

**调度边界。** 等待显示的提问不占用 Modal 结构操作队首，不预占单实例，不创建 View 或 VM，不获取输入保护。排队期间取消只移除本条。容器中仍有窗口、正在打开窗口或仍有在先的结构操作时，队首继续等待。前一项完成关闭及必要清理并交付结果后，才可显示下一项。当前弹窗需要玩家作答才能关闭时，使用 `ShowDialogAsync` 发起嵌套确认，避免等待排在自己关闭之后的请求。

**待显示队列。** 按需创建待显示队列。容器状态变化、操作交付和排队取消只标记需复核的容器，避免每帧遍历等待中的请求。直接打开与排队提问都在轮到执行时检查容器、目标和取消令牌。未激活的 Modal 在加载前以 `InvalidOperationException` 拒绝新弹窗，已有弹窗仍可关闭或清理。启动打开时才预留单实例，发布前再复核容器是否激活。每次最多启动一个有效请求。前项失败时向原调用方交付原始异常，只有窗口安全退出且容器可用时才能继续。

**被独立弹窗覆盖的结果弹窗在作答前取消，下一次安全提交只移除该弹窗。** 例如甲的组队邀请被重连提示覆盖时过期。受理取消后甲不再接受作答。内核按甲的打开身份移除它，保留上层弹窗及其输入、遮罩和结果。甲完成关闭通知和必要清理后交付取消，无需等待重连结束。此规则限于内核处理结果请求取消，业务调用 `self.CloseAsync()` 仍需通过栈顶校验。

| 时点 | 甲的邀请 | 上层重连提示 |
| --- | --- | --- |
| 取消已受理，尚未提交 | 不再接受答案，保留旧的已提交结构 | 正常交互 |
| 下一次可安全提交的批次 | 只移除甲，发出一次关闭通知 | 保持原打开身份和输入，不重复激活 |
| 甲的必要清理完成 | 本次结果以取消结束，不返回 `false` | 可以继续显示 |
| 此后重连关闭 | 不再成为返回目标 | 直接回到仍然有效的下层界面 |

**提交冲突处理。** 按原打开记录处理取消。若上层也在关闭且尚未通过最终复核，重新核对恢复目标，跳过甲。已含甲的批量关闭共用一次移除和清理。若批量关闭撤销，甲的取消仍然有效。已越过截止点的批次不重写，后到的取消进入下一次安全提交。参考[批量返回用例](../tests/UIFramework.Tests/ContainerReturnTests.cs)。

**嵌套确认和排队请求的区别。** [Unity 设置页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L112)在 Modal 中，玩家点击[恢复默认设置](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/SettingsView.cs#L26)时，`ShowDialogAsync` 可以在设置上方发起确认。后台用 `EnqueueDialogAsync` 提交的邀请继续等待。两者即使都使用 `Views.Confirm`，尚未显示的邀请也不占用该定义。

| 同一 Modal 容器的状态 | 排队邀请的处理 |
| --- | --- |
| 设置中打开确认，答复后回到设置 | 继续等待，设置页还在 |
| 甲在重连提示下方过期，甲已移除并交付取消 | 乙继续等待，保留重连提示的输入 |
| 最后一个弹窗已移除，必要清理和结果交付尚未完成 | 继续等待，不创建新窗口 |
| 前一请求已交付，已有新窗口开始打开 | 继续等待新窗口关闭 |
| 容器空闲，队首请求仍有效 | 只启动队首，其余按顺序等待 |
| 轮到之前邀请过期 | 只取消这条邀请，不生成玩家答复 |

**空闲检查时点。** [Unity 购买页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L133)本身是弹窗，[购买确认结束](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L38)时它仍在栈内。[Godot 任务领奖](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L331)则先关任务详情，再在[同一个 Modal 容器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L283)打开奖励。若任务详情是最后一层，两个操作之间栈会短暂为空。交付关闭结果后，本批直接等待者可将奖励请求入队。下一次调度先处理已收到的直接请求，再复核待显示队首。奖励优先，邀请继续等待。若业务另行等待网络，框架不为尚未发起的奖励请求预留容器。

[Godot 任务与成就](../Demo/Godot/Scripts/ClientModals.cs)的 `GoalDetails.ClaimAsync` 直接等待 `this.CloseAsync()` 后打开奖励。同一容器中的退出确认使用 `ShowDialogAsync`，测试模拟到达的邀请使用 `EnqueueDialogAsync`。这两个问题共用 `ClientQuestion` 定义。页面在 `OnActivated` 中选择原生按钮。

**其他项目如何判断重复请求。** 以下是公开源码中的不同做法。它们适用的对象不同，无法据此推断哪一种占多数。

| 项目 | 判断依据与处理方式 |
| --- | --- |
| [Unciv 弹窗](https://github.com/yairm210/Unciv/blob/master/core/src/com/unciv/ui/popups/Popup.kt#L181-L245) | 默认逐个显示。每次[覆盖存档](https://github.com/yairm210/Unciv/blob/master/core/src/com/unciv/ui/screens/savescreens/SaveGameScreen.kt#L140-L144)分别捕获自己的目标文件 |
| [OpenTTD 确认窗口](https://github.com/OpenTTD/OpenTTD/blob/master/src/misc_gui.cpp#L1119-L1135) | 父窗口与回调都相同时替换旧询问。[旧回调收到 `false`](https://github.com/OpenTTD/OpenTTD/blob/master/src/misc_gui.cpp#L1011-L1015)。这与本框架区分未作答和玩家否决的约定不同 |
| [Material Design in XAML 的 DialogHost](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit/blob/master/src/MaterialDesignThemes.Wpf/DialogHost.cs#L268-L292) | 同一个宿主已有弹窗时，第二次显示请求以 `InvalidOperationException` 失败 |
| [Chromium 权限询问](https://github.com/chromium/chromium/blob/main/components/permissions/permission_request.cc#L56-L62) | 校验权限类型、请求来源、嵌入来源等条件后，再把[同一决定交给匹配请求](https://github.com/chromium/chromium/blob/main/components/permissions/permission_request_manager.cc#L1627-L1657) |

### 47.6 容器调度与父子操作

#### 操作调度与提交顺序

**Panel 不同窗口独立调度，同一窗口串行执行。** 两张装备对比卡使用相同的 View 类型，仍是两个窗口。先请求关闭 A、再请求关闭 B 时，B 可以先完成退出并提交。针对 A 的隐藏、显示与关闭按受理顺序执行。

**调度提案。** 内核按入队顺序分配请求。Panel 按打开身份排队，单实例按定义串行，轮到创建才预留。Stack、Tab、Modal 各自在容器内依次改变历史、选中项或模态层级。弹窗等待玩家作答期间让出结构操作队列，排队的提问在所属 Modal 容器空闲后才参与结构调度。

**层级顺序提案。** 按受理顺序安排新开窗口的层级，转场结束时依据仍存活的窗口及其相对顺序恢复层级。若 A、B 是仅有的两个子窗口，B 记录的原索引为 1，A 先移除后，按 [Unity 现有逻辑](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UIElement.cs#L71)恢复索引 1 会越界。这是独立调度沿用旧算法时的风险推演，应纳入并发关闭验证。

#### 父页关闭与子操作取消

**父级关闭优先，立即取消仍在准备的子操作。** 父页开始关闭时，撤销子树中尚在准备的切换，保留最后一次已提交的页面状态。玩家从装备页请求切换到材料页，如果材料页还在准备，商店直接从装备页退出。关闭失败或取消时，装备页恢复交互，已取消的切换不会自动重启。

**取消与清理提案。** 仅入队、排队等待或启动前取消的父页关闭都不影响子操作。内核启动父页关闭后，未提交的子操作立即失去提交资格，停止启动后续工作，向调用方报告取消。无法中断的加载结果只参与清理。父页可以推进退出，各任务仍观察自己的清理和异常。已取消的材料页不会触发进入或激活通知。任务取消不代表资源已全部释放。

**适用范围。** 此处讨论的是已通过输入保护或由业务代码发起的正常关闭。[Godot 输入测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.TabInputTests.cs#L104)覆盖切换期间拦截关闭按钮和 Esc，[销毁测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.TabInputTests.cs#L173)覆盖强制销毁时取消切换。

#### 父页退出时取消子转场

**取消正在播放且尚未提交的子转场，恢复已提交状态后退出父页。** 父页开始关闭时，先取消子转场并请求停止。等待子转场停止写入、项目完成必要的表现清理，内核恢复已提交的结构状态，再播放父页退出动画。停止可能跨帧，期间保持关联区域的输入保护。

**父子容器可以混用两种入口。** 强类型或注册式商店打开期间，子栈可以通过任一入口开始进入详情页。内核启动关闭商店时，取消该子树尚未提交的请求，等播放停写后再让商店进入缓存。旧详情页的回执不能修改重新打开的商店。关闭开始前已提交的子页仍可保留，其他窗口的请求照常推进。

**移除前统一检查。** 关闭面板、从详情返回背包和移除过期邀请都可能让窗口进入缓存。最终校验的回调可以改变本次要移除的窗口。容器确定移除范围，内核在提交前对范围内的每个窗口执行同一项检查。若子页仍能写入，等待它停写并回滚，收到回执后重新核对，已完成的退场不重播。只有通过检查才可提交移除、通知关闭、回收实例和交付结果。其他容器的独立操作照常推进。

**商店示例。** 从装备切到材料的动画播放到一半，当前选中项仍是装备。取消时，框架恢复受它管理的显隐、层级和输入范围。项目自行恢复动画改动的材质。材料页不发进入或激活通知。若父页退出失败，装备页恢复交互。

**清理边界。** 每一方只释放自己持有的临时资源。[Godot 商店转场](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientTransitions.cs#L141)由项目恢复原材质并释放临时材质。父页应等这些写入完成后再采集退场起始画面。底层结构或输入状态无法可靠恢复时，按已有故障隔离规则停止当前 UIContext。

#### 转场驱动

**内核统一调度，支持原生动画自主播放。** Core 统一安排启动、取消、收尾与提交。内置效果和项目的进度回调由内核推进。项目的异步播放方法与引擎原生播放器可自行推进，向内核报告结果。项目决定原生动画最终保留或还原哪些控件属性。时长和曲线放在动画资源或可编辑配置中。

| 示例 | 谁推进进度 | 项目或适配器的工作 |
| --- | --- | --- |
| 淡入、平移等内置效果 | 内核逐帧计算各自进度 | 根据进度更新透明度、位置等属性 |
| 背包图标飞至详情页 | 内核按配置计算进度 | 项目在 `Process` 中更新图标的位置与大小 |
| 项目已有的异步演出 | 项目播放器 | `PlayAsync` 返回 `Task`，响应取消，停写后结束 |
| [Unity 奖励页 Timeline](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/RewardView.cs#L28)采用手动播放 | 内核提供本帧时间 | [按时间求值](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/TimelineTransitions.cs#L70)，检查播放状态，解除事件订阅并还原适配器修改的播放设置 |
| [Godot 演出](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModals.cs#L50)使用 AnimationPlayer 自主播放 | 引擎播放器推进 | 启动、确认停止、报告结束或失败，解除事件订阅 |

**驱动顺序提案。** 每段动画只由一方推进。先处理销毁、取消和原生播放结果，再按本帧时间更新仍然有效的转场。原生回调只登记结果，选中项和页面历史由内核统一提交。已取消的转场即使收到迟到的完成回调，也不能再次提交。

#### 原生转场提前停止

**业务代码直接停止原生动画，视为正常提前结束。** 当参与页面和播放资源仍然有效、没有操作取消或播放失败时，`Stop()` 正常结束该段动画，无需强制采样终帧。项目自行处理停播后的画面。其余必要条件满足后，内核统一提交目标页面。父页关闭时，先登记子切换已取消，再停止播放器，避免停止回调误提交子页面。

**两端对齐。** [Unity Timeline 的设计修订](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/design-decisions.md?plain=1#L2104)和[测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Tests/UnityTimelineTests.cs#L69)支持主动停止后正常结束。[现有指南](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/site/manual/timeline-animation.md?plain=1#L41)仍写外部停止会报错，[Godot 测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.Tests.cs#L402)也要求直接停止后失败。重写时统一更新适配器、测试及双语说明。仅凭停止信号无法识别其他脚本误停，检测到的播放故障仍需报告。

| 装备切换到材料时发生的事 | 页面结果 | 调用方看到的结果 |
| --- | --- | --- |
| 自然播完，或业务直接停止播放器 | 其余条件满足后切到材料 | 成功 |
| 父页关闭导致子切换取消，随后播放器停止 | 恢复装备页后父页退出 | 子切换取消 |
| 播放资产被替换、播放图失效或效果抛错，窗口仍有效 | 记录错误，其他效果继续，满足提交条件后切到材料 | 成功 |
| 目标页面被销毁或框架不能恢复必要的显示状态 | 终止切换，按幸存页面恢复 | 失败或取消 |

### 47.7 批量提交与异常处理

#### 批量提交与生命周期通知

**逐项处理失败，统一发布成功结果。** 同一 `UIContext` 按受理顺序处理已就绪且相容的操作。左栈打开背包，右栈打开装备。如果装备的子控件启用输入时失败且能够恢复，右栈保留原页，背包照常打开。交换请求顺序，结果相同。仍在加载或转场的请求独立等待。统一发布后再派发通知，第一条回调即可查询本帧的最终状态。

**原子性以一次实际操作为界。** 一次 `CloseAllAsync()` 覆盖的强类型与注册式窗口一起关闭或回滚，一次 `PopToAsync(A)` 涉及的历史变更也一起提交或回滚。后续独立打开单独结算。多个请求共用一次实际关闭时，未撤回的请求共同观察该关闭的执行结果，各自的取消规则不变。

**每次已提交操作保留自己的进入、退出事件。** 可见与激活通知只反映整批提交前后的实际变化。例如从物品详情返回背包与打开奖励弹窗同批就绪，背包显示并收到返回完成通知，奖励弹窗接管输入。弹窗关闭后背包才激活。若弹窗仍未就绪，背包正常激活。

**增量计算提案。** [当前状态通知](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UIContext.cs#L100)在普通容器操作中从根节点遍历。[Unity 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/InventoryView.cs#L39)激活时会遍历物品刷新。合并受影响子树，自上而下计算有效状态，按差异更新原生控件。模态归属改变时纳入受影响的背景。验证节点访问、原生状态写入、通知次数和分配成本。

**派发次序提案。** 失活和隐藏先通知子节点，显示和激活先通知父节点，再按请求受理顺序逐项通知退出与进入。同批内的退出、进入顺序已确定，不受准备回执到达顺序影响。每条通知记录来源操作和目标。通知期间受理的结构请求进入后续批次，完成本批通知前不推进下一次结构操作。真正关闭的每次打开各收到一次 `OnClose()`，与是否发生显隐变化分开记录。先发布一致状态，再在通知阶段触发本次打开的取消信号和关闭回调。

#### 生命周期通知与失败处理

**提交后按回调隔离异常。** 页面自身的回调和每个注册处理器分别调用。一个回调抛错，按顺序继续派发同一操作和其他操作的剩余通知。每次应发的通知对每位接收者只尝试一次，已提交状态保持不变。

**同步用户通知只记日志。** 背包从装备切到材料，材料页的 `OnEntered` 抛错时，内核在该回调边界将原始异常交给 `UIContext.Report`，经 `IUILog.Exception` 送到宿主。Unity 默认调用 `Debug.LogException`，Godot 默认调用 `GD.PushError`。当帧继续调用材料页的下一位处理器和设置页的通知，无需中断、重试或保存派发位置。通知错误不改变操作结果。必要清理仍须完成，其失败按原异常契约传播。阶段 1 先在内部内核验证，迁移公开入口时同步改写 [LifecycleTests](../tests/UIFramework.Tests/LifecycleTests.cs) 中等待者收到通知异常的旧断言。

**取消回调与取消结果分开处理。** 框架取消操作令牌时，项目通过 `CancellationToken.Register` 登记的回调可能抛错。记录原始回调异常，继续取消、清理和调度其他请求。正常的请求取消仍不记错误，调用方观察到取消结果。

**提交前的必要准备。** 必须成功的逻辑放在初始化或进入、退出准备阶段。这些步骤或首显所需内容失败时，停止本次操作，恢复仍存活的原页结构，清理临时对象。该操作不发布进入或退出完成通知。可选转场的异常单独处理。

#### 原生状态写入失败的处理

**架构预防优先，无法可靠恢复时停止当前 UIContext 的结构操作。** 用对象生命周期、本次打开身份、主线程调度和稳定层级关系减少无效写入。原生状态写入失败但能够恢复上一稳定状态时，本次请求以原异常结束，后续操作可继续。

**已有用例。** 外部代码提前销毁未绑定生命周期的控件，逻辑节点仍存活。[Unity 测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Tests/UnityLifetimeTests.cs#L168)和 [Godot 测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.LifetimeTests.cs#L153)覆盖了清理时抛出原始 `ObjectDisposedException`。宿主已确认的场景卸载按正常生命周期处理。

**提交中途的推演。** 例如已更改页面显隐，写入[原生交互状态](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UIElement.cs#L58)时宿主报告失败，相关对象已无法恢复原状态。此时无法保证背景输入仍被正确隔离。需用可控适配器注入不可恢复故障。项目在 `OnActivated` 中自行设置焦点发生异常，属于提交后的回调失败，按回调隔离。

**写入与回滚。** 强类型和注册式操作均在发布前写入必要的原生状态，包括子节点的显隐和交互。按操作复用写入记录，调用适配器前登记先前状态。设置器即使先修改再抛错，也从该笔起逆序恢复本次操作，继续尝试其余恢复项。恢复包含受影响的挂载、层级、显隐和交互。恢复成功后保留原选择，不发该操作的成功通知，其他操作继续。项目回调产生的外部副作用由项目负责。

**统一发布。** 历史记录、当前页、激活状态和输入归属只反映成功的操作。若打开弹窗失败并恢复，同帧成功打开的背包按实际存活的弹窗确定能否交互。发布逻辑状态时不重复调用原生显隐或交互设置器。写入异常只记录一次，失败请求在必要清理结束后收到原始异常。回滚与清理的额外错误通过 `UIFailure.GetSecondaryExceptions` 查询。

**停止范围。** 同一 UIContext 共享模态输入范围与页面层级，[模态输入更新](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UIContext.cs#L167)可能再次访问故障子树。无法恢复时，终止该上下文内尚未完成的结构变更，让等待者收到失败，拒绝后续结构请求。保留必要的清理与销毁能力，由宿主重建。其他独立 UIContext 继续运行。普通业务回调异常按回调隔离。

#### 普通取消的截止点与提交期间的同步回调

**整批最终复核通过后、首笔最终写入前截止普通取消。** 从装备切到材料时，准备、转场和整组转场清理仍可取消。最终复核确认本批候选、父级、打开身份和原生对象仍有效。通过后整批一起截止，后续普通取消不能撤销其中尚未写入的另一项。即使无需原生写入，也在同一逻辑边界截止。

**统一发布。** [现有 Tab](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L529)先更改 `CurrentName`，再应用两页状态。[写入过程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/UINode.cs#L276)可能同步调用适配器代码和 `OnApplyState`。新版发布前，框架对已提交状态的查询仍返回上批结果。原生控件本身可能处于变化中。统一发布各项必要写入均已成功的操作。此时才恢复符合条件的输入，不在取消截止时提前解锁。

| UI 线程识别到普通取消的时机 | 从装备切到材料的结果 |
| --- | --- |
| 准备、转场、整组清理及最终复核通过前 | 取消切换，清理临时内容，保留装备页。材料页不发布进入通知 |
| 整批通过最终复核，首笔写入前或写入途中 | 继续本批。若写入成功，统一发布材料页。迟到取消不改变本次结果 |
| 已发布，仍在通知或清理 | 保留材料页。同步通知错误只记日志，必要清理失败仍由本次操作传播 |

**与其他事件的关系。** 外部结果仍每帧固定收集一次。父页关闭优先取消仍处于准备或转场中的子操作。最终校验报告其他页面的错误时，日志回调也可能取消被覆盖的弹窗。等这些回调返回后再检查过期弹窗。用同一次过期判断决定是否撤销子操作和移除弹窗。此后到达的取消信号留给下一次宿主处理。子页仍在写入时暂缓这次弹窗提交，待其结束后重新核对连带取消，不重播上层退场。子页停写前不得移除、缓存弹窗或交付问答结果。若等待期间上层返回被取消，下层邀请仍由自己的过期请求负责移除和交付。独立移除时若原生写入失败，销毁已过期的实例，清理后向等待方传播原始异常。最终写入期间收到的关闭请求只入队，下一帧再调度。本批照常恢复交互，不递归提交。原生对象失效和写入失败仍走故障处理路径。已接受的弹窗答案沿用作答时点规则。

#### 结构提交与异步清理

**状态提交并完成通知后，容器允许下一次结构操作开始。** 提交时恢复符合条件的交互，通知结束后解除结构操作的串行限制。原关闭操作等待必要的界面清理，仍在运行的普通 View 事件与 MVVM 命令独立收尾。重开时若旧实例仍在使用中，新请求可以创建其他实例，旧操作继续独立收尾。

**从背包返回大厅，再打开商店。** [当前 Stack 返回逻辑](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L459)先移除历史并更新交互，[现有测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/WindowStackTests.cs#L262)覆盖了已返回但任务尚未完成的状态。新内核允许商店在背包异步清理期间打开。

**清理隔离提案。** 在提交时确定缓存实例和共享遮罩的归属。旧页退出活动树，停用输入和绑定。原操作只释放自己仍持有的资源，不能再次解锁输入或移除新页面。销毁整个上下文时等待未完成的清理。

**任务完成顺序可能变化。** 商店打开任务可能先于返回任务完成。背包清理失败由原返回任务传播，商店保持已提交的状态。业务需要严格先后时可依次 `await` 两个操作。

#### 关闭结果与业务回调独立收尾

**必要的界面清理完成后交付关闭结果。** 关闭需等待转场停止写入、整组清理、状态提交、生命周期通知和必要的界面清理。普通 View 的异步事件和 MVVM 命令独立收尾。无论业务回调是否发起本次关闭、是否直接或间接等待关闭、能否及时响应取消，都不作为交付关闭结果的前提。

**多个回调可以等同一次关闭。** [对比卡自行关闭](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/CompareView.cs#L32)与[返回时统一关闭](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L280)可能指向同一张卡。若沿用[按调用链识别发起者](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/CommandExecution.cs#L20)和[等待其余命令](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.cs#L234)的做法，后加入的独立命令也可能在等待该次关闭。新版只执行一次退场和必要清理，独立交付关闭结果，避免互相等待。

| 时点 | 窗口与交互 | 仍在执行的回调及资源 |
| --- | --- | --- |
| 关闭尚可取消 | 本次打开仍有效，按操作范围保护输入 | 尚不能认定页面已关闭 |
| 关闭已提交 | 本次打开结束，停用原输入和绑定。通知阶段取消已创建的 `OpenLifetime` 并调用 `OnClose()` | 旧回调不能通过原打开引用修改重开的页面 |
| 通知和必要的界面清理完成 | `CloseAsync` 交付本次成功或原始失败 | 即使有后台业务未完成，关闭也能交付。旧实例忙时，重开使用新实例 |
| 最后一个资源使用者结束 | 后续打开的状态不受影响 | 释放已无归属的自有资源。仍归休眠缓存的资源留待复用或清除缓存 |

**错误各自归属。** 同步通知失败只记日志，必要界面清理失败由原关闭操作传播。业务回调失败由原操作和框架的任务观察路径负责。延后释放失败需由运行时记录并传播，不能改写已经交付的 `CloseAsync`，也不能记到后来打开的窗口上。可参照[自关闭后命令及 VM 释放均失败](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L460)验证原始异常和其余错误。宿主停机仍要观察未结算的清理。

**避免长期保留已结束任务。** [现有绑定作用域](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.cs#L208)为清理传播保留失败和取消任务，[现有测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L372)要求观察后在销毁时再次收到原异常。新版建议将任务观察交给独立于页面寿命的运行时，结果交付和错误传播完成后移除活动追踪，避免长寿命页面累计整段任务历史。由调用方持有的 `UIOperation` 仍可重复读取原结果。

### 47.8 UIOperation 与当帧恢复

#### 窗口操作交付与当帧恢复

**直接 `await` 的当帧保证。** 框架窗口操作采用专用可等待类型。UI 线程直接等待尚未完成的操作时，在该操作交付结果的同一帧、普通绑定刷新前，框架恢复业务代码，直至下一次真正挂起或方法结束。成功、失败和取消都按这一顺序交付。已交付的操作在稍后等待时直接读取结果。

**结构提交与结果交付可以跨帧。** 通知结束后放行容器。操作仍需等待自身必要清理，清理完成的那一批才交付。未完成的清理不会阻塞其他已完成项。交付不依赖是否启用 MVVM，也不要求本帧有结构提交。外部回执每帧仍只收集一次。

**同一份 `UIOperation` 支持多次等待。** 每个已登记的等待者在交付帧恢复一次。交付后再等可立即读取原结果、原始失败或取消。引入带结果窗口时，泛型版本沿用这个约定。

**先用简单的完成记录。** 待交付的操作持有结果和直接等待者。交付时先确定本批所有已就绪的结果，分离等待者，再逐个恢复。回收调度数据时清除临时引用，保留调用方仍可读取的结果。无需为全部操作规定统一池或结构体布局。

| 从装备切到材料 | 内核与业务代码 |
| --- | --- |
| 入场动画开始前 | 目标子树已同步首显内容和必要布局，不依赖 `await` 后的代码 |
| 第 N 帧提交并完成通知 | `Current` 切到材料。若必要清理也结束，本帧交付结果 |
| 交付当帧 | `await Tabs.SwitchAsync("材料")` 后同步写入选中物品。若再次请求打开详情，只入队，下一帧调度时才保护输入 |
| 当帧绘制前 | 处理选中状态引起的可见绑定变化。详情最早下一帧提交 |
| 若必要清理到第 N+2 帧才被内核确认 | 等待者在第 N+2 帧恢复。交付属于原操作，业务读取的是此时已提交的状态 |

**保证范围。** 在 UI 线程直接等待框架操作，业务在交付帧恢复到下一次挂起或返回。直接转发该操作保留保证。外层 `Task` 和外部任务有自己的调度规则，等待它们的调用方没有相同的帧时序保证。

**自关闭与停机。** [自关闭命令测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/RuntimeTests.cs#L420)中，按钮命令等待自己的窗口关闭。交付关闭结果不能等待该命令结束，命令仍在使用的资源由框架延后释放。宿主停止驱动时，关闭流程仍须结算剩余等待者。上下文开始销毁后拒绝新结构请求，宿主继续转交必要清理的回执。最后一项回执在 UI 线程送达即可完成清理与交付，无需额外的普通帧。

#### 普通 C# 业务方法

**直接使用 `Task`。** 页面方法可以直接等待框架操作。下例在确认框交付答案后决定是否打开奖励页，容器引用由项目提供。回调返回的任务由事件绑定观察，异常仍归原任务。

```csharp
private async Task ShowRewardAsync()
{
    if (await dialogs.ShowDialogAsync(Views.Confirm, message))
        await dialogs.OpenAsync(Views.Reward, reward);
}
```

**按需扩展。** 先用轻量等待器满足直接等待和重复读取。外部服务保持原有任务接口，宿主负责把完成信号带回 UI 线程。出现必须对组合结果或外部任务也保证交付帧的实际场景时，再评估自定义异步方法生成器、`UIOperation.WhenAll` 或通用任务转换。

#### UIOperation · 多次等待与高频路径零分配目标

**保留原生多次等待，高频路径以零托管分配为目标。** 调用方可以直接保存操作、登记多个直接等待者或在完成后再次等待。完成结果独立于可回收的调度槽位。预热后、工作集稳定且容量足够时，按帧或按次记录框架新增的托管字节。业务、引擎、异步首次挂起和扩容成本另计，仍需报告全流程数据。以下为设计目标。[内部 Tab 回放](kernel-rewrite-plan.md#阶段-1-首个内部里程碑)及[单线程复验](kernel-rewrite-plan.md#阶段-1-单线程边界验证)已测部分路径，公开入口仍待验证。

| 测量范围 | 验收目标 |
| --- | --- |
| 空闲帧、固定数量未完成的操作、转场逐帧推进 | 预热后调度器每帧新增 0 B |
| 转发已有操作、同步成功、重复读取已成功交付的结果 | 每次操作框架新增 0 B |
| 新建跨帧操作及其完成记录 | 先保证重复等待安全，记录每次创建和首次挂起的分配 |
| 多等待者、取消和异常 | 分别记录临时存储和错误信息的成本 |

**完成回调。** 操作完成前登记的 `OnCompleted` 回调按登记顺序逐个执行。若某次回调同步抛错，框架通过 `UIContext.Report` 记录原始异常，继续交付给其他等待者和同批操作。操作本身的结果、取消或失败保持不变。操作完成后手动登记的回调立即执行，异常直接返回给调用方。

**完成记录的寿命。** `var saved = op` 保留操作后，框架无法知道业务何时会对副本再次 `await`。不能在首次读取结果时复用其底层完成记录。版本号能够识别失效记录，无法还原被覆盖的旧结果。可优先回收调度槽位和已结束的等待节点。参考 [.NET 关于池化来源与重复等待的说明](https://devblogs.microsoft.com/dotnet/understanding-the-whys-whats-and-whens-of-valuetask/)。

#### 并行等待多个窗口

同一 UI 线程可先发起两张对比卡的关闭，再分别等待结果。不同卡可以在不同帧完成。项目若需统一观察多个业务任务，可在普通 C# 方法里直接等待各自的操作，再用 `Task.WhenAll` 观察这些方法返回的任务。组合任务不享有直接等待的帧保证。即使一项失败，也要观察其余结果。

### 47.9 打开身份与关闭行为

#### 同一窗口的定向关闭与取消等待

**每次调用有自己的结果，同一次打开只关闭一次。** 卡片按钮和批量关闭入口都能指定同一张卡。各次 `CloseAsync` 调用独立入队，分别保留令牌和结果。内核按打开身份识别重复关闭，退场、关闭通知和必要清理各执行一次。重复等待同一个返回值只读取该次请求的结果。

**令牌撤回对应请求。** 关闭启动后仍遵守第 47.7 节的取消截止点。每次调用有自己的取消资格。最后一条有效请求撤回时，内核要求转场停止，确认停止写入后撤回临时表现并恢复交互。保留原打开身份及 `OpenLifetime`，不触发 `OnClose()`。截止后继续完成提交与清理，向未撤回的请求交付真实结果。

| A、B 请求关闭同一次打开 | 结果 |
| --- | --- |
| 启动前 A、B 都取消 | 两条请求分别取消。无退场、输入变化或关闭通知 |
| 退场中只有 A 取消 | A 收到取消，B 继续等待同一次退场。先后次序不影响结果 |
| 退场中 A、B 都在截止前取消 | 撤回退场，保留窗口。只有一条请求且被撤回时也如此 |
| A、B 取消时，同一批还有有效的 C 请求关闭原窗口 | C 仍要求关闭，沿用原退场。A、B 各自收到取消 |
| 提交后仍在必要清理时，内核调度到同一目标的新关闭 | 等待该次清理，保留成功或原始错误 |
| 原关闭已成功结束，又请求关闭原引用 | 目标已满足，内核交付成功。即使同一实例已经重开，也不影响新窗口 |

**等待与请求分开。** 省略 `await` 或停止观察结果不会撤回请求。`WaitForCloseAsync(token)` 只观察打开会话，取消它只结束这次等待。对已接受答案或取消的弹窗，框架仍须完成第 47.5 节规定的关闭和清理。

**释放与依赖。** 及时移除已结束的等待、令牌注册和临时引用。无目标返回依赖实际结构结果。复用已有关闭也要检查框架可见的循环等待。外部任务内部的依赖由项目负责。

#### 返回和定向关闭重叠

同一 Modal 从底到顶为 A → B → C。三条请求可以一起入队，也可以在返回动画期间追加后两条。下面假设三条请求都已进入内核调度范围。

```csharp
var returning = modals.CloseToAsync(a, returnToken);
var closeB = b.CloseAsync(bToken);
var closeC = c.CloseAsync(cToken);
```

**提交前按仍有效的请求重算范围。** 返回负责移除 A 上方的 B 和 C。后两条请求各自只要求移除指定的窗口。每条请求都可以独立撤回。撤回返回请求后，内核保留仍有效的定向关闭。

| 最终复核前撤回的请求 | 最终历史 | 结果 |
| --- | --- | --- |
| 无 | A | 三条请求成功。B、C 各关闭一次 |
| 仅关闭 B | A | 返回仍要求移除 B、C。关闭 B 的请求报告取消 |
| 仅返回 | A | 关闭 B 和 C 的请求都有效，共同覆盖从栈顶开始的两层 |
| 返回和关闭 B | A → B | 前两条请求取消，只有 C 关闭。B 保留原打开身份并恢复到顶层，不发 `OnClose()` |
| 全部 | A → B → C | 三条请求都取消，撤回临时表现，C 保持在顶层 |

**执行范围。** 内核按入队顺序检查同一容器内正在执行的返回和本批连续的定向关闭。遇到打开或其他导航即停止合并。先按打开身份核对移除范围能否从栈顶连续覆盖，再复核存活目标和子操作。若只剩关闭 B 而 C 仍在顶层，沿用 Modal 的顶层约束，拒绝关闭 B，保留 C。已作答的弹窗和独立过期清理仍按第 47.5 节处理。

**转场与恢复。** 处理取消时，只复核受影响的操作。范围不变时继续原退场。若从返回 A 改为仅关闭 C，先请求停止旧播放并等待其停止写入，撤回旧的临时表现，按 B 为恢复目标重新准备。旧播放回执不能发布旧范围。必要时延后这次提交，其他容器照常推进。最终复核通过后遵循第 47.7 节的截止点。

#### 跨层返回期间的外部销毁

**已确认。** 栈为 A → B → C 时，注册式和强类型 `PopToAsync(A)` 都以 A 的原打开记录为目标。调用时目标已失效或属于其他栈，请求报错。调用时有效的 A 在入队后被引擎销毁，即使尚未到第一次 Tick 或仍在排队，也取消这次返回。`CloseAsync` 等业务请求仍由内核排队调度。

| 返回执行中发生的事件 | 处理 |
| --- | --- |
| 中间页 B 销毁 | 移除 B 的记录，继续原来的 C → A 转场。最终复核和提交只处理仍存活的页面，不重复通知或释放 B。成功后栈中只剩 A，恢复交互 |
| 源页 C 销毁 | 按剩余历史重新判断如何返回原 A。若 A 已是栈顶，返回成功 |
| 目标 A 或容器销毁，或调用方在取消截止前撤回请求 | 取消返回，不改选同类型的其他页面 |

返回按第 47.7 节作为一次操作提交。回滚只恢复幸存的页面。

#### 打开引用与实例复用

**`OpenAsync` 和 `PushAsync` 返回代表本次打开的独立引用。** 返回类型为 `UIOperation<WindowRef<TView>>`。窗口 View 通过 `Self` 获取代表本次打开的引用。业务直接在该引用上请求操作，例如 `await window.HideAsync()`。调用页面业务方法时通过 `window.View` 访问具体实例。`ShowDialogAsync` 继续交付玩家答案。

**操作、打开和实例分别标识。** 再次等待原操作得到同一次打开的引用。隐藏和覆盖保留打开身份。关闭提交结束本次打开，即使缓存重开复用同一个 View，新引用也与旧引用不同。旧结果只能指向原来那次打开，不能借此访问或操作重开的页面。

| 过程 | 打开记录 | 实例与可用性 |
| --- | --- | --- |
| 首次打开 A | 创建记录 A | 取得实例 V，提交后可由 A 访问 |
| 隐藏后显示，或被覆盖后返回 | 沿用记录 A | 仍是实例 V，交互由当前状态决定 |
| 关闭 A 已提交，仍在清理 | 记录 A 已结束 | A 不再提供 View 访问。必要清理由原操作继续 |
| 空闲缓存重开为 B | 创建记录 B | 可以复用实例 V。A 的旧请求和之后发起的旧引用操作都不能影响 B |
| 再次等待 A 的打开操作 | 仍得到记录 A 的引用 | 保持已结束，不重新打开或取得 B 的实例 |

**存储与校验提案。** `WindowRef<TView>` 设计为引用稳定 `OpenEntry` 的只读结构体，按打开记录判断相等。入队时保留打开身份，调度时核对所属容器及身份，提交前复核。跨容器或无效引用报错。已结束的引用不能再取得 `.View`，以它发起隐藏、显示或指定返回时操作失败。同一容器重复关闭已成功关闭的原引用时按目标已满足处理。打开记录可保留容器身份标记用于核对归属，避免长期持有容器。关闭提交时撤销访问权，待原操作取得必要的清理资源后，解除旧记录对实例、容器和参数的强引用。业务另存裸 View 后直接调用其方法，框架无法拦截。

**原实现对照。** [当前关闭逻辑](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L35)在受理时读取实例的打开记录，可以保护[重开前已排队的请求](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/OperationQueueTests.cs#L95)。旧引用在重开后才发起的请求此前依赖[业务自行校验](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/docs/design-decisions.md?plain=1#L2208)。新版在取得打开结果时就确定目标，覆盖两种时序。

#### Panel 原位更新单实例窗口参数

**换参时暂停新输入。** 详情从盾牌切到剑时，`Parameters` 可以先指向剑，展示绑定在提交前仍跟随盾牌。为避免一次购买或编辑作用于错误的物品，从受理换参到提交或回滚，该窗口及其子控件拒绝新输入。成功后由剑接收输入，失败或取消后由盾牌继续接收。已有保护仍然有效，期间的点击不排队补发。

**复用当前 View。** 物品详情仍打开时，从物品 1001 切换到 1002，沿用同一实例、同一次打开和同一份 `OpenLifetime`。两次 `OpenAsync` 成功后返回的 `WindowRef<ItemView>` 指向同一个 `Self`，任一引用都能关闭当前详情。更新内容无需创建第二个 View、重播入场或调用 `OnClose()`。

**参数交付与打开分开。** 带参 View 在首次打开和后续更新时都通过 `OnSetArgs(TArgs args)` 处理参数。`OnOpen()` 只在每次新打开时执行一次。业务只需要根据参数显示内容时，可以只实现 `OnSetArgs`。

**已确认的调用顺序。** 沿用 [Core](../src/UIFramework.Core/IUINode.cs#L39)、[Unity](../src/UIFramework.Unity/Runtime/UINode.cs#L112) 和 [Godot](../src/UIFramework.Godot/UINode.cs#L109) 已有的只读属性 `TArgs Parameters`。框架先写入本次参数，再调用 `OnSetArgs`。新打开时紧接着调用 `OnOpen()`。它可以直接读取 `Parameters` 和 `OnSetArgs` 已同步设置的状态。

| 玩家操作 | 内核调度后的执行顺序 |
| --- | --- |
| 首次调用 `windows.OpenAsync(Views.Item, 1001)` | 新实例执行 `OnCreate()`。建立打开身份，写入 `Parameters = 1001`，依次调用 `OnSetArgs(1001)`、`OnOpen()`。准备好首显内容和布局，有入场转场时等整组播放和清理结束再提交。 |
| 详情仍显示时调用 `windows.OpenAsync(Views.Item, 1002)` | 轮到请求执行时，在原实例上写入 `Parameters = 1002`，只调用 `OnSetArgs(1002)`。完成这次准备和结果应用后交付原打开引用。 |
| 通过按钮或外部引用关闭 | 保护输入，完成可选退场转场及其清理。关闭提交后取消 `OpenLifetime`，再调用一次 `OnClose()`。 |

**更新失败与迟到数据。** 同一个窗口的请求按受理顺序处理。更新可以登记 `Prepare`。应用前同时核对打开身份和本次准备请求仍然有效，已取消的加载即便在同一个 `Self` 下迟到也不能覆盖新内容。建议更新失败或取消时恢复上次成功的 `Parameters`，不重复派发回调。只结束这次请求，向调用方交付原始异常或取消，窗口仍打开。业务可把控件写入集中到加载成功后的应用函数，框架无法撤销业务已经执行的写入。

#### 重复打开下层单实例

**Stack 自动返回，Modal 要求显式返回。** 未传创建参数的 `PushAsync` 命中栈中已有的下层单实例时，移除其上方的历史，返回原打开引用。未传创建参数的 `OpenAsync` 命中下层单实例弹窗时，请求报错，保留当前弹窗、输入归属和待答结果。确需关闭上层弹窗时，业务直接调用 `CloseToAsync(target)`。

**两端场景。** [Godot 背包测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.FrameworkTests.cs#L22)中，玩家从详情再次进入背包，沿用原背包及选中分类。[Unity 旧测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Tests/ClientFlowTests.cs#L61)中，再打开设置会自动关闭画质弹窗。新版要改成显式返回，避免同一请求意外结束[恢复默认设置确认框](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/SettingsView.cs#L24)。

**其他单实例规则提案。** 按所在容器和注册类型查找。无参定义重复打开当前单实例时返回原打开引用，不重复初始化或播放转场。Panel 内隐藏窗口按显示流程恢复。Stack 和 Modal 对仍打开的单实例重新传创建参数时，沿用[已有约定](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/ContainerSingleTests.cs#L48)拒绝请求。多实例每次新建独立记录。结果弹窗按提问 API 区分拒绝重复和显式排队。

**返回流程提案。** 轮到请求执行时读取已提交历史，解析为新建、沿用当前项、恢复已有项、返回指定位置或拒绝请求。Stack 自动返回与显式 `PopToAsync` 共用同一段准备和提交逻辑。直接记录目标打开身份与待移除范围，避免在同一队列内再次排入并等待 `PopToAsync`。提交前复核原目标和剩余历史，跳过[已被场景销毁的中间页](#跨层返回期间的外部销毁)。

#### 排队期间如何确定操作目标

| 请求类型 | 入队时保留 | 轮到执行时的处理提案 |
| --- | --- | --- |
| 请求打开 `PushAsync`、`OpenAsync` | 注册类型、参数与受理顺序 | 根据此时已提交的历史选择创建、复用、更新参数、返回或报错 |
| `this.CloseAsync()` 关闭自己 | 点击时的打开身份 | 仅处理原目标。先核对已有关闭及返回范围，单独关闭 Modal 时复核顶层，不能误关覆盖它的弹窗 |
| Stack 的 `PopToAsync` | 原目标的打开身份 | 调用时已失效或属于其他栈的引用报错。入队后原目标被引擎销毁则取消返回，不改选新实例 |
| Modal 的 `CloseToAsync` | 原目标的打开身份 | 重新定位原目标，失效时明确报错，不能改用同类型的新实例 |
| 无目标的 `PopAsync`、`CloseCurrentAsync` | 退一层的请求和入队顺序 | 内核确定前序依赖。依赖成立后按当时的顶层退一步。前一项在提交前失败或取消时，这次返回也取消 |

**前一项在提交前失败或取消时，取消依赖它的无目标返回。** 假设大厅上方是背包，业务在打开详情期间排入 `PopAsync()`。按[原来的顶层解析](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L432)和[出队逻辑](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/ContainerOperations.cs#L168)推演，详情加载失败后可能误关背包。新规则也适用于 [Modal 的 `CloseCurrentAsync()`](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L786)。受保护的玩家点击不会排成程序请求。

| 业务依次提交的请求 | 先发生的事 | 后续行为 |
| --- | --- | --- |
| 打开详情 → 返回 → 返回 | 详情加载失败或提交前取消 | 两次返回依次取消，仍在背包。打开请求报告原错误或取消 |
| 打开详情 → 返回 → 返回 | 详情成功提交 | 两次返回分别退到背包、大厅，每次单独提交 |
| 打开详情 → 返回 | 详情已提交，通知或清理抛错 | 返回仍退出详情。同步通知错误只记日志，清理错误由原操作传播 |
| 打开详情 → `PopToAsync(背包引用)` → 返回 | 详情加载失败 | 单独校验背包引用。若已在目标位置则视为成功，随后返回大厅。若背包在排队期间被引擎销毁，指定返回和依赖它的无目标返回都取消 |

**执行提案。** 在同一串行队列内，内核调度时按入队顺序为无目标返回关联尚未确定结构结果的直接前序。多个关闭请求共用一次执行时，返回依赖这次结构执行。若仍有有效请求维持这次关闭，单条请求的取消不影响后续返回。最后一条请求撤回且关闭未提交时，取消依赖它的无目标返回。前序已提交或成功确认无需变更即可解除依赖，通知完成后按队列顺序继续。若前序在提交前失败或取消，沿连续依赖标记取消，逐项释放输入保护，再交付结果。只处理已登记的依赖，遇到独立请求即停止。后续新受理的请求不继承已取消的队尾。结构结果与 `UIOperation` 的最终结果分开保存，避免清理异常触发误取消。

**View 用 `this.CloseAsync()` 关闭自己。** 在 `OnCreate` 中绑定一次按钮。点击时确定当前打开的身份，并将关闭请求入队。外部调用方使用 `window.CloseAsync()`。两处操作都由内核按本次打开的身份调度和清理。

```csharp
protected override void OnCreate()
{
    BindClick(closeButton, () => this.CloseAsync());
}
```

**先等待业务工作时，保存原打开引用。** [选择物品的弹窗](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L282)需要在保存完成后关闭自己。`this.CloseAsync()` 以调用时的打开身份为准。若需要关闭保存开始时的窗口，先取得 `Self`，恢复到 UI 线程后用原引用请求关闭。即使实例已经重开，旧请求也无法关闭新窗口。

```csharp
private async Task SaveAndCloseAsync()
{
    var self = Self;
    await SaveAsync(OpenLifetime); // 项目保存服务在 UI 线程交还结果
    await self.CloseAsync();
}
```

**目标在排队和重开后仍然明确。** A 被 B 覆盖时，A 的 `OpenLifetime` 依然有效。若执行定向关闭时 B 仍在顶层，框架报告 A 当前不能关闭，保留 B。即使复用同一个 View，旧引用也不能指向新打开。无参数的 `PopAsync()`、`CloseCurrentAsync()` 仍表达[全局返回](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L169)，按队列规则处理执行时的顶层，不根据异步调用来源改写目标。需要跨层返回时显式选择返回目标。

#### 关闭、缓存与重开

**默认关闭后销毁实例，项目可以按需启用实例缓存。** 资源预加载仍可独立使用。页面被另一页覆盖时保留在历史中，返回时沿用这次打开。真正关闭会结束本次打开，即使实例进入缓存。

**关闭后缓存的实例进入休眠。** 保留原生实例、ViewModel 和页面局部状态。框架撤销该页及其子树待刷新的展示工作，暂停控件写入、输入回调、列表创建和布局。共享数据及其他界面继续运行。已发起的业务操作仍需观察结果，旧会话不得关闭或改写重开的窗口。清除缓存时释放实例资源。

**先同步，再重开。** 应用新参数与动作，从当前数据来源恢复绑定，核对本次首显依赖。按稳定业务键复用可匹配的行，来源实例变化时重新连接数据和动作。缓存期间的中间变化无需逐条重放。例如背包可保留材料分类，但数量必须反映最新库存。确认框显示新文案，单独等待本次答案。

**完全隐藏且已初始化的页面记录变化，恢复前增量同步。** 对栈中已隐藏的下层页面、已初始化但未选中的 Tab 和通过 Panel 隐藏的窗口，保留本次打开身份和数据变化追踪。隐藏期间暂停后续控件写入、列表创建和布局。尚未初始化的 Tab 首次准备时读取最新数据。仍能看见的模态背景继续刷新，交互按输入归属控制。

**恢复时序提案。** 同一绑定反复变化只记一次，列表变化按当前数据和稳定键核对。恢复时在创建转场前完成必要同步及布局。Godot 的 `ItemPartnerTransition.Create` 会读取背包行图标，需验证隐藏期间排序变化、原行删除和详情意外销毁后直接恢复三条路径。

#### 缓存实例的复用条件

**忙时创建新实例，空闲时复用。** 仅适用于已经关闭且启用了缓存的页面。重开时，如果旧回调或必要清理仍在使用实例，立即开始创建新实例，无需等待旧任务完成。若实例已经空闲，复用原控件和页面局部状态，按本次打开参数同步。创建新实例会增加短期内存占用，旧实例的局部状态不会自动转移。

**缓存归属提案。** 决定为新请求创建实例时，立即撤销旧实例的复用资格。即使新建失败，旧实例也只在回调结束后释放一次。旧操作不能覆盖新缓存或解除新按钮的保护。共享业务数据仍需按物品身份更新。[现有回收流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L127)在等待销毁后写入缓存，允许异步收尾与新请求重叠时需要重新核对归属。

| 示例操作 | 内核行为 |
| --- | --- |
| 在物品 A 详情页发起查询，随后关闭 | 关闭提交后停用 A 的输入与绑定，原回调尚未结束 |
| 打开物品 B 的详情 | A 仍忙，创建新实例 B，独立绑定数据和动作 |
| B 关闭且已经空闲 | B 成为可复用的缓存实例 |
| A 的查询迟到 | 只收尾、释放 A，保留 B 的缓存，清理失败仍可观察 |
| 再次打开物品详情 | 复用空闲的 B，按新的物品参数同步 |

**关窗后仍可继续业务。** [领取目标奖励](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L334)先等待自己的弹窗关闭，再通过仍然有效的容器展示奖励。关闭前取得后续所需数据和容器引用。展示奖励不传原弹窗的 `OpenLifetime`。不要在 `OnClose()` 里直接发奖，返回、取消和其他关闭路径也可能触发它。

### 47.10 模块边界与事件

**MVVM 独立可选，页面按需使用。** 只接入 Core 与目标引擎的基础适配即可管理界面。安装 MVVM 后，普通 View 和绑定 View 可以在同一项目、同一条流程中混用，共用窗口生命周期、输入管理和转场。普通 View 无需声明 ViewModel。

建议用同一个确认框验证两种接入方式。基础项目直接传入文案并等待布尔结果。启用 MVVM 的项目由购买页发起确认，确认框仍只接收文案并返回答案。

**两端的 MVVM 适配器各提供一个默认 ListView。** 使用框架列表的页面通过 MVVM 绑定集合。普通 View 可以直接使用引擎原生列表。只安装 Core 和基础引擎适配器的项目仍能使用容器、生命周期与输入管理。

| 示例 | 页面如何提供内容 | 谁管理条目 |
| --- | --- | --- |
| [Godot 邮件页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L132)直接操作控件 | 页面将邮件信息写入原生按钮 | 页面与引擎 |
| [Godot 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L48)使用集合绑定 | 页面提供物品集合与条目绑定 | ListView 按视口自动复用和补建行控件 |

#### 普通 View 的事件绑定

**基础框架提供事件绑定 API，自动管理订阅、解绑和异步任务。** 普通 View 无需安装 MVVM。比如商店页通过 `BindClick(materialButton, ShowMaterialsAsync)` 关联按钮与业务方法。此处名称为草案。页面只声明点击后要执行的操作，仍可直接使用引擎原生事件。

**普通 View 事件和 MVVM 命令支持同步方法与返回 `Task` 的业务方法。** 基础适配器管理订阅、停用与解绑，观察异步结果并在 UI 线程解除保护。区分预期取消和真实失败，保留原始异常。业务方法内部可以直接等待窗口操作。避免把异步回调绑定为 `async void`。

**直接绑定关闭按钮。** `BindClick` 接受 `Func<UIOperation>`，由框架观察操作并保护输入。使用 `() => this.CloseAsync()` 在点击时解析当前打开的身份。同步和多步业务方法继续使用原有签名。

**解绑、取消与结束是三件事。** 解绑阻止后续事件。请求取消能否让执行中的业务停下，取决于它是否响应取消。业务事件与命令即使已收到取消请求，框架也继续观察其结果并保留尚在使用的自有资源。[分类切换](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L110)等结构操作仍按内核规则处理，父页关闭会取消准备或转场中的子切换。项目自行启动且未交给框架的任务由项目观察。

#### 异步按钮的输入保护

**默认仅保护当前按钮，允许配置范围。** 框架在进入异步回调前保护触发按钮，回调结束前禁止同一绑定再次触发，不把重复点击排队。项目可将范围扩展到相关控件或整个页面。纯同步事件不延长保护。

**阶段 4 已实现的保护范围。** `BindClick` 和 `BindDismiss` 沿用 `protect` 参数。省略时各绑定独立保护，传入 `CreateInputGroup()` 创建的同一组时仅这些绑定互斥，传入 `this` 时保护当前页。示例见第 47.5 节设置页的关闭与返回。

**场景。** [登录页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L67)等资源时，默认保护“继续旅程”按钮即可阻止重复进入。[角色培养](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/HeroView.cs#L37)先扣除资源，再播放战力变化并显示结果。如果培养和换装需要互斥，可将相关按钮放在同一保护范围内。

**按钮与容器分别解除保护。** 容器操作提交时解除该操作的区域保护。按钮的回调若仍在等待，继续保护它自己的范围。回调成功、取消或失败后，按当前业务条件、页面状态和其他输入限制重新判断按钮是否可用。若金币已不足，培养按钮仍然禁用。旧任务结束不得解除新绑定的保护。

### 47.11 Core 的公开 API

**业务直接操作容器。** 项目决定容器的层级与挂载位置，每次打开时选择具体容器。`OpenAsync` 和 `PushAsync` 的等待结果标识本次打开。在引用上直接调用 `HideAsync`、`ShowAsync` 和 `CloseAsync`。跨层返回用 `pages.PopToAsync(window)`。Core 不提供按页面类型自动路由的统一入口。

**保留四种专用容器。** 容器可由项目按需创建和嵌套，名称由项目决定。

- **Panel** 管理可独立显示、隐藏和关闭的窗口，例如同时查看两件装备的对比窗口。
- **Stack** 管理页面历史和返回，例如从大厅进入背包、打开详情，再返回原背包。
- **Modal** 管理模态输入、遮罩和结果等待。`ShowDialogAsync` 可直接嵌套确认，`EnqueueDialogAsync` 等当前 Modal 容器空闲后依次显示。
- **Tab** 管理父页面内互斥显示的子页，例如切换背包的装备和材料分类，或收起活动内容。

#### 公开 API · 强类型窗口定义

**已确定使用显式强类型窗口定义。** 项目用普通 C# 声明 `Window<TView>` 或 `Window<TView, TArgs>`。调用方选择容器并传入定义，编译器据此推断 View 和参数类型。阶段 2 先用手写定义跑通 Panel。启用可选生成器后，调用方式保持一致。

下例使用 Unity 示例的资源地址和整数物品 ID。构造函数写法为草案。`Views` 由项目组织，可以按功能拆分。

```csharp
public static class Views
{
    public static readonly Window<SettingsView> Settings =
        new Window<SettingsView>("UI/Settings");

    public static readonly Window<ItemView, int> Item =
        new Window<ItemView, int>("UI/Item");
}
```

```csharp
await windows.OpenAsync(Views.Settings);
var item = await windows.OpenAsync(Views.Item, 1001);
await item.CloseAsync();
```

**声明和调用分别检查。** 无参定义只适用于无参 View。带参定义必须与 View 接受的参数类型匹配。调用时不能漏传必传参数、传入不兼容的值或给无参窗口额外传入业务参数。资源地址是否有效、加载出的实例是否与声明一致仍由适配器在运行时检查。

**类型约束提案。** 用独立的无参约束和不变的泛型参数约束区分两个重载。现有 [`IParameterizedNode<out TArgs>`](../src/UIFramework.Core/IUINode.cs#L39) 用于读取参数。若只用它约束定义，接受 `string` 的 View 也能被声明为接受 `object`，使错误输入通过编译。约束由基础 View 类型提供，业务页面无需额外声明接口。

**窗口定义和打开引用各有用途。** `Views` 是示例项目的命名。定义供多次请求使用，不持有已打开的实例或指定容器。`bag` 是本次打开返回的 `WindowRef<InventoryView>`，可以作为返回目标。示例中的调用分别发生在不同的交互事件里。

```csharp
// 玩家进入背包
var bag = await pages.PushAsync(Views.Inventory);

// 玩家点击物品
await pages.PushAsync(Views.ItemDetails, itemId);

// 稍后指定返回刚才打开的背包
await pages.PopToAsync(bag);

// 设置页确认是否恢复默认值
bool confirmed = await modals.ShowDialogAsync(Views.Confirm, message);
```

| 业务调用 | 编译时确定的输入 | 直接 `await` 得到的结果 |
| --- | --- | --- |
| `pages.PushAsync(Views.Inventory)` | 无创建参数 | `WindowRef<InventoryView>`，初选分类已就绪 |
| `pages.PushAsync(Views.ItemDetails, itemId)` | 由详情页声明的物品 ID 类型 | `WindowRef<ItemDetailsView>` |
| `windows.OpenAsync(Views.Compare, args)` | 对比卡的创建参数 | `WindowRef<CompareView>` |
| `modals.ShowDialogAsync(Views.Confirm, message)` | `string` 文案 | `bool` 答案，关闭与必要清理成功后交付 |
| `modals.EnqueueDialogAsync(Views.Confirm, message)` | `string` 文案 | 独立的 `bool` 答案，容器空闲且轮到本次提问时才显示 |

**强类型调用。** 定义使用只读的 Core 类型。通过 C# 类型约束分别处理无参、必传参数和带结果弹窗。容器直接返回 `UIOperation` 或 `UIOperation<T>`，保留当帧恢复语义。项目可以按模块组织定义，如 `Lobby.Views.Settings` 和 `Battle.Views.Settings`。同名页面可参考[现有测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/GeneratorTests.cs#L98)。

#### 阶段 3 · 背包、详情与装备对比

**玩家流程。** 在背包切到材料，进入物品详情，再返回时仍停在材料。对比两件装备时可以单独隐藏、显示或关闭其中一张卡。阶段 2 已提供手写定义、单实例 Panel 的带参更新、打开引用和按钮自关。阶段 3 已在同一 UI 线程和帧内核上接入强类型 Stack、按引用显隐、定义选项及嵌入式 Tab 绑定。以下流程不播放转场。

**把实例和缓存选项放在定义上。** 沿用 `Window<TView>` 和 `Window<TView, TArgs>`，在已有的资源和可选工厂参数后追加 `windowMode` 和 `cacheMode`，默认值为 `WindowInstanceMode.Single` 与 `NodeCacheMode.None`。同一容器的同一 View 类型应使用一致的实例策略。示例按 Unity 资源路径书写，Godot 项目使用自己的场景地址。

```csharp
public static class Views
{
    public static readonly Window<InventoryView> Inventory =
        new("UI/Inventory", cacheMode: NodeCacheMode.KeepAlive);

    public static readonly Window<ItemView, int> Item =
        new("UI/Item");

    public static readonly Window<CompareView, int> Compare =
        new("UI/Compare", windowMode: WindowInstanceMode.Multiple);
}
```

**项目持有并直接使用容器。** 以下各段分别由不同的用户动作触发。挂载点来自场景，Unity 使用 `RectTransform`，Godot 使用 `Control`。打开成功交付 `WindowRef<TView>`，其他切换操作交付 `UIOperation` 的完成结果。

```csharp
var pages = await ui.Root.CreateContainerAsync<StackContainerNode>("Pages", pageMount);
var cards = await ui.Root.CreateContainerAsync<PanelContainerNode>("Cards", cardMount);

var bag = await pages.PushAsync(Views.Inventory);
await pages.PushAsync(Views.Item, 1001);
await pages.PopToAsync(bag);

var left = await cards.OpenAsync(Views.Compare, 1001);
var right = await cards.OpenAsync(Views.Compare, 1002);
await left.HideAsync();
await left.ShowAsync();
await right.CloseAsync();
```

**返回与关闭。** 全局返回调用 `pages.PopAsync()`。已打开详情的返回按钮可直接绑定 `() => this.CloseAsync()`，它只在该次打开仍为栈顶时关闭。指定的 `PopToAsync(bag)` 保留背包并退出其上所有页面。若详情在提交前失败，依赖这次进入的无目标返回随之取消，避免误关背包。无参再次进入栈内已有的单实例背包，返回原引用。带参原位更新只用于 Panel，Stack 不默默改写已有历史。

##### 内嵌 Tab 与自定义 View

**已确定自动发现嵌入页。** 在父 View 的 `OnCreate()` 里调用 `BindTabs("Body", initial: "Equipment")`，按 `Body` 的直接子节点名登记现有页面。选择按钮置于外面。重复名称、初选名不存在或缺失挂载点都立即报错。沿用预制体或场景里的控件，不加载或克隆子页。普通分类页无需自定义 View。

**自定义子页。** 在父页的同一次 `OnCreate()` 内，按已发现的名字调用 `tabs.BindView<TView>(name)` 指定可选的 C# 逻辑。名字不存在或同一项重复指定 View 时立即报错。只登记工厂，等父页完成声明后再准备初选页。下例为两个分类都指定 View，也可以只给其中一项指定。

```csharp
public sealed class InventoryView : WindowView
{
    protected override void OnCreate()
    {
        var tabs = BindTabs("Body", initial: "Equipment");
        tabs.BindView<EquipmentView>("Equipment");
        tabs.BindView<MaterialsView>("Materials");

        BindClick("EquipmentButton", () => tabs.SwitchAsync("Equipment"));
        BindClick("MaterialsButton", () => tabs.SwitchAsync("Materials"));
        BindClick("Back", () => this.CloseAsync());
    }
}
```

**初选与切换。** 初选随背包一起准备和提交，父页无需等待子页的正式切换操作。其他子页只在首次请求切换时准备。运行期调用 `SwitchAsync(name)`，通过 `CurrentName` 读取已提交的选中项，`HideAsync()` 收起内容。嵌套初选只等待实际选中的子树。

**子页生命周期。** 自定义页继承 `TabView`，以对应的子节点为控件路径起点。子页由父窗口持有，不分配独立的 `WindowRef`。下例中 `SortEquipment`、`inventory` 和 `DisplayEquipment` 由项目提供。

```csharp
public sealed class EquipmentView : TabView
{
    protected override void OnCreate()
    {
        BindClick("Sort", SortEquipment);
    }

    protected override void OnOpen()
    {
        Prepare(ct => inventory.LoadEquipmentAsync(ct), DisplayEquipment);
    }
}
```

| 玩家操作 | 子页回调顺序 |
| --- | --- |
| 首次打开背包，初选装备 | 父页 `OnCreate` 完成登记，接收可选参数并执行 `OnOpen`。装备页执行 `OnCreate`、`OnOpen`。父页和初选子树的必要准备及布局完成后一起提交，装备页收到 `OnEntered`。材料页尚未初始化。 |
| 首次切换到材料 | 在已有的材料节点上创建并绑定 View，运行 `OnCreate`、`OnOpen`。准备成功后提交切换，装备页收到 `OnExited`，材料页收到 `OnEntered`。准备失败则仍选中装备。 |
| 再次切回装备 | 复用已准备的装备页。退出材料并进入装备，不重新调用 `OnCreate`、`OnOpen` 或 `OnClose`。再次选择当前项不重复派发进入通知。 |
| 真正关闭背包 | 本次打开中成功准备过的子页各收到一次 `OnClose`，包括已隐藏的子页。未使用的子页没有关闭回调。 |
| 从空闲缓存重开背包 | 复用的 View 不重复执行 `OnCreate`。每个子页在这次打开中首次准备时重新执行 `OnOpen`。 |

**进入与激活。** 每次成功切入才调用 `OnEntered`，获得输入时才调用 `OnActivated`。关闭父页会撤销尚未完成的准备，迟到结果不能写入新一轮打开。

##### 缓存与按钮保护

**显示、关闭与缓存。** 返回背包或重新显示对比卡保留原引用和令牌，显示前补齐必要更新。返回保留分类与是否缓存无关。关闭结束本次打开，默认销毁。`KeepAlive` 只允许复用已关闭且空闲的实例，重开会获得新的引用和令牌，旧回调仍占用实例时另建。清理空闲缓存使用 `ui.ClearCacheAsync<TView>()`。

**按钮保护。** 沿用 `BindClick`，接受同步动作、`Func<UIOperation>` 和 `Func<Task>`。普通异步动作默认防止同一按钮重复触发，用 `BindClick("Equip", EquipAsync, protect: this)` 可扩展到当前页。操作只保护相关区域，独立窗口不受牵连。允许业务回调等待自己关闭，旧回调结束不能解除新绑定的保护。

#### 可选工具 · 从 View 生成窗口定义

**两端的工作流。** [Unity 启动代码](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L58)集中注册页面类型、资源路径和实例策略。[Godot 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L12)把资源声明写在 View 上，由[生成器](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Generators/UIResourceGenerator.cs#L14)收集。[Godot 启动代码](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L56)仍单独注册确认框。新版希望省去重复的类型和资源配置。

**启用 Source Generator 后可从 View 生成相同的强类型窗口定义。** 开发者标记可打开的页面，生成器从 View 的类型契约读取创建参数和弹窗结果。项目无需逐项注册窗口。阶段 6 使用带资源地址的标记，编辑器资源关联留待后续。

```csharp
[Window("UI/Item")]
public sealed class ItemDetailsView : WindowView<int>

[Window("UI/Confirm")]
public sealed class ConfirmView : Dialog<string, bool>
```

**使用生成器时，资源由代码或编辑器配置一次。** 代码方式在标记中指定资源地址。后续可视化方案拟只写 `[Window]`，然后在编辑器里关联 Prefab 或场景。参数和结果类型都来自 View 声明。更换资源保留原有的业务调用。建议同一项重复配置时报错。

| 示例声明 | 自动生成的定义 | 容器调用 |
| --- | --- | --- |
| 无创建参数的 `InventoryView` | `Views.Inventory` | `pages.PushAsync(Views.Inventory)` |
| `ItemDetailsView` 声明参数为 `int` | `Views.ItemDetails` | `pages.PushAsync(Views.ItemDetails, itemId)` |
| `ConfirmView` 声明输入为 `string`、结果为 `bool` | `Views.Confirm` | `modals.ShowDialogAsync(Views.Confirm, message)` 或 `modals.EnqueueDialogAsync(Views.Confirm, message)` |

**内核边界提案。** 静态定义只描述窗口。资源由对应的引擎适配器解析，实际容器、场景服务、打开记录和实例缓存归所属的 `UIContext` 与节点管理。窗口定义生成独立于可选的 MVVM 和 IL Weaver。参考[创建时配置测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/NativeIdentityTests.cs#L92)。

#### 公开 API · View 获取容器

**背包与详情页。** 背包和商店都要通过当前页面栈打开下一级页面。详情页还可以在独立 Panel 打开对比卡。[Unity Demo](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/UnityClient.cs#L67)把三个容器挂在 Root 下。[Godot Demo](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L59)先在 Root 下创建浮窗和弹窗容器，登录后才通过 [ShellView](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ShellView.cs#L23)创建页面栈。返回标题时[关闭 Shell](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/DemoApp.cs#L189)，下次登录要使用新栈。

```text
Root
├─ 对比卡 Panel
├─ 弹窗 Modal
└─ 主界面 Shell
   └─ 页面 Stack
      ├─ 背包
      └─ 物品详情
```

**直接传入所需的容器或动作。** 例如，项目把当前 `pages` 传给背包，将打开对比卡的动作传给详情页。容器由项目创建和持有。页面无需继承额外基类或访问全局服务。只需要一个动作的条目也能使用相同的控件模板。

```csharp
await pages.PushAsync(Views.ItemDetails, itemId);
await comparisons.OpenAsync(Views.Compare, args);
```

**可选的项目组织方式。** 项目可以自行组合一组容器，或按逻辑层级查找最近的提供方。Core 的普通调用不依赖容器查找服务。关闭 Shell 后，旧回调不能操作新登录的页面栈。缓存重开要使用当次提供的引用。

#### 公开 API · 实例创建与每次打开

**详情页首次打开与缓存重开。** [Unity 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ItemView.cs#L22)和 [Godot 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L18)都在初始化时调用 VM 的 `Initialize`，进入时再次调用 `SelectItem`。[Unity VM](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L12)和 [Godot VM](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientItemVm.cs#L14)的 `Initialize` 已经选过物品，首次进入会重复准备。新 API 应让业务只写一处物品选择逻辑，缓存重开时也能更新到新物品。

**按需实现三个回调。** 每个实例只执行一次 `OnCreate()`，用来声明固定事件和绑定。带参 View 在 `OnSetArgs(TArgs args)` 中按参数更新内容。每次新打开需要做的一次性工作放在 `OnOpen()` 中。无参 View 跳过参数交付。以[确认框](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ConfirmView.cs#L24)为例，按钮绑定一次，每次打开都设置新文案。示例中的事件和答复方法名暂定。

```csharp
protected override void OnCreate()
{
    BindClick(yesButton, () => Complete(true));
    BindClick(noButton, () => Complete(false));
}

protected override void OnSetArgs(string message)
{
    messageLabel.Text = message;
}
```

**固定事件读取本次数据。** 详情页的按钮在点击时读取当前选中的物品。绑定时捕获首次打开的物品 ID，会让复用后的按钮继续操作旧物品。确认框的答复同样要对应本次打开。同样，`OnCreate` 只绑定处理方法，处理方法在每次事件开始时读取 `Self` 和本次需要的 `OpenLifetime`。避免把首次打开的引用保存在永久绑定的闭包里。

**区分重开和恢复。** 页面关闭后再打开会获得新的打开引用。页面仍在容器中时，解除遮挡、重新显示或返回已打开的单实例，都保留原来的打开引用和页面状态。

| 物品详情页的情形 | 基础生命周期 | 业务效果 |
| --- | --- | --- |
| 首次打开 A | `OnCreate()` → `OnSetArgs(A)` → `OnOpen()` | 绑定一次，选择 A 一次 |
| Panel 仍打开时从 A 切到 B | 只执行 [`OnSetArgs(B)`](#panel-原位更新单实例窗口参数) | 只更新内容，保留打开引用和令牌 |
| 完全隐藏后恢复 | 不触发 `OnClose()`，不重新打开 | 保留本次令牌，显示前增量同步 |
| 关闭 A 并保留缓存 | 关闭提交后通知 `OnClose()` 一次 | 本次打开的令牌取消，实例仍然存活 |
| 空闲实例重新打开 B | `OnSetArgs(B)` → `OnOpen()` | 沿用固定绑定，取得本次独立的令牌 |
| 旧实例仍忙，另建实例打开 B | 新实例执行 `OnCreate()` → `OnSetArgs(B)` → `OnOpen()` | 新旧实例的事件和数据互不影响 |

#### 打开与转场的调用顺序

**已确认。** `OnOpen()` 在新打开的准备阶段同步执行，即使加载还没结束，也可读取这次的参数。窗口进入成功后需要做的事放在 `OnEntered` 中。原位更新参数跳过打开和入场。返回仍然打开的页面时可以再次入场，保留原来的打开身份。

| 新打开一个物品详情窗口 | 业务可观察的结果 |
| --- | --- |
| 实例就绪 | 仅新建时执行 `OnCreate()`。建立 `Self` 和打开寿命，写入本次参数，先调用 `OnSetArgs` 再调用 `OnOpen()`。 |
| 准备首显 | 统一等待并应用已登记的 `Prepare`，完成首屏所需的绑定同步和布局。 |
| 播放可选转场 | 从第一帧就显示本次内容。转场期间保护相关输入，整组停止写入并完成清理后才能提交。无动画时跳过播放和转场清理。 |
| 提交并通知 | 发布整批最终状态。根据实际激活变化通知 `OnActivated`，再通知 `OnEntered`。被遮挡的窗口可以进入成功而不取得输入。 |
| 交付 | 自身必要清理完成后，直接等待 `OpenAsync` 的调用方在交付帧恢复。 |

**失败边界。** 必要准备失败或提交前取消时，即使已执行 `OnOpen()` 也不发送 `OnEntered` 或 `OnClose()`，终止本次打开寿命并清理。单项动画失败不影响进入通知。已提交后的通知异常只记日志。真正关闭时先保护输入，等可选退场及其清理完成，关闭提交后才取消令牌并通知 `OnClose()`。

#### 关闭回调与每次打开独立的取消令牌

**提供同步 `OnClose()` 和每次打开独立的 `CancellationToken`。** 令牌暂名 `OpenLifetime`，项目按需读取。物品详情可以把它传给预览请求，在 `OnClose()` 中停止需要手动关闭的播放器。购买、存档或关窗后展示奖励等任务由业务决定是否接入。框架继续观察受管工作，`CloseAsync` 不等待这些业务回调结束。

**关闭通知与显隐分离。** 真正关闭提交后，在通知阶段对该次打开调用一次 `OnClose()`，包括关闭已隐藏的 Panel、关闭后缓存及一次返回移除的中间页面。只隐藏、被覆盖、切换 Tab 或退出准备失败时，保留原令牌，不调用 `OnClose()`。对照[跨层返回测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/WindowStackTests.cs#L188)，中间页无需再次显示或重播转场。以下示例的 `preview` 和 `audioPlayer` 为项目服务。

```csharp
private Task LoadPreviewAsync()
{
    return preview.LoadAsync(ItemId, OpenLifetime);
}

protected override void OnClose()
{
    audioPlayer.Stop();
}
```

| 页面状态 | 本次打开的令牌 | `OnClose()` |
| --- | --- | --- |
| 打开 A、隐藏、恢复 | 按需创建，隐藏和恢复时保持有效 | 不调用 |
| 退出准备失败，原页仍有效 | 保持有效 | 不调用 |
| 关闭成功，包括进入缓存 | 只取消 A 的令牌 | 一次 |
| 缓存重开为 B | 按需创建 B 的独立令牌，A 的令牌保持取消 | 只在 B 后续真正关闭时调用 |
| 打开尚未提交便失败或取消 | 取消已创建的令牌，清理本次未完成的准备 | 不发布成功打开后的关闭通知 |

**实现与时序提案。** 在首次交付参数和调用 `OnOpen()` 前建立打开记录，确保两个回调都可读取 `Self` 和 `OpenLifetime`。仅在首次读取令牌时创建取消源。关闭提交时先结束原打开身份并停用旧输入与绑定。发布完成后，先发出该次取消信号，再调用 `OnClose()`。提交后的同步用户通知（包括 `OnClose()`）抛错时，将原始异常交给宿主记录，继续其余通知和清理。必要清理失败仍由关闭操作传播。取消不等于任务已停止。旧回调继续使用先前取得的令牌，框架不得把它连接到新打开。打开准备失败或实例意外销毁也要终止对应的令牌。首显 `Prepare` 仍使用内核提供的取消令牌。

#### 公开 API · 用 Prepare 等待业务数据

**框架自动等待的内容。** [Unity 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/InventoryView.cs#L23)和 [Godot 页面](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L25)目前手动等待容器和内嵌 Tab 的准备。新版按初选声明和首批列表规则自动跟踪，普通页面可以只用同步回调。两端 Demo 暂未发现首显必须等待网络数据的业务页面。

**业务自己加载的内容。** [Godot 物品详情](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientItemVm.cs#L16)目前同步读取物品和图标。若改用异步加载，且入场第一帧必须有完整详情，页面就在 `OnSetArgs` 中登记这次加载。

**由 `View` 提供 `Prepare` 方法，内核统一托管。** 同步的 `OnSetArgs` 和 `OnOpen` 都可以通过 `Prepare` 登记加载函数和应用函数。按[已确认的调用顺序](#panel-原位更新单实例窗口参数)，两者之间不等待加载。等本次同步回调全部返回后再应用准备结果，即使加载同步完成也遵守相同次序。依赖数据的控件更新写在应用函数中。全部必需内容就绪后，页面才能开始入场。普通同步页面无需创建或返回任务。原位更新时只执行 `OnSetArgs` 和本次准备，跳过入场。

```csharp
protected override void OnSetArgs(int itemId)
{
    Prepare(ct => catalog.LoadAsync(itemId, ct), itemVm.SetItem);
}
```

**迟到结果的处理。** 加载函数 `load` 只负责取数。内核在 UI 线程确认本次打开仍然有效后才调用 `apply`。例如详情 A 已取消，用户又打开了 B，即使 A 的加载稍后才成功，框架也不会为 A 调用 `SetItem`。加载函数内部若自行修改 View 或 VM，框架无法拦截这些写入。

**方法签名草案。** `protected void Prepare<T>(Func<CancellationToken, Task<T>> load, Action<T> apply)`。框架传入本次准备的取消令牌。依赖前一步结果的取数业务可在一个 `load` 中顺序等待，再把完整结果交给 `apply`。

**多项准备的调度提案。** 同一页可以多次调用 `Prepare`。独立加载可同时等待，外部结果须由宿主交还 UI 线程。建议等该次登记的加载全部成功后，按登记顺序在 UI 线程应用结果，再让绑定首次读取本次数据。每次应用前核对打开身份，避免先完成的任务把未准备好的页面暴露给玩家。并行度和写入次序尚待验证。

**失败和取消。** 加载或应用失败时阻止首显，向打开方传播原始异常。取消后停止后续应用。框架观察所有已启动任务的完成和失败，按资源所有权清理迟到的结果。业务应用函数已经产生的外部副作用无法由内核撤销。

**帧时序。** 外部任务遵循每帧固定收集一次的规则。`Prepare` 等待不占用 UI 线程。业务结果应用后，内核还要等本次初始化实际创建的首显内容就绪，包括由本次数据生成的首批列表条目。

### 47.12 组件复用

**组件固定绑定规则，父页面注入数据和动作。** 组件声明自己需要的内容。父页面通过提供不同的值和行为复用组件，不改写组件内部的绑定配置。

**物品卡片复用。** [Unity 背包行](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Resources/MVVM/InventoryRow.prefab#L215)配置 `Item.Select`，但[商店创建行](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ShopView.cs#L27)时逐条把命令改成 `Shop.Select`，并添加参数 `Item.Id`。新版让组件始终绑定 `Item.Select`。背包注入打开详情的动作，商店注入打开购买页的动作。两者同样通过 `Item.Description` 提供持有数量或价格。

验收时让两个实例同时存在。分别点击，每次只执行对应页面的动作一次，两个实例的显示和行为互不干扰。

### 47.13 MVVM 的数据来源与刷新

**业务与框架的分工。** 业务模型管理游戏数据和规则，ViewModel 声明显示属性、计算依赖和可执行的动作，View 负责原生控件与交互。框架根据声明传播变化、选择刷新时机并管理绑定订阅。

#### 公开 API · 自动生成强类型绑定成员

**C# 默认使用自动生成的强类型绑定成员。** [Unity 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ItemView.cs#L25)和 [Godot 详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L23)目前都写 `"Item.Name"`。新版让业务代码直接选择生成的属性、命令和集合成员，IDE 可以补全，旧成员被删除或改名时由编译器暴露失效引用。

**固定实例。** `itemVm.Name` 是当前字符串值。`itemVm.AsSource()` 返回生成的只读结构体 `ItemVmSource`，`item.Name` 是 `PropertyRef<ItemVm, string>`。创建来源和拼接路径时只描述成员，绑定生效时才订阅和读取。局部变量名 `item` 不会自动注册为编辑器可见的来源。

```csharp
protected override void OnCreate()
{
    var item = itemVm.AsSource();
    Bind.Text(title, item.Name);
    Bind.Text(description, item.Description);
}
```

#### 公开 API · 可替换的绑定来源

**已确认两种替换方式。** 业务主动换人或复用列表行时用 `BindingSource<TVm>`。窗口通过打开请求接收 VM 时用 `this.ArgsSource()`。两者与固定实例的 `AsSource()` 共用后续路径与 `Bind.Apply`。普通 C# 绑定直接指定来源，无需额外声明包装 VM、生成 `Sources` 表或按名称登记、查找 VM。窗口和绑定借用这些 VM，提供者保留释放责任。

| 业务场景 | 绑定时的写法 | 根实例由谁替换 |
| --- | --- | --- |
| 持有固定玩家 | `playerVm.AsSource()` | 始终指向传入实例 |
| 自由切换选中玩家 | `_selected.AsSource()` | 业务写入 `_selected.Value` |
| `WindowView<PlayerVm>` | `this.ArgsSource()` | 入场页在动画前准备，外部观察和可见页原位更新在提交后切换 |

**显式替换。** 在 UI 线程上为选中对象保留一个稳定的引用。只在 `OnCreate` 绑定一次。例中首次显示前提供初始玩家，之后选择变化时调用 `Select`。同一实例重复赋值保留订阅。显式写入独立于窗口参数，取消打开请求不会撤销业务写入。

```csharp
private readonly BindingSource<PlayerVm> _selected = new();

protected override void OnCreate()
{
    Bind.Text(nameLabel, _selected.AsSource().Name);
}

private void Select(PlayerVm player)
{
    _selected.Value = player;
}
```

**窗口参数。** `WindowView<PlayerVm>` 的 `this.ArgsSource()` 返回 `PlayerVmSource`。在 `OnCreate` 记录路径，此时参数还未交付。无需手写 `OnSetArgs` 转发 VM。业务仍可在 `OnSetArgs` 中处理本次实际参数。直接对一个已经取出的 VM 调用 `AsSource()` 只会固定该实例。

**嵌套类型与下划线。** 生成器用 `_` 分隔外层类型和内层类型，先将每段名称中原有的 `_` 编为 `_0`。因此 `Shop.ItemArgs` 生成 `Shop_ItemArgsSource`，`Shop_ItemArgs` 生成 `Shop_0ItemArgsSource`。扩展类和引用其他程序集 VM 的成员使用同一规则。无须检查消费方恰好引用了哪些类型。

**来源由声明类型的程序集生成。** 类和结构体共用 `[ViewModel]`。生成器将来源和扩展放在原类型的命名空间中，沿用原类型及其外层类型的有效可见性。假设 `Contracts` 中的 `EquipmentArgs` 需要绑定，在 `Contracts` 中引用 MVVM 并启用生成器。背包和商店引用同一个公开的 `EquipmentArgsSource`，引入原命名空间即可使用 `this.ArgsSource()`。只消费这些成员时无需再次运行生成器。

**结构体参数。** `[ViewModel]` 标记的结构体提供窗口参数快照。窗口持有参数，结构体本身没有独立的订阅、命令、属性通知或 `AsSource()`。仅通过 `Parameters` 和 `OnSetArgs` 读取的参数可省略标记，继续使用纯 Core。公开的可读实例字段与属性可直接绑定。例如 `args.ItemId` 是以窗口为所有者的只读 `PropertyRef<WindowView<EquipmentArgs>, int>`。`args.Player` 和 `args.Preview` 分别提供通向 VM 的强类型路径。两个同类型的 VM 按参数成员区分。生成的访问器直接读强类型参数，避免反射、装箱和每个字段各自的来源对象。修改调用方的局部副本不会改变窗口参数。参数本身只读，VM 内部可写属性仍可用于双向绑定。

**整组参数共用一次通知（已确认）。** 每次带参请求成功提交后，仅标记该窗口依赖参数的所有绑定，重复引用多个参数的同一绑定只入队一次。即使只换了一个字段，其他依赖参数的绑定也会重读。沿用现有刷新队列，禁止生成逐字段差异比较、字段通知、专用订阅系统或 `ArgumentChanges` 缓冲。刷新时按引用身份重接实际变化的 VM 路径。普通 VM 属性变化继续使用实例与成员编号精确定位，固定来源和独立的 `BindingSource<TVm>` 不受窗口换参影响。

**窗口更新边界。** 窗口只公开一个参数属性 `Parameters`。已提交快照留在 Core 内部，`ArgsSource()` 通过 MVVM 的强类型选择器读取其中的结构体成员。命令由嵌套 VM 提供。[SetArgs 与 FinishArgs](../src/UIFramework.Core/WindowView.cs#L402) 在回调前写入待处理的 `Parameters`，失败时恢复上一次参数。带动画入场时，只有进入页、实际选中的内嵌页及其行绑定在首帧前读取本次候选值，提交时跳过同一次交付的重复刷新。普通 VM 变化仍按成员通知。窗口外的绑定和可见单实例 Panel 的原位更新仍读上一次成功交付的参数。成功提交后先让所有路径看到同一份新参数，再按时机运行处理函数，包括即时绑定。失败、取消和过期的请求均不发布新参数或触发换参刷新。框架无法撤销业务对 VM 的直接修改。

#### 公开 API · 单向绑定（阶段 6 接入现有刷新队列）

**已确认。** 可选 MVVM 模块为每个 View 提供 `Binder` 类型的 `Bind`。单向绑定统一调用 `Bind.Apply`。引擎和项目用扩展方法实现 `Text`、`Visible`、`Value` 等快捷写法。目标可以是原生控件、业务对象或 View 本身，无需实现接口。Core 保持独立。顶层 partial 窗口可直接使用生成的 `Bind`，其他 View 通过 `this.GetBinder()` 取得。隐藏、休眠及输入批处理的完整调度留待阶段 7。

**装备预览。** 玩家可以更换武器或卸下装备。面板在没有武器时隐藏伤害条，空路径时将数值清零。对比文本同时使用当前装备和商店选中的候选武器。以下展示结构体参数方案。调用方把玩家和候选武器一起交给单实例 Panel。示例使用 Unity 控件。

```csharp
[ViewModel]
public class WeaponVm
{
    [FieldNotify]
    public int Damage { get; set; }
}

[ViewModel]
public class PlayerVm
{
    [FieldNotify]
    public string Name { get; set; } = "";

    [FieldNotify]
    public WeaponVm? Weapon { get; set; }

    [FieldNotify(nameof(Weapon))]
    public bool HasWeapon => Weapon != null;
}
```

```csharp
[ViewModel]
public readonly struct EquipmentArgs
{
    public PlayerVm Player { get; }
    public WeaponVm Preview { get; }
    public int ItemId { get; }

    public EquipmentArgs(PlayerVm player, WeaponVm preview, int itemId)
    {
        Player = player;
        Preview = preview;
        ItemId = itemId;
    }
}
```

在 `EquipmentView : WindowView<EquipmentArgs>` 中，`args.Player` 的类型是 `PlayerVmSource`，`args.Preview` 的类型是 `WeaponVmSource`。它们与 `OnSetArgs(EquipmentArgs args)` 中实际的 VM 引用用途不同。

```csharp
protected override void OnCreate()
{
    var args = this.ArgsSource();
    var player = args.Player;
    var damage = player.Weapon.Damage.WhenNull(0);

    Bind.Text(nameLabel, player.Name);
    Bind.Apply(itemIdLabel, args.ItemId,
        static (label, id) => label.text = id.ToString());
    Bind.Visible(damageBar.gameObject, player.HasWeapon);
    Bind.Apply(damageBar, damage,
        static (bar, value) => bar.SetValueWithoutNotify(value));

    Bind.Apply(deltaLabel, damage, args.Preview.Damage,
        static (label, equipped, preview) =>
        {
            label.text = (preview - equipped).ToString("+0;-0;0");
        });
}
```

例如从 `new EquipmentArgs(playerA, sword, 1)` 切换到 `new EquipmentArgs(playerA, axe, 2)` 时，所有参数绑定重新读取，沿用未变化的玩家和装备连接，仅重接候选武器。随后只修改斧头的 `Damage` 时，上例只刷新差值文本。若接下来的窗口换参失败，仍显示玩家 A 与斧头的比较。

**来源的寿命。** 生成的 `PlayerVmSource` 和 `WeaponVmSource` 都是只读结构体。来源类型名保留原类型全名中的 `Vm` 后缀，避免与同名业务参数的来源冲突。`PropertyRef<TOwner, TValue>` 保留从根到叶的路径，`TOwner` 是提供叶值的引用类型，VM 成员使用所属 VM，参数标量使用窗口。下面三条路径的结果类型都是 `PropertyRef<WeaponVm, int>`。

| 写法 | 跟随哪些替换 |
| --- | --- |
| `this.ArgsSource().Player.Weapon.Damage` | 跟随窗口传入的玩家和当前武器 |
| `playerVm.AsSource().Weapon.Damage` | 固定玩家实例，跟随其当前武器 |
| `weaponVm.AsSource().Damage` | 固定武器实例，仅观察该武器的伤害 |

**公开签名。** 沿用现有一至三个输入的范围。每个来源的 VM 和值类型都由编译器推断。参数顺序为目标、各来源、同步处理函数、可选刷新时机。以下仅列出方法签名。

```csharp
public IDisposable Apply<TTarget, TOwner, TValue>(
    TTarget target, PropertyRef<TOwner, TValue> source,
    Action<TTarget, TValue> handler,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
    where TTarget : class
    where TOwner : class;

public IDisposable Apply<TTarget, TOwner1, T1, TOwner2, T2>(
    TTarget target, PropertyRef<TOwner1, T1> first, PropertyRef<TOwner2, T2> second,
    Action<TTarget, T1, T2> handler,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
    where TTarget : class
    where TOwner1 : class
    where TOwner2 : class;

public IDisposable Apply<TTarget, TOwner1, T1, TOwner2, T2, TOwner3, T3>(
    TTarget target, PropertyRef<TOwner1, T1> first, PropertyRef<TOwner2, T2> second,
    PropertyRef<TOwner3, T3> third, Action<TTarget, T1, T2, T3> handler,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
    where TTarget : class
    where TOwner1 : class
    where TOwner2 : class
    where TOwner3 : class;
```

**控件适配。** 例如项目可在静态扩展类中提供以下 Unity 滑杆绑定，调用方只写 `Bind.Value(damageBar, damage)`。它与示例中直接调用 `Apply` 的滑杆绑定任选其一。其他控件同样转发处理函数与刷新时机。使用 `static` 回调避免捕获控件。一个回调可以协调多个目标属性，业务应避免其他绑定重复写入同一属性。

```csharp
public static IDisposable Value<TOwner>(
    this Binder bind, UnityEngine.UI.Slider target, PropertyRef<TOwner, int> source,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
    where TOwner : class
{
    return bind.Apply(target, source,
        static (bar, value) => bar.SetValueWithoutNotify(value), timing);
}
```

**绑定归属和时机。** 在 UI 线程的 `OnCreate` 中声明一次。首显在参数交付、`OnOpen` 和必要的 `Prepare` 完成后读取当前值，首次绘制前执行处理函数。后续任一输入变化都标记同一条绑定。默认 `EndOfFrame` 在绘制前按绑定去重，按声明顺序读取所有最新输入并执行一次。`Immediate` 在独立赋值时同步处理，一次同步输入提交则等最外层提交结束。隐藏期间只记变化，重新可见前补齐。换参时只重新计算受影响的绑定，入场补刷失败的绑定在下次显式重试时再读。休眠时停止订阅，恢复时重读。`OneTime` 和 `OneWayToViewModel` 尚未完成首次同步时保留各自方向，已完成时保留显示值和草稿。View 销毁时统一释放，提前调用返回值的 `Dispose()` 会解除该条绑定的所有监听并使排队刷新失效。

**已确认的路径规则。** 对 `A.B.C` 同时观察 A 的 B 和当前 B 的 C。C 变化只请求刷新。B 按引用身份判断替换，立即使旧分支失效并解除该绑定对旧 C 的观察。保留上游监听，按该绑定的刷新时机接入最终分支，再读取最新 C。只刷新受影响的绑定，不逐帧扫描所有路径。换回旧对象时仍需区分前后两次连接。

**空路径的公开写法。** 建议 `PropertyRef<TOwner, TValue>.WhenNull(TValue value)` 返回带显式空路径显示值的同类型引用，仅用于合法的中间 VM 为空。即使首读为空也应用该值并保留上游监听。未声明空路径值时明确报错。具名根缺失、成员不存在和类型不符始终报错。普通叶值按原类型传递。

**实现边界。** 阶段 6 生成类型化成员和直接访问器，IL Weaver 织入通知和显式依赖。绕过属性 setter 更新数据时可在 UI 线程显式调用 `this.NotifyChanged(nameof(Weapon))`。阶段 7 按实例身份与成员编号定位订阅，复用运行时管理的数组，按绑定去重。运行时禁止反射，强类型值从 getter 直接交给泛型处理函数，避免 `object[]` 和数值装箱。分配和更新成本待实测。双向输入、命令与集合各自保留方向、可用性和寿命规则。暂缓 unsafe 绑定。

**编辑器配置保留成员路径。** [Unity 物品行](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Resources/MVVM/InventoryRow.prefab#L215)保存原生控件引用、目标成员和 `Item.Text`、`Item.Select` 等路径。[Godot 物品行](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scenes/Client/InventoryRow.tscn#L9)也保存 `Item.Title` 等路径。两端当前通过 [BindingScope](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.cs#L41) 应用配置，并由 [BindingPlans](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingPlans.cs#L50) 缓存路径拆分、成员和目标解析结果。

**字符串入口提案。** 同时提供 `Bind.Text(title, "Item.Name")` 这样的公开重载，供运行时配置和动态代码使用。编辑器将保存的原生控件引用和目标成员解析为绑定目标，来源路径与公开字符串重载共用解析逻辑。普通业务继续优先使用强类型成员。以下写法分别演示同一条绑定，只需选其中一种。

```csharp
// 使用生成的强类型成员
Bind.Text(title, item.Name);

// 按当前 View 提供的具名来源解析
Bind.Text(title, "Item.Name");
```

**运行时提案。** `"Item.Name"` 的第一段在当前绑定范围内定位 `Item`，第二段按来源类型查生成的成员表。核对成员种类、类型、方向和目标后，与强类型入口共用成员编号、订阅、写回、命令和刷新逻辑。缓存可复用的解析结果，不缓存其他行的 VM 或控件。成员编号限当前构建内部使用，场景文件无需保存可能随构建变化的编号。

**错误与性能。** 来源类型已知时由编辑器校验。只能在运行时获得的数据，在实际连接时校验。来源缺失、成员改名、类型和方向不匹配均明确报错。C# 重命名不会自动更新序列化资源。建议只在建立绑定或解析条件变化时处理名称，常规刷新不拆分路径。首次解析成本、生成代码量和后续刷新成本需要分别测量。

#### 页面局部数据与跨页面共享

**直接传递实例。** 购买页可以把 `OrderVm` 保存为字段，经 `_order.AsSource()` 绑定。大厅、商店和弹窗可以接收同一个玩家实例，或共享同一个由业务持有的 `BindingSource<PlayerVm>` 来跟随账号替换。虚拟列表行通过自己的可替换来源指向当前物品，点击时读取当前实例。局部变量和构造时缓存的 VM 引用保持原意，不会自动改写。

**绑定与 VM 的寿命分开。** 框架负责绑定的监听、重接和释放。项目负责其 VM 的创建与清理。比如[详情 VM](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientItemVm.cs#L13)自行订阅了 `Store.Changed`，提供者须在最后一次使用结束后解除订阅。关闭一个页面不能销毁其他页面仍在使用的实例。

**旧操作收尾只影响原绑定。** 例如订单 A 的购买命令进行中，页面已换为订单 B。A 结束时不得改写 B 的按钮状态，也不能解除 B 正在进行的输入保护。旧任务的错误仍需被观察。框架能隔离自身管理的绑定写入，业务代码自行修改外部状态仍需遵守该业务的规则。

**可视化配置另行评审。** 编辑器需要把稳定名称关联到实际来源。保留编辑器路径与类型校验需求，具名来源的具体登记方式留待阶段 9。普通强类型绑定不依赖该入口。

#### 编辑器样本与运行时 VM

**运行时统一使用普通 C# VM。** 页面、可复用组件、列表条目和共享来源都遵守相同规则。业务构造普通对象并提供给使用方。新版不再提供基于 Unity ScriptableObject 或 Godot Resource 的运行时 VM 模板、克隆与初始化流程。引擎适配器仍负责控件引用、编辑器资源及原生控件写入。

**编辑器独立保存预览数据。** 可视化配置保留来源名与类型、成员、控件及绑定规则。编辑器根据类型信息校验配置，用独立样本显示预览。运行时只读取业务提供的实例，缺少来源时明确报错。两种制作方式使用相同的绑定规则。

#### 当前范围 · 纯样本静态预览

**美术可以直接查看不同的界面状态。** 购买页按单价 100、余额 250 配置样本。例如可以用下列数据检查总价文字和按钮样式。每一列都由样本提供。

| 预览状态 | 数量 | 总价 | 购买按钮 |
| --- | --- | --- | --- |
| 可购买 | 2 | 200 | 启用 |
| 余额不足 | 3 | 300 | 禁用 |

**当前使用纯样本，不执行 VM 业务逻辑。** 预览直接应用样本中的值，包括计算属性的显示结果与按钮可用状态。建议点击预览或手动刷新时应用一次。单独修改 `Quantity` 不会执行 `Total` 或 `CanBuy` 的公式。预览不构造 VM、不调用业务属性和命令、不向游戏数据回写。退出后恢复原控件和列表。

**实时预览留待后续评估。** 本次先让界面制作者能用静态样本检查布局、文字和交互状态。若后续排版迭代需要随编辑即时更新，再讨论刷新时机、数据来源与开销。实时预览不在本次实施和验收范围内。此项延期不影响游戏运行时的 MVVM 增量刷新。

#### 阶段 7 · 通用双向输入（已确认）

**购买数量和区间筛选。** 普通控件可用 `Bind.TwoWay(slider, vm.Volume)`，需要业务规则时用 `Bind.TwoWay(slider, vm.Volume, static (settings, value) => settings.Preview(value))`。快捷写法由引擎或项目扩展提供。控件可直接使用通用入口，无需基类或额外接口。Unity 的下拉列表可把选项 0 转为数量 1，Godot 的数量控件可把浮点事件转为整数。

```csharp
Bind.TwoWay(
    picker,
    vm.Quantity,
    apply: static (control, value) => control.SetValueWithoutNotify(value),
    subscribe: static (control, edit) =>
    {
        control.Edited += edit;
        return () => control.Edited -= edit;
    });
```

**通用入口。** `Binder.TwoWay(target, source, apply, subscribe[, commit], timing)` 返回 `IDisposable`。输入默认 `BindingUpdateTiming.Immediate`。单来源的显示函数是 `Action<TTarget,TValue>`，事件连接是 `Func<TTarget,Action<TEdit>,Action>`，返回解除监听的操作。自定义提交是同步的 `Action<TOwner,TEdit>`。显示值与编辑值的类型可以不同。省略提交时，两种类型相同，由 `PropertyRef` 提供生成的直接 setter。连接只读成员时，自动写回应在订阅控件前明确报错。结构体参数字段始终只读，路径下 VM 的可写属性仍能编辑。

**组合编辑。** 支持一至三个来源。多来源显示函数按声明顺序接收值，显式提交按相同顺序接收各路径当前的叶成员所有者和一次编辑值。即使所有者类型相同也按路径区分。提交开始前同步解析当前来源。一次同步提交内完成所有写入，事件返回前合并即时刷新。提交自身没有异步等待、手动批处理开关或数据回滚。监听接入和回显引起的同步编辑不再次写回。无效输入、校正后值相等及部分写入后出错都要按当前有效状态安排回显。提前释放、休眠和关闭后旧监听不能继续写入。

#### 阶段 7 · 按成员索引的订阅与刷新（已确认）

**选择依据。** 独立 C# 原型在 Apple M6、.NET 11 Release 的 24 组配对试验中，用 1,500 次解除加 1,500 次登记测得索引链表 6.40 µs、按成员连续数组 7.29 µs。10,000 条绑定、30,000 条订阅滚动后的索引保留量分别约 430 和 1,477 KiB。单一余额连续变化三次且有 2,000 个观察者时，含刷新在内的中位 CPU 耗时分别为 27.60 和 12.96 µs。两者预热后的测量区间均无托管分配。依据常见页面的空间、频繁重接与维护成本，采用单一索引链表。以上为模拟负载，正式实现另做验证。

**连接。** `MvvmRuntime` 在 UI 线程按 VM 引用身份定位来源。同一运行时共享该实例的上游监听。构建时定义成员编号，强类型与序列化入口连接到同一成员。每个成员保存首订阅索引，运行时复用结构体数组保存成员编号、通知委托和前后索引。绑定持有可直接摘除的订阅位置。空闲槽可重用，释放清理引用。普通值变化只遍历受影响成员及其已声明依赖，路径中间实例替换时才重接失效分支。命令按资格依赖和该实例该命令的忙碌状态定位，执行前再检查。

**调度。** 遍历订阅时只登记工作，避免用户回调在遍历中改链。沿用既有帧入口和绑定对象。可复用的待处理与处理中缓冲保存绑定索引及版本，按绑定去重。只对有工作的绑定维护声明顺序。即将执行时先清除该条排队标志，尚未处理的绑定读取最新值。绘制前刷新期间新增或已处理的展示工作保留到下一帧。即时工作在最外层同步提交后处理，避免递归和循环写入。释放、取消、休眠或槽位复用使旧记录失效，旧版本不得清掉新工作的标记。单个回调失败不得阻断独立工作。无变化时不扫描全部绑定、来源或页面。共享运行时每帧只处理一次。

**可见性与所有权。** 完全隐藏但仍打开的 View 保留订阅，按该页合并变化，恢复显示和转场前补齐。模态下仍可见的背景照常刷新。关闭进入缓存时停用输入、撤销待刷新工作并解除监听，重开按本次提交的参数重新连接、首读一次。仅销毁所属绑定，业务提供的 VM 仍归业务。异步命令完成后由 UI 线程观察一次并解除跟踪。不得因关闭而丢失原始异常，旧操作也不能影响重开的会话。

**阶段 7 落地。** 原生快捷入口覆盖 Unity uGUI 的 Slider、Toggle、InputField、Button 以及 Godot 的 Range、BaseButton、LineEdit。购买命令复用原生按钮目标。强类型双向输入默认即时处理，字符串和编辑器入口保留原有时机，统一在最外层提交后刷新。连续 128 轮即时反馈仍有工作时报告循环错误。动态集合休眠时断开，唤醒按当前内容重建，增量列表和虚拟化留给阶段 8。

**继承和迁移。** 命令资格使用公开的布尔通知属性，计算资格显式列出依赖。允许直接继承通知属性，重写只读计算属性时须重新声明通知及依赖。隐藏同名通知属性会混淆成员编号，重写可写通知属性可能重复调用基类和派生类的织入 setter，这两种情况在构建时拒绝。修改写入逻辑可用基类 setter 或显式提交。

**可绑定成员。** 生成器和 Weaver 排除按引用返回、指针与仅限栈上使用的成员。显式声明的通知、命令或转换器使用无法通过 `object` 传递的值时，构建失败并指明成员。`init` 属性可读，成员描述和写入入口均视为只读。只读计算属性覆写后以派生类重新声明的依赖为准，即使最后一条跨 VM 依赖被移除，也不能继续订阅基类旧路径。

**任务完成。** 后台完成只投递回执。命令在 UI 线程完成时立即收尾。同步上下文未将回调送回所属线程时，由该线程通过 `MvvmFrameDriver.Tick()` 或 `ObserveTasks()` 消费回执，再记录错误、解除忙碌状态、通知控件并释放取消源。等待空闲或关闭期间，宿主仍须处理 UI 回调和回执。显式等待和关闭可以快照待完成任务，普通帧不轮询任务列表。强类型窗口先断开控件并请求取消，正在等待同一次关闭的命令可在关闭交付后结束，VM 释放由原运行时继续观察。

**异步清理。** 每个绑定作用域内的任务收尾、VM 与资产释放、作用域移除，以及运行时遍历其余作用域和释放共享 VM，都在所属 UI 线程执行。Core 等待扩展清理后，也在该线程调用节点的 `OnDisposeAsync`、释放原生对象并更新节点状态。首项失败仍继续必要清理，保留首个原始异常及后续错误。

#### 计算属性与刷新时机

**计算属性的依赖全部显式声明，支持跨 ViewModel 路径。** 每个计算属性列出全部直接依赖，包含条件分支可能使用的来源。框架只依据声明建立依赖关系，不分析 getter 或在运行时采集读取路径。`Total` 依赖 `UnitPrice` 和 `Quantity`，`CanBuy` 依赖 `Player.Gold` 和 `Total`。单价变化时框架沿声明通知购买资格，业务无需重复列出间接依赖。

**工具和运行时分工。** IL Weaver 校验显式声明的成员与循环关系，生成类型共享的依赖表和通知入口。运行时按实例连接来源与控件，替换来源时切换订阅。外部业务服务可通过事件显式通知相关属性。编辑器和 C# 共用成员信息。

**按绑定用途自动决定刷新时机，允许显式指定。** 可交互页面的双向输入立即写回数据。一次同步输入提交结束时，统一回显校正值、刷新受影响的即时绑定和命令可用性。独立赋值仍按绑定时机生效。普通展示在绘制前合并，列表与布局集中处理。C# 和编辑器都可以为展示绑定覆盖默认时机。命令和编辑通过 `IsInteractive` 检查输入资格。切页、隐藏、关闭和原位换参期间，受保护的页面及其子节点拒绝迟到输入。命令执行前还要根据当前数据核验资格。首显、隐藏和缓存规则仍然生效。

**购买示例。** 玩家把数量改为 2，随后金币降到比总价少 1。购买按钮当场禁用，报价在绘制前读取最终数量与余额一次。若余额恢复后立即点击购买，确认框使用最新数量。需要当场读取新文本来计算大小的提示框，可以单独选择立即更新。

**按成员定位绑定。** 构建时给 VM 类型的可绑定成员分配编号，按声明生成依赖表。绑定时将可视化配置与 C# 声明解析到相同的成员，运行时按 VM 实例和成员编号查找订阅。数量变化沿 `Quantity → Total → CanBuy` 传播，在同一次变更中对同一目标去重。购买按钮立即更新，报价在绘制前合并。命令自身的忙碌状态单独触发更新，点击时照常核验资格。

**复杂页面的性能。** 在相同刷新时机下，分别验证首次打开、修改单行、余额影响多行和排序变化。比较访问行数、求值次数、控件写入次数、CPU 耗时和托管分配。单独核对变化定位与列表差异计算是否扫描全表。阶段 7 的实际绑定写入与分配数据见 [内核计划](kernel-rewrite-plan.md)，列表排序和可视范围另测。

**可读性与学习成本。** 以新增优惠券折扣为例，核对总价和购买资格的公式写在哪里、哪些变化会触发重算、页面关闭后谁解绑。分别比较业务手写代码、编辑器配置和工具生成的工作量，涵盖首次显示、后续更新和释放。

#### IL Weaver 与属性通知

**可写属性的变更通知由 IL Weaver 在编译后织入。** 开发者使用 `[ViewModel]` 标记普通 C# 类，用 `[FieldNotify]` 声明通知属性。计算属性的依赖仍全部显式声明。Weaver 跳过标记了同一特性的结构体。

```csharp
[FieldNotify]
public int Quantity { get; set; } = 1;

[FieldNotify]
public int UnitPrice { get; set; }

[FieldNotify(nameof(Quantity), nameof(UnitPrice))]
public int Total => Quantity * UnitPrice;
```

**写入。** 每次赋值执行一次原 setter，根据实际值判断是否通知。自定义 setter 把 200 和 500 都校正到 100 时，从 0 开始连续写入这两个值，数据只变化一次。输入控件每次提交仍需回显校正值，避免第二次输入的 500 留在控件上。参考[数量校正测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/CallbackInputTests.cs#L46)。

**求值。** 维持普通 C# getter 的读取语义。一次绑定刷新中对重复来源去重，命令执行前仍按当前数据复核。以[Godot 购买页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModalView.cs#L118)为例，价格文本和确认按钮都用到总价。把公式集中在 `Total` 可以消除重复代码，两次独立读取仍可能各自求值。先测量实际读取次数与成本，现阶段不增加跨次求值缓存。

#### 跨 ViewModel 的计算属性依赖

**框架根据显式声明管理跨 VM 订阅、实例替换和释放。** 购买 VM 的 `Player` 属性由业务注入，指向共享玩家 VM。`Player.Gold` 从当前购买 VM 的 `Player` 属性出发。下例沿用前面的 `Total`，由框架在玩家余额或总价变化时通知购买资格。

```csharp
[FieldNotify]
public PlayerVM Player { get; set; }

[FieldNotify(nameof(Total), "Player.Gold")]
public bool CanBuy => Player.Gold >= Total;
```

| 购买页发生的变化 | 订阅与刷新提案 |
| --- | --- |
| 按钮和提示都观察同一个 `CanBuy` | 共用通向玩家余额的监听。按钮立即刷新，普通提示在绘制前更新 |
| `Player` 从 A 换为 B，二者当前余额相同 | 旧路径立即失效，改为观察 B。即使 `Equals` 返回相等，也要切换实例 |
| A 的通知迟到，随后 B 的金币变化 | 旧通知不触发当前页面，B 的新余额触发购买资格更新 |
| 移除提示，按钮仍在使用 | 只移除提示自己的绑定，按钮继续响应。最后一个观察者离开后释放对应监听 |

**数据与执行。** VM 类型共享依赖路径。运行时按来源实例身份和成员编号定位观察记录，同一来源的观察者共享上游监听，分别保留各自的刷新时机和释放权。参考[现有路径重连](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.cs#L294)和[单条绑定内的复用](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/BindingScope.Callbacks.cs#L86)。仅在绑定观察计算属性或其下游成员时连接对应的跨 VM 路径。跨 VM 路径复用首个实际观察该成员或其下游成员的 Runtime 索引。其他 Runtime 观察无关成员时不改变这条路径。直接订阅 `PropertyChanged` 会观察全部声明的依赖，缺少相应 Runtime 观察者的路径沿用模型事件。按实际观察的成员和下游依赖判环。通知只投递给开始时已登记且仍有效的订阅，跨 VM 转发沿用原通知的订阅范围。回调内独立修改数据会发起新通知。普通 C# 读取无需建立监听。已打开但隐藏的页面继续记录变化，休眠页面重开时读取当前来源。

**替换判断（已确认）。** [现有 setter 的相等判断](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Mvvm/Notifications.cs#L17)使用默认值比较。新版对普通值保留值比较，作为依赖来源的 VM 使用 `ReferenceEquals`。同帧 A → B → A 时，第一次连接的迟到通知不能影响第二次 A。计算属性与直接绑定共用上述路径规则。

#### 一次双向输入的刷新时序

**一次同步输入提交结束时，自动合并相关的即时刷新。** 无论这次编辑涉及一个还是多个 VM，数据在赋值时生效。提交回调结束后，框架按最新值刷新受影响的即时绑定和命令可用性，在输入事件返回前完成。同一 UI 线程内，独立 Runtime 对共享 VM 的即时绑定也遵守这个边界。同帧内两次独立的编辑分别处理。

| 价格区间从 1–8 调到 10–20 | 业务直接读取的值 | 界面刷新 |
| --- | --- | --- |
| 写入下限 10 | 10–8 | 登记受影响的绑定，暂不执行按钮校验 |
| 写入上限 20 | 10–20 | 同一目标只在待刷新列表中保留一次 |
| 同步提交回调结束 | 10–20 | 回显最终区间。校验只读一次 10–20，按钮保持可用 |
| 绘制前 | 此时的最新值 | 合并更新普通文本和布局 |

**执行顺序。** 普通属性写回、自定义输入和生成的 setter 共用同步提交边界。一次区间输入从 1–8 改为 3–9 时，即时报价只增加一次 3–9。来源替换时先解除旧订阅再执行回调。这个边界独立于每帧一次的窗口结构提交。

**失败处理。** 若第二次赋值失败，保留已生效的写入，其他有效绑定按实际数据刷新。原始写入异常优先传播，后续回显或清理异常另外记录并保留。参考[现有输入失败测试](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Mvvm.Tests/CallbackInputTests.cs#L128)。

**setter 写入后抛错。** Weaver 在异常路径复核实际值。值已改变时仍通知受影响的绑定。读值或刷新再失败时保留最初的异常，后续错误附在原异常上。

**防止回显造成重复提交。** 控件回显产生的同步输入事件不再次写回。刷新回调真正修改 VM 时，尚未处理的目标直接读取新值，正在处理或已经处理过的即时目标留到下一轮同步刷新，避免递归调用刷新函数。发现循环写入时明确报告错误。普通展示继续遵循绘制前的刷新规则。

### 47.14 统一列表控件

**绑定句柄。** `Binder.Items` 返回的 `IDisposable` 只控制本次绑定。主动解绑、视口销毁和所属节点销毁共用断开入口。断开时清空句柄对绑定的引用，避免业务保留旧句柄时连带保留 VM、视口、行和节点。旧句柄不能解绑后续接入的列表。

**集合绑定整合。** 一次绑定连接一个数据来源和一个显示控件。来源中的 VM 由业务持有，列表只借用当前条目。删除 `BindCollection`、`ICollectionTarget`、`CollectionTargetBase`、`CollectionItemContext`、`ICollectionItemFactory`、`CollectionSourceMapping` 及旧的集合订阅实现。代码使用 `Binder.Items`，编辑器的 Collection 行指定 `ListView`、集合路径和条目键（默认 `Id`）。两者共用 `ListBinding` 的键索引、可见范围、行池、等待和释放。序列化路径通过生成的访问器读取，无需反射。对 A → B → A 的来源变更，只允许当前绑定更新控件，第一次 A 的迟到结果无法再增加一行。

每个原生列表使用一个可复用行模板。行配置一次，换绑时刷新保留来源 `Item` 及其命令参数。父来源沿用原名。不同商品的角标、按钮或详情区由行内控件根据数据切换。确需自定义行创建与布局时，实现 `IListViewport`。带序列化行配置的视口实现 `ISerializedListViewport`。旧场景需重新指定列表目标和模板，迁移步骤见[操作指南](site/manual/mvvm.md#列表迁移)。

**阶段 8 实现。** Unity uGUI 提供 `UIFramework.Mvvm.Unity.ListView`，Godot 提供 `UIFramework.Mvvm.Godot.ListView`。在检查器里指定行预制体或 PackedScene、滚动方向、固定格子尺寸、行列数、间距、内边距及缓冲量。单列、单行和等尺寸网格共用一套接口。小集合自然显示全部内容，大集合只准备视口和缓冲区，无需选择列表类型或配置切换阈值。

**Godot 视口。** 列表按滚动轴的可用尺寸计算行范围、定位和滚动上限。主题的 panel 占用边距。启用 DrawFocusBorder 时，每侧取 panel 与 focus 较大的边距。主题边距按需缓存。主题、焦点边框或控件大小改变时，复用现有刷新流程重新核对可见行，即使滚动偏移保持不变。项目设置的 Padding 仍属于内容布局。

下面以 Unity 物品卡为例。`Items` 是业务持有的 `ObservableList<ItemVm>`。`key` 返回集合内唯一且稳定的实例 ID。业务负责筛选、排序以及选择命令的实现。

```csharp
protected override void OnCreate()
{
    var vm = this.ArgsSource();
    this.GetBinder().Items(list, vm.Items, key: static item => item.Id, setup: SetupItem);
}

private static void SetupItem(IUINode row, BindingSource<ItemVm> source)
{
    var item = source.AsSource();
    var bind = row.GetBinder();
    bind.Text(row.GetControl<Text>("Text"), item.Text);
    bind.Command(row.GetRoot().GetComponent<Button>(), item.Select);
}
```

**一次设置，重复换绑。** 每个原生行创建时执行一次 `setup`。保留同一组控件和绑定，通过 `BindingSource<T>` 切换当前 VM。商店和背包可以共用物品卡，分别给出购买和查看命令。沿用阶段 7 的固定来源、显式替换和已提交窗口参数路径。行只借用当前 VM，解绑时断开旧监听和动作，业务负责 VM 寿命。无需额外的行基类或生成器。

**单线程更新。** MVVM 共用布局和按键核对逻辑。适配器负责原生滚动、布局和行控件。只调度发生变化或尚待补建的列表，在绘制前按最新数据和最终范围更新，再刷新行绑定。按滚动偏移直接计算范围，优先重用离开范围的控件，按预算先补可见区再补缓冲区。滚动不扫描全部数据，也不触发窗口提交。普通属性变化沿用成员订阅。Budget 只限制本次刷新新建的物理行。保留行在核对时同步位置，回收行保留到峰值容量。

**集合选择。** 新建列表默认推荐 `UIFramework.Mvvm.ObservableList<T>`，由业务 VM 声明并初始化。增删、替换、移动和清空时，它按值发送变更信息，避免为每次操作创建集合事件参数。需要 `INotifyCollectionChanged` 或 `ApplySnapshot` 时使用 `ObservableCollection<T>`。现有绑定无需迁移。两种集合都支持 `Binder.Items` 和编辑器保存的 Collection 绑定，共用索引、行池、定位和失效规则。

**高频刷新。** 仅在换集合或挂接命令时建立对应回调，批量投递复用排序比较器。最后一个观察者离开后，运行时按具体 VM 类型复用已成功解绑的生成通知监听器、成员索引和单监听器快照，清除原 VM 引用。通知沿用开始时的订阅版本，A → B → A 也不能把旧变化交给新订阅。手写事件保留独立回调，多播保留完整监听器顺序。

**增量键索引。** 同一次刷新前的集合变化只合并成一个左闭右开区间。等量替换覆盖替换区间，移动覆盖原位置和新位置之间的全部条目（含整个移动块）。增删和不等量替换从首个变化位置延伸至末尾。更换集合、重置或通知缺少位置时重建全部。刷新时按最终集合顺序读取区间，每个条目的键只算一次。例如替换第 1 项并对调第 2、3 项只读取三个键。普通滚动和成员赋值不触发索引更新。

复用备用快照暂存区间，校验空值、区间内重复键和区间外键冲突。验证通过后局部更新行和键位置，完整重建则交换快照。验证失败保留已发布的索引和待刷新区间。读取期间再次收到集合通知时合并区间，留到下次刷新。原有行输入和定位等待仍在移除或替换通知时立即失效。

**隐藏与释放。** 隐藏时只记录变化，恢复时先核对行的归属，再同步仍有效的行。休眠时断开订阅，销毁时清理行、回调与等待。在普通节点初始化时只等待可见行，缓冲行失败通过任务观察入口报告。无动画时强类型窗口在参数提交后的绘制前刷新挂接行，打开回执不保证异步行就绪。有入场动画时复用原准备回执等待可见行。布局后重测视口，沿用本次刷新剩余创建预算。零尺寸视口和未就绪的缓冲行不阻塞。行加载失败时按当前集合、行实例和视口核实归属，同一集合的重复通知不撤销等待。可见行失败会中止入场，迟到行不能写入或重新分配给已撤销的打开。显式定位以受理时的集合及目标实例为准。集合或目标不存在时立即返回 `false`。从受理起，用户手动滚动优先于待执行的定位。索引待更新时先核对原位置，必要时在当前集合中按键查找。更换集合会结束旧集合的定位请求。移动同一项保留等待，移除或替换使旧等待失效。未就绪的格子保留布局位置，清除旧内容并禁止点击。局部创建失败后仍能在下一次有效变更时同步。

### 47.15 行身份与自定义表现

**物品、序号与绑定代次独立。** 同一物品移动时保持身份。同一个键指向新 VM 时按引用换绑。行重新分配时更新绑定代次，即使同一个格子从 A 换成 B 再换回 A，第一次 A 的回执和按下事件也不能写入或触发最后一次 A 的动作。

| 项目需要 | 列表提供的能力 |
| --- | --- |
| 获取当前控件 | `list.TryGetItemView(itemId, out var row)` 只返回现有且已经就绪的行，未命中时不滚动、不创建 |
| 异步加载图标或持续播放效果 | 用相同键类型调用 `list.TryGetItemView(itemId, out var row, out var version)`，等待前后核验行引用及 long 代次，错过时丢弃旧结果 |
| 主动定位 | `list.ScrollToAsync(itemId)` 返回 `Task<bool>`。手动滚动覆盖尚在等待的定位，目标失效或请求被取代时返回 false。另有 `ScrollToTop()` 和 `ScrollToBottom()` |
| 为可见项播放错峰动画 | `list.ForEachVisibleItem((row, index) => ...)` 仅访问实际可见且已就绪的行，排除缓冲区 |

**项目拥有表现。** 通过 `IUINode` 取得原生控件，自行决定高亮、飞行、错峰、取消与清理。列表照常处理滚动、增删和排序。返回时保留有效偏移，需要跟随某件物品时由项目显式定位。物品被删除或筛除是正常的未命中。真实加载或配置错误按原异常处理。可变动画参数交给项目资源配置。

**规模。** 1,000 或 10,000 个业务 VM、视口 20 格、前后各缓冲 2 格，列表中段对齐时约有 24 个活动格子。分别衡量业务数据、索引、活动订阅和原生控件。首版暂缓变高行、异步数据提供器和 VM 池。

### 47.16 转场与引擎职责

#### 入场表现与窗口提交（阶段 10.2）

缓存的详情页从盾牌改为剑，动画第一帧就应显示剑。首次创建执行 `OnCreate`，本次传参执行 `OnSetArgs`，新打开执行 `OnOpen`。等待并应用异步准备结果后，按窗口和本次方向选定效果。需要动画时，只刷新入场范围的绑定，准备原生布局并确认可见行，再播放动画。各段停写并完成必要恢复后整批发布窗口和参数，按保护状态开放输入。未配置 MVVM 的项目不需要额外步骤。

**选择与播放分开。** 窗口及 `Pair` 方向的 `Select` 各执行一次，使用本次请求令牌。选择 `Transitions.None` 和直接指定它都跳过动画准备，不等待动画所需的可见行。需要查询行或控件布局时，在组内各段的 `Select` 或效果的 `Prepare` 中读取。强类型与注册式的 `Transitions.Async` 都向 `play` 传递本组实际播放令牌，操作取消时通知各段停写。各段的播放错误独立处理。

**第一帧的显示顺序。** 新开和缓存重开的窗口均在首次采样前就位。共用遮罩时，等待可见行期间保持原弹窗在遮罩上方，首次采样前依次置顶遮罩和新弹窗，撤回时恢复当前顶层弹窗。Panel 首次就位后，布局重测与提交沿用已有顺序。仅在较早受理的窗口迟到时，按受理顺序调整该容器中已就位的后续窗口。原生排序写入失败时立即逆序恢复。任何阶段无法撤回预览时停止同批发布。操作取消或框架提交失败时撤回本次入场，保持其余窗口的相对顺序，避免跨帧使用已失效的原生索引。

准备显示期间，原窗口身份和对外参数快照不变。项目的显示回调可在提交前执行，成功后才应发生的业务放在 `OnEntered`。窗口打开失败或取消时停用候选输入与订阅，迟到回执只负责必要清理。取消返回保留原本仅被覆盖的页和已创建行。项目对共享 VM 的写入及自定义效果仍由项目处理。

#### 列表与跨页面转场

打开详情只需 `await pages.PushAsync(Views.ItemDetails, itemId);`。需要效果时，项目可通过行查询获得当前图标或保存几何信息，使用自己的效果参数和已有播放能力。阶段 8 不修改导航接口，不添加动画来源参数、自动跟随或转场组与列表之间的协调。以下阶段 5 的独立转场设计不构成列表依赖。

阶段 5 接入强类型窗口与内嵌 Tab。旧注册式节点仍由原转场流程驱动，焦点迁移留待后续工作。以下示例中的效果和物品查找方法由项目提供。

#### 跨页面转场的来源

**同一件物品可以有不同入口。** [物品行](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L187)和[单独的查看按钮](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L265)都能打开物品详情。转场要从触发入口的图标展开。若项目允许鼠标点击时保留手柄焦点，点击盾牌时焦点可能仍在分类按钮上。仅凭详情的物品 ID 或当前焦点都无法唯一确定来源。

**项目决定关联目标。** 导航只接收窗口业务参数和转场配置。项目可以用进度系统的 `WithArgs` 保存物品 ID 和入口标识，或在效果中读取 `TransitionContext.Source` 与 `Target`。这两个属性指向实际参与切换的页面，缺失的一端为空。内核不保存控件、定位委托或焦点作为动画入口。

**等待后重新核对。** 项目在等待服务校验前记录稳定业务键。布局就绪后由项目核对控件仍绑定到同一物品。图标已失效时可以只跳过该段的表现，页面转场照常执行。

#### 引擎与项目管理控件焦点

**通过现有生命周期回调自定义。** 引擎和项目管理键盘与手柄导航、具体控件的选择和焦点恢复。Core 负责模态输入归属，阻止受保护或被遮挡的页面通过框架回调发起新操作，确定整批最终激活状态后通知页面。页面可以沿用现有的 [Godot 激活回调](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Godot/UINode.cs#L62) 和 [Unity 激活回调](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Unity/Runtime/UINode.cs#L65) 定制原生焦点。弹窗需要手柄默认选中取消时，可在该弹窗中覆写。普通页面无需写代码。多个节点可能同时激活，项目只在负责该交互的页面主动选中控件。

```csharp
// Godot 确认框，取消按钮已显示且可聚焦
protected override void OnActivated(StateChangeContext context)
{
    cancelButton.GrabFocus();
}
```

**原生行为的边界。** [Unity uGUI 导航](https://docs.unity3d.com/Packages/com.unity.ugui@2.0/manual/script-SelectableNavigation.html)支持自动与显式路径，[EventSystem](https://docs.unity3d.com/Packages/com.unity.ugui@2.0/api/UnityEngine.EventSystems.EventSystem.html)允许项目设置选中对象。[Godot 键盘与手柄导航](https://docs.godotengine.org/en/stable/tutorials/ui/gui_navigation.html)支持焦点邻居和自动查找方向目标。控件隐藏后可能失焦，键盘和手柄首选项可能需要项目主动设置。仅依赖引擎不保证返回时自动定位原物品。

**当前范围。** 保留现有适配器的输入保护和焦点辅助行为。原生事件仍可能到达背景控件，切换按钮等控件也可能改变自身状态。框架保证[受管理的操作](#输入保护)遵守模态归属，无需额外扫描控件或引入焦点服务。项目需要恢复虚拟行时，可按业务 ID 取得最新绑定的格子后调用引擎接口。

**Demo 与测试边界。** 核心测试验证输入归属、回调时序和受保护的业务操作。项目在引擎中验证焦点选择、返回目标和原生导航。直接派发原生事件与触发框架回调分开记录。

#### 一次切换统一选择一组转场效果

**背包与详情需要配合。** [Godot 背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientTransitions.cs#L13)识别另一侧是详情页时选择淡出或淡入。[详情页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemDetailsView.cs#L20)又判断另一侧是否为背包，选择图标展开或收回。[现有内核](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs#L69)分别查询离开页和进入页。两个条件分散，若只改一边，容易发生背包已经滑走而详情仍从原图标展开的情况。

**每次切换统一选择一组转场效果。** 同一组可以包含离开、进入和关联动画，也可以只播放其中一项。普通切换可复用默认配置，独立制作的动画可以组合使用。内核协调这次操作的启动、结束、取消、清理时序与提交。以下为项目可创作的示例。

| 业务操作 | 离开页 | 进入页 | 关联动画 |
| --- | --- | --- | --- |
| 从背包打开盾牌详情 | 背包淡出 | 详情淡入 | 盾牌图标展开 |
| 从详情回到背包，原物品仍可见 | 详情淡出 | 背包淡入 | 图标收回到按 ID 找到的格子 |
| 直接打开详情，没有来源图标 | 按项目普通切换配置 | 按项目普通切换配置 | 无 |

**同一组允许不同播放方式。** 可继续使用原生动画。时长、曲线和其他可调参数放在项目可编辑资源中。[购买后的奖励弹窗](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/RewardView.cs#L28)可在购买页保留显示时单独播放奖励页的 Timeline，普通弹窗可共用缩放淡入。整组只需一次选择，也不要求每次都播放两侧动画。

**操作与表现的关系。** `pages.PushAsync(Views.ItemDetails, itemId)` 仍能直接打开详情。只要组内配置了 `shared`，内核就执行该段。省略该段或由项目选择 `Transitions.None` 即可跳过。图标效果失败只影响这一段。详情页本身的资源加载失败仍终止打开。

#### 同一窗口的打开与关闭

**设置窗滑入、淡出。** 在 `OnCreate` 一次声明两个方向。`Transitions.Pair` 的 `open` 和 `close` 对应同一次打开及其关闭。下例的 `effects` 是项目在当前 UIContext 中共享的进度转场系统集合，`settings` 提供可编辑的参数。

```csharp
protected override void OnCreate()
{
    Transition = Transitions.Pair(
        open: effects.SlideIn.WithArgs(settings.Slide),
        close: effects.FadeOut.WithArgs(settings.Fade));

    BindClick("Panel/Close", () => this.CloseAsync());
}
```

两个方向使用同一种效果时只需写 `Transition = effects.SlideFade.WithArgs(settings.SlideFade);`，该效果通过 `context.Entering` 判断方向。单个效果只操作本窗口。某个方向无需动画时显式传入 `Transitions.None`。声明只绑定系统和参数，每次实际播放时才在对应系统中保留一行。

**背包与详情配合。** `Transitions.Group` 描述同一次切换中一起播放的效果。`exit` 作用于本次离开的页面，`enter` 作用于本次进入的页面，`shared` 作用于两端关联的控件。组中省略的部分保持不动。`Pair` 的每个方向接受单个效果或一组效果，组内各段只接受单个效果。构造时拒绝非法嵌套，动态选择时检查实际返回的组合。下例的各项都是项目已有的效果配置。

```csharp
var args = new IconArgs(itemId, settings.FlightSeconds);
var expandIcon = effects.Expand.WithArgs(args);
var collapseIcon = effects.Collapse.WithArgs(args);
var itemDetails = Transitions.Pair(
    open: Transitions.Group(
        exit: inventoryFadeOut, enter: detailsSlideIn, shared: expandIcon),
    close: Transitions.Group(
        exit: detailsFadeOut, enter: inventoryFadeIn, shared: collapseIcon));
```

`IconArgs` 是项目定义的结构体，实现 `ITransitionTiming`，携带物品 ID 和以秒为单位的时长。玩家选择物品时传入组合效果。

```csharp
await pages.PushAsync(Views.ItemDetails, itemId, transition: itemDetails);
```

打开时只选 `open`。稍后玩家按返回键，`await pages.PopAsync();` 直接返回背包，使用本次打开保存的 `close`。若返回调用显式指定 `transition`，以本次返回参数为准。返回时若原物品已消失，由项目跳过图标表现。调用时构造非法组合仍直接报错。运行中的视觉效果异常通过宿主日志报告。独立的 Tab 切换直接用单个效果或一组效果，每次按实际起点与目标选择。

#### 转场配置的三层优先级

**同一页面有多种入口。** [背包的两个入口](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientPage.cs#L187)打开物品详情都需要关联动画。[购买确认结束后](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/ClientItemVm.cs#L35)购买页仍在，项目可以让奖励窗播放特别演出。若奖励窗也从其他页面进入，就需要区别普通打开和购买成功。项目中的转场资源由编辑器或代码引用。

**容器默认 → 页面配置 → 调用时覆盖。** 容器设置通用效果，被打开的页面可携带一整组转场，调用时传入的 `transition` 优先级最高。每次只选一组，来源页和目标页不会各选一次。页面配置随页面资源复用，无需在容器内登记来源页与目标页的组合。

```csharp
// 创建容器时指定通用效果
pages.DefaultTransition = pageSlide;
dialogs.DefaultTransition = popup;
```

**页面配置。** 在物品详情页的场景或预制体中指定 `itemExpand`。也可以在该 View 的 `OnCreate` 中用代码声明同一组效果。页面不指定时继承容器默认值。以下示例采用代码配置。

```csharp
protected override void OnCreate()
{
    Transition = itemExpand;
}
```

```csharp
// 详情页自带图标展开效果
await pages.PushAsync(Views.ItemDetails, itemId);

// 本次改用淡入淡出，直接返回时沿用配套效果
await pages.PushAsync(Views.ItemDetails, itemId, transition: fade);
```

**统一选择。** [当前内核](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs#L18)已有节点优先于容器的规则，但[会分别选择进出两侧的效果](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs#L69)。新版在目标页配置可用后只解析一次。该组负责离开、进入与关联效果，播放期间不重复解析。只有未指定时才继承，资源错误直接报告。

```csharp
var group = request.Transition
    ?? target.Transition
    ?? container.DefaultTransition
    ?? ui.DefaultTransition; // 初值为 Transitions.None
```

**奖励弹窗示例。** 普通弹窗共用容器的缩放效果。奖励窗固定的演出可以随页面声明。若仅购买成功时使用特殊演出，可在购买成功的调用点传入 `transition: purchaseReward`，其他入口仍使用奖励窗本身的配置。

#### 显式覆盖本次打开及其直接返回

**直接返回原页面时使用本次打开所选转场组的返回效果。** 从背包以 `transition: fade` 打开盾牌详情，`PopAsync()` 直接回到这个背包时详情淡出。返回请求另行指定转场时以该请求为准。显式的 `Transitions.None` 同样保留到直接返回。打开时没有配置任何效果，则返回时可以使用新设置的默认效果。下一次正常打开详情重新解析配置。

| 已用 `transition: fade` 打开盾牌详情 | 选择依据 | 动画结果 |
| --- | --- | --- |
| `PopAsync()` 回到原背包 | 本次打开保留的转场组 | 使用淡出的返回效果 |
| 显式指定 `PopAsync(transition: slide)` | 本次返回请求 | 使用指定组的返回效果 |
| 直接返回本次打开的单实例背包 | 实际返回对象与来源打开记录一致 | 同样使用淡出 |
| 之后重新打开详情，未指定转场 | 重新选择当前适用的转场组 | 使用项目配置的图标展开 |

**识别直接返回。** 按实际参与的打开记录判断，覆盖[重复打开下层单实例背包](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Tests/DemoApp.FrameworkTests.cs#L22)和指定原引用返回的场景。只在打开成功提交后保留转场组配置引用和来源打开身份。直接返回时框架为本次播放分配独立状态。布局就绪后项目在准备阶段复核绑定。取消返回后仍保留原记录，直至关闭提交。缓存重开不继承旧覆盖。

**跨层返回。** 假设栈为大厅、背包、物品详情。直接 `PopToAsync(home)` 时，详情与大厅没有配套打开关系，按本次调用、大厅页面配置和容器默认效果的顺序选择一组。只为详情和大厅播放，不借用原背包图标。背包不重新显示，随已移除的历史在提交后清理。延续[只选择当前页与目标页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/TransitionSelectionTests.cs#L60)与[跳过中间页后按顺序清理](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/tests/UIFramework.Tests/WindowStackTests.cs#L188)的行为。

#### Tab 切换与方向

**商店切换分类。** [Godot 商店](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scenes/Client/Shop.tscn#L483)的分类按钮依次为装备、材料、礼包。[现有 Tab](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/Containers.cs#L522)切换当前项，不维护页面返回栈。首显选装备，材料和礼包各自在首次请求切换时初始化。先后关系不能取决于哪一项先完成初始化。

**切换规则。** 各次 `SwitchAsync` 独立选择效果，优先读取调用参数，其次是目标 Tab 项的转场配置，再看 Tab 容器的默认值。相邻两次恰好切回原项，也没有打开和关闭一对窗口的关系。显式覆盖只用于当前切换。初选项随父页首显。

```csharp
// 装备和礼包都未单独配置转场
tabs.DefaultTransition = categorySlide;

// 本次从装备切到礼包，显式使用淡入淡出
await tabs.SwitchAsync("礼包", transition: fade);

// 从礼包切回装备，重新解析后使用容器的滑动转场
await tabs.SwitchAsync("装备");
```

**Tab 提供条目声明顺序，转场自行决定表现。** 顺序来自编辑器中排列的条目或代码中的声明次序，与初始化完成顺序无关。转场上下文的 `SourceIndex` 和 `TargetIndex` 提供起点和目标的声明序号，缺失的一端为 null。横向滑动可把先后关系映射到左右，垂直滑动可映射到上下，淡入淡出可以忽略顺序。内核无需读取原生控件坐标或规定滑动方向。

**排队时的起点。** 请求受理时保留目标，轮到执行时读取当前已提交项。假设装备页上连续请求礼包和材料。若礼包切换成功，第二次从礼包切到材料。若礼包准备失败且材料请求仍有效，第二次从装备切到材料。两次都只处理实际参与的两项，不为过渡而显示中间分类。

| 商店的声明顺序为装备、材料、礼包 | 提供给动画的序号示例 | 项目选用从左到右的横向滑动时 |
| --- | --- | --- |
| 装备直接切到礼包 | `0 → 2` | 礼包从右侧进入，材料不参与 |
| 接着从礼包切到材料 | `2 → 1` | 材料从左侧进入 |
| 礼包准备失败后从装备切到材料 | `0 → 1` | 材料从右侧进入 |
| 装备切到礼包时显式指定淡入淡出 | `0 → 2` | 本次淡入淡出，转场可以忽略序号 |

#### 原生动画的表现由项目自行管理

**框架不内置原生动画属性恢复机制。** 编辑器不提取恢复清单，运行时不扫描轨道或控件树来保存、回写项目动画属性。项目按自身需求决定保留终态、还原控件、移除临时对象或停止粒子。没有清理需求时无需为此编写代码。

**自定义转场的范围（当前版本，已确认）。** 项目可以调整参与转场的 View 的位置、缩放和透明度。临时效果可放在这些 View 内部，或放在不影响托管窗口层级的已有独立特效层中，由项目创建和清理。例如切换到 Tab B 时，可把阴影放在 B 的内容节点下。当前版本不支持自定义转场插入与托管窗口同级的临时节点，也不支持更换窗口的父节点、调整同级顺序或切换显隐。

**框架仍然负责的工作。** 内核协调播放、取消和结构提交。适配器停止它接管的播放、解除自己的订阅、还原自己改动的播放器设置。内置效果自行清理其临时变化。容器管理托管窗口的父子关系、同级顺序、显隐和输入保护，负责恢复框架临时调整的顺序。

**项目示例。** [Unity 奖励页](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Unity/Assets/Scripts/RewardView.cs#L25)自行记录要恢复的控件属性。[Godot 演出](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientModals.cs#L92)自行关闭临时粒子。[物品图标转场](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemPartnerTransition.cs#L99)移除飞行图标并恢复两端原图。以上处理保留在项目层。项目清理失败须可观察，不能掩盖更早的播放异常。

#### 可选转场的失败隔离

**窗口操作决定转场寿命。** 打开物品详情时，飞行图标的代码即使抛错，详情仍能淡入，玩家仍能查看物品。强类型窗口、内嵌 Tab 和注册式容器遵循同一规则。项目无需传递额外参数或选择错误策略。

| 发生的事 | 处理 | 对窗口操作的影响 |
| --- | --- | --- |
| 选择、创建或准备效果时出错 | 经 `UIContext.Report` 将原异常交给宿主。跳过出错的效果，不重试，不换用备用动画 | 其他效果照常启动 |
| 采样、播放出错或某段自行取消 | 结束该段。继续观察其余段，等待各段停止写入 | 保持输入保护，满足提交条件后正常进入或退出 |
| 窗口操作取消、父页退出或参与页面失效 | 通知相关效果全部停写，等它们退出并清理 | 按操作的取消或失效原因收尾，禁止迟到写入 |
| 窗口资源、必要布局、原生显隐、输入、遮罩或层级恢复失败 | 保留原始错误并执行框架的失败处理 | 不发布不安全的页面状态 |

在效果回调里判断取消时，以请求和页面的实际寿命为准。仅凭效果抛出的 `OperationCanceledException` 不能取消导航。异步效果返回的任务代表该段已经停写。临时图标等项目资源由项目清理，框架继续负责原生页面结构和输入。

#### 整组转场结束后统一清理

**先播完的段停止更新，等整组结束后统一清理。** 从背包打开详情时，若图标先到位，详情页仍在淡入，内核只记录图标段播放结束，暂不执行它的清理。项目可以让临时图标继续显示，等整组结束时再交还原图。具体表现由项目和原生播放设置决定。

| 图标飞行已完成，详情仍在淡入 | 统一清理前 | 统一清理后 |
| --- | --- | --- |
| 详情正常播完或业务正常提前停止 | 整组确认不再写入，图标段与详情段都参与清理 | 本次其余条件满足后才提交详情 |
| 父页关闭导致取消 | 请求所有仍在播放的段停止，等它们不再写入 | 不提交详情。先恢复已提交的页面结构，再退出父页 |
| 详情淡入失败 | 记录原异常。其他效果继续，停写后各自清理 | 窗口仍有效且必要准备和恢复完成时提交详情 |

**每次播放的清理只执行一次。** [现有转场流程](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/src/UIFramework.Core/TransitionFlow.cs#L129)等待参与的播放任务结束才收尾。强类型内核将已完成的段移出每帧推进范围，保留本次清理所需的状态。最后一段停写后，在结构提交前统一调用已登记的项目清理。重复或迟到的播放回执不再次触发清理。窗口关闭后可跨帧完成的资源销毁仍按窗口清理规则执行。

**清理边界。** 一个效果清理时抛错，记录原异常并继续其余清理。即使只完成了部分准备，已登记的清理仍只执行一次。项目的表现清理异常不改变窗口结果。框架若无法恢复必要的原生状态，仍按[原生状态写入失败](#原生状态写入失败的处理)处理。

#### 代码自定义转场的公开 API

**已选用类式自定义转场。** 项目继承 `TransitionSystem<TState, TArgs>` 定义进度动画。类实例可供多个 View 共用。每段播放单独保存可写的 `TState` 和只读的 `TArgs`，两者均为结构体。`TArgs` 实现 `ITransitionTiming`，提供以秒为单位的 `DurationSeconds`。系统在准备时采样起点，零时长只采样终点。可重写 `Evaluate` 应用项目曲线。项目只需实现 `Process`，按需重写 `Prepare` 和 `Cleanup`。异步播放器沿用独立的播放接口。

**背包图标展开。** [现有转场](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemPartnerTransition.cs#L54)根据当前进度计算两端矩形并移动图标。[播放方法](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ItemPartnerTransition.cs#L88)还自行等待下一帧、检查取消、累加时间和报告进度。前一部分由项目定义，后一部分可复用内核的帧调度。

**同时提供进度回调和异步播放接口。** 同一次切换中，图标飞行可以由内核逐帧传入进度，详情页淡入可以由项目播放器完成。每段只使用一种驱动方式，各段独立报告错误，共用操作取消信号，在整组停写后清理。Unity Timeline 和 Godot AnimationPlayer 继续由适配器接入。

**进度回调 `Process`。** 内核按可编辑的时长和曲线计算进度。项目在准备时将本次的起点、终点与临时图标写入 `FlightState`。每次采样读取同一坐标系下的最新矩形，适配播放期间的布局变化。

```csharp
public override void Process(float progress, ref FlightState state, in FlightArgs args)
{
    var from = Rectangle(state.From);
    var to = Rectangle(state.To);
    state.Icon.Position = from.Position.Lerp(to.Position, progress);
    state.Icon.Size = from.Size.Lerp(to.Size, progress);
}
```

**异步播放 `Transitions.Async`。** 项目播放器返回 `Task`，由适配器在 UI 线程登记结果。每次播放只启动一次，无需逐帧调用该段的 `Process`。项目播放器收到取消请求后应停止写入，确认停写后才能结束操作。可选的第二个委托在整组停写后执行。

```csharp
var reveal = Transitions.Async(
    context => _player.PlayAsync(context.CancellationToken),
    context => RestoreIcon(context.Node));
```

**两段各自结束，整组统一清理。** 图标先到位就停止采样，淡入先完成就停止跟踪该段播放。临时图标和原图可见性的恢复留到整组停写后执行。单段异步方法的 `finally` 只适合处理该段立即可以释放的资源。

#### 进度转场由系统持有播放数组

**已确认由转场系统保存每次播放的数据。** 同一 UIContext 中，多个 View 可以共用一个效果系统。每个系统实例管理自己的数组，View 只声明效果。打开和关闭可使用不同系统，也可共用同一系统并传入不同参数。异步播放器仍按每次播放独立管理。

**两张对比卡同时入场。** [对比卡](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/CompareView.cs#L17)按位置选择[入场方向](https://github.com/Zzz-x1/CommonGameUI/blob/1c08d220ce4b9382b774388dad37038f09aaad77/Demo/Godot/Scripts/ClientTransitions.cs#L78)。左右卡共用一个滑入系统，分别保存自己的控件、初始位置和偏移量。取消左卡后，右卡继续播放。左卡重新打开即使复用了原来的槽位，旧回执也无法影响新卡。

**[独立原型](../tests/TransitionSystemProbe/TransitionSystem.cs)的存储方式。** [Core 实现](../src/UIFramework.Core/TransitionSystem.cs)沿用这套布局。

- `Playback[]` 连续保存每段的状态、参数、计时和槽号。前 `ActiveCount` 行参与本帧采样，其余已占用行等待准备或整组清理。数组按需扩容，保留峰值容量到系统释放。
- `Slot[]` 记录槽位对应的行号和代次，空闲槽串成链表。转场组持有值类型句柄（系统、槽号、代次）。移动行时更新映射，槽位再次分配时使用新代次。组无需持有数组下标或跨帧引用。
- `WithArgs(in args)` 绑定参数值，预留行时写入本次参数。结构体内的引用仍指向原对象。回调只在执行期间借用 `ref TState` 和 `in TArgs`，传参无需装箱。控件和临时对象存入状态，不能写入共享系统字段。

| 时机 | 框架负责 | 背包图标动画的项目代码 |
| --- | --- | --- |
| 两端内容与必要布局就绪 | 预留行并先登记句柄，再调用 `Prepare`。成功后将该行移入活动区 | 取得两端控件，保存原图状态，创建临时图标 |
| 播放 | UI 线程每帧推进一次系统，只对活动行调用 `Process` | 按进度调整图标 |
| 本段先结束、取消或失败 | 与活动区末行交换，移出采样范围，保留状态。继续处理换入的未采样行 | 临时图标可停在终点，等待详情淡入 |
| 整组停写 | 对已开始准备的段各调用一次 `Cleanup`，包括准备中途失败的段 | 移除临时图标，只恢复本次实际改动的原图 |
| 释放行 | 在 `finally` 中用最后一行填补空位，清空尾行引用并回收槽位。未开始准备的行直接释放 | 下次准备重新取得控件和初值 |

**顺序与边界。** 回调期间不得重入修改数组。完成回执只登记结果，内核在既有调度边界处理待办、整组清理及提交。数组遍历顺序随交换而变，独立请求仍按受理顺序提交。准备、采样和清理错误按效果分别报告。

**开销边界。** 首次使用及并发量超过容量时会分配数组。分别测量扩容与容量稳定后的预留、采样、停止和释放。独立原型使用线性进度和模拟控件，覆盖上述存储操作。集成验证与测量边界见[阶段 5](kernel-rewrite-plan.md#阶段-5-转场与宿主调度)。

#### 格子复用期间的效果安全

项目可在效果开始时复制图标的纹理和矩形到独立的临时控件。若需跟随原格子，在每次读取或恢复原生控件前重查业务键、行引用及绑定代次。盾牌被移除、格子换成药水时，只清理自己创建的临时控件，不改写新图标。列表不冻结，也不持有播放状态。

## 48. 资源预加载与实例预热

进入关卡时可以确定设置、商店、道具购买和结算会用哪些资源，具体道具、结果和商店内的挂点要到打开时才知道。第 10 节的纯资源预加载仍会把克隆开销留给首次打开。提前打开又会触发输入、参数检查和业务回调。项目需要在加载期间先创建关闭的显示实例。

保留 `UIContext.PreloadAsync<T>()` 和按类型重载的原有语义。调用方可以在取得资源后，在宿主线程同步调用 `UIResourceLease.PrewarmInstance()`。资源加载与创建可以分帧安排。预热不执行注册工厂、参数设置、配置、逻辑挂载、MVVM 初始化或转场，也不进入容器的可见项、历史或缓存。

- 实现 `IPrewarmableUIResource` 的资源为下一次 `Instantiate(mount)` 保留一份未使用实例。同一 Context 内按资源路径共享。取用前重复请求幂等，不同路径互不影响。没有该能力的后端仍可只加载资源，显式要求预热时报 `NotSupportedException`。
- Unity 在未激活的层级下克隆，副本保持关闭。Godot 将隐藏的 Control 留在场景树外。首次实际创建窗口时挂到本次指定的位置，再按普通开窗流程完成原生准备、参数、绑定和业务生命周期。已有 Single 或 KeepAlive 实例仍优先复用，不消耗预热副本。
- 副本交给窗口之后，窗口持有自己的资源。释放最后一份资源持有或销毁 Context 时清理未使用的副本。没有后台自动补充或实例池。预热不会消除首次布局、VM 初始化和入场动画的成本。

## 49. 窗口操作与生命周期归属

**目标与时序。** 容器接收打开和导航请求。针对单次打开的操作直接调用 `room.HideAsync()`、`room.ShowAsync()` 和 `room.CloseAsync()`。隐藏保留打开身份、参数和子树，失去可见性及交互。显示时仍受父级、模态归属和输入保护限制。关闭结束这次打开，按定义销毁或缓存。异步操作保留 `Async` 后缀，入队后由 UI 线程执行。

**View 内默认操作当前打开。** `this.CloseAsync()`、`this.HideAsync()` 和 `this.ShowAsync()` 在调用时确定目标，排队期间不会改指向复用后的窗口。显隐仅适用于独立显示的 Panel 窗口。`this.DestroyAsync()` 仍按节点归属释放独立节点，执行前校验打开身份，内嵌节点只能随所属实例一起释放。需要跨等待保留原目标时，在等待前保存 `var opening = Self`。

**Tab 页显隐。** `EmbeddedTabs` 和 `TabContainerNode` 通过 `tabs.SwitchAsync(name)` 选择页面，通过 `tabs.HideAsync()` 清空选择。直接调用 `page.ShowAsync()` 或 `page.HideAsync()` 时请求先入队，内核执行时以 `InvalidOperationException` 拒绝。即使页面已选中或显隐状态已符合请求也一样。限制仅针对 Tab 页，页内普通子节点和其他节点沿用原有显隐规则。

**清空请求。** Panel、Stack 和 Modal 仅提供无参数的 `UIOperation CloseAllAsync()`。调用时只入队，调用方不能撤回。UI 线程上的内核负责执行，容器销毁或上下文关闭仍按生命周期规则终止未完成的工作，失败时向等待方传递原始异常。

**清空范围。** 保留目标容器。内核按受理顺序取消该容器中排在清空之前、尚未提交的打开请求，并一次提交所有已打开窗口的关闭，包括隐藏窗口。Panel 混用强类型和注册式窗口时，两类窗口一起提交或回滚。清空请求等待自身目标的必要清理。

**取消与日志。** 请求正常响应取消时，等待方通过 `await` 收到 `OperationCanceledException`，框架不为此次取消记录错误。若清理另有失败，仍单独报告。

**比赛结束。** HUD 在独立层。玩家点击背包时，HUD 的 `BindClick` 提交并观察 `panels.OpenAsync(Views.Inventory)`。同帧收到比赛结束事件后，游戏继续提交以下三个请求。

```csharp
var clear = panels.CloseAllAsync();
var showResult = panels.OpenAsync(Views.Result, result);
var notify = panels.OpenAsync<NotificationView>();
await Task.WhenAll(clear.AsTask(), showResult.AsTask(), notify);
```

清空会取消此前尚未提交的背包请求。后受理的结算页和通知各自执行，可分别取消。内核不会因请求相邻而配对、关联取消令牌、互等清理或共享结果。仍按既有规则调度冲突操作、提交就绪批次和恢复输入。清空无需等结算页加载。清空成功后，只保留打开成功的窗口。结算页失败或取消时通知仍可打开，两者都失败则 Panel 为空。`Task.WhenAll` 仅供调用方等待三个结果。

**匹配成功。** 游戏先在独立的常驻 Modal 打开加载页，等待 `screens.CloseAllAsync()` 清理房间、背包和详情。切换场景按游戏需求执行。战斗初始化和战斗 UI 就绪后才关闭加载页。业务负责失败时提供重试或返回。

**实例所有权。** 缓存归属见第 24 节。`node.DestroyAsync()` 释放独立节点和它的子树。`IsNested` 标识父资源自带并绑定的子节点，包括内嵌 Tab。动态打开的窗口有独立寿命。内嵌节点不得单独销毁或释放，跟随所属实例一起移动，最终由所属实例释放。引擎意外销毁时清理过期记录，避免再次销毁原生对象。

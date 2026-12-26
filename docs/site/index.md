# CommonGameUI 文档

用 C# 管理游戏 UI 的窗口、页面历史、Tab、弹窗与生命周期，控件和布局使用引擎原生资源。

**CommonGameUI 仅支持单线程使用。** 所有框架 API 都在[创建 `UIContext` 的 UI 线程](manual/async-and-errors.md#在-ui-线程继续执行)上调用，`await` 之后也一样。

| 入口 | 你将学到什么 |
| --- | --- |
| [Getting Started](getting-started/index.md) | 在 Godot 或 Unity 中创建并接入第一个窗口 |
| [Manual](manual/concepts.md) | 按实际游戏场景理解实例、生命周期、资源和动画 |
| [Integrations](integrations/custom-engine.md) | 引擎适配与自定义资源后端 |
| [Samples](samples/index.md) | 运行「星庭远征」客户端与常见业务组合 |
| [API Reference](api/index.md) | 核对签名、默认值和操作语义 |
| [Troubleshooting](troubleshooting.md) | 查找常见接入错误与当前限制 |

[English](en/index.md)

## 许可证

框架源码采用 [MIT License](https://github.com/Zzz-x1/CommonGameUI/blob/main/LICENSE)。Demo 的第三方素材遵循各自的许可与署名记录。

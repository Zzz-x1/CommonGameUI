# CommonGameUI Documentation

Manage game windows, page history, tabs, dialogs and lifecycle in C#. Use native engine resources for widgets and layout.

**CommonGameUI is single-threaded.** Use all framework APIs on the [UI thread that created `UIContext`](manual/async-and-errors.md#resuming-on-the-ui-thread), including after an `await`.

| Entry | What you will learn |
| --- | --- |
| [Getting Started](getting-started/index.md) | Create and connect your first window in Godot or Unity |
| [Manual](manual/concepts.md) | Understand instances, lifecycle, resources and animation through game scenarios |
| [Integrations](integrations/custom-engine.md) | Engine adapters and custom resource backends |
| [Samples](samples/index.md) | Run the Star Court client and combine common UI flows |
| [API Reference](api/index.md) | Check signatures, defaults and operation semantics |
| [Troubleshooting](troubleshooting.md) | Resolve integration errors and understand current limits |

[简体中文](../index.md)

## License

Framework source is licensed under the [MIT License](https://github.com/Zzz-x1/CommonGameUI/blob/main/LICENSE). Third-party Demo assets retain their own licenses and attribution requirements.

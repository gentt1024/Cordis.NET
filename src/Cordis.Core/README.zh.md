# Cordis.NET.Core

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Core/README.md) | 中文

构建进程内插件应用，使用服务、依赖驱动的激活、事件和插件实例所属的清理。Core 不需要 Node、网络服务器或 Remote。

## 安装

使用 .NET 10 SDK，并保持 Cordis.NET 包版本一致。安装最近发布的预览版（`0.2.1-alpha.4`）：

```console
dotnet add package Cordis.NET.Core --version 0.2.1-alpha.4
```

本文档描述 `main` 当前源码契约（DSH `0.2.2-rc.5` / Cordis `4.1.0`，面向下一目标版本 `0.2.2-alpha.1`）。在 `0.2.1-alpha.4` 之后引入的变更（包括下方新的 `LogLevel` 数值顺序）适用于基于本源码构建的内部候选制品及即将发布的 `0.2.2-alpha.1`，不包含在已发布的 `0.2.1-alpha.4` 包中。详见 [CHANGELOG（英文）](https://github.com/gentt1024/Cordis.NET/blob/main/CHANGELOG.md)。

## 按任务使用

从[第一个插件](https://github.com/gentt1024/Cordis.NET/blob/main/docs/getting-started.zh.md)开始。完整控制台程序注册插件、读取服务、输出 `41`，然后释放插件。

应用代码通过 `Context.RunAsync` 进入 Cordis。`Plugin<T>` 定义插件，返回的 `Fiber` 表示其注册实例。[核心概念](https://github.com/gentt1024/Cordis.NET/blob/main/docs/core-concepts.zh.md)说明服务视图、依赖与 effect。需要由配置选择模块和实例时，再添加 Composition。

## 日志等级与保留期

在 `main`（面向 `0.2.2-alpha.1`）中，阈值包含所选等级及数值更小的等级：`Error` 为 `0`，`Warn` 为 `1`，`Info` 为 `2`，`Debug` 为 `3`。导出器依次读取 `Levels` 中的同名项、`Levels["default"]`、logger 拦截配置，最后回退到 `Info`。`new DelegateLogExporter(write)` 继承阈值，第二个参数传 `(int)LogLevel.Warn` 时只接收错误和警告。

从已发布的 `0.2.1-alpha.4` 升级至内部候选制品或 `0.2.2-alpha.1` 时，请重新编译使用枚举值或省略委托导出器等级参数的消费者。已保存的消息记录中，旧 `Info`（`1`）应改为 `2`，旧 `Warn`（`2`）应改为 `1`。筛选阈值应按所需消息迁移：旧值 `1` 包含 `Error` 与 `Info`，新顺序下没有完全等价的连续阈值；旧值 `2` 包含 `Error`、`Info`、`Warn`，新值 `2` 仍包含这三类消息。原先实现 `Level` 的自定义导出器应将显式默认阈值放入 `Levels["default"]`。

缓冲区保留结构化参数，包括异常。来自可回收插件的对象可使其程序集继续存活。调小 `BufferSize` 后，下一条符合等级的消息会触发裁剪。导出器自行保留的消息引用由该导出器释放。

## 生命周期与支持范围

Fiber 拥有自己的注册与已登记的清理。撤销服务不会释放被注册对象。`WaitAsync` 等待当前生命周期工作，缺少依赖时 Fiber 仍可能处于 pending。静态应用支持 Native AOT；运行时 DLL 加载由 Clr 提供，需要普通运行时。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

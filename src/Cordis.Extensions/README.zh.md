# Cordis.NET.Extensions

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Extensions/README.md) | 中文

通过 `ProfileSession` 运行应用的配置 Profile，协调刷新与 HMR，并提供定时器和控制台服务。本包基于 Core 与 Composition。

## 安装

Cordis.NET `0.2.2-alpha.2` 统一面向 `net11.0`（SDK `11.0.100`，C# 14）。请在 `.NET 11` 工程中使用版本一致的 Cordis.NET 包：

```console
dotnet add package Cordis.NET.Extensions --version 0.2.2-alpha.2
```

本版沿用 DSH `0.2.2-rc.5` / Cordis `4.1.0`。从 `0.2.2-alpha.1`（`net10.0`）或更早版本升级见[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md#当前基线与作者迁移)；当前 NuGet 公开发布状态见[发行与源码状态](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#当前支持与发行状态)。

## 按任务使用

使用 `Profiles.LoadAsync(profileDirectory, installationBundles, localBundles)` 加载 Profile，并构造 `ProfileLaunch(profile, home, overlays, installationBundles, localBundles)`。`ProfileSession.StartAsync(configurationPath, launch, modules, enableHmr: true)` 拥有 Context、Loader、配置 include 与可选监听器。编辑及包操作使用 `session.ConfigurationOperations`，让它们共用会话队列。参考[编写进程内插件与应用](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.zh.md#启动与配置应用)或完整的[托管应用示例](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.zh.md)。

关闭监听后仍可调用 `RefreshAsync` 手动刷新，检查返回的 `ProfileReloadResult`，包括 `RequiresRestart` 与警告。开发 Host 也可在提供 `PreparePackageRoutesAsync` 与 `enableHmr: true` 的同时设置 `ProfileLaunch.GetLocalBuildPointersAsync`，按需启用已授权本地 CLR 构建完成指针的自动协调（默认关闭，见 [CLR 制品指南](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md#在运行中的-profile-接管完成输出)）。

## 读取定时器节拍

在所属 Context 中创建 interval，用一个 `await foreach` 循环消费。定时器立即启动，没有等待读取时丢弃节拍。CLR 枚举器只有一个共享的 `Current`，每次 `MoveNextAsync` 完成后才能发起下一次读取。重复枚举或重叠读取会被拒绝。此 API 的范围不包含 JavaScript 迭代器的并发 FIFO 读取和终止返回值。

释放枚举器会结束等待读取。所属 Fiber 退出时，等待读取收到 `ObjectDisposedException`；调用方取消时会保留原取消令牌。释放防抖或节流委托会取消尾部回调，之后调用该委托也不会触发回调。仍然有效的节流委托即使启用 `noTrailing: true`，经过延迟后仍可再次触发前沿回调。

## 生命周期与支持范围

释放会话会停止它拥有的运行时与监听器。HMR 协调更新，不提供业务事务，也不强制终止任意业务工作。静态应用可使用 Native AOT；动态 CLR 加载与可选 `!!js` 表达式分别需要普通运行时适配器。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

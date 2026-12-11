# Cordis.NET.JavaScript

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.JavaScript/README.md) | 中文

通过 Jint 求值可信 `!!js` 配置表达式，并访问当前 Cordis 服务视图。配置需要 JavaScript 表达式时再添加本包。

## 安装

Cordis.NET `0.2.2-alpha.3` 统一面向 `net11.0`（SDK `11.0.100`，C# 14）。请在 `.NET 11` 工程中使用版本一致的 Cordis.NET 包：

```console
dotnet add package Cordis.NET.JavaScript --version 0.2.2-alpha.3
```

本版沿用 DSH `0.2.2-rc.5` / Cordis `4.1.0`。从 `0.2.2-alpha.1`（`net10.0`）或更早版本升级见[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md#当前基线与作者迁移)；当前 NuGet 公开发布状态见[发行与源码状态](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#当前支持与发行状态)。

## 按任务使用

向 `Loader`、`ApplicationBoot` 或 `ProfileSession` 传入 `new JintExpressionEvaluator()`。没有 evaluator 时，原始 `!!js` 表达式会明确失败。`ApplicationBoot.BootAsync` 会提供 DSH Home 路径服务，`BootGenericAsync` 不会；`ProfileSession` 使用其启动配置中的 Home。详见[启动与配置应用](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.zh.md#启动与配置应用)。

求值器通过当前 Context 提供 CLR 视图与函数，不提供 Node 模块或 Node 全局对象，求值不需要安装 Node。

## 生命周期与支持范围

使用普通 .NET 运行时，本适配器不支持 Native AOT。每次求值创建新的 Jint engine。`Timeout` 与 `MaxStatements` 限制求值工作，但不保证不可信代码安全。表达式可以访问提供的 Host 能力，因此只执行可信配置。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

# Cordis.NET.Hosting

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/README.md) | 中文

将一个 Cordis 根 Context 接入 Microsoft Generic Host 的启动与退出，将选定 DI 服务提供给 Cordis，同时保留容器的资源所有权。

## 安装

Cordis.NET `0.2.2-alpha.3` 统一面向 `net11.0`（SDK `11.0.100`，C# 14）。请在 `.NET 11` 工程中使用版本一致的 Cordis.NET 包：

```console
dotnet add package Cordis.NET.Hosting --version 0.2.2-alpha.3
```

本版沿用 DSH `0.2.2-rc.5` / Cordis `4.1.0`。从 `0.2.2-alpha.1`（`net10.0`）或更早版本升级见[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md#当前基线与作者迁移)；当前 NuGet 公开发布状态见[发行与源码状态](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#当前支持与发行状态)。

## 按任务使用

在已有 Generic Host 的应用中通过 `services.AddCordis(...)` 注册 Cordis：

```csharp
services.AddCordis(options => options
    .Borrow<MyService>("service")
    .Configure(async (ctx, sp, cancellationToken) =>
    {
        // Mount Loader, register plugins, or attach services inside the Cordis execution domain.
    }));
```

`Borrow<T>(name)` 将已注册的 DI 服务暴露给 Cordis 而不转移所有权；`Configure` 在 Cordis 执行域中运行异步启动逻辑。见[公共选项与实现](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/CordisHostExtensions.cs)与[启动与配置应用](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.zh.md#启动与配置应用)。

独立应用可直接使用 Core 的根 Context，Hosting 是可选包。

## 生命周期与支持范围

Generic Host 协调根 Context 的启动与退出，启动失败会释放该 Context。借用服务在退出时撤销，由原容器负责释放。这个静态适配器支持 Native AOT；动态插件与 serializer 选择仍有各自限制。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

# Cordis.NET.Hosting

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/README.md) | 中文

将一个 Cordis 根 Context 接入 Microsoft Generic Host 的启动与退出，将选定 DI 服务提供给 Cordis，同时保留容器的资源所有权。

## 安装

已发布的 `0.2.2-alpha.1` 交付 `net10.0` 制品，可由 `.NET 10` 或 `.NET 11` Host 消费；请保持 Cordis.NET 包版本一致：

```console
dotnet add package Cordis.NET.Hosting --version 0.2.2-alpha.1
```

本版采用 DSH `0.2.2-rc.5` / Cordis `4.1.0`，升级见[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md)。若 Host 负责动态 CLR 插件加载与热替换，推荐实际运行于 `.NET 11`（见[选择 Host 运行时](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md#选择-host-运行时)）；下一开发基线计划全面迁移至 `net11.0`（尚未发布）。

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

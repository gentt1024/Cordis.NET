# Cordis.NET.Clr

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr/README.md) | 中文

从完整制品目录加载独立部署的 CLR 插件、替换代码并请求协作卸载。开发分支中，Profile 安装和本地源码求值由同版本的 `Cordis.NET.Clr.Toolchain` 提供。

## 安装

Cordis.NET `0.2.2-alpha.2` 统一面向 `net11.0`（SDK `11.0.100`，C# 14）。请在 `.NET 11` 工程中使用版本一致的 Cordis.NET 包：

```console
dotnet add package Cordis.NET.Clr --version 0.2.2-alpha.2
```

**运行时基线：**`.NET 11` 修复了 `.NET 10` 中 `TypeDescriptor` 静态缓存持有可回收类型的问题（[dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)，已在 `.NET 11` 通过 [dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619) 修复）。即使在 `.NET 11` 上，残留托管引用（委托、`Type` 引用、未结束任务、事件订阅）仍会阻止 `AssemblyLoadContext` 回收，操作系统文件句柄则会单独阻止回收后的物理文件删除。详见[选择 Host 运行时](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md#选择-host-运行时)、[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md#当前基线与作者迁移)（含历史 `0.2.2-alpha.1` `net10.0` 说明）与[发行与源码状态](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#当前支持与发行状态)。

## 按任务使用

本地源码构建、`Prepare → Publish → Validate → LoadDirectory` 稳定制品交付、多入口 bundle 与代码替换均见 [CLR 制品指南](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md)。完整本地源安装见[独立插件](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedPlugin/README.zh.md)及[应用示例](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.zh.md)。准备插件源码需要选定的 .NET SDK 与显式源，启动已准备制品不重新构建。

注册 `ClrModuleDefinition`，通过 `sharedContracts` 传入 Host 的精确附加合同程序集。托管安装使用 `session.ConfigurationOperations`，Host 将构建执行与安装分别授权。若开发 Host 希望在普通本地 `dotnet build` 完成后自动接管，可将 `toolchain.GetLocalBuildPointersAsync` 传给 `ProfileLaunch.GetLocalBuildPointersAsync`，配合 `PrepareProfileRoutesAsync`、`LocalSourcePolicy` 与 `enableHmr: true` 按需启用（默认关闭，显式 `RefreshAsync` 始终可用）。

## 生命周期与支持范围

动态 CLR 加载需要普通 .NET 运行时，以 Host 进程权限执行，不提供沙箱或 Native AOT 路线。默认直接加载稳定目录；只有需要原地重建的外部开发输出才显式选择 shadow copy。

释放解析器前先停止所属 Context。卸载请求、GC 回收与文件删除是独立观察。逻辑移除保留文件，物理删除是显式离线操作。原生库沿用 CLR／操作系统行为，不保证各 ALC 状态隔离。

NuGet 消费者通过 `buildTransitive` 捕获可执行 Host 的框架引用。仓库外通过源码 `ProjectReference` 消费时，须在可执行项目中导入 `src/Cordis.Clr/buildTransitive/Cordis.NET.Clr.targets`。Host 声明每个计划共享的框架，私有应用依赖不会自动共享。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

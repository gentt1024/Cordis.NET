# Cordis.NET.Clr

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr/README.md) | 中文

从完整制品目录加载独立部署的 CLR 插件、替换代码并请求协作卸载；同时提供 Profile 安装使用的 SDK／NuGet 工具链。

## 安装

已发布的 `0.2.2-alpha.1` 交付 `net10.0` 制品，可由 `.NET 10` 或 `.NET 11` Host 消费；请保持 Cordis.NET 包版本一致：

```console
dotnet add package Cordis.NET.Clr --version 0.2.2-alpha.1
```

**运行时推荐：**对于动态 CLR 插件及长期进程内热替换场景，推荐将 Host 实际运行于 **`.NET 11`**——优先在 Host 工程中直接设置 `<TargetFramework>net11.0</TargetFramework>`。对于既有 `net10.0` 可执行程序，`RollForward=Major` 在同时安装 `.NET 10` 与 `.NET 11` 时仍优先选择 `.NET 10`（仅在缺失 `.NET 10` 时回退到 `.NET 11`），而在受控运行时环境中需使用 `RollForward=LatestMajor` 才会选用最高已安装主版本；启动后请以 `RuntimeInformation.FrameworkDescription` 核对。`.NET 10` 支持部分动态加载与替换，但其 `TypeDescriptor` 静态缓存可能持有可回收类型（[dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)，已在 `.NET 11` 通过 [dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619) 修复）。即使在 `.NET 11` 上，残留托管引用（委托、`Type` 引用、未结束任务、事件订阅）仍会阻止 ALC 回收，操作系统文件句柄则会单独阻止回收后的物理文件删除。详见[选择 Host 运行时](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md#选择-host-运行时)与[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md)。下一开发基线计划全面迁移至 `net11.0`（尚未发布）。

## 按任务使用

本地源码构建、`Prepare → Publish → Validate → LoadDirectory` 稳定制品交付、多入口 bundle 与代码替换均见 [CLR 制品指南](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md)。完整本地源安装见[独立插件](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedPlugin/README.zh.md)及[应用示例](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.zh.md)。准备插件源码需要选定的 .NET SDK 与显式源，启动已准备制品不重新构建。

注册 `ClrModuleDefinition`，通过 `sharedContracts` 传入 Host 的精确附加合同程序集。托管安装使用 `session.ConfigurationOperations`，Host 将构建执行与安装分别授权。

## 生命周期与支持范围

动态 CLR 加载需要普通 .NET 运行时，以 Host 进程权限执行，不提供沙箱或 Native AOT 路线。默认直接加载稳定目录；只有需要原地重建的外部开发输出才显式选择 shadow copy。

释放解析器前先停止所属 Context。卸载请求、GC 回收与文件删除是独立观察。逻辑移除保留文件，物理删除是显式离线操作。原生库沿用 CLR／操作系统行为，不保证各 ALC 状态隔离。

NuGet 消费者通过 `buildTransitive` 捕获可执行 Host 的框架引用。仓库外通过源码 `ProjectReference` 消费时，须在可执行项目中导入 `src/Cordis.Clr/buildTransitive/Cordis.NET.Clr.targets`。Host 声明每个计划共享的框架，私有应用依赖不会自动共享。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

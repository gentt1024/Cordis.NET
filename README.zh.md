# Cordis.NET

[English](README.md) | 中文

Cordis.NET 用插件组织 C# 应用：插件提供服务、声明依赖，并在停止时撤销自己的注册。应用可以按需加入配置、实时更新和独立部署的 CLR 插件，也可以通过 Remote 将选定服务提供给 .NET 和 Web 客户端。

本项目是 DSH 维护的 Cordis 运行时及其应用基础设施的忠实、地道 .NET port。普通插件在进程内运行，不需要 Node 或 Remote。

## 选择 .NET 运行时

- **当前已发布版本（`0.2.2-alpha.1`）：**使用 SDK `10.0.114` 构建，公共 NuGet 制品为 `net10.0`，可同时由 `.NET 10` 与 `.NET 11` Host 消费。
- **动态 CLR 插件与长期进程内热替换：推荐将 Host 实际运行于 `.NET 11`。**在 `.NET 10` 上，`TypeDescriptor` 的静态缓存可能持有可回收类型，阻止旧代程序集回收（[dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)）；`.NET 11` 已修复该缓存持根机制（[dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)）。不过 `.NET 11` 同样不保证所有 ALC 必然回收：残留的托管引用（委托、`Type` 引用、未结束任务、事件订阅）仍会阻止 `AssemblyLoadContext` 被 GC 回收；而操作系统文件句柄则是另一层限制，即使 ALC 已回收仍可能阻止影子目录或保留文件的物理删除。
- **`.NET 10` 的适用范围：**普通静态/进程内插件组合（JIT 与 Native AOT）以及部分动态加载、替换和回收场景可在 `.NET 10` 上工作，但受上述 `TypeDescriptor` 缓存限制约束。
- **确认实际执行的运行时：**仅安装 `.NET 11` SDK 或 Runtime 并不等于 `net10.0` 应用就会运行在 `.NET 11` 上。优先推荐在 Host 工程中直接将目标框架设为 `<TargetFramework>net11.0</TargetFramework>`。对于已有的 `net10.0` 可执行 Host，`RollForward=Major` 在本机同时安装 `.NET 10` 与 `.NET 11` 时仍会优先选择 `.NET 10`（仅在未安装 `.NET 10` 时才会前滚到 `.NET 11`）；在受控运行时环境中，需使用 `RollForward=LatestMajor` 才会选择已安装的最高主版本运行时。启动后请通过 `RuntimeInformation.FrameworkDescription` 确认实际运行时。详见[选择 Host 运行时](docs/clr-artifacts.zh.md#选择-host-运行时)。
- **下一阶段基线计划（尚未发布）：**Cordis.NET 下一开发基线已决定全面迁移至 `.NET 11`（固定 SDK `11.0.100`、公共 NuGet 制品统一为 `net11.0`、CLI/示例/测试统一采用 `.NET 11`、不引入多目标编译、保持 C# 14、DSH `0.2.2-rc.5` / Cordis `4.1.0` 行为基线不变）。该迁移尚未交付，当前已发布制品仍为 `net10.0`。

## 开始使用

在 `.NET 10` 或 `.NET 11` 应用中安装预览版 `0.2.2-alpha.1`（`net10.0` 制品；若 Host 需要进程内动态加载与热替换 CLR 插件，请将 `-f` 设为 `net11.0`）：

```console
dotnet new console -n MyApp -f net10.0
dotnet add MyApp package Cordis.NET.Core --version 0.2.2-alpha.1
```

接着阅读[第一个插件](docs/getting-started.zh.md)，完成程序、观察输出并正确退出。无需克隆仓库。

- **发行制品：**NuGet 包、浏览器归档、校验和及验证记录见 [v0.2.2-alpha.1 发行页](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1)。
- **行为基线：**DSH `0.2.2-rc.5` / Cordis `4.1.0`。升级请参阅[变更记录](CHANGELOG.md)与[兼容性说明](docs/compatibility.zh.md)。

请保持所有 Cordis.NET 包与生成工具的版本一致。

## 按需添加能力

| 你需要…… | 使用 |
|---|---|
| 注册插件、提供服务并管理生命周期 | `Cordis.NET.Core`，先读[核心概念](docs/core-concepts.zh.md)与[编写进程内插件与应用](docs/plugin-authoring.zh.md)。 |
| 按配置组合应用，并在运行时更新 | `Cordis.NET.Composition`，参考 [Composition 示例](examples/Composition/Program.cs)、[配置声明](docs/configuration-description.zh.md)与 [Settings](docs/settings.zh.md)。 |
| 向生成的 .NET 或 Web 客户端提供选定服务 | `Cordis.NET.Composition` 提供声明、绑定和客户端；`Cordis.NET.AspNetCore` 提供 HTTP／WebSocket 适配。见 [Remote 编写指南](docs/remote-authoring.zh.md)与 [Typert 声明模型](docs/typert-models.zh.md)。 |
| 安装并加载独立 CLR 插件 | `Cordis.NET.Clr`，阅读 [CLR 制品指南](docs/clr-artifacts.zh.md)、[托管插件](examples/ManagedPlugin/README.zh.md)和[托管应用](examples/ManagedApplication/README.zh.md)。 |
| 接入 Microsoft Generic Host | `Cordis.NET.Hosting`，见[包指南](src/Cordis.Hosting/README.zh.md)。 |

`Cordis.NET.Tool` 提供 `cordis` CLI。`Cordis.NET.Extensions` 提供 `ProfileSession`、HMR 协调以及定时器／控制台服务；`Cordis.NET.JavaScript` 通过 Jint 求值可信 `!!js` 配置表达式（不提供沙箱）。静态 Core／Composition 应用支持 Native AOT，动态 CLR 加载和 Jint 需要普通运行时。包名使用 `Cordis.NET.*`，命名空间和程序集使用 `Cordis.*`。

## 查找文档

### 面向消费者的现行指南与合同

- **入门：**[第一个插件](docs/getting-started.zh.md)、[核心概念](docs/core-concepts.zh.md)。
- **进程内开发与配置：**[编写进程内插件与应用](docs/plugin-authoring.zh.md)、[配置声明](docs/configuration-description.zh.md)、[Settings](docs/settings.zh.md)、[标准管理与通知](docs/management.zh.md)。
- **Remote 与代码生成：**[Remote 编写指南](docs/remote-authoring.zh.md)、[Typert 声明模型与独立客户端](docs/typert-models.zh.md)、[Remote 事件](docs/remote-events.zh.md)。
- **动态 CLR 与浏览器模块：**[CLR 制品指南](docs/clr-artifacts.zh.md)、[浏览器运行时](clients/modules/README.zh.md)、[浏览器作者工具](clients/tools/README.zh.md)、[CLI 工具](tools/Cordis.Cli/README.zh.md)。

### 面向维护者的架构、适配与验证参考

- **架构与平台适配：**[架构与所有权](docs/architecture.zh.md)、[兼容性与平台适配](docs/compatibility.zh.md)、[移植差异登记](docs/porting-differences.zh.md)。
- **上游基线与移植流程：**[上游基线](docs/upstream.zh.md)、[移植指南](docs/porting.zh.md)、[升级基线流程（英文）](docs/updating-baseline.md)。
- **开发、支持矩阵与验证：**[开发与后端支持](docs/development.zh.md)、[验证说明](docs/validation.zh.md)、[贡献指南](CONTRIBUTING.zh.md)、[发行流程](docs/publication-readiness.zh.md)。
- **发行与历史归档：**[变更记录（英文）](CHANGELOG.md)、[历史归档目录（英文）](docs/archive/README.md)、[安全（英文）](SECURITY.md)、[声明（英文）](NOTICE.md)。

从源码体验时，使用 `global.json` 固定的 SDK，运行：

```console
dotnet run --project examples/Composition/Composition.csproj
```

## 项目范围

当前源码的行为依据 [upstream.lock.json](upstream.lock.json) 固定的版本，目前为 DSH `0.2.2-rc.5`，其中 vendored Cordis 为 `4.1.0`。[兼容性与平台适配](docs/compatibility.zh.md)记录 .NET 适配和互通范围。任意 TypeScript 插件不属于受支持的 .NET 部署格式。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。目前仍是早期预览，公共 API 在稳定版前可能调整；已发布包与 tag 的身份保持不变。

# 移植差异登记

[English](porting-differences.md) | 中文

本登记表跟踪 U0 忠实性审计（对照 `1139c13` / DSH `0.2.1-rc.2`）提出的 57 项调查，以及 U1 基线（DSH `0.2.2-rc.5` / Cordis `4.1.0`）的 12 组增量接纳。所有稳定编号永久保留，并按当前状态分组，以便快速区分未决问题、必要适配/限制与已恢复项。

面向调用者的迁移方式、文件并发限制与现行运行时契约见[兼容性与平台适配](compatibility.zh.md)。

## 如何使用登记

- **基线身份：**`U0` 为历史基线 DSH `0.2.1-rc.2`（`687f282`，Cordis `4.0.5`）。现行[正式 DSH 锁](../upstream.lock.json)固定 `U1`，即 DSH `0.2.2-rc.5`（`9c2670d3bce5275e0d1610272958121af87787bb`，Cordis `4.1.0`）。[Windows 源码测试适配](../reference/candidate-adaptation.json)单独记录验证检出身份。
- **状态分类：**每项明确归类为**未决问题**、**必要平台适配与明确限制**、**超越 U1 的有意扩展**或**已恢复项**。裁决变化时在原编号下更新结论，并链接说明受影响调用者、证据与重审条件的 Issue 或 PR。
- **证据入口：**`历史 U0 对照`列保留原始审计对照源码（`687f282`），`.NET 入口`列指向当前分支的原生实现。验证覆盖见[验证说明](validation.zh.md)，历史 U0 覆盖表见[历史归档](archive/0.2.1-rc.2-candidate-coverage.zh.md)。

[未发布的包迁移](compatibility.zh.md#未发布的包迁移)记录开发工具、加载、Remote 等能力的选择方式。NuGet 与程序集边界表达的是 .NET 消费者的依赖和共享类型身份；固定的 DSH 行为基线保持不变。SDK 只在需要构建或模型生成的操作中使用，NuGet 获取仍由获准的 Host 工具链负责。

## 未决问题

忠实性收口、上游来源对应或工具链接纳尚未完成的项目：

| 编号 | 当前裁决与未决边界 | 历史 U0 对照 | .NET 入口 |
| --- | --- | --- | --- |
| API-001 | 部分未决。保留强类型插件配置、服务视图及随激活退出的事件钩子；其余便利 API 仍需逐项核对实际调用者及上游对应入口。 | [vendor/cordis/src/registry.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/registry.ts) | [Plugin.cs](../src/Cordis.Core/Plugin.cs) |
| EXT-001 | 来源待查。外部回调进入插件执行域采用显式 CLR 适配，尚未确立直接等价的上游依据。 | 来源待查 | [ExternalCallbacks.cs](../src/Cordis.Services/ExternalCallbacks.cs) |
| HMR-003 | 未决。同一来源重新构建已有覆盖；文件系统链接改指另一项目仍需独立核实身份与授权。 | [packages/boot/app-boot/src/profile-resolution/resolver.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/app-boot/src/profile-resolution/resolver.ts) | [DeploymentResolution.cs](../src/Cordis.Profiles/DeploymentResolution.cs) |

## 必要平台适配与明确限制

基于 .NET 平台约束或产品范围边界而长期保留的 CLR、AOT、MSBuild 与宿主适配：

| 编号 | 类别与当前边界 | 历史 U0 对照 | .NET 入口 |
| --- | --- | --- | --- |
| CORE-004 | CLR/AOT 适配。显式服务视图在 JIT 与 AOT 下均携带调用者 Context；AOT 下无法为任意具体 CLR 对象建立透明代理（[ADR 002](architecture.zh.md#adr-002显式服务视图与数据边界)）。 | [vendor/cordis/src/context.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/context.ts) | [Context.Services.cs](../src/Cordis.Core/Context.Services.cs) |
| CLR-001 | CLR 适配。多个宿主可共用稳定完成输出；私有影子目录按需建立并归对应解析器所有。 | [packages/boot/hmr/src/module-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/module-files.ts) | [ClrModuleResolver.cs](../src/Cordis.Clr/ClrModuleResolver.cs) |
| CLR-002 | CLR 适配。完整性回执按内容身份绑定完成文件集，并在本次操作内复用已核验内容。 | [packages/boot/hmr/src/module-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/module-files.ts) | [BundleFiles.cs](../src/Cordis.Clr.Toolchain/BundleFiles.cs) |
| CLR-003 | CLR 限制。卸载依赖协作；回收后解析器可清理自有影子目录，对共享输出或任意物理回收期限无保证。 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/index.ts) | [ClrModuleResolver.cs](../src/Cordis.Clr/ClrModuleResolver.cs) |
| HMR-002 | CLR 适配。替换涵盖所选受管 bundle 及其已跟踪实例；退役期间重入注册会阻止接管。开发 Host 可选择在已授权链接项目发布完成指针后请求 Profile 协调；每个插件独立发布。 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/index.ts) | [ClrModuleResolver.cs](../src/Cordis.Clr/ClrModuleResolver.cs) |
| SDK-001 | 当前 `0.2.2-alpha.2` 工程基线固定 SDK `11.0.100`、单一 `net11.0` 目标、C# 14、`AnalysisLevel` 10 及显式 `Microsoft.Extensions.DependencyInjection` `10.0.0`（已发布的 `0.2.2-alpha.1` 仍为 `net10.0`）。Typert 和桌面 MSBuild 必须加载所选 SDK 的 Roslyn。 | .NET SDK | [global.json](../global.json) · [Directory.Build.props](../Directory.Build.props) |
| BCL-001 | 运行时适配。`.NET 10` 的 `TypeDescriptor` 静态缓存可能持有可回收类型（[dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)）；`.NET 11` 已修复该持根问题（[dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)）。残留托管引用仍会阻止 ALC 回收，操作系统文件句柄则会单独阻止回收后的物理文件删除。 | CLR 运行时 | [PR #38](https://github.com/gentt1024/Cordis.NET/pull/38) · [clr-artifacts.zh.md](clr-artifacts.zh.md#选择-host-运行时) |
| BCL-002 | 配置绑定沿用调用方提供的 JSON 元数据。.NET 11 的源生成器在 JSON 省略 init 属性时保留其 CLR 初始化值。Typert 仅对缺失的输入应用静态线路默认值；输出使用序列化器的结果。 | [System.Text.Json](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries) | [ConfigBindingTests](../tests/Cordis.Composition.Tests/ConfigBindingTests.cs) · [ProjectionCaller](../tests/fixtures/SettingsDotnet/ProjectionCaller.cs) |
| TYPERT-001 | MSBuild 适配。优先使用引用程序集与配对 XML 文档，保留实现程序集回退与输出校验。 | [packages/typert/generator/src/tsdown-plugin.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/tsdown-plugin.ts) | [Cordis.NET.Typert.Build.targets](../tools/Cordis.Typert.Build/build/Cordis.NET.Typert.Build.targets) |
| TYPERT-002 | Roslyn 适配。同一次构建内复用编译准备结果与工具哈希，不引入跨构建缓存守护进程。 | [packages/typert/generator/src/workspace.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/workspace.ts) | [CompilerRunner.cs](../tools/Cordis.Typert.Compiler/CompilerRunner.cs) |
| TYPERT-003 | CLR 适配。公共声明事实供给受支持后端，各后端拒绝无法投影的声明（[后端矩阵](development.zh.md#生成后端支持范围)）。 | [packages/typert/generator/src/model.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/model.ts) | [DeclarationModel.cs](../tools/Cordis.Typert.Generator/Model/DeclarationModel.cs) |
| TYPERT-004 | MSBuild 适配。构建产出声明模型与投影；输出无效或缺失会使对应增量步骤失效。 | [packages/typert/generator/src/artifact-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/artifact-files.ts) | [Cordis.NET.Typert.Build.targets](../tools/Cordis.Typert.Build/build/Cordis.NET.Typert.Build.targets) |
| BUILD-001 | MSBuild 适配。本地完成步骤在 SDK 构建内执行，无更改构建复用已核验的完成输出。 在线本地项目的属性查询禁用持久构建服务器，以便操作结束时能排空其拥有的进程组。普通作者构建仍使用 SDK 的默认策略。 | [packages/boot/hmr/src/module-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/module-files.ts) | [Cordis.NET.Clr.Build.targets](../tools/Cordis.Clr.Build/build/Cordis.NET.Clr.Build.targets) |
| EXPR-001 | CLR 适配。宿主可选用 Jint 求值可信 `!!js` 配置表达式；Node 全局对象、模块及不可信代码隔离均超出此合同。 | [vendor/loader/src/config/utils.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/utils.ts) | [JintExpressionEvaluator.cs](../src/Cordis.JavaScript/JintExpressionEvaluator.cs) |
| SETTINGS-003 | 宿主适配。权限控制与机密脱敏策略归宿主。 | [packages/settings/settings/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/settings/settings/src/index.ts) | [SettingsForms.cs](../src/Cordis.Profiles/SettingsForms.cs) |
| REMOTE-004 | 明确限制。派发要求严格声明，通用反射式 SRC 发现不属于原生合同。 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Remote/TypertGateway.cs) |
| CONN-001 | 宿主适配。路由可绑定单一已准入连接，也可逐次为 HTTP 请求或 socket 握手准入；关闭载体仅释放借用。 | [packages/client/connection/src/rpc-host.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/connection/src/rpc-host.ts) | [TypertHostConnection.cs](../src/Cordis.Remote/TypertHostConnection.cs) |
| CONN-002 | 明确限制。限于公开 ASP.NET 载体与生成协议形态，不承诺完整 Gateway 传输与压缩等价。 | [packages/client/connection/src/rpc-host.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/connection/src/rpc-host.ts) | [Cordis.AspNetCore README](../src/Cordis.AspNetCore/README.zh.md) |
| CLIENT-003 | 明确限制。支持声明的首载批次、客户端 bundle 与导出资源；通用静态托管、Worker 与产品外壳组合属于范围外。 | [packages/client/modules/src/client/manifest.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/client/manifest.ts) | [ClientModuleCatalog.cs](../src/Cordis.ClientModules/ClientModuleCatalog.cs) |
| CLIENT-004 | 保留浏览器适配。分开跟踪安装代码与激活成功，在通知重入前确定发布准入结果，替换依赖时重新挂载已捕获其静态导出的消费者。 | [packages/client/modules/src/client/entries.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/client/entries.ts) | [provenance.json](../clients/modules/vendor/provenance.json) |
| TIMER-001 | CLR 限制。节拍枚举器共享单一 `Current`，必须等待上一次 `MoveNextAsync` 完成后再发起下一次读取；释放会结算等待读取并停用定时器操作。 | [vendor/timer/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/timer/src/index.ts) | [TimerService.cs](../src/Cordis.Services/TimerService.cs) |
| LOGGER-003 | 保留 CLR 所有权。缓冲区保留原始参数及 Fiber 弱引用，宿主自行持有的订阅须由宿主释放。 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/logger.ts) | [Logger.cs](../src/Cordis.Core/Logger.cs) |
| SCOPE-002 | CLR 适配。借用视图在单个存储代际内保持实时可见，排空后旧视图不再跟随后续注册（[存储测试](../tests/Cordis.Composition.Tests/ScopeStoreTests.cs)）。 | [packages/core/scope/src/store.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/core/scope/src/store.ts) | [ScopeEntries.cs](../src/Cordis.Scope/ScopeEntries.cs) |
| HOST-001 | 平台适配。Generic Host 拥有其托管服务与停止顺序，可执行程序负责致命进程终止。 | [packages/boot/app-boot/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/app-boot/src/index.ts) | [CordisHostExtensions.cs](../src/Cordis.Hosting/CordisHostExtensions.cs) |
| CLI-001 | 启动器适配。首次退出请求启动五秒宽限期，二次进程信号立即退出（具体信号路径因平台而异）。 | [apps/cli/src/process-shutdown.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/apps/cli/src/process-shutdown.ts) | [ApplicationShutdown.cs](../tools/Cordis.Cli/ApplicationShutdown.cs) |
| MGMT-001 | 平台适配与上游包管理行为恢复。Profile 持久化、实时应用与重启要求拥有独立结果；宿主负责授权本地源码求值与包构建。**尚未发布（方向 A，[PR #46](https://github.com/gentt1024/Cordis.NET/pull/46)）：**通过 `UseNuGetSettings(ISettings)` 恢复对原生包管理器配置与鉴权的委托，在获准 HTTPS 端点内提供凭据、完整 `packageSourceMapping`（先映射再准入）、restore/publish 凭据隔离及 fail-closed 签名校验。**尚未发布（方向 D1，[PR #47](https://github.com/gentt1024/Cordis.NET/pull/47)）：**通过每根未改写 `packages.lock.json` 原始字节输入（`RestoreProfilePackageFromLockAsync` / `install ID --lock-file`）恢复冻结还原语义，先按 `dsh.profile.restore` 核对声明与原锁字节，再执行原生 `--locked-mode` 还原，不重新序列化亦不携带生产者路径。**尚未发布（方向 D3，[PR #48](https://github.com/gentt1024/Cordis.NET/pull/48)）：**CLR MSBuild 安全边界适配（`RestoreProfileNuGetPackagesAsync`、`install ID`、`install --packages-only`），在一次 Profile 提交中仅恢复已声明的 NuGet 根，不求值未授权本地 `.csproj`。可移植相对 `link:` 持久化作为有意扩展单列于 `MGMT-002`。 | [packages/boot/plugin-manager/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/plugin-manager/src/index.ts) | [PluginConfigurationOperations.Packages.cs](../src/Cordis.Profiles/PluginConfigurationOperations.Packages.cs) · [DotnetPluginToolchain.Profile.cs](../src/Cordis.Clr.Toolchain/DotnetPluginToolchain.Profile.cs) |
| GOV-001 | 流程政策。独立审查核对行为与证据，维护者裁决重大偏离。 | 项目政策 | [移植指南](porting.zh.md) |

## 维护者批准的超越 U1 基线的有意扩展

经维护者正式裁决、有意超越锁定 DSH `0.2.2-rc.5`（`9c2670d`）行为基线的通用能力（既非上游已有行为恢复，亦非不可避免的 CLR 平台适配）：

| 编号 | 裁决结论、兼容边界与重审条件 | 锁定 U1 对照 | .NET 入口 |
| --- | --- | --- | --- |
| MGMT-002 | **维护者批准的有意扩展（尚未发布，方向 D2，[PR #48](https://github.com/gentt1024/Cordis.NET/pull/48)）。**相对本地源码输入以声明所在 Profile 目录为锚点持久化为可移植 `link:`（`PackageManifest(raw, directory)`、`CreateRelativeLink`），配套相对 `project` 路径严格限制在源码根内（禁止 `.`/`..` 越界），并按实际文件系统卷核验大小写别名（`LocalPath.cs`）。固定绝对 `link:` 声明保持原有兼容语义不变。移动或复制 Profile 绝不继承旧宿主 `LocalSourcePolicy` 授权，须在新物理根重新授权并构建；运行中文件系统符号链接改指另一项目继续作为 `HMR-003` 保持未决。独立 `pnpm@11.28.5` 实验已证实锁定 DSH `0.2.2-rc.5` CLI 会以调用者 `cwd` 绝对化相对输入，搬迁后报 `ERR_PNPM_OUTDATED_LOCKFILE`；跨平台验收覆盖 Windows、Linux 与实体 macOS（大小写敏感及不敏感 APFS，含 MSBuild 求值前拒绝符号链接）。**重审条件：**未来升级的固定 DSH 基线若引入 Profile 相对 `link:` 持久化或改变 CLI 链接归一化语义，应重新审查本项差异。 | [apps/cli/src/plugin.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/apps/cli/src/plugin.ts) · [apps/cli/reference/README.md](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/apps/cli/reference/README.md) | [Profiles.cs](../src/Cordis.Profiles/Profiles.cs) · [LocalPath.cs](../src/Cordis.Profiles/LocalPath.cs) |

随 A/D 忠实性审查同步记录的维护者范围裁决：

- **CLI 职责边界：**后续 `cordis` CLI 能力围绕 Cordis 自身拥有的 Profile、部署、授权与运行生命周期职责演进，不重复实现 `.NET`、NuGet、Git 或 npm/pnpm 成熟生态的通用工具能力。
- **发行打包：**认可在后续新版本中移除 `@cordis-net/client-modules` 的 `private: true`，以支持标准私有 npm Registry 分发，同时保留 GitHub Release 的制品身份与摘要权威。在开发分支上，加载已准备模块和获取、准备包分别按需引用。开发 Host 的迁移见[兼容性说明](compatibility.zh.md)。

## 已恢复的 U0 项

对照 `1139c13`（`U0` / `687f282`）审计后已恢复上游行为或元数据的项目：

| 编号 | 已恢复行为与边界 | 历史 U0 对照 | .NET 入口 |
| --- | --- | --- | --- |
| CORE-001 | 服务变动仅检查相应绑定，同一 Fiber 只刷新一次。 | [vendor/cordis/src/reflect.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/reflect.ts) | [Fiber.cs](../src/Cordis.Core/Fiber.cs) · [Runtime.cs](../src/Cordis.Core/Runtime.cs) |
| CORE-002 | 提供者进入 `Active` 后才公布新注册。 | [vendor/cordis/src/reflect.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/reflect.ts) | [ReflectService.cs](../src/Cordis.Core/ReflectService.cs) |
| CORE-003 | 撤销时先移除旧运行时身份，再允许重入注册与同级清理。 | [vendor/cordis/src/registry.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/registry.ts) | [Context.Services.cs](../src/Cordis.Core/Context.Services.cs) · [Runtime.cs](../src/Cordis.Core/Runtime.cs) |
| LOADER-001 | 移除尚未结束时无关同级条目可启动；组更新等待本组已启动的工作。 | [vendor/loader/src/config/group.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/group.ts) | [Loader.cs](../src/Cordis.Loader/Loader.cs) |
| LOADER-002 | 条目迁移按实际本地注册位置转移 realm。 | [vendor/loader/src/config/isolate.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/isolate.ts) | [Context.Services.cs](../src/Cordis.Core/Context.Services.cs) |
| LOADER-003 | 条目提交记录移动与字段变动；部分退出通知与等待移除完成保持各自时点。 | [vendor/loader/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/index.ts) | [Loader.cs](../src/Cordis.Loader/Loader.cs) |
| LIFECYCLE-001 | 旧绑定在清理期间仍可使用提供者；已被取代的失败仍上报，新目标仍可激活。当前激活保留的异常会阻止 epoch 切换，直至显式更新清除该异常。[恢复测试](../tests/Cordis.Core.Tests/CoreTests.cs) | [vendor/cordis/src/fiber.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/fiber.ts) | [Loader.cs](../src/Cordis.Loader/Loader.cs) |
| CLR-004 | 通过已注册导出报告实际运行的模块身份。 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/index.ts) | [DotnetPluginToolchain.cs](../src/Cordis.Clr.Toolchain/DotnetPluginToolchain.cs) |
| HMR-001 | Profile 刷新接纳同一链接来源的新完成构建；Profile 协调与显式源码替换保留各自失败处理。激活失败后重新构建到上次成功的输出，会在同一 Host 内重新激活条目。 | [packages/boot/hmr/tests/package-reload.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/tests/package-reload.spec.ts) | [DotnetPluginToolchain.Profile.cs](../src/Cordis.Clr.Toolchain/DotnetPluginToolchain.Profile.cs) |
| CONFIG-001 | 数据声明已恢复；强类型 CLR 插件提供显式投影。 | [vendor/schemastery/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/schemastery/src/index.ts) | [Configuration.cs](../src/Cordis.Core/Configuration.cs) |
| CONFIG-002 | 候选独立解析；就地提交保留原有引用身份；更新钩子随本次激活退出。 | [vendor/cosmokit/src/volatile.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cosmokit/src/volatile.ts) | [Configuration.References.cs](../src/Cordis.Core/Configuration.References.cs) |
| CONFIG-003 | volatile 更新以键片段表达路径，根路径为空。 | [scripts/loader-volatile-update.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/scripts/loader-volatile-update.spec.ts) | [Configuration.References.cs](../src/Cordis.Core/Configuration.References.cs) |
| CONFIG-004 | 部分条目更新已恢复；`null` 与 `Undefined` 均删除字段，读取区分键缺失与显式 `null`。 | [vendor/loader/src/config/entry.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/entry.ts) | [Loader.cs](../src/Cordis.Loader/Loader.cs) |
| CONFIG-005 | 结构化数据简化已恢复；强类型 CLR 配置可提供简化器，原始输入由所属 `EntryTree` 持久化。 | [vendor/schemastery/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/schemastery/src/index.ts) | [Loader.cs](../src/Cordis.Loader/Loader.cs) |
| SCHEMA-001 | 无需激活插件即可导出 Entry/patch Schema 文档；不完整收集保留部分结果与诊断。 | [packages/boot/app-boot/src/config-schema](https://github.com/deepseek-ai/deepseek-harness/tree/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/app-boot/src/config-schema) | [ConfigurationSchemaDiscovery.cs](../src/Cordis.Profiles/ConfigurationSchemaDiscovery.cs) |
| EXPR-002 | 已恢复受支持 CLR 数值类型的布尔语义（含负零与 `NaN`），对象保持真值；任意只读标记字典不在保证内。 | [vendor/loader/src/config/utils.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/utils.ts) | [Configuration.cs](../src/Cordis.Loader/Configuration.cs) |
| SETTINGS-001 | 读取已挂载表单保持运行图，即使来源文件已删除条目。 | [packages/settings/settings/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/settings/settings/src/index.ts) | [PluginConfigurationOperations.SettingsForms.cs](../src/Cordis.Profiles/PluginConfigurationOperations.SettingsForms.cs) |
| SETTINGS-002 | 读取活动值并按声明校验插值后的继承选项；文件已删除的条目无继承选项。 | [packages/settings/settings/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/settings/settings/src/index.ts) | [PluginConfigurationOperations.SettingsForms.cs](../src/Cordis.Profiles/PluginConfigurationOperations.SettingsForms.cs) |
| REMOTE-001 | 直接调用 Gateway 要求显式传入 `TypertPeer`，传输准入确认调用者身份（[Remote 编写指南](remote-authoring.zh.md#peer-身份资源与访问策略)）。 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Remote/TypertGateway.cs) |
| REMOTE-002 | 准备期间撤销阻止派发；派发后的结果与异常归属该次调用。 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Remote/TypertGateway.cs) |
| REMOTE-003 | 严格一元客户端在传输复原后解码非 void 结果。 | [packages/api/gateway/src/client/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/client/index.ts) | [cordis-remote.mjs](../src/Cordis.Remote/Client/cordis-remote.mjs) |
| REMOTE-005 | 受支持流式路径沿用已准入作用域；撤回后新调用与已打开流分开处理。 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Remote/TypertGateway.cs) |
| CLIENT-001 | `ClientModuleRegistry` 跟踪 Loader 来源；显式选择名单的宿主仍可捕获 catalog。 | [packages/client/modules/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/index.ts) | [ClientModuleRegistry.cs](../src/Cordis.ClientModules/ClientModuleRegistry.cs) · [ClientModuleCatalog.cs](../src/Cordis.ClientModules/ClientModuleCatalog.cs) |
| CLIENT-002 | 来源协调重读元数据，重建刷新选定字节，等图保留原发布，实时资源跟随当前来源。 | [packages/client/modules/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/index.ts) | [ClientArtifact.cs](../src/Cordis.ClientModules/ClientArtifact.cs) |
| LOGGER-001 | 具名阈值覆盖默认值，恢复 `Warn = 1` 与 `Info = 2`，原有数字配置需迁移。 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/logger.ts) | [Logger.cs](../src/Cordis.Core/Logger.cs) |
| LOGGER-002 | 追加记录时按 `BufferSize` 裁剪缓冲。 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/logger.ts) | [Logger.cs](../src/Cordis.Core/Logger.cs) |
| SCOPE-001 | 共享 Scope 插件身份配独立 Fiber；原始释放只认领一次清理，重复 `DisposeAsync` 无时限汇合。 | [packages/core/scope/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/core/scope/src/index.ts) | [Scope.cs](../src/Cordis.Scope/Scope.cs) |
| META-001 | 已将 U0 Cordis 标签纠正为 `4.0.5`（[PR #35](https://github.com/gentt1024/Cordis.NET/pull/35)）；现行 U1 锁标明 `4.1.0`。 | [vendor/cordis/package.json](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/package.json) | [upstream.lock.json](../upstream.lock.json) |

## U1（`0.2.2-rc.5` / Cordis `4.1.0`）增量接纳范围

每组均指向锁定的 U1 修订（`9c2670d3bce5275e0d1610272958121af87787bb`），并列出接纳范围与保留边界：

| 编号 | 接纳范围与边界 | U1 对照 | 关联编号 |
| --- | --- | --- | --- |
| U1-01 | 已恢复已提交绑定行为，包括依赖者加载期间撤回提供者；清理依赖协作。 | [vendor/cordis/src/fiber.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) | CORE-001, CORE-002, CORE-003, LIFECYCLE-001, SCOPE-001 |
| U1-02 | 已恢复直接/Pending Fiber 更新、Loader volatile 写入与随激活退出的钩子；各路径保留各自拒绝行为。 | [vendor/cordis/src/fiber.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) | CONFIG-001, CONFIG-002, CONFIG-005, SETTINGS-001, SETTINGS-002 |
| U1-03 | 已恢复。所属树提交编辑；Include 按所有者记录日志、逐字段合并冲突并保留失败写入供重试。 | [vendor/loader/src/config/tree.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/loader/src/config/tree.ts) · [journal.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/include/src/journal.ts) | LOADER-001, LOADER-003, CONFIG-005, SETTINGS-001 |
| U1-04 | 已恢复显式受管替换与 Profile 协调；文件系统链接改指仍作为 HMR-003 未决。 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/hmr/src/index.ts) | HMR-001, HMR-002, HMR-003, MGMT-001 |
| U1-05 | 已恢复字符串事件、派发模式、一次性瀑布委派与激活本地钩子；JavaScript Symbol 键无 CLR 映射。 | [vendor/cordis/src/events.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/events.ts) | CORE-004, API-001 |
| U1-06 | 已适配。CLR 枚举器拒绝重叠挂起的 `MoveNextAsync`，支持串行消费与释放。 | [vendor/timer/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/timer/src/index.ts) | TIMER-001 |
| U1-07 | 已恢复日志等级顺序、阈值优先级与缓冲裁剪；宿主观察者寿命可长于被观察 Fiber。 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/logger.ts) | LOGGER-001, LOGGER-002, LOGGER-003 |
| U1-08 | 不适用于 CLR 解析器。Node 的配置项目回退查找不用于选择 .NET 项目或授权本地源码；CLR 使用声明的部署根。 | [vendor/loader/src/resolve.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/loader/src/resolve.ts) | HMR-002, CLIENT-001 |
| U1-09 | 已恢复声明浏览器模块与导出资源；包托管浏览器夹具验证 Loader 变化、无改动重建与撤回。 | [packages/client/modules/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/client/modules/src/index.ts) | CLIENT-001, CLIENT-002, CLIENT-003, CLIENT-004 |
| U1-10 | 限于文档列出的 Gateway 方法、访问观察与载体；不宣称完整压缩或传输等价。 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/api/gateway/src/index.ts) | REMOTE-001, REMOTE-002, REMOTE-005, CONN-002 |
| U1-11 | 已恢复字段或同步解析器资源提取；严格生成客户端与不支持的后端形状保持显式边界。 | [packages/typert/generator/src/analyzer.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/typert/generator/src/analyzer.ts) · [protocol](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/typert/protocol/src/types.ts) | TYPERT-001, TYPERT-002, TYPERT-003, TYPERT-004, REMOTE-002 |
| U1-12 | 平台适配。通过 Profile/管理消费者检查平台选择与启动；产品管理界面与外壳策略在框架范围之外。 | [packages/boot/app-boot/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/app-boot/src/index.ts) | HMR-003, MGMT-001, MGMT-002, SETTINGS-001, SETTINGS-002 |

## Core 验收与保留限制

变动服务 B 仅重检 B 的依赖谓词；提供者在 `Active` 时公布服务；撤回时先让持有旧绑定的依赖者退出，再令提供者退役；被取代的激活失败仍送达诊断；更新钩子随激活释放。详见 [Core 行为测试](../tests/Cordis.Core.Tests/UpstreamTests.cs)与 [scenario-map.json](scenario-map.json)。

上游源码测试与原生断言拥有独立证据（[scripts/cordis-core-lifecycle.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/scripts/cordis-core-lifecycle.spec.ts) · [scripts/cordis-config-access.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/scripts/cordis-config-access.spec.ts)）。载体并发、JavaScript 对象语义及任意插件清理时限保留上述边界。

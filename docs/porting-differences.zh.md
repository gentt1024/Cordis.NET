# 移植差异登记

[English](porting-differences.md) | 中文

用稳定编号把调查与后续裁决连起来。除下文已列明的处置外，两张表中的条目均待审。历史审查列出 57 项，包含已有适配和已纠正的版本标签。另有 12 组上游候选变化，一组可能影响多项历史调查。两张表均不用于统计缺陷或覆盖率。

本分支上已采用的候选配置与组合语义、文件并发边界及对应的源码入口见[兼容性说明](compatibility.zh.md#配置更新与组合写回)。

## 如何使用登记

- 历史审查对照的是 [PR #38 的 1139c13](https://github.com/gentt1024/Cordis.NET/commit/1139c1309c67dfa263eaaf7c772eda1b95126535)。下表仓内链接指向本分支相应实现。该 PR 的运行结果仅适用于当时受测源码树。
- U0 是[正式 DSH 锁](../upstream.lock.json)指定的 0.2.1-rc.2，内含 Cordis 4.0.5。[Windows 源码测试适配](../reference/candidate-adaptation.json)有单独的执行身份。U1 用于比较 DSH 0.2.2-rc.5、Cordis 4.1.0 的变化，表中链接固定到该次修订。
- 裁决重大差异时，在原编号下补结论，链接说明限制、替代方案、受影响调用者、证据和重审条件的 Issue 或 PR。区分已同意的方向与已实现且验证的行为。[兼容性说明](compatibility.zh.md)记录正式支持范围，[候选覆盖记录](candidate-coverage.zh.md)保留既往断言与执行证据。

## 有仓库依据的裁决

- **META-001 · 已纠正。** 仓库已将 Cordis 包版本标签纠正为 4.0.5，沿用同一 DSH 提交。下次晋升时再核上游清单。[纠正记录](https://github.com/gentt1024/Cordis.NET/pull/35) · [U0 包清单](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/package.json)
- **CORE-004 · 已有适配。** 显式服务视图在 JIT 与 AOT 下携带调用者 Context。ADR 002 说明了代理任意 CLR 具体类型时的限制。Hook 时序和调用者归属仍待核对。[架构裁决](architecture.md)
- **REMOTE-001 · 已有适配，待复审。** U0 接收显式 Peer。.NET 可信进程内重载可以选取 Connection 或 owner Peer。改变重载前须核对直接调用者及迁移影响。[S5 现行合同](compatibility.zh.md#候选-remote-身份与资源分片2026-10-23)
- **HMR-001 / CLR-001。** 同一链接项目产生新的完成输出时，profile 刷新可以先停止受管实例，再发布新路由并应用新组合。新实现激活失败后，可以通过后续刷新接纳修正。对单个 CLR bundle 显式替换源码实现时，可以用原始配置恢复先前实现。多个 Host 可以共享稳定的构建输出，卸载时只有私有影子目录的所有者可以回收自己的副本。[CLR 开发](clr-artifacts.zh.md) · [U1 HMR](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/hmr/src/index.ts)
- **GOV-001 · 贡献流程。** 此项由[移植指南](porting.zh.md)和常规 PR 审查承载。普通翻译无需登记。

## 按机制查阅历史调查

**CORE-001 / CORE-002 · 源码已确认。** 在审计基点，通知 B 会令匹配的 Fiber 重新检查全部依赖，注册服务时也会在提供者进入 Active 前发通知。U0 按名称检查，同一 Fiber 最后刷新一次，仅对 Active 提供者公布新注册。此记录保留源对照，执行结果须关联到实际受测提交。 [U0 Reflect](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/reflect.ts) · [Fiber.Refresh](https://github.com/gentt1024/Cordis.NET/blob/1139c1309c67dfa263eaaf7c772eda1b95126535/src/Cordis.Core/Fiber.cs) · [ProvideCore](https://github.com/gentt1024/Cordis.NET/blob/1139c1309c67dfa263eaaf7c772eda1b95126535/src/Cordis.Core/ReflectService.cs)

链接给出调查起点。对于 CLR 部署及工具链，上游路径可用于定位待比较的操作，约束则可能来自 .NET。BUILD-001 对应 CLR-002 的构建环节。这里的 CLIENT-001 专指客户端模块清单的来源归属，早期同名的浏览器补丁调查归入 CLIENT-004。

| 编号 | 待查问题或范围 | U0 对照 | .NET 入口 |
| --- | --- | --- | --- |
| CORE-001 | 选择性依赖检查与激活快照 | [vendor/cordis/src/reflect.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/reflect.ts) | [Fiber.cs](../src/Cordis.Core/Fiber.cs) · [Runtime.Notify](../src/Cordis.Core/Runtime.cs) |
| CORE-002 | Active 边界服务通知 | [vendor/cordis/src/reflect.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/reflect.ts) | [ReflectService.cs](../src/Cordis.Core/ReflectService.cs) |
| CORE-003 | 退出及重入时的运行时身份 | [vendor/cordis/src/registry.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/registry.ts) | [Context.Services.cs](../src/Cordis.Core/Context.Services.cs) · [Runtime.Remove](../src/Cordis.Core/Runtime.cs) |
| CORE-004 | 显式 CLR Context、Service view 与执行域 | [vendor/cordis/src/context.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/context.ts) | [Context.Services.cs](../src/Cordis.Core/Context.Services.cs) |
| LOADER-001 | 同级条目的更新与撤销何时发起 | [vendor/loader/src/config/group.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/group.ts) | [Loader.cs](../src/Cordis.Composition/Loader.cs) |
| LOADER-002 | 局部 realm 迁移与寿命 | [vendor/loader/src/config/isolate.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/isolate.ts) | [Context.Services.cs](../src/Cordis.Core/Context.Services.cs) |
| LOADER-003 | Entry、撤回及持久化通知 | [vendor/loader/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/index.ts) | [Loader.cs](../src/Cordis.Composition/Loader.cs) |
| LIFECYCLE-001 | 失败、退役及恢复政策 | [vendor/cordis/src/fiber.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/fiber.ts) | [Loader.cs](../src/Cordis.Composition/Loader.cs) |
| API-001 | 类型化作者入口及便利 API 边界 | [vendor/cordis/src/registry.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/registry.ts) | [Plugin.cs](../src/Cordis.Core/Plugin.cs) |
| CLR-001 | 稳定运行代际及可选 ShadowCopy | [packages/boot/hmr/src/module-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/module-files.ts) | [ClrModuleResolver.cs](../src/Cordis.Clr/ClrModuleResolver.cs) |
| CLR-002 | 区分变化检测、身份和完整性 | [packages/boot/hmr/src/module-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/module-files.ts) | [BundleFiles.cs](../src/Cordis.Clr/BundleFiles.cs) |
| CLR-003 | 退役输出、协作卸载及共享消费者 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/index.ts) | [ClrModuleResolver.cs](../src/Cordis.Clr/ClrModuleResolver.cs) |
| CLR-004 | 已加载模块的身份来源 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/index.ts) | [DotnetPluginToolchain.cs](../src/Cordis.Clr/DotnetPluginToolchain.cs) |
| HMR-001 | 同一逻辑 link 的新完成输出 | [packages/boot/hmr/tests/package-reload.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/tests/package-reload.spec.ts) | [DotnetPluginToolchain.Profile.cs](../src/Cordis.Clr/DotnetPluginToolchain.Profile.cs) |
| HMR-002 | 有限依赖发现与受管替换 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/index.ts) | [ClrModuleResolver.cs](../src/Cordis.Clr/ClrModuleResolver.cs) |
| HMR-003 | 真实 linked target 迁移 | [packages/boot/app-boot/src/profile-resolution/resolver.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/app-boot/src/profile-resolution/resolver.ts) | [DeploymentResolution.cs](../src/Cordis.Composition/DeploymentResolution.cs) |
| BCL-001 | TypeDescriptor 与可回收程序集 | CLR 运行时 | [PR #38](https://github.com/gentt1024/Cordis.NET/pull/38) |
| TYPERT-001 | 生成增量输入输出指纹 | [packages/typert/generator/src/tsdown-plugin.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/tsdown-plugin.ts) | [Cordis.NET.Composition.targets](../src/Cordis.Composition/buildTransitive/Cordis.NET.Composition.targets) |
| TYPERT-002 | 编译工具与生成器各自进行的分析 | [packages/typert/generator/src/workspace.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/workspace.ts) | [CompilerRunner.cs](../tools/Cordis.Typert.Compiler/CompilerRunner.cs) |
| TYPERT-003 | 声明模型与独立后端拒绝 | [packages/typert/generator/src/model.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/model.ts) | [DeclarationModel.cs](../tools/Cordis.Typert.Generator/Model/DeclarationModel.cs) |
| TYPERT-004 | 编译前生成与输出恢复 | [packages/typert/generator/src/artifact-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/typert/generator/src/artifact-files.ts) | [Cordis.NET.Composition.targets](../src/Cordis.Composition/buildTransitive/Cordis.NET.Composition.targets) |
| BUILD-001 | 无变更构建时 Complete 执行的工作 | [packages/boot/hmr/src/module-files.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/hmr/src/module-files.ts) | [Cordis.NET.Clr.targets](../src/Cordis.Clr/buildTransitive/Cordis.NET.Clr.targets) |
| SDK-001 | SDK、Roslyn 要求与宿主运行时 | SDK 工具链 | [PR #38](https://github.com/gentt1024/Cordis.NET/pull/38) · [global.json](../global.json) |
| CONFIG-001 | Schema-owned 引用与 typed adapter | [vendor/schemastery/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/schemastery/src/index.ts) | [Configuration.cs](../src/Cordis.Core/Configuration.cs) |
| CONFIG-002 | 共享 cell、候选提交与退休隔离 | [vendor/cosmokit/src/volatile.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cosmokit/src/volatile.ts) | [Configuration.References.cs](../src/Cordis.Core/Configuration.References.cs) |
| CONFIG-003 | 结构化路径而非显示字符串 | [scripts/loader-volatile-update.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/scripts/loader-volatile-update.spec.ts) | [Configuration.References.cs](../src/Cordis.Core/Configuration.References.cs) |
| CONFIG-004 | Null/Undefined/Presence 与数值域 | [vendor/loader/src/config/entry.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/entry.ts) | [Loader.cs](../src/Cordis.Composition/Loader.cs) |
| CONFIG-005 | Schema 简化及持久化 | [vendor/schemastery/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/schemastery/src/index.ts) | [Loader.cs](../src/Cordis.Composition/Loader.cs) |
| SCHEMA-001 | Boot-free 发现、lazy 与 Schema 导出边界 | [packages/boot/app-boot/src/config-schema](https://github.com/deepseek-ai/deepseek-harness/tree/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/app-boot/src/config-schema) | [ConfigurationSchemaDiscovery.cs](../src/Cordis.Composition/ConfigurationSchemaDiscovery.cs) |
| EXPR-001 | 可选表达式引擎与支持域 | [vendor/loader/src/config/utils.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/utils.ts) | [JintExpressionEvaluator.cs](../src/Cordis.JavaScript/JintExpressionEvaluator.cs) |
| EXPR-002 | Marker 识别与布尔语义 | [vendor/loader/src/config/utils.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/loader/src/config/utils.ts) | [Configuration.cs](../src/Cordis.Composition/Configuration.cs) |
| SETTINGS-001 | 读取配置说明是否触发重组 | [packages/settings/settings/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/settings/settings/src/index.ts) | [PluginConfigurationOperations.SettingsForms.cs](../src/Cordis.Composition/PluginConfigurationOperations.SettingsForms.cs) |
| SETTINGS-002 | 继承值与激活钩子 | [packages/settings/settings/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/settings/settings/src/index.ts) | [PluginConfigurationOperations.SettingsForms.cs](../src/Cordis.Composition/PluginConfigurationOperations.SettingsForms.cs) |
| SETTINGS-003 | 宿主权限与秘密脱敏 | [packages/settings/settings/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/settings/settings/src/index.ts) | [SettingsForms.cs](../src/Cordis.Composition/SettingsForms.cs) |
| REMOTE-001 | 显式 Peer 与可信进程内回退 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Composition/TypertGateway.cs) |
| REMOTE-002 | 准备有效性与已完成调用结果 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Composition/TypertGateway.cs) |
| REMOTE-003 | Strict 结果解码 | [packages/api/gateway/src/client/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/client/index.ts) | [cordis-remote.mjs](../src/Cordis.Composition/Client/cordis-remote.mjs) |
| REMOTE-004 | Strict-only 支持与 SRC 发现 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Composition/TypertGateway.cs) |
| REMOTE-005 | Invocation 上下文与迭代器寿命 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/api/gateway/src/index.ts) | [TypertGateway.cs](../src/Cordis.Composition/TypertGateway.cs) |
| CONN-001 | 准入返回身份；单／多 Peer carrier | [packages/client/connection/src/rpc-host.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/connection/src/rpc-host.ts) | [TypertHostConnection.cs](../src/Cordis.Composition/TypertHostConnection.cs) |
| CONN-002 | Carrier、channel 与 Fetch 支持域 | [packages/client/connection/src/rpc-host.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/connection/src/rpc-host.ts) | [README.zh.md](../src/Cordis.AspNetCore/README.zh.md) |
| CLIENT-001 | Loader 来源拥有客户端 roster | [packages/client/modules/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/index.ts) | [ClientModuleCatalog.cs](../src/Cordis.Composition/ClientModuleCatalog.cs) |
| CLIENT-002 | 何时捕获字节、何时通知图已变化 | [packages/client/modules/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/index.ts) | [ClientArtifact.cs](../src/Cordis.Composition/ClientArtifact.cs) |
| CLIENT-003 | Batch、相对 URL 与 chunk 支持范围 | [packages/client/modules/src/client/manifest.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/client/manifest.ts) | [ClientModuleCatalog.cs](../src/Cordis.Composition/ClientModuleCatalog.cs) |
| CLIENT-004 | Vendor 复用与额外依赖重挂载 | [packages/client/modules/src/client/entries.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/client/modules/src/client/entries.ts) | [provenance.json](../clients/modules/vendor/provenance.json) · [provenance.json](../clients/modules/vendor/provenance.json) |
| TIMER-001 | Timer 所有权与异步迭代适配 | [vendor/timer/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/timer/src/index.ts) | [TimerService.cs](../src/Cordis.Extensions/TimerService.cs) |
| EXT-001 | 可选外部回调执行域 | 来源待查 | [ExternalCallbacks.cs](../src/Cordis.Extensions/ExternalCallbacks.cs) |
| LOGGER-001 | 显式阈值优先级 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/logger.ts) | [Logger.cs](../src/Cordis.Core/Logger.cs) |
| LOGGER-002 | Buffer 缩限与裁剪 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/logger.ts) | [Logger.cs](../src/Cordis.Core/Logger.cs) |
| LOGGER-003 | 日志参数引用及宿主观察者 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/src/logger.ts) | [Logger.cs](../src/Cordis.Core/Logger.cs) |
| SCOPE-001 | Scope identity、撤回及静止状态 | [packages/core/scope/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/core/scope/src/index.ts) | [Scope.cs](../src/Cordis.Composition/Scope.cs) |
| SCOPE-002 | Live iterator 与 store 代际 | [packages/core/scope/src/store.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/core/scope/src/store.ts) | [ScopeEntries.cs](../src/Cordis.Composition/ScopeEntries.cs) |
| HOST-001 | Generic Host 及 fatal cleanup 边界 | [packages/boot/app-boot/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/app-boot/src/index.ts) | [CordisHostExtensions.cs](../src/Cordis.Hosting/CordisHostExtensions.cs) |
| CLI-001 | 二次中断 escalation，真实进程验证 | [apps/cli/src/process-shutdown.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/apps/cli/src/process-shutdown.ts) | [ApplicationShutdown.cs](../tools/Cordis.Cli/ApplicationShutdown.cs) |
| MGMT-001 | 安装、构建授权、激活与升级所有权 | [packages/boot/plugin-manager/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/packages/boot/plugin-manager/src/index.ts) | [PluginConfigurationOperations.Packages.cs](../src/Cordis.Composition/PluginConfigurationOperations.Packages.cs) |
| GOV-001 | 贡献审查中的移植忠实性 | 项目规则 | [移植指南](porting.zh.md) |
| META-001 | 历史 Cordis 版本字段滞后已修正 | [vendor/cordis/package.json](https://github.com/deepseek-ai/deepseek-harness/blob/687f282e8625c6b8d11ff58211a90524be2e4317/vendor/cordis/package.json) | [upstream.lock.json](../upstream.lock.json) |

## 候选修订的增量调查

以下各组共用固定的 U1 修订。进入实施前先核受影响的 U0 合同、候选原测试及 .NET 生产调用者。

| 编号 | 调查范围 | U1 对照 | 关联条目 |
| --- | --- | --- | --- |
| U1-01 | Committed binding dependents 与 provider 退出 | [vendor/cordis/src/fiber.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) | CORE-001, CORE-002, CORE-003, LIFECYCLE-001, SCOPE-001 |
| U1-02 | Canonical raw/candidate/effective 配置 | [vendor/cordis/src/fiber.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) | CONFIG-001, CONFIG-002, CONFIG-005, SETTINGS-001, SETTINGS-002 |
| U1-03 | EntryTree commit、Include Journal 与 patch owner | [vendor/loader/src/config/tree.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/loader/src/config/tree.ts) · [journal.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/include/src/journal.ts) | LOADER-001, LOADER-003, CONFIG-005, SETTINGS-001 |
| U1-04 | 两条 HMR 路径与安装包升级恢复 | [packages/boot/hmr/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/hmr/src/index.ts) | HMR-001, HMR-002, HMR-003, MGMT-001 |
| U1-05 | 事件键、dispatch mode、next guard 与 trace caller | [vendor/cordis/src/events.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/events.ts) | CORE-004, API-001 |
| U1-06 | Timer 并发迭代队列及 dispose | [vendor/timer/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/timer/src/index.ts) | TIMER-001 |
| U1-07 | 严重等级次序、缓冲区裁剪与调用者归属 | [vendor/cordis/src/logger.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/logger.ts) | LOGGER-001, LOGGER-002, LOGGER-003 |
| U1-08 | 配置工程解析 fallback | [vendor/loader/src/resolve.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/loader/src/resolve.ts) | HMR-002, CLIENT-001 |
| U1-09 | 客户端 metadata 刷新、等图 no-op 与 package assets | [packages/client/modules/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/client/modules/src/index.ts) | CLIENT-001, CLIENT-002, CLIENT-003, CLIENT-004 |
| U1-10 | Gateway 压缩、事件观察及载体增量 | [packages/api/gateway/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/api/gateway/src/index.ts) | REMOTE-001, REMOTE-002, REMOTE-005, CONN-002 |
| U1-11 | 生成器边界与资源提取合同（field 或 resolver） | [packages/typert/generator/src/analyzer.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/typert/generator/src/analyzer.ts) · [protocol](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/typert/protocol/src/types.ts) | TYPERT-001, TYPERT-002, TYPERT-003, TYPERT-004, REMOTE-002 |
| U1-12 | Profile、平台、启动与剩余管理增量 | [packages/boot/app-boot/src/index.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/app-boot/src/index.ts) | HMR-003, MGMT-001, SETTINGS-001, SETTINGS-002 |

## Core 实施前的对照

先对照 U0 的 Reflect 通知和当前 Fiber.Refresh。构造两个独立的依赖谓词，改变 B 时记录 A 是否被调用，并观察提供者激活前后的通知。多名称通知还须检查同一 Fiber 的刷新次数。这些是能区分算法的观察点，当前登记只核对了源码。

另外核对 U1 原测试及辅助函数。用受控的退出顺序观察真正持有旧绑定的消费者能否在清理时使用提供者，同时检查无关的同级清理是否可以启动。对照过时激活失败后的清理与恢复。把这些候选要求与 U0 的既有合同分开，再决定该批次采用的语义。 [scripts/cordis-core-lifecycle.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/scripts/cordis-core-lifecycle.spec.ts) · [scripts/cordis-config-access.spec.ts](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/scripts/cordis-config-access.spec.ts)

# 兼容性与平台适配

[English](compatibility.md) | 中文

Cordis.NET 遵循 [upstream.lock.json](../upstream.lock.json) 中锁定的 DeepSeek Harness vendored Cordis 行为（当前为 DSH `0.2.2-rc.5` / `9c2670d3bce5275e0d1610272958121af87787bb`，Cordis `4.1.0`）。兼容性按可观测合同逐项评估，而非仅凭包名或测试数量。

本文档记录**现行**行为契约、作者迁移与保留的 .NET 平台适配。早期历史切片记录（2026-10 至 2026-11）已原样归档至 [archive/2026-10-compatibility-log.zh.md](archive/2026-10-compatibility-log.zh.md)。

## 未发布的包迁移

宿主、作者工程及插件须使用同一批包重新编译。历史 `Composition` 与 `Extensions` 包不保留兼容壳。下表按实际使用的能力列出应直接引用的包，包名统一省略 `Cordis.NET.` 前缀。

| 消费方 | 直接包引用或源码变更 |
| --- | --- |
| Core 插件、Timer/Console、强类型配置或作用域 | 按需选择 Core（`Cordis`）、Services（`Cordis.Services`）、Configuration（`Cordis.Configuration`）、Scope（`Cordis.Scoping`）。 |
| 静态 Loader 或 Profile 应用 | Loader（`Cordis.Loading`）；Profiles（`Cordis.Application`）加入 YAML、Include、启动、设置与开发会话。直接创建 Loader 并使用 `cordis:include` 时须先调用 `Include.Register(loader)` 再挂载。 |
| CLR 插件或固定宿主 | 插件实现 Clr.Abstractions 中的 `Cordis.Clr.IClrPluginModule`。加载已准备 bundle 的宿主引用 Clr；构建源码或获取 NuGet 包的宿主另行选择 Clr.Toolchain。 |
| Remote 插件与动态宿主 | 将 `IClrTypertModule` 改为 Remote.Abstractions 中的 `ITypertArtifactProvider`。宿主添加 Remote.Loader，并向 CLR 解析器显式传入共享合同 `CordisRemote.SharedContracts`。 |
| 声明模型与 Complete 作者 | 在作者工程中显式引用 Typert.Build 进行提取与生成，引用 Clr.Build 产生 Complete；两者均设 `PrivateAssets="all"`。使用外部已保存声明时，通过相应引用模型输入显式选择模型。 |
| HTTP 或管理宿主 | AspNetCore 提供静态 Remote 调用与 Connection；Management 提供 Profile 管理服务，ClientModules 拥有客户端图，通过 AspNetCore.Management 挂载。CLI 按同批工具整体安装。 |

相关程序集仍使用 `Cordis.Clr` 命名空间；即使命名空间相同，旧二进制也会继续向原程序集查找类型。消费者须重新编译并核验共享合同及包锁；按文件摘要准入的产品应重新验收新制品字节。

## 当前基线与作者迁移

正式行为基线继续保持 DSH `0.2.2-rc.5`（`9c2670d`）与 Cordis `4.1.0`。

### 从已发布的 `0.2.2-alpha.1` 升级至 `0.2.2-alpha.2`

- **目标框架（破坏性变化）：**所有 `Cordis.NET.*` 包与 `Cordis.NET.Tool` 统一面向 `net11.0`（SDK `11.0.100`，C# 14，不提供 `net10.0` 多目标编译）。消费者 Host 与插件工程须将目标框架改为 `<TargetFramework>net11.0</TargetFramework>` 并安装 `.NET 11` 运行时（`net10.0` 工程还原会报 `NU1202`）。
- **Failed Fiber 失败恢复（破坏性变化）：**一旦 Fiber 保留配置或 `Apply` 异常，服务通知、提供者替换与 `RestartAsync()` 都会保持其失败状态并重抛原异常。请将原先依赖隐式重试或 `RestartAsync()` 的路径改为显式调用 `UpdateAsync(rawConfig)`（使用既有原始配置做内存重试时传入 `noSave: true`）。详见[Core 服务绑定寿命](#core-服务绑定寿命)。
- **`.NET 11` `System.Text.Json` `init`-only 初始化器：**`.NET 11` 源生成元数据在 JSON 省略 `init`-only 属性时会保留 CLR 属性初始化值（`BCL-002`）。请核对原先依赖 `.NET 10` 用 CLR 默认值覆盖缺失 `init`-only 属性的配置绑定或测试。Typert 线路默认值仍只应用于缺失输入，输出解码遵循序列化器。
- **本地 CLR 构建自动接管（新增，可选默认关闭）：**开发 Host 可在提供 `PreparePackageRoutesAsync`、`LocalSourcePolicy` 并启用 `enableHmr: true` 时，将 `ProfileLaunch.GetLocalBuildPointersAsync` 设为 `toolchain.GetLocalBuildPointersAsync`，在普通 `dotnet build` 后自动触发既有 Profile 协调；显式 `RefreshAsync()` 行为不变。详见[在运行中的 profile 接管完成输出](clr-artifacts.zh.md#在运行中的-profile-接管完成输出)。

### 从已发布的 `0.2.1-alpha.4`（DSH `0.2.1-rc.2`）升级

除上述 `0.2.2-alpha.2` 变更外，直接从 `0.2.1-alpha.4` 升级的消费者还需完成 `0.2.2-alpha.1` 的基线迁移：

- **Gateway 调用：**直接调用 `TypertGateway.InvokeAsync` / `StreamAsync` 必须显式传入已准入的 `TypertPeer`，构造 `TypertHostConnection` 必须提供显式 `TypertPeerOptions`。
- **日志等级：**`Error = 0`、`Warn = 1`、`Info = 2`、`Debug = 3`。自定义日志导出器应将显式默认阈值移入 `Levels["default"]`，按名称配置的等级优先。已保存的消息记录中，旧 `Info`（`1`）改为 `2`，旧 `Warn`（`2`）改为 `1`；数字筛选阈值按需保留的消息集合迁移（旧值 `1` 在新顺序下无完全等价连续阈值；旧值 `2` 与新值 `2` 均包含 Error、Warn 与 Info）。
- **Timer 迭代器：**必须在共享的 `Current` 上等待每一次 `MoveNextAsync` 完成后再发起下一次读取。

详见[移植差异登记](porting-differences.zh.md)、[Cordis.NET.Core](../src/Cordis.Core/README.zh.md)与 [Cordis.NET.Profiles](../src/Cordis.Profiles/README.zh.md)。

## Remote 调用与身份准入

直接调用必须显式传入 `TypertPeer`。ASP.NET 路由可绑定单一已准入 `TypertHostConnection`，也可通过准入回调为每次 HTTP 请求或 WebSocket 握手选择连接。关闭 socket 仅释放借用，不释放宿主持有的 Peer。资源授权与方法授权在调用时执行。准备期间撤回声明或更换提供者会阻止派发；业务一旦开始执行，结果、异常与流均归属该次调用。可派发方法限于严格生成的声明。详见 [Remote 编写指南](remote-authoring.zh.md)。

访问服务撤下时，已准入的 follow 迭代器正常结束。若已收到首份快照，访问客户端将此关闭视为可重连断开并保留最近发布的快照；再次打开已撤下定义会被拒绝，客户端随之清除非 owner 权限。Host 独立授权每一次新调用。

同一资源种类可登记字段或同步提取函数。提取函数按声明参数顺序接收已解码具名参数，返回 `null` 表示该调用未触及此资源种类；无效 ID 或提取异常拒绝访问。原生进程内结果保留业务异常供调用方检查；HTTP 与 WebSocket 仅传输错误码、消息与 JSON 详情。严格一元客户端在传输复原后调用生成的非 void 结果解码器。[锁定 Gateway](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/api/gateway/src/index.ts) · [锁定 Typert](https://github.com/deepseek-ai/deepseek-harness/tree/9c2670d3bce5275e0d1610272958121af87787bb/packages/typert)

旧实现可能在清理期间重新注册自身。退役完成前，Profile 与源码 HMR 会复核 Registry 中的实际当前注册：若发现新登记的旧实现，Profile 刷新保留旧路由并要求重启，源码 HMR 则在退役阶段返回失败。

## Client 模块来源与发布

Loader 按入口说明符与所属树的 base URI 识别来源。未禁用且已有 Fiber（包括 Pending Fiber）的入口可贡献客户端模块，撤下最后一个来源后撤销对应行。显式选择名单的宿主可继续调用 `ClientModuleCatalog.CaptureAsync`。Loader 协调来源时重读包元数据；生产端调用 `RebuiltAsync` 刷新选定制品，来源、声明与字节均相同时保留现有发布。

预编译包可通过 `./assets/*` 导出与内容修订化不可变 URL 提供受授权图片（`CordisManagement.MapClientModuleAssets`）。图暂时无法排序时可继续交付上一份已捕获脚本，实时资源读取仍反映当前选择。通过 `clients/tools` 内联图片的作者路径继续可用。支持范围限于声明的客户端模块与导出资产，不含完整产品外壳、Worker 或通用静态目录托管。

## 配置更新与组合写回

Fiber 更新、Loader 提交与 Include 日志遵循锁定的 DSH `9c2670d`。Fiber 独立解析候选，保存通知携带原始输入，更新完成后只有仍属于当前激活的结果才能提交。数据插件可直接从声明取得 volatile 引用（`ConfigSchema.Data`）；强类型 CLR 插件保留显式投影（`ConfigObject<T>` / `ConfigSchema<T>`）。Settings 从活动配置读取当前值，并按声明校验插值后的继承选项，不刷新运行图；文件已删除但仍在运行的条目仍显示活动值，其继承选项为空。编辑在既有队列内协调、核对修订并校验完整候选。详见[配置声明指南](configuration-description.zh.md)。

显式 Entry 编辑报告原组、目标组与变动选项。Include 按条目与字段记录待写日志：插入子树的补丁保存其条目，最后覆写某字段的补丁保存该字段，其余字段回到所属文件。外部编辑在冲突字段上优先，写入失败保留未保存修改供重试。跨树移动先检查 ID 冲突。Loader 完成作用域更新后会切回所属 Context 再注册导入插件（命中模块缓存时亦然）。

文件写回采用临时文件替换；重试会复读文件，校验与 rename 之间仍存在跨进程竞争窗口。内存根树没有可写父文件。局部 realm 迁移保留服务实际注册位置，并沿该位置撤销服务。[Fiber](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) · [EntryTree](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/loader/src/config/tree.ts) · [Journal](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/include/src/journal.ts)

## Core 服务绑定寿命

服务通知遵循锁定 DSH `9c2670d` 的按名谓词检查与 `Active` 发布边界。同一提供者重新注册同名服务会产生新绑定；即使消费者仍在加载，旧激活也须先完成清理再使用新绑定，且提供者资源保留到持有该绑定的依赖者清理完成。活动 Fiber 显式撤回服务且无依赖者时可同步完成。Fiber 退出时会给子级清理继承服务的机会。被取代的启动失败仍上报诊断，同时新目标继续启动。一旦 Fiber 保留配置或 Apply 的异常，服务通知和提供者替换都会保留失败状态。`RestartAsync()` 和 `WaitAsync()` 均重抛原异常。需要主动重试同一登记时，调用 `UpdateAsync(rawConfig)`；使用原始配置进行内存重试时传入 `noSave: true`。处置可以成功完成，之后单独等待仍会收到原异常。清理依赖协作，没有固定时限。[Fiber](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) · [Reflect](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/reflect.ts)

Registry 删除先移除运行时身份，再通知各 Fiber 并启动同级清理；监听器可在退出期间重新注册同一插件，旧 Fiber 只从原注册分离。Registry 撤销后 Loader 保留已保存的条目选择。移除条目先从树中摘除并发出末项为 `false` 的 `loader/partial-dispose`，此时异步清理可能仍在运行；显式删除等待清理完成。文件刷新期间无关同级条目可在已移除同级清理时启动，刷新等待两者结束。条目跨组移动继承新父级 Fiber。事件观察者针对字符串事件名识别 `parallel` 派发与一次性 `waterfall` 委派；JavaScript `Symbol` 事件无 CLR 映射。

## Profile 中的平台限定

DSH 包可在 `package.json` 中通过 `dsh.bundle.platforms` 限定宿主平台。Profile 在读取补丁前校验声明，将不兼容的已保存 bundle 列入 `Profile.SkippedBundles`。普通 bundle 仍可取消选择，提供管理条目的 bundle 仍受保护。Windows 匹配 `win32`，WSL 同时匹配 `linux` 与 `wsl`。独立安装器可调用 `PackageManifest.AssertBundlePlatform()`。内置 NuGet 适配器将 `cordis.plugin.json` 投影为补丁清单，自身未定义 bundle 平台字段。

## 开发 SDK 与 Host 运行时

当前源码（`0.2.2-alpha.3`）使用固定 SDK `11.0.100`（C# 14、`AnalysisLevel` 10、显式保留 `Microsoft.Extensions.DependencyInjection` `10.0.0`）构建，统一交付单一 `lib/net11.0` 库批次与 `tools/net11.0/any` CLI，不引入 `net10.0` 多目标编译。C# 15 的接纳仍作为后续独立议题。

- **`.NET 11` 运行时基线与回收边界：**`.NET 11` 修复了 `.NET 10` 中 `TypeDescriptor` 静态缓存持有可回收类型的持根问题（[dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)，已在 `.NET 11` 通过 [dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619) 修复）。不过在 `.NET 11` 上，残留托管引用（委托、`Type` 引用、未结束任务、事件订阅）仍可阻止 `AssemblyLoadContext` 被 GC 回收，而操作系统文件句柄则可能单独阻止回收后的影子目录或保留文件物理删除（见[选择 Host 运行时](clr-artifacts.zh.md#选择-host-运行时)）。
- **`.NET 11` 序列化与 MSBuild 行为：**`System.Text.Json` 源生成器在 JSON 省略 `init`-only 属性时保留 CLR 初始化值（`BCL-002`）。有界的在线本地项目 MSBuild 属性查询禁用持久构建服务器（`BUILD-001`），确保所属进程组能够排空，普通作者构建保持 SDK 默认策略。Typert 与桌面 Visual Studio MSBuild 加载所选 SDK 的 Roslyn 程序集（`SDK-001`）。
- **历史 `0.2.2-alpha.1`（`.NET 10`）版本：**已发布的 `0.2.2-alpha.1` 使用 SDK `10.0.114` 构建并交付 `lib/net10.0` 制品，可由 `.NET 10` 与 `.NET 11` Host 消费（受 `.NET 10` `TypeDescriptor` 限制约束）。暂留在 `0.2.2-alpha.1` 的消费者请参阅 [v0.2.2-alpha.1 文档](https://github.com/gentt1024/Cordis.NET/blob/v0.2.2-alpha.1/docs/compatibility.zh.md)及[选择 Host 运行时](clr-artifacts.zh.md#选择-host-运行时)中的历史前滚说明。

## HMR 配置监听、本地 CLR 来源与离线 Profile 包

- **关停时的配置监听：**HMR 协调器关闭时，已排队但尚未开始的配置刷新会被静默跳过；已开始的刷新继续上报原始异常（含 `ObjectDisposedException`）。从队列外释放会等待在途工作并拒绝后续显式事务。
- **在线本地 CLR 来源：**因 MSBuild 项目求值运行在宿主账户权限下，Cordis.NET 将本地源码检查与登记设为独立可选操作，受 `LocalSourcePolicy` 与 `LocalSourceSubject` 约束。保存的链接记录精确入口项目与构建配置，重开与刷新时重新核验当前策略。见 [CLR 制品指南](clr-artifacts.zh.md#通过运行中的-host-登记本地源码)。
- **监听本地构建（可选启用，默认关闭）：**开发 Host 可启用配置 HMR（`enableHmr: true`），在提供 `PreparePackageRoutesAsync` 与 `LocalSourcePolicy` 的同时将 `ProfileLaunch.GetLocalBuildPointersAsync` 设为 `toolchain.GetLocalBuildPointersAsync`。每个已选且已授权的 link 仅监听自身的 `current` 完成指针（Windows 上使用单个源码根监听句柄以保持 `obj` 目录可重命名，Unix 使用精确/父目录监听）。文件事件仅提示现有串行 Profile 队列在退役活动实例前重新核验选择、策略、路径与完整内容身份；每个插件独立发布，不提供跨项目原子保证。若通知丢失、源码根被替换或策略变更，可显式调用 `RefreshAsync()` 恢复。
- **离线 Profile 包：**NuGet 为每个安装根独立解析依赖（省略版本的 `add` 固定最新稳定版；显式范围保留标准锁并在 `dsh.profile.restore` 记录选定图）。离线写入只报告磁盘结果，运行会话自行判定激活或重启。同一本地项目与配置产出新完成输出时，协调刷新可在线接管；已安装包移动或逻辑来源改变仍需重启。包构建执行需显式批准。**尚未发布：**`RestoreProfilePackageFromLockAsync` / `install ID --lock-file` 可在新机器上凭所有者未改写的 `packages.lock.json` 通过原生 `--locked-mode` 首次物化单个已声明 NuGet 根且不修改 Profile；`RestoreProfileNuGetPackagesAsync` / `install ID` / `install --packages-only` 在一次提交中仅恢复已声明的 NuGet 根而不求值本地 `.csproj`；相对本地源码输入以声明所在 Profile 目录为锚点持久化可移植 `link:`（配套相对 `project` 限于源码根内，搬迁后须重新授权并构建，作为维护者批准的超越锁定 DSH `0.2.2-rc.5` 的有意扩展登记于 [`MGMT-002`](porting-differences.zh.md#维护者批准的超越-u1-基线的有意扩展)）。
- **应用租约：**宿主提供 `PrepareApplyAsync` 时，即使同批后续模块失败，HMR 也会通知每个已重载成功的模块；仅在整批成功后调用 `CommittedAsync`，成功与失败均调用 `DisposeAsync`。

## 浏览器 SDK 依赖边界

浏览器 SDK 将 DSH 插件图接入 .NET 宿主，提供生成式协议客户端、管理订阅、生命周期接线与声明检查。应用自行拥有外壳模块、渲染器、认证与界面。普通 CLR 插件无需 Node。

当前浏览器 SDK 固定 DSH `0.2.2-rc.5` 客户端包（`@deepseek-ai/cordis` `4.1.0`、`@deepseek-ai/cordis-plugin-loader` `1.1.0`、`@deepseek-ai/cosmokit` `1.9.0`，以及随 Connection `0.2.2-rc.5` 引入的 `zod` `4.6.6`，客户端安装树零审计告警）。`clients/modules/vendor/provenance.json` 保留两项有界适配：激活失败后显式选择旧修订时的恢复，以及在同步重入通知前确定本次发布准入结果。

纯声明检查（`inspectClientModule`）仅执行受信任工厂注册与 `Config` 读取而不挂载 Context，支持 Standard JSON Schema 输入转换器及可选原生 DSH Schemastery 投影。详见[浏览器客户端模块](../clients/modules/README.zh.md#读取插件声明)。

## Profile 配置 Schema

条目与根补丁 JSON Schema 文档导出（`ConfigurationSchemaDiscovery.DiscoverDocumentAsync`）遵循锁定 DSH 基线中的 `packages/boot/app-boot/src/config-schema`。条目名选择已捕获输入声明；根补丁 ID 指向最后一个编入索引的同名 ID，include 使用独立目标索引。诊断标明组合树中的位置。可省略性取自声明的 `Optional`/`Default`，显式 `null` 遵循值 Schema；静态投影报告缺失或近似约束，自定义校验回调与表达式在应用配置时执行。详见[配置声明指南](configuration-description.zh.md)。

## Remote 静态数据输入默认值

生成的 Host 绑定与独立 .NET 调用方通过 `TypertInputDefault` 与 `CreateDeclared` 共享静态可证的 DTO 成员初始化器事实，仅在 Schema 校验与 STJ 反序列化前填充缺失的非必填输入字段（绝不填充输出）。跨程序集 Host 绑定通过 Roslyn `AdditionalFiles`（`.cordis.model.json`）消费所属声明模型，不加载引用 DLL 执行初始化器。可空性/默认值图对单条遍历路径上同一泛型声明的展开递归设定 256 次上限。详见 [Typert 声明模型](typert-models.zh.md#remote-输入上的静态数据默认值)与[生成后端支持范围](development.zh.md#生成后端支持范围)。

## 上游忠实性要求

Cordis.NET 是 `upstream.lock.json` 锁定 DSH 基线与已约定通用应用基础设施的忠实、地道 .NET 移植；项目自身试验性设计不构成另一套框架规范。所有修改应以锁定 DSH 修订、其生产调用方以及可观测的时序、所有权、生命周期、失败与恢复边界为依据。重大差异统一记入[移植差异登记](porting-differences.zh.md)，并遵循[移植指南](porting.zh.md)。

确认的忠实性缺陷须直接修复并迁移受影响消费者（记录对调用方与持久数据的影响）；仅凭旧包装测试通过不能作为保留错误移植的理由。

## 状态词汇

- **已实现（Implemented）：**.NET 侧存在对应行为。
- **已执行（Executed）：**具名 .NET 测试、上游源码测试或成对场景已实际运行。
- **已审查断言（Assertion reviewed）：**已逐项核对上游前置条件、辅助逻辑与断言，或给出显式适配。
- **不支持（Not supported）：**该行为位于产品或平台边界之外。

## 部署边界

| 路线 | 支持行为 | 边界 |
|---|---|---|
| 静态 Core、Loader 与 Profile 组合 | JIT 与 Native AOT；静态模块注册、生命周期、配置、Profile 与选定扩展 | 变更插件代码须重新发布应用。 |
| CLR 适配器 | 托管程序集的运行时加载、替换、回滚与协作卸载 | 仅限普通运行时；残留 CLR 引用或系统句柄可延迟回收与文件删除。 |
| JavaScript 适配器 | 通过 Jint 真实求值 `!!js` 及受控上下文桥 | 仅限受信任配置；无 Node 模块环境、沙箱或 Native AOT 支持。 |

核心保留平台边界：

- **不支持任意服务端 TypeScript 插件：**JavaScript 原型链、抛出原始值、循环对象图与 Node 模块解析不属于通用 .NET 平台承诺。
- **CLR 替换安全：**有别于上游 HMR 的警告继续策略，旧代际清理若有任何失败，替换将拒绝激活候选（`PluginReplacementFailure`）。应用负责兼容性准入、退役前关闭业务准入、排空在途工作与围栏化残留回调。
- **卸载与文件保留：**`ClrUnloadObservation` 分开观测卸载请求、GC 回收与目录保留。生产代码从不强制 GC。逻辑移除包会在磁盘保留字节直到显式离线删除（`DotnetPluginToolchain.DeleteRetainedArtifactAsync` / `cordis delete-retained`）。原生库沿用 CLR/操作系统进程语义，不保证各 ALC 静态状态隔离。
- **NuGet 准备与进程所有权：**构建批准覆盖整次 MSBuild 调用（不是逐传递依赖哈希审批或沙箱）。Windows 使用 Job 对象（Windows 10 / Server 2016+）；Linux 与 macOS 使用进程组，终止未确认时保留显式恢复记录。
- **文件监视与协调写入：**`FileSystemWatcher` 对已存在父目录非递归监视，仅在祖先尚不存在时退化为递归监视；缓冲区溢出时排队执行串行刷新。Profile 锁协调遵守协议的写入者（`ProfileSession`、CLI、`PluginConfigurationOperations`），但不对忽略协议的任意外部编辑器提供原子 CAS 保证。
- **管理授权与寻址：**管理路由按解析出的精确目标资源授权（`id`、`name`、`request.name`、`requestId`、规范化 `packageVersion`、`entryId`），写操作要求 `If-Cordis-Generation`，寻址补丁 ID 时包含绑定 Include 的基础文件组。详见[标准管理与通知合同](management.zh.md)。
- **宿主与浏览器引导：**`staticModules` 与可选 `loadBundle` 暴露外壳持有的对象而不引入 npm 解析器；浏览器启动执行激活审计，短暂断线保留插件与草稿且不重放结果未知的写入。

## 证据与历史记录

- **现行验证状态与检查方式：**[validation.zh.md](validation.zh.md)
- **机读映射文件：**`docs/upstream-tests.json`（不可变历史候选清单）、`docs/test-map.json`（当前处置）与 `docs/scenario-map.json`（差分场景）。
- **历史切片与晋升前兼容性记录（2026-10 至 2026-11）：**[archive/2026-10-compatibility-log.zh.md](archive/2026-10-compatibility-log.zh.md)

### NuGet 来源与凭据

**尚未发布。** CLI 使用调用用户的标准 NuGet 设置（`--source` 支持已启用的具名源或端点）。Host 可通过 `DotnetPluginToolchain.UseNuGetSettings(ISettings, string)` 为已准入端点显式选用可信设置，原有匿名 Host 入口保持不变。同一端点有多个配置名称时在选择凭据前拒绝，网络源强制 HTTPS，NuGet 在完整配置上执行 `packageSourceMapping` 后再交由 Host 准入。还原与 `publish --no-restore` 分进程执行，获取阶段的凭据变量不转发给包构建目标；策略要求签名但进程内验证未启用时按 fail-closed 拒绝。交互式 Credential Provider、客户端证书与完整签名信任链尚未完成资格验证。见[包获取](clr-artifacts.zh.md#标准包工作流)。

# 运行时所有权与平台适配

[English](architecture.md) | 中文

## ADR 001：单一显式执行域

Cordis 的首次激活调度在当前同步注册片段之后。.NET 移植通过 `Context.RunAsync` 背后的队列型 `SynchronizationContext` 表达这一模型：插件回调及其捕获的延续均在此执行域运行，而 `await` 期间允许交错调度。等待用户代码时不持有锁；单纯依赖线程池的 `Task.Yield` 无法提供等价的注册/释放边界。调用者的 `ExecutionContext` 会按次捕获；使用 `ConfigureAwait(false)` 的代码在操作 Cordis 之前必须先切回该执行域。

稳定的 `Context`/`Fiber` 对拥有 effect、子 Fiber、依赖快照以及原始与已解析配置。`WaitAsync` 汇合当前工作，但不等待尚未出现的未来提供者。根 Fiber 的清理/重启与 .NET 宿主 `Context` 的永久释放相互独立。历史调度器是在审查源码并补充成对测试后复用的。

## ADR 002：显式服务视图与数据边界

服务身份由名称与 realm 共同决定；泛型参数是类型转换，不是第二套命名空间。`Get` 是显式查找，感知注入的属性访问走 `Reflect`。C# 无法在 Native AOT 下对任意可变具体对象构造透明代理，因此强类型服务视图必须转发至共享状态，显式携带调用者 Context（归属 effect 所有权）与提供者 Context（用于被遮蔽依赖读取）。同一机制同时用于 JIT 与 AOT，不需要自动生成代理或运行时反射扫描。

Core 中的配置是由调用方传入的对象，由 `Config` 委托校验和转换。文件数据使用显式映射、列表和 `JsExpression` 节点；YAML 解析采用底层事件 API 以避免运行时类型序列化。Loader 仅在注入就绪后解析条目根配置；树载体行与子级调用方配置保留各自解析边界。键缺失与显式 `null` 保持区分。

## ADR 003：组合与部署

Loader 拥有条目身份与实时树操作；Include 拥有原始解析输入、补丁重放与持久化写回；Profile 组合收集有序来源并将插入的相对模块锚定在各自来源上。这些层都不会在运行时从 NuGet 获取代码。`StaticModuleResolver` 是显式注册表；包交付普通程序集与资源。

静态应用从 Core 开始按需选包。Services 提供 Timer 和 Console，Scope 提供资源归属，Configuration 提供强类型配置构造器，Loader 提供静态解析和条目树；这四个包都只依赖 Core。Profiles 加入 YAML、Include、设置、Profile 状态和 HMR。直接创建 Loader 的宿主可用 `Include.Register(loader)` 启用 YAML include，Profile 启动时会在挂载阶段完成登记。CLR 加载、JavaScript 表达式求值与 Hosting 各自可选。CLR bundle 使用可回收 `AssemblyLoadContext` 并显式声明共享合同身份。常规部署直接原地加载经过校验的稳定制品目录，`ShadowCopy` 是显式开发选项，其模式与所有权由 [CLR 制品指南](clr-artifacts.zh.md)定义。停止、替换、卸载请求、GC 回收与文件删除是彼此独立的观测；测试仅为了观测泄漏才强制 GC，生产逻辑从不把强制 GC 当作生命周期成功条件。

HMR 串行化配置与代码变更、拒绝嵌套事务，且在清理期间不等待自身回调。框架变化会调用显式宿主重启钩子。文件/配置变更与代码替换保持为独立操作。

## 声明、Remote 与 bundle 所有权

模块导出用于选择插件入口，与 Cordis 服务提供相互独立。CLR 适配器在同一物理 bundle 的多个导出之间共享程序集/加载上下文代际，而 Loader 各自保留每个条目的配置与 Fiber。完整 bundle 替换复用 Loader/HMR 的激活与恢复流程；可选的 CLR 制品工厂沿用同一解析器，不引入 Core 导出表。

Remote.Abstractions 提供线路类型、编解码器及 `ITypertArtifactProvider`。Remote 负责 Fiber 所属的注册表、准入和派发。Remote.Loader 观察 Loader 条目，经通用 `IModuleExportAccessor` 向选定导出请求贡献。导出实例及工厂产生的强类型结果归 CLR bundle 代际所有。工厂抛错后可以重新查询；代际退役时释放所持引用。静态 HTTP/WebSocket 应用可以直接使用 AspNetCore；需要公开设置、安装与客户端模块时再接入 AspNetCore.Management。

作者用私有 `Cordis.NET.Typert.Build` 引用选择 Roslyn 生成器与 MSBuild 声明目标，用 `Cordis.NET.Clr.Build` 目标产生 Complete 输出。这两个工具包均不向应用添加运行时程序集。`System.Text.Json` 源生成元数据提供宿主 Schema 与序列化；保存的声明事实在受支持后端范围内提供独立 .NET 与 Web 制品，两条路线复用客户端发射器。ASP.NET Core 承载经授权的 HTTP 一元路由与用于流、选定事件和二进制附件的 WebSocket mux 连接。路由由实际可见服务决定，仅凭描述符不能调用提供者。

原生实现在已实现子集内保留原子注册、身份冲突拒绝、精确所有者撤销、描述符历史与过期调用围栏。调用 Context 使用显式提供者与异步环境调用对象，而非 JavaScript 的重绑定 `this.ctx`。可回收的强类型元数据归属其 bundle 代际。替换 bundle 时保留 `TypertLoader` 所有者，在切换提供者 Fiber 之前仅挂起受影响的精确 Loader 请求，并在提交成功或确认恢复成功后恢复这些请求，无关贡献保留原身份。顺序与失败边界见 [Remote 编写指南](remote-authoring.zh.md#登记调用与撤销合同)；框架不提供产品级准入、排空或业务恢复策略。

[开发与支持导航](development.zh.md#当前支持与发行状态)与[兼容性说明](compatibility.zh.md)区分已实现工作流与剩余后端及消费者证据。固定端互通声明仅覆盖已测客户端与载体，不意味着与所有 DSH 产品或 SDK 传输完全互通。

## 工作流职责

固定 DSH 源码仍是行为权威，对其与原生实现的对照以增量方式持续维护，而非反复重做全量清单。[开发与支持导航](development.zh.md#当前支持与发行状态)记录现行支持范围，历史范围裁决保留在各自检查点中。应用消费提供证据，但不反向定义平台范围。

| 工作流 | 固定 DSH 职责 | 原生表达与所有者 | 可观测边界 |
|---|---|---|---|
| 普通作者与调用方 | 插件提供、Fiber 所属 effect、依赖激活与调用者 Context | 现有 `Plugin`、`Provide`、`Reflect.Read<T>` 与显式 `Service<TState>.CreateView` | 声明分析选型不引入 Remote 注册，也不以 DI 容器作用域替代 Cordis。 |
| 模型与构建 | 作者声明图先于编解码器、目录与客户端投影 | SDK Roslyn 将普通根与选定服务提取为统一声明制品；Typert.Build 的 MSBuild 目标在 `CoreCompile` 前发布 | 定义、构造引用与类型参数归属相互独立；后端拒绝不会移除分析事实。 |
| Settings 视图与写入 | 活跃实时 Entry 表单、层叠、脱敏、可选视图 revision 与 ConfigEditor 提交 | 现有 Profile/配置所有者提供层并执行单次完整候选提交；服务持有的 revision 投影观察表单 | 客户端视图 revision 与文件哈希分别防不同冲突。Replace 重置实时字段并保留普通字段，两者均不提供全运行时事务。 |
| 管理 | 已接受的安装工作归属 `PluginManager`，而非等待中的连接 | 生成的 `PluginManager` 调用现有操作/会话/工具链与活跃请求表 | 检查、哈希比对、构建批准与准备共享同一准入任务。等待者断开不取消安装；显式取消会等待排空；更新已安装代码需重启。 |
| Remote 与传输载体 | Context/引用所有权、调用、流、事件与附件 | Registry/Gateway 负责准入与派发；共享 Connection 负责 HTTP 一元与 WebSocket mux 交换 | 反向 Context、受管值结算、Peer/作用域路由、选定事件、上下行流与二进制附件共用这些所有者。显式转发决定暴露的事件；连接不拥有安装任务；NDJSON 与 base64 不再是标准路线。 |
| 制品更新 | 已安装选择与当前激活拥有独立生命周期 | 稳定部署目录、共享 bundle/ALC 与现有重启策略 | 保存 V2 不改变 V1 运行中的描述符与编解码器；卸载请求、回收与物理删除相互独立。 |

普通根与选定 Remote 服务共享同一声明制品 `cordis/typert/$(AssemblyName).cordis.model.json`（由 `extract-model` 产出）。源码与保存输入使用同一套成员、引用、默认值、特性与来源事实。内部 `DeclarationRemoteContract` 据此解释调用语义，它是可重算投影而非第二份持久化作者模型。Host 绑定使用作者真实实现与显式 STJ 元数据；独立调用方投影构建自己的受支持 DTO 与元数据并拒绝无法复现的行为，但该拒绝不会自动禁用 Host 绑定或移除分析事实。普通根不要求 Remote 注册。

保存声明为目录、普通 DTO/STJ 与受支持 Remote 调用方投影提供输入。同一作者 DTO 可同时作为普通根和 Remote 参数/结果。显式 `CordisTypertDataReferenceModel` 输入已支持有界的普通 DTO/STJ 组合：定义必须匹配完整程序集限定身份，校验各模型身份，且引用不扩大主模型根集合；缺失、冲突或不支持的定义会被拒绝。外部签名保留元数据来源，不透明引用无法补足缺失源码事实，也不会加载提供者 DLL 来填补。同一显式引用组合同样供给受支持的 Remote、Schema 与 Web 投影；它不建立与任意实现 DLL 的对应关系，也不启用较窄普通数据后端（`emit-dotnet-data`）的泛型 DTO 发射或其他被拒绝形状（`emit-dotnet` 与 `emit-web` 支持闭合无约束泛型 DTO，详见[生成后端支持范围](development.zh.md#生成后端支持范围)）。

[模型管线合同](development.zh.md#模型管线合同)定义阶段所有权与后端拒绝边界。Roslyn、STJ、MSBuild/NuGet 与共享 Connection 共同实现这些职责。公开用法见[插件编写](plugin-authoring.zh.md)、[Remote 编写](remote-authoring.zh.md)与 [Typert 模型](typert-models.zh.md)，适配理由见[兼容性说明](compatibility.zh.md)。

## 应用基础设施所有权

仓库范围涵盖 Cordis 之上的通用应用基础设施，而不仅限于 Core。`PluginConfigurationOperations` 拥有 Profile 管理写操作，`ProfileSession` 拥有运行中的 Context、Loader、Include 与 HMR 协调；宿主、客户端、传输与包适配器复用这些所有者。产品自行决定领域服务、页面、身份与策略。可复用的 TypeScript 客户端机制可以保持为 TypeScript，其位于 UI 目录并不将其排除在范围外；处于范围内也不意味着未实现的适配器已经可用。

`ConfigObject<T>` 属于 Cordis.Configuration，用于构建现有的 `ConfigSchema<T>` 合同。它在引用绑定、普通相等比较、描述数据与完整持久化之间共享显式字段投影，不改变 Core 校验或更新路径。透明插件包装器须同时转发 `IConfigurationPlugin` 与 `IPlugin`；转发该可选声明由包装器负责，运行时不从被包装对象推断缺失声明。

字段编辑通过 `ProfileSession.ConfigurationOperations`、其独占队列与正常 Loader 校验/协调执行。内容/激活哈希阻挡过期写入；`Saved` 与 `Applied` 描述不同结果。恢复会还原源文件并尝试正常协调，但不承诺整棵活动树的原子回滚。`Fiber.ConfigurationValues` 只导出已发布的分离引用快照，不导出或持有插件配置对象。

`SettingsPolicy` 在 Core 之上筛选字段。有序编辑构造一份完整原始候选，经由现有 Loader 校验并执行单次源码提交。显式描述符注解携带分离数据，Profiles 据此解释表单元数据并脱敏设置，不引入第二套校验器。Schemastery 与 JSON Schema 是带有显式限制的独立投影。

`DotnetPluginToolchain` 在可选的 Clr.Toolchain 程序集中负责 NuGet 获取与 SDK 准备。Profile 操作持有既有文件/变更锁，随后进入会话队列发布与协调。构建执行批准独立于 DSH 版本豁免。ASP.NET Core 适配器与 CLI 调用同一套操作。HTTP generation 与内容 revision 阻挡过期请求；活跃安装等待不提供持久化回执，绝不授权在响应未知后重放写操作。

`ClientArtifact` 继续捕获不可变字节；`ClientModuleCatalog` 补足选定依赖与图身份；TypeScript 包复用固定的 Cordis/Loader、模块条目与 SlotCore 机制。编译后的工厂注册是可选浏览器作者路径，后端 C# 作者不需要 Node。完成的 catalog 由宿主发布，构建失败须保留上一份完整 catalog。产品页面与身份归应用所有。

## 平台证据

同一场景可执行程序在 Native AOT 下发布并运行，并在启动时校验 `RuntimeFeature.IsDynamicCodeSupported`。动态 DLL 加载独立隔离并标注需要动态/未裁剪代码。Jint 反射桥不宣称 AOT 安全。参考 [Microsoft Native AOT 限制](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)与[协作程序集卸载](https://learn.microsoft.com/en-us/dotnet/standard/assembly/unloadability)。

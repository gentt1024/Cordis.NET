# 编写进程内插件与应用

[English](plugin-authoring.md) | 中文

本指南介绍进程内插件编写、配置绑定、外部回调接入、作用域注册表、应用启动与 Profile 生命周期钩子。运行第一个插件请先看[快速开始](getting-started.zh.md)；包、模块、条目与 `Inject` 的关系见[核心概念](core-concepts.zh.md)。

这些指南对应 Cordis.NET `0.2.2-alpha.3`（`net11.0`，当前源码）。从 `0.2.2-alpha.1` 或更早版本升级请参阅[兼容性说明](compatibility.zh.md#当前基线与作者迁移)。

## 从可运行示例开始

编写插件与服务使用 Core，配置辅助工具使用 Configuration。Cordis.NET `0.2.2-alpha.3` 统一面向 `.NET 11`（`net11.0`）；进程内 C# 插件不需要浏览器或 Node。涉及动态 CLR 插件与进程内热替换时见[选择 Host 运行时](clr-artifacts.zh.md#选择-host-运行时)。

在仓库根目录使用 `global.json` 固定的 SDK 运行以下源码示例。若不检出仓库、直接使用已发布的 NuGet 包，请看[快速开始](getting-started.zh.md)。

[共享合同](../examples/Probes.Contracts/Probes.cs)、[提供者与配置](../examples/Probes.Plugin/ProbeModule.cs)以及[带两个消费者的静态 Host](../examples/Probes/Program.cs) 演示了普通格式化能力、绑定调用者的探针注册表、强类型事件、提前撤销、提供者消失与消费者重新激活。

```console
dotnet run --project examples/Probes/Probes.csproj
dotnet publish examples/Probes/Probes.csproj -c Release -r win-x64 -p:PublishAot=true
```

请按构建和运行机器替换 RID。各平台已完成的验证结果记录在[验证说明](validation.zh.md)。[V1](../tests/fixtures/ProbeV1/ProbeV1.csproj) 与 [V2](../tests/fixtures/ProbeV2/ProbeV2.csproj) DLL 夹具使用同一份提供者源码，并配有[显式 CLR 入口](../tests/fixtures/ProbeEntry.cs)。

## 选择最小的编写形式

| 任务 | 基础写法 | 可选便利接口 | 何时基础写法已足够 |
|---|---|---|---|
| 读取已声明的能力 | `(IProbeRegistry)ctx.Reflect.Read("probes")!` | `ctx.Reflect.Read<IProbeRegistry>("probes")`；合同扩展属性暴露 `ctx.Probes` | 单处读取只需一次转换；泛型重载集中转换，共享扩展集中名称。 |
| 发布或监听单载荷事件 | 字符串名与 `object?[]` 参数 | `EventKey<ProbeChanged>` 与强类型 `On`/派发重载 | 多参数协议保留原始布局；跨发布者与监听者共享事件时使用 Key 更清晰。 |
| 校验配置 | `Plugin<T>.Config = raw => ...` | `ConfigBinding.FromJsonTypeInfo(metadata, validate: rules)` | 标量或非数据配置通常只需简短校验函数；嵌套数据合同适合元数据绑定。 |
| 接收外部通知 | effect 持有订阅、状态标志、`RunAsync`、错误观察 | `ctx.SubscribeExternal(subscribe, callback, reportError)` | 已适配 Cordis 的来源无需再包一层；该辅助方法省去重复所有权与过期回调检查。 |
| 启动应用 | 显式组合 `Context` + `Loader` + `MountAsync` | `ApplicationBoot.BootGenericAsync` | 应用已自行持有这些对象时保持显式组装；`BootAsync` 保留为 DSH 兼容入口。 |
| 读取嵌入补丁 | 打开清单流、读文本、解析条目 | `PatchResources.Read(assembly, resourceName)` | 只需文本时用 `ReadText`；两者都不会激活插件。 |

不需要调用者上下文状态时，直接提供普通共享对象即可。需要创建归属调用者的资源或读取调用者 Context 时，使用 `Service<TState>` 与显式 `CreateView`。[Probes 合同](../examples/Probes.Contracts/Probes.cs)展示了这两种形式；`System.Text.Json` 单独提供序列化元数据。

## 消费者插件

在 `Inject` 中声明依赖的服务名，然后在 `Apply` 中获取该能力。示例中的 `ctx.Probes` 委托给 `Reflect.Read<IProbeRegistry>`，保留注入继承、拦截、realm 查找与调用者追踪，但不会自动补加 `Inject` 声明。`ctx.Get<T>(name)` 仍是可选查找入口，不能替代属性式依赖检查。

泛型读取与手写强制转换行为一致：类型不兼容会失败，尽管有可空标注，空引用在运行时仍可能为 null。每次激活时应重新读取视图；保留旧视图不会自动路由到替换后的提供者，还可能使可回收插件程序集无法卸载。

`EventKey<T>` 描述唯一的载荷槽位。同名 Key 共享原始监听器表，原始发布者与强类型监听器可互通。现有多参数事件不会隐式转换为元组或 DTO；原始参数个数不符或类型不兼容会显式失败。可空引用标注不能在运行时强制非空载荷。

`On` 与 `Once` 保留 `EventOptions`、过滤、receiver、顺序与 effect 所有权。派发时 `receiver` 与载荷分开传入。`Action` 监听者返回 `Undefined.Value`。返回 `object?` 的监听者原样保留 `null`、`false`、`Undefined.Value`、`0` 和空字符串。异步重载沿用原始派发器的结果规则：`ParallelAsync` 等待任务但不返回结果；`SerialAsync` 仅提取 `Task<object?>` 的结果，其余 `Task<T>` 会被当作观察者等待并以 `Undefined.Value` 代替。直接向强类型 `On` 或 `Once` 传入返回 `Task<int>`、`Task<string>` 或 `Task<bool>` 的方法组可以通过编译，但其在串行派发中的返回值会被丢弃，与原始路径一致。

| 监听者写法（设 `Answer` 返回 `Task<int>`） | `SerialAsync` 行为 |
|---|---|
| `ctx.On(key, Answer)`（或 `Once`） | 等待任务完成，以 `Undefined.Value` 替代返回值，然后调用下一个监听者。 |
| `ctx.On(key, (evt, value) => (object?)Answer(evt, value))` | 强转任务对象不会适配其结果，行为与上相同。 |
| `ctx.On(key, async (evt, value) => (object?)await Answer(evt, value))` | 生成 `Task<object?>`；等待得到的整数会保留并中止串行派发（包括 `0`）。 |

使用 `Once` 或 `Task<string>`、`Task<bool>` 时采用同样的 `async (evt, value) => (object?)await Answer(evt, value)` 适配。适配后，`null`、`false`、`Undefined.Value` 会继续串行派发，`0`、空字符串和 `true` 会中止派发。派发器不会通过反射读取任意 `Task.Result` 属性。null 任务引用保持为原始 null 结果。

同步的 `Emit`、`Bail`、`Waterfall` 不会等待任务。`Emit` 立即调用后续监听者；`Bail` 以及 `Waterfall` 中未调用 `next` 的监听者会直接返回原始任务对象。`Waterfall` 仍须显式调用 `next`，观察者不会自动续传。要观察异步错误，请使用异步派发。

## 服务提供者与配置

示例中的 `IProbeFormatter` 是通过 `ctx.Provide` 注册的普通共享对象，不需要基类、代理或状态包装。`IProbeRegistry.Register` 会创建归属于调用者的资源，因此使用 `Service<TState>`：提供者与视图共享 `State`，每个视图携带各自的调用者 `Context`，`CreateView` 构造视图而不再重复注册提供者。

自动清理由 `Register` 内部的 `Context.Effect` 实现，而非取决于接口返回类型。返回的释放句柄也支持提前撤销；释放一个消费者只撤销它自己的贡献，其余消费者和提供者仍正常工作。若显式传入所有者更符合语义，普通共享对象也可采用该方式。

`ConfigBinding.FromJsonTypeInfo` 返回适用于 `Plugin<T>.Config` 的委托。传入显式 `JsonTypeInfo<T>`（通常由 `System.Text.Json` 源生成）及可选的业务规则校验函数（返回问题字符串）。绑定错误带数据路径与 `binding` 前缀，业务规则问题带 `validation` 前缀，业务规则抛出的异常保留原异常身份。反序列化成功本身不等于领域校验通过。

受支持的输入域为数据值：字符串、布尔值、标准整数、decimal、有限浮点数、字符串键字典、`IList` 序列与 `JsonElement`，支持嵌套 null，深度上限 64。`JsonElement` 数值须能表示为有限 double。任意对象、委托、循环引用、嵌套 undefined 与未求值表达式会被拒绝；共享的无环子数据允许通过。Loader 在绑定前求值配置表达式，只有表达式求出的受支持数据结果才能进入绑定器。绑定器不改写原始条目或 `Fiber.RawConfig`。

缺少根配置（`Undefined.Value`）与显式根 `null` 会以不同消息拒绝。需要默认值的插件须显式包装绑定器或直接提供 `Config` 委托；辅助方法不会静默替换成 `{}`。成员默认值、必填成员、构造函数、枚举转换、命名与未知字段由所提供的元数据决定。在 `.NET 11` 上，`System.Text.Json` 源生成器在 JSON 省略 `init`-only 属性时会保留其 CLR 初始化值（与 `.NET 10` 源生成元数据以 CLR 默认值覆盖缺失 `init`-only 属性不同，见[移植差异登记](porting-differences.zh.md)中的 `BCL-002`）；示例同时也展示了通过 record 构造函数可选参数表达缺省默认值。缺失字段、`null`、`0`、`false` 和空字符串仍相互区分，由业务规则决定接受范围。

返回的绑定器持有元数据与校验函数。对于可回收插件，请随插件生命周期管理该委托，并释放外部持有的绑定器、转换器和异常引用；库内部没有全局元数据缓存。非数据配置继续直接使用 `Plugin<T>.Config`。

对于含实时字段的完整强类型数据对象，优先使用 Composition 提供的 `ConfigObject<T>.Create(validator).Field(...).Build()`。它将显式键、描述与值投影合并到现有配置合同中，不会反射推断 POCO 成员或改变校验/默认值规则。在源生成元数据适用时可将 `ConfigBinding.FromJsonTypeInfo` 作为其 validator，并保持命名与默认值一致。所有普通与持久化字段都必须声明。详见[配置声明指南](configuration-description.zh.md)及[组合消费示例](../examples/Probes/ConfigurationScenario.cs)。特殊转换与嵌套实时路径继续直接使用 `ConfigSchema<T>`。

## 外部回调与所有权

[`SubscribeExternal`](../src/Cordis.Services/ExternalCallbacks.cs) 适配接受 `Action<T>` 并返回 `IDisposable` 的外部事件源，请在 Cordis 回调或 `RunAsync` 内调用。它在订阅前即登记 effect 所有权，覆盖订阅期间的同步通知与重入释放。每次登记拥有独立有效性标志；清理时先关闭准入再取消订阅，回调进入 `RunAsync` 后会再次校验标志。旧的排队回调不会在同一个 Fiber 重新激活时重新生效。

回调返回 `Task`；即使根 Context 已关闭，其异步失败仍会送往必填的 `reportError` 接收器。取消是独立通道，仅送往可选取消接收器。接收器可能在外部线程执行且不得抛异常。已经启动的工作在取消订阅后可能继续完成，此辅助方法不会取消或排空它们。订阅期间抛异常的来源必须释放已创建的注册。在外部持有传入回调可能保留插件对象。

进入执行域、停止新调用准入、请求取消与排空在途工作是彼此独立的职责。带执行租约的应用注册表可与 Cordis 服务共存：Cordis 控制可见性与激活，租约注册表控制已启动调用的准入与完成。若无明确所有者与顺序规则，不要维护两套重复的贡献事实。领域事务、远端权限、UI 作用域与租约排空策略属于应用 SDK，不要仅因返回相同接口就用普通服务查找替代租约借用。

## 作用域感知的贡献注册表

同时使用注册 Context 控制可见性与清理。注册表可在一个层中维护多张表：

```csharp
sealed class MenuLayer : IScopeLayer
{
    public NamedEntries<string> Commands { get; } =
        new(name => new InvalidOperationException($"Duplicate command: {name}"));
    public AnonymousEntries<string> Hints { get; } = new();
    public bool IsEmpty => Commands.IsEmpty && Hints.IsEmpty;
}

var layers = new ScopedLayers<MenuLayer>(_ => new(), NotifyChanged);
var registration = layers.Effect(caller,
    layer => layer.Commands.Insert("refresh", "Refresh"), "refresh-command");
var visible = layers.Merge(Scope.Of(caller), layer => layer.Commands);
await registration.DisposeAsync();
```

请在所有者的 Cordis 执行域内执行注册。返回的 `EffectHandle` 同样归属 `caller`，显式释放可选且幂等。表中的值保持借用语义。仅查看单个作用域自身贡献时用 `Peek`，读取继承叠加层时用 `ChainLayers`。读取不会创建层。具名与匿名视图在当前表代际非空期间保持实时可见；排空后的旧代际不会跟随后续注册。Remote 方法可直接使用当前 Peer Context，无需额外传入身份参数。

## 启动与配置应用

使用 Composition 处理 Loader 与配置，使用 Extensions 处理 `ProfileSession` 与 HMR，仅在集成 Microsoft Generic Host 时引入 Hosting。应用自身负责就绪策略与外部资源所有权。

### Host 组装、嵌入补丁与启动诊断

`BootGenericAsync` 准备 Context、挂载配置、等待当前工作、审计失败并在启动失败时清理资源。它不提供 DSH Home 服务或默认必选条目集合。除非应用显式将某个已存在的条目设为必选，否则处于 Pending 的依赖是合法的；必选名称不会安装缺失模块、强制要求不存在的条目，也不会无限等待未来提供者。应用就绪仍需显式定义。

`BootAsync` 保留原签名、`DshRequiredEntries` 默认集合与 `dshHomePath` 服务，两者共享同一底层机制。调用者拥有返回的 Context 并保留 resolver 所有权。Generic Host 集成见 [Cordis.NET.Hosting](../src/Cordis.Hosting/README.zh.md)，借用的容器服务由原 DI 容器负责释放。

使用 `PatchResources.Read` 读取嵌入补丁时传入显式程序集与清单资源名，并在项目中通过 `EmbeddedResource LogicalName` 固定名称。它每次调用都直接打开已部署程序集中的资源、关闭流并通过 `ConfigurationFile` 解析，不搜索源码目录、包缓存或程序集清单，也不缓存程序集或解析行。缺失资源会报告程序集与名称，格式错误保留解析异常。读取结果可传入 `EntryPatches.Apply`、启动或协调流程；读取本身不重定模块名或隐式激活插件。

`AuditAsync` 报告模块解析失败、缺失依赖与激活异常。`Fiber.FailurePhase` 按实际失败阶段区分配置失败与 `Apply` 失败，而非按异常类型猜测；禁用表达式诊断保留独立阶段。原始异常可用于短期调试；长期保留报告前请调用 `EntryDiagnostic.ToSnapshot()`，快照仅含名称、状态、复制的依赖名和错误文本。不要在保存快照的同时继续持有 `StartupException`、日志参数对象或其他插件引用。回调错误走回调接收器，CLR 卸载观测使用 `ClrUnloadObservation`。

### 应用配置与 Settings 文档打开

完整的受管插件生命周期请先看 [ManagedPlugin](../examples/ManagedPlugin/README.zh.md)，再按 [ManagedApplication](../examples/ManagedApplication/README.zh.md) 构建本地源、安装插件、编辑配置并移除插件。[CLI 指南](../tools/Cordis.Cli/README.zh.md)使用同一套 Host 操作。

通过 `session.ConfigurationOperations` 编辑配置：先读取最新 revision，再通过 `MutateConfigurationAsync` 提交有序的 SET/unset 路径。库会校验完整的最终候选并一次性保存；对象 unset 恢复继承，数组 unset 删除元素。普通字段保持正常重启行为；`liveOnly` 还要求存在已捕获的实时边界且普通有效值兼容。请分开处理 `Saved`、`Applied` 与恢复诊断。

通过 `descriptor.WithMetadata(new ConfigurationMetadata { ... })` 声明表单元数据。渲染角色、本地化说明、徽章、隐藏/禁用/折叠标记、链接/注释、额外纯数据及 min/max/step/pattern/loose 提示通过不可变 Core 注解传递，只描述现有校验器，不增加新的校验逻辑。嵌套固定实时路径使用 `ConfigSchema<T>.WithVolatile(path, projection)`；Settings 会略过普通同级字段并将机密字段脱敏为仅暴露存在性的旁路信息。Host 隐藏的路径不能被间接替换；机密字段仍可写，整段替换可能重置被省略的机密。详见[配置声明](configuration-description.zh.md)与 [Settings 指南](settings.zh.md)。

`ToSchemastery` 输出浏览器表单的 uid/refs 封包，`ToJsonSchema` 输出带显式运行时限制的 JSON Schema 2020-12 声明。若需在激活前发现声明，`ConfigurationSchemaDiscovery.DiscoverAsync` 与 `DiscoverDocumentAsync` 通过显式解析器读取原生 group/include 来源，不启动 Context 也不写入回退 include 文件。导入与捕获属于受信任代码；校验器、`Apply`、原始表达式与延迟构建器均保持未执行状态。

要提供 Settings 文档打开操作，在 `session.ConfigurationOperations` 上挂载 `SettingsForms`，并在同一 Context 上挂载 `SettingsController`。默认控制器在宿主机桌面打开提供者文档；嵌入式宿主可将自定义 `Func<string, CancellationToken, Task>` 作为控制器第二个构造参数传入，该函数接收真实的提供者路径而非脱敏表单数据。

生成的 .NET 调用为 `await settingsClient.OpenSettingsDocumentAsync(cancellationToken: token)`，标准 TypeScript 调用为：

```ts
const result = await settings['settings/openSettingsDocument']({})
```

两者在移交被接受时均返回普通 `RemoteResult`（`{ opened: true }`）。展示操作前请检查 `hasDocument`，并按普通 Settings 操作处理失败。打开文档不会绕过 Gateway 授权，也不授予编辑任意路径的权限。

### Profile 准入、应用租约与元数据写入

`await session.RefreshAsync()` 返回 `ProfileReloadResult`。先检查 `RequiresRestart`，再查看 `RestartReason` 或首个待处理模块的 `Reason`；非活跃条目的诊断位于 `Warnings`。即使禁用自动监视，手动刷新也正常工作，并与包操作共享会话队列；开发 Host 也可在 `enableHmr: true` 时通过 `ProfileLaunch.GetLocalBuildPointersAsync` 可选监听已授权本地 CLR 链接的完成指针（见[在运行中的 profile 接管完成输出](clr-artifacts.zh.md#在运行中的-profile-接管完成输出)）。自定义工具链包装器必须转发 `GetLoadedModulesAsync` 与保留目录查询，以便移除操作检测自身条目之外的 Fiber。

如需对包与 bundle 选择施加策略，设置 `session.ConfigurationOperations.AdmitProfileAsync`。回调接收 `ProfileCandidate.ManifestJson`（拟保存的精确清单文本）、`ConfigurationJson`（未求值表达式的有效根配置行）以及含来源层和跳过项的独立 `Composition` 视图。安装期间 `Package` 还会提供已准备目录与计划发布目标，便于在 `Publish` 前检查制品；其他操作下该属性为 null。抛出异常即拒绝。请校验此库级候选，而不要在 `IProfilePackageToolchain.PublishAsync` 中重读 Profile 重新预测；不要在准入回调内重入配置操作。操作结算前请保持产品侧策略输入稳定；`ProfileSession` 自动提供感知候选的应用流程。

若需为运行中的 Host 预备外部资源，在 `ProfileSession.StartAsync` 前设置 `launch = launch with { PrepareApplyAsync = PrepareAsync }`，实现 `Task<IProfileApplyLease> PrepareAsync(ProfileApplyRequest request)`。配置变更可检查捕获的根配置，模块变更可检查变动文件路径。在持有应用租约期间准备下一代资源，在 `CommittedAsync` 中发布，在 `DisposeAsync` 中释放；触发 `Restart` 时会话会在重启回调返回后释放租约。通过会话诊断回调观察发布错误；若自动监视需等待应用就绪，传入 `applicationReady`。回调在会话队列内运行，禁止重入。

启用准入后若自定义协调回调，请将 `ReconcileCandidateAsync` 赋值在自定义 `ReconcileAsync` 之后；仅替换 `ReconcileAsync` 不会参与准入。移除依赖时的准入发生在工具链释放运行时映射之前；若在此阶段拒绝，已单独批准的取消选择可能仍处于已保存状态。

读取元数据草稿使用 `ReadProfileAsync` 并保留返回的 `Revision`，提交编辑使用 `SaveProfileMetadataAsync(text, revision)`。保存会排在安装操作之后，过期修订以 `profile-conflict` 拒绝；请保留用户草稿并由产品决定下一步。依赖与 `dsh` 字段仍由包、选择与兼容性操作独占。

如果工具链需要重定位准备输出，在 `Prepare` 返回前设置 `PreparedPackage.PublicationDirectory`（`null` 表示原地保留），包装器必须透传该值。`Publish` 只能将该相对文件集移动到目标目录并添加该包的映射；无关来源或映射变化视为冲突。请分别保留 `PackageChange` 的已安装/已选中/应用结果/残留字段，尤其是在发布完成后才被拒绝的场景。Profile 锁仅协调遵守协议的写入者，不防任意外部编辑器直接覆写。

### 运行时部署路线

| 路线 | 代码与配置 | 边界 |
|---|---|---|
| 静态注册，普通 JIT | 共享合同与显式注册模块；补丁与 Profile 变化仍可动态生效 | 更改实现代码需重新部署应用。 |
| 静态注册，Native AOT | 同样的提供者与宿主源码，配显式序列化元数据 | 更改托管 DLL 代码需重新发布；无运行时程序集扫描或 Emit 要求。 |
| CLR DLL 动态加载 | 显式 `ClrModuleDefinition` 与共享合同程序集；独立 V1/V2 实现 | 仅限普通运行时；宿主只引用合同而不引用可卸载实现。详见 [CLR 制品指南](clr-artifacts.zh.md)。 |

`!!js` 配置表达式需要可选的 `Cordis.NET.JavaScript` 包（仅限普通运行时与受信任配置，见 [Cordis.NET.JavaScript](../src/Cordis.JavaScript/README.zh.md)）。

## 下一步

- 通过 HTTP 与 WebSocket 暴露服务：[Remote 编写指南](remote-authoring.zh.md)
- 生成独立于提供者的 DTO 与客户端：[Typert 声明模型与独立客户端](typert-models.zh.md)
- 安装、替换与退役动态 CLR 插件：[CLR 制品指南](clr-artifacts.zh.md)
- 构建浏览器模块：[浏览器作者工具](../clients/tools/README.zh.md)与[浏览器运行时](../clients/modules/README.zh.md)

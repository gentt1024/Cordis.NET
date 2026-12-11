# 编写与暴露 Remote 服务

[English](remote-authoring.md) | 中文

在服务项目中添加 `Cordis.NET.Remote.Abstractions`，在 HTTP/WebSocket 宿主中添加 `Cordis.NET.AspNetCore`。提供显式 `System.Text.Json` 元数据、在 Cordis Context 中提供真实服务实例，并注册生成的贡献。仅做声明不会自动启动或暴露提供者。

从保存声明模型生成独立于提供者的 DTO 与客户端见 [Typert 声明模型与独立客户端](typert-models.zh.md)；向 Remote 监听者转发强类型事件见 [Remote 事件](remote-events.zh.md)。

## 声明与生成原生 Remote 合同

`Cordis.NET.Typert.Build` 在 NuGet 分析器目录中附带 Roslyn 分析器。使用 `[RemoteService]` 与显式 `[RemoteMethod]` 标记公开的顶层非泛型 `partial` 类，并配以源生成 `JsonSerializerContext` 描述边界类型。示例取自[独立 Remote 作者夹具](../tests/fixtures/TypertConsumer/Author.cs)：

```csharp
using System.Text.Json.Serialization;
using Cordis.Remote;

public sealed record EchoRequest(string Text, int Count);
public sealed record EchoReply(string Text, int Count);

[JsonSourceGenerationOptions(
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(EchoRequest))]
[JsonSerializable(typeof(EchoReply))]
public partial class RemoteJson : JsonSerializerContext;

[RemoteService("sample:remote", typeof(RemoteJson), Namespace = "sample")]
public partial class EchoService
{
    [RemoteMethod]
    public Task<EchoReply> Echo(EchoRequest request) =>
        Task.FromResult(new EchoReply(request.Text, request.Count));
}
```

生成器会输出 `EchoServiceTypert.Contribution("IndependentRemote")`、描述符与强类型直接调用绑定。插件仍须通过 `Context.Provide` 在 `sample:remote` 下提供真实 `EchoService`；合同注册不会创建或激活服务。JSON 命名、成员可空性与必填构造字段取决于所提供的元数据（上述两个 `Respect...` 选项是作者显式选择，并非生成器隐式默认值）。所有普通参数与返回类型都必须声明元数据；不支持的声明会编译失败，不支持的客户端 Schema 形状会在生成客户端时失败。

显式 Remote 类可继承 `Service<TState>`，通过 `CreateView` 为每次调用创建共享 `State` 的调用者视图；生成绑定调用该视图，而 Gateway 校验底层注册与原始提供者值。普通进程内服务消费继续直接使用 Core API。

生成元数据编解码器使用 `TypertCodec.CreateDeclared`，在 CLR 元数据擦除标注的位置（含受支持的集合元素与字典值）保留公共声明模型中的可空性。始终忽略的成员不会覆盖活动 JSON 属性。`TypertCodec` 在首次使用 `Schema` 或 `Decode` 时惰性准备并校验 Schema；`Decode` 先按受支持子集校验再反序列化，`Encode` 直接使用所提供元数据序列化而不校验输出 Schema。客户端投影还支持将 `prefixItems` 投影为只读元组（含有限可选前缀、嵌套本地引用与无界尾部），详见[元组夹具](../tests/fixtures/TypertConsumer/TupleContract.cs)。

Remote 方法支持必填普通参数、带受支持常量默认值的可选参数，返回 `Task`、`Task<T>` 或（标记 `[RemoteMethod(Stream = true)]` 时）`IAsyncEnumerable<T>`。省略可选参数采用声明默认值；显式 `null` 仍是独立线上传输值并受参数可空合同约束。末尾 `CancellationToken` 提供协作取消且可写 `= default`，不作为线上传输参数。详见[可选参数消费者](../tests/fixtures/TypertOptional/OptionalConsumer.cs)。

## 登记、调用与撤销合同

在现有 Cordis Context 中创建 `TypertRegistry` 与 `TypertGateway`。`TypertLoader.StartAsync` 通过显式制品解析器为活跃 Loader 条目发现贡献，不扫描程序集。静态宿主通过 `StaticTypertArtifactResolver.Register` 注册生成工厂；动态 CLR 条目可在实现 `IClrPluginModule.CreatePlugin()` 的同时实现 `ITypertArtifactProvider.CreateTypertContribution()`，宿主将 CLR 解析器传给 `ModuleExportTypertArtifactResolver`，按已加载的制品代际取得贡献。详见[静态消费者](../tests/fixtures/TypertConsumer/Consumer.cs)与[多入口消费者](../tests/fixtures/ClrMultiEntry/Consumer.cs)。

Typert loader 的所属 Fiber 拥有所有注册及激活期导入缓存。多个使用相同精确模块请求的活跃条目共享一份贡献；除非该请求被显式配置，移除最后一个匹配条目时会撤销该贡献。向 Registry 注册前会校验贡献并拒绝冲突。

Gateway 在派发前检查选定定义、Context、lookup 与服务注册。一旦准入，调用归属已绑定的实现：替换提供者不会抹去已派发命令的结果，也不会中断已打开流的迭代器。详见[生命周期用例](../tests/fixtures/TypertConsumer/LifetimeCases.cs)。

进行动态 bundle 替换时，保留 Typert loader 所有者：在候选准备完成、切换提供者 Fiber 之前，对受影响的精确 Loader 请求名调用 `SuspendAsync`；解析器提交后再调用 `ResumeAsync`。若替换失败，仅在 `PluginReplacementFailure.Recovery` 确认为 `Succeeded` 时才恢复，否则保持挂起。注册或撤销观察者回调内禁止重入同一请求的生命周期。残留的贡献、客户端、服务对象或异常都可能阻止可回收代码卸载，请在所有权结束时释放。

在所属 Context 内使用显式 `TypertPeerOptions` 创建宿主拥有的 `TypertHostConnection`，并在 `MapCordisRemote` 前调用 `UseWebSockets()`。单一准入身份可直接传入连接；同一路由服务多身份时，传入按已认证 `HttpContext` 选择 `TypertHostConnection`（或返回 `null` 拒绝）的准入回调。Endpoint 授权仍对每次逻辑调用生效。

直接调用 Gateway 始终要求显式传入 `TypertPeer`：调用 `gateway.InvokeAsync(endpoint, arguments, peer)` / `gateway.StreamAsync(endpoint, arguments, peer)`，或经由显式绑定的 `TypertHostConnection` 调用。WebSocket 在连接存续期借用已准入 Peer，关闭连接仅释放注册，Host 负责释放 Peer。

一元调用使用固定的 `client-request` / `server-response` 封包与关联 `rpcId`。取消导致的业务失败由 Gateway 规范化，但取消不证明写入未曾执行。流清理会先等待在途原生读取，再在调用 Context 中释放迭代器；关闭该 Context 前请先排空活动迭代器。

使用 `TypertClientGenerator.GenerateClient(contribution)` 生成运行时 `.mjs` 与 `.d.mts` 制品，并将 `TypertClientRuntime.Module`（`cordis-remote.mjs`）与 `TypertClientRuntime.Declaration`（`cordis-remote.d.mts`）一同部署。该路径读取真实 Host 描述符与 STJ Schema，与[声明模型后端](typert-models.zh.md)相互独立，但两条路线产出的客户端共享同一 Connection 与调用合同。

对于预期内的业务拒绝，可在服务边界抛出带公开错误码、消息与可选 JSON 详情的 `RemoteError`，Gateway 会原样保留。普通未捕获异常会转换为 `gateway/internal` 并保留异常消息。若应用需要屏蔽内部细节，应在业务调用边界完成错误映射与日志记录，而不要指望外层 ASP.NET 异常中间件捕获已被 Gateway 转换的异常。

### 输出合同（`ResultSchema` 与 `resultCodecs`）

`TypertCodec.Schema` 描述输入，只读属性 `ResultSchema` 描述 JSON 输出：

```csharp
var contribution = EchoServiceTypert.Contribution("Example.Author");
var resultCodec = contribution.Invocations.Single(method => method.Endpoint == "example/echo").Result;
File.WriteAllText("echo-result.schema.json", resultCodec.ResultSchema.GetRawText());
```

导出的 `ResultSchema` JSON 无需提供者或其 `JsonTypeInfo` 即可保存和消费。它体现输出方向规则（条件省略、只读/计算成员、访问器可空性），并保持惰性投影（不支持结构抛出 `NotSupportedException`）。读取 `ResultSchema` 不会自动开启 Gateway 结果校验，由应用决定何时校验。

在 TypeScript 中从生成模块导入可执行输出合同：

```typescript
import { resultCodecs } from "./remote.mjs";

const output = resultCodecs["sample/Echo"].parse(decodedValue);
```

`parse` 校验已还原值（含默认二进制元数据对应的 `Uint8Array`），返回带类型的值或抛出 `TypeError`，递归求值上限为 256 层。生成的严格一元调用方在附件恢复与取消检查后，会使用生成编解码器解码非 void 结果；非法 JSON 或二进制结果以 `gateway/internal` 报告并携带本地 `TypeError`。

### 连接 TypeScript 客户端

```typescript
import { createRemote, mountRemote, TypertConnection } from "./remote.mjs";

const connection = new TypertConnection(new URL("/remote", location.href));
const client = createRemote(connection);
const result = await client["sample/Echo"]({ request: { Text: "hello", Count: 1 } });
if (!result.ok) console.error(result.error.code, result.error.message);
await client.dispose();
const mounted = await mountRemote(ctx, connection);
await mounted.dispose();
await connection.dispose();
```

务必 `await mountRemote`：它会登记所有者清理并将方法贡献到共享根服务 `remote.<namespace>`。互不冲突的贡献可共享命名空间，重复方法或无关服务会被拒绝。释放客户端只排空自身工作而不关闭借用的 Connection，Connection 由应用负责释放。

## 检查 Remote 元数据（`TypertRemoteInfo`）

通过生成的 Host `Info(package)` 工厂或独立 .NET 客户端静态 `Info`（可用 `CreateInfo(package)` 指定部署包身份），可在不建立连接的情况下检查 Remote 方法。`Methods` 含直接端点，`Descriptors` 还包含 Context 接收者。查询已注册事实请用 `TypertRegistry.GetLocalInfo(package)` 或 `GetRemoteInfo(package)`。

对选定描述符调用 `Input()` 或 `Input(strict: true)`，并用 `Parse(JsonElement)` 解析具名线上传输参数。仅在工具消费者需要投影时读取 `JsonSchema`，并处理可能出现的 `JsonSchemaError`（工具投影不可用不影响解析器本身）。`ResultValue` 单独暴露结果元数据，`UplinkValue` 暴露流式输入项元数据。

将解析后的参数传入 `descriptor.Invoke(client, arguments, cancellationToken)`（生成客户端实现 `ITypertNamedRemote`）。浏览器生成模块暴露 `info`、具名 `methods`、`input({ strict: true })` 与 `invoke(remote, arguments, signal)`。

## Peer 身份、资源与访问策略

在所属 Context 内使用显式主体与事件交互能力创建 Peer：

```csharp
var connection = new TypertHostConnection(owner, gateway,
    new TypertPeerOptions(TypertPrincipal.Owner, TypertPeerInteractions.None));
```

如需独立生命周期，可在所有者执行域内创建 `new TypertPeer(owner, options)` 并显式传给 `gateway.InvokeAsync` 或 `gateway.StreamAsync`。会话结束时释放 Peer，并在关闭根 Context 前等待流清理完成。

Host 的身份适配器应根据受信任、不含凭证且带 `kind` 字段的 JSON 构造 `TypertPrincipal`（构造时克隆内容），绝不信任请求载荷中的主体字段。`TypertPrincipal.PrincipalOf(TypertInvocation.Current)` 返回非 owner 身份；owner 或非 Remote 调用中返回 `null`。

使用 `registry.RegisterResource(owner, "document", new TypertResourceDeclaration("documentId"))` 注册领域默认的资源标识字段（禁止注册保留种类 `global`），并在对应的 `TypertLookupProvider` 或 `TypertHostContextAdapter` 上设置 `Resource = "document"`。

### 资源策略（`TypertRemoteAccess`）

在 Host 执行域中将 `TypertRemoteAccess` 提供为 `remoteAccess`，并在策略所有者的 Fiber 中注册策略：

```csharp
var access = new TypertRemoteAccess(ctx);
ctx.Provide("remoteAccess", access);
var read = new TypertAccessRole("document reader", "document", ["documents/read"]);
access.RegisterPolicy(ctx, "guest", new(principal =>
    [new(read, TypertAccessResource.Create("document", "document-1"))]));
```

在策略回调中实时读取当前业务授权，不要跨调用缓存判定。条件函数接收 action、resource 与本次解码后的具名参数（调用 `Allows` 时参数为 `null`），返回 `TypertAccessDecision.Allowed` 或 `new TypertAccessDecision.Deny("reason")`。在 Remote 方法内调用 `access.Allows(itemResource)` 过滤列表或流式项。策略随所有者撤销，回调抛异常时默认拒绝。

默认资源提取使用注册表资源声明与提供者 `Resource` 事实。如需自定义提取（如仅可写字段、自定义编解码不透明对象或多态值），实现 `ITypertRemoteResourceSource`：`ResourceReaders` 按导出方法名与资源种类索引，接收已解码 CLR 参数、`JsonElement` 形式的 lookup 标识、`Undefined.Value` 省略槽位及独立的取消令牌；返回单个或多个 ID，或返回 `null` 移除该种类，空值或非法 ID 拒绝调用。读取器不得解析 Context 或 lookup 对象；普通 JSON 解码错误会在准备 Service、Context 或 lookup 之前报告。

### 事件访问与权限客户端

在 Host 服务旁注册标准权限订阅贡献：

```csharp
var access = new TypertRemoteAccess(ctx);
ctx.Provide("remoteAccess", access);
access.RegisterRemote(ctx, registry);
```

使用含 `event:<选定事件名>` 的角色允许非 owner 接收通知，并在通知涉及资源时为选定事件定义附加 `ResourceReaders`（将每个位置参数转为 `JsonElement`，事件读取器必须返回非空 ID）。owner 订阅无需授权。请将会话 Peer 生命周期与权限吊销绑定，因为策略变化不会撤回已入队的通知。

修改绑定、过期时间或条件响应后调用 `Invalidate()`（或传入受影响主体仅唤醒匹配订阅者）。`SnapshotFor(principal)` 提供显式 UI 基线提示，不绕过 Gateway 授权。`remoteAccess/follow` 无需授权且始终观察当前调用 Peer。

.NET 客户端通过 `TypertRemoteAccessClient` 结合所属 Context 与借用 Connection 读取 `State` 并按传输代际运行 `RunAsync`。浏览器模块从 `@cordis-net/client-modules/access` 导入 `mountAccess`，调用 `mountAccess({ context, connection })`，经由 `source(kind, id, action)` 或 `global(action)` 订阅，并在释放 Context/Connection 前释放挂载对象。

## 作用域调用、流与 Peer 路由

### 浏览器作用域 Remote 消费

在所属 Cordis Fiber 中挂载生成贡献，通过消费侧 Context 读取强类型命名空间：

```typescript
import { mountRemote, getRemote } from './shared.mjs'

const mounted = await mountRemote(owner, connection, contextAdapters)
const remote = getRemote(agentContext, 'sharedData')
const result = await remote.scopedRead({ text: 'hello' })
const document = await remote.read({ suffix: '!' })
await mounted.dispose()
```

`getRemote` 直接读取 `remote.<namespace>` 服务而不创建连接或注册表，并在保存为回调时保留 Cordis 追踪。借用的适配器源提供 `getClient(key)` 与同步 `identity(caller)`，每次调用重新读取。接收者作用域方法通过声明的身份字段选择 Host Context，lookup 作用域方法自动填入声明的 lookup 参数。释放 `mounted` 会拒绝保留回调并结束自身工作，同时保持借用的 Context、适配器与 Connection 归调用方所有。

### 强类型 Remote 上行流

在作者方法上将上行流与普通线上传输参数分开声明：

```csharp
[RemoteMethod("exchange", Stream = true)]
public async IAsyncEnumerable<string> Exchange(
    string prefix,
    [RemoteUplink] IAsyncEnumerable<string?> input,
    [EnumeratorCancellation] CancellationToken cancellationToken = default)
{
    await foreach (var item in input.WithCancellation(cancellationToken))
        yield return prefix + (item ?? "null");
    yield return "complete";
}
```

在作者 STJ 上下文中注册输入元素类型。若需表达显式缺席项，使用 `IAsyncEnumerable<RemoteOptional<string?>>`（通过 `HasValue` 区分缺席与显式 `null`）。

```csharp
await using var stream = await client.ExchangeAsync("prefix:", cancellationToken);
stream.Send(null);
stream.Send("first");
stream.End();
await foreach (var item in stream.WithCancellation(cancellationToken))
    Console.WriteLine(item);
```

`Send` 在本地校验并入队（不代表 Host 已签收）；`End` 幂等且半关闭输入，输出仍可读。双工方法在 .NET 中返回 `Task<RemoteStreamHandle<TOutput, TInput>>`，在 TypeScript 中返回 `RemoteDuplexHandle<Output, Input>`。`DisposeAsync` 取消当前逻辑调用并等待本地清理，不关闭同连接上的其他流或共享 Connection。Host 端输入编解码失败会终止该逻辑流，即使作者捕获了输入异常。

### 注册作用域与 Peer 事件路由

在所有者的 Cordis 执行域内创建注册作用域并将事件路由至其不透明键：

```csharp
await using var scoped = Scope.Create(owner, subject);
scoped.Context.On("app/changed", (_, args) => {
    Observe(args[0]);
    return Undefined.Value;
});
owner.Events.EmitWith(Scope.Target(subject, subject), "app/changed", change);
```

`Scope.Of(context)` 读取最近的继承标记；通过 `Scope.Create` 的 `parent` 参数或 `Scope.BindParent(key, parent)` 指定路由祖先，不转移所有权。Remote 方法通过 `TypertInvocation.Current!.Peer!` 读取已准入 Peer 并在 `peer.Context` 上注册；以 `parent: peer` 创建的子作用域会向上路由至 Peer 监听者。不要释放借用的 `peer.Context`。

### 运行时数值元数据与本地失败原因

在普通 JIT 宿主中，若作者初始化语义依赖反射元数据，显式 `JsonSerializerContext.GetTypeInfo` 可返回已配置 `DefaultJsonTypeInfoResolver` 的元数据（须与声明的命名和可空性事实保持一致）。通过 `TypertClientGenerator.GenerateClient(contribution)` 导出运行时合同时支持以下数值策略（不承诺保存模型或 Native AOT 重放）：

| 数值策略 | 输入 | 结果与事件输出 |
|---|---|---|
| Strict | JSON 数字，随后由原生类型/范围校验 | JSON 数字 |
| AllowReadingFromString | JSON 数字或有限原生数字字符串 | JSON 数字 |
| WriteAsString / AllowNamedFloatingPointLiterals / 其他组合 | 拒绝受影响的元数据投影 | 拒绝受影响的元数据投影 |

受支持标量涵盖 `byte`/`sbyte`、`short`/`ushort`、`int`/`uint`、`long`/`ulong`、`float`/`double` 与 `decimal`（含可空及容器组合）。即使底层序列化器启用大小写不敏感匹配，Schema 准入仍要求声明的线上传输字段名。

生成的 JavaScript 一元失败在 `result.error.code` 中保留分类，并在 `result.error.cause` 中原样保留本地捕获的传输错误（含非 `Error` 值）。远端业务错误仅按线上传输的 code、message 与 details 重建；`cause` 不会经网络传输，也不会触发自动重试。

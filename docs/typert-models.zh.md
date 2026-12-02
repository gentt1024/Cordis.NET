# Typert 声明模型与独立客户端生成

[English](typert-models.md) | 中文

作者项目将声明事实提取为一份保存模型制品；消费项目据此选择输出后端（`.NET 数据 DTO`、`.NET Remote 客户端`或 `Web`）并提供显式参考模型，无需加载提供者实现程序集。

各后端（Host 绑定、`emit-dotnet`、`emit-dotnet-data` 与 `emit-web`）的权威支持与拒绝边界统一维护在[生成后端支持范围](development.zh.md#生成后端支持范围)。

## 普通声明模型

模型提取跟随 MSBuild 选定的编译引用，并读取对应解析程序集的 XML 文档。使用引用程序集时，仅修改私有方法体可跳过提取；合同或 XML 文档变化会使提取失效。当 SDK 选用实现 DLL 时，其字节本身作为输入参与校验。缺失或损坏的生成输出会重新生成。

在引用 `Cordis.NET.Composition` 的项目中，按精确 CLR 元数据名选择普通 Plugin、Service、Config 或对象声明：

```xml
<ItemGroup>
  <CordisTypertModelRoot Include="Example.Options" />
  <CordisTypertModelRoot Include="Example.Store`1" />
</ItemGroup>
```

泛型元数使用 CLR 反引号形式，嵌套类型使用 `+`。普通根类型必须是项目内编写且经由容器公开可访问的类型；显式选中的 `RemoteService` 源码类型即使非公开也会被分析以保留完整合同与诊断，但运行时服务生成仍要求公开的顶层非泛型 `partial` 类。普通分析不要求 Remote 特性、`partial` 声明或序列化上下文，也不执行任何构造函数、初始化器或方法。

正常构建与打包会将普通根与 Remote 根统一写入 `cordis/typert/$(AssemblyName).cordis.model.json`，本地输出路径可通过 `CordisTypertModelPath` 配置。定义与已应用引用相互独立；泛型参数归属/序数/约束、直接基类/接口、成员签名、重载、事件/委托、required/访问器/可空性/默认值事实、初始化器与文档均会保留。外部声明保留完整程序集/元数据身份与签名来源，不会重建缺失的源码初始化器或实现。

声明身份统一使用 LF 格式的 UTF-8 JSON，与生产端或消费端操作系统无关。在 Linux 上生成的保存模型可直接在 Windows 上消费。旧平台相关身份产生的模型必须重新提取，不得手工编辑。

Composition 包内自带匹配的编译器与分析器。请通过常规 `PackageReference` 和构建目标使用，并在打包作者 SDK 前用匹配工具重新提取参考模型闭包。

包内编译器可在不加载提供者实现的前提下校验并投影纯制品声明目录：

```console
dotnet <compiler> --roslyn-directory <selected-sdk-Roslyn-directory> inspect-model --model Example.cordis.model.json --output catalog.json
```

目录保留分析诊断，不生成绑定、Remote 注册、DTO 序列化器或可执行服务。语法错误与重复声明身份会拒绝提取并清理自有过期输出；其他前置编译错误会显式记录，因为合法构建可能依赖相邻生成器的输出。源码图上限为 256 个具名定义与 64 层嵌套引用；未解析签名或函数指针会记录为分析缺口。

`CordisTypertService=*` 将编写的服务选入同一声明制品，`CordisTypertModelRoot` 添加显式根类型。对应 CLI 入口为 `extract-model`，使用 `--roots` 与 `--service` 分别传入。共享 DTO（含嵌套与递归引用）的 JSON 命名策略冲突会在受影响投影中以 `TYPM113` 失败。

## 生成普通 C# DTO（`emit-dotnet-data`）

无需 Remote 声明或提供者程序集，即可从保存制品为选定普通类生成 DTO 与静态 STJ 上下文：

```xml
<PropertyGroup>
  <CordisTypertDataModel>Example.cordis.model.json</CordisTypertDataModel>
  <CordisTypertDataNamespace>Example.Consumer.Data</CordisTypertDataNamespace>
  <CordisTypertDataJsonContext>ExampleDataJson</CordisTypertDataJsonContext>
</PropertyGroup>
<ItemGroup>
  <CordisTypertDataRoot Include="Example.Options" />
  <CordisTypertDataReferenceModel Include="Shared.cordis.model.json" />
</ItemGroup>
```

可选的 `CordisTypertDataReferenceModel` 为从选定根可达的外部数据定义提供保存模型。解析要求精确的程序集限定声明身份（含程序集版本与公钥标记），仅凭类型名不匹配。参考模型只为其自有声明提供源码事实，不增加公开根（`CordisTypertDataRoot` 仍只选择主模型发布的根）。

等价 CLI 命令为 `emit-dotnet-data ... --reference-models reference-models.rsp`（每行一个相对于响应文件的模型路径）。冲突定义、缺失定义、不兼容形状与生成名称冲突均会拒绝；相同定义可出现在多个输入中，仅源码位置不同不构成冲突。请将每个模型与产生它的构建一同交付。

目标在 `CoreCompile` 之前调用 `emit-dotnet-data`。未变化的输出保留原字节与时间戳；生成失败会删除过期源码；`Clean` 清理生成源码与自有响应文件。若源码类型在公开分析面之外存在带显式 `JsonInclude` 的非公开实例数据成员，提取会记录 `TYPM202`，投影会拒绝该类型而非静默丢弃字段。`emit-dotnet-data` 的精确支持与拒绝形状见[生成后端支持范围](development.zh.md#生成后端支持范围)。

## 生成独立 Web 制品（`emit-web`）

保存的 Remote 模型无需加载提供者程序集即可产出 Web 制品：

```xml
<PropertyGroup>
  <CordisTypertWebModel>Example.cordis.model.json</CordisTypertWebModel>
  <CordisTypertService>example</CordisTypertService>
</PropertyGroup>
<ItemGroup>
  <CordisTypertWebReferenceModel Include="Shared.cordis.model.json" />
</ItemGroup>
```

常规构建会在 `$(CordisTypertOutputDirectory)web/` 下输出 `remote.schema.json`、`remote.mjs`、`remote.d.mts` 以及共享 `cordis-remote` 运行时对。打包时这些文件位于 `cordis/typert/web/`，应一并交付。等价编译器命令为 `emit-web --model Example.cordis.model.json --service example --reference-models references.rsp --output web`。生成失败会清理这五个文件，`Clean` 同时清理响应文件。

从 `remote.mjs` 导入 `createRemote` 与 `TypertConnection`，指向 Host 的 Remote 地址即可调用生成端点。该发射器与运行时描述符导出共用，直接读取声明事实与显式参考模型，不执行作者代码。

保存模型 Web 后端支持对受支持的无约束泛型数据声明执行闭合参数替换（例如 `Envelope<string>` 与 `Envelope<int>`）。若泛型声明位于另一程序集，通过 `CordisTypertWebReferenceModel` 传入所属源码模型。每个构造闭包保留各自的成员类型、嵌套实参可空性、条件输出省略以及独立的 Schema 定义。开放泛型参数、带约束泛型、字符串转换枚举及其他不支持形状继续显式拒绝，权威支持矩阵见[生成后端支持范围](development.zh.md#生成后端支持范围)。

Schema 文件是 JSON Schema 2020-12 定义目录：使用 `#/$defs/<转义后的 namespace/method/arguments>` 读取完整参数对象，或读取 `parameters/<wire>`、`result` 及可选 `uplink` 定义（键中的 `/` 转义为 `~1`，`~` 转义为 `~0`）。该后端不执行构造函数与访问器，因此保存模型 Web 目录不会把声明初始化器宣称为 Host 默认值。

对于事件，将 `CordisTypertService` 设为声明的事件名（如 `alpha/changed`）或精确委托元数据名。生成模块导出 `createEvents` 并借用共享 Connection：

```ts
import { createEvents } from './remote.mjs'
const events = createEvents(owner, connection, adapters)
events.on(owner, 'alpha/changed', (values, labels, required) => { /* consume typed arguments */ })
await events.run(signal, host => onReady(host.home))
```

Host 仍须显式选择生成的转发器，模型中的声明不会自动暴露事件。普通参数与瀑布请求描述 Host 输出，处理器回复描述 Host 输入，`next()` 描述剩余链条的输出。事件 Schema 目录使用 `<event>/args/<index>`、`request`、`reply` 和 `next` 键。

## 生成独立 .NET Remote 客户端（`emit-dotnet`）

设置 `CordisTypertService` 可使作者项目在构建时提取源码声明模型，并可与 `CordisTypertModelRoot` 共用：

```xml
<PropertyGroup>
  <CordisTypertService>settingsController</CordisTypertService>
</PropertyGroup>
```

若在同一制品中同时纳入普通 DTO 与其 Remote 服务：

```xml
<ItemGroup>
  <CordisTypertModelRoot Include="Example.SharedData" />
  <CordisTypertModelRoot Include="Example.SharedRemote" />
</ItemGroup>
```

服务引用的 `typeof` JSON 上下文及其已注册数据（含 `internal` 源码上下文）会自动纳入闭包。Remote 生成器会将选定服务事实与当前编译比对，漂移时以 `CORDISREMOTE002` 拒绝。

独立合同包无需引用提供者实现即可消费该保存模型：

```xml
<PropertyGroup>
  <CordisTypertService>settingsController</CordisTypertService>
  <CordisTypertClientModel>Example.cordis.model.json</CordisTypertClientModel>
  <CordisTypertClientNamespace>IndependentSettings.Client</CordisTypertClientNamespace>
  <CordisTypertClientName>SettingsClient</CordisTypertClientName>
  <JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>
</PropertyGroup>
```

若涉及外部 DTO 声明，添加显式参考模型：

```xml
<ItemGroup>
  <CordisTypertClientReferenceModel Include="Shared.cordis.model.json" />
</ItemGroup>
```

等价编译器命令为 `emit-dotnet --model Example.cordis.model.json --service settingsController --namespace IndependentSettings.Client --client SettingsClient --reference-models references.rsp --output SettingsClient.g.cs`。

构建目标在 `CoreCompile` 之前生成 DTO 与客户端源码以便 STJ 在同一轮编译中读取，并在还原后的首次设计时构建中自动生成语言服务输入（位于 `CordisTypertOutputDirectory` 下的 `design-time` 子目录）。`Clean` 清理两套生成文件；无变化时增量发射保留字节与时间戳。目标在执行期解析 `RoslynCoreAssembliesPath`，使 `dotnet build` 与 Visual Studio MSBuild 均绑定所选 SDK 的 Roslyn 程序集，仅在该属性缺失时回退到 `MSBuildSDKsPath`。

调用方 DTO 与生成辅助类型共享目标命名空间；名称冲突（例如 DTO 名与 `CordisTypertClientName` 相同）会在编译前被拒绝并移除过期输出。仅以程序集元数据存在的 JSON 上下文缺少复现序列化器所需的源码事实，以 `TYPM115` 拒绝；在所选数字处理策略下无法传输的非有限可选数值默认值以 `TYPM116` 拒绝。

```csharp
using var http = new HttpClient();
await using var connection = new TypertConnection(http, new Uri("http://localhost:5000/remote"));
await using var remote = new SettingsClient(connection);
var reply = await remote.DescribeAsync();
if (!reply.Ok) throw reply.Error;
var view = reply.Value;
```

普通调用返回 `Task<RemoteResult<T>>`，读取 `Value` 或 `Error` 前应先检查 `Ok`。无返回值作者方法为 `Task`，投影为 `Task<RemoteResult>`。下行流异步准备立即打开的 `RemoteStreamHandle<T>`，单次迭代并异步释放。释放客户端会等待自身调用与清理，不会释放借用的 `HttpClient` 或 `TypertConnection`。

### .NET 客户端中的作用域 Context 适配器

使用程序集特性声明 Context 键与线上传输身份类型：

```csharp
[assembly: TypertContext("document", typeof(string))]
```

作者程序集及其编译引用中的声明会进入保存模型；缺失接收者声明或键/类型冲突会被拒绝。在执行域内向客户端 `TypertRegistry` 注册 `TypertClientContextAdapter`：

```csharp
await callerContext.RunAsync(owner =>
{
    registry.RegisterClientContext(owner, "document", new(
        ctx => ctx.Metadata.TryGetValue("documentId", out var id) ? id : Undefined.Value,
        _ => null)); // Reverse lookup is unused by this outbound-only example.
    return Task.CompletedTask;
});
await using var connection = new TypertConnection(httpClient, remoteBase);
await using var client = new DocumentClient(connection);
await client.ReadAsync("doc-1");
var scoped = client.ForContext(callerContext, registry);
await scoped.ReadAsync();
```

带 `RemoteMethod(Context = "...")` 的方法会出现在作用域视图上，通过适配器身份选择 Host 接收者。直接方法仅在具有唯一一个 lookup 参数且其键存在同线上传输类型的 Context 声明时才获得作用域投影：普通客户端方法保留显式 lookup 参数，作用域视图省略该参数；多 lookup 方法保留显式线上传输参数。

`ForContext` 借用共享同一 Cordis 执行域的 Context 与 registry，并在每次调用的 `Context.RunAsync` 内读取当前适配器与身份。`Undefined.Value` 表示 Context 未提供身份；显式 `null` 对引用类型身份仍是有效线上传输值。释放父客户端会取消其请求并使作用域视图失效。完整示例见[共享包消费者](../tests/fixtures/DeclarationModel/SharedConsumer.cs)。

## 受支持的数据类型与方向性合同

### `System.Guid`

在默认源生成 STJ 上下文中，可在普通数据与 Remote/事件值中直接使用 `System.Guid`：

```csharp
public sealed record Item(Guid Id);

[RemoteMethod("echo")]
public Task<Item> EchoAsync(Item value) => Task.FromResult(value);
```

独立 C# 数据与调用方使用 `global::System.Guid`；Web 调用方收发带 `string`/`uuid` Schema 的字符串。`Guid?`、数组、受支持列表与字符串键字典值沿用相同映射。省略的可选参数 `Guid value = default` 取 `Guid.Empty`，显式 `null` 需要可空声明。TypeScript 字符串类型不保证 UUID 合法性，实际准入由 Host 的 STJ 编解码器判定。自定义转换器、`Guid` 字典键与应用 ID 包装器仍不受保存模型投影支持。

### 枚举

在 Remote 与普通数据声明中使用数值型 C# 枚举，并将 DTO 注册到作者的 `JsonSerializerContext`：

```csharp
public enum MotionStatus { Unavailable = -1, Succeeded = 4 }
public sealed class MotionResult
{
    public MotionStatus Status { get; set; } = MotionStatus.Unavailable;
    public MotionStatus? Previous { get; set; }
}
```

独立 .NET 合同生成的枚举保留原始底层整数类型、具名常量、别名、`Flags`、声明顺序与常量默认值，并支持内置默认的 `JsonStringEnumConverter<TEnum>` 策略（含整数回退与 `JsonStringEnumMemberName`）。Web 消费者使用数值（未命名 `(MotionStatus)37` 保持 `37`），并拒绝字符串转换枚举。

### 方向性数据合同

可选参数与可空值相互独立。`[DisallowNull] double? expectedRevision = null!` 接受省略或数字，但拒绝显式 JSON `null`；生成的 TypeScript 参数为 `expectedRevision?: number`。

同一个 DTO 无需重复声明即可拥有不同的输入与输出形状。`[JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Count { get; set; }` 在输入时要求 `Count`，在输出时允许省略。带 `DisallowNull` 的可空属性在输出时仍允许 `null`，在输入时拒绝 `null`。请直接使用生成方法的参数与返回类型，不要混用单一方向类型。

`new TypertConnection(base)` 与 `new TypertConnection(base, globalThis.fetch)` 均可用，调用方无需为原生 `fetch` 额外绑定 `this`。对于可选 `JsonElement` 字段，声明条件省略时 `Undefined` 表示省略，而显式 JSON `null` 是已提供值。

## Remote 输入上的静态数据默认值

使用普通声明与生成编解码器表达静态数据默认值：

```csharp
public sealed record Snapshot(int Id)
{
    public Policy Policy { get; init; } = new(false, []);
}
public sealed record Policy(bool Enabled, ImmutableArray<string> Overrides);
```

提取器记录精确构造类型、参数绑定与静态实参。受支持子集包括常量、`null`、空数组、后端识别的有限 BCL 集合形状，以及顶层非泛型主构造 record 类的递归组合值（前提是其构造函数仅将参数绑定到自动数据属性）。自定义构造函数/访问器体、行为型成员初始化器、可变静态状态、工厂与任意集合构建器不会被重放，并会被显式拒绝。

生成的 Host 绑定与独立 C# 客户端元数据共享同一套声明事实。`CreateDeclared` 接受可选的 `TypertInputDefault` 查询，将其暴露为输入 Schema `default` 注解，并在常规 Schema 校验与 STJ 反序列化前仅填充缺失的非必填字段。显式 `null`、`0`、`false` 与对象值保持不变；必填字段仍必填。输入默认值绝不填充缺失输出。

若生成 Host 服务绑定的 DTO 来自另一程序集，由于程序集元数据不保留成员初始化器表达式，请通过 Roslyn `AdditionalFiles`（后缀 `.cordis.model.json`）向声明服务的项目提供所属程序集的声明模型：

```xml
<ItemGroup>
  <PackageReference Include="Shared.Contracts" Version="1.0.0" GeneratePathProperty="true" />
  <AdditionalFiles Include="$(PkgShared_Contracts)/cordis/typert/Shared.Contracts.cordis.model.json" />
</ItemGroup>
```

DTO 所属方通过 `CordisTypertModelRoot` 选出 DTO 并随程序集打包模型；项目引用则从对应项目的 `CordisTypertModelPath` 引入该模型。Host 生成器校验模型身份、保留当前服务的漂移检查，并按精确程序集限定声明身份组合源码事实，同时拒绝冲突。即使程序集签名未变，模型内容变化也会触发增量重新生成。未提供所属模型时，仅能使用元数据可见事实。

在独立客户端中，可从 `Client.Info.Descriptors` 读取方法并调用 `method.Parameters[index].Input().Parse(json)`（或严格变体）。在编解码器之外直接调用 `JsonSerializer.Deserialize` 不会应用这些 Remote 输入默认值。

`TypertInputDefault` 之所以公开，是因为消费程序集中的生成代码需向 `CreateDeclared` 提供该元数据。任何手工提供的查询在编解码器生命周期内必须确定性一致、返回有效且不可变的克隆 `JsonElement` 值，且不得依赖请求状态或 Context。

可空性/默认值投影会对普通递归复用已访问声明，并对单条遍历路径上同一泛型声明的展开递归设定 256 次活跃使用上限。精确后端边界与拒绝形状请始终以[生成后端支持范围](development.zh.md#生成后端支持范围)为准。

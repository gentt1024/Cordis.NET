# Typert declaration models and independent clients

English | [中文](typert-models.zh.md)

Author projects extract declaration facts into a single saved model artifact; consumer projects choose an output backend (`.NET data`, `.NET Remote client`, or `Web`) and supply explicit reference models without loading the provider implementation.

For the authoritative capability and refusal matrix across all backends (Host binding, `emit-dotnet`, `emit-dotnet-data`, and `emit-web`), see [Generation backend support](development.md#generation-backend-support).

## Ordinary declaration models

Model extraction follows the compilation reference selected by MSBuild and reads XML documentation belonging to the original resolved assembly. With a reference assembly, changes confined to a private method body can skip extraction. A changed contract or XML file invalidates it. When the SDK selects an implementation DLL, its bytes remain an input. Missing or damaged generated output is rebuilt.

Select ordinary Plugin, Service, Config, and object declarations by exact CLR metadata name in a project referencing `Cordis.NET.Typert.Build`:

```xml
<ItemGroup>
  <CordisTypertModelRoot Include="Example.Options" />
  <CordisTypertModelRoot Include="Example.Store`1" />
</ItemGroup>
```

Generic arity uses the CLR backtick form; nested names use `+`. Ordinary roots must be authored in the project and publicly accessible through their containers. An explicitly selected source type marked `RemoteService` may also be non-public, so analysis can retain its complete contract and diagnostics. Selection does not register a capability. Runtime service generation still requires a public top-level non-generic partial class. Ordinary analysis requires no Remote attribute, partial declaration, or serializer context, and executes no constructor, initializer, or method.

Normal build/pack writes the same `$(AssemblyName).cordis.model.json` under `cordis/typert/` for ordinary and Remote roots. `CordisTypertModelPath` controls the local output path. Definitions and applied references are distinct. Generic parameter owners/ordinals/constraints, direct bases/interfaces, member signatures, overloads, events/delegates, required/accessor/nullability/default facts, initializers, and documentation are retained. Attributes include return, getter/setter, and setter-value targets; parameter facts include extension `this` and `scoped`. Attribute types and `typeof` values retain complete declaration references, including array values, and enter the referenced graph. External declarations keep complete assembly/metadata identity and their recorded signature provenance; absent source initializers and implementations are not reconstructed.

Declaration identity uses UTF-8 JSON with LF formatting, independently of the producer or consumer operating system. A saved model can be generated on Linux and consumed on Windows. Models produced with older platform-dependent identities must be re-extracted rather than edited.

The directly referenced build-only package carries the matching compiler and analyzer. Use its normal `PackageReference` and build targets, and re-extract the reference-model closure with matching tools before packing author SDKs.

The packaged compiler validates and projects an artifact-only declaration catalog without loading or referencing the provider implementation:

```console
dotnet <compiler> --roslyn-directory <selected-sdk-Roslyn-directory> inspect-model --model Example.cordis.model.json --output catalog.json
```

The catalog retains analysis diagnostics and generates no binding, Remote registration, DTO serializer, or executable Service. Syntax errors and duplicate declaration identities refuse extraction and remove owned stale output. Other pre-generator compilation errors are recorded explicitly because a valid build can depend on neighboring generator output. Source graph limits are 256 named definitions and 64 nested references; unresolved/function-pointer signatures are diagnosed as analysis gaps.

`CordisTypertService=*` selects the authored services into the same declaration artifact; `CordisTypertModelRoot` adds explicit roots. The CLI entry is `extract-model`, with `--roots` for the root response file and `--service` for service selection; either or both may contribute roots. Conflicting JSON naming policies for a shared DTO, including nested and recursive references, fail with `TYPM113` in the affected projection.

## Generate ordinary C# DTOs (`emit-dotnet-data`)

Selected ordinary classes can generate DTOs and a static STJ context from the saved artifact without a Remote declaration or provider assembly:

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

The optional `CordisTypertDataReferenceModel` items supply saved models for external data definitions reached from the selected roots. Resolution requires an exact assembly-qualified declaration identity, including the assembly version and public-key token; names alone do not match. A referenced model supplies source facts for its own declarations, and references do not add public roots (`CordisTypertDataRoot` still selects only roots published by the primary model).

The equivalent CLI accepts `emit-dotnet-data ... --reference-models reference-models.rsp`, listing one model path per line relative to the response file. Conflicting source definitions, missing definitions, incompatible shapes, and generated name collisions are refused. Identical definitions may appear in several inputs; different source locations alone do not conflict. Deliver each model with the build that produced it.

The target invokes `emit-dotnet-data` before `CoreCompile`. Unchanged generated output retains its bytes and timestamp; generation failure removes stale source; `Clean` removes generated source and owned response files. Extraction records `TYPM202` on a source type whose non-public instance data member has explicit `JsonInclude` outside the public analysis surface, and projection rejects that type rather than silently dropping the JSON member. For exact supported and refused shapes in `emit-dotnet-data`, see [Generation backend support](development.md#generation-backend-support).

## Generate independent Web artifacts (`emit-web`)

A saved Remote model can produce Web artifacts without loading the provider assembly:

```xml
<PropertyGroup>
  <CordisTypertWebModel>Example.cordis.model.json</CordisTypertWebModel>
  <CordisTypertService>example</CordisTypertService>
</PropertyGroup>
<ItemGroup>
  <CordisTypertWebReferenceModel Include="Shared.cordis.model.json" />
</ItemGroup>
```

Normal build emits `remote.schema.json`, `remote.mjs`, `remote.d.mts`, and the `cordis-remote` runtime pair into `$(CordisTypertOutputDirectory)web/`. Pack includes these files under `cordis/typert/web/`; deliver that directory together. `emit-web --model Example.cordis.model.json --service example --reference-models references.rsp --output web` is the equivalent compiler command. Failed generation removes those five files; `Clean` also removes the response file.

Import `createRemote` and `TypertConnection` from `remote.mjs`, construct a Connection for the Host's Remote address, and call the generated endpoint methods. The emitter is shared with runtime-descriptor generation and reads declaration facts plus explicit reference models without executing author code.

The saved-model Web backend substitutes closed arguments of supported unconstrained generic data declarations, such as `Envelope<string>` and `Envelope<int>`. Pass the owning source model through `CordisTypertWebReferenceModel` when the declaration belongs to another assembly. Each constructed closure retains its own member types, nested argument nullability, conditional output omission, and distinct Schema definition. Open generic parameters, constrained generics, string-converted enums, and other unsupported shapes remain explicitly refused; see [Generation backend support](development.md#generation-backend-support) for the authoritative matrix.

The Schema file is a JSON Schema 2020-12 definition catalog. Select `#/$defs/<escaped namespace/method/arguments>` for a complete argument object, or the `parameters/<wire>`, `result`, and optional `uplink` definitions. Escape `/` as `~1` and `~` as `~0` in a definition key. Declaration initializers are not advertised as Host defaults in the saved-model Web catalog because constructors and accessors are not executed by this backend.

For an event, set `CordisTypertService` to its declared event name (for example `alpha/changed`) or exact delegate metadata name. The module exports `createEvents` and borrows the shared Connection:

```ts
import { createEvents } from './remote.mjs'
const events = createEvents(owner, connection, adapters)
events.on(owner, 'alpha/changed', (values, labels, required) => { /* consume typed arguments */ })
await events.run(signal, host => onReady(host.home))
```

The Host must still explicitly select the generated forwarder; a declaration in a model does not expose the event. Ordinary arguments and waterfall requests describe Host output; handler replies describe Host input; `next()` describes output from the remaining chain. The event Schema catalog uses `<event>/args/<index>`, `request`, `reply`, and `next` keys.

## Generate an independent .NET Remote client (`emit-dotnet`)

Setting `CordisTypertService` opts an author project into source-model extraction alongside `CordisTypertModelRoot`:

```xml
<PropertyGroup>
  <CordisTypertService>settingsController</CordisTypertService>
</PropertyGroup>
```

To include both an ordinary DTO and its Remote service in one artifact:

```xml
<ItemGroup>
  <CordisTypertModelRoot Include="Example.SharedData" />
  <CordisTypertModelRoot Include="Example.SharedRemote" />
</ItemGroup>
```

The service's `typeof` JSON context and its registered data enter the closure, including an internal source context. The Remote generator compares selected service facts with the current compilation and refuses drift with `CORDISREMOTE002`.

A separate contract package consumes that saved model without referencing the provider implementation:

```xml
<PropertyGroup>
  <CordisTypertService>settingsController</CordisTypertService>
  <CordisTypertClientModel>Example.cordis.model.json</CordisTypertClientModel>
  <CordisTypertClientNamespace>IndependentSettings.Client</CordisTypertClientNamespace>
  <CordisTypertClientName>SettingsClient</CordisTypertClientName>
  <JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>
</PropertyGroup>
```

For external DTO declarations, add explicit reference models:

```xml
<ItemGroup>
  <CordisTypertClientReferenceModel Include="Shared.cordis.model.json" />
</ItemGroup>
```

The equivalent compiler command is `emit-dotnet --model Example.cordis.model.json --service settingsController --namespace IndependentSettings.Client --client SettingsClient --reference-models references.rsp --output SettingsClient.g.cs`.

The target writes generated DTO and client source before `CoreCompile` so STJ sees it in the same compilation, and also produces language-service inputs on the first design-time build after restore (under the `design-time` subdirectory of `CordisTypertOutputDirectory`). `Clean` removes both sets of generated files; identical incremental emission preserves bytes and timestamps. The targets resolve `RoslynCoreAssembliesPath` at execution time so both `dotnet build` and Visual Studio MSBuild bind the selected SDK's Roslyn assemblies, falling back to `MSBuildSDKsPath` only when absent.

Caller DTOs share the target namespace with generated helper types; conflicting names (such as a DTO matching `CordisTypertClientName`) are rejected before compilation and stale output is removed. A JSON context available only as assembly metadata lacks the source facts needed to reproduce its serializer and is refused with `TYPM115`. A non-finite optional numeric default that cannot be transmitted under the selected JSON number handling is refused with `TYPM116`.

```csharp
using var http = new HttpClient();
await using var connection = new TypertConnection(http, new Uri("http://localhost:5000/remote"));
await using var remote = new SettingsClient(connection);
var reply = await remote.DescribeAsync();
if (!reply.Ok) throw reply.Error;
var view = reply.Value;
```

Ordinary calls return `Task<RemoteResult<T>>`; inspect `Ok` before reading `Value` or `Error`. No-value authors return `Task`, projected as `Task<RemoteResult>`. Downlink calls asynchronously prepare an eagerly opened `RemoteStreamHandle<T>`; iterate once and await disposal. Client disposal awaits its own calls and cleanup without disposing borrowed `HttpClient` or `TypertConnection`.

### Scoped Context adapters in .NET clients

Declare Context keys and wire identity types with assembly attributes:

```csharp
[assembly: TypertContext("document", typeof(string))]
```

Declarations in the author assembly and its compiler references enter the saved model. Missing receiver declarations and conflicting key/type declarations are refused. Register `TypertClientContextAdapter` on the client's `TypertRegistry` inside the execution domain:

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

A method with `RemoteMethod(Context = "...")` appears on the scoped view and uses the adapter identity to select the Host receiver. A direct method gains a scoped projection only when it has exactly one lookup parameter whose key has a Context declaration with the same wire type; its ordinary client method retains the explicit lookup argument, while the scoped view omits it. Methods with multiple lookups retain their explicit wire arguments.

`ForContext` borrows the Context and registry (which must share a Cordis execution domain) and reads the current adapter and identity on each invocation inside `Context.RunAsync`. `Undefined.Value` means the Context does not supply an identity; explicit `null` remains a present wire value for reference-type identities. Disposing the parent client cancels its requests and invalidates its views. See the [shared package consumer](../tests/fixtures/DeclarationModel/SharedConsumer.cs) for complete examples.

## Supported data types and directional contracts

### `System.Guid`

Use `System.Guid` directly in ordinary data and Remote/event values with the default source-generated STJ context:

```csharp
public sealed record Item(Guid Id);

[RemoteMethod("echo")]
public Task<Item> EchoAsync(Item value) => Task.FromResult(value);
```

Independent C# data and callers use `global::System.Guid`; Web callers accept and return strings with `string`/`uuid` Schema. `Guid?`, arrays, supported lists, and string-key dictionary values compose with the same mapping. An omitted optional `Guid value = default` uses `Guid.Empty`; explicit `null` requires a nullable declaration. TypeScript string typing does not establish UUID validity; the Host's STJ codec admits or rejects actual values. Custom converters, `Guid` dictionary keys, and application ID wrappers remain unsupported by saved-model projection.

### Enums

Keep numeric C# enums in Remote and ordinary data declarations and register the DTO in the author's `JsonSerializerContext`:

```csharp
public enum MotionStatus { Unavailable = -1, Succeeded = 4 }
public sealed class MotionResult
{
    public MotionStatus Status { get; set; } = MotionStatus.Unavailable;
    public MotionStatus? Previous { get; set; }
}
```

Independent .NET contracts generate enum declarations with the original underlying integer type, named constants, aliases, `Flags`, declaration order, and constant defaults, and also support the built-in default `JsonStringEnumConverter<TEnum>` policy (including integer fallback and `JsonStringEnumMemberName`). Web consumers use numeric values (an unnamed `(MotionStatus)37` remains `37`) and refuse string-converted enums.

### Directional data contracts

Optional parameters and nullable values are independent. `[DisallowNull] double? expectedRevision = null!` accepts omission or a number, and rejects explicit JSON `null`; the generated TypeScript parameter is `expectedRevision?: number`.

A DTO may have different input and result shapes without a second declaration. `[JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Count { get; set; }` requires `Count` on input and allows `Count` to be absent on output. A nullable getter with `DisallowNull` still permits `null` in the result while rejecting it on input. Use the generated method's parameter and result types rather than reusing one directional type for both.

`new TypertConnection(base)` and `new TypertConnection(base, globalThis.fetch)` both work without requiring callers to rebind native `fetch`. For optional `JsonElement` fields, `Undefined` can represent omission when the author declares conditional omission, whereas explicit JSON `null` is a present value.

## Static data defaults on Remote input

Use the ordinary declaration and generated codec for a static data default:

```csharp
public sealed record Snapshot(int Id)
{
    public Policy Policy { get; init; } = new(false, []);
}
public sealed record Policy(bool Enabled, ImmutableArray<string> Overrides);
```

The extractor records the exact constructed type, parameter bindings, and static arguments. The supported subset is constants, `null`, empty arrays, finite BCL collection shapes recognized by the backend, and recursively composed values of top-level non-generic primary record classes whose constructor only binds parameters to automatic data properties. Custom constructor/accessor bodies, behavioral member initializers, mutable static state, factories, and arbitrary collection builders are not replayed and remain explicit refusals.

Both generated Host bindings and independent C# client metadata share these declaration facts. `CreateDeclared` accepts an optional `TypertInputDefault` query, exposes its values as input Schema `default` annotations, and fills only absent, non-required fields before normal schema validation and STJ deserialization. Explicit `null`, zero, `false`, and object values remain present; required fields remain required. Input defaults never fill missing outputs.

For a generated Host Service binding whose DTOs come from another assembly, supply that owner's declaration model to the project declaring the Service through Roslyn `AdditionalFiles` (with the `.cordis.model.json` suffix), because assembly metadata does not retain member initializer expressions:

```xml
<ItemGroup>
  <PackageReference Include="Shared.Contracts" Version="1.0.0" GeneratePathProperty="true" />
  <AdditionalFiles Include="$(PkgShared_Contracts)/cordis/typert/Shared.Contracts.cordis.model.json" />
</ItemGroup>
```

The owner selects its DTOs with `CordisTypertModelRoot` and packs the resulting model with its assembly; for a project reference, include the model from that project's `CordisTypertModelPath`. The Host generator verifies model identities, preserves the current Service's drift check, and composes source facts by exact assembly-qualified declaration identity while refusing conflicts. Model-content changes invalidate the incremental generator input even when the assembly signature is unchanged. Without the owner's model, only metadata-visible facts are available.

For an independent client, read the method from `Client.Info.Descriptors` and call `method.Parameters[index].Input().Parse(json)` (or the strict variant). Plain `JsonSerializer.Deserialize` outside the codec does not apply these Remote input defaults.

`TypertInputDefault` is public because generated code in a consumer assembly supplies this metadata to `CreateDeclared`. Any manually supplied query must be deterministic for the codec lifetime, return valid immutable cloned `JsonElement` values, and perform no request-dependent or Context-dependent work.

The nullability/default projection reuses visited declaration uses for ordinary recursion and bounds expanding generic recursion at 256 active uses of the same generic declaration along one traversal path. For exact backend boundaries and refused shapes, always refer to [Generation backend support](development.md#generation-backend-support).

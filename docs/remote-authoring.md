# Authoring and exposing Remote services

English | [中文](remote-authoring.zh.md)

Add `Cordis.NET.Remote.Abstractions` to the Service project and `Cordis.NET.AspNetCore` to an HTTP/WebSocket Host. Supply explicit `System.Text.Json` metadata, provide the real service in a Cordis Context, and register its generated contribution. Declaration alone does not start or expose a provider.

For generating provider-independent DTOs and clients from saved declaration models, see [Typert models and independent clients](typert-models.md). For forwarding typed events to Remote listeners, see [Remote events](remote-events.md).

## Declare and generate native Remote contracts

`Cordis.NET.Typert.Build` carries its Roslyn analyzer in the NuGet analyzer directory. Declare a public, top-level, non-generic `partial` class with `[RemoteService]` and explicit `[RemoteMethod]` attributes, paired with a source-generated `JsonSerializerContext` for boundary types. This example follows the [independent Remote author](../tests/fixtures/TypertConsumer/Author.cs):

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

The generator emits `EchoServiceTypert.Contribution("IndependentRemote")`, descriptors, and direct typed invocation bindings. The plugin still provides its actual `EchoService` under `sample:remote` using `Context.Provide`; contract registration does not create or activate that service. JSON naming, member nullability, and required constructor fields follow the supplied metadata (the two `Respect...` settings above are author choices, not implicit generator defaults). Declare metadata for every ordinary argument and result type. Unsupported declarations fail compilation; unsupported client schema shapes fail client generation.

An explicit Remote class may derive from `Service<TState>`. Its `CreateView` can create a fresh caller-bound view sharing the provider's `State`; generated bindings invoke that view while the Gateway checks the underlying registration and original provider value. Ordinary in-process Service consumption continues to use the Core API directly.

Generated metadata codecs use `TypertCodec.CreateDeclared` to retain nullability from the common declaration model where CLR metadata erases it, including supported collection elements and dictionary values. Always-ignored members do not override active JSON properties. `TypertCodec` prepares and checks its schema lazily on first `Schema` or `Decode` use; `Decode` validates the supported native subset before deserializing, while `Encode` serializes with supplied metadata without validating result schema. Client projection also preserves `prefixItems` as readonly tuples (including bounded optional prefix elements, nested local references, and unbounded typed or unknown tails), as demonstrated in the [tuple fixture](../tests/fixtures/TypertConsumer/TupleContract.cs).

Remote methods support required ordinary parameters and optional parameters with supported constant defaults, returning `Task`, `Task<T>`, or (with `[RemoteMethod(Stream = true)]`) `IAsyncEnumerable<T>`. Omitting an optional argument uses its authored default; explicit `null` remains a separate wire value subject to the parameter's null contract. A final `CancellationToken` parameter supplies cooperative cancellation and may declare `= default`; it is not a wire argument. See the [optional-parameter consumer](../tests/fixtures/TypertOptional/OptionalConsumer.cs).

## Register, call, and withdraw contracts

Create a `TypertRegistry` and `TypertGateway` in the existing Cordis Context. `TypertLoader.StartAsync` discovers contributions for live Loader entries through an explicit artifact resolver without scanning assemblies. Static hosts register generated contribution factories with `StaticTypertArtifactResolver.Register`; dynamic CLR entries can implement `ITypertArtifactProvider.CreateTypertContribution()` alongside `IClrPluginModule.CreatePlugin()`, and the Host passes its CLR resolver to `ModuleExportTypertArtifactResolver` to read the contribution from the loaded generation. See the [static consumer](../tests/fixtures/TypertConsumer/Consumer.cs) and [multi-entry consumer](../tests/fixtures/ClrMultiEntry/Consumer.cs).

The Typert loader's owner Fiber owns registrations and its activation-lifetime import cache. Multiple live entries of one exact module request share a contribution; removing the last matching entry withdraws it unless that request was explicitly configured. Registry registration validates the contribution before publishing and rejects conflicts.

The Gateway checks the selected definition, context, lookup, and service registrations before dispatch. Once admitted, a call returns the outcome of its bound implementation: replacing a provider preserves the result of an already-dispatched command and the iterator of an open stream. See the [lifetime cases](../tests/fixtures/TypertConsumer/LifetimeCases.cs).

For dynamic bundle replacement, keep the Typert loader owner and call `SuspendAsync` with the affected exact Loader request names after candidate preparation and before switching provider Fibers. After the resolver commits, call `ResumeAsync` for those requests. On failure, resume only when `PluginReplacementFailure.Recovery` confirms `Succeeded`; otherwise keep that scope suspended. Same-request lifecycle reentry from registration or withdrawal observers is refused. Retained contributions, clients, service objects, or errors can still keep collectible code alive; release them when their ownership ends.

Create a Host-owned `TypertHostConnection` with explicit `TypertPeerOptions` inside the owning Context, and call `UseWebSockets()` before `MapCordisRemote`. For one admitted identity, pass its connection directly; for multiple identities on one route, supply an admission callback that selects a `TypertHostConnection` from the authenticated `HttpContext` or returns `null` to refuse admission. Endpoint authorization still applies to each logical call.

Direct Gateway calls always require an explicit `TypertPeer`: call `gateway.InvokeAsync(endpoint, arguments, peer)` / `gateway.StreamAsync(endpoint, arguments, peer)` or invoke through an explicitly bound `TypertHostConnection`. A socket borrows its admitted Peer for its lifetime; closing the socket releases its registration, while the Host owns Peer disposal.

Unary calls use the fixed `client-request` / `server-response` envelope and correlated `rpcId`. A cancelled business failure is normalized by the Gateway; cancellation does not prove that a write never executed. Stream cleanup waits for pending native reads before disposing the iterator in its invocation Context; drain active iterators before closing that Context.

Generate `.mjs` and `.d.mts` runtime artifacts with `TypertClientGenerator.GenerateClient(contribution)`. Ship `TypertClientRuntime.Module` as `cordis-remote.mjs` and `TypertClientRuntime.Declaration` as `cordis-remote.d.mts` beside them. This runtime export reads actual Host descriptors and STJ Schema through the shared emitter; it is distinct from the saved-model backend in [Typert models](typert-models.md), and clients from both routes share the same Connection and invocation contract.

For expected business rejections, throw `RemoteError` at the service boundary with a public code, message, and optional JSON details; Gateway preserves those fields. Ordinary unhandled exceptions become `gateway/internal` with their exception message retained. Applications that must conceal internal details should map failures and log diagnostics at their business invocation boundary rather than relying on outer ASP.NET exception middleware.

### Output contracts (`ResultSchema` and `resultCodecs`)

`TypertCodec.Schema` describes input; the public read-only `ResultSchema` describes JSON output:

```csharp
var contribution = EchoServiceTypert.Contribution("Example.Author");
var resultCodec = contribution.Invocations.Single(method => method.Endpoint == "example/echo").Result;
File.WriteAllText("echo-result.schema.json", resultCodec.ResultSchema.GetRawText());
```

Exported `ResultSchema` JSON can be stored and consumed without the provider or its `JsonTypeInfo`. It reflects output-specific rules (conditional omission, read-only/computed members, accessor nullability) and preserves lazy projection with `NotSupportedException` for unsupported constructs. Reading `ResultSchema` adds no automatic Gateway result validation; applications choose when to validate.

In TypeScript, import the executable output contract from the generated module:

```typescript
import { resultCodecs } from "./remote.mjs";

const output = resultCodecs["sample/Echo"].parse(decodedValue);
```

`parse` validates reconstructed values (including `Uint8Array` for default binary metadata) and returns the typed value or throws `TypeError`, with recursive evaluation bounded to 256 levels. Generated strict unary callers decode non-void results with their generated codec after attachment recovery and cancellation checks; invalid JSON or binary results report `gateway/internal` with the local `TypeError`.

### Connecting a TypeScript client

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

Await `mountRemote`: it registers owner cleanup and contributes methods to the shared root `remote.<namespace>` service. Disjoint contributions can share a namespace; duplicate methods or unrelated services are refused. Client disposal drains its work without closing the borrowed Connection; the application owns Connection disposal.

## Inspect Remote metadata (`TypertRemoteInfo`)

Use the generated Host `Info(package)` factory or an independent .NET caller's static `Info` (`CreateInfo(package)` for an explicit deployment package identity) to inspect Remote methods without opening a connection. `Methods` contains direct endpoints; `Descriptors` also includes Context receivers. For registered facts, use `TypertRegistry.GetLocalInfo(package)` or `GetRemoteInfo(package)`.

For a selected descriptor, call `Input()` or `Input(strict: true)` and parse named wire arguments with `Parse(JsonElement)`. Read `JsonSchema` only when a tool consumer needs a projection and handle `JsonSchemaError` when unavailable (an unavailable tool projection does not invalidate the parser). `ResultValue` exposes result metadata separately; `UplinkValue` exposes stream-item input metadata.

Pass parsed arguments to `descriptor.Invoke(client, arguments, cancellationToken)` on a generated client implementing `ITypertNamedRemote`. Browser generated modules expose `info`, named `methods`, `input({ strict: true })`, and `invoke(remote, arguments, signal)`.

## Peer identities, resources, and access policies

Create Peers inside their owning Context with explicit principal and event interaction capacity:

```csharp
var connection = new TypertHostConnection(owner, gateway,
    new TypertPeerOptions(TypertPrincipal.Owner, TypertPeerInteractions.None));
```

To bind a separate lifetime, create `new TypertPeer(owner, options)` in the owner's execution domain and pass it explicitly to `gateway.InvokeAsync` or `gateway.StreamAsync`. Dispose the Peer when its session ends and await stream cleanup before closing the root.

Construct `TypertPrincipal` in the Host's identity adapter from trusted, credential-free JSON containing a `kind` field (cloned on construction). Never trust a principal field from an incoming request payload. `TypertPrincipal.PrincipalOf(TypertInvocation.Current)` returns the non-owner identity, or `null` for the owner and outside a Remote call.

Register a domain-owned default identity field with `registry.RegisterResource(owner, "document", new TypertResourceDeclaration("documentId"))` (do not register the reserved `global` kind). Set `Resource = "document"` on the relevant `TypertLookupProvider` or `TypertHostContextAdapter`.

### Resource policies (`TypertRemoteAccess`)

Inside the Host execution domain, provide `TypertRemoteAccess` as `remoteAccess` and register policies in their owner's Fiber:

```csharp
var access = new TypertRemoteAccess(ctx);
ctx.Provide("remoteAccess", access);
var read = new TypertAccessRole("document reader", "document", ["documents/read"]);
access.RegisterPolicy(ctx, "guest", new(principal =>
    [new(read, TypertAccessResource.Create("document", "document-1"))]));
```

Read current business grants inside the policy callback rather than caching decisions across calls. A condition receives the action, resource, and decoded named arguments (`null` for `Allows`). Return `TypertAccessDecision.Allowed` or `new TypertAccessDecision.Deny("reason")`. Call `access.Allows(itemResource)` inside Remote methods to filter list/stream items. Policy registration is withdrawn with its owner; exceptions fail closed.

Default resource extraction uses registry resource declarations and provider `Resource` facts. For custom extraction (such as setter-only fields, opaque custom-codec objects, or polymorphic values), implement `ITypertRemoteResourceSource`: `ResourceReaders` is indexed by exported method name and resource kind, receiving decoded CLR arguments, lookup identities as `JsonElement`, omitted slots as `Undefined.Value`, and the cancellation token separately. Return one or more IDs, or `null` to remove the kind; empty or invalid IDs refuse the call. Readers must not resolve Context or lookup objects, and ordinary JSON decode errors are reported before Service, Context, or lookup preparation.

### Event access and permission clients

Register the standard follow contribution alongside the Host service:

```csharp
var access = new TypertRemoteAccess(ctx);
ctx.Provide("remoteAccess", access);
access.RegisterRemote(ctx, registry);
```

Use roles containing `event:<selected-event-name>` to allow non-owner notifications, and attach `ResourceReaders` to the selected event definition when notifications name resources (cast each positional reader argument to `JsonElement`; event readers must return nonempty IDs). Owner subscriptions do not need grants. Bind a session's Peer lifetime to revocation because changing policies does not retract already-queued notifications.

Call `Invalidate()` after changing bindings, expiry, or conditional answers (or pass the affected principal to wake matching followers). `SnapshotFor(principal)` supplies an explicit UI baseline hint without bypassing Gateway authorization. `remoteAccess/follow` requires no grant and always observes the calling Peer.

For .NET clients, construct `TypertRemoteAccessClient` with the owning Context and borrowed Connection, read `State`, and run `RunAsync` per transport generation. For browser modules, import `mountAccess` from `@cordis-net/client-modules/access`, call `mountAccess({ context, connection })`, subscribe via `source(kind, id, action)` or `global(action)`, and dispose before releasing Context/Connection.

## Scoped calls, streams, and Peer routing

### Browser scoped Remote consumption

Mount the generated contribution once in its owning Cordis Fiber and read the typed namespace through the consuming Context:

```typescript
import { mountRemote, getRemote } from './shared.mjs'

const mounted = await mountRemote(owner, connection, contextAdapters)
const remote = getRemote(agentContext, 'sharedData')
const result = await remote.scopedRead({ text: 'hello' })
const document = await remote.read({ suffix: '!' })
await mounted.dispose()
```

`getRemote` reads the `remote.<namespace>` service without creating a connection or registry, preserving Cordis tracing on saved callbacks. The borrowed adapter source supplies `getClient(key)` and synchronous `identity(caller)`, re-read on every call. Receiver-scoped methods supply the declared identity field to select the Host Context; lookup-scoped methods supply the declared lookup argument. Disposing `mounted` rejects retained callbacks and ends its work while leaving borrowed Context, adapters, and Connection owned by their callers.

### Typed Remote uplink

Declare a typed uplink stream separately from ordinary wire arguments:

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

Register the input element type in the author's STJ context. For explicitly absent items, use `IAsyncEnumerable<RemoteOptional<string?>>` (`HasValue` distinguishes absence from explicit `null`).

```csharp
await using var stream = await client.ExchangeAsync("prefix:", cancellationToken);
stream.Send(null);
stream.Send("first");
stream.End();
await foreach (var item in stream.WithCancellation(cancellationToken))
    Console.WriteLine(item);
```

`Send` validates and enqueues locally (without acknowledging Host receipt); `End` is idempotent and half-closes input while output remains readable. Duplex methods return `Task<RemoteStreamHandle<TOutput, TInput>>` in .NET and `RemoteDuplexHandle<Output, Input>` in TypeScript. `DisposeAsync` cancels the logical call and awaits owned local work without closing sibling streams or the Connection. Host input codec failure terminates the logical stream even if the author catches the input exception.

### Registration scopes and Peer event routing

Inside the owner's Cordis execution domain, create a registration scope and route events to its opaque key:

```csharp
await using var scoped = Scope.Create(owner, subject);
scoped.Context.On("app/changed", (_, args) => {
    Observe(args[0]);
    return Undefined.Value;
});
owner.Events.EmitWith(Scope.Target(subject, subject), "app/changed", change);
```

`Scope.Of(context)` reads the nearest inherited tag; `parent` in `Scope.Create` or `Scope.BindParent(key, parent)` sets routing ancestry without transferring ownership. Remote methods read `TypertInvocation.Current!.Peer!` for the admitted Peer and register through `peer.Context`; a child scope with `parent: peer` routes upward to Peer listeners. Do not dispose the borrowed `peer.Context`.

### Runtime numeric metadata and local failure causes

For a JIT author whose initializer semantics require reflection metadata, an explicit `JsonSerializerContext.GetTypeInfo` may return metadata from a configured `DefaultJsonTypeInfoResolver` while keeping declared naming/nullability facts aligned. Runtime export via `TypertClientGenerator.GenerateClient(contribution)` supports the following numeric policies (without promising saved-model or Native AOT replay):

| Numeric policy | Input | Result and event output |
|---|---|---|
| Strict | JSON number, then native type/range admission | JSON number |
| AllowReadingFromString | JSON number or finite native numeric string | JSON number |
| WriteAsString / AllowNamedFloatingPointLiterals / other combinations | Affected metadata projection refused | Affected metadata projection refused |

Supported scalars are `byte`/`sbyte`, `short`/`ushort`, `int`/`uint`, `long`/`ulong`, `float`/`double`, and `decimal` (including nullable and container shapes). Schema admission requires declared wire field names even if the underlying serializer enables case-insensitive matching.

Generated JavaScript unary failures classify errors in `result.error.code` and preserve locally caught transport errors unchanged in `result.error.cause` (including non-`Error` values). Remote business errors are reconstructed only from wire code, message, and details; `cause` is never transmitted over the wire and does not trigger automatic retries.

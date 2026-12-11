# Authoring in-process plugins and applications

English | [中文](plugin-authoring.zh.md)

This guide covers in-process plugin authoring, configuration binding, external callbacks, scoped registries, application boot, and profile lifecycle hooks. For your first runnable plugin, start with [getting started](getting-started.md). For how packages, modules, entries, and `Inject` relate, see [core concepts](core-concepts.md).

These guides cover Cordis.NET `0.2.2-alpha.3` (`net11.0`, current source). See the [compatibility guide](compatibility.md#current-baseline-and-author-migration) when upgrading from `0.2.2-alpha.1` or an earlier release.

## Start with the runnable example

Use Core for plugins and services, and Configuration for configuration helpers. Cordis.NET `0.2.2-alpha.3` targets `.NET 11` (`net11.0`) exclusively; in-process C# plugins require neither a browser nor Node. For dynamic CLR plugins and in-process hot replacement, see [Choose a Host runtime](clr-artifacts.md#choose-a-host-runtime).

Run these source examples from the repository root with the SDK pinned in `global.json`. For an application that uses published packages without a checkout, start with [getting started](getting-started.md).

The [shared contracts](../examples/Probes.Contracts/Probes.cs), [provider and configuration](../examples/Probes.Plugin/ProbeModule.cs), and [static host with two consumers](../examples/Probes/Program.cs) demonstrate a plain formatting capability, a caller-bound probe registry, typed events, early revocation, provider disappearance, and consumer reactivation.

```console
dotnet run --project examples/Probes/Probes.csproj
dotnet publish examples/Probes/Probes.csproj -c Release -r win-x64 -p:PublishAot=true
```

Use the runtime identifier for the machine that builds and runs the executable. Completed platform validation results are recorded in [validation](validation.md). The [V1](../tests/fixtures/ProbeV1/ProbeV1.csproj) and [V2](../tests/fixtures/ProbeV2/ProbeV2.csproj) DLL fixtures compile the same provider source behind an [explicit CLR entry](../tests/fixtures/ProbeEntry.cs).

## Choose the smallest useful authoring form

| Task | Existing form | Optional convenience | When the simpler form is enough |
|---|---|---|---|
| Read a declared capability | `(IProbeRegistry)ctx.Reflect.Read("probes")!` | `ctx.Reflect.Read<IProbeRegistry>("probes")`; the contract's C# extension property exposes `ctx.Probes` | One read may need only the cast. The generic overload centralizes the cast; a shared extension centralizes the name. |
| Publish or observe one payload | String name and `object?[]` arguments | `EventKey<ProbeChanged>` and typed `On`/dispatch overloads | Existing multi-argument protocols keep their raw layout. A key pays for itself across publishers and listeners. |
| Validate configuration | `Plugin<T>.Config = raw => ...` | `ConfigBinding.FromJsonTypeInfo(metadata, validate: rules)` | A scalar or non-data contract often needs only a short direct validator. Metadata is useful for nested data contracts. |
| Accept external notifications | Effect-owned subscription, registration flag, `RunAsync`, error observation | `ctx.SubscribeExternal(subscribe, callback, reportError)` | A source already adapted to Cordis may need no extra wrapper. The helper removes repeated ownership and stale-callback checks. |
| Start an application | Explicit `Context` + `Loader` + `MountAsync` | `ApplicationBoot.BootGenericAsync` | Keep explicit assembly when the application already owns these objects. `BootAsync` remains the DSH compatibility entry. |
| Read embedded patches | Open manifest stream, read text, parse entries | `PatchResources.Read(assembly, resourceName)` | `ReadText` keeps callers that need text simple; neither helper activates anything. |

Use a plain shared object when calls need no caller-specific state. Use `Service<TState>` and an explicit `CreateView` when operations create caller-owned resources or need the caller's Context. The [Probes contracts](../examples/Probes.Contracts/Probes.cs) show both forms; `System.Text.Json` supplies serialization metadata separately.

## Consumer plugins

Declare service names in `Inject`, then obtain the capability during `Apply`. The example's `ctx.Probes` property delegates to `Reflect.Read<IProbeRegistry>` and preserves injection inheritance, interception, realm lookup, and caller tracing. It does not add an injection declaration. `ctx.Get<T>(name)` remains the optional lookup route with its existing lookup rules; it is not a substitute for property-style dependency checking.

The generic read has the same cast behavior as the handwritten cast: incompatible objects fail, and a null reference can still be null despite nullable annotations. Read a view again on each activation. Retaining a view does not route it to a replacement provider and can retain a collectible plugin assembly.

An `EventKey<T>` describes exactly one payload slot. Keys with the same name share the raw listener table; raw publishers and typed listeners interoperate. There is no implicit tuple/DTO conversion for existing multi-argument events. Wrong raw argument counts or incompatible payload types fail explicitly. Nullable reference annotations cannot enforce non-null payloads at runtime.

`On` and `Once` preserve `EventOptions`, filtering, receiver, ordering, and effect ownership. Dispatch accepts `receiver` separately from the payload. Action observers return `Undefined.Value`. Object-result listeners preserve `null`, `false`, `Undefined.Value`, zero, and empty strings. Task overloads retain the existing raw dispatcher's result rules. `ParallelAsync` awaits tasks without returning their results; `SerialAsync` extracts the result of `Task<object?>`, but awaits other `Task<T>` values as observers and substitutes `Undefined.Value`. A method group returning `Task<int>`, `Task<string>`, or `Task<bool>` compiles when passed directly to typed `On` or `Once`; its result is discarded during serial dispatch, just as on the raw path.

| Listener shape, where `Answer` returns `Task<int>` | `SerialAsync` behavior |
|---|---|
| `ctx.On(key, Answer)` (or `Once`) | Awaits the task, substitutes `Undefined.Value`, then invokes the next listener. |
| `ctx.On(key, (evt, value) => (object?)Answer(evt, value))` | Casting the task object does not adapt its result; behavior is the same as above. |
| `ctx.On(key, async (evt, value) => (object?)await Answer(evt, value))` | Produces `Task<object?>`; the awaited integer is preserved and stops serial dispatch, including when it is zero. |

Use the same explicit `async (evt, value) => (object?)await Answer(evt, value)` adapter with `Once` and with `Task<string>` or `Task<bool>`. For raw listeners, return a `Task<object?>` from an equivalent async helper. After adaptation, `null`, `false`, and `Undefined.Value` let serial dispatch continue; zero, an empty string, and `true` stop it. The dispatcher does not reflect over arbitrary `Task.Result` properties. A null task reference remains the raw null result.

Synchronous `Emit`, `Bail`, and `Waterfall` do not await tasks. `Emit` invokes subsequent listeners immediately; `Bail` and a listener that returns without calling `next` in `Waterfall` return the original task object without wrapping it or extracting its result. `Waterfall` still requires explicit `next`; an observer does not continue automatically. Use awaited dispatch to observe asynchronous errors.

## Service providers and configuration

The example's `IProbeFormatter` is a plain shared object supplied with `ctx.Provide`. It needs no service base class, proxy, or state wrapper. `IProbeRegistry.Register` creates caller-owned resources, so its implementation uses `Service<TState>`: provider and views share `State`, each view carries its caller `Context`, and `CreateView` calls the view constructor rather than registering the provider again.

Automatic cleanup comes from `Context.Effect` inside `Register`, not from the interface return type. The returned disposer also permits early revocation. Disposing one consumer revokes its own contribution while another consumer and the provider remain usable. A shared ordinary object can instead take an explicit owner when that better expresses its API.

`ConfigBinding.FromJsonTypeInfo` returns a delegate for `Plugin<T>.Config`. Supply explicit `JsonTypeInfo<T>`, normally generated by `System.Text.Json`, and optional domain rules that return issue strings. Binding failures include a data path and a `binding` prefix; returned business-rule issues have a `validation` prefix. Exceptions thrown by business rules retain their original identity. Successful deserialization alone is not domain validation.

The supported input domain is data: strings, booleans, standard integers, decimal, finite floating-point values, string/object dictionaries, `IList` sequences, and `JsonElement`, with nested nulls and a depth limit of 64. `JsonElement` numbers must fit a finite double. Arbitrary objects, delegates, cycles, undefined nested values, and unevaluated expressions are rejected. Shared acyclic child data is allowed. Loader expression evaluation occurs before binding, and only an expression's supported data result can use this adapter. The adapter does not rewrite the raw entry or `Fiber.RawConfig`.

Missing root configuration (`Undefined.Value`) and explicit root null are rejected with different messages. A plugin wanting a default must explicitly wrap the binder or supply a direct `Config` delegate; the helper never silently substitutes `{}`. Metadata governs member defaults, required members, constructors, enum conversion, naming, and unknown fields. On `.NET 11`, the `System.Text.Json` source generator preserves CLR property initializers when JSON omits an `init`-only property (unlike `.NET 10` source-generated metadata, which overwrote absent `init`-only properties with CLR defaults; see `BCL-002` in [porting differences](porting-differences.md)). The example also demonstrates optional record constructor parameters for missing-field defaults. Missing fields, null, zero, false, and empty strings remain distinct inputs; domain rules decide which are allowed.

The returned binder retains its metadata and validator. For collectible plugins, keep that delegate with the plugin and release externally retained binders, converters, and errors. There is no global metadata cache. Direct `Plugin<T>.Config` remains appropriate for non-data configuration.

For a complete typed data object with live fields, prefer `ConfigObject<T>.Create(validator).Field(...).Build()` from Composition. It combines explicit keys, descriptions, and projections into the existing configuration contract; it does not infer POCO members or change validation/defaults. Supply `ConfigBinding.FromJsonTypeInfo` as that validator when generated metadata is suitable, and keep its naming/default rules aligned with the field declarations. Every ordinary and persisted field must be declared. See [configuration descriptions](configuration-description.md) and the [composed consumer example](../examples/Probes/ConfigurationScenario.cs). Special conversions and nested live paths continue to use `ConfigSchema<T>` directly.

## External callbacks and ownership

[`SubscribeExternal`](../src/Cordis.Services/ExternalCallbacks.cs) adapts a source that accepts `Action<T>` and returns `IDisposable`; call it inside a Cordis callback or `RunAsync`. It registers effect ownership before subscribing, so synchronous notification and reentrant disposal during subscription are covered. Each registration has its own validity flag. Teardown closes admission before unsubscribing, and execution checks the flag again after entering `RunAsync`. An old queued callback cannot become valid when the same Fiber activates again.

The callback returns `Task`; its eventual failure goes to the required `reportError` sink even after root shutdown. Cancellation is separate and reaches only the optional cancellation sink. Sinks can run on an external thread and must not throw. Already-started work may complete after unsubscription: this helper neither cancels nor drains it. A source that throws during subscription must release any registration it created. Keeping the supplied callback externally can retain plugin objects.

Execution-domain entry, stopping new calls, requesting cancellation, and draining in-flight work are separate responsibilities. An application registry with execution leases can coexist with Cordis services: Cordis controls visibility and activation; the lease registry controls admission and completion of already-started calls. Avoid maintaining duplicate contribution facts without an explicit owner and ordering rule. Domain transactions, remote permissions, UI scope, and lease/drain policy belong to the application SDK. Do not replace a lease borrow with a plain service lookup merely because both return the same interface.

## Scope-aware contribution registries

Use the registration Context for both visibility and cleanup. A registry can keep several tables in one layer:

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

Run registration in the owner's Cordis execution domain. The returned `EffectHandle` is also owned by `caller`; explicit disposal is optional and idempotent. Values remain borrowed. Use `Peek` for only one scope's own contributions, and `ChainLayers` for inherited overlays. Reads never create layers. Named and anonymous views remain live while their table generation is nonempty; a drained generation does not follow later registrations. A Remote method can use its current Peer Context without accepting an explicit identity argument.

## Start and configure an application

Use Composition for Loader and configuration, Extensions for `ProfileSession` and HMR, and Hosting only when integrating with Microsoft Generic Host. The application owns readiness policy and external resources.

### Host assembly, resources, and diagnosis

`BootGenericAsync` prepares a context, mounts configuration, waits for current work, audits failures, and cleans up failed startup. It supplies no DSH home service or default required set. Pending dependencies are legal unless the application explicitly marks the present entry as required. Required names do not install absent modules, demand absent entries, or wait indefinitely for future providers. Application readiness remains explicit.

`BootAsync` retains its signature, `DshRequiredEntries` defaults, and `dshHomePath` service. Both entries share the same mechanism. The caller owns the returned context and retains ownership of the resolver. See [Cordis.NET.Hosting](../src/Cordis.Hosting/README.md) for Generic Host integration; borrowed container services are disposed by their original container.

Use an explicit assembly and manifest resource name with `PatchResources.Read`; fix that name with `EmbeddedResource LogicalName` in the project. It opens the deployed assembly resource on every call, closes the stream, and parses through `ConfigurationFile`. It never searches a source checkout, package cache, or assembly inventory, and caches neither assemblies nor parsed rows. Missing resources identify the assembly/name; malformed resources preserve the parser exception. Pass rows to `EntryPatches.Apply`, boot, or reconciliation. Resource reading performs no module-name rebasing or implicit activation; patch application retains the replacement/merge rules.

`AuditAsync` reports module-resolution failures, missing dependencies, and activation errors. `Fiber.FailurePhase` distinguishes configuration from `Apply` by the operation that actually failed, rather than guessing from exception type. Disabled-expression diagnostics retain their own phase. Original exceptions remain available for short-lived debugging. Convert each `EntryDiagnostic` with `ToSnapshot()` before retaining a report long term: the snapshot contains names, state, copied dependency names, and error text. Do not retain the original `StartupException`, log argument objects, or other plugin references merely because a snapshot also exists. Callback errors use the callback sink; CLR unload status uses `ClrUnloadObservation`.

### Application configuration and Settings document handoff

For the complete managed plugin lifecycle, start with [ManagedPlugin](../examples/ManagedPlugin/README.md), then follow [ManagedApplication](../examples/ManagedApplication/README.md) to build a local feed, install the plugin, edit its configuration, and remove it. The [CLI guide](../tools/Cordis.Cli/README.md) exercises the same host operations.

Use `session.ConfigurationOperations` to edit configuration. Read a fresh revision, then submit ordered SET/unset paths through `MutateConfigurationAsync`. The library validates the complete final candidate and saves once; object unset restores inheritance, while array unset removes an element. Ordinary fields keep normal restart behavior; `liveOnly` additionally requires a captured live boundary and compatible ordinary effective values. Handle `Saved`, `Applied`, and recovery diagnostics separately.

Declare UI/form metadata with `descriptor.WithMetadata(new ConfigurationMetadata { ... })`. Renderer roles, localized descriptions, badges, hidden/disabled/collapse flags, links/comments, extra plain data, and explicit min/max/step/pattern/loose hints travel through immutable Core annotations. They describe the validator without adding validation behavior. Nested fixed live paths use `ConfigSchema<T>.WithVolatile(path, projection)`; Settings omits ordinary siblings and redacts secret values into presence-only sidecars. Host-hidden paths cannot be replaced indirectly; secrets remain writable, and whole replacement may reset omitted secrets. See [configuration descriptions](configuration-description.md) and [Settings](settings.md).

`ToSchemastery` produces the browser form's uid/refs envelope, while `ToJsonSchema` produces a JSON Schema 2020-12 declaration with explicit runtime limitations. For discovery before activation, `ConfigurationSchemaDiscovery.DiscoverAsync` and `DiscoverDocumentAsync` use an explicit resolver and read native group/include sources without starting a Context or writing fallback include files. Import and capture are trusted code; validators, `Apply`, raw expressions, and lazy builders remain unexecuted.

To expose the Settings document handoff action, mount `SettingsForms` over `session.ConfigurationOperations` and `SettingsController` over the same Context. The default controller opens the provider's document on the host desktop; an embedded host can pass its own `Func<string, CancellationToken, Task>` as the controller's second constructor argument. That function receives the actual provider path, not redacted form data.

The generated .NET call is `await settingsClient.OpenSettingsDocumentAsync(cancellationToken: token)`. The standard TypeScript call is:

```ts
const result = await settings['settings/openSettingsDocument']({})
```

Both return the ordinary `RemoteResult` with `{ opened: true }` on accepted handoff. Check `hasDocument` when presenting the action, and handle failure like other Settings operations. Document opening does not bypass Gateway authorization or grant permission to edit arbitrary paths.

### Profile admission, apply leases, and metadata writes

`await session.RefreshAsync()` returns `ProfileReloadResult`. Inspect `RequiresRestart`, then `RestartReason` or the first pending module's `Reason`; inactive-entry diagnostics are in `Warnings`. Manual refresh works with automatic watching disabled and shares the session queue with package operations; development Hosts can also opt into watching authorized linked CLR build completion pointers through `ProfileLaunch.GetLocalBuildPointersAsync` when `enableHmr: true` (see [Adopt a completed build in a running profile](clr-artifacts.md#adopt-a-completed-build-in-a-running-profile)). Toolchain wrappers must forward `GetLoadedModulesAsync` and retained-directory inspection so removal can detect Fibers outside its own rows.

For package and bundle-selection policy, set `session.ConfigurationOperations.AdmitProfileAsync`. The callback receives `ProfileCandidate.ManifestJson` (the exact proposed saved text), `ConfigurationJson` (the effective raw root rows, without evaluating expressions), and a detached `Composition` view with source layers and skipped selections. During installation, `Package` also exposes the prepared directory and planned publication destination so policy can inspect artifacts before `Publish`. It is null for other operations. Throw to refuse. Validate this library candidate rather than re-reading the profile in `IProfilePackageToolchain.PublishAsync`. Do not re-enter configuration operations from admission. Keep product-owned policy inputs stable until the operation settles; `ProfileSession` supplies candidate-aware application automatically.

To stage external resources for a running Host, set `launch = launch with { PrepareApplyAsync = PrepareAsync }` before `ProfileSession.StartAsync`. Implement `Task<IProfileApplyLease> PrepareAsync(ProfileApplyRequest request)`. Inspect the captured root for `Configuration`, or the changed file paths for `Modules`. Prepare the next resources while holding the application's lease, publish them from `CommittedAsync`, and release them from `DisposeAsync`. For `Restart`, the session releases the lease when the restart callback returns. Observe publication errors through the session's diagnostic callback. Use `applicationReady` when automatic watchers must wait for application startup. Callbacks run inside the session queue and must not re-enter it.

When customizing reconciliation with admission enabled, assign `ReconcileCandidateAsync` after your custom `ReconcileAsync`. Replacing only `ReconcileAsync` does not make it participate in admission. Dependency-removal admission runs before the toolchain releases its runtime mapping; refusal may leave the separately approved deselection saved.

Read metadata drafts with `ReadProfileAsync`, retain the returned `Revision`, and submit the edited JSON with `SaveProfileMetadataAsync(text, revision)`. A save waits behind installation and refuses a stale revision with `profile-conflict`; preserve the user's draft and let the product decide the next request. Dependencies and `dsh` remain owned by the package, selection, and compatibility operations.

Toolchains that relocate preparation output set `PreparedPackage.PublicationDirectory` before returning from `Prepare` (`null` declares that the directory stays in place). Wrappers must preserve this value. `Publish` may move the same relative file contents to that directory and add exactly that package's mapping; an unrelated source or mapping change is a conflict. Retain `PackageChange`'s separate installed/selected/application/residual fields, especially if publication completed before rejection. The profile lock coordinates cooperating writers, not arbitrary editor saves.

### Runtime deployment paths

| Path | Code and configuration | Boundary |
|---|---|---|
| Static registration, ordinary JIT | Shared contracts and explicitly registered modules; patch/profile changes remain dynamic | New implementation code requires changing the deployed application. |
| Static registration, Native AOT | The same applicable provider and host source, with explicit serialization metadata | New managed DLL code requires republishing; there is no runtime assembly scanning or Emit requirement. |
| CLR DLL loading | Explicit `ClrModuleDefinition` and shared contract assemblies; independent V1/V2 implementations | Ordinary runtime only; host references contracts, not the unloadable implementation. See [CLR artifacts](clr-artifacts.md). |

`!!js` configuration expressions require the optional `Cordis.NET.JavaScript` package (ordinary runtime only, trusted configuration only; see [Cordis.NET.JavaScript](../src/Cordis.JavaScript/README.md)).

## Next steps

- Expose services over HTTP and WebSocket: [Remote authoring](remote-authoring.md)
- Generate provider-independent DTOs and clients: [Typert models and independent clients](typert-models.md)
- Install, replace, and retire dynamic CLR plugins: [CLR artifacts](clr-artifacts.md)
- Build browser modules: [browser author tools](../clients/tools/README.md) and [browser runtime](../clients/modules/README.md)

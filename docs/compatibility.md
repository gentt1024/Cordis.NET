# Compatibility and platform adaptations

English | [中文](compatibility.zh.md)

Cordis.NET targets the pinned DeepSeek Harness vendored Cordis behavior in [upstream.lock.json](../upstream.lock.json) (currently DSH `0.2.2-rc.5` / `9c2670d3bce5275e0d1610272958121af87787bb`, Cordis `4.1.0`). Compatibility is assessed per observable contract, not by package name or test count alone.

This document records **current** behavior contracts, author migrations, and retained .NET platform adaptations. Historical slice diaries (`2026-10` through `2026-11`) are preserved in [archive/2026-10-compatibility-log.md](archive/2026-10-compatibility-log.md).

## Unreleased package migration

Rebuild Hosts, authors and plugins against one batch. The previous `Composition` and
`Extensions` packages have no compatibility shells. Select the packages that own the features
your code uses (all package names below have the `Cordis.NET.` prefix).

| Consumer | Direct package or source change |
| --- | --- |
| Core plugin, Timer/Console, typed configuration or scope | Core (`Cordis`), Services (`Cordis.Services`), Configuration (`Cordis.Configuration`), Scope (`Cordis.Scoping`) as required. |
| Static Loader or Profile application | Loader (`Cordis.Loading`); Profiles (`Cordis.Application`) adds YAML, Include, boot, settings and development sessions. Bare Loader users of `cordis:include` call `Include.Register(loader)` before mounting. |
| CLR plugin or fixed Host | Plugins implement `Cordis.Clr.IClrPluginModule` from Clr.Abstractions. A Host that loads prepared bundles references Clr. A Host that builds source or obtains NuGet packages adds Clr.Toolchain. |
| Remote plugin and dynamic Host | Replace `IClrTypertModule` with `ITypertArtifactProvider` from Remote.Abstractions. The Host adds Remote.Loader and explicitly shares `CordisRemote.SharedContracts` with its CLR resolver. |
| Model and Complete authors | Reference Typert.Build for extraction/generation and Clr.Build for Complete in the author project, each with `PrivateAssets="all"`. A saved external declaration model is selected via the corresponding explicit reference model input. |
| HTTP or management Host | AspNetCore serves static Remote calls and connections. Management supplies Profile management services, ClientModules owns the client graph, and AspNetCore.Management mounts them. Install the matching CLI as one tool. |

The `Cordis.Clr` namespace remains available across the relevant assemblies. Existing binaries still reference types in
their previous assemblies even where the namespace is unchanged.
Rebuild and requalify shared contracts and package locks. Products that approve file digests
must qualify the new bytes before admitting them.

## Current baseline and author migration

The formal behavior baseline remains DSH `0.2.2-rc.5` (`9c2670d`) with Cordis `4.1.0`.

### Upgrading from published `0.2.2-alpha.1` to `0.2.2-alpha.2`

- **Target framework (breaking):** All `Cordis.NET.*` packages and `Cordis.NET.Tool` now target `net11.0` exclusively (SDK `11.0.100`, C# 14, no `net10.0` multi-targeting). Retarget consumer Host and plugin projects to `<TargetFramework>net11.0</TargetFramework>` and install a `.NET 11` runtime (`net10.0` projects fail restore with `NU1202`).
- **Failed Fiber recovery (breaking):** Once a Fiber retains a configuration or `Apply` error, service notifications, provider replacements, and `RestartAsync()` leave it failed and rethrow the original exception. Replace implicit retry assumptions with explicit `UpdateAsync(rawConfig)` (pass `noSave: true` to retry its existing raw configuration in memory). See [Core service binding lifetime](#core-service-binding-lifetime).
- **`.NET 11` `System.Text.Json` `init`-only initializers:** `.NET 11` source-generated metadata preserves CLR property initializers when JSON omits an `init`-only property (`BCL-002`). Review configuration bindings or tests that previously relied on `.NET 10` overwriting omitted `init`-only properties with CLR defaults. Typert wire defaults still apply to missing inputs only, and output decoding follows the serializer.
- **Opt-in local CLR build watching (new):** Development Hosts may opt into automatic profile reconciliation after ordinary `dotnet build` runs by setting `ProfileLaunch.GetLocalBuildPointersAsync = toolchain.GetLocalBuildPointersAsync` alongside `PreparePackageRoutesAsync`, `LocalSourcePolicy`, and `enableHmr: true`. Off by default; explicit `RefreshAsync()` remains unchanged. See [Adopt a completed build in a running profile](clr-artifacts.md#adopt-a-completed-build-in-a-running-profile).

### Upgrading from published `0.2.1-alpha.4` (DSH `0.2.1-rc.2`)

In addition to the `0.2.2-alpha.2` changes above, consumers upgrading directly from `0.2.1-alpha.4` must apply the `0.2.2-alpha.1` baseline migrations:

- **Gateway calls:** Direct `TypertGateway.InvokeAsync` / `StreamAsync` callers must supply an explicit admitted `TypertPeer`, and `TypertHostConnection` requires explicit `TypertPeerOptions`.
- **Log levels:** `Error = 0`, `Warn = 1`, `Info = 2`, `Debug = 3`. Custom log exporters should move explicit defaults into `Levels["default"]`; named level entries take precedence. In persisted records, migrate old `Info` (`1`) to `2` and old `Warn` (`2`) to `1`; migrate numeric filter thresholds according to the message set you want to see (old `1` had no exact cutoff in the new order; old `2` and new `2` both include Error, Warn, and Info).
- **Timer iterators:** Await each `MoveNextAsync` before issuing another read on the shared `Current`.

See [porting differences](porting-differences.md), [Cordis.NET.Core](../src/Cordis.Core/README.md), and [Cordis.NET.Profiles](../src/Cordis.Profiles/README.md).

## Remote calls and admission

Direct callers supply an explicit `TypertPeer`. An ASP.NET route can bind one admitted `TypertHostConnection` or ask the Host to admit each HTTP request or socket handshake through a callback. Closing a socket releases its borrow without disposing the Host's Peer. Resource and method authorization run at invocation time. Withdrawing a declaration or replacing the selected provider during preparation prevents dispatch; once business execution begins, results, exceptions, and streams belong to that invocation. Dispatchable methods remain restricted to strict generated declarations. See [Remote authoring](remote-authoring.md).

When the access service is withdrawn, an admitted follow iterator ends cleanly. If an initial snapshot was already received, the access client treats that close as a reconnectable disconnect and retains its last published snapshot. Reopening a withdrawn definition is rejected, and the client clears non-owner permissions. The Host authorizes every new call independently.

A resource kind can register a field or a synchronous resolver. The resolver receives decoded named arguments in declared parameter order and returns `null` when the call touches no resource of that kind. Invalid IDs or resolver exceptions refuse access. Native in-process results retain business exceptions for caller inspection; HTTP and WebSocket transmit only code, message, and JSON details. Strict unary clients invoke their generated non-void result decoder after transport reconstruction. [Locked Gateway](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/api/gateway/src/index.ts) · [Locked Typert](https://github.com/deepseek-ai/deepseek-harness/tree/9c2670d3bce5275e0d1610272958121af87787bb/packages/typert)

An older implementation can re-register itself during cleanup. Before retirement finishes, profile and source HMR recheck the actual current registration in the Registry: if a newly registered old implementation appears, profile refresh keeps the old route and requires a restart, while source HMR returns a retirement failure.

## Client module sources and publication

Loader identifies sources by entry specifier and the owning tree's base URI. Enabled entries with a Fiber (including a Pending Fiber) contribute client modules; withdrawing the final source withdraws its row. Hosts that select an explicit roster can continue calling `ClientModuleCatalog.CaptureAsync`. Loader reconciliation rereads package metadata; producer calls to `RebuiltAsync` refresh selected artifacts, preserving the existing publication when sources, declarations, and bytes are unchanged.

Precompiled packages can serve authorized images through the `./assets/*` export using immutable content-revisioned URLs (`CordisManagement.MapClientModuleAssets`). When graph ordering fails temporarily, the last captured scripts can continue serving while live asset reads reflect the current selection. Inline image authoring via `clients/tools` remains supported. Support is bounded to declared client modules and exported assets; full product shells, Workers, and general static directory hosting are out of scope.

## Configuration updates and composition writes

Fiber updates, Loader commits, and Include journals follow locked DSH `9c2670d`. Fiber resolves candidates independently, save notifications carry original input, and only updates belonging to the current activation can commit. Data plugins can obtain volatile references directly from declarations (`ConfigSchema.Data`); typed CLR plugins keep explicit projections (`ConfigObject<T>` / `ConfigSchema<T>`). Settings reads current values from active configuration and validates interpolated inherited options against declarations without refreshing the live graph; entries removed from source files still display active values with empty inherited options. Edits reconcile, check revisions, and validate complete candidates inside the existing queue. See [configuration descriptions](configuration-description.md).

Explicit Entry edits report source group, target group, and changed options. Include journals pending edits per entry and field: the patch inserting a subtree saves its entries, the last patch overriding a field saves that field, and remaining fields return to the owning file. External edits win on conflicting fields, and write failures retain unsaved changes for retry. Cross-tree moves check ID collisions first. Loader returns to the owning Context after scope updates before registering imported plugins (including on module-cache hits).

File writes use temporary-file replacement; retries re-read files, leaving a cross-process race window between check and rename. In-memory root trees have no writable parent file. Local realm moves preserve actual service registration sites and withdraw along them. [Fiber](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) · [EntryTree](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/loader/src/config/tree.ts) · [Journal](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/include/src/journal.ts)

## Core service binding lifetime

Service notifications follow locked DSH `9c2670d` name-scoped predicate checks and `Active` publication boundaries. Re-registering a service name by the same provider creates a new binding; old activations clean up even while still loading before using the new binding, and provider resources stay available until dependents holding that binding finish cleanup. Explicit service withdrawal by an active Fiber can complete synchronously when no dependents remain. A Fiber exiting gives children a pass to clean up inherited services. Superseded startup failures still report diagnostics while the replacement target starts. Once a Fiber retains a configuration or Apply error, service notifications and provider replacement leave it failed. Both `RestartAsync()` and `WaitAsync()` rethrow the original exception. To retry the same registration intentionally, call `UpdateAsync(rawConfig)`; pass `noSave: true` for an in-memory retry of its existing raw configuration. Disposal can finish successfully while a later wait still observes the failure. Cleanup is cooperative with no fixed deadline. [Fiber](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/fiber.ts) · [Reflect](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/vendor/cordis/src/reflect.ts)

Registry deletion removes runtime identity before notifying Fibers and starting sibling cleanup; listeners may re-register the same plugin during teardown and old Fibers detach only from their original registration. Loader preserves saved entry selections after Registry withdrawal. Entry removal detaches from the tree and emits `loader/partial-dispose` with trailing `false` while async cleanup may still run; explicit removal waits for cleanup. During file refresh, unrelated siblings can start while removed siblings clean up, and refresh waits for both. Moving an entry across groups inherits the new parent's Fiber. Event observers recognize `parallel` dispatch and one-shot `waterfall` delegation for string event names; JavaScript `Symbol` events have no CLR mapping.

## Platform-specific profile bundles

DSH packages can restrict Hosts with `dsh.bundle.platforms` in `package.json`. Profile checks declarations before reading patches, placing incompatible saved bundles in `Profile.SkippedBundles`. Ordinary bundles can still be deselected while management-providing bundles stay protected. Windows matches `win32`; WSL matches both `linux` and `wsl`. Independent installers can call `PackageManifest.AssertBundlePlatform()`. The built-in NuGet adapter projects `cordis.plugin.json` into a patch manifest and defines no bundle-platform field of its own.

## Development SDK and Host runtime

Current source (`0.2.2-alpha.2`) builds with pinned SDK `11.0.100` (C# 14, `AnalysisLevel` 10, explicit `Microsoft.Extensions.DependencyInjection` `10.0.0`) and delivers single-target `lib/net11.0` libraries and the `tools/net11.0/any` CLI with no `net10.0` multi-targeting. C# 15 adoption remains a separate future decision.

- **`.NET 11` runtime baseline & reclamation boundaries:** `.NET 11` fixes the `.NET 10` `TypeDescriptor` static-cache root retention bug for collectible types ([dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656), fixed via [dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)). Even on `.NET 11`, retained managed references (delegates, `Type` references, active tasks, event subscriptions) can still prevent `AssemblyLoadContext` GC collection, and OS file handles can separately prevent physical deletion of shadow or retained files after collection (see [Choose a Host runtime](clr-artifacts.md#choose-a-host-runtime)).
- **`.NET 11` serialization & MSBuild behavior:** `System.Text.Json` source generation preserves CLR initializers for omitted `init`-only properties (`BCL-002`). Bounded online local-project MSBuild property queries disable persistent build servers (`BUILD-001`) so their owned process group drains cleanly while ordinary author builds keep SDK defaults. Typert and desktop Visual Studio MSBuild load the selected SDK's Roslyn assemblies (`SDK-001`).
- **Historical `0.2.2-alpha.1` (`.NET 10`) release:** Published `0.2.2-alpha.1` built with SDK `10.0.114` and shipped `lib/net10.0` packages consumable by both `.NET 10` and `.NET 11` Hosts (subject to `.NET 10`'s `TypeDescriptor` limitation). Consumers remaining on `0.2.2-alpha.1` should consult [v0.2.2-alpha.1 documentation](https://github.com/gentt1024/Cordis.NET/blob/v0.2.2-alpha.1/docs/compatibility.md) and the historical roll-forward guidance in [Choose a Host runtime](clr-artifacts.md#choose-a-host-runtime).

## HMR configuration watches, local CLR sources, and offline profile packages

- **Shutdown watches:** When the HMR coordinator closes, queued refreshes that have not started are skipped without diagnostics; already-started refreshes report their original exception (including `ObjectDisposedException`). External disposal waits for active work and rejects subsequent explicit transactions.
- **Online local CLR sources:** Because MSBuild project evaluation runs under the Host account, Cordis.NET exposes local source inspection and registration as separate opt-in operations governed by `LocalSourcePolicy` and `LocalSourceSubject`. Saved links record the exact entry project and configuration and re-check current policy on reopen/refresh. See [CLR artifacts](clr-artifacts.md#register-a-local-source-through-a-running-host).
- **Watching a local build (opt-in, default off):** A development Host can set `ProfileLaunch.GetLocalBuildPointersAsync` to `toolchain.GetLocalBuildPointersAsync` alongside `PreparePackageRoutesAsync` and `LocalSourcePolicy` and enable configuration HMR (`enableHmr: true`). Each selected, authorized link watches only its own `current` completion pointer (using a single source-root watch handle on Windows so `obj` directory renames remain allowed, and exact/parent watches on Unix). File events only hint the existing serialized profile queue to re-verify selection, policy, path, and complete content identity before retiring live instances; each plugin publishes independently with no cross-project atomic guarantee. A lost notification, replaced source root, or policy change can be recovered with `RefreshAsync()`.
- **Offline profile packages:** NuGet resolves each installed root independently (versionless `add` pins latest stable; explicit ranges keep standard locks and record the selected graph in `dsh.profile.restore`). Offline edits report disk state only; running sessions decide activation or restart. For an unchanged local project and configuration, coordinated profile refresh can adopt a new completed output; installed package moves or logical source changes require restart. Package build execution requires explicit approval. **Unreleased:** `RestoreProfilePackageFromLockAsync` / `install ID --lock-file` materializes a declared NuGet root on a fresh machine from the owner's unmodified `packages.lock.json` via native `--locked-mode` without modifying the profile; `RestoreProfileNuGetPackagesAsync` / `install ID` / `install --packages-only` restores declared NuGet roots in one commit without evaluating local `.csproj` sources; relative local-source inputs persist portable `link:` declarations anchored to the declaring profile directory (with paired relative `project` paths inside the source root and fresh authorization required after relocation, tracked as a maintainer-approved intentional extension beyond pinned DSH `0.2.2-rc.5` under [`MGMT-002`](porting-differences.md#maintainer-approved-intentional-extensions-beyond-u1)).
- **Apply leases:** When a host supplies `PrepareApplyAsync`, HMR notifies each reloaded module even if a later module in the batch fails; `CommittedAsync` runs only after the whole batch succeeds, and `DisposeAsync` runs on both outcomes.

## Browser SDK dependency boundary

The browser SDK connects the DSH plugin graph to a .NET Host, supplying generated protocol clients, management subscriptions, lifecycle wiring, and declaration inspection. Applications own their shell modules, renderer, authentication, and UI. Ordinary CLR plugins do not require Node.

The current browser SDK pins DSH `0.2.2-rc.5` client packages (`@deepseek-ai/cordis` `4.1.0`, `@deepseek-ai/cordis-plugin-loader` `1.1.0`, `@deepseek-ai/cosmokit` `1.9.0`, and `zod` `4.6.6` via Connection `0.2.2-rc.5`, reporting zero audit findings in the client install tree). Two bounded adaptations are retained in `clients/modules/vendor/provenance.json`: explicit earlier-target recovery after failed activation, and deciding release admission before synchronous reentrant notifications.

Declaration-only inspection (`inspectClientModule`) executes only trusted factory registration and `Config` reads without mounting a Context, supporting Standard JSON Schema input converters and optional native DSH Schemastery projection. See [browser client modules](../clients/modules/README.md#inspect-a-plugin-declaration).

## Profile configuration schema

Entry and root patch JSON Schema document export (`ConfigurationSchemaDiscovery.DiscoverDocumentAsync`) follows `packages/boot/app-boot/src/config-schema` in the locked DSH baseline. Entry names select captured input declarations; root patch IDs point to the last indexed matching ID, while includes maintain separate target indices. Diagnostics locate positions in the composed tree. Optionality comes from declared `Optional`/`Default`; explicit `null` follows value schema; static projection reports missing or approximated constraints while custom validators and expressions run at apply time. See [configuration descriptions](configuration-description.md).

## Remote static data input defaults

Generated Host bindings and independent .NET callers share statically proved DTO member initializer facts through `TypertInputDefault` and `CreateDeclared`, filling only absent non-required input fields before schema validation and STJ deserialization (never filling output). Cross-assembly Host bindings consume owner declaration models via Roslyn `AdditionalFiles` (`.cordis.model.json`) without loading referenced DLLs to execute initializers. The nullability/default graph bounds expanding generic recursion at 256 active uses of one generic declaration along a single traversal path. See [Typert models](typert-models.md#static-data-defaults-on-remote-input) and [backend support](development.md#generation-backend-support).

## Upstream fidelity requirement

Cordis.NET is a faithful, idiomatic .NET port of the locked DSH baseline in `upstream.lock.json` and the agreed generic application infrastructure. Its own experimental designs do not create a separate framework specification. Evaluate changes against the pinned DSH revision, its production callers, and observable timing, ownership, lifecycle, failure, and recovery boundaries. Classify every material difference in the [porting difference register](porting-differences.md) and follow the [porting guide](porting.md).

A genuine fidelity bug must be fixed and affected consumers migrated directly (documenting migration for consumers and persisted data); passing old wrapper tests alone cannot justify preserving an incorrect port.

## Status vocabulary

- **Implemented:** the .NET behavior exists.
- **Executed:** a named .NET test, upstream source test, or paired scenario ran.
- **Assertion reviewed:** the upstream setup, helpers, and assertions were individually matched or given an explicit adaptation.
- **Not supported:** the behavior is outside the product or platform boundary.

## Deployment boundaries

| Path | Supported behavior | Boundary |
|---|---|---|
| Static Core, Loader and Profile composition | JIT and Native AOT; static module registration, lifecycle, configuration, profiles, and selected extensions | New plugin code requires republishing the application. |
| CLR adapter | Runtime loading, replacement, rollback, and cooperative unload of managed assemblies | Ordinary runtime only; retained CLR references or OS handles can delay collection and file deletion. |
| JavaScript adapter | Actual `!!js` evaluation and a controlled context bridge through Jint | Trusted configuration only; no Node module environment, sandbox, or Native AOT support. |

Key retained platform boundaries:

- **No arbitrary server-side TypeScript plugins:** JavaScript prototypes, thrown primitives, cyclic object graphs, and Node resolution are not general .NET platform promises.
- **CLR replacement safety:** Unlike upstream HMR's warn-and-continue path, replacement refuses candidate activation after any old-generation cleanup failure (`PluginReplacementFailure`). Applications own compatibility admission, closing business admission before retirement, draining in-flight work, and fencing retained callbacks.
- **Unload & file retention:** `ClrUnloadObservation` separates unload request, GC collection, and directory retention. Production never forces GC. Logical package removal retains bytes on disk until explicit offline deletion (`DotnetPluginToolchain.DeleteRetainedArtifactAsync` / `cordis delete-retained`). Native libraries retain CLR/OS process semantics rather than per-ALC static isolation.
- **NuGet preparation & process ownership:** Build approval covers the entire MSBuild invocation (not per-dependency hash approval or a sandbox). Windows uses Job objects (Windows 10 / Server 2016+); Linux and macOS use process groups with explicit recovery records if termination is incomplete.
- **File watching & coordinated writes:** `FileSystemWatcher` maps existing parents non-recursively and falls back to recursive watching only when ancestors do not yet exist; buffer overflows queue a serialized refresh. Profile locks coordinate cooperating writers (`ProfileSession`, CLI, `PluginConfigurationOperations`) but do not provide an atomic compare-and-swap guarantee against arbitrary external editors.
- **Management authorization & addressing:** Management routes authorize the exact parsed target resource (`id`, `name`, `request.name`, `requestId`, canonical `packageVersion`, `entryId`), require `If-Cordis-Generation` on mutations, and include bound Include base-file groups when addressing patch IDs. See [management contracts](management.md).
- **Host & browser bootstrap:** `staticModules` and optional `loadBundle` expose shell-owned objects without adding an npm resolver; browser startup runs the activation audit and preserves plugins/drafts across transient disconnects without replaying uncertain writes.

## Evidence and historical logs

- **Current verification status and checks:** [validation.md](validation.md)
- **Machine-readable maps:** `docs/upstream-tests.json` (immutable historical candidate inventory), `docs/test-map.json` (dispositions), and `docs/scenario-map.json` (differential scenarios).
- **Historical slice & pre-promotion compatibility logs (`2026-10`–`2026-11`):** [archive/2026-10-compatibility-log.md](archive/2026-10-compatibility-log.md)

### NuGet sources and credentials

**Unreleased.** The CLI uses the calling user’s standard NuGet settings (`--source` accepts enabled source names or endpoints). A Host may opt into trusted settings via `DotnetPluginToolchain.UseNuGetSettings(ISettings, string)` for its approved endpoints; existing anonymous Host entry points remain unchanged. An endpoint with multiple configured names is rejected before choosing credentials, network feeds require HTTPS, and NuGet applies `packageSourceMapping` across the full configuration before Host admission. Restore and `publish --no-restore` run in separate processes so acquisition-only credential variables are not forwarded to package build targets; required signature policy fails closed if in-process verification is disabled. Interactive credential providers, client certificates, and full signature trust-chain verification remain unqualified. See [package acquisition](clr-artifacts.md#standard-package-workflow).

# Changelog

## [0.2.2-alpha.3]

- The browser SDK and author tool can be distributed through a standard npm registry. GitHub Releases provides the official archives and checksums.

- Choose runtime capabilities by package. CLR authors reference Cordis.NET.Clr.Abstractions and opt into Cordis.NET.Clr.Build for Complete. A prepared Host references Cordis.NET.Clr. Package management and SDK preparation require Cordis.NET.Clr.Toolchain. Rebuild Hosts and plugins with the matching batch. See the [package migration guide](docs/compatibility.md).

- Restore one declared NuGet root with `install ID`, or all NuGet roots together with `install --packages-only`, without evaluating local projects.

- Relative local links and managed entry projects can move with their declaring profile. Absolute links keep their original location.

- An offline profile can prepare a declared NuGet root on a new machine with `install ID --lock-file PATH`. NuGet restores the original lock under the consumer's source and build policies.

- CLR Hosts can opt into trusted native NuGet settings for approved feeds. Hosts can pass the original discovery directory along with the settings. The offline CLI preserves the calling user’s discovery directory for SDK restore. Exact package preparation verifies the restored root before executing approved targets.

## [0.2.2-alpha.2]

Prepared from frozen `main` (`0c36dca`) against the same locked DSH `0.2.2-rc.5` / Cordis `4.1.0` behavior baseline. Public package availability, exact artifact checksums, and tag-bound physical Mac evidence are established on the matching GitHub release once `v0.2.2-alpha.2` completes formal release validation and approval.

- **Breaking (Platform / Target Framework):** Migrated all public `Cordis.NET.*` packages (`lib/net11.0`), the `Cordis.NET.Tool` CLI (`tools/net11.0/any`), the Typert compiler, examples, and tests to single-target `.NET 11` (`net11.0`, with no `net10.0` multi-targeting). Repository builds pin SDK `11.0.100`, C# 14, `AnalysisLevel` 10, and explicit `Microsoft.Extensions.DependencyInjection` `10.0.0`. Consumers upgrading from published `0.2.2-alpha.1` (`net10.0`) must retarget projects to `net11.0` (`net10.0` callers fail restore with `NU1202`). `.NET 11` resolves `TypeDescriptor` static-cache root retention for collectible assemblies (`dotnet/runtime#114619`); surviving managed references and OS file handles remain separate unload/deletion boundaries.
- **Breaking (`Cordis.NET.Core`):** Aligned failed Fiber recovery with locked DSH `9c2670d`. Once a Fiber retains a configuration or `Apply` error, service notifications, provider replacements, and `RestartAsync()` leave it failed and rethrow the original exception. Retry intentionally with `UpdateAsync(rawConfig)` (pass `noSave: true` for an in-memory retry of its existing raw configuration). Disposal can finish while a later `WaitAsync()` still observes the failure. See [lifecycle migration notes](docs/compatibility.md#core-service-binding-lifetime).
- **Behavior change (`.NET 11` `System.Text.Json`):** Source-generated serialization metadata now preserves CLR property initializers when JSON omits an `init`-only property (`BCL-002`). Typert static wire defaults continue to apply to missing inputs only; output decoding follows the serializer.
- **New (Development Host, opt-in):** Added `ProfileLaunch.GetLocalBuildPointersAsync` and `DotnetPluginToolchain.GetLocalBuildPointersAsync` so a development Host using `PreparePackageRoutesAsync`, `LocalSourcePolicy`, and `enableHmr: true` can observe each selected, authorized local link's exact `current` completion pointer and request normal profile reconciliation after ordinary `dotnet build` runs. Off by default; explicit `RefreshAsync()` remains supported (and rechecks selection / rearms watches on lost notifications or policy changes). Windows uses a single source-root watch handle so `obj` directory renames remain allowed; Unix uses exact/parent watches.
- **Toolchain & MSBuild (`BUILD-001`):** Disabled persistent MSBuild build servers only on bounded online local-project property queries so owned process groups can drain cleanly; ordinary author builds retain SDK defaults. Typert and desktop Visual Studio MSBuild continue to load the selected SDK's Roslyn assemblies.
- **Verification & documentation:** Adopted long-term physical macOS acceptance on case-sensitive APFS (consuming the exact same Linux batch with JIT and real Chrome, required before `nuget-production` approval) while running Windows x64 and Linux x64 in GitHub Actions. Converged English and Chinese consumer guides, package READMEs, upgrade notes, and verification docs to `.NET 11` / `0.2.2-alpha.2`.

## [0.2.2-alpha.1]

- Promoted the locked upstream behavior baseline in `upstream.lock.json` to DeepSeek Harness `0.2.2-rc.5` (`9c2670d3bce5275e0d1610272958121af87787bb`) with vendored Cordis `4.1.0`, Loader `1.1.0`, and Cosmokit `1.9.0`.
- **Breaking (`Cordis.NET.Core`):** Restored upstream `LogLevel` severity ranks (`Error = 0`, `Warn = 1`, `Info = 2`, `Debug = 3`) and threshold precedence (`Levels[name]` → `Levels["default"]` → logger intercept → `Info`). Rebuild consumers that rely on enum numeric values or `DelegateLogExporter` default thresholds, migrate persisted records (old `Info` 1 → 2, old `Warn` 2 → 1), and move custom exporter default thresholds into `Levels["default"]`. Buffer appends now trim to `BufferSize`.
- **Breaking (`Cordis.NET.Composition` / `Cordis.NET.AspNetCore`):** Restored explicit `TypertPeer` on direct `TypertGateway.InvokeAsync` / `StreamAsync` calls and required explicit `TypertPeerOptions` on `TypertHostConnection`. Added per-request HTTP/WebSocket admission callbacks to `MapCordisRemote`.
- Restored Core service-binding lifetime, name-scoped refresh predicates, Active publication boundaries, Registry removal identity ordering, Loader sibling activation and partial-dispose timing, Fiber direct/pending update & activation-owned hook lifetimes, Include Journal per-field merge/retry, and shared `Scope` plugin identity.
- Added `ClientModuleRegistry` for Loader-driven browser module selection, `CordisManagement.MapClientModuleAssets` for authorized `/plugins/<package>/assets/<path>` serving, `require.asset` in the browser SDK, and `dsh.bundle.platforms` Host platform restrictions (`Profile.SkippedBundles`, `PackageManifest.AssertBundlePlatform()`).
- Updated `Cordis.NET.Extensions` timer-tick enumeration to enforce serial `MoveNextAsync` consumption and inert post-disposal debounce/throttle behavior.
- Added `.NET 11` development Host runtime consumption guidance for the `net10.0` library batch (including collectible `TypeDescriptor` release and bounded pending-shadow cleanup).
- A running Host can adopt a new completed output from the same linked CLR project. Restoring the last successful output after a failed activation now reactivates the required entry.
- Typert uses a reference assembly with its XML documentation when available. Private method-body edits can skip model extraction while contract or documentation changes invalidate the result.
- Reorganized repository documentation into consumer guides, maintainer references, and `docs/archive/`, added Chinese architecture documentation (`docs/architecture.zh.md`), and aligned `NOTICE.md` and `scripts/check-docs.py` with the `0.2.2-rc.5` baseline.

## [0.2.1-alpha.4]

- Use ordinary Debug and Release builds for local CLR plugins. Profiles retain the selected project across processes and distinguish a completed build from a failed or missing output. Hosts can opt in to online source inspection and registration with separate read, evaluation, save and activation decisions. Source checkouts remain after removal.
- Manage offline profile dependencies using NuGet and use the existing profile lifecycle to prepare, apply and release application resources. Query the persisted selection and active plugins separately after a disconnect.
- Export the root Entry and patch JSON Schema from one prepared profile, including partial results and diagnostics. Inspect browser plugin declarations without applying the plugin.
- Use the matching browser SDK and author tools. Deploy all shared chunks. The SDK uses published Cordis, Loader, Connection and UI Slots packages and retains the two documented module lifecycle adaptations. The Connection dependency brings a Zod audit finding into the install tree. The browser build uses its client entry; see the release evidence for the selected batch.
- Resolve the Roslyn assemblies from the active build host for SDK and Visual Studio generation while preserving incremental skipping. The repository uses SDK 10.0.114.

## [0.2.1-alpha.3]

- Correct saved-model Web projection of closed generic DTOs. Reuse common argument substitution, distinguish constructed Schema definitions including nested nullability, and preserve conditional output omission. External declarations continue to use their owning reference models.

## [0.2.1-alpha.2]

- Skip unchanged Typert generation while preserving normal and design-time source registration. Changed inputs, missing or changed outputs, and invalid generation receipts trigger regeneration; Clean removes owned build state.
- Preserve static Service input defaults for DTOs from referenced assemblies when their owning declaration models are supplied through the existing `AdditionalFiles` input. Service drift checks and omission/null distinctions remain in place.

- Refresh paired authoring guides, package READMEs, setup examples and language navigation.

## [0.2.1-alpha.1] - 2026-10-27

- Promotes the fixed DSH 0.2.1-rc.2 source and reviewed Windows manifest adaptation. CI and release use one complete source discovery/shard/union gate; historical inventories and platform exclusions remain explicit.
- Includes the reviewed S1–S9 native management, readiness, Remote access/events/metadata and browser release coordination contracts. See the paired capability and compatibility documentation for supported scope and platform adaptations.
- Shares proven static C# input defaults and finite projections across generated Host and independent saved-model consumers. Omission remains distinct from null; output decoding does not apply input defaults. Re-extract models and rebuild providers/clients with matching packages.
- Limits generic expansion along the active recursive path rather than total graph size. Arbitrary author converter execution remains unsupported; built-in .NET string-enum projection is consumed independently and unsupported Web projection is explicitly refused.
- Published to NuGet with browser runtime and author-tool archives. Exact artifacts, checksums and formal validation are on the [release page](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.1).

## [0.2.0-alpha.5.2]

Publication and exact artifact identities are recorded in the matching GitHub release.

- Fixed saved declaration model identity to use LF consistently across operating systems, delivered through the normal matching compiler/analyzer package chain. Windows-dependent development models require re-extraction; strict identity checks remain in place.
- Added the independently installable `@cordis-net/client-tools` archive and `cordis-client-build` command. Authors retain exact external requests, CSS Modules/global/inline behavior and the existing Loader's effect and stylesheet ownership.
- Prevented author output from overlapping actual entry, dependency and CSS inputs, including directory aliases. Watch conflicts preserve inputs and the last successful generation, and recover when the conflict is removed.
- Added Windows, Ubuntu and macOS consumption of the same Linux-produced package, runtime and author-tool batch to CI and release gates. macOS evidence covers named authoring consumers, not the complete runtime or AOT suite.
- Preserved the fixed DSH baseline, runtime protocol and published alpha.5.1 artifacts. Earlier failed checks remain recorded separately from passing candidate CI.

## [0.2.0-alpha.5.1]

Corrected release candidate. Publication and exact artifact identities are recorded in the matching GitHub release.

- Corrected nested management reads and writes to use the mounted application's ordered base and patch facts, preserving bundle ownership during withdrawal and complete-candidate admission before enablement.
- Preserved nullable enum identity and defaults across common .NET/Web model projections; Linux package ownership now distinguishes terminated descendants from live process members.
- Added generated `resultCodecs[endpoint].parse(value)` for reusing the decoded output contract. Strict binary unary callers validate reconstructed attachments while preserving cancellation, withdrawal and local error causes. Composed Schema constraints no longer reject valid metadata-backed bytes.
- Corrected explicit browser target synchronization after failed activation. A requested earlier target loads that target; retry uses the current target. This bounded fixed-upstream patch does not add automatic rollback of application state.
- Carries the alpha.5 capabilities below under a new package, browser archive and tag identity. The original alpha.5 tag and sealed artifacts remain unchanged and must not be published.

## [0.2.0-alpha.5] - Not published

Sealed validation candidate, superseded by `0.2.0-alpha.5.1` before publication.

- Unified ordinary, Remote and event declarations in the common model, with explicit references and supported independent .NET/Web generation through normal build, pack and design-time inputs.
- Added shared unary/multipart and WebSocket mux clients, scoped Context/Peer routing, owned resources and typed event listeners with explicit cancellation and disposal.
- Standard Settings uses numeric observation revisions and optional expected revisions. Generated PluginManager and notifications reuse existing operations and task ownership. Maintained clients regenerate against the corrected contracts.
- Stable CLR artifacts use preparation/publication receipts, direct directory loading, restart upgrades and logical removal that retains files.
- Exposed read-only, non-virtual output Schema reuse and corrected native readonly output metadata without changing application validation policy.
- Improved current documentation, package README navigation and API extension-boundary inspection. Backend and remaining consumption limits are listed in the current support record.
- Added prepared CLR candidate contribution admission before switching; application policy can reject the actual candidate while the old generation remains available. Existing positional cancellation-token callers use named `cancellationToken:` after the new optional callback.
- Generated unary clients retain the captured local failure cause. Cancellation follows fixed DSH; ordinary carrier cause retention is an explicit local extension, with no wire cause or request replay.
- Runtime author metadata supports the bounded Web numeric-string input contract while result/event output remains numeric. Static model and AOT limits remain explicit.
- Optional trusted JavaScript expression cold preparation remains an accepted latency risk. The ten-second regression and failed-run evidence are retained; passing CI does not establish a latency bound.
- Versioned release packages must be rebuilt and validated from this source. Published alpha.4 packages and historical release entries remain unchanged.

## [0.2.0-alpha.4]

- Added coordinated Profile/Session writes and immutable profile candidates. Installation refuses stale inputs rather than overwriting concurrent edits; publication permits only the planned package and mapping changes. Admission, persistence and application use the same candidate.
- Applied captured base configuration when Include patches compare equal, preserved legacy reconciliation customization without admission, and required explicit candidate-aware reconciliation when admission is enabled.
- Moved dependency-removal admission before physical package deletion. Rejection preserves the installed directory and dependency while retaining an already-approved deselection; failure results report actual installed, selected, application and residual state.
- Unified C# style under EditorConfig, SDK Roslyn analyzers and pinned repo-local JetBrains formatting. Added read-only formatting checks and a CI gate; mechanical formatting is separate from behavior fixes.
- Documented the coordinated-write contract and required fidelity to fixed upstream production callers and observable behavior. Direct filesystem writers are not covered by an atomic compare-and-swap guarantee.
- Migration: consumers using product admission must coordinate saves through the existing Profile/Session owner and configure the candidate-aware reconciliation callback after any legacy callback customization. Existing consumers without admission retain the legacy callback path.

## [0.2.0-alpha.3] - 2026-10-06

- Corrected the Windows host-death regression to wait for asynchronous child termination while retaining its bounded lifetime and no-further-writes checks. Runtime process ownership is unchanged.
- Reused the preceding solution test results within each verification job, binding them to the checkout, source hashes, SDK, RID and TRX bytes. Authoring contract checks remain required; standalone authoring verification still runs the solution tests.

- Added reusable typed configuration fields, ordered SET/unset editing, Settings selection, declaration export and discovery over the existing runtime contracts.
- Added application-level package coordination, explicit NuGet feeds and build authorization, ASP.NET Core management endpoints, CLI management commands and maintained client modules. These are optional layers above Core.
- Added independent managed plugin and application examples, including package installation, configuration, removal and development build/restart integration.
- Fixed nested Settings validation, raw expression preservation and falsey insert inheritance. Configuration notification failures no longer replace a completed operation's result.
- Aligned authorization with the resolved installation target, rejected known invalid declarations before package builds, and mapped NuGet package/version identities to exact DSH compatibility grants.
- Exposed shell-owned exact module requests and custom bundle loading through the public client bootstrap, catalog and build external selection.
- Preserved client plugin instances and drafts across transient disconnects; restored the fixed upstream startup activation audit, injectable management carriers and automatic/manual connection recovery without replaying uncertain writes.
- Connected application arguments, readiness and exit to the CLI using the existing Composition and .NET Host lifecycle. Application exit retains the upstream five-second cleanup grace.
- Strengthened release sealing to require all eight product packages and their symbols; examples remain excluded from publication.

## [0.2.0-alpha.2] - Not published

- Tagged release candidate, superseded by `0.2.0-alpha.3` before NuGet publication.

## [0.2.0-alpha.1] - 2026-10-03

- Fixed scalar configuration references retaining collectible effective objects and parent expression markers being compared as volatile child fields. Added declared host-framework manifests for self-contained ASP.NET CLR hosts, and run the deployment matrix through isolated NuGet consumers in the existing package gate.
- Updated the pinned DSH behavior baseline to `639ed015397290b3745d163aafe02ffee4aa3f84` (`dsh-v0.2.0-rc.2`). Cordis.NET keeps its own prerelease version.
- Added optional captured configuration descriptions, typed live projections, stable immutable references, and explicit ordinary equality and persistence adapters. Existing `IPlugin` and `Plugin<T>.Config` authoring remain supported.
- Added ordered profile patch files, explicit DSH profile admission, linked resolver generations, and HMR candidate settlement and recovery. Generic Loader does not enforce DSH product version policy.
- Preserved ordinary update/save/veto behavior. Compatible live updates retain the effective configuration and reference identities; invalid live input retains raw input without replacing running values. Restart and code replacement create new references and leave old references at their final values.
- Migration: descriptor defaults and field paths must match the validator; POCO configurations need typed ordinary equality and save projections. Multi-file profiles apply patches in declaration order. Static Native AOT code changes require republishing; runtime CLR replacement remains a separate deployment path.
- Lazy descriptions resolve only used input paths. Typed raw input can provide `WithDescriptionData`; lazy unions need a branch selector consistent with the validator. Descriptions with callbacks cannot be serialized as if those callbacks were data.
- Updated reference-only `js-yaml` to 4.3.2 to address its recorded security advisories. Runtime NuGet dependencies are unchanged.
- Prepared bilingual public documentation, package readmes, community templates, and documentation checks.
- Replaced private handoff material and machine-specific raw logs with public summaries.

This prerelease was published as seven `Cordis.NET.*` packages. The application-management additions above are not part of that released version.

## [0.1.0-alpha.3] - 2026-09-22

- Added optional typed event, configuration binding, owned external callback, and boot/resource helpers over the existing runtime.
- Added static and CLR Probes examples covering caller contributions, provider replacement, reactivation, cleanup, and unload observation.
- Documented asynchronous event result adaptation and verified raw/typed boundaries without changing synchronous event semantics.
- Extended Windows/Linux gates with authoring negative compilation, real JIT/Native AOT execution, and isolated consumers of the same validated package batch.
- Centralized existing third-party dependency versions without upgrades and isolated the CI SDK selected from `global.json`.

## [0.1.0-alpha.2] - 2026-09-21

- Changed the seven public NuGet package IDs to the unoccupied `Cordis.NET.*` prefix after the original `Cordis.*` IDs returned an ownership error.
- Kept CLR namespaces, assembly names, source paths, and runtime contracts unchanged.
- Updated package dependency checks, isolated consumers, release whitelists, and installation documentation for the new IDs.

## [0.1.0-alpha.1] - 2026-09-21

- Implemented the pinned DeepSeek Harness Cordis runtime and composition scope.
- Added locked inventories, differential scenarios, Native AOT validation, and independent package consumers.

This version has not been published to NuGet.

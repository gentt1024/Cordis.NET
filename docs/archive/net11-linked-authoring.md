# .NET 11 migration and linked-author experiment

## Platform checkpoint

PR #43 moved the SDK, tools and installed packages together to SDK 11.0.100 and a single net11.0 target. C# 14, AnalysisLevel 10, and the explicit DependencyInjection 10.0.0 dependency stayed fixed. Published 0.2.2-alpha.1 remains a net10.0 release. The behavior baseline stayed at DSH 0.2.2-rc.5 / Cordis 4.1.0. The maintenance decisions are SDK-001, BCL-001, BCL-002 and BUILD-001 in the [porting differences](../porting-differences.md).

- CLR deployment acceptance accesses TypeDescriptor on a real collectible plugin. The runtime removes a known cache root. A surviving managed reference can still keep an assembly alive, and a separate OS handle can still block directory deletion. The regression observes exit, ALC collection and directory removal separately. [Deployment consumer](../../tests/fixtures/ClrDeployment/HostProgram.cs)
- System.Text.Json now preserves CLR initializers for omitted init properties. Configuration binding follows the caller's JsonTypeInfo. Typert wire inputs still use their declared defaults, and decoded outputs use the CLR output contract. [Binding tests](../../tests/Cordis.Composition.Tests/ConfigBindingTests.cs) · [Independent projection caller](../../tests/fixtures/SettingsDotnet/ProjectionCaller.cs)
- On Linux the SDK's MSBuild server could retain a process in an otherwise finished metadata query's process group. Only that bounded query disables build servers. Ordinary author builds retain the SDK default. Desktop MSBuild must resolve the selected SDK and Roslyn assemblies. The installed CLI started and a net10.0 caller rejected the candidate packages with NU1202. [Property query](../../src/Cordis.Clr/ClrLocalProject.cs) · [PR #43](https://github.com/gentt1024/Cordis.NET/pull/43)

The Windows/Linux CI for the `.5` candidate at checkout `ff5d632` passed 17 jobs. Windows ran 1,321 passing tests. Linux ran 1,320, with one Windows-only skip. Each hosted consumer passed 11 portable steps and observed four retired generations collected and deleted on runtime 11.0.0. A physical arm64 Mac consumed that same Linux batch and passed nine JIT authoring steps, including 94 real Chrome assertions. Its sanitized operator receipt identifies both original ZIPs, the checkout and the hashes of the retained originals. [CI run](https://github.com/gentt1024/Cordis.NET/actions/runs/47027992298) · [Mac receipt](../../verification/net11-authoring-2026-12-03/macos-portable.json)

## Why an author build and a profile refresh are distinct

The pinned DSH HMR observes matching loaded source modules and calls `partialReload`. Its linked-package test explicitly reconciles the profile after changing a managed link. These paths have different owners and failure recovery. A build under a link has no general upstream contract to notify all Hosts. Of 120 upstream module, profile and package-reload tests in the focused Windows run, 119 passed. One process-entry symlink fixture failed during creation with EPERM before reaching its assertion. [Source reload](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/hmr/src/index.ts#L583) · [Profile reconcile](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/hmr/src/index.ts#L930) · [Original linked-package tests](https://github.com/deepseek-ai/deepseek-harness/blob/9c2670d3bce5275e0d1610272958121af87787bb/packages/boot/hmr/tests/package-reload.spec.ts#L681-L701)

On the CLR, the author compiles each project using their IDE or CLI. A successful build publishes that project's completed content and swaps its current pointer. The Host checks its selected link, authorization, content identity and running graph during reconciliation. A future optional notification can request that existing reconciliation. Events alone establish neither the content identity nor the right to activate it. [Output publisher](../../tools/Cordis.Clr.Build/LocalOutput.cs) · [Output reader](../../src/Cordis.Clr/LocalBuildFiles.cs) · [Route preparation](../../src/Cordis.Clr/DotnetPluginToolchain.Profile.cs) · [Local source recovery tests](../../tests/Cordis.Platform.Tests/PackageManagementTests.LocalSources.cs)

## Repeat the explicit refresh experiment

The [installed-package consumer](../../verification/net11-authoring-2026-12-03/consumer) has separate Host and author projects. Copy the directory **outside** this repository to avoid inheriting its MSBuild settings. Place the unchanged `0.2.2-alpha.2.local.net11.20261203.4` nupkg batch from the [.4 Linux producer](https://github.com/gentt1024/Cordis.NET/actions/runs/47024118267) in its `feed` directory. Select SDK 11.0.100 and an empty NuGet package cache. From that copy run:

```sh
dotnet build Author
dotnet run --project Host
```

The Host selects the authorized local project, observes a real current-pointer event, reads its live service, then calls `ProfileSession.RefreshAsync()`. An unchanged build must preserve the pointer and Fiber. An intentional compile failure must preserve the last successful identity and service. The program restores the edited source on exit.

In the original Windows trial from source `501df65`, publishing v2 left v1 active until explicit refresh, then the same Host returned v2. One warm build took 897 ms; explicit refresh took 781 ms. This single observation establishes the order and the separate costs only. It supplies no performance limit, automatic-subscription proof or cross-project atomicity guarantee.

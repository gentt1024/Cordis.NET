# Cordis.NET.Clr

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr/README.zh.md)

Load independently deployed CLR plugins from complete artifact directories, replace their code and request cooperative unload. In unreleased source, the matching `Cordis.NET.Clr.Toolchain` supplies profile installation and local project evaluation.

## Install

Cordis.NET `0.2.2-alpha.2` targets `net11.0` exclusively (SDK `11.0.100`, C# 14). Use matching Cordis.NET package versions in a `.NET 11` project:

```console
dotnet add package Cordis.NET.Clr --version 0.2.2-alpha.2
```

**Runtime baseline:** `.NET 11` resolves the `.NET 10` `TypeDescriptor` static cache root retention issue for collectible assemblies ([dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656), fixed via [dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)). Even on `.NET 11`, retained managed references (delegates, `Type` references, active tasks, event subscriptions) still prevent `AssemblyLoadContext` collection, and OS file handles can separately block physical file deletion after collection. See [Choose a Host runtime](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#choose-a-host-runtime), [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md#current-baseline-and-author-migration) (including historical `0.2.2-alpha.1` `net10.0` guidance), and [release and source status](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#current-support-and-release-status).

## Use this package

Follow [CLR artifacts](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md) for local source builds, `Prepare → Publish → Validate → LoadDirectory` delivery, multi-entry bundles, and code replacement. Start with the [independent plugin](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedPlugin/README.md) and [application](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.md) for a complete local-feed installation. Preparing plugin source requires the selected .NET SDK and explicit feeds; starting an already prepared artifact does not rebuild it.

Register a `ClrModuleDefinition` and pass the Host's exact additional contract assemblies as `sharedContracts`. Use `session.ConfigurationOperations` for managed installation. Hosts must approve build execution separately from installation. For development Hosts that want automatic adoption after ordinary local `dotnet build` runs, pass `toolchain.GetLocalBuildPointersAsync` to `ProfileLaunch.GetLocalBuildPointersAsync` alongside `PrepareProfileRoutesAsync`, `LocalSourcePolicy`, and `enableHmr: true` (opt-in; explicit `RefreshAsync` remains available).

## Lifetime and support

Dynamic CLR loading requires an ordinary .NET runtime and executes with the Host process privileges; it is not a sandbox or a Native AOT path. Default loading uses stable directories directly. Use explicit shadow copies only for mutable external development outputs.

Stop owning Contexts before disposing the resolver. Unload request, GC collection, and file deletion are separate observations. Logical removal retains files; physical deletion is an explicit offline operation. Native libraries retain CLR/OS behavior, not per-ALC state isolation.

NuGet consumers receive the executable Host's framework-reference capture through `buildTransitive`. An external source `ProjectReference` consumer must import `src/Cordis.Clr/buildTransitive/Cordis.NET.Clr.targets` in its executable project. Declare every framework intended for sharing; private application dependencies are not automatically shared.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

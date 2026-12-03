# Cordis.NET.Clr

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr/README.zh.md)

Load independently deployed CLR plugins from complete artifact directories, replace their code, and request cooperative unload. The package also provides the SDK/NuGet toolchain used by profile installation.

## Install

Published `0.2.2-alpha.1` ships `net10.0` packages consumable from `.NET 10` or `.NET 11` Hosts. Use matching Cordis.NET package versions:

```console
dotnet add package Cordis.NET.Clr --version 0.2.2-alpha.1
```

**Runtime recommendation:** For dynamic CLR plugins and long-lived in-process hot replacement, run your Host actually on **`.NET 11`**—prefer targeting `<TargetFramework>net11.0</TargetFramework>` directly in the Host project. For an existing `net10.0` executable, `RollForward=Major` still selects `.NET 10` when `.NET 10` is installed (falling back to `.NET 11` only when `.NET 10` is absent), whereas `RollForward=LatestMajor` selects the highest installed major runtime in a controlled environment; verify `RuntimeInformation.FrameworkDescription` at startup. `.NET 10` supports partial dynamic loading and replacement, but its `TypeDescriptor` static cache can retain collectible types ([dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656), fixed in `.NET 11` via [dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)). Even on `.NET 11`, retained managed references (delegates, `Type` references, active tasks, event subscriptions) still prevent ALC collection, and OS file handles can separately block physical file deletion after collection. See [Choose a Host runtime](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#choose-a-host-runtime) and [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md). The next development baseline plans to migrate fully to `net11.0` (not yet shipped).

## Use this package

Follow [CLR artifacts](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md) for local source builds, `Prepare → Publish → Validate → LoadDirectory` delivery, multi-entry bundles, and code replacement. Start with the [independent plugin](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedPlugin/README.md) and [application](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.md) for a complete local-feed installation. Preparing plugin source requires the selected .NET SDK and explicit feeds; starting an already prepared artifact does not rebuild it.

Register a `ClrModuleDefinition` and pass the Host's exact additional contract assemblies as `sharedContracts`. Use `session.ConfigurationOperations` for managed installation. Hosts must approve build execution separately from installation.

## Lifetime and support

Dynamic CLR loading requires an ordinary .NET runtime and executes with the Host process privileges; it is not a sandbox or a Native AOT path. Default loading uses stable directories directly. Use explicit shadow copies only for mutable external development outputs.

Stop owning Contexts before disposing the resolver. Unload request, GC collection, and file deletion are separate observations. Logical removal retains files; physical deletion is an explicit offline operation. Native libraries retain CLR/OS behavior, not per-ALC state isolation.

NuGet consumers receive the executable Host's framework-reference capture through `buildTransitive`. An external source `ProjectReference` consumer must import `src/Cordis.Clr/buildTransitive/Cordis.NET.Clr.targets` in its executable project. Declare every framework intended for sharing; private application dependencies are not automatically shared.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

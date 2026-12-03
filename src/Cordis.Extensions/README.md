# Cordis.NET.Extensions

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Extensions/README.zh.md)

Run an application's configured profile with `ProfileSession`, coordinate refresh and HMR, and add timer and console services. This package builds on Core and Composition.

## Install

Cordis.NET `0.2.2-alpha.2` targets `net11.0` exclusively (SDK `11.0.100`, C# 14). Use matching Cordis.NET package versions in a `.NET 11` project:

```console
dotnet add package Cordis.NET.Extensions --version 0.2.2-alpha.2
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md#current-baseline-and-author-migration) when upgrading from `0.2.2-alpha.1` (`net10.0`) or earlier, and [release and source status](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#current-support-and-release-status) for current NuGet publication status.

## Use this package

Load a profile with `Profiles.LoadAsync(profileDirectory, installationBundles, localBundles)` and create a `ProfileLaunch(profile, home, overlays, installationBundles, localBundles)`. `ProfileSession.StartAsync(configurationPath, launch, modules, enableHmr: true)` owns the Context, Loader, configuration include, and optional watchers. Use `session.ConfigurationOperations` for edits and package operations so they share the session's queue. Follow [plugin and application authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.md#start-and-configure-an-application) or the complete [managed application](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.md).

Call `RefreshAsync` for manual refresh even with watching disabled. Inspect its `ProfileReloadResult`, including `RequiresRestart` and warnings. A development Host can also opt into automatic reconciliation on authorized linked CLR build completions by setting `ProfileLaunch.GetLocalBuildPointersAsync` alongside `PreparePackageRoutesAsync` and `enableHmr: true` (off by default; see [CLR artifacts](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#adopt-a-completed-build-in-a-running-profile)).

## Consume timer ticks

Create an interval inside the owning Context and consume it with one `await foreach` loop. It starts immediately and drops ticks while no read is pending. Each `MoveNextAsync` must settle before the next read because a CLR enumerator exposes one shared `Current`. A second enumeration or overlapping read is rejected. The JavaScript iterator's concurrent FIFO reads and terminal return value are outside this API.

Disposing the enumerator ends a pending read. Owner teardown fails a pending read with `ObjectDisposedException`; caller cancellation preserves its cancellation token. Disposing a debounced or throttled action cancels trailing work and makes future calls inert. A live throttle with `noTrailing: true` can still run a new leading call after its delay.

## Lifetime and support

Dispose the session to stop its owned runtime and watchers. HMR coordinates updates; it does not supply a business transaction or force arbitrary business work to stop. Static applications can use Native AOT. Dynamic CLR loading and optional `!!js` expressions require their separate ordinary-runtime adapters.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

# Cordis.NET.Extensions

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Extensions/README.zh.md)

Run an application's configured profile with `ProfileSession`, coordinate refresh and HMR, and add timer and console services. This package builds on Core and Composition.

## Install

Use the .NET 10 SDK and matching Cordis.NET package versions. Install the latest published preview (`0.2.1-alpha.4`):

```console
dotnet add package Cordis.NET.Extensions --version 0.2.1-alpha.4
```

This README describes the current `main` source contract (DSH `0.2.2-rc.5` / Cordis `4.1.0`, targeting `0.2.2-alpha.1`). Changes added after `0.2.1-alpha.4`—including the updated serial timer-tick behavior below—apply to internal candidate builds from this source and the upcoming `0.2.2-alpha.1` release. See [CHANGELOG](https://github.com/gentt1024/Cordis.NET/blob/main/CHANGELOG.md).

## Use this package

Load a profile with `Profiles.LoadAsync(profileDirectory, installationBundles, localBundles)` and create a `ProfileLaunch(profile, home, overlays, installationBundles, localBundles)`. `ProfileSession.StartAsync(configurationPath, launch, modules, enableHmr: true)` owns the Context, Loader, configuration include, and optional watchers. Use `session.ConfigurationOperations` for edits and package operations so they share the session's queue. Follow [plugin and application authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.md#start-and-configure-an-application) or the complete [managed application](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.md).

Call `RefreshAsync` for manual refresh even with watching disabled. Inspect its `ProfileReloadResult`, including `RequiresRestart` and warnings.

## Consume timer ticks

Create an interval inside the owning Context and consume it with one `await foreach` loop. It starts immediately and drops ticks while no read is pending. Each `MoveNextAsync` must settle before the next read because a CLR enumerator exposes one shared `Current`. A second enumeration or overlapping read is rejected. The JavaScript iterator's concurrent FIFO reads and terminal return value are outside this API.

Disposing the enumerator ends a pending read. Owner teardown fails a pending read with `ObjectDisposedException`; caller cancellation preserves its cancellation token. Disposing a debounced or throttled action cancels trailing work and makes future calls inert. A live throttle with `noTrailing: true` can still run a new leading call after its delay.

## Lifetime and support

Dispose the session to stop its owned runtime and watchers. HMR coordinates updates; it does not supply a business transaction or force arbitrary business work to stop. Static applications can use Native AOT. Dynamic CLR loading and optional `!!js` expressions require their separate ordinary-runtime adapters.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

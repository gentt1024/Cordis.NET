# Cordis.NET.Core

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Core/README.zh.md)

Build an in-process plugin application with services, dependency-driven activation, events, and cleanup owned by plugin instances. Core works without Node, a network server, or Remote.

## Install

Published `0.2.2-alpha.1` ships `net10.0` packages consumable from `.NET 10` or `.NET 11` Hosts. Use matching Cordis.NET package versions:

```console
dotnet add package Cordis.NET.Core --version 0.2.2-alpha.1
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md). For Hosts loading and hot-replacing dynamic CLR plugins, running actually on `.NET 11` is recommended (see [Choose a Host runtime](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#choose-a-host-runtime)); the next development baseline plans to migrate fully to `net11.0` (not yet shipped).

## Use this package

Start with [your first plugin](https://github.com/gentt1024/Cordis.NET/blob/main/docs/getting-started.md). The complete console program registers a plugin, reads its service, prints `41`, and disposes it.

Use `Context.RunAsync` when entering Cordis from application code. `Plugin<T>` defines a plugin; the returned `Fiber` represents its registered instance. [Core concepts](https://github.com/gentt1024/Cordis.NET/blob/main/docs/core-concepts.md) explains service views, dependencies, and effects. Add Composition when configuration should select modules and instances.

## Log levels and retention

In Cordis.NET `0.2.2-alpha.1`, the maximum severity is an inclusive threshold: `Error` is `0`, `Warn` is `1`, `Info` is `2`, and `Debug` is `3`. An exporter checks its named entry in `Levels`, then `Levels["default"]`, then the logger intercept, then `Info`. Use `new DelegateLogExporter(write)` to inherit the threshold, or pass `(int)LogLevel.Warn` as the second argument to receive errors and warnings.

When upgrading from published `0.2.1-alpha.4` to `0.2.2-alpha.1`, rebuild consumers that used enum values or the optional delegate constructor argument. In persisted message records, convert old `Info` (`1`) to `2` and `Warn` (`2`) to `1`. Migrate filter thresholds according to the messages you want to see: old `1` included `Error` and `Info` and has no exact severity cutoff in the new order; old `2` included `Error`, `Info`, and `Warn`, and new `2` includes the same three. A custom exporter that implemented `Level` should put its explicit default in `Levels["default"]`.

The buffer retains structured arguments, including exceptions. A retained object from a collectible plugin can keep its assembly loaded. Lowering `BufferSize` trims the existing buffer on the next eligible message. Exporters that store their own copies control those references independently.

## Lifetime and support

A Fiber owns its registrations and registered cleanup. Withdrawing a service does not dispose the supplied object. `WaitAsync` waits for current lifecycle work; a missing dependency can leave the Fiber pending. Static applications support Native AOT. Runtime DLL loading belongs to Clr and requires an ordinary runtime.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

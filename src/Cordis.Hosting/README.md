# Cordis.NET.Hosting

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/README.zh.md)

Integrate one Cordis root with Microsoft Generic Host startup and shutdown. Publish selected dependency-injection services into Cordis while keeping their ownership in the DI container.

## Install

Published `0.2.2-alpha.1` ships `net10.0` packages consumable from `.NET 10` or `.NET 11` Hosts. Use matching Cordis.NET package versions:

```console
dotnet add package Cordis.NET.Hosting --version 0.2.2-alpha.1
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md). For Hosts loading and hot-replacing dynamic CLR plugins, running actually on `.NET 11` is recommended (see [Choose a Host runtime](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#choose-a-host-runtime)); the next development baseline plans to migrate fully to `net11.0` (not yet shipped).

## Use this package

In an application that already uses Generic Host, register Cordis with `services.AddCordis(...)`:

```csharp
services.AddCordis(options => options
    .Borrow<MyService>("service")
    .Configure(async (ctx, sp, cancellationToken) =>
    {
        // Mount Loader, register plugins, or attach services inside the Cordis execution domain.
    }));
```

`Borrow<T>(name)` publishes an existing registered DI service into Cordis without transferring ownership; `Configure` runs asynchronous startup inside the Cordis execution domain. See the [public options and implementation](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/CordisHostExtensions.cs) and [application authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.md#start-and-configure-an-application).

For a standalone application, Core's root Context is sufficient; the Hosting package is optional.

## Lifetime and support

Generic Host coordinates the root's startup and shutdown. A failed startup disposes that Context. Borrowed services are unpublished on shutdown and disposed by their original container. This static adapter supports Native AOT; dynamically loaded plugins and serializer choices have their own limits.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

# Cordis.NET.Hosting

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/README.zh.md)

Integrate one Cordis root with Microsoft Generic Host startup and shutdown. Publish selected dependency-injection services into Cordis while keeping their ownership in the DI container.

## Install

Cordis.NET `0.2.2-alpha.3` targets `net11.0` exclusively (SDK `11.0.100`, C# 14). Use matching Cordis.NET package versions in a `.NET 11` project:

```console
dotnet add package Cordis.NET.Hosting --version 0.2.2-alpha.3
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md#current-baseline-and-author-migration) when upgrading from `0.2.2-alpha.1` (`net10.0`) or earlier, and [release and source status](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#current-support-and-release-status) for current NuGet publication status.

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

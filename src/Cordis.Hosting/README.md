# Cordis.NET.Hosting

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Hosting/README.zh.md)

Integrate one Cordis root with Microsoft Generic Host startup and shutdown. Publish selected dependency-injection services into Cordis while keeping their ownership in the DI container.

## Install

Use the .NET 10 SDK and matching Cordis.NET package versions. Install the latest published preview (`0.2.1-alpha.4`):

```console
dotnet add package Cordis.NET.Hosting --version 0.2.1-alpha.4
```

For changes in current source targeting `0.2.2-alpha.1` or internal candidate builds from source, see [CHANGELOG](https://github.com/gentt1024/Cordis.NET/blob/main/CHANGELOG.md).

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

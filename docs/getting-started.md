# Your first plugin

English | [中文](getting-started.zh.md)

This tutorial creates a console application, registers a plugin, calls its service and stops it. It uses the published preview (`0.2.2-alpha.1`, `net10.0` packages). You need the .NET 10 or .NET 11 SDK and access to nuget.org; no repository checkout or Node installation is required.

## Create the application

Run these commands in the directory where you want to create the project (replace `-f net10.0` with `-f net11.0` if you are targeting a `.NET 11` Host):

```console
dotnet new console -n MyApp -f net10.0
dotnet add MyApp package Cordis.NET.Core --version 0.2.2-alpha.1 --source https://api.nuget.org/v3/index.json
```

`Cordis.NET.Core` supplies the plugin runtime. This static in-process example runs on both `.NET 10` and `.NET 11`. If your application will load and hot-replace dynamic CLR plugins in a long-lived Host, run the Host actually on `.NET 11` and verify its active runtime (see [Choose a Host runtime](clr-artifacts.md#choose-a-host-runtime)). When working from a Cordis.NET source checkout, use the SDK pinned in its `global.json`.

## Register a plugin and call its service

Replace `MyApp/Program.cs` with:

```csharp
using Cordis;

await using var context = new Context();
await context.RunAsync(async owner =>
{
    var plugin = new Plugin<object?>
    {
        Apply = (ctx, _) =>
        {
            ctx.Provide("answer", (Func<int>)(() => 41));
        }
    };
    var fiber = owner.Plugin(plugin);
    await fiber.WaitAsync();
    var answer = owner.Get<Func<int>>("answer")
        ?? throw new InvalidOperationException("The answer service is unavailable.");
    Console.WriteLine(answer());
    await fiber.DisposeAsync();
});
```

The program uses three objects:

- `Context` provides the service view and execution domain. The root context owns this application's plugin lifetime.
- `Plugin<object?>` defines what to do when activated. Here it registers a function under the service name `answer`.
- `Fiber` represents the registered plugin instance. It owns the registration created by `Apply`.

`RunAsync` enters the Context execution domain; plugin callbacks already run there. `WaitAsync` waits for the plugin's current lifecycle work and reports an activation error if one occurs. This plugin has no dependencies, so its apply function has completed before the service read. For a plugin waiting on an absent dependency, `WaitAsync` can finish while the Fiber is still pending; it does not wait for a future provider.

## Run and stop it

```console
dotnet run --project MyApp
```

The program prints `41` and exits. `fiber.DisposeAsync()` stops the plugin and withdraws its service registration. The outer `await using` then closes the root context. Withdrawing a registration does not dispose the registered value; if your plugin creates a resource that needs cleanup, register that cleanup with an effect. See [resource ownership](core-concepts.md#services-and-resource-ownership).

The call to `answer()` is an ordinary C# call. A network server or Remote contract is unnecessary for services used within the application.

## Continue with your application

| Next task | Guide |
|---|---|
| Understand dependencies, service visibility and plugin cleanup | [Core concepts](core-concepts.md). |
| Write in-process services, typed events and application boot | [Plugin and application authoring](plugin-authoring.md). |
| Load static modules from configuration and update them | Add `Cordis.NET.Composition` at the same version; follow the [Composition example](../examples/Composition/Program.cs). |
| Expose selected services to .NET or Web clients | [Remote authoring](remote-authoring.md). |
| Generate a provider-independent .NET or Web client | [Typert models and independent clients](typert-models.md) and [backend support](development.md#generation-backend-support). |
| Install independently deployed CLR plugins | [Managed plugin](../examples/ManagedPlugin/README.md), [managed application](../examples/ManagedApplication/README.md) and [CLR artifacts](clr-artifacts.md). |
| Validate or preview configuration from the command line | Install the matching `Cordis.NET.Tool` version; see the [CLI guide](../tools/Cordis.Cli/README.md). |

Use matching package and tool versions. Rebuild generated providers and clients after upgrading. See the [0.2.2-alpha.1 release](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1) for browser archives and the [changelog](../CHANGELOG.md) for migration notes.

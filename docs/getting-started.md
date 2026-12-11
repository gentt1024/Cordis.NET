# Your first plugin

English | [中文](getting-started.zh.md)

This tutorial creates a console application, registers a plugin, calls its service and stops it. It targets Cordis.NET `0.2.2-alpha.3` (`net11.0` packages; check [release and source status](development.md#current-support-and-release-status) for publication status, or pin `0.2.2-alpha.1` on `-f net10.0` if staying on the historical `.NET 10` release). You need the `.NET 11` SDK (`11.0.100` or compatible) and access to nuget.org; no repository checkout or Node installation is required.

## Create the application

After the release is available on nuget.org, run these commands in the project directory. To try a candidate, replace the package version and source with those supplied for that batch.

```console
dotnet new console -n MyApp -f net11.0
dotnet add MyApp package Cordis.NET.Core --version 0.2.2-alpha.3 --source https://api.nuget.org/v3/index.json
```

`Cordis.NET.Core` supplies the plugin runtime. Cordis.NET `0.2.2-alpha.3` ships single-target `net11.0` packages for both static in-process composition and dynamic CLR hot replacement (see [Choose a Host runtime](clr-artifacts.md#choose-a-host-runtime)). When working from a Cordis.NET source checkout, use the SDK pinned in its `global.json` (`11.0.100`).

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
| Load static modules from configuration and update them | Add `Cordis.NET.Profiles` at the same version; follow the [Composition example](../examples/Composition/Program.cs). |
| Expose selected services to .NET or Web clients | [Remote authoring](remote-authoring.md). |
| Generate a provider-independent .NET or Web client | [Typert models and independent clients](typert-models.md) and [backend support](development.md#generation-backend-support). |
| Install independently deployed CLR plugins | [Managed plugin](../examples/ManagedPlugin/README.md), [managed application](../examples/ManagedApplication/README.md) and [CLR artifacts](clr-artifacts.md). |
| Validate or preview configuration from the command line | Install the matching `Cordis.NET.Tool` version; see the [CLI guide](../tools/Cordis.Cli/README.md). |

Use matching package and tool versions. Rebuild generated providers and clients after upgrading. See [GitHub Releases](https://github.com/gentt1024/Cordis.NET/releases) for published browser archives and checksums, and the [changelog](../CHANGELOG.md) and [compatibility guide](compatibility.md#current-baseline-and-author-migration) for migration notes.

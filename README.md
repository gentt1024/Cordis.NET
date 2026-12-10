# Cordis.NET

English | [中文](README.zh.md)

Cordis.NET lets you build C# applications from plugins that provide services, declare dependencies, and release their registrations when they stop. Add configuration, live updates, and separately deployed CLR plugins as your application needs them, or expose selected services to .NET and Web clients through Remote.

The project is a faithful, idiomatic .NET port of the DSH-maintained Cordis runtime and its application infrastructure. Ordinary plugins run in process and do not require Node or Remote.

## Choose your .NET runtime

- **Current baseline (`0.2.2-alpha.2`, prepared from current source):** Cordis.NET targets **`.NET 11`** exclusively—built with SDK `11.0.100` (C# 14), delivering single-target `net11.0` public NuGet packages and the `net11.0` CLI with no `net10.0` multi-targeting. The behavior baseline remains DSH `0.2.2-rc.5` / Cordis `4.1.0`.
- **Why `.NET 11` is required:** Cordis.NET supports long-lived Hosts, dynamic CLR plugin loading, and in-process hot replacement. On `.NET 10`, `TypeDescriptor`'s static cache could retain collectible types and block old-generation assembly reclamation ([dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)); `.NET 11` fixes that cache root retention ([dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)). Even on `.NET 11`, retained managed references (delegates, `Type` references, active tasks, event subscriptions) can still keep an `AssemblyLoadContext` alive, and OS file handles can separately block physical deletion of shadow or retained files after collection. See [Choose a Host runtime](docs/clr-artifacts.md#choose-a-host-runtime).
- **Upgrading from published `0.2.2-alpha.1` (`.NET 10`):** Published `0.2.2-alpha.1` remains available as a historical `net10.0` release (built with SDK `10.0.114`) for consumers still on `.NET 10`. Consumers upgrading to `0.2.2-alpha.2` must retarget projects to `net11.0` and review the `Failed` Fiber recovery and `System.Text.Json` initializer changes in the [upgrade notes](docs/compatibility.md#current-baseline-and-author-migration).

## Get started

Install the `.NET 11` preview (`0.2.2-alpha.2`, once published to NuGet; see [release and source status](docs/development.md#current-support-and-release-status) for current publication status) in a `net11.0` application:

```console
dotnet new console -n MyApp -f net11.0
dotnet add MyApp package Cordis.NET.Core --version 0.2.2-alpha.2
```

Follow [your first plugin](docs/getting-started.md) for the complete program, expected output, and shutdown. No repository checkout is required.

- **Release artifacts:** Check [GitHub Releases](https://github.com/gentt1024/Cordis.NET/releases) for published NuGet packages, browser archives, checksums, and validation evidence (latest previously published `net10.0` preview: [v0.2.2-alpha.1](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1)).
- **Behavior baseline:** DSH `0.2.2-rc.5` / Cordis `4.1.0`. See the [changelog](CHANGELOG.md) and [compatibility guide](docs/compatibility.md) when upgrading.

Use matching versions of all Cordis.NET packages and generated tools.

## Choose what to add

| If you need to… | Use |
|---|---|
| Register plugins, provide services, and manage their lifetime | `Cordis.NET.Core`; start with [core concepts](docs/core-concepts.md) and [plugin authoring](docs/plugin-authoring.md). |
| Compose an application from configuration and update it while running | `Cordis.NET.Composition`; see the [Composition example](examples/Composition/Program.cs), [configuration descriptions](docs/configuration-description.md), and [Settings](docs/settings.md). |
| Expose selected services to generated .NET or Web clients | `Cordis.NET.Composition` for declarations, bindings, and clients; `Cordis.NET.AspNetCore` for the HTTP/WebSocket adapter. See [Remote authoring](docs/remote-authoring.md) and [Typert models](docs/typert-models.md). |
| Install and load independent CLR plugins | `Cordis.NET.Clr` for loading; unreleased `Cordis.NET.Clr.Toolchain` for installation. See [CLR artifacts](docs/clr-artifacts.md), the [managed plugin](examples/ManagedPlugin/README.md), and [managed application](examples/ManagedApplication/README.md). |
| Integrate with Microsoft Generic Host | `Cordis.NET.Hosting`; see its [package guide](src/Cordis.Hosting/README.md). |

`Cordis.NET.Tool` supplies the `cordis` CLI. `Cordis.NET.Extensions` provides `ProfileSession`, HMR coordination, and timer/console services. `Cordis.NET.JavaScript` evaluates trusted `!!js` configuration expressions through Jint (not a sandbox). Static Core/Composition applications support Native AOT; dynamic CLR loading and Jint require an ordinary runtime. Package IDs use `Cordis.NET.*`; namespaces and assemblies use `Cordis.*`.

## Find the documentation

### Consumer guides and contracts

- **Start here:** [your first plugin](docs/getting-started.md), [core concepts](docs/core-concepts.md).
- **In-process authoring & configuration:** [plugin and application authoring](docs/plugin-authoring.md), [configuration descriptions](docs/configuration-description.md), [Settings](docs/settings.md), [management and notifications](docs/management.md).
- **Remote & code generation:** [Remote authoring](docs/remote-authoring.md), [Typert models and independent clients](docs/typert-models.md), [Remote events](docs/remote-events.md).
- **Dynamic CLR & browser modules:** [CLR artifacts](docs/clr-artifacts.md), [browser runtime](clients/modules/README.md), [browser author tools](clients/tools/README.md), [CLI tool](tools/Cordis.Cli/README.md).

### Maintainer reference and architecture

- **Architecture & platform adaptations:** [architecture](docs/architecture.md), [compatibility and platform adaptations](docs/compatibility.md), [porting differences](docs/porting-differences.md).
- **Upstream & porting workflow:** [upstream baseline](docs/upstream.md), [porting guide](docs/porting.md), [updating baseline](docs/updating-baseline.md).
- **Development, support matrix, & verification:** [development and backend support](docs/development.md), [validation](docs/validation.md), [contributing](CONTRIBUTING.md), [release procedure](docs/publication-readiness.md).
- **Release & historical records:** [CHANGELOG](CHANGELOG.md), [historical archive](docs/archive/README.md), [security](SECURITY.md), [notices](NOTICE.md).

To explore from source, use the SDK pinned in `global.json` and run:

```console
dotnet run --project examples/Composition/Composition.csproj
```

## Project scope

Behavior in this source follows the fixed revision in [upstream.lock.json](upstream.lock.json), currently DSH `0.2.2-rc.5` with vendored Cordis `4.1.0`. [Compatibility](docs/compatibility.md) records the .NET adaptations and supported interoperability. Arbitrary TypeScript plugins are not a supported .NET deployment format.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft. It is an early preview; public APIs may change before a stable release. Published package and tag identities remain fixed.

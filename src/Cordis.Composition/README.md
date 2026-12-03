# Cordis.NET.Composition

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Composition/README.zh.md)

Compose configured applications with Loader, profiles, and coordinated edits, or declare selected Remote services and generate their .NET and Web consumers. The package includes the Typert analyzer, compiler, and MSBuild targets.

## Install

Published `0.2.2-alpha.1` ships `net10.0` packages consumable from `.NET 10` or `.NET 11` Hosts. Use matching Cordis.NET package versions:

```console
dotnet add package Cordis.NET.Composition --version 0.2.2-alpha.1
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md). For Hosts loading and hot-replacing dynamic CLR plugins, running actually on `.NET 11` is recommended (see [Choose a Host runtime](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#choose-a-host-runtime)); the next development baseline plans to migrate fully to `net11.0` (not yet shipped).

## Use this package

- Load statically registered modules and update their configuration: [Composition example](https://github.com/gentt1024/Cordis.NET/blob/main/examples/Composition/Program.cs).
- Expose live configuration forms through the existing profile operations: [Settings guide](https://github.com/gentt1024/Cordis.NET/blob/main/docs/settings.md).
- Declare a Remote Service, register its contribution, and connect a caller: [Remote authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/remote-authoring.md).
- Extract declarations or generate independent DTOs and clients: [Typert models and independent clients](https://github.com/gentt1024/Cordis.NET/blob/main/docs/typert-models.md).

C# generation uses the selected .NET SDK and explicit STJ metadata; it does not require Node. Browser author compilation uses separate Node tools.

A profile bundle can restrict its Host through the optional `dsh.bundle.platforms` array in its `package.json`. Use Node platform names such as `win32`, `darwin`, and `linux`, or `wsl` for a Linux Host running under WSL. An unsupported saved selection appears in `Profile.SkippedBundles`. Deselecting a bundle checks whether it supplies management entries, even when its platform declaration has changed or is malformed. A custom package installer can call `PackageManifest.AssertBundlePlatform()` before saving a new selection.

## Lifetime and support

Ordinary plugin calls stay in process. Remote clients, Registry, Gateway, and Connection reuse the application's Context; the Host owns authorization and connection lifetime. Static composition supports Native AOT when its serializers and selected backend shapes support it. See [backend limits](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#generation-backend-support) and [release and source status](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#current-support-and-release-status). Settings uses numeric form revisions; full-configuration hashes have separate source-consistency duties.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

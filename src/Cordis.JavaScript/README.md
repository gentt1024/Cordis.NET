# Cordis.NET.JavaScript

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.JavaScript/README.zh.md)

Evaluate trusted `!!js` configuration expressions through Jint with access to the live Cordis service view. Use it only when configuration needs JavaScript expressions.

## Install

Published `0.2.2-alpha.1` ships `net10.0` packages consumable from `.NET 10` or `.NET 11` Hosts. Use matching Cordis.NET package versions:

```console
dotnet add package Cordis.NET.JavaScript --version 0.2.2-alpha.1
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md). For Hosts loading and hot-replacing dynamic CLR plugins, running actually on `.NET 11` is recommended (see [Choose a Host runtime](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.md#choose-a-host-runtime)); the next development baseline plans to migrate fully to `net11.0` (not yet shipped).

## Use this package

Pass `new JintExpressionEvaluator()` to `Loader`, `ApplicationBoot`, or `ProfileSession`. Without an evaluator, raw `!!js` expressions fail explicitly. `ApplicationBoot.BootAsync` supplies the DSH home path service while `BootGenericAsync` does not; `ProfileSession` uses its own launch home. See [application authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.md#start-and-configure-an-application).

The evaluator supplies CLR views and functions through the current Context. It provides no Node modules or Node globals, and evaluation does not require a Node installation.

## Lifetime and support

Use an ordinary .NET runtime; Native AOT is not supported for this adapter. Each evaluation creates a fresh Jint engine. `Timeout` and `MaxStatements` bound evaluation work but do not make untrusted code safe. Loaded expressions can access supplied host capabilities, so execute only trusted configuration.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

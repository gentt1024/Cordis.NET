# Cordis.NET.JavaScript

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.JavaScript/README.zh.md)

Evaluate trusted `!!js` configuration expressions through Jint with access to the live Cordis service view. Use it only when configuration needs JavaScript expressions.

## Install

Cordis.NET `0.2.2-alpha.3` targets `net11.0` exclusively (SDK `11.0.100`, C# 14). Use matching Cordis.NET package versions in a `.NET 11` project:

```console
dotnet add package Cordis.NET.JavaScript --version 0.2.2-alpha.3
```

This version uses DSH `0.2.2-rc.5` / Cordis `4.1.0`; see [migration notes](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.md#current-baseline-and-author-migration) when upgrading from `0.2.2-alpha.1` (`net10.0`) or earlier, and [release and source status](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#current-support-and-release-status) for current NuGet publication status.

## Use this package

Pass `new JintExpressionEvaluator()` to `Loader`, `ApplicationBoot`, or `ProfileSession`. Without an evaluator, raw `!!js` expressions fail explicitly. `ApplicationBoot.BootAsync` supplies the DSH home path service while `BootGenericAsync` does not; `ProfileSession` uses its own launch home. See [application authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.md#start-and-configure-an-application).

The evaluator supplies CLR views and functions through the current Context. It provides no Node modules or Node globals, and evaluation does not require a Node installation.

## Lifetime and support

Use an ordinary .NET runtime; Native AOT is not supported for this adapter. Each evaluation creates a fresh Jint engine. `Timeout` and `MaxStatements` bound evaluation work but do not make untrusted code safe. Loaded expressions can access supplied host capabilities, so execute only trusted configuration.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

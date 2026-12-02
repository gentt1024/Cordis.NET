# Cordis.NET.JavaScript

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.JavaScript/README.zh.md)

Evaluate trusted `!!js` configuration expressions through Jint with access to the live Cordis service view. Use it only when configuration needs JavaScript expressions.

## Install

Use the .NET 10 SDK and matching Cordis.NET package versions. Install the latest published preview (`0.2.1-alpha.4`):

```console
dotnet add package Cordis.NET.JavaScript --version 0.2.1-alpha.4
```

For changes in current source targeting `0.2.2-alpha.1` or internal candidate builds from source, see [CHANGELOG](https://github.com/gentt1024/Cordis.NET/blob/main/CHANGELOG.md).

## Use this package

Pass `new JintExpressionEvaluator()` to `Loader`, `ApplicationBoot`, or `ProfileSession`. Without an evaluator, raw `!!js` expressions fail explicitly. `ApplicationBoot.BootAsync` supplies the DSH home path service while `BootGenericAsync` does not; `ProfileSession` uses its own launch home. See [application authoring](https://github.com/gentt1024/Cordis.NET/blob/main/docs/plugin-authoring.md#start-and-configure-an-application).

The evaluator supplies CLR views and functions through the current Context. It provides no Node modules or Node globals, and evaluation does not require a Node installation.

## Lifetime and support

Use an ordinary .NET runtime; Native AOT is not supported for this adapter. Each evaluation creates a fresh Jint engine. `Timeout` and `MaxStatements` bound evaluation work but do not make untrusted code safe. Loaded expressions can access supplied host capabilities, so execute only trusted configuration.

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

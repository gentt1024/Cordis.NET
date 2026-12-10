# Cordis.NET.Clr.Toolchain

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr.Toolchain/README.zh.md)

Reference this package in Hosts that acquire NuGet packages, restore profiles or develop from local source. Use the matching version of `Cordis.NET.Clr`. Ordinary module authors and Hosts loading completed artifacts reference `Cordis.NET.Clr` directly.

Select the same version from the candidate feed and recompile toolchain callers. Method signatures and the namespace are unchanged. The Host chooses trusted settings and admitted endpoints, and separately authorizes project evaluation and package builds. See [CLR artifacts](../../docs/clr-artifacts.md) and [migration notes](../../docs/compatibility.md).

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

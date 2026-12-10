# Cordis.NET.Clr

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr/README.zh.md)

Load prepared modules in a collectible CLR context. Reference this package in the Host, register the selected outputs and provide any application-owned shared contract assemblies. The default shared Cordis assemblies are Core and Clr.Abstractions. Hosts using Remote modules also supply `CordisRemote.SharedContracts`. Module authors reference `Cordis.NET.Clr.Abstractions` and opt into `Cordis.NET.Clr.Build` for Complete outputs.

[CLR artifacts](../../docs/clr-artifacts.md) · [Migration notes](../../docs/compatibility.md)

Cordis.NET is independently maintained and is not an official project of DeepSeek, Cordiverse, or Microsoft.

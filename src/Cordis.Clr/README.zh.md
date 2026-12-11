# Cordis.NET.Clr

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Clr/README.md) | 中文

此包供 Host 在可回收的 CLR 上下文中加载已准备的模块。Host 登记选定的输出及应用共享合同；默认共享的 Cordis 程序集为 Core 和 Clr.Abstractions。使用 Remote 模块时还应传入 `CordisRemote.SharedContracts`。插件作者引用 `Cordis.NET.Clr.Abstractions`，需要 Complete 输出时显式选入 `Cordis.NET.Clr.Build`。

[CLR 制品](../../docs/clr-artifacts.zh.md) · [迁移说明](../../docs/compatibility.zh.md)

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

# Cordis.NET.Composition

[English](https://github.com/gentt1024/Cordis.NET/blob/main/src/Cordis.Composition/README.md) | 中文

通过 Loader、Profile 和协调编辑组合配置式应用，也可声明选定的 Remote 服务并生成 .NET 与 Web 消费者。包内包含 Typert analyzer、compiler 和 MSBuild targets。

## 安装

已发布的 `0.2.2-alpha.1` 交付 `net10.0` 制品，可由 `.NET 10` 或 `.NET 11` Host 消费；请保持 Cordis.NET 包版本一致：

```console
dotnet add package Cordis.NET.Composition --version 0.2.2-alpha.1
```

本版采用 DSH `0.2.2-rc.5` / Cordis `4.1.0`，升级见[版本迁移说明](https://github.com/gentt1024/Cordis.NET/blob/main/docs/compatibility.zh.md)。若 Host 负责动态 CLR 插件加载与热替换，推荐实际运行于 `.NET 11`（见[选择 Host 运行时](https://github.com/gentt1024/Cordis.NET/blob/main/docs/clr-artifacts.zh.md#选择-host-运行时)）；下一开发基线计划全面迁移至 `net11.0`（尚未发布）。

## 按任务使用

- 加载静态注册模块并更新配置：[Composition 示例](https://github.com/gentt1024/Cordis.NET/blob/main/examples/Composition/Program.cs)。
- 通过现有 Profile 操作提供实时配置表单：[Settings 指南](https://github.com/gentt1024/Cordis.NET/blob/main/docs/settings.zh.md)。
- 声明 Remote Service、注册贡献并连接调用方：[Remote 编写指南](https://github.com/gentt1024/Cordis.NET/blob/main/docs/remote-authoring.zh.md)。
- 提取声明或生成独立 DTO 与客户端：[Typert 声明模型与独立客户端](https://github.com/gentt1024/Cordis.NET/blob/main/docs/typert-models.zh.md)。

C# 生成使用选定的 .NET SDK 与显式 STJ metadata，不需要 Node；浏览器作者编译使用单独的 Node 工具。

Profile bundle 可以在 `package.json` 中通过可选的 `dsh.bundle.platforms` 数组限定 Host 平台。平台名使用 `win32`、`darwin`、`linux` 等 Node 标记，`wsl` 表示运行在 WSL 中的 Linux Host。已保存但与当前 Host 不兼容的选择可从 `Profile.SkippedBundles` 查看。取消选择时，即使平台声明已更改或格式失效，也会检查该 bundle 是否提供受保护的管理条目。自定义包安装器可在保存新选择前调用 `PackageManifest.AssertBundlePlatform()`。

## 生命周期与支持范围

普通插件调用留在进程内。Remote 客户端、Registry、Gateway 和 Connection 复用应用 Context，Host 管理授权与连接生命周期。静态组合可用于 Native AOT，但所选 serializer 与后端形状须受支持，见[后端限制](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#生成后端支持范围)与[发行与源码状态](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#当前支持与发行状态)。Settings 使用数值表单 revision，完整配置哈希另用于源码一致性检查。

Cordis.NET 独立维护，不是 DeepSeek、Cordiverse 或 Microsoft 的官方项目。

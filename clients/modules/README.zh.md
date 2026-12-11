# Cordis.NET browser client modules

[English](https://github.com/gentt1024/Cordis.NET/blob/main/clients/modules/README.md) | 中文

使用固定 DSH 模块注册表与 Loader 加载浏览器插件 factory、协调 Entry 并管理 Cordis effect。页面提供渲染器和认证。浏览器及普通 C# 插件运行不需要 Node，源码构建和作者工具需要。

## 获取浏览器运行时

安装对应发行归档（待 `0.2.2-alpha.3` 正式发布后可用；当前已发布标签见 [GitHub Releases](https://github.com/gentt1024/Cordis.NET/releases)），供包 import 与声明使用：

```console
npm install https://github.com/gentt1024/Cordis.NET/releases/download/v0.2.2-alpha.3/cordis-net-client-modules-0.2.2-alpha.3.tgz
```

直接在浏览器加载时，将完整构建运行时目录放在 `/client-runtime` 等页面同源路径下，保留模块、声明与 `LICENSES.txt`。[ManagedApplication](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.zh.md) 展示原生 Host 制品映射。各预览版的运行时与作者工具归档均附在 [GitHub Releases](https://github.com/gentt1024/Cordis.NET/releases)（`0.2.2-alpha.3` 浏览器归档请与 `0.2.2-alpha.3` 的 `.NET 11` 包配对使用）。

自 Cordis.NET `0.2.2-alpha.1` 起，SDK 使用 DSH `0.2.2-rc.5` 的客户端包、Cordis `4.1.0`、Loader `1.1.0` 与 Cosmokit `1.9.0`（包含下文的 `ClientModuleRegistry`、`MapClientModuleAssets` 与 `require.asset`）。部署时复制整个运行时目录，包括共享的 `shared-*.mjs` 文件。插件得到与宿主页相同的 Context、Service 和 Slots 对象。浏览器启动时先装配模块解析器，再导入条目。Node 文件系统解析只适用于 Node 宿主。

npm 锁标识公开包，源码记录另列保留文件的 Git 修订与逐文件摘要。其中五份与上游源码逐字节一致；另外两份保留激活失败后的恢复行为，以及订阅者在通知中重入时本次发布的准入结果。[源码记录](vendor/provenance.json)

## 选择模块并提供包内图片

Host 可在所属 Cordis Context 内用已有 Loader 和部署解析器创建 `ClientModuleRegistry`。将 `_ => Task.FromResult(registry.Current)` 传给 `CordisManagement` 的 `clientModules` 参数。在所属 Context 内订阅 `registry.Changed` 并发出 `client-modules/changed`，已连接的页面会读取发布的图。Loader 条目变更时会重新选择来源。生产端写完已选包的浏览器制品后，调用 `RebuiltAsync(packageName)`。重建得到相同字节时不会发送通知。[可运行的 Host 和浏览器示例](https://github.com/gentt1024/Cordis.NET/tree/main/tests/fixtures/ClientReleaseBrowser)

包含树内的条目各自保留来源基址，多个条目选择同一来源时只贡献一行。一个来源失败时，其他健康来源仍可更新。图排序失败会保留上次完整图和已捕获的脚本。即使图排序失败，移除来源后也会撤回其图片路由。由 Host 显式选择浏览器包时，仍可使用 `ClientModuleCatalog.CaptureAsync`。

调用 `CordisManagement.MapClientModuleAssets(endpoints)` 可在 `/plugins/<package>/assets/<path>` 接受经授权的 GET 和 HEAD 请求。包须导出 `"./assets/*": "./lib/assets/*"`，并随包交付文件名含内容修订号的 PNG、JPEG、WebP 或 SVG。SDK 保留声明的首载批次，并提供上游工厂接口 `require.asset(reference)`，默认返回相对于文档的资源引用。若载体挂在其他基址，可向 `bootClientModules` 或 `inspectClientModule` 传入 `resolveAsset`。配套作者工具继续将 SVG、PNG 和 WebP 导入内联至工厂。

## 为 Loader 构建插件

按[作者工具教程](https://github.com/gentt1024/Cordis.NET/blob/main/clients/tools/README.zh.md)创建插件，生成 `client.js` 与 manifest。classic 注册脚本接收注册表的 `require`，其导出 `apply` 由 Loader 执行。DOM、监听与其他清理使用 `ctx.effect` 注册。此构建入口不支持包内动态分块；独立 `ClientArtifact` 消费者保留自身格式。

作者从 `@cordis-net/client-modules` 导入 `Context` 和 `Service`，共享页面的 Cordis 实例。external 请求按完整名称匹配，包括子路径；服务提供者依赖使用 `inject`。watch 时 Host 通过会话队列只消费成功 `client-built` 帧，捕获新 catalog 并发送模块变更通知，Host 管理 watcher 启动与退出。

## 将页面连接到 Host

Host 须在 `/remote` 提供生成式管理与通知贡献，在 `/cordis` 提供管理状态；运行时放在 `/client-runtime`。以下模块片段属于已有页面，页面提供 `renderConnection` 与 `renderProgress`，它不是完整页面外壳：

```js
import { bootClientModules, createManagementClient } from '/client-runtime/client.mjs'
import { createEvents } from '/client-runtime/events.mjs'
import { TypertConnection } from '/client-runtime/cordis-remote.mjs'

const modules = await bootClientModules({ graph: { rev: 'initial', entries: [], batches: [] } })
const connection = new TypertConnection(location.origin + '/remote')
const events = createEvents(modules.context, connection)
const management = createManagementClient({ baseUrl: '/cordis', modules, events })
management.connection.subscribe(() => renderConnection(management.connection.getSnapshot()))
management.subscribe(event => renderProgress(event))
```

`createManagementClient` 等待通知流就绪后读取完整状态与 graph，重连时也是如此。配置／模块通知使这些读取失效，安装状态／日志通知保留原始参数。短暂断线保留页面插件和草稿，通知不提供重放或序列缺口协议。

插件／包操作使用生成式 `/management` 模块。安装发送检查所得 `contentHash` 作为 `inspectedHash`，并带调用方自有 `requestId`。响应丢失后查询同 generation 的活动 `waitForInstall`，null 表示未知。fetch carrier 提供认证与 `If-Cordis-Generation`。原始配置修改要求已连接 generation，不会重放。`ManagementHttpError` 表示已知 HTTP 拒绝，`ManagementOutcomeUnknown` 表示修改结果未知。

实时表单使用生成式 Settings 模块，采用数值 revision、可省略 expected revision 和秘密存在 sidecar。完整配置保留独立哈希约束。见 [Settings](https://github.com/gentt1024/Cordis.NET/blob/main/docs/settings.zh.md)和[管理合同](https://github.com/gentt1024/Cordis.NET/blob/main/docs/management.zh.md)。

## 提供模块与 UI 贡献

`bootClientModules({ graph, staticModules, loadBundle })` 可使用外壳持有的模块对象。`staticModules` 按完整请求映射，包括显式声明的子路径；对象在插件撤销与重新加载间保持身份。SDK 模块默认提供，显式键优先。Cordis import 应使用 SDK 运行时实例。Host 通过 `ClientModuleCatalog.CaptureAsync(..., platformModules: names)` 声明匹配名称，catalog 记录名称，不序列化对象；未声明供应方会被拒绝。

可选 `loadBundle(url)` 必须在 resolve 前执行 classic-script 注册；默认使用上游 script-element 传输。可执行 URL 须同源并带有所声明 revision。见[外壳持有的模块](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.zh.md#外壳持有的客户端模块)。

`SlotCore` 提供通用贡献注册表，不附带 React 运行时；声明包含有许可记录的 React／CSS 类型依赖。通过 `@cordis-net/client-modules/slots` 导入并扩展 `SlotMap`。应用负责渲染与会话绑定，插件通过 `ctx.effect` 管理贡献 disposer。factory 所属样式在失败或撤销时释放，不接管外壳或嵌套 factory 样式。支持 SVG／PNG／WebP data URL 和 inline-slot 提示，提示不安装渲染器。

## 处理发行变化、恢复与退出

catalog 包含 `rev`、`entries`、`batches` 和可选 `release: { version, commit? }`。应用捕获 catalog 时提供 release 身份，仅改变该身份不改变制品 revision。`modules.releaseChange` 报告 `{ page, previous, host }`；`dismissRelease()` 只隐藏提示，不准入新 graph，外壳决定是否提供重载。解析或应用 graph 前，其版本和可选 commit 必须匹配启动 release。

初次启动拒绝 import 失败、激活错误和缺少服务的 Pending Entry，并释放 facade。后续同步报告失败并支持 retry。替换下载失败保留旧激活 Fiber；显式同步较早目标会加载该目标，retry 使用最新期望目标。这不自动回滚应用状态。成功替换提供者后会刷新导入它的消费者。

恢复管理握手时限、backoff、离线暂停和 `management.reconnect()`。失败握手释放自身尝试，读取响应取消，迟到回调不能发布就绪，恢复不重放写入。显式 `modules.disconnect()` 使待激活工作失效并撤销清单。页面退出时先关闭管理恢复，再在借用的模块 Context 释放前清理事件客户端和共享 Connection，同时释放 modules facade。

## 从源码构建

在仓库根目录使用 Node 和 `global.json` 固定的 SDK，构建会调用 .NET ClientAssets 生成器：

```sh
npm ci --prefix reference --ignore-scripts
npm ci --prefix clients/modules --ignore-scripts
node scripts/build-client-modules.mjs artifacts/client-modules
node scripts/verify-client-module-types.mjs artifacts/client-modules
```

源码与许可身份记录于 `vendor/provenance.json`；本地适配保留原始及本地摘要与原因。浏览器传输检查启动 `node scripts/client-modules-browser-host.mjs` 后，打开其打印地址的 `/shared`。注入传输检查为 `node scripts/verify-client-shared-modules.mjs`；Node 结果不代表浏览器结果，两者单独都不证明完整原生 Host 组合。

## 读取插件声明

含有 `inspectClientModule` 的构建可以在应用启动前读取一个受信客户端 factory 或 shell 模块的导出。传入 Host 的图、HTTP(S) 基准 URL、模块名，以及启动时使用的 shell externals。加载函数将实际产物的注册交给本次调用的回调。SDK 复用运行时的模块表与导出解包规则，无需挂载 Context 或设置页面全局注册对象。

```ts
const result = await inspectClientModule({
  graph, baseUrl, specifier, staticModules,
  loadBundle: (url, register) => loadTrustedArtifact(url, register),
})
const config = result.config
if ((config.status === 'schema' || config.status === 'portable') && config.portable.status === 'schema') {
  const { document, acceptsMissing, limitations } = config.portable
  consumeInputSchema(document, acceptsMissing, limitations)
}
```

示例中的 `loadTrustedArtifact` 由宿主提供。它执行选定的真实 factory 脚本，将脚本所用的 `__ModuleLoader__.load` 绑定到 `register`。shell 的静态导出可直接放入 `staticModules`。声明模块应独立于应用启动和 DOM 初始化。factory 求值和读取 Config getter 可能有副作用。返回值保留原始模块导出。缺少 Config 时返回 `absent`，不符合标准的声明返回 `unsupported`，导入或 getter 失败会抛出异常。导出 Standard Schema 校验器时，状态为 `schema`，校验器保存在 `config.schema`。向其他运行时传递声明时读取 `config.portable`。仅提供 Standard JSON Schema 输入转换器也可产生 draft 2020-12 文档，此时状态为 `portable`。JSON 值不能表示外层 config 是否可省略，因此转换器返回 `acceptsMissing: 'unknown'`。对 DSH 原生 Schemastery，将 app-boot 的 `isNativeConfigSchema`、`createConfigProjector` 和 `LOADER_EXPRESSION_SCHEMA` 作为 `nativeConfigProjection` 传入，即可保留上游定义、可省略性和限制。仅有校验器时返回 `portable.status === 'unsupported'`。.NET 宿主可通过 `IConfigurationSchemaProjectionResolver` 传递文档、可省略性及限制。

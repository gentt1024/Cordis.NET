# Cordis.NET browser client modules

English | [中文](https://github.com/gentt1024/Cordis.NET/blob/main/clients/modules/README.zh.md)

Load browser plugin factories, reconcile entries and manage their Cordis effects using the fixed DSH module registry and Loader. The page supplies its renderer and authentication. Running the browser or an ordinary C# plugin does not require Node; source builds and author tools do.

## Obtain the browser runtime

Install the matching release archive (`0.2.2-alpha.3` once published; see [GitHub Releases](https://github.com/gentt1024/Cordis.NET/releases) for currently published tags) for package imports and declarations:

```console
npm install https://github.com/gentt1024/Cordis.NET/releases/download/v0.2.2-alpha.3/cordis-net-client-modules-0.2.2-alpha.3.tgz
```

For direct browser loading, serve the complete built runtime directory at a same-origin path such as `/client-runtime`. Keep its modules, declarations and `LICENSES.txt` together. [ManagedApplication](https://github.com/gentt1024/Cordis.NET/blob/main/examples/ManagedApplication/README.md) shows native Host artifact mapping. Runtime and author-tool archives for each published preview are attached to [GitHub Releases](https://github.com/gentt1024/Cordis.NET/releases) (pair `0.2.2-alpha.3` browser archives with the `0.2.2-alpha.3` `.NET 11` packages).

Since Cordis.NET `0.2.2-alpha.1`, the SDK uses the DSH `0.2.2-rc.5` client packages with Cordis `4.1.0`, Loader `1.1.0`, and Cosmokit `1.9.0` (including `ClientModuleRegistry`, `MapClientModuleAssets`, and `require.asset` below). Serve the entire runtime directory, including its shared `shared-*.mjs` chunks. Plugins receive the same Context, Service and Slots objects as the host page. Browser boot supplies its module resolver before importing entries. Node filesystem resolution is available only in a Node host.

The npm lock identifies the published packages. The source record lists the Git revision and hashes for each file retained from upstream. Five match the upstream source exactly. The two adapted files preserve recovery after failed activation and the release decision when a subscriber reenters during notification. [Source provenance](vendor/provenance.json)

## Select modules and serve package images

A Host can construct `ClientModuleRegistry` in its owning Cordis Context with its existing Loader and deployment resolver. Pass `_ => Task.FromResult(registry.Current)` to the `clientModules` argument of `CordisManagement`. In the owning Context, subscribe to `registry.Changed` and emit `client-modules/changed` so connected pages read the published graph. Loader entry changes reconcile the selected sources. When a producer finishes writing a selected package's browser artifact, call `RebuiltAsync(packageName)`. An identical rebuild sends no notification. [Runnable Host and browser](https://github.com/gentt1024/Cordis.NET/tree/main/tests/fixtures/ClientReleaseBrowser)

Entries in included trees retain their own source base. Several entries selecting the same source contribute one row. A healthy sibling can update if another source fails. An ordering failure preserves the last complete graph and its captured scripts. Withdrawing a source revokes its live image route even if graph ordering fails. Hosts with an explicit browser roster can continue to use `ClientModuleCatalog.CaptureAsync`.

`CordisManagement.MapClientModuleAssets(endpoints)` opts a Host into authorized GET and HEAD requests at `/plugins/<package>/assets/<path>`. A package must export `"./assets/*": "./lib/assets/*"` and ship its referenced files with content revisions in their names. PNG, JPEG, WebP and SVG are supported. The SDK preserves declared initial batches and exposes the upstream factory's `require.asset(reference)`. Its default returns the document-relative reference. A carrier under a different base path can supply `resolveAsset` to `bootClientModules` or `inspectClientModule`. The bundled author tool continues to inline its SVG, PNG and WebP imports.

## Build a plugin for the Loader

Follow the [author-tool tutorial](https://github.com/gentt1024/Cordis.NET/blob/main/clients/tools/README.md) to create a plugin and produce `client.js` with its manifest. The classic registration script receives the registry's `require`, and its exported `apply` runs through the Loader. Register DOM, listeners and other cleanup with `ctx.effect`. Package-local dynamic chunks are unsupported by this build entry; independent `ClientArtifact` consumers retain their separate format.

Authors import `Context` and `Service` from `@cordis-net/client-modules` to share the page's Cordis instance. External requests match exactly, including subpaths; service-provider dependencies use `inject`. For watch, the Host consumes only successful `client-built` frames through its session queue, captures a new catalog and sends the module-change notification. The Host owns watcher startup and shutdown.

## Connect a page to its Host

The Host must expose generated management and notification contributions through `/remote`, with management state at `/cordis`. Serve the runtime at `/client-runtime`. The following module fragment belongs inside a page that supplies `renderConnection` and `renderProgress`; it is not an entire page shell:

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

`createManagementClient` waits for the notification stream's readiness before reading full state and graph, including on reconnection. Configuration/module notifications invalidate these reads, and installation state/log notifications retain their arguments. Transient connection loss preserves page plugins and drafts. Notifications provide no replay or sequence-gap protocol.

Use the generated `/management` module for plugin/package operations. Installation sends the inspection's `contentHash` as `inspectedHash` and a caller-owned `requestId`. After losing a response, query that generation's active `waitForInstall`; null means unknown. The fetch carrier supplies authentication and `If-Cordis-Generation`. Raw configuration mutations require the connected generation and are never replayed. `ManagementHttpError` is a known HTTP refusal; `ManagementOutcomeUnknown` means the mutation outcome is unknown.

Use the generated Settings module for live forms with numeric revisions, optional expected revisions and secret-presence sidecars. Full configuration retains its separate hash fence. See [Settings](https://github.com/gentt1024/Cordis.NET/blob/main/docs/settings.md) and the [management contract](https://github.com/gentt1024/Cordis.NET/blob/main/docs/management.md).

## Supply modules and UI contributions

`bootClientModules({ graph, staticModules, loadBundle })` can use shell-owned module objects. `staticModules` keys are exact requests, including explicitly declared subpaths. Objects keep their identity across plugin withdrawal and reload. SDK modules are defaults, and explicit keys take precedence. Keep Cordis imports on the SDK runtime instance. The Host declares matching names through `ClientModuleCatalog.CaptureAsync(..., platformModules: names)`; names, not objects, enter the catalog. Undeclared suppliers are refused.

An optional `loadBundle(url)` must execute classic-script registration before resolving. The default uses the upstream script-element transport. Executable URLs must be same-origin and identify their declared revision. See [shell-owned modules](https://github.com/gentt1024/Cordis.NET/blob/main/docs/development.md#shell-owned-client-modules).

`SlotCore` supplies the generic contribution registry without a React runtime. Its declarations include licensed React/CSS type dependencies. Import and augment `SlotMap` through `@cordis-net/client-modules/slots`. The application owns rendering and session binding; a plugin owns its contribution disposer through `ctx.effect`. Factory-owned styles are released on failure or withdrawal without taking ownership of shell or nested-factory styles. SVG/PNG/WebP data URLs and inline-slot hints are supported; hints do not install a renderer.

## Handle release changes, recovery and shutdown

Catalogs contain `rev`, `entries`, `batches` and optional `release: { version, commit? }`. The application supplies release identity when capturing the catalog; changing it alone does not change artifact revisions. `modules.releaseChange` reports `{ page, previous, host }`. `dismissRelease()` hides the notice without admitting the new graph; the shell chooses whether to offer a reload. Version and optional commit must match the boot release before a graph is parsed or applied.

Initial bootstrap refuses failed imports, activation errors and missing-service Pending entries and releases its facade. Later synchronization reports failures and supports retry. A replacement download failure retains the old active Fiber. Explicitly syncing an earlier target loads that target; retry uses the latest desired target. This is not automatic rollback of application state. Successful provider replacement refreshes importing consumers.

Recovery owns handshake deadlines, backoff, offline suspension and `management.reconnect()`. Failed handshakes release their attempt, read cancellation is honored and late callbacks cannot publish readiness. Recovery never replays writes. Explicit `modules.disconnect()` invalidates pending activation and withdraws the roster. On page teardown, close management recovery, then dispose the event client and shared Connection before their borrowed module Context. Dispose the modules facade as well.

## Build from source

From the repository root, use Node and the SDK pinned in `global.json`; the build invokes the .NET ClientAssets generator:

```sh
npm ci --prefix reference --ignore-scripts
npm ci --prefix clients/modules --ignore-scripts
node scripts/build-client-modules.mjs artifacts/client-modules
node scripts/verify-client-module-types.mjs artifacts/client-modules
```

Source and license identities are recorded in `vendor/provenance.json`. Adapted files retain original and local hashes with reasons. For the browser transport check, start `node scripts/client-modules-browser-host.mjs` and open its printed origin at `/shared`. The injected-transport check is `node scripts/verify-client-shared-modules.mjs`; a Node result is not a browser result, and neither alone proves complete native Host composition.

## Inspect a plugin declaration

A build containing `inspectClientModule` can inspect one trusted client factory or shell export before application startup. Provide the Host graph, its HTTP(S) base URL, the module specifier and the same shell externals as boot. Supply a transport that delivers the real artifact's registration to the callback for this call. The SDK uses its normal module table and export unwrapping without mounting a Context. There is no page-global registration to install or restore.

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

Here `loadTrustedArtifact` belongs to the host and executes the selected factory script with `__ModuleLoader__.load` bound to `register`. Static shell exports can be supplied directly in `staticModules`. Keep declaration modules independent of application startup and DOM setup. Factory execution and reading Config getters can have effects. The inspector returns the original module exports. A missing Config is `absent`, a non-standard Config is `unsupported`, and import or getter failures reject the call. An exported Standard Schema validator is available as `config.schema` when the status is `schema`. To transfer a declaration to another runtime, read `config.portable`. A Standard JSON Schema input converter can provide a draft 2020-12 document even if the declaration has no validator (status `portable`). JSON values alone do not specify whether the outer config may be omitted, so the converter reports `acceptsMissing: 'unknown'`. For native DSH Schemastery, pass the app-boot exports `isNativeConfigSchema`, `createConfigProjector` and `LOADER_EXPRESSION_SCHEMA` together in `nativeConfigProjection`. This preserves the upstream declaration's definitions, omission decision and limitations. A validator without either projection reports `portable.status === 'unsupported'`. A .NET host can supply the document, omission decision and limitations through `IConfigurationSchemaProjectionResolver`.

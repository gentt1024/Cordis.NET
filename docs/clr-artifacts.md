# Install and replace CLR plugin artifacts

English | [中文](clr-artifacts.zh.md)

Load complete stable artifacts directly, preserve their shared contracts, and retire them through their owners. Starting another process or collectible AssemblyLoadContext does not require another bundle copy. Dynamic CLR loading requires an ordinary .NET runtime.

**Unreleased.** Authors reference `Cordis.NET.Clr`; its build assets generate Complete with the author’s SDK. A prepared module runs with the runtime and dependencies declared by the product. Hosts using the acquisition, project evaluation or completed-build subscription APIs below also reference the matching `Cordis.NET.Clr.Toolchain` and recompile.

## Choose a Host runtime

<a id="choose-a-development-host-runtime"></a>

Cordis.NET `0.2.2-alpha.3` (current source) targets **`.NET 11`** exclusively—built with SDK `11.0.100` (C# 14) and delivering single-target `net11.0` packages and tools with no `net10.0` multi-targeting. Consumer Hosts and plugins using `0.2.2-alpha.3` must target `<TargetFramework>net11.0</TargetFramework>` and run on a `.NET 11` runtime (`net10.0` projects reject `0.2.2-alpha.3` packages at restore with `NU1202`).

- **Why `.NET 11` is the baseline:** Long-lived Hosts that dynamically load and hot-replace CLR plugins depend on reliable collectible `AssemblyLoadContext` reclamation. On `.NET 10`, `TypeDescriptor`'s static cache could retain collectible types and block old-generation assembly reclamation ([dotnet/runtime#30656](https://github.com/dotnet/runtime/issues/30656)); `.NET 11` fixes that cache root retention ([dotnet/runtime#114619](https://github.com/dotnet/runtime/pull/114619)). Confirm the active runtime at startup with `System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription` (expect `.NET 11.x`) or `Environment.Version`.
- **Unload and deletion boundaries remain separate on `.NET 11`:** `.NET 11` does not guarantee that every `AssemblyLoadContext` will collect: retained managed references (delegates, `Type` references, active tasks, or event subscriptions) keep an `AssemblyLoadContext` alive and block GC collection. Separately, OS file handles (such as open Windows handles) can prevent physical deletion of shadow or retained files even after the weak context is collected. Observe the unload request, the weak context, and physical deletion independently.
- **Historical `0.2.2-alpha.1` (`.NET 10`) compatibility:** Published `0.2.2-alpha.1` (built with SDK `10.0.114`) shipped `net10.0` packages consumable by both `net10.0` and `net11.0` Hosts. Consumers remaining on `0.2.2-alpha.1` should prefer targeting `<TargetFramework>net11.0</TargetFramework>` for dynamic CLR hot replacement; for an existing `net10.0` Host executable, `RollForward=Major` still selects `.NET 10` whenever `.NET 10` is installed (falling back to `.NET 11` only when `.NET 10` is absent), whereas `RollForward=LatestMajor` selects the highest installed major runtime in a controlled environment. See the [v0.2.2-alpha.1 documentation](https://github.com/gentt1024/Cordis.NET/blob/v0.2.2-alpha.1/docs/clr-artifacts.md) when staying on `0.2.2-alpha.1`.

Choose plugins and shared contracts compatible with the Host, and build source plugins with a supported SDK. For a long-lived development Host, bound the number and total bytes of pending shadows before preparing a replacement. When the budget is exhausted, keep serving the current implementation and report the oldest pending directory and its unload state. Retry cleanup after releasing known owners. An explicitly requested GC during an idle development window can help diagnose retention and incurs process-wide pauses. Physical cleanup has no guaranteed deadline.

## Run a plugin from its source tree

Use the development version of Cordis.NET.Clr. Place `cordis.plugin.json` next to the entry project. A root containing several projects declares its relative entry `project` in that file. An entry project below the root sets `CordisLocalPluginRoot` to the root. Select one target framework for the entry project.

Run `dotnet build -c Debug` or select the same configuration in your IDE. The completion target collects the SDK runtime files, any external PDB produced by the SDK, the deps file, private dependencies, model and declared Web output. Include other assets with `CordisLocalFile` and a relative `TargetPath`. List required producer targets in `CordisLocalOutputDependsOn` so a failed producer prevents publication. A pure CLR project needs only the .NET SDK.

An unchanged build hashes the SDK-selected inputs and verifies the retained bundle before reusing it. It leaves the completion pointer in place and copies files only for a new content identity. If the retained directory is damaged, stop all consumers of that directory, remove the damaged generation, and rebuild the same configuration to recreate it. The .NET SDK runs completion inside MSBuild. Desktop Visual Studio MSBuild invokes the same completion tool through `dotnet`.

Use `ClrLocalProject.QueryAsync(root, configuration)` to obtain the package ID, entry project and framework without building. Its `ResolveOutput()` verifies the last completed output for that configuration. MSBuild callers can query `CordisGetLocalOutput`. Missing or damaged output produces a diagnostic. Module completion has project scope. A launcher must check the exit status of its entire build before starting. A custom target scheduled after module completion can still fail after the module pointer has advanced.

**Unreleased.** A relative source passed to the CLI is located from the caller’s current directory. Online registration locates it from the Host policy workspace. Both save the link relative to the directory containing the profile’s `package.json`, using `/` separators. For example, sibling directories `profile/` and `plugin/` produce `link:../plugin`. Online registration stores the entry project relative to that source and retains the configuration. After copying or cloning, grant access to the new physical location and build it there. Absolute links, including existing registrations, continue to select their fixed location. To make one portable, remove it and register it by relative path.

## Adopt a completed build in a running profile

Give the launch its local route table and the preparation callback:

```csharp
var launch = new ProfileLaunch(profile, home, [], installed, toolchain.Bundles)
{
    PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync
};
```

After a successful `dotnet build` of the same linked project and configuration, call `await session.RefreshAsync()`. Read the result for pending modules and inspect the active entries. A Fiber retains its original `Registration` even after Registry removal, so the session can associate a cleanup error with the implementation that owned it. The refresh checks the selected output and current authorization, stops the affected managed instances, publishes the route, then applies the new composition. If an owned cleanup failed, or publishing routes failed after retirement began, the session reports the error and requires a restart. Once route publication succeeds, an activation error belongs to the new generation (and follows the `Failed` Fiber contract without re-applying the same failing build on repeated notifications). Fix the project, build (or restore the previous healthy completed output), and refresh again. A foreign live instance or a different source root can require a Host restart. File watching of the profile alone does not watch local build outputs.

To automatically adopt completed builds in a development Host (opt-in; off by default), also set `GetLocalBuildPointersAsync = toolchain.GetLocalBuildPointersAsync` on the launch alongside `PreparePackageRoutesAsync` and `LocalSourcePolicy`, and start the session with `enableHmr: true`:

```csharp
var launch = new ProfileLaunch(profile, home, [], installed, toolchain.Bundles)
{
    PreparePackageRoutesAsync = toolchain.PrepareProfileRoutesAsync,
    GetLocalBuildPointersAsync = toolchain.GetLocalBuildPointersAsync
};
```

Setting `GetLocalBuildPointersAsync` without `PreparePackageRoutesAsync` throws `ArgumentException`, and a Host without a `LocalSourcePolicy` observes no build pointers. Each selected, authorized link watches only its exact `current` completion pointer (using a single source-root watch handle on Windows so `obj` directory renames remain allowed, and exact/parent watches on Unix); the Host never scans the full source tree or compiles C# itself. A filesystem event only hints the existing serialized profile queue to re-read `current` and re-verify current selection, `LocalSourcePolicy` authorization, path, and complete content identity before retiring live instances. Each plugin publishes independently with no solution-wide atomic guarantee: unchanged builds keep the existing Fiber, failed compiles or damaged receipts preserve the running implementation, and consecutive builds during reconciliation coalesce to the latest successful `current`. Removing a link, changing configuration, revoking policy, or disposing the session removes the watch. If the source root is replaced, an OS notification is lost, or policy changes require an immediate recheck, call `RefreshAsync()` to re-evaluate selection and rearm watches. Explicit `RefreshAsync()` continues to work whether local-build watching is enabled or disabled.

Use `ClrModuleResolver.ReplaceAsync` with `Loader.ReplacePluginsAsync` when replacing code explicitly within one CLR bundle. That operation prepares the export group and attempts to restore the prior implementation and raw configuration on activation failure. Arbitrary HMR callbacks for separate bundles have independent results.

## Register a local source through a running Host

Use this path for a trusted development workspace. Open the profile with the `DotnetPluginToolchain.OpenForRunAsync` overload taking a `LocalSourcePolicy`. Pass that toolchain to the management service and use `PluginManager.LocalSourceSubject` to map its authenticated caller to a stable principal. The policy workspace anchors relative input. Absolute input must also be inside that workspace. A policy can automatically admit an exclusively controlled root or decide for each exact project. The default Host exposes no online local-source authority.

For the standard ASP.NET mount, set `CordisManagement.LocalSourceSubject` before calling `MountPluginManagerAsync`. Map the authenticated HTTP principal to its stable identifier and return null when it has none. An unset mapper keeps local-source operations disabled. Operation authorization and the generation check still apply.

| Host decision | Information available |
| --- | --- |
| Read | Principal, profile, source root and requested configuration, before source content is opened. This decision also controls disclosure of saved locations. |
| Evaluate | Exact selected project and configuration, before MSBuild starts. Project ID and target framework become available afterward. |
| Register | Evaluated identity, selected output directory and receipt identity, or the absence of a successful build. |
| Activate | The selected complete output for the Host configuration. Reopen and refresh run under the Host identity (null subject) and consult current policy. |

Call `inspectLocalSource` with the source and configuration. Use its `inspectionId` in `registerLocalSource` with the same request, a new `requestId` and the desired `enabled` value. The inspection binds the principal, profile revision, project, configuration, evaluated identity and selected output to this Host lifetime. After a conflict, inspect again. A source awaiting its first build can be registered disabled. Build normally and enable it afterward. A damaged receipt is an error. Read the returned persistent selection and application outcome separately; a saved code change can require restart. The application outcome describes this request. A later file-watcher refresh can change the live entries. Query them again when reconnecting. Removal keeps the checkout.

On a lost reply, call `waitForLocalSource` under the same identity. A null result indicates there is no matching active request. Read `readRegisteredLocalSource` for the durable source and `listPlugins` for running state before deciding what to do. `cancelLocalSource` can stop preparation; once committing starts it may report too late.

The Host chooses the dotnet executable and query arguments. `-noAutoResponse` excludes automatic response files; MSBuild still evaluates project imports, property functions and SDK settings with the Host account's permissions. Trust the writers of these inputs and outputs before granting Evaluate or Activate. A receipt checks the consumed bytes. A saved link identifies a choice to reauthorize. Shared workspaces with untrusted writers require an independently controlled snapshot or execution environment. [Microsoft MSBuild security guidance](https://learn.microsoft.com/visualstudio/msbuild/msbuild-security-best-practices)

## Prepare the package and Host

<a id="standard-package-workflow"></a>

Build a normal plugin NuGet package with `cordis.plugin.json`, private dependencies, resources and any Worker assets. Keep application data outside the code directory. Use the selected .NET SDK for preparation and explicit feeds containing the complete dependency set. [ManagedPlugin](../examples/ManagedPlugin/README.md) and [ManagedApplication](../examples/ManagedApplication/README.md) provide the package and Host.

Create `ClrModuleResolver(sharedContracts: [...])`, passing the Host's exact additional contract assemblies, then `DotnetPluginToolchain(profileDirectory, resolver, sources)`. Supply `toolchain.Bundles` as `ProfileLaunch.LocalBundles` and use `session.ConfigurationOperations`. The toolchain owns acquisition, preparation, file receipts, publication and retained directories; the application owns source selection, build approval and business readiness.

**Unreleased.** For a private feed, call `toolchain.UseNuGetSettings(NuGet.Configuration.Settings.LoadDefaultSettings(trustedApplicationDirectory), trustedApplicationDirectory)` once before serving requests. The Host controls this hierarchy and continues to approve endpoints. NuGet supplies the source names, credentials, disabled state and most-specific mappings. Use HTTPS and one unambiguous enabled source per approved endpoint. The original Host entry point remains anonymous. The CLI uses the calling user's working-directory hierarchy and accepts enabled source names with `--source`. SDK restore can use credentials stored in the trusted configuration or the standard `NuGetPackageSourceCredentials_{name}` variable of an admitted source. Arbitrary environment variables referenced by a configuration macro are outside the restore child's allowlist. To reuse a trusted, populated NuGet packages directory across graphs, explicitly admit it as a local source and include it in the applicable mappings. Each graph keeps its own restore and output directories. When the policy requires a signed package, a Unix Host must enable NuGet signature verification (`DOTNET_NUGET_SIGNATURE_VERIFICATION=true`) for in-process extraction. Preparation refuses to seed the root when NuGet cannot verify it.

Pass the same fully qualified directory to native discovery and SDK restore, including its trailing separator if present. A configuration file in that directory is optional. The ordered configuration paths must still match before restore. The single-argument overload remains available for file-backed settings whose hierarchy can be reproduced.

On Windows, alternate case spellings of an existing path must identify a unique entry at each differing component. Use the configured spelling for case-colliding names and UNC share roots. Local trailing directory separators do not change the feed. On other platforms, use the exact configured path case. URL paths and queries preserve case.

Selecting an HTTP feed explicitly fails. During default discovery the CLI keeps the full native mapping, excludes HTTP from restore, and refuses acquisition when a winning mapping for a required package includes HTTP. Without mapping, choose a secure source explicitly or supply a dependency-free local archive. With mapping enabled, an explicit archive supplies the expected root bytes. The SDK restores from admitted mapped feeds and Cordis compares the resulting root with the selected file before requesting build approval. Selecting a file grants no access to neighboring archives.

Development Hosts restore NuGet.Client through `Cordis.NET.Clr.Toolchain`. Interactive credential providers, client certificates and the full signature trust chain remain unqualified. A separate publish process retains the OS user's file permissions.

Inspection identifies the archive bytes. Preparation verifies the selected root before executing approved package targets with `publish --no-restore`. Transitive targets share this approval. Build processes receive no acquisition-only credential environment. Code running as the same OS user can still read that user's files. Named credentials are covered; provider sign-in and client certificates need separate qualification.


## Install, publish and start

1. Call InstallPackageAsync with an exact version and explicit build approval. Preparation performs the SDK deployment publish once into independent `.cordis/work` output. It writes the plugin's deployment dependency manifest under its own DLL basename for AssemblyDependencyResolver. A product wrapper may finish its metadata before returning the prepared package.
2. Toolchain publication moves that complete output into `.cordis/packages/<name>/<version>`, records the file set and SHA256 hashes in adjacent `.<version>.files.json`, then verifies and registers it. The receipt is outside the artifact tree; existing version directories and receipts are not overwritten. Admission and complete prepared/published tree comparison remain part of installation.
3. Startup verifies the receipt and identity before code registration, then loads the stable directory directly and reuses its module lease. Repeated processes verify, but do not recopy it. Missing, incomplete or modified deployments fail without rewriting the receipt.

Receipts detect changes at verification points. They are not publisher authentication or a hostile-filesystem sandbox. For external directories managed outside the toolchain, the deployment owner must supply complete stable files through the low-level resolver API; installed-package startup still requires its own receipt.

## Upgrade, remove and reinstall

An installed profile-owned upgrade prepares and saves the new exact version, then reports `restart-required`. The current process retains its old code route and normal configuration edits still target that implementation. Watched selection can enable or disable it before restart. Restart reads the saved version; a failed startup does not automatically restore the previous version. Same-version repeat installation and replacement of installation-owned packages remain refused.

RemovePackageAsync deselects the package, settles owned Fibers, and removes its profile dependency and resolver reference. Before changing selection, GetLoadedModulesAsync uses the registered export names to read the resolver’s loaded imports. A missing or damaged manifest cannot hide an active import. Withdrawal still checks the registered artifact and its receipt. Direct or foreign Fibers produce `restart-required` with `unmanaged-plugin`. Toolchain wrappers must forward this query and GetRetainedDirectories. If persistence fails after withdrawal, removal can be retried to finish the dependency edit.

Reinstallation after removal can load a new dependency closure in the same session. Same-version reuse requires a valid receipt and identical complete prepared content; another valid tree is `package-moved`, and corruption remains a failure. Retained files alone do not permit re-enable. Do not alter an installed tree to force equality.

Logical removal preserves bytes for retained references, delayed loads, Workers and other processes. PackageChange.Residuals reports retained versions, including an old live version and a version waiting for restart. It does not report physical deletion.

## Restore packages from a mixed profile

**Unreleased.** In a mixed profile, `cordis plugin --profile P install ID` prepares one declared NuGet root. Use `install --packages-only` to prepare all declared NuGet roots and save their graph selections together. Both forms leave local projects unevaluated. Naming a link in this scope gives an error. A failed preparation leaves the saved profile and its patch unchanged; successfully prepared files can be reused on retry. Plain `install` retains its existing whole-profile behavior. Package source admission, build approval and restore graph checks apply to each selected root. For a strict first restore with the owner's lock, use `install ID --lock-file FILE`. These operations do not activate running plugins.

## First restore from an owner's lock

**Unreleased.** Ship the profile's `package.json` with its dependency declaration and `dsh.profile.restore` identity. For each NuGet root, copy the original `restore/packages.lock.json` from that selected graph under `.cordis/nuget/<lowercase-id>/<graph>/`. Keep its exact bytes. The owner can choose the delivery filename.

```sh
cordis plugin --profile ./profile --source Trusted --allow-build Example.Tools@1.2.3 install Example.Tools --lock-file ./locks/Example.Tools.json
```

On a fresh machine this command verifies the declaration and lock against the saved graph, then runs NuGet in locked mode. Run it once per root. It materializes local assets, receipts and output for the named root and leaves all profile selections alone. The equivalent API is `RestoreProfilePackageFromLockAsync`. Source admission, mapping and SDK build approval still apply. A missing package, changed content or incompatible restore target fails the operation. A matching retained output can be reused. The graph identifies the locked resolution; the consuming machine builds the output and the Host decides whether to run it.

## Delete retained files offline

For local project builds, the workspace owner can remove superseded content directories after all consumers and builds using that output root have stopped. Read the selected configuration’s `current` pointer and keep that generation. A profile withdrawal or an ALC unload observation from one Host cannot establish that a shared directory is idle. The following command applies to installed profile-owned artifacts.

Stop every Host, Worker and other consumer first. Then call `DotnetPluginToolchain.DeleteRetainedArtifactAsync(profileDirectory, name, version)` or use the CLI:

```console
cordis delete-retained <profile> <name> <exact-version-or-graph>
```

A profile referencing the exact version refuses deletion; the CLI also refuses a running standard CLI host. The API holds the existing `package.json.cordis-lock` writer lock while checking references and deleting, and refuses a conflicting coordinated writer. Invalid or unreadable manifests leave the artifact unchanged. The deployment owner must exclude external consumers and writers that ignore this protocol. A failure reports the remaining path; there is no automatic scan or GC-triggered deletion.

## Replace implementation code during development

<a id="development-and-implementation-hmr"></a>

Publish a complete directory for each code revision and keep prior output unchanged while consumers use it. Register a ClrModuleDefinition, then ReplaceAsync with the Loader replacement callback. [CLR Probes](../examples/Probes.Clr/Program.cs) uses distinct prepared V1 and V2 directories.

LoadMode defaults to StableDirectory. Select ShadowCopy only for an external development directory that must later be rebuilt in place. Finish and quiesce the entire build before preparation; copying cannot snapshot an active build. Source and copy must not overlap, and the bundle includes private/native dependencies, Workers and resources.

ClrUnloadObservation.LoadDirectory identifies the retiring instance. ShadowDirectory is null for stable loading, and TryDeleteShadow never deletes the stable source. Delete an explicit copy only after all consumers stop; managed collection does not prove that precondition. Native locks can delay deletion. Business retirement, activation, unload request, collection and deletion are separate; production does not force GC. Separate ALCs do not guarantee independent native static state.

## Inspect the prepared replacement

Use admitCandidate to inspect the actual contract before withdrawal. The optional callback receives registered names including aliases and inactive exports. The Remote extraction factory returns null for entries without `ITypertArtifactProvider`. Aliases of one entry share the module, plugin and contribution cached by that generation. Ordinary resolver reads still see the published generation.

This integration fragment shows the successful switch path. The resolver, Loader, Typert loader (`artifacts`), prepared replacement definitions and affected exact Loader request names must already exist:

```csharp
await resolver.ReplaceAsync(
    replacements,
    switchFibers: async pairs =>
    {
        await artifacts.SuspendAsync(affectedRequests);
        await loader.ReplacePluginsAsync(pairs);
    },
    admitCandidate: candidate =>
    {
        foreach (var name in candidate.Specifiers)
            if (candidate.GetOrCreateExportFacet<TypertContribution>(
                    name, ModuleExportTypertArtifactResolver.ExtractContribution) is { } contribution)
                CheckApplicationContract(contribution);
        return ValueTask.CompletedTask;
    },
    cancellationToken: cancellationToken);
await artifacts.ResumeAsync(affectedRequests);
```

CheckApplicationContract is application policy. Read an invocation's result codec ResultSchema for output, with its normal lazy projection/diagnostic behavior. Copy JSON Schema and strings for long-term retention instead of keeping plugins, codecs, delegates or Types.

Admission failure or pre-switch cancellation retires the candidate and keeps old mappings. A switching failure requires checking the existing recovery result: resume affected contracts only after confirmed commit or successful recovery, and retain the original failure. The snippet does not implement that application failure branch. The view closes when admission ends; already captured CLR objects remain valid objects. Factories and schema preparation execute trusted author code and their side effects are outside rollback. Installed-package upgrades still use restart, not this development replacement path.

## Run the CLR replacement example

The [CLR console host](../examples/Probes.Clr/Program.cs) references only the shared contracts and `Cordis.Clr`. It loads the same provider source from two prepared fixture bundles with no static reference to `Probes.Plugin`:

```console
dotnet build tests/fixtures/ProbeV1/ProbeV1.csproj -c Release
dotnet build tests/fixtures/ProbeV2/ProbeV2.csproj -c Release
dotnet run --project examples/Probes.Clr/Probes.Clr.csproj -c Release -- tests/fixtures/ProbeV1/bin/Release/net11.0 tests/fixtures/ProbeV2/bin/Release/net11.0
```

The host passes its exact contract assembly to `ClrModuleResolver`, loads V1, activates two consumers, replaces V1 with V2, and verifies both consumers reacquire caller-bound views. Exit code zero confirms contribution checks, lifecycle cleanup, and unload requests; collection may remain pending.

## Multiple CLR entries in one author package

Keep the single-entry `assembly` and `entryType` fields in `cordis.plugin.json`. An optional `exports` object declares additional explicit subpaths in that assembly, as in the [independent multi-entry fixture](../tests/fixtures/ClrMultiEntry/Plugin.cs):

```json
{
  "assembly": "IndependentMultiEntry.dll",
  "entryType": "IndependentMultiEntry.First",
  "exports": {
    "./second": "IndependentMultiEntry.Second"
  }
}
```

`DotnetPluginToolchain` registers the package root as `nuget:independentmultientry` and the additional entry as `nuget:independentmultientry/second`. Single-entry authors need no empty export table. Module selection and Cordis service `Provide` remain separate operations.

`ClrModuleResolver` loads exports with the same normalized bundle directory in one collectible `AssemblyLoadContext`. `StableDirectory` loads retained files in place; explicit `ShadowCopy` shares one development copy. All entries of a loaded bundle must use the same mode. Aliases of the same assembly/entry type reuse the plugin instance; different entry types retain separate plugins. Removing one resolver lease preserves other exports; the final lease requests bundle unload. Stop the relevant Fibers before removing their resolver mappings.

The resolver shares Core and Clr.Abstractions by default. A Remote Host passes `CordisRemote.SharedContracts` to also share Scope and Remote.Abstractions. Pass other exact host contract assemblies through `sharedContracts`; private plugin dependencies stay in the bundle. Explicit resolver registrations can also select different main assemblies under one bundle directory: each contributes its dependency resolver, byte-identical copies reuse one dependency, and conflicting binaries for the same dependency name are refused before factory execution (see the [multi-assembly fixture](../tests/fixtures/ClrMultiAssembly/Consumer.cs)).

Replace a bundle containing distinct exports with the dictionary overload of `ClrModuleResolver.ReplaceAsync`, supplying every registered request (including unloaded exports and aliases). Callbacks receive `IReadOnlyList<ModuleReplacement>` (`Previous` and `Replacement`), allowing different imports that shared an old plugin to split into distinct successors. `Entry.Module` tracks the import backing each entry; changing a name mapping does not rewrite it until replacement or re-enablement. Holding a `ResolvedModule` retains its exported plugin, so release caller-owned references before expecting collectible unload.

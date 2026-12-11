using Cordis.Loading;
using Cordis;

namespace Cordis.Application;

/// <summary>
/// A profile entry's configured enablement, runtime state and management address.
/// </summary>
/// <param name="EntryId">The mounted entry's runtime address.</param>
/// <param name="ModuleName">The module selected by the entry.</param>
/// <param name="Enabled">Configured enablement; this does not guarantee activation.</param>
/// <param name="PatchId">The unambiguous profile patch address, or null when the entry cannot be managed.</param>
/// <param name="ReadOnlyReason">The reason mutations are refused, or null for a manageable entry.</param>
/// <param name="State">Current fiber state, or null when no fiber is mounted.</param>
public sealed record PluginConfigurationInfo(
    string EntryId,
    string ModuleName,
    bool Enabled,
    string? PatchId,
    string? ReadOnlyReason,
    FiberState? State);

/// <summary>
/// An inserted bundle row and its mounted entry, if one can be identified.
/// </summary>
/// <param name="RowId">The row's patch address.</param>
/// <param name="ModuleName">The module declared by the row.</param>
/// <param name="EntryId">The current mounted entry mapping, or null when unavailable.</param>
public sealed record BundleConfigurationRow(string RowId, string ModuleName, string? EntryId);

/// <summary>
/// Bundle selection, installation and management diagnostics for the current profile.
/// </summary>
/// <param name="Name">The bundle package name.</param>
/// <param name="Version">Declared package version, when available.</param>
/// <param name="Description">Package description, when available.</param>
/// <param name="Enabled">Whether the profile selects the bundle.</param>
/// <param name="Installed">Whether the profile declares the package dependency.</param>
/// <param name="Optional">Whether the host marks this bundle as optional in inventory.</param>
/// <param name="Removable">Whether this profile permits dependency removal or deselection of an uninstalled bundle.</param>
/// <param name="ReadOnlyReason">The reason management is refused, or null.</param>
/// <param name="Error">Bundle loading failure text, or null.</param>
/// <param name="Rows">Inserted rows and their runtime mappings.</param>
/// <param name="Overrides">Patch addresses overridden by this bundle.</param>
public sealed record BundleConfigurationInfo(
    string Name,
    string? Version,
    string? Description,
    bool Enabled,
    bool Installed,
    bool Optional,
    bool Removable,
    string? ReadOnlyReason,
    string? Error,
    IReadOnlyList<BundleConfigurationRow> Rows,
    IReadOnlyList<string> Overrides);

/// <summary>
/// The persistence and application outcomes of one management operation.
/// </summary>
/// <param name="Changed">Whether profile manifest, patch or compatibility bytes changed; this is separate from runtime application.</param>
/// <param name="Application">Application outcome: applied, restart-required, overridden or failed.</param>
/// <param name="Target">The affected entry, bundle or exact compatibility package/version identity.</param>
/// <param name="Enabled">The requested enablement state.</param>
/// <param name="Error">Stable failure code, if any.</param>
/// <param name="Diagnostic">Primary failure text, if available.</param>
/// <param name="Warnings">Entry diagnostics produced by auditing the operation.</param>
public sealed record ConfigurationChange(
    bool Changed,
    string Application,
    string Target,
    bool Enabled,
    string? Error = null,
    string? Diagnostic = null,
    IReadOnlyList<EntryDiagnostic>? Warnings = null)
{
    /// <summary>Fixed restart code, present only when Application is restart-required.</summary>
    public string? RestartReason
    {
        get;
        init;
    }
}

/// <summary>Profile configuration and package coordination. Platform toolchains and transports reuse this owner above Core.</summary>
public sealed partial class PluginConfigurationOperations(
    ProfileLaunch launch,
    Include include,
    string? ownerEntryId = null)
{
    private readonly SemaphoreSlim mutation = new(1, 1);
    private readonly Dictionary<string, Func<string, string>> removedPackages = new(StringComparer.Ordinal);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> managementBundles =
        new(StringComparer.Ordinal);

    private string ManifestPath => Path.Combine(launch.Profile.Directory, "package.json");
    internal string PatchPath => launch.Profile.UserLayer.Source;

    /// <summary>Host lifecycle queue for mutations. ProfileSession supplies its queue even without automatic watching; null means startup-only configuration.</summary>
    public Func<Func<Task>, Task>? RunExclusiveAsync
    {
        get;
        set;
    }

    /// <summary>Optional session-owned reconciliation called inside the existing exclusive queue, without re-entering it.</summary>
    public Func<IReadOnlySet<string>?, Task<IReadOnlyList<EntryDiagnostic>>>? ReconcileAsync
    {
        get;
        set;
    }

    /// <summary>Modules needed to retain the management path. Hosts may extend this set for their own control plane.</summary>
    public ISet<string> ProtectedModules
    {
        get;
    } = new HashSet<string>(
        [
            "cordis:manager",
            "cordis:include",
            "cordis:loader",
            "cordis:timer",
            "@deepseek-ai/dsh-plugin-manager",
            "@deepseek-ai/cordis-plugin-loader",
            "@deepseek-ai/cordis-plugin-include",
            "@deepseek-ai/dsh-api-gateway",
            "@deepseek-ai/dsh-host-webserver",
            "@deepseek-ai/dsh-client-modules",
            "@deepseek-ai/dsh-client-ui-settings-plugin-inventory",
            "@deepseek-ai/dsh-client-ui-plugin-manager",
            "@deepseek-ai/dsh-host-plugin-inventory",
            "@deepseek-ai/dsh-typert-registry",
            "@deepseek-ai/dsh-api-remotes",
            "@deepseek-ai/cordis-plugin-timer",
            "@deepseek-ai/dsh-client-connection",
            "@deepseek-ai/dsh-host-frontend-static",
            "@deepseek-ai/dsh-tools",
            "@deepseek-ai/dsh-hmr"
        ],
        StringComparer.Ordinal);

    /// <summary>
    /// Host-selected optional bundle inventory labels. This set does not authorize mutations.
    /// </summary>
    public ISet<string> OptionalBundles
    {
        get;
    } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Reports completed configuration, plugin or bundle operations synchronously. Observer failures are logged and isolated from the operation result and other observers.
    /// </summary>
    /// <remarks>Some notification paths run inside mutation coordination; handlers must not synchronously re-enter management mutations.</remarks>
    public event Action<string>? Changed;

    /// <summary>Reconcile a completed external deployment without reactivating retained dependencies. The host owns deployment success and exclusion of concurrent writes.</summary>
    public static async Task<ProfileReconciliation> ReconcileDeployedPackagesAsync(
        string directory,
        PackageManifest before,
        IReadOnlyDictionary<string, string> installedPackages,
        IReadOnlyDictionary<string, string> installationBundles)
    {
        var manifestPath = Path.Combine(directory, "package.json");
        var after = PackageManifest.Read(manifestPath);
        var oldDependencies =
            (before.Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?> ?? new EntryOptions()).Keys
            .ToHashSet(StringComparer.Ordinal);
        var dependencies =
            (after.Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?> ?? new EntryOptions()).Keys
            .ToArray();

        (PackageManifest Manifest, string Directory) Resolve(string name)
        {
            if (!installationBundles.TryGetValue(name, out var packageDirectory) &&
                !installedPackages.TryGetValue(name, out packageDirectory))
                throw new FileNotFoundException($"Cannot resolve deployed package '{name}'.");
            return (PackageManifest.Read(Path.Combine(packageDirectory, "package.json")), packageDirectory);
        }

        var edits = oldDependencies
            .Except(dependencies)
            .Select(name => (name, false, false))
            .ToList();
        foreach (var name in dependencies)
        {
            if (oldDependencies.Contains(name) && !after.Bundles.Contains(name))
                continue;
            var package = Resolve(name);
            var bundle = package.Manifest.HasBundleDeclaration;
            if (bundle && !oldDependencies.Contains(name))
                await Profiles.ReadBundleAsync(name, package.Directory, package.Manifest);
            edits.Add((name, true, bundle));
        }

        var (selected, plain) = ReconcileSelection(after.Bundles, oldDependencies, edits);
        if (!selected.SequenceEqual(after.Bundles))
            await ReplaceManifestAsync(
                manifestPath,
                ConfigurationFile.Write(WithBundles(after, selected).Raw, true),
                CancellationToken.None);

        return new(ProfileMaintenance.Inventory(directory, installedPackages, installationBundles), plain);
    }

    /// <summary>
    /// List mounted entries with their current state and profile management addresses.
    /// </summary>
    /// <remarks>Reads current profile sources without refreshing the runtime or evaluating configuration expressions.
    /// Protected or ambiguous entries remain listed with a read-only reason. Base configuration, profile manifest and user patch read or parse failures propagate.</remarks>
    public Task<IReadOnlyList<PluginConfigurationInfo>> ListPluginsAsync() =>
        ReadInventoryAsync(ListPluginsAsync);

    private async Task<IReadOnlyList<PluginConfigurationInfo>> ListPluginsAsync(ProfileInputs inputs)
    {
        var profile = await Profiles.LoadAsync(
            inputs.Launch.Profile.Directory,
            inputs.Launch.InstallationBundles,
            inputs.Launch.LocalBundles,
            false,
            null,
            ParseManifest(await inputs.ReadAsync(ManifestPath)),
            inputs.ReadAsync);
        var profileLayers = profile
            .Bundles.SelectMany(bundle => bundle.PatchLayers)
            .Append(
                new ConfigurationLayer(PatchPath, await Profiles.ReadPatchesAsync(PatchPath, true, inputs.ReadAsync)));
        var baseRows = ConfigurationFile.ParseEntries(
            await inputs.ReadAsync(include.Filename),
            Path.GetExtension(include.Filename) == ".json");
        var rows = Flatten(EntryPatches.Apply(baseRows, ProfileComposition.Flatten(profileLayers))).ToArray();
        var result = new List<PluginConfigurationInfo>();
        await include.Context.RunAsync(_ =>
        {
            foreach (var entry in include.Loader.Entries())
            {
                var candidates = rows.Where(row => row.Id == entry.Options.Id).ToArray();
                var reason = ProtectedModules.Contains(entry.Options.Name) || entry.Id == ownerEntryId
                    ? "management-required"
                    : candidates.Length != 1 || candidates[0].Name != entry.Options.Name || entry.Parent.Tree != include
                        ? "unaddressable"
                        : null;
                result.Add(
                    new(
                        entry.Id,
                        entry.Options.Name,
                        !entry.Disabled,
                        reason is null ? candidates[0].Id : null,
                        reason,
                        entry.Fiber?.State));
            }

            return Task.CompletedTask;
        });
        await inputs.VerifyAsync();
        return result;
    }

    /// <summary>
    /// List selected, profile-dependent and installation bundles with runtime mappings and management diagnostics.
    /// </summary>
    /// <remarks>Does not install packages or refresh the runtime. Individual bundle failures are returned as diagnostics;
    /// failures reading the profile manifest or obtaining runtime mappings propagate.</remarks>
    public Task<IReadOnlyList<BundleConfigurationInfo>> ListBundlesAsync() =>
        ReadInventoryAsync(ListBundlesAsync);

    private async Task<IReadOnlyList<T>> ReadInventoryAsync<T>(Func<ProfileInputs, Task<IReadOnlyList<T>>> read)
    {
        var hasManagedSources = false;
        try
        {
            var inputs =
                await CaptureProfileAsync(manifest => hasManagedSources = manifest.ManagedLocalSources.Count > 0);
            return await read(inputs);
        }
        catch (Exception error) when (hasManagedSources && error is not OperationCanceledException)
        {
            throw new InvalidOperationException(SourceDiagnostic(error));
        }
    }

    private string SourceDiagnostic(Exception error)
    {
        try
        {
            include.Context.Logger.Warn("Managed source operation: " + error.Message);
        }
        catch
        {
            // Logging must not alter the outcome of a profile operation.
        }

        return error switch
        {
            Refusal refusal => refusal.Code,
            UnsupportedBundlePlatformException => "unsupported-platform",
            OperationCanceledException => "cancelled",
            UnauthorizedAccessException => "source-access-denied",
            FileNotFoundException or DirectoryNotFoundException => "source-not-found",
            IOException => "source-io-error",
            FormatException => "source-invalid-metadata",
            DeploymentRestartRequiredException => "restart-required",
            _ => "source-operation-failed"
        };
    }

    private async Task<IReadOnlyList<BundleConfigurationInfo>> ListBundlesAsync(ProfileInputs inputs)
    {
        var manifest = ParseManifest(await inputs.ReadAsync(ManifestPath));
        var managed = manifest.ManagedLocalSources;
        var dependencies = manifest.Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?> ??
            new EntryOptions();
        var names = manifest
            .Bundles.Concat(dependencies.Keys)
            .Concat(launch.InstallationBundles.Keys)
            .Distinct(StringComparer.Ordinal);
        var live = new Dictionary<string, string>(StringComparer.Ordinal);
        await include.Context.RunAsync(_ =>
        {
            foreach (var entry in include.Loader.Entries())
                live[entry.Options.Id] = entry.Id;
            return Task.CompletedTask;
        });
        var result = new List<BundleConfigurationInfo>();
        foreach (var name in names)
        {
            var enabled = manifest.Bundles.Contains(name);
            var installed = dependencies.ContainsKey(name);
            var removable = (installed || enabled) && !launch.InstallationBundles.ContainsKey(name);
            PackageManifest? metadata = null;
            try
            {
                var info = await ReadBundleManifestAsync(name, inputs);
                if (info is null)
                {
                    if (enabled)
                        result.Add(
                            new(
                                name,
                                null,
                                null,
                                true,
                                installed,
                                OptionalBundles.Contains(name),
                                removable && !managementBundles.ContainsKey(name),
                                managementBundles.ContainsKey(name) ? "management-required" : null,
                                "not-bundle",
                                [],
                                []));
                    continue;
                }

                metadata = info.Value.Manifest;
                var bundle = await Profiles.ReadBundlePatchesAsync(
                    name,
                    info.Value.Directory,
                    metadata,
                    inputs.ReadAsync);
                var selection = enabled ? manifest : WithBundles(manifest, manifest.Bundles.Append(name).ToArray());
                await CheckManagementOwnershipAsync(inputs, selection, bundle);
                metadata.AssertBundlePlatform();
                var patches = bundle.Patches;
                var declared = InsertedRows(patches)
                    .Where(p => p.Id.Length > 0 && p.Name.Length > 0)
                    .ToArray();
                var ids = declared.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
                var reason = managementBundles.ContainsKey(name) ? "management-required" : null;
                result.Add(
                    new(
                        name,
                        metadata.Raw.GetValueOrDefault("version") as string,
                        metadata.Raw.GetValueOrDefault("description") as string,
                        enabled,
                        installed,
                        OptionalBundles.Contains(name),
                        removable && reason is null,
                        reason,
                        null,
                        declared
                            .Select(row => new BundleConfigurationRow(row.Id, row.Name, live.GetValueOrDefault(row.Id)))
                            .ToArray(),
                        patches
                            .Where(p => !p.ContainsKey("insert") && p.Id.Length > 0 && !ids.Contains(p.Id))
                            .Select(p => p.Id)
                            .Distinct(StringComparer.Ordinal)
                            .ToArray()));
            }
            catch (Exception error)
            {
                if (enabled || installed || error is UnsupportedBundlePlatformException)
                    result.Add(
                        new(
                            name,
                            metadata?.Raw.GetValueOrDefault("version") as string,
                            metadata?.Raw.GetValueOrDefault("description") as string,
                            enabled,
                            installed,
                            OptionalBundles.Contains(name),
                            removable && !managementBundles.ContainsKey(name),
                            managementBundles.ContainsKey(name) ? "management-required" : null,
                            error is UnsupportedBundlePlatformException ? "unsupported-platform" :
                            managed.ContainsKey(name) ? SourceDiagnostic(error) : error.Message,
                            [],
                            []));
            }
        }

        await inputs.VerifyAsync();
        return result;
    }

    /// <summary>
    /// Persist enablement for an addressable profile entry and reconcile through the host lifecycle queue.
    /// </summary>
    /// <remarks>Protected or unaddressable entries are refused. Product admission checks the complete candidate before
    /// saving the user patch. Persistence precedes reconciliation; an activation failure may leave the patch saved.
    /// Plain switches returning to the inherited base/bundle/profile value are removed. Home and launch overlays do
    /// not define that inheritance. With no lifecycle queue, the change requires restart. Later overlays may override it.</remarks>
    public Task<ConfigurationChange> SetPluginEnabledAsync(
        string entryId,
        bool enabled,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            entryId,
            enabled,
            "plugin",
            async () =>
            {
                var inputs = await CaptureProfileAsync();
                var row = (await ListPluginsAsync(inputs)).FirstOrDefault(row => row.EntryId == entryId) ??
                    throw new Refusal("unknown-plugin");
                if (row.ReadOnlyReason is not null)
                    throw new Refusal(row.ReadOnlyReason);
                string previous;
                try
                {
                    previous = await inputs.ReadAsync(PatchPath);
                }
                catch (FileNotFoundException)
                {
                    previous = "[]\n";
                }

                var manifest = ParseManifest(await inputs.ReadAsync(ManifestPath));
                var profile = await Profiles.LoadAsync(
                    inputs.Launch.Profile.Directory,
                    inputs.Launch.InstallationBundles,
                    inputs.Launch.LocalBundles,
                    false,
                    null,
                    manifest,
                    inputs.ReadAsync);
                var bundlePatches =
                    ProfileComposition.Flatten(profile.Bundles.SelectMany(bundle => bundle.PatchLayers));
                var userPatches = await Profiles.ReadPatchesAsync(PatchPath, true, inputs.ReadAsync);
                var basis = ConfigurationFile.ParseEntries(
                    await inputs.ReadAsync(include.Filename),
                    Path.GetExtension(include.Filename) == ".json");
                var patch = ProfileMaintenance.WithEnabled(
                    previous,
                    row.PatchId!,
                    row.ModuleName,
                    enabled,
                    removedIndex =>
                    {
                        var remaining = userPatches.Where((_, index) => index != removedIndex);
                        var inherited = Flatten(EntryPatches.Apply(basis, [.. bundlePatches, .. remaining]))
                            .LastOrDefault(entry => entry.Id == row.PatchId);
                        return inherited is not null && (inherited.Disabled ?? false) is bool disabled &&
                            disabled == !enabled;
                    });
                var candidate = await CreateCandidateAsync(
                    inputs,
                    manifest,
                    userPatch: patch);
                await AdmitCandidateAsync(inputs, candidate);
                if (patch != previous)
                {
                    await SaveUserPatchAsync(inputs, patch);
                    await inputs.VerifyAsync(savedPatch: patch);
                }

                var warnings = await ApplyCandidateAsync(
                    candidate,
                    enabled ? new HashSet<string>([row.PatchId!], StringComparer.Ordinal) : null);
                var current = (await ListPluginsAsync()).FirstOrDefault(item => item.EntryId == entryId);
                return (RunExclusiveAsync is not null && current?.Enabled != enabled ? "overridden" : null, warnings);
            },
            cancellationToken);

    /// <summary>
    /// Persist bundle selection and reconcile through the host lifecycle queue, retaining package dependencies.
    /// </summary>
    /// <remarks>Bundles required by the management path cannot be deselected. Persistence precedes reconciliation;
    /// failure does not automatically restore selection. With no lifecycle queue, the change requires restart.</remarks>
    public Task<ConfigurationChange> SetBundleEnabledAsync(
        string name,
        bool enabled,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            name,
            enabled,
            "bundle",
            async () =>
            {
                var exactMapping = launch.InstallationBundles.Keys.Contains(name, StringComparer.Ordinal) ||
                    (launch.LocalBundles?.Keys.Contains(name, StringComparer.Ordinal) ?? false);
                if (removedPackages.ContainsKey(name) || (!exactMapping && removedPackages.Any(removed =>
                        string.Equals(removed.Key, removed.Value(name), StringComparison.Ordinal))))
                    throw new Refusal("removed-package");
                var inputs = await CaptureProfileAsync();
                var manifest = ParseManifest(await inputs.ReadAsync(ManifestPath));
                var previous = manifest.Bundles;
                if (manifest.ManagedLocalSources.ContainsKey(name))
                    throw new Refusal("source-authorization-required");
                if (!enabled && managementBundles.ContainsKey(name))
                    throw new Refusal("management-required");
                var info = await ReadBundleManifestAsync(name, inputs);
                if ((enabled || !previous.Contains(name)) && info is null)
                    throw new Refusal("not-bundle");
                Bundle? bundle = null;
                if (info is { } resolved && (enabled || previous.Contains(name)))
                {
                    if (enabled)
                        resolved.Manifest.AssertBundlePlatform();
                    bundle = await Profiles.ReadBundlePatchesAsync(
                        name,
                        resolved.Directory,
                        resolved.Manifest,
                        inputs.ReadAsync);
                    if (!enabled && await CheckManagementOwnershipAsync(inputs, manifest, bundle))
                        throw new Refusal("management-required");
                }

                var next = enabled
                    ? previous.Concat(previous.Contains(name) ? [] : new[] { name }).ToArray()
                    : previous.Where(item => item != name).ToArray();
                var candidate = await CreateCandidateAsync(inputs, WithBundles(manifest, next));
                await AdmitCandidateAsync(inputs, candidate);
                if (!previous.SequenceEqual(next))
                {
                    await SaveCandidateAsync(inputs, candidate);
                    await inputs.VerifyAsync(savedManifest: candidate.ManifestJson);
                }

                var required = enabled && bundle is not null
                    ? ComposedBundleRows(candidate, bundle.PatchPaths)
                        .Select(row => row.Id)
                        .ToHashSet(StringComparer.Ordinal)
                    : null;
                return (null, await ApplyCandidateAsync(candidate, required));
            },
            cancellationToken);

    /// <summary>Read the effective raw configuration without modifying files or evaluating expressions.</summary>
    public async Task<string> PreviewAsync(bool json = false)
    {
        var inputs = await CaptureProfileAsync();
        var refresh = await ProfileComposition.RefreshAsync(
            inputs.Launch,
            ParseManifest(await inputs.ReadAsync(ManifestPath)),
            inputs.ReadAsync);
        var baseRows = ConfigurationFile.ParseEntries(
            await inputs.ReadAsync(include.Filename),
            Path.GetExtension(include.Filename) == ".json");
        var rows = EntryPatches.Apply(baseRows, ProfileComposition.Flatten(refresh.Layers));
        await inputs.VerifyAsync();
        return ConfigurationFile.Write(rows, json);
    }

    private async Task<IReadOnlyList<EntryDiagnostic>> ReloadAsync(IReadOnlySet<string>? required)
    {
        if (RunExclusiveAsync is null)
            return [];
        if (ReconcileAsync is { } reconcile)
            return await reconcile(required);
        var refresh = await ProfileComposition.RefreshAsync(launch);
        return await ApplicationBoot.ReconcileAsync(include, ProfileComposition.Flatten(refresh.Layers), required);
    }

    private async Task<ConfigurationChange> ChangeAsync(
        string target,
        bool enabled,
        string reason,
        Func<Task<(string? Application, IReadOnlyList<EntryDiagnostic> Warnings)>> operation,
        CancellationToken cancellationToken,
        bool notifyOnlyIfChanged = false)
    {
        await mutation.WaitAsync(cancellationToken);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken);
            var before = await DiskStateAsync();
            var application = RunExclusiveAsync is null ? "restart-required" : "applied";
            string? code = null, diagnostic = null;
            string? restartReason = RunExclusiveAsync is null ? "no-hmr" : null;
            IReadOnlyList<EntryDiagnostic> warnings = [];
            try
            {
                async Task Apply()
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = await operation();
                    application = result.Application ?? application;
                    warnings = result.Warnings;
                }

                if (RunExclusiveAsync is { } exclusive)
                    await exclusive(Apply);
                else
                    await Apply();
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                application = error is DeploymentRestartRequiredException ? "restart-required" : "failed";
                restartReason = (error as DeploymentRestartRequiredException)?.Reason;
                code = error is Refusal refusal ? refusal.Code :
                    error is UnsupportedBundlePlatformException ? "unsupported-platform" : "operation-error";
                diagnostic = error is Refusal ? null : error.Message;
            }

            var changed = before != await DiskStateAsync();
            if (changed || !notifyOnlyIfChanged)
                NotifyConfigurationChanged(reason);
            return new(changed, application, target, enabled, code, diagnostic, warnings)
            {
                RestartReason = application == "restart-required" ? restartReason ?? "package-moved" : null
            };
        }
        finally
        {
            mutation.Release();
        }
    }

    private Task<FileStream> AcquireFileLockAsync(CancellationToken cancellationToken) =>
        AcquireFileLockAsync(ManifestPath, cancellationToken);

    private static async Task<FileStream> AcquireFileLockAsync(string manifestPath, CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    manifestPath + ".cordis-lock",
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    1,
                    FileOptions.DeleteOnClose);
            }
            catch (IOException) when (started.Elapsed < TimeSpan.FromMinutes(2))
            {
                await Task.Delay(25, cancellationToken);
            }
        }
    }

    private async Task<(string Manifest, string Patch, string? Compatibility)> DiskStateAsync()
    {
        async Task<string> Read(string file)
        {
            try
            {
                return await File.ReadAllTextAsync(file);
            }
            catch (FileNotFoundException)
            {
                return "";
            }
        }

        string? compatibility;
        try
        {
            compatibility = await Read(Path.Combine(launch.Profile.Directory, DshProfilePolicy.CompatibilityFilename));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Unknown bytes are distinct from absence. The compatibility authority still refuses unsafe rewrites.
            compatibility = null;
        }

        return (await Read(ManifestPath), await Read(PatchPath), compatibility);
    }

    private async Task<ProfileCandidate> WriteManifestAsync(
        ProfileInputs inputs,
        Func<PackageManifest, PackageManifest> change)
    {
        var manifest = ParseManifest(await inputs.ReadAsync(ManifestPath));
        var candidate = await CreateCandidateAsync(inputs, change(manifest));
        await AdmitCandidateAsync(inputs, candidate);
        await SaveCandidateAsync(inputs, candidate);
        return candidate;
    }

    private static PackageManifest WithBundles(PackageManifest manifest, IReadOnlyList<string> bundles)
    {
        var raw = (EntryOptions)Data.Clone(manifest.Raw)!;
        if (raw.GetValueOrDefault("dsh") is not EntryOptions dsh)
            raw["dsh"] = dsh = new();
        if (dsh.GetValueOrDefault("profile") is not EntryOptions profile)
            dsh["profile"] = profile = new();
        profile["bundles"] = bundles;
        return new(raw, manifest.ManifestDirectory);
    }

    private async Task<(PackageManifest Manifest, string Directory)?> ReadBundleManifestAsync(
        string name,
        ProfileInputs inputs)
    {
        if (!launch.InstallationBundles.TryGetValue(name, out var directory) &&
            !(launch.LocalBundles?.TryGetValue(name, out directory) ?? false))
            throw new FileNotFoundException($"Cannot resolve bundle '{name}'.");
        var manifest = ParseManifest(await inputs.ReadAsync(Path.Combine(directory!, "package.json")), directory!);
        return manifest.HasBundleDeclaration ? (manifest, directory!) : null;
    }

    private async Task<bool> CheckManagementOwnershipAsync(
        ProfileInputs inputs,
        PackageManifest manifest,
        Bundle bundle)
    {
        var layers = await ProfileComposition.ReadBundleOwnershipLayersAsync(
            inputs.Launch,
            manifest,
            inputs.ReadCandidateAsync,
            bundle);
        var rows = ComposedBundleRows(
            include.Filename,
            await inputs.ReadAsync(include.Filename),
            layers,
            bundle.PatchPaths);
        var protects = rows.Any(row =>
            ProtectedModules.Contains(row.Name) || include.Owner?.Id + ":" + row.Id == ownerEntryId);
        if (protects)
            managementBundles.TryAdd(bundle.Name, 0);
        else
            managementBundles.TryRemove(bundle.Name, out _);
        return protects;
    }

    private static IEnumerable<EntryOptions> ComposedBundleRows(
        ProfileCandidate candidate,
        IReadOnlyList<string> sources) =>
        ComposedBundleRows(candidate.BaseSource, candidate.BaseText, candidate.Composition.Layers, sources);

    private static IEnumerable<EntryOptions> ComposedBundleRows(
        string baseSource,
        string baseText,
        IReadOnlyList<ConfigurationLayer> layers,
        IReadOnlyList<string> sources)
    {
        var bundlePatches = layers
            .Where(layer => sources.Contains(layer.Source))
            .SelectMany(layer => layer.Patches)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        var basis = ConfigurationFile.ParseEntries(baseText, Path.GetExtension(baseSource) == ".json");
        var owned = new HashSet<EntryOptions>(ReferenceEqualityComparer.Instance);
        var composed = EntryPatches.Apply(
            basis,
            layers.SelectMany(layer => layer.Patches).ToList(),
            null,
            (patch, rows) =>
            {
                if (bundlePatches.Contains(patch))
                    owned.UnionWith(Flatten(rows));
            });
        return Flatten(composed).Where(owned.Contains);
    }

    private static IEnumerable<EntryOptions> InsertedRows(IEnumerable<EntryOptions> patches) =>
        Flatten(
            patches
                .Where(patch => Data.Truthy(patch.GetValueOrDefault("insert")))
                .SelectMany(patch => Data.Entries(patch["insert"])));

    private static IEnumerable<EntryOptions> Flatten(IEnumerable<EntryOptions> rows)
    {
        foreach (var row in rows)
        {
            yield return row;
            if (row.Group && row.Config is IEnumerable<object?>)
                foreach (var child in Flatten(Data.Entries(row.Config)))
                    yield return child;
        }
    }

    private sealed class Refusal(string code, string? message = null) : Exception(message ?? code)
    {
        public string Code
        {
            get;
        } = code;
    }
}

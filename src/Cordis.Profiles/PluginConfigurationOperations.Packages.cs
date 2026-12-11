using Cordis.Loading;

namespace Cordis.Application;

public sealed partial class PluginConfigurationOperations
{
    /// <summary>Read exact DSH version grants and corruption diagnostics without rewriting the authorization file.</summary>
    public DshCompatibilityRead ReadVersionCompatibility() =>
        DshProfilePolicy.ReadCompatibility(launch.Profile.Directory);

    /// <summary>Resolve and validate a platform package/version for authorization and an exact grant operation.</summary>
    /// <remarks>Only the name is adapted. Pass this result unchanged to SetVersionExemptionAsync; that method never
    /// invokes the host mapping a second time. Versions and the persisted npm grant format remain exact.</remarks>
    public string ResolveVersionExemptionIdentity(string packageVersion)
    {
        var separator = packageVersion.LastIndexOf('@');
        if (separator <= 0)
            throw new FormatException("An exact package/version identity is required.");
        var name = packageVersion[..separator];
        var identity = (launch.CompatibilityPackageName?.Invoke(name) ?? name) + packageVersion[separator..];
        DshProfilePolicy.ValidatePackageVersion(identity);
        return identity;
    }

    /// <summary>Change a canonical DSH grant under existing profile coordination. Generic profiles have no DSH policy to grant.</summary>
    /// <remarks>Platform callers resolve the identity before authorization, then pass the same value here without remapping it.</remarks>
    public Task<ConfigurationChange> SetVersionExemptionAsync(
        string packageVersion,
        string runtimeVersion,
        bool enabled,
        bool acceptRisk = false,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            packageVersion,
            enabled,
            "compatibility",
            async () =>
            {
                var runtime = launch.RuntimeIdentity ??
                    throw new InvalidOperationException("This profile has no DSH runtime identity.");
                await ProfileMaintenance.SetVersionExemptionAsync(
                    launch.Profile.Directory,
                    packageVersion,
                    runtimeVersion,
                    runtime,
                    enabled,
                    acceptRisk,
                    cancellationToken);
                return (null, await ReloadAsync(null));
            },
            cancellationToken);

    private sealed class ActiveInstall(CancellationToken cancellationToken) : IDisposable
    {
        internal readonly CancellationTokenSource Cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        internal readonly TaskCompletionSource<PackageChange> Completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool Applying;
        public void Dispose() => Cancellation.Dispose();
    }

    private readonly object installsGate = new();
    private readonly Dictionary<(string? Subject, string RequestId), ActiveInstall> installs = new();
    private bool packageOperationsClosed;

    /// <summary>Current operation progress. Subscribers receive no history and must query/wait after reconnecting.</summary>
    public event Action<PackageProgress>? PackageProgressed;

    /// <summary>Install a prepared platform package and select it through this profile's existing coordination.</summary>
    /// <remarks>The request ID must be unique while active. Cancellation is admitted until publication starts.
    /// Existing profile identities save the new version for restart without reconciling the live composition.
    /// Completed results are not retained. Hosts must authorize build execution independently from version exemptions.</remarks>
    public Task<PackageChange> InstallPackageAsync(
        IProfilePackageToolchain toolchain,
        PackageRequest request,
        string requestId,
        bool buildApproved,
        bool enabled = true,
        CancellationToken cancellationToken = default) =>
        InstallPackageAsync(
            toolchain,
            request,
            requestId,
            (_, _) => Task.FromResult(buildApproved),
            enabled,
            cancellationToken);

    /// <summary>Register an installation before inspection, then authorize the inspected archive within its task lifetime.</summary>
    /// <remarks>The callback is a build decision, independent of exact-version exemptions. Inspection, approval and
    /// preparation share the active request ID and cancellation token; transport withdrawal does not own that token.</remarks>
    public Task<PackageChange> InstallPackageAsync(
        IProfilePackageToolchain toolchain,
        PackageRequest request,
        string requestId,
        Func<PackageInspection, CancellationToken, Task<bool>> authorizeBuildAsync,
        bool enabled = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(toolchain);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(authorizeBuildAsync);
        return StartInstall(
            null,
            requestId,
            cancellationToken,
            active => InstallCoreAsync(toolchain, request, requestId, active, authorizeBuildAsync, enabled));
    }

    private Task<PackageChange> StartInstall(
        string? subject,
        string requestId,
        CancellationToken cancellationToken,
        Func<ActiveInstall, Task<PackageChange>> operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var active = new ActiveInstall(cancellationToken);
        lock (installsGate)
        {
            if (packageOperationsClosed)
            {
                active.Dispose();
                throw new ObjectDisposedException(nameof(PluginConfigurationOperations));
            }

            if (!installs.TryAdd((subject, requestId), active))
            {
                active.Dispose();
                throw new InvalidOperationException("An installation already owns this request ID.");
            }
        }

        _ = CompleteInstallAsync();
        return active.Completion.Task;

        async Task CompleteInstallAsync()
        {
            try
            {
                active.Completion.TrySetResult(await operation(active));
            }
            catch (Exception error)
            {
                active.Completion.TrySetException(error);
            }
            finally
            {
                lock (installsGate)
                    installs.Remove((subject, requestId));
                active.Dispose();
            }
        }
    }

    /// <summary>Close installation admission, cancel preparing tools and wait for all admitted installations.</summary>
    /// <remarks>Call outside the session queue before disposing the resolver. Applying operations settle normally.</remarks>
    public async Task StopPackageOperationsAsync()
    {
        ActiveInstall[] pending;
        lock (installsGate)
        {
            packageOperationsClosed = true;
            pending = installs.Values.ToArray();
            foreach (var active in pending)
                if (!active.Applying)
                    active.Cancellation.Cancel();
        }

        await Task.WhenAll(pending.Select(active => active.Completion.Task));
    }

    /// <summary>Wait for an operation active at lookup time. Null establishes neither success nor cancellation.</summary>
    public Task<PackageChange?> WaitForInstallAsync(string requestId) => WaitForInstallAsync(null, requestId);

    private Task<PackageChange?> WaitForInstallAsync(string? subject, string requestId)
    {
        lock (installsGate)
            return installs.TryGetValue((subject, requestId), out var active)
                ? ObserveAsync(active.Completion.Task)
                : Task.FromResult<PackageChange?>(null);
        static async Task<PackageChange?> ObserveAsync(Task<PackageChange> task) => await task;
    }

    /// <summary>Cancel preparation and wait for process draining. Publication/activation returns too-late without cancelling.</summary>
    public Task<string> CancelInstallAsync(string requestId) => CancelInstallAsync(null, requestId);

    private async Task<string> CancelInstallAsync(string? subject, string requestId)
    {
        Task<PackageChange> result;
        lock (installsGate)
        {
            if (!installs.TryGetValue((subject, requestId), out var active))
                return "not-running";
            if (active.Applying)
                return "too-late";
            active.Cancellation.Cancel();
            result = active.Completion.Task;
        }

        var completed = await result;
        return completed.Application == "cancelled" ? "cancelled" : "failed";
    }

    private async Task<PackageChange> InstallCoreAsync(
        IProfilePackageToolchain toolchain,
        PackageRequest request,
        string requestId,
        ActiveInstall active,
        Func<PackageInspection, CancellationToken, Task<bool>> authorizeBuildAsync,
        bool enabled)
    {
        var token = active.Cancellation.Token;
        var stage = "inspect";
        var installed = false;
        var selected = false;
        PreparedPackage? prepared = null;
        var acquired = false;
        var managedSource = false;
        try
        {
            await mutation.WaitAsync(token);
            acquired = true;
            await using var fileLock = await AcquireFileLockAsync(token);
            request = request with
            {
                Name = toolchain.ResolvePackageName(request.Name)
            };
            var inputs = await CaptureProfileAsync(current =>
            {
                managedSource = current.ManagedLocalSources.ContainsKey(request.Name);
                if (managedSource)
                {
                    selected = current.Bundles.Contains(request.Name, StringComparer.OrdinalIgnoreCase);
                    throw new Refusal("source-authorization-required");
                }
            });
            var manifest = ParseManifest(await inputs.ReadAsync(ManifestPath));
            installed = HasPackageDirectory(request.Name);
            selected = manifest.Bundles.Contains(request.Name);
            var dependenciesBefore = manifest.Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?>;
            var updating = dependenciesBefore?.ContainsKey(request.Name) == true ||
                launch.LocalBundles?.ContainsKey(request.Name) == true;
            if ((dependenciesBefore?.TryGetValue(request.Name, out var installedVersion) == true &&
                    Equals(installedVersion, request.Version)) ||
                launch.InstallationBundles.ContainsKey(request.Name))
                throw new Refusal("already-installed");
            ReportPackageProgress(requestId, stage);
            var inspection = await toolchain.InspectAsync(request, token);
            if (request.ExpectedHash is { } expected && expected != inspection.ContentHash)
                throw new Refusal("inspection-changed");
            // Known metadata is admitted before any SDK execution, even for disabled installs.
            // Build approval and exact-version compatibility grants remain separate decisions.
            if (inspection.ManifestJson is { } manifestJson)
            {
                var inspectedManifest = ConfigurationFile.Parse(manifestJson, true) as EntryOptions ??
                    throw new FormatException("Inspected package metadata must be an object.");
                var metadataToAdmit = new PackageManifest(inspectedManifest);
                metadataToAdmit.AssertBundlePlatform();
                if (launch.RuntimeIdentity is { } inspectedRuntime)
                    DshProfilePolicy.CreateAdmission(
                        launch.Profile.Directory,
                        inspectedRuntime,
                        launch.CompatibilityWarning,
                        launch.CompatibilityPackageName)(metadataToAdmit);
            }

            token.ThrowIfCancellationRequested();
            var buildApproved = await authorizeBuildAsync(inspection, token);
            token.ThrowIfCancellationRequested();
            if (!buildApproved && inspection.RequiresBuildApproval)
                throw new Refusal(
                    "build-not-approved",
                    "The host refused build-execution approval for this inspected package.");

            stage = "prepare";
            ReportPackageProgress(requestId, stage);
            prepared = await toolchain.PrepareAsync(
                inspection,
                buildApproved,
                text => ReportPackageProgress(requestId, stage, text),
                token);
            inputs.PlanPublication(prepared);
            var metadata = PackageManifest.Read(Path.Combine(prepared.Directory, "package.json"));
            if (prepared.Name != request.Name || prepared.Version != request.Version || !metadata.HasBundleDeclaration)
                throw new Refusal("invalid-prepared-package");
            var bundle = await Profiles.ReadBundleAsync(prepared.Name, prepared.Directory, metadata);
            if (launch.RuntimeIdentity is { } runtime)
                DshProfilePolicy.CreateAdmission(
                    launch.Profile.Directory,
                    runtime,
                    launch.CompatibilityWarning,
                    launch.CompatibilityPackageName)(metadata);
            lock (installsGate)
            {
                token.ThrowIfCancellationRequested();
                active.Applying = true;
            }

            stage = "install";

            async Task Apply()
            {
                ReportPackageProgress(requestId, stage);
                var raw = (EntryOptions)Data.Clone(manifest.Raw)!;
                if (raw.GetValueOrDefault("dependencies") is not EntryOptions dependencies)
                    raw["dependencies"] = dependencies = new();
                dependencies[prepared.Name] = prepared.Version;
                SetRestoreGraph(raw, prepared.Name, null);
                var candidate = await CreateCandidateAsync(
                    inputs,
                    WithBundles(
                        new(raw),
                        enabled
                            ? manifest.Bundles.Append(prepared.Name).Distinct(StringComparer.Ordinal).ToArray()
                            : manifest.Bundles),
                    prepared);
                await AdmitCandidateAsync(inputs, candidate);
                await toolchain.PublishAsync(prepared);
                foreach (var removed in removedPackages
                             .Where(pair =>
                                 pair.Key == prepared.Name || pair.Value(pair.Key) == prepared.Name)
                             .Select(pair => pair.Key)
                             .ToArray())
                    removedPackages.Remove(removed);
                await SaveCandidateAsync(inputs, candidate, published: true);
                installed = true;
                selected = enabled || manifest.Bundles.Contains(request.Name);
                await inputs.VerifyAsync(published: true, savedManifest: candidate.ManifestJson);
                if (updating)
                    return;
                stage = "apply";
                ReportPackageProgress(requestId, stage);
                if (enabled)
                {
                    var sources = bundle
                        .PatchPaths.Select(path => Path.Combine(
                            prepared.PublicationDirectory ?? prepared.Directory,
                            Path.GetRelativePath(prepared.Directory, path)))
                        .ToArray();
                    var required = ComposedBundleRows(candidate, sources)
                        .Select(row => row.Id)
                        .ToHashSet(StringComparer.Ordinal);
                    await ApplyCandidateAsync(candidate, required);
                }
                else
                    await ApplyCandidateAsync(candidate, null);
            }

            if (RunExclusiveAsync is { } exclusive)
                await exclusive(Apply);
            else
                await Apply();
            return new(
                requestId,
                request.Name,
                stage,
                installed,
                selected,
                updating || RunExclusiveAsync is null ? "restart-required" : "applied")
            {
                RestartReason = RunExclusiveAsync is null ? "no-hmr" : updating ? "package-moved" : null
            };
        }
        catch (Exception error)
        {
            if (managedSource)
                return new(requestId, request.Name, stage, true, selected, "failed", "source-authorization-required");
            var cancelled = error is OperationCanceledException or PackageToolException { Cancelled: true };
            var residuals = new List<string>();
            if (launch.LocalBundles?.TryGetValue(request.Name, out var published) == true &&
                Directory.Exists(published))
                residuals.Add(published);

            if (error is PackageToolException tool && (Directory.Exists(tool.Directory) || File.Exists(tool.Directory)))
            {
                if (!residuals.Contains(tool.Directory))
                    residuals.Add(tool.Directory);
            }

            if (prepared is not null && Directory.Exists(prepared.Directory) && !residuals.Contains(prepared.Directory))
                residuals.Add(prepared.Directory);
            if (prepared?.PublicationDirectory is { } destination && Directory.Exists(destination) &&
                !residuals.Contains(destination))
                residuals.Add(destination);
            var retentionDiagnostic = CollectRetainedDirectories(toolchain, request.Name, residuals);
            return new(
                requestId,
                request.Name,
                stage,
                installed,
                selected,
                cancelled ? "cancelled" : error is DeploymentRestartRequiredException ? "restart-required" : "failed",
                error is Refusal refusal ? refusal.Code :
                cancelled ? "cancelled" :
                error is UnsupportedBundlePlatformException ? "unsupported-platform" :
                error is PackageToolException { TimedOut: true } ? "tool-timeout" : "operation-error",
                error.Message + retentionDiagnostic,
                residuals.AsReadOnly())
            {
                ToolExitCode = (error as PackageToolException)?.ExitCode,
                RestartReason = cancelled ? null : (error as DeploymentRestartRequiredException)?.Reason
            };
        }
        finally
        {
            if (acquired)
                mutation.Release();
            if (!managedSource)
                NotifyConfigurationChanged();
        }
    }

    /// <summary>Deselect and settle the running tree before removing a profile-owned package.</summary>
    /// <remarks>A selected bundle without a profile dependency is only deselected, without calling the toolchain.
    /// A failure after deselection leaves that selection saved. Retained contributions prevent removal.
    /// Cancellation can leave a disabled package on disk; the result reports that residual instead of promising rollback.</remarks>
    public async Task<PackageChange> RemovePackageAsync(
        IProfilePackageToolchain toolchain,
        string name,
        CancellationToken cancellationToken = default)
    {
        var stage = "disable";
        var installed = false;
        var selected = false;
        var residuals = new List<string>();
        var linked = false;
        var managedSource = false;
        var savedLinkChange = false;
        PackageChange result = null!;
        await ConfigurationTransactionAsync(
            async () =>
            {
                try
                {
                    name = toolchain.ResolvePackageName(name);
                    var inputs = await CaptureProfileAsync(current =>
                    {
                        managedSource = current.ManagedLocalSources.ContainsKey(name);
                        if (managedSource)
                        {
                            installed = true;
                            selected = current.Bundles.Contains(name, StringComparer.OrdinalIgnoreCase);
                            linked = true;
                        }
                    });
                    installed = HasPackageDirectory(name);
                    var manifest = ParseManifest(await inputs.ReadAsync(ManifestPath));
                    var originalDeclaration =
                        (manifest.Raw.GetValueOrDefault("dependencies") as EntryOptions)?.GetValueOrDefault(name);
                    linked = managedSource || originalDeclaration is string declaration &&
                        declaration.StartsWith("link:", StringComparison.Ordinal);
                    var originalMarker = manifest.ManagedLocalSources.GetValueOrDefault(name);
                    selected = manifest.Bundles.Contains(name);
                    var info = (await ListBundlesAsync()).SingleOrDefault(row => row.Name == name);
                    if (info?.ReadOnlyReason is not null)
                        throw new Refusal(info.ReadOnlyReason);
                    if (info?.Removable != true)
                        throw new Refusal("not-removable");
                    selected = info.Enabled;
                    if (RunExclusiveAsync is null && info.Rows.Any(row => row.EntryId is not null))
                        throw new Refusal("stop-profile");
                    await CheckPackageOwnershipAsync(toolchain, name, info, cancellationToken);
                    if (selected || !linked)
                    {
                        var candidate = await WriteManifestAsync(
                            inputs,
                            current => WithBundles(current, current.Bundles.Where(bundle => bundle != name).ToArray()));
                        savedLinkChange = linked && selected;
                        selected = false;
                        await inputs.VerifyAsync(savedManifest: candidate.ManifestJson);
                        await ApplyCandidateAsync(candidate, null);
                    }

                    await include.Context.RunAsync(_ =>
                    {
                        if (include
                            .Loader.Entries()
                            .Any(entry => entry.Fiber is not null && info.Rows.Any(row =>
                                row.RowId == entry.Options.Id && row.ModuleName == entry.Options.Name)))
                            throw new Refusal("bundle-in-use");
                        return Task.CompletedTask;
                    });
                    stage = "remove";
                    if (!linked)
                        ReportPackageProgress("remove:" + name, stage);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!info.Installed)
                    {
                        result = new(
                            "",
                            name,
                            stage,
                            false,
                            false,
                            RunExclusiveAsync is null ? "restart-required" : "applied")
                        {
                            RestartReason = RunExclusiveAsync is null ? "no-hmr" : null
                        };
                        return;
                    }

                    var removalInputs = await CaptureProfileAsync();
                    var currentManifest = ParseManifest(await removalInputs.ReadAsync(ManifestPath));
                    var raw = currentManifest.Raw;
                    var removalDependencies = raw.GetValueOrDefault("dependencies") as EntryOptions;
                    if (!Equals(removalDependencies?.GetValueOrDefault(name), originalDeclaration) ||
                        currentManifest.ManagedLocalSources.GetValueOrDefault(name) != originalMarker ||
                        currentManifest.Bundles.Contains(name))
                        throw new Refusal("profile-conflict");
                    removalDependencies?.Remove(name);
                    SetRestoreGraph(raw, name, null);
                    PackageManifest.SetManagedLocalSource(raw, name, null);
                    var removalCandidate = await CreateCandidateAsync(removalInputs, new(raw));
                    await AdmitCandidateAsync(removalInputs, removalCandidate);
                    if (!linked)
                    {
                        removalInputs.PlanRemoval(name);
                        await toolchain.RemoveAsync(name, cancellationToken);
                        removedPackages[name] = toolchain.ResolvePackageName;
                    }

                    await SaveCandidateAsync(removalInputs, removalCandidate);
                    installed = false;
                    if (linked)
                    {
                        savedLinkChange = true;
                        removedPackages[name] = toolchain.ResolvePackageName;
                    }

                    await ApplyCandidateAsync(removalCandidate, null);
                    if (linked)
                    {
                        result = new(
                            "",
                            name,
                            stage,
                            false,
                            false,
                            RunExclusiveAsync is null ? "restart-required" : "applied")
                        {
                            RestartReason = RunExclusiveAsync is null ? "no-hmr" : null
                        };
                        return;
                    }

                    if (launch.LocalBundles?.TryGetValue(name, out var retainedDirectory) == true &&
                        Directory.Exists(retainedDirectory))
                        residuals.Add(retainedDirectory);
                    var retentionDiagnostic = CollectRetainedDirectories(toolchain, name, residuals);
                    result = new(
                        "",
                        name,
                        stage,
                        false,
                        false,
                        RunExclusiveAsync is null ? "restart-required" : "applied",
                        Diagnostic: residuals.Count == 0 && retentionDiagnostic is null
                            ? null
                            : "Removed from the profile. Deployment files are retained until all consumers stop and explicit physical removal completes." +
                            retentionDiagnostic,
                        Residuals: residuals.AsReadOnly())
                    {
                        RestartReason = RunExclusiveAsync is null ? "no-hmr" : null
                    };
                }
                catch (Exception error)
                {
                    if (!linked && launch.LocalBundles?.TryGetValue(name, out var directory) == true &&
                        Directory.Exists(directory))
                        residuals.Add(directory);
                    var retentionDiagnostic = linked ? null : CollectRetainedDirectories(toolchain, name, residuals);
                    result = new(
                        "",
                        name,
                        stage,
                        installed,
                        selected,
                        error is OperationCanceledException ? "cancelled" :
                        error is DeploymentRestartRequiredException ? "restart-required" : "failed",
                        error is Refusal refusal ? refusal.Code : "operation-error",
                        managedSource ? SourceDiagnostic(error) : error.Message + retentionDiagnostic,
                        residuals.AsReadOnly())
                    {
                        RestartReason = (error as DeploymentRestartRequiredException)?.Reason
                    };
                }
                finally
                {
                    if (!linked || savedLinkChange)
                        NotifyConfigurationChanged();
                }
            },
            cancellationToken);
        return result;
    }

    private async Task CheckPackageOwnershipAsync(
        IProfilePackageToolchain toolchain,
        string name,
        BundleConfigurationInfo info,
        CancellationToken cancellationToken)
    {
        var modules = await toolchain.GetLoadedModulesAsync(name, cancellationToken);
        await include.Context.RunAsync(_ =>
        {
            var owners = include
                .Loader.Entries()
                .Where(entry =>
                    info.Rows.Any(row => row.RowId == entry.Options.Id && row.ModuleName == entry.Options.Name))
                .Select(entry => entry.Fiber)
                .OfType<Fiber>()
                .ToHashSet();

            bool Owned(Fiber fiber)
            {
                while (true)
                {
                    if (owners.Contains(fiber))
                        return true;
                    var parent = fiber.Parent.Fiber;
                    if (ReferenceEquals(parent, fiber))
                        return false;
                    fiber = parent;
                }
            }

            foreach (var module in modules)
                if (include.Context.Registry.Get(module.Plugin)?.Fibers.Any(fiber => !Owned(fiber)) == true)
                    throw new DeploymentRestartRequiredException(
                        $"Package '{name}' still has a running plugin outside the entries being removed.",
                        "unmanaged-plugin");
            return Task.CompletedTask;
        });
    }

    private bool HasPackageDirectory(string name) =>
        (PackageManifest.Read(ManifestPath).Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?>)
        ?.ContainsKey(name) == true || launch.InstallationBundles.ContainsKey(name);

    private static string? CollectRetainedDirectories(
        IProfilePackageToolchain toolchain,
        string name,
        List<string> residuals)
    {
        try
        {
            foreach (var directory in toolchain.GetRetainedDirectories(name))
                if (!residuals.Contains(directory))
                    residuals.Add(directory);
            return null;
        }
        catch (Exception error)
        {
            // Diagnostics must not replace the operation's durable outcome or original failure.
            return " Retained-directory inspection was incomplete: " + error.Message;
        }
    }

    private void ReportPackageProgress(string requestId, string phase, string? output = null)
    {
        if (PackageProgressed is not { } observers)
            return;
        foreach (Action<PackageProgress> observer in observers.GetInvocationList())
        {
            try
            {
                observer(new(requestId, phase, output));
            }
            catch
            {
                /* Observers cannot turn an installed package into a reported tool failure. */
            }
        }
    }
}

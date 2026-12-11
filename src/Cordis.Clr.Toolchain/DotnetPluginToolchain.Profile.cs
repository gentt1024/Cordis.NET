using Cordis.Application;
using Cordis.Loading;

namespace Cordis.Clr.Toolchain;

public sealed partial class DotnetPluginToolchain
{
    /// <summary>Open the saved CLR routes for a new Host using the requested build configuration.</summary>
    /// <remarks>Installation-owned names take precedence. Local sources are queried without running Build.</remarks>
    public static Task<DotnetPluginToolchain> OpenForRunAsync(
        string profileDirectory,
        ClrModuleResolver resolver,
        IEnumerable<string> sources,
        string configuration = "Debug",
        IReadOnlyDictionary<string, string>? installationBundles = null,
        string dotnetCommand = "dotnet",
        CancellationToken cancellationToken = default) =>
        OpenForRunCoreAsync(
            profileDirectory,
            resolver,
            sources,
            null,
            configuration,
            installationBundles,
            dotnetCommand,
            cancellationToken);

    /// <summary>Open a Host with its durable authorization policy for local CLR sources.</summary>
    public static Task<DotnetPluginToolchain> OpenForRunAsync(
        string profileDirectory,
        ClrModuleResolver resolver,
        IEnumerable<string> sources,
        LocalSourcePolicy localSourcePolicy,
        string configuration = "Debug",
        IReadOnlyDictionary<string, string>? installationBundles = null,
        string dotnetCommand = "dotnet",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(localSourcePolicy);
        ArgumentNullException.ThrowIfNull(localSourcePolicy.Authorize);
        if (!Path.IsPathFullyQualified(localSourcePolicy.Workspace))
            throw new ArgumentException(
                "Local-source policy needs an absolute Host workspace.",
                nameof(localSourcePolicy));
        return OpenForRunCoreAsync(
            profileDirectory,
            resolver,
            sources,
            localSourcePolicy,
            configuration,
            installationBundles,
            ResolveHostDotnet(dotnetCommand),
            cancellationToken);
    }

    private static async Task<DotnetPluginToolchain> OpenForRunCoreAsync(
        string profileDirectory,
        ClrModuleResolver resolver,
        IEnumerable<string> sources,
        LocalSourcePolicy? policy,
        string configuration,
        IReadOnlyDictionary<string, string>? installationBundles,
        string dotnetCommand,
        CancellationToken cancellationToken)
    {
        var toolchain = OpenOffline(profileDirectory, resolver, sources, dotnetCommand);
        try
        {
            toolchain.configuration = configuration;
            toolchain.installationBundles = installationBundles;
            toolchain.localSourcePolicy = policy;
            var manifest = PackageManifest.Read(Path.Combine(profileDirectory, "package.json"));
            foreach (var (name, value) in Dependencies(manifest))
                if (value is string link && link.StartsWith("link:", StringComparison.Ordinal) &&
                    Path.IsPathFullyQualified(link["link:".Length..]))
                    System.Diagnostics.Trace.TraceInformation(
                        "Profile {0} uses fixed source {1} for {2}. Copying the profile preserves this location.",
                        toolchain.profileDirectory,
                        link["link:".Length..],
                        name);
            await toolchain.RefreshRoutesAsync(manifest, cancellationToken);
            return toolchain;
        }
        catch
        {
            toolchain.Dispose();
            throw;
        }
    }

    private static void CheckProjectIdentity(string name, string? actual)
    {
        if (!string.Equals(name, actual, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Saved dependency '{name}' resolved to package '{actual}'.");
    }

    private string configuration = "Debug";
    private IReadOnlyDictionary<string, string>? installationBundles;

    /// <summary>Refresh saved CLR routes inside the owning profile session's lifecycle queue.</summary>
    public Task RefreshProfileRoutesAsync(PackageManifest manifest) => RefreshRoutesAsync(manifest, default);

    private async Task RefreshRoutesAsync(PackageManifest manifest, CancellationToken token)
    {
        var changes = await PrepareProfileRoutesAsync(manifest, token);
        // This legacy delegate has no Loader owner to stop a live generation.
        if (changes.FirstOrDefault(change => change.PreviousDirectory is not null) is { } moved)
            throw new DeploymentRestartRequiredException(
                $"Reloading '{moved.Name}' requires a coordinated profile session.");
        foreach (var change in changes)
        {
            if (change.VerifyAsync is { } verify)
                await verify();
            await change.PublishAsync();
        }
    }

    /// <summary>Get completed-build pointers and their authorized source roots for the selected, published local routes.</summary>
    /// <remarks>Use inside the owning profile session's queue. A Host without a local-source policy observes no pointers.
    /// This rechecks the published project's eligibility without running MSBuild or requiring the current output to be readable.
    /// Reconciliation separately verifies the new content and obtains permission to run it.</remarks>
    public async Task<IReadOnlyDictionary<string, string>> GetLocalBuildPointersAsync(PackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var pointers = new Dictionary<string, string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (localSourcePolicy is null)
            return pointers;

        var savedSources = manifest.ManagedLocalSources;
        var selected = manifest.Bundles;
        foreach (var link in manifest.LinkedRoots)
        {
            if (!selected.Contains(link.Name) || installationBundles?.ContainsKey(link.Name) == true ||
                !activeRoutes.TryGetValue(link.Name, out var route) ||
                route is not { Source: BundleSource.CompletedLocalBuild, LocalSource: { } facts } ||
                !SameSourcePath(Path.TrimEndingDirectorySeparator(link.Directory), facts.SourceRoot) ||
                facts.Configuration != configuration)
                continue;
            if (savedSources.TryGetValue(link.Name, out var saved) &&
                (!SameSourcePath(saved.ProjectFile, facts.ProjectFile) || saved.Configuration != configuration))
                continue;

            try
            {
                var root = facts.SourceRoot;
                await ReauthorizeBuildSourceAsync(facts, default);
                if (!SameSourcePath(SelectSourceProject(root, out var bundle), facts.ProjectFile) || !bundle)
                    continue;

                var location = LocalBuildFiles.Location(
                    root,
                    facts.ProjectFile,
                    configuration,
                    facts.TargetFramework,
                    facts.RuntimeIdentifier);
                var pointer = Path.Combine(location, "current");
                LocalBuildFiles.CheckPath(pointer, location);
                pointers[pointer] = root;
            }
            catch (UnauthorizedAccessException)
            {
                // Host policy can revoke observation of this source.
            }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException
                                              or AccessViolationException))
            {
                // Keep observing the other sources if this declaration or its Host policy fails.
                // Reconciliation still reports the original error to its caller.
                System.Diagnostics.Trace.TraceWarning(
                    "Cannot observe build output for {0}: {1}",
                    facts.PackageId,
                    error.GetType().Name);
            }
        }

        return pointers;
    }

    /// <summary>Prepare exact routes for a coordinated profile refresh. A changed completed build stays unpublished until the session stops its managed fibers.</summary>
    public Task<IReadOnlyList<ProfilePackageRouteChange>> PrepareProfileRoutesAsync(PackageManifest manifest) =>
        PrepareProfileRoutesAsync(manifest, default);

    private async Task<IReadOnlyList<ProfilePackageRouteChange>> PrepareProfileRoutesAsync(
        PackageManifest manifest,
        CancellationToken token)
    {
        var managed = manifest.ManagedLocalSources;
        var selectedBundles = manifest.Bundles;
        if (managed.Count > 0)
            RequireLocalSourcePolicy();
        var routes = InstalledRoutes(manifest);
        foreach (var link in manifest.LinkedRoots)
        {
            if (installationBundles?.ContainsKey(link.Name) == true)
                continue;
            var selected = selectedBundles.Contains(link.Name);
            if (localSourcePolicy is not null)
            {
                managed.TryGetValue(link.Name, out var saved);
                if (!selected && saved is not null)
                    continue;
                if (saved is not null && saved.Configuration != configuration)
                    throw new InvalidOperationException(
                        "The registered local source requires a different Host configuration.");
                var facts = await InspectSourceAsync(
                    null,
                    new(link.Directory, configuration),
                    saved,
                    requireBundle: selected || saved is not null,
                    token);
                if (facts is not null)
                    CheckProjectIdentity(link.Name, facts.PackageId);
                if (facts?.OutputDirectory is null)
                {
                    if (selected)
                        throw new FileNotFoundException("Build the selected local CLR project before activating it.");
                    continue;
                }

                await AuthorizeFactsAsync(null, LocalSourceStage.Activate, facts, token);
                routes.Add(link.Name, new(facts.OutputDirectory, BundleSource.CompletedLocalBuild, facts));
                continue;
            }

            try
            {
                var project = await ClrLocalProject.QueryAsync(link.Directory, configuration, dotnet, token);
                CheckProjectIdentity(link.Name, project.PackageId);
                if (project.IsBundle || selected)
                {
                    var output = project.ReadOutput(allowMissing: false, verifyVersion: true)!.Value;
                    var facts = new LocalSourceFacts(
                        project.SourceRoot,
                        project.ProjectFile,
                        project.Configuration,
                        project.PackageId,
                        project.Version,
                        project.TargetFramework,
                        project.RuntimeIdentifier,
                        output.Directory,
                        output.Identity);
                    routes.Add(link.Name, new(output.Directory, BundleSource.CompletedLocalBuild, facts));
                }
            }
            catch (IOException error) when (!selected && error is FileNotFoundException or DirectoryNotFoundException)
            {
                // A disabled source can be registered before it has a completed output.
            }
        }

        // An interrupted removal must not re-register an already withdrawn export.
        foreach (var name in withdrawn)
            if (!manifest.Bundles.Contains(name))
                routes.Remove(name);
        foreach (var name in activeRoutes.Keys)
            if (!routes.ContainsKey(name))
                throw new DeploymentRestartRequiredException($"The source of running package '{name}' was removed.");

        var changes = new List<ProfilePackageRouteChange>();
        foreach (var (name, next) in routes)
        {
            activeRoutes.TryGetValue(name, out var previous);
            if (previous is not null)
            {
                if (previous.LocalSource is { } old)
                {
                    if (next.LocalSource is not { } current || !SameSourcePath(old.SourceRoot, current.SourceRoot) ||
                        !SameSourcePath(old.ProjectFile, current.ProjectFile) ||
                        old.Configuration != current.Configuration ||
                        old.TargetFramework != current.TargetFramework ||
                        old.RuntimeIdentifier != current.RuntimeIdentifier)
                        throw new DeploymentRestartRequiredException($"The selected project for '{name}' changed.");
                }

                if (SameSourcePath(previous.Directory, next.Directory) ||
                    previous.Source == BundleSource.ProfileVersionDirectory &&
                    next.Source == BundleSource.ProfileVersionDirectory)
                    continue;
                if (previous.Source != BundleSource.CompletedLocalBuild ||
                    next.Source != BundleSource.CompletedLocalBuild)
                    throw new DeploymentRestartRequiredException($"The deployed package '{name}' moved.");
            }

            if (next.Source == BundleSource.ProfileVersionDirectory)
                VerifyVersionDirectory(name, next.Directory);
            var definitions = ExportDefinitions(name, next.Directory);
            var loaded = previous is null
                ? Array.Empty<ResolvedModule>()
                : await resolver.GetLoadedModulesAsync(previous.RegisteredSpecifiers, token);
            changes.Add(
                new(
                    name,
                    next.Directory,
                    next.LocalSource?.SourceRoot,
                    previous?.Directory,
                    loaded,
                    async () =>
                    {
                        if (!ReferenceEquals(activeRoutes.GetValueOrDefault(name), previous))
                            throw new InvalidOperationException($"The prepared route for '{name}' is stale.");
                        if (previous is not null)
                        {
                            foreach (var specifier in previous.RegisteredSpecifiers)
                                await resolver.RemoveAsync(specifier);
                            activeRoutes.Remove(name);
                        }

                        RegisterPrepared(name, next, definitions);
                    })
                {
                    VerifyAsync = async () =>
                    {
                        if (!ReferenceEquals(activeRoutes.GetValueOrDefault(name), previous))
                            throw new InvalidOperationException($"The prepared route for '{name}' is stale.");
                        if (next.LocalSource is { } facts)
                        {
                            if (localSourcePolicy is not null)
                            {
                                // The apply hook can change authorization or the saved selection before retirement.
                                await ReauthorizeBuildSourceAsync(facts, token);
                                var saved = PackageManifest.Read(Path.Combine(profileDirectory, "package.json"));
                                var link = saved.LinkedRoots.FirstOrDefault(root => root.Name == name);
                                if (link is null || !SameSourcePath(
                                        Path.TrimEndingDirectorySeparator(link.Directory),
                                        facts.SourceRoot) ||
                                    saved.Bundles.Contains(name) != selectedBundles.Contains(name) ||
                                    saved.ManagedLocalSources.GetValueOrDefault(name) !=
                                    managed.GetValueOrDefault(name) ||
                                    installationBundles?.ContainsKey(name) == true)
                                    throw new InvalidOperationException(
                                        $"The saved selection of '{name}' changed during profile preparation.");
                            }

                            VerifySourceSelection(facts);
                        }

                        if (previous is not null &&
                            !loaded.SequenceEqual(
                                await resolver.GetLoadedModulesAsync(previous.RegisteredSpecifiers, token)))
                            throw new InvalidOperationException(
                                $"The loaded exports of '{name}' changed during profile preparation.");
                    }
                });
        }

        return changes;
    }

    private Dictionary<string, BundleRoute> InstalledRoutes(PackageManifest manifest)
    {
        var routes = new Dictionary<string, BundleRoute>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in Dependencies(manifest))
        {
            if (installationBundles?.ContainsKey(name) == true || value is not string declaration)
                continue;
            if (manifest.RestoreGraphs.TryGetValue(name, out var graph))
            {
                try
                {
                    var package = ReadProfilePackage(name, declaration, graph);
                    if (package.IsBundle)
                        routes.Add(name, new(package.Directory, BundleSource.LockedRestoreGraph));
                }
                catch (IOException error) when (!manifest.Bundles.Contains(name) &&
                                                error is FileNotFoundException or DirectoryNotFoundException)
                {
                    // A stopped, unselected package can be repaired by an offline install.
                }
            }
            else if (ValidIdentity(name, declaration))
            {
                var directory = PackageDirectory(name, declaration);
                if (Directory.Exists(directory))
                {
                    RequireOwned(directory, profileDirectory);
                    routes.Add(name, new(directory, BundleSource.ProfileVersionDirectory));
                }
            }
        }

        return routes;
    }

    private void RegisterSavedProfile(PackageManifest manifest)
    {
        if (manifest.ManagedLocalSources.Count > 0)
            RequireLocalSourcePolicy();
        RegisterRoutes(InstalledRoutes(manifest));
    }

    private void RegisterRoutes(Dictionary<string, BundleRoute> routes)
    {
        foreach (var (name, route) in routes)
        {
            if (!activeRoutes.ContainsKey(name))
                Register(name, route);
        }
    }

    private static IDictionary<string, object?> Dependencies(PackageManifest manifest) =>
        manifest.Raw.GetValueOrDefault("dependencies") switch
        {
            null => new EntryOptions(),
            IDictionary<string, object?> dependencies => dependencies,
            _ => throw new FormatException("Profile dependencies must be an object.")
        };

    /// <summary>Prepare explicit local roots, archives or NuGet specifications and save them together in the profile.</summary>
    public async Task<ProfilePackageSave> AddProfilePackagesAsync(
        IReadOnlyList<string> specifications,
        Func<PackageInspection, bool> approveBuild,
        Action<string> output,
        string configuration = "Debug",
        IReadOnlyDictionary<string, string>? installationBundles = null,
        CancellationToken cancellationToken = default)
    {
        if (specifications.Count == 0)
            throw new ArgumentException("Specify at least one package or local source.", nameof(specifications));
        var requests = specifications
            .Select(spec => (Parsed: ParseSpecification(spec), Relative: !Path.IsPathFullyQualified(spec)))
            .ToArray();
        var (text, manifest) = await ReadProfileAsync(cancellationToken, allowNew: true);
        var managed = manifest.ManagedLocalSources;
        var edits = new List<ProfilePackageEdit>();
        foreach (var ((source, version, local), relative) in requests)
        {
            if (managed.ContainsKey(source) || local && manifest.LinkedRoots.Any(link =>
                    managed.ContainsKey(link.Name) && SameSourcePath(
                        Path.TrimEndingDirectorySeparator(link.Directory),
                        Path.TrimEndingDirectorySeparator(source))))
                throw new InvalidOperationException(
                    "Remove the managed source before replacing it with an offline dependency.");
            ProfilePackageEdit edit;
            if (local && !source.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
            {
                var project = await ClrLocalProject.QueryAsync(source, configuration, dotnet, cancellationToken);
                ValidateIdentity(project.PackageId, "0.0.0");
                edit = new(
                    project.PackageId,
                    relative ? manifest.CreateRelativeLink(project.SourceRoot) : "link:" + project.SourceRoot,
                    project.IsBundle);
            }
            else
            {
                var package = await PrepareProfilePackageAsync(
                    source,
                    version,
                    null,
                    false,
                    approveBuild,
                    output,
                    cancellationToken);
                edit = new(package.Name, package.Declaration, package.IsBundle, package.Graph);
            }

            var name = SavedName(manifest, edit.Name);
            if (managed.ContainsKey(name))
                throw new InvalidOperationException(
                    "Remove the managed source before replacing it with an offline dependency.");
            if (edits.Any(existing => existing.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("The same package was specified twice: " + name);
            edits.Add(
                edit with
                {
                    Name = name,
                    Bundle = EffectiveBundle(
                        name,
                        edit.Bundle,
                        installationBundles,
                        newDependency: !Dependencies(manifest).ContainsKey(name) && !manifest.Bundles.Contains(name))
                });
        }

        return await CommitPreparationsAsync(text, edits, cancellationToken);
    }

    /// <summary>Materialize one declared NuGet root from the owner's original lock bytes.
    /// The profile supplies the approved graph identity. This operation does not edit the profile or activate the package.</summary>
    public async Task<ProfileNuGetPackage> RestoreProfilePackageFromLockAsync(
        string name,
        string lockFile,
        Func<PackageInspection, bool> approveBuild,
        Action<string> output,
        CancellationToken cancellationToken = default)
    {
        var (_, manifest) = await ReadProfileAsync(cancellationToken);
        name = SavedName(manifest, name);
        if (!Dependencies(manifest).TryGetValue(name, out var value) || value is not string declaration ||
            declaration.StartsWith("link:", StringComparison.Ordinal) ||
            !manifest.RestoreGraphs.TryGetValue(name, out var graph))
            throw new InvalidOperationException("Expected a NuGet dependency with a saved restore graph: " + name);
        ValidateIdentity(name, "0.0.0");
        var bytes = await File.ReadAllBytesAsync(lockFile, cancellationToken);
        VerifyLock(bytes, graph, RestoreRequirement(declaration));
        return await PrepareProfilePackageAsync(
            name,
            declaration,
            graph,
            false,
            approveBuild,
            output,
            bytes,
            cancellationToken);
    }

    /// <summary>Restore saved dependencies. An explicit update re-evaluates ranges using each root's own NuGet graph.</summary>
    public Task<ProfilePackageSave> RestoreProfilePackagesAsync(
        bool update,
        string? name,
        Func<PackageInspection, bool> approveBuild,
        Action<string> output,
        string configuration = "Debug",
        IReadOnlyDictionary<string, string>? installationBundles = null,
        CancellationToken cancellationToken = default) =>
        RestorePackagesAsync(
            update,
            name,
            false,
            approveBuild,
            output,
            configuration,
            installationBundles,
            cancellationToken);

    /// <summary>Prepare declared NuGet dependencies and save them together, without evaluating local projects.
    /// Pass a package name for one root, or null for every declared NuGet root.</summary>
    public Task<ProfilePackageSave> RestoreProfileNuGetPackagesAsync(
        string? name,
        Func<PackageInspection, bool> approveBuild,
        Action<string> output,
        IReadOnlyDictionary<string, string>? installationBundles = null,
        CancellationToken cancellationToken = default) =>
        RestorePackagesAsync(false, name, true, approveBuild, output, "Debug", installationBundles, cancellationToken);

    private async Task<ProfilePackageSave> RestorePackagesAsync(
        bool update,
        string? name,
        bool nugetOnly,
        Func<PackageInspection, bool> approveBuild,
        Action<string> output,
        string configuration,
        IReadOnlyDictionary<string, string>? installationBundles,
        CancellationToken cancellationToken)
    {
        var (text, manifest) = await ReadProfileAsync(cancellationToken);
        var dependencies = Dependencies(manifest);
        var managed = manifest.ManagedLocalSources;
        var edits = new List<ProfilePackageEdit>();
        if (name is not null)
        {
            name = SavedName(manifest, name);
            if (!dependencies.ContainsKey(name))
                throw new ArgumentException("Unknown profile dependency: " + name);
        }

        foreach (var (id, value) in dependencies)
        {
            if (name is not null && id != name)
                continue;
            if (nugetOnly && value is string linkSpec && linkSpec.StartsWith("link:", StringComparison.Ordinal))
            {
                if (name is not null)
                    throw new InvalidOperationException($"'{id}' is a local source. Select a declared NuGet package.");
                continue;
            }

            if (managed.ContainsKey(id))
            {
                if (name is not null)
                    throw new InvalidOperationException("A managed local source requires its Host policy.");
                continue;
            }

            if (value is not string declaration)
                throw new FormatException("Expected a string dependency declaration for " + id);
            var graph = manifest.RestoreGraphs.GetValueOrDefault(id);
            bool bundle;
            if (declaration.StartsWith("link:", StringComparison.Ordinal))
            {
                var link = manifest.LinkedRoots.Single(root => root.Name == id);
                var project = await ClrLocalProject.QueryAsync(
                    link.Directory,
                    configuration,
                    dotnet,
                    cancellationToken);
                CheckProjectIdentity(id, project.PackageId);
                bundle = project.IsBundle;
            }
            else
            {
                var package = await PrepareProfilePackageAsync(
                    id,
                    declaration,
                    graph,
                    update,
                    approveBuild,
                    output,
                    cancellationToken);
                bundle = package.IsBundle;
                graph = package.Graph;
            }

            edits.Add(new(id, declaration, EffectiveBundle(id, bundle, installationBundles), graph));
        }

        return await CommitPreparationsAsync(text, edits, cancellationToken);
    }

    private Task<ProfilePackageSave> CommitPreparationsAsync(
        string? previous,
        IReadOnlyList<ProfilePackageEdit> edits,
        CancellationToken token) =>
        PluginConfigurationOperations.CommitDeployedPackagesAsync(
            profileDirectory,
            previous,
            edits,
            token,
            verifyPrepared: () =>
            {
                // Retained graphs can be deleted by another offline owner until the profile selects them.
                foreach (var edit in edits)
                    if (edit.RestoreGraph is { } graph)
                        ReadProfilePackage(edit.Name, edit.Declaration!, graph);
            });

    /// <summary>Remove a saved dependency and its bundle selection, retaining source and deployed files.</summary>
    public async Task<ProfilePackageSave> RemoveProfilePackageAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(name, "0.0.0");
        var (text, manifest) = await ReadProfileAsync(cancellationToken);
        name = SavedName(manifest, name);
        if (!Dependencies(manifest).ContainsKey(name))
            throw new ArgumentException("Unknown profile dependency: " + name);
        return await PluginConfigurationOperations.CommitDeployedPackagesAsync(
            profileDirectory,
            text,
            [new ProfilePackageEdit(name, null, false)],
            cancellationToken: cancellationToken);
    }

    private async Task<(string? Text, PackageManifest Manifest)> ReadProfileAsync(
        CancellationToken token,
        bool allowNew = false)
    {
        var path = Path.Combine(profileDirectory, "package.json");
        string text;
        try
        {
            text = await File.ReadAllTextAsync(path, token);
        }
        catch (IOException error) when (allowNew && error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, new(new EntryOptions(), profileDirectory));
        }

        var parsed = ConfigurationFile.Parse(text, true) as EntryOptions ??
            throw new FormatException("Expected a profile manifest object.");
        return (text, new(parsed, profileDirectory));
    }

    private static string SavedName(PackageManifest manifest, string name) =>
        Dependencies(manifest).Keys.SingleOrDefault(id => id.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;

    private static bool EffectiveBundle(
        string id,
        bool declared,
        IReadOnlyDictionary<string, string>? installation,
        bool newDependency = false)
    {
        if (installation is null || !installation.TryGetValue(id, out var directory))
            return declared;
        var manifest = PackageManifest.Read(Path.Combine(directory, "package.json"));
        if (newDependency)
            manifest.AssertBundlePlatform();
        return manifest.HasBundleDeclaration;
    }

    private static (string Source, string? Version, bool Local) ParseSpecification(string spec)
    {
        if (Path.IsPathFullyQualified(spec) || spec.StartsWith("./", StringComparison.Ordinal) ||
            spec.StartsWith("../", StringComparison.Ordinal) || spec.StartsWith(@".\", StringComparison.Ordinal) ||
            spec.StartsWith(@"..\", StringComparison.Ordinal) || spec is "." or "..")
            return (Path.GetFullPath(spec), null, true);
        var parts = spec.Split('@', 2);
        ValidateIdentity(parts[0], "0.0.0");
        if (parts.Length == 2 && string.IsNullOrWhiteSpace(parts[1]))
            throw new ArgumentException("A package version is missing: " + spec);
        return (parts[0], parts.Length == 2 ? parts[1] : null, false);
    }
}

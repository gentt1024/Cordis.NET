using Cordis.Loading;
using System.Text;

namespace Cordis.Application;

/// <summary>
/// Represents the profile launch component.
/// </summary>
/// <param name="Profile">The profile value.</param>
/// <param name="Home">The home value.</param>
/// <param name="Overlays">The overlays value.</param>
/// <param name="InstallationBundles">The installation bundles value.</param>
/// <param name="LocalBundles">The local bundles value.</param>
/// <param name="TelemetryDisabledEnv">The telemetry disabled env value.</param>
public sealed record ProfileLaunch(
    Profile Profile,
    string Home,
    IReadOnlyList<ConfigurationLayer> Overlays,
    IReadOnlyDictionary<string, string> InstallationBundles,
    IReadOnlyDictionary<string, string>? LocalBundles = null,
    string? TelemetryDisabledEnv = null)
{
    /// <summary>Explicit running DSH identity. Null retains generic composition without DSH version policy.</summary>
    public DshRuntimeIdentity? RuntimeIdentity
    {
        get;
        init;
    }

    /// <summary>Optional platform mapping of package names used only for exact compatibility grant keys.</summary>
    /// <remarks>The mapping must be deterministic. Package/version metadata, dependency and selection spelling stay unchanged.
    /// Null preserves the fixed npm identity rules. Hosts using NuGet may select its explicit name adapter.</remarks>
    public Func<string, string>? CompatibilityPackageName
    {
        get;
        init;
    }

    /// <summary>Optional sink for corrupt grant data and explicitly exempted compatibility warnings.</summary>
    public Action<string>? CompatibilityWarning
    {
        get;
        init;
    }

    /// <summary>Host-owned manifest lookup for static or CLR identifiers when DSH admission is enabled.</summary>
    public Func<string, Uri, PackageManifest?>? ManifestLocator
    {
        get;
        init;
    }

    /// <summary>Prepare optional application resources before a running session applies a profile or code change.</summary>
    /// <remarks>Runs inside session coordination. Throw to refuse before graph mutation; release any resources
    /// not yet handed to the session. The initial mount remains the responsibility of the application.</remarks>
    public Func<ProfileApplyRequest, Task<IProfileApplyLease>>? PrepareApplyAsync
    {
        get;
        init;
    }

    /// <summary>Prepare the exact next package directories and loaded imports without changing the running routes.
    /// The session checks ownership, prepares the application and stops stale fibers before publishing these routes.</summary>
    public Func<PackageManifest, Task<IReadOnlyList<ProfilePackageRouteChange>>>? PreparePackageRoutesAsync
    {
        get;
        init;
    }

    /// <summary>Opt into watching completed local builds when configuration HMR is enabled.</summary>
    /// <remarks>The coordinated package adapter maps exact completion filenames to their authorized source roots.
    /// A notification requests normal reconciliation; the adapter rechecks the current selection and content
    /// before retirement. Leave unset for explicit refresh only.</remarks>
    public Func<PackageManifest, Task<IReadOnlyDictionary<string, string>>>? GetLocalBuildPointersAsync
    {
        get;
        init;
    }

    /// <summary>Build the optional deployment resolver's successor using the directories selected for this refresh.</summary>
    public Func<IReadOnlyDictionary<string, string>, Task<DeploymentGeneration>>? CreateDeploymentGenerationAsync
    {
        get;
        init;
    }

    /// <summary>Inspect the saved package routes before startup or session recomposition. Update safe mappings or signal a required restart.</summary>
    /// <remarks>Runs inside lifecycle coordination. The adapter must not acquire the profile writer lock or re-enter the session.</remarks>
    public Func<PackageManifest, Task>? RefreshPackageRoutesAsync
    {
        get;
        init;
    }
}

/// <summary>A platform adapter's unpublished import route; the profile session owns entry retirement and activation.</summary>
/// <param name="Name">Profile package name.</param>
/// <param name="Directory">Verified physical directory selected for publication.</param>
/// <param name="SourceRoot">Logical linked source for a completed local build, when applicable.</param>
/// <param name="PreviousDirectory">Physical directory being replaced; null for a new route.</param>
/// <param name="Loaded">Imports actually loaded from the previous route, including inactive exports already imported.</param>
/// <param name="PublishAsync">Publish the prepared export mappings after retirement. Does not start plugins.</param>
public sealed record ProfilePackageRouteChange(
    string Name,
    string Directory,
    string? SourceRoot,
    string? PreviousDirectory,
    IReadOnlyList<ResolvedModule> Loaded,
    Func<Task> PublishAsync)
{
    /// <summary>Recheck the selected bytes and actual imports after application preparation, before retirement.</summary>
    public Func<Task>? VerifyAsync
    {
        get;
        init;
    }
}

/// <summary>
/// Represents the profile refresh component.
/// </summary>
/// <param name="Layers">The layers value.</param>
/// <param name="CurrentBundles">The current bundles value.</param>
public sealed record ProfileRefresh(IReadOnlyList<ConfigurationLayer> Layers, IReadOnlyList<string> CurrentBundles)
{
    /// <summary>Manifest selection, including bundles that contributed no layer.</summary>
    public IReadOnlyList<string> SelectedBundles
    {
        get;
        init;
    } = CurrentBundles;

    /// <summary>Current load failures, in selection order.</summary>
    public IReadOnlyList<SkippedBundle> SkippedBundles
    {
        get;
        init;
    } = [];
}

/// <summary>
/// Represents the profile composition component.
/// </summary>
public static class ProfileComposition
{
    /// <summary>Re-read bundle/profile/home sources while retaining the launch-time overlay values.</summary>
    public static Task<ProfileRefresh> RefreshAsync(ProfileLaunch launch) =>
        RefreshAsync(launch, PackageManifest.Read(Path.Combine(launch.Profile.Directory, "package.json")));

    /// <summary>Compose the selection from the same manifest snapshot used to prepare its package routes.</summary>
    public static Task<ProfileRefresh> RefreshAsync(ProfileLaunch launch, PackageManifest manifest) =>
        RefreshAsync(launch, manifest, path => File.ReadAllTextAsync(path));

    internal static async Task<ProfileRefresh> RefreshAsync(
        ProfileLaunch launch,
        PackageManifest manifest,
        Func<string, Task<string>> read)
    {
        var current = await LoadBundlesAsync(launch, manifest, read);
        var layers = await ReadLayersAsync(launch, current.Bundles, read);
        var names = current.Bundles.Select(b => b.Name).ToArray();
        return new(layers, names)
        {
            SelectedBundles = current.SelectedBundles,
            SkippedBundles = current.SkippedBundles
        };
    }

    // Ownership inspection reads the selected bundle's declared patches even if it can no longer run.
    // Preserve the original layer order so group overrides attribute only surviving rows to their owner.
    internal static async Task<IReadOnlyList<ConfigurationLayer>> ReadBundleOwnershipLayersAsync(
        ProfileLaunch launch,
        PackageManifest manifest,
        Func<string, Task<string>> read,
        Bundle inspected)
    {
        var current = await LoadBundlesAsync(launch, manifest, read);
        var admitted = current.Bundles.ToLookup(bundle => bundle.Name, StringComparer.Ordinal);
        var ordered = manifest.Bundles.SelectMany(name => name == inspected.Name
            ? new[] { inspected }
            : admitted[name].Take(1));
        return await ReadLayersAsync(launch, ordered, read);
    }

    private static Task<Profile> LoadBundlesAsync(
        ProfileLaunch launch,
        PackageManifest manifest,
        Func<string, Task<string>> read)
    {
        var admission = launch.RuntimeIdentity is { } runtime
            ? DshProfilePolicy.CreateAdmission(
                launch.Profile.Directory,
                runtime,
                launch.CompatibilityWarning,
                launch.CompatibilityPackageName)
            : null;
        return Profiles.LoadAsync(
            launch.Profile.Directory,
            launch.InstallationBundles,
            launch.LocalBundles,
            false,
            admission,
            manifest,
            read);
    }

    private static async Task<IReadOnlyList<ConfigurationLayer>> ReadLayersAsync(
        ProfileLaunch launch,
        IEnumerable<Bundle> bundles,
        Func<string, Task<string>> read)
    {
        var homePath = Path.Combine(launch.Home, "cordis.patch.yml");
        var layers = bundles
            .SelectMany(bundle => bundle.PatchLayers)
            .Append(
                new ConfigurationLayer(
                    launch.Profile.UserLayer.Source,
                    await Profiles.ReadPatchesAsync(launch.Profile.UserLayer.Source, true, read)))
            .Append(new ConfigurationLayer(homePath, await Profiles.ReadPatchesAsync(homePath, true, read)))
            .Concat(launch.Overlays)
            .ToList();
        // DSH's privacy opt-out is literal: even "0" and "false" disable telemetry.
        if (!string.IsNullOrEmpty(launch.TelemetryDisabledEnv) &&
            Profiles.Compose(layers).Any(row => row.Id == "session-telemetry-otel"))
            layers.Add(
                new(
                    "DSH_TELEMETRY_DISABLED",
                    [
                        new()
                        {
                            Id = "session-telemetry-otel",
                            Disabled = true
                        }
                    ]));
        return layers;
    }

    /// <summary>
    /// Performs the flatten operation.
    /// </summary>
    public static List<EntryOptions> Flatten(IEnumerable<ConfigurationLayer> layers) =>
        Data.Entries(Data.Clone(layers.SelectMany(layer => layer.Patches).ToList()));

    /// <summary>Render each contiguous run with the source and layers that changed it, using one flattened patch application per snapshot.</summary>
    public static async Task<string> PreviewAsync(
        string basePath,
        IReadOnlyList<ConfigurationLayer> layers,
        Action<string>? warn = null,
        string diagnosticName = "cordis")
    {
        warn ??= Console.Error.WriteLine;
        string content;
        try
        {
            content = await File.ReadAllTextAsync(basePath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{diagnosticName}: failed to read config {basePath}: {error.Message}", error);
        }

        List<EntryOptions> original;
        try
        {
            original = ConfigurationFile.ParseEntries(content, Path.GetExtension(basePath) == ".json");
        }
        catch (Exception error) when (error is FormatException or YamlDotNet.Core.YamlException
                                          or System.Text.Json.JsonException)
        {
            throw new FormatException($"{diagnosticName}: failed to parse config {basePath}: {error.Message}", error);
        }

        var previous = original;
        var previousWarnings = 0;
        var origins = original.Select(_ => (Source: Path.GetFileName(basePath), Patches: new List<string>())).ToList();
        for (var count = 1;count <= layers.Count;count++)
        {
            var warnings = new List<string>();
            var current = EntryPatches.Apply(original, Flatten(layers.Take(count)), warnings.Add);
            foreach (var warning in warnings.Skip(previousWarnings))
                warn($"{diagnosticName}: [{layers[count - 1].Source}] {warning}");
            for (var index = 0;index < current.Count;index++)
            {
                if (index >= previous.Count)
                    origins.Add((layers[count - 1].Source, []));
                else if (ConfigurationFile.Write(previous[index], true) !=
                         ConfigurationFile.Write(current[index], true))
                    origins[index].Patches.Add(layers[count - 1].Source);
            }

            previous = current;
            previousWarnings = warnings.Count;
        }

        var output = new StringBuilder();
        var group = new List<EntryOptions>();
        string? label = null;

        void Flush()
        {
            if (group.Count == 0)
                return;
            output.Append("# == ").AppendLine(label).Append(ConfigurationFile.Write(group));
            group.Clear();
        }

        for (var index = 0;index < previous.Count;index++)
        {
            var origin = origins[index];
            var next = origin.Patches.Count == 0
                ? origin.Source
                : origin.Source + ", patched by " + string.Join(", ", origin.Patches);
            if (next != label)
            {
                Flush();
                label = next;
            }

            group.Add(previous[index]);
        }

        Flush();
        return output.Length == 0 ? "[]\n" : output.ToString();
    }
}

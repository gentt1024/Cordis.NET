namespace Cordis.Composition;

/// <summary>
/// Represents the configuration layer component.
/// </summary>
/// <param name="Source">The source value.</param>
/// <param name="Patches">The patches value.</param>
public sealed record ConfigurationLayer(string Source, List<EntryOptions> Patches);

/// <summary>
/// Ordered file layers are the authoritative bundle data. Legacy properties are views over those layers.
/// </summary>
/// <param name="Name">The name value.</param>
/// <param name="Directory">The directory value.</param>
/// <param name="PatchPath">The patch path value.</param>
/// <param name="Patches">The patches value.</param>
public sealed record Bundle(string Name, string Directory, string PatchPath, List<EntryOptions> Patches)
{
    private IReadOnlyList<ConfigurationLayer> layers =
        Array.AsReadOnly(new[] { new ConfigurationLayer(PatchPath, Patches) });

    /// <summary>The primary file source, or an empty string for an empty declaration. Assignment relabels only the primary layer.</summary>
    public string PatchPath
    {
        get => layers.FirstOrDefault()?.Source ?? "";
        init
        {
            layers = Array.AsReadOnly(
                layers.Count == 0
                    ? [new ConfigurationLayer(value, [])]
                    : layers
                        .Select((layer, index) => index == 0
                            ? layer with
                            {
                                Source = value
                            }
                            : layer)
                        .ToArray());
        }
    }

    /// <summary>All patch rows in file order. Single-file bundles retain their mutable list; multi-file bundles return a flattened copy.</summary>
    /// <remarks>Assignment replaces the entire bundle with one layer at the current primary source. Use PatchLayers to retain multiple file sources.</remarks>
    public List<EntryOptions> Patches
    {
        get => layers.Count == 1 ? layers[0].Patches : layers.SelectMany(layer => layer.Patches).ToList();
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            layers = Array.AsReadOnly(new[] { new ConfigurationLayer(PatchPath, value) });
        }
    }

    /// <summary>Declared patch sources in application order. Assignment relabels existing layers without changing their count.</summary>
    /// <exception cref="ArgumentException">The source count differs from the layer count. Assign PatchLayers to replace the declaration.</exception>
    public IReadOnlyList<string> PatchPaths
    {
        get => Array.AsReadOnly(layers.Select(layer => layer.Source).ToArray());
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count != layers.Count)
                throw new ArgumentException(
                    "PatchPaths must label every existing layer; use PatchLayers to change the declaration.",
                    nameof(PatchPaths));
            layers = Array.AsReadOnly(
                layers
                    .Select((layer, index) => layer with
                    {
                        Source = value[index]
                    })
                    .ToArray());
        }
    }

    /// <summary>Individual file layers preserve patch provenance and file-relative inserted modules.</summary>
    public IReadOnlyList<ConfigurationLayer> PatchLayers
    {
        get => layers;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            layers = Array.AsReadOnly(value.ToArray());
        }
    }
}

/// <summary>A selected bundle that contributed no layer, with its load or admission failure.</summary>
public sealed record SkippedBundle(string Name, string Reason);

/// <summary>
/// Represents the profile component.
/// </summary>
/// <param name="Name">The name value.</param>
/// <param name="Directory">The directory value.</param>
/// <param name="Bundles">The bundles value.</param>
/// <param name="UserLayer">The user layer value.</param>
public sealed record Profile(string Name, string Directory, IReadOnlyList<Bundle> Bundles, ConfigurationLayer UserLayer)
{
    /// <summary>Manifest selection, including bundles that failed to load.</summary>
    public IReadOnlyList<string> SelectedBundles
    {
        get;
        init;
    } = Bundles.Select(bundle => bundle.Name).ToArray();

    /// <summary>Failures in manifest selection order. Loading does not print diagnostics.</summary>
    public IReadOnlyList<SkippedBundle> SkippedBundles
    {
        get;
        init;
    } = [];

    /// <summary>
    /// Gets the layers value.
    /// </summary>
    public IEnumerable<ConfigurationLayer> Layers => Bundles.SelectMany(b => b.PatchLayers).Append(UserLayer);
}

/// <summary>Reads DSH composition metadata without treating npm dependencies as service injection.</summary>
public sealed class PackageManifest
{
    /// <summary>
    /// Gets the raw value.
    /// </summary>
    public EntryOptions Raw
    {
        get;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PackageManifest"/> type.
    /// </summary>
    public PackageManifest(EntryOptions raw) : this(raw, null)
    {
    }

    /// <summary>Anchor relative source declarations to the absolute directory containing this manifest.</summary>
    public PackageManifest(EntryOptions raw, string? directory)
    {
        if (directory is not null && !Path.IsPathFullyQualified(directory))
            throw new ArgumentException("The manifest directory must be absolute.", nameof(directory));
        Raw = raw;
        ManifestDirectory = directory is null ? null : Path.GetFullPath(directory);
    }

    internal string? ManifestDirectory
    {
        get;
    }

    /// <summary>
    /// Reads the requested value.
    /// </summary>
    public static PackageManifest Read(string path)
    {
        path = Path.GetFullPath(path);
        return new(
            ConfigurationFile.Parse(File.ReadAllText(path), true) as EntryOptions ??
            throw new FormatException($"Manifest {path} must be a JSON object."),
            Path.GetDirectoryName(path));
    }

    private IDictionary<string, object?>? Dsh => Raw.GetValueOrDefault("dsh") as IDictionary<string, object?>;

    /// <summary>Explicit source roots saved by the author. Build outputs are resolved separately for the requested configuration.</summary>
    public IReadOnlyList<DeploymentLinkedRoot> LinkedRoots =>
        (Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?> ?? new EntryOptions())
        .Where(pair => pair.Value is string value && value.StartsWith("link:", StringComparison.Ordinal))
        .Select(pair => new DeploymentLinkedRoot(pair.Key, LinkDirectory((string)pair.Value!)))
        .ToArray();

    /// <summary>Project/configuration identities saved by online registration. Each reopen needs a fresh host decision.</summary>
    public IReadOnlyDictionary<string, ManagedLocalSource> ManagedLocalSources
    {
        get
        {
            var sources = ManagedSources(Raw, false);
            var result = new Dictionary<string, ManagedLocalSource>(StringComparer.OrdinalIgnoreCase);
            if (sources is null)
                return result;
            var dependencies = Raw.GetValueOrDefault("dependencies") as IDictionary<string, object?>;
            foreach (var (name, value) in sources)
            {
                if (dependencies is null || !dependencies.TryGetValue(name, out var dependency) ||
                    dependency is not string link || !link.StartsWith("link:", StringComparison.Ordinal))
                    throw new FormatException($"Managed source '{name}' requires a matching link dependency.");
                var root = LinkDirectory(link);
                if (value is not EntryOptions entry || entry.GetValueOrDefault("project") is not string project ||
                    string.IsNullOrWhiteSpace(project) ||
                    entry.GetValueOrDefault("configuration") is not string configuration ||
                    string.IsNullOrWhiteSpace(configuration))
                    throw new FormatException($"Invalid managed source selection for '{name}'.");
                var fixedRoot = Path.IsPathFullyQualified(link["link:".Length..]);
                if (fixedRoot != Path.IsPathFullyQualified(project))
                    throw new FormatException(
                        $"Managed source '{name}' must relocate its project with its source root.");
                if (!fixedRoot)
                {
                    CheckRelativePath(project);
                    if (project.Split('/').Any(part => part is "" or "." or ".."))
                        throw new FormatException($"Managed project '{project}' must be inside its source root.");
                    project = Path.GetFullPath(project, root);
                }

                result.Add(name, new(project, configuration));
            }

            return result;
        }
    }

    internal static void SetManagedLocalSource(EntryOptions raw, string name, ManagedLocalSource? source)
    {
        var records = ManagedSources(raw, source is not null);
        if (source is null)
            records?.Remove(name);
        else
            records![name] = new EntryOptions
            {
                ["project"] = source.ProjectFile,
                ["configuration"] = source.Configuration
            };
    }

    private static EntryOptions? ManagedSources(EntryOptions raw, bool create)
    {
        var fields = raw;
        foreach (var key in new[] { "dsh", "profile", "localSources" })
        {
            if (!fields.TryGetValue(key, out var value))
            {
                if (!create)
                    return null;
                fields[key] = value = new EntryOptions();
            }

            fields = value as EntryOptions ?? throw new FormatException($"Profile field '{key}' must be an object.");
        }

        return fields;
    }

    /// <summary>Create a portable link declaration for an absolute source directory on the same volume as the manifest.</summary>
    public string CreateRelativeLink(string sourceDirectory)
    {
        if (!Path.IsPathFullyQualified(sourceDirectory))
            throw new ArgumentException("The selected source directory must be absolute.", nameof(sourceDirectory));
        var anchor = ManifestDirectory ??
            throw new InvalidOperationException("Relative links require the owning manifest directory.");
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory));
        var relative = Path.GetRelativePath(anchor, target).Replace(Path.DirectorySeparatorChar, '/');
        if (Path.IsPathRooted(relative) ||
            !string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(relative, anchor)),
                target,
                StringComparison.Ordinal))
            throw new ArgumentException(
                "Use an explicit absolute path for this source; it cannot be represented relative to this profile.",
                nameof(sourceDirectory));
        CheckRelativePath(relative);
        return "link:" + relative;
    }

    internal string LinkDirectory(string declaration)
    {
        var path = declaration["link:".Length..];
        if (Path.IsPathFullyQualified(path))
            return Path.GetFullPath(path);
        CheckRelativePath(path);
        return Path.GetFullPath(
            path,
            ManifestDirectory ??
            throw new FormatException($"Relative source '{declaration}' requires the owning manifest directory."));
    }

    private static void CheckRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains('\\') || path.Contains(':'))
            throw new FormatException($"Expected a relative path with '/' separators, got '{path}'.");
    }

    /// <summary>Per-dependency immutable restore graph identities selected with the package declarations.</summary>
    public IReadOnlyDictionary<string, string> RestoreGraphs
    {
        get
        {
            var value =
                (Dsh?.GetValueOrDefault("profile") as IDictionary<string, object?>)?.GetValueOrDefault("restore");
            if (value is null)
                return new Dictionary<string, string>();
            if (value is not IDictionary<string, object?> graphs)
                throw new FormatException("dsh.profile.restore must be an object.");
            return graphs.ToDictionary(
                pair => pair.Key,
                pair => pair.Value as string ?? throw new FormatException("A restore graph identity must be a string."),
                StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Gets the bundle patch value.
    /// </summary>
    public string? BundlePatch => BundlePatchFiles.FirstOrDefault();

    /// <summary>Whether this package declares bundle metadata, independently of its patch count.</summary>
    public bool HasBundleDeclaration => Dsh?.GetValueOrDefault("bundle") is IDictionary<string, object?>;

    /// <summary>Reject malformed or incompatible dsh.bundle.platforms before admitting a layer on this Host.</summary>
    public void AssertBundlePlatform()
    {
        if (Dsh?.GetValueOrDefault("bundle") is IDictionary<string, object?> bundle &&
            bundle.TryGetValue("platforms", out var declaration))
            BundlePlatform.Assert(declaration);
    }

    /// <summary>Ordered package-relative files. Invalid declarations fail rather than silently becoming plain packages.</summary>
    public IReadOnlyList<string> BundlePatchFiles
    {
        get
        {
            if (!HasBundleDeclaration)
                return [];
            var declared = ((IDictionary<string, object?>)Dsh!["bundle"]!).GetValueOrDefault("patch");
            if (declared is string path)
                return [path];
            if (declared is IEnumerable<object?> values)
                return values
                    .Select(value =>
                        value as string ?? throw new FormatException(
                            "dsh.bundle.patch must be a file path or a list of file paths."))
                    .ToArray();
            throw new FormatException("dsh.bundle.patch must be a file path or a list of file paths.");
        }
    }

    /// <summary>
    /// Gets the bundles value.
    /// </summary>
    public IReadOnlyList<string> Bundles
    {
        get
        {
            var declared =
                (Dsh?.GetValueOrDefault("profile") as IDictionary<string, object?>)?.GetValueOrDefault("bundles");
            return declared is null
                ? []
                : declared is IEnumerable<object?> values
                    ? values
                        .Select(value =>
                            value as string ?? throw new FormatException("Profile bundles must be strings."))
                        .ToArray()
                    : throw new FormatException("Profile bundles must be an array.");
        }
    }

    /// <summary>
    /// Gets the client package dependencies value.
    /// </summary>
    public IReadOnlyList<string> ClientPackageDependencies =>
        (Dsh?.GetValueOrDefault("client") as IDictionary<string, object?>)?.GetValueOrDefault("inject") is
        IEnumerable<object?> values
            ? values.Cast<string>().ToArray()
            : [];

    /// <summary>
    /// Performs the write operation.
    /// </summary>
    public void Write(string path) => File.WriteAllText(path, ConfigurationFile.Write(Raw, true));
}

/// <summary>
/// Represents the profiles component.
/// </summary>
public static class Profiles
{
    /// <summary>
    /// Resolves directory.
    /// </summary>
    public static string ResolveDirectory(string home, string name)
    {
        if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || name is "." or ".." or "node_modules")
            throw new ArgumentException($"Invalid profile name '{name}'.", nameof(name));
        return Path.Combine(home, "profiles", name);
    }

    /// <summary>
    /// Performs the initialize operation.
    /// </summary>
    public static void Initialize(string directory, IReadOnlyList<string> bundles)
    {
        System.IO.Directory.CreateDirectory(directory);
        InitializePatch(directory);
        InitializeFile(
            Path.Combine(directory, "package.json"),
            ConfigurationFile.Write(DefaultManifest(directory, bundles).Raw, true));
    }

    internal static PackageManifest DefaultManifest(string directory, IReadOnlyList<string> bundles) => new(
        new EntryOptions
        {
            ["name"] = "dsh-profile-" + Path.GetFileName(directory),
            ["private"] = true,
            ["dependencies"] = new EntryOptions(),
            ["dsh"] = new EntryOptions
            {
                ["profile"] = new EntryOptions
                {
                    ["bundles"] = bundles
                }
            }
        },
        Path.GetFullPath(directory));

    internal static void InitializePatch(string directory) =>
        InitializeFile(Path.Combine(directory, "cordis.patch.yml"), "[]\n");

    private static void InitializeFile(string path, string text)
    {
        if (File.Exists(path))
            return;
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, text);
            try
            {
                File.Move(temporary, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another initializer already published the complete file.
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Installation mappings have priority over profile mappings for bundle layers.</summary>
    public static Task<Profile> LoadAsync(
        string directory,
        IReadOnlyDictionary<string, string> installationBundles,
        IReadOnlyDictionary<string, string>? profileBundles = null,
        bool userLayer = true) =>
        LoadAsync(directory, installationBundles, profileBundles, userLayer, null);

    /// <summary>Load with an explicit bundle admission policy. Generic loading supplies no version policy.</summary>
    public static async Task<Profile> LoadAsync(
        string directory,
        IReadOnlyDictionary<string, string> installationBundles,
        IReadOnlyDictionary<string, string>? profileBundles,
        bool userLayer,
        Action<PackageManifest>? admitBundle)
        => await LoadAsync(
            directory,
            installationBundles,
            profileBundles,
            userLayer,
            admitBundle,
            PackageManifest.Read(Path.Combine(directory, "package.json")),
            path => File.ReadAllTextAsync(path));

    internal static async Task<Profile> LoadAsync(
        string directory,
        IReadOnlyDictionary<string, string> installationBundles,
        IReadOnlyDictionary<string, string>? profileBundles,
        bool userLayer,
        Action<PackageManifest>? admitBundle,
        PackageManifest manifest,
        Func<string, Task<string>> read)
    {
        directory = Path.GetFullPath(directory);
        var bundles = new List<Bundle>();
        var selected = manifest.Bundles;
        var skipped = new List<SkippedBundle>();
        foreach (var name in selected)
        {
            try
            {
                if (!installationBundles.TryGetValue(name, out var packageDirectory) &&
                    !(profileBundles?.TryGetValue(name, out packageDirectory) ?? false))
                    throw new FileNotFoundException($"Cannot resolve profile bundle '{name}'.");
                var bundleManifest = new PackageManifest(
                    (EntryOptions)ConfigurationFile.Parse(
                        await read(Path.Combine(packageDirectory!, "package.json")),
                        true)!,
                    Path.GetFullPath(packageDirectory!));
                if (!bundleManifest.HasBundleDeclaration)
                    throw new FormatException($"Profile bundle '{name}' declares no dsh.bundle in its package.json.");
                bundles.Add(await ReadBundleAsync(name, packageDirectory!, bundleManifest, read, admitBundle));
            }
            catch (Exception error)
            {
                skipped.Add(new(name, error.Message));
            }
        }

        var userPath = Path.Combine(directory, "cordis.patch.yml");
        return new(
            Path.GetFileName(directory),
            directory,
            bundles,
            new(userPath, userLayer ? await ReadPatchesAsync(userPath, true, read) : []))
        {
            SelectedBundles = selected,
            SkippedBundles = skipped
        };
    }

    internal static Task<Bundle> ReadBundleAsync(
        string name,
        string directory,
        PackageManifest manifest,
        Func<string, Task<string>>? read = null,
        Action<PackageManifest>? admitBundle = null)
    {
        manifest.AssertBundlePlatform();
        admitBundle?.Invoke(manifest);
        return ReadBundlePatchesAsync(name, directory, manifest, read);
    }

    internal static async Task<Bundle> ReadBundlePatchesAsync(
        string name,
        string directory,
        PackageManifest manifest,
        Func<string, Task<string>>? read = null)
    {
        var paths = manifest.BundlePatchFiles.Select(path => Path.GetFullPath(Path.Combine(directory, path))).ToArray();
        var layers = new List<ConfigurationLayer>();
        foreach (var path in paths)
            layers.Add(new(path, await ReadPatchesAsync(path, false, read ?? (file => File.ReadAllTextAsync(file)))));
        // Publish only after every declared file succeeds; an earlier prefix never leaks.
        return new(name, directory, paths.FirstOrDefault() ?? "", [])
        {
            PatchLayers = layers
        };
    }

    /// <summary>Report each skipped selection once when the caller elects to report this load.</summary>
    public static void ReportSkippedBundles(Profile profile, Action<string> report, string diagnosticName = "cordis")
    {
        foreach (var skipped in profile.SkippedBundles)
            report(
                $"{diagnosticName}: skipping profile bundle {ConfigurationFile.Write(skipped.Name, true).TrimEnd()}: {skipped.Reason}");
    }

    /// <summary>
    /// Reads patches async.
    /// </summary>
    public static async Task<List<EntryOptions>> ReadPatchesAsync(string path, bool optional = false)
        => await ReadPatchesAsync(path, optional, file => File.ReadAllTextAsync(file));

    internal static async Task<List<EntryOptions>> ReadPatchesAsync(
        string path,
        bool optional,
        Func<string, Task<string>> read)
    {
        List<EntryOptions> patches;
        try
        {
            patches = ConfigurationFile.ParseEntries(await read(path), Path.GetExtension(path) == ".json");
        }
        catch (FileNotFoundException) when (optional)
        {
            return [];
        }
        catch (DirectoryNotFoundException) when (optional)
        {
            return [];
        }

        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;

        void Anchor(EntryOptions entry)
        {
            if (Path.IsPathRooted(entry.Name) || entry.Name.StartsWith("./", StringComparison.Ordinal) ||
                entry.Name.StartsWith("../", StringComparison.Ordinal))
                entry.Name = new Uri(Path.GetFullPath(entry.Name, baseDirectory)).AbsoluteUri;
            if (entry.Group && entry.Config is IEnumerable<object?>)
                foreach (var child in Data.Entries(entry.Config))
                    Anchor(child);
        }

        foreach (var patch in patches)
            if (patch.TryGetValue("insert", out var insertion) && Data.Truthy(insertion))
                foreach (var entry in Data.Entries(insertion))
                    Anchor(entry);
        return patches;
    }

    /// <summary>
    /// Performs the compose operation.
    /// </summary>
    public static List<EntryOptions> Compose(IEnumerable<ConfigurationLayer> layers, Action<string>? warn = null)
    {
        var patches = Data.Entries(Data.Clone(layers.SelectMany(layer => layer.Patches).ToList()));
        return EntryPatches.Apply([], patches, warn);
    }

    /// <summary>
    /// Performs the preview operation.
    /// </summary>
    public static string
        Preview(IEnumerable<ConfigurationLayer> layers, bool json = false, Action<string>? warn = null) =>
        ConfigurationFile.Write(Compose(layers, warn), json);
}

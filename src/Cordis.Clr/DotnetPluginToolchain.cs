using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Cordis.Composition;
using NuGet.Common;
using NuGet.Protocol.Core.Types;

namespace Cordis.Clr;

/// <summary>NuGet acquisition and SDK preparation for explicitly declared CLR plugins in one profile.</summary>
/// <remarks>The resolver is borrowed and must outlive the session. Sources are host-selected local feeds or NuGet v3
/// service indexes. Builds require explicit approval because package targets can execute code. This is not a sandbox.</remarks>
[RequiresDynamicCode(
    "NuGet plugin deployment uses the ordinary CLR; Native AOT applications must republish static plugins.")]
[RequiresUnreferencedCode("External plugin entry types are explicitly named in package metadata.")]
public sealed partial class DotnetPluginToolchain : IProfilePackageToolchain, IProfileLocalSourceToolchain, IDisposable
{
    private readonly string profileDirectory;
    private readonly string packagesDirectory;
    private readonly string workDirectory;
    private readonly ClrModuleResolver resolver;
    private readonly string dotnet;

    private readonly HttpClient http = new()
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    private readonly Dictionary<string, BundleRoute> activeRoutes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> withdrawn = new(StringComparer.OrdinalIgnoreCase);
    private readonly string[] sources;

    /// <summary>Initialize explicit routes for installed packages recorded in the profile, without loading their code.</summary>
    /// <remarks>An empty source whitelist permits installed applications to run offline; acquisition still requires an explicitly selected source.</remarks>
    public DotnetPluginToolchain(
        string profileDirectory,
        ClrModuleResolver resolver,
        IEnumerable<string> sources,
        string dotnetCommand = "dotnet") : this(profileDirectory, resolver, sources, dotnetCommand, true)
    {
    }

    /// <summary>Open only the acquisition adapter. Missing deployments need not be loaded to repair the profile.</summary>
    public static DotnetPluginToolchain OpenOffline(
        string profileDirectory,
        ClrModuleResolver resolver,
        IEnumerable<string> sources,
        string dotnetCommand = "dotnet") => new(profileDirectory, resolver, sources, dotnetCommand, false);

    private DotnetPluginToolchain(
        string profileDirectory,
        ClrModuleResolver resolver,
        IEnumerable<string> sources,
        string dotnetCommand,
        bool register)
    {
        this.profileDirectory = Path.GetFullPath(profileDirectory);
        packagesDirectory = Path.Combine(this.profileDirectory, ".cordis", "packages");
        workDirectory = Path.Combine(this.profileDirectory, ".cordis", "work");
        this.resolver = resolver;
        dotnet = dotnetCommand;
        this.sources = sources.Select(NormalizeSource).Distinct(StringComparer.Ordinal).ToArray();
        Bundles = new BundleDirectories(activeRoutes);
        if (register)
            RegisterSavedProfile(PackageManifest.Read(Path.Combine(this.profileDirectory, "package.json")));
    }

    /// <summary>Supply this live read-only map as ProfileLaunch.LocalBundles. Removal releases the package route.</summary>
    public IReadOnlyDictionary<string, string> Bundles
    {
        get;
    }

    /// <summary>The host-approved sources. Inspect/prepare never fall back to machine-wide NuGet configuration.</summary>
    public IReadOnlyList<string> Sources => Array.AsReadOnly(sources);

    /// <summary>NuGet identities ignore case; retain an existing profile's spelling for its manifest and bundle selection.</summary>
    public string ResolvePackageName(string name)
    {
        ValidateIdentity(name, "0.0.0");
        var dependencies =
            PackageManifest.Read(Path.Combine(profileDirectory, "package.json")).Raw.GetValueOrDefault("dependencies")
                as IDictionary<string, object?>;
        return activeRoutes
            .Keys.Concat(withdrawn)
            .Concat(dependencies?.Keys ?? [])
            .FirstOrDefault(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)) ?? name;
    }

    /// <summary>Map a NuGet package name to its stable compatibility key, preserving exact version text elsewhere.</summary>
    /// <remarks>Assign explicitly to ProfileLaunch.CompatibilityPackageName for a NuGet host. Scoped npm names
    /// and other non-NuGet names are unchanged; the default DSH policy never uses this adapter implicitly.</remarks>
    public static string NormalizeCompatibilityPackageName(string name) =>
        ValidIdentity(name, "0.0.0") ? name.ToLowerInvariant() : name;

    /// <summary>Read metadata for this adapter's registered NuGet modules before importing their code.</summary>
    /// <remarks>Supply as ProfileLaunch.ManifestLocator when enabling DSH admission. It reads deployed manifests,
    /// including their original package-name spelling; it does not load assemblies or rewrite metadata.</remarks>
    public PackageManifest? LocateManifest(string specifier, Uri parent)
    {
        if (specifier.StartsWith("nuget:", StringComparison.Ordinal))
        {
            var name = specifier["nuget:".Length..].Split('/')[0];
            if (activeRoutes.TryGetValue(name, out var route))
                return PackageManifest.Read(Path.Combine(route.Directory, "package.json"));
        }

        return DshProfilePolicy.LocateManifest(specifier, parent);
    }

    /// <inheritdoc />
    public async Task<PackageInspection> InspectAsync(
        PackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(request.Name, request.Version);
        var bytes = await AcquireAsync(request, cancellationToken);
        using var archive = new ZipArchive(new MemoryStream(bytes));
        var metadata = ReadMetadata(archive, request);
        return CreateInspection(request, Convert.ToHexString(SHA256.HashData(bytes)), metadata);
    }

    private static PackageInspection CreateInspection(PackageRequest request, string hash, EntryOptions? metadata)
    {
        var manifest = new EntryOptions
        {
            ["name"] = request.Name,
            ["version"] = request.Version,
        };
        if (metadata?.TryGetValue("peerDependencies", out var peers) == true)
            manifest["peerDependencies"] = peers;
        if (metadata?.TryGetValue("engines", out var engines) == true)
            manifest["engines"] = engines;
        return new(request, hash, metadata?.GetValueOrDefault("description") as string ?? "", true)
        {
            ManifestJson = ConfigurationFile.Write(manifest, true)
        };
    }

    /// <summary>Query available exact versions from the selected feed without executing package targets.</summary>
    public async Task<IReadOnlyList<string>> VersionsAsync(
        string name,
        string source,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(name, "0.0.0");
        source = SelectedSource(source);
        if (nugetSettings is { } settings)
        {
            var resource = await FindPackagesAsync(QuerySource(settings, name, source), cancellationToken);
            using var cache = new SourceCacheContext
            {
                NoCache = true,
                DirectDownload = true
            };
            var versions = await resource.GetAllVersionsAsync(name, cache, NullLogger.Instance, cancellationToken);
            return versions.Select(version => version.ToNormalizedString()).ToArray();
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.IsFile)
        {
            var versions = new List<string>();
            foreach (var file in Directory.EnumerateFiles(source, "*.nupkg"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var archive = ZipFile.OpenRead(file);
                var identity = ReadIdentity(archive);
                if (string.Equals(identity.Name, name, StringComparison.OrdinalIgnoreCase))
                    versions.Add(identity.Version);
            }

            return versions.AsReadOnly();
        }

        var address = await PackageBaseAddressAsync(uri, cancellationToken);
        using var document = JsonDocument.Parse(
            await http.GetByteArrayAsync(new Uri(address, name.ToLowerInvariant() + "/index.json"), cancellationToken));
        return document
            .RootElement.GetProperty("versions")
            .EnumerateArray()
            .Select(value => value.GetString()!)
            .ToArray();
    }

    /// <inheritdoc />
    public async Task<PreparedPackage> PrepareAsync(
        PackageInspection inspection,
        bool buildApproved,
        Action<string> output,
        CancellationToken cancellationToken = default)
    {
        if (!buildApproved)
            throw new InvalidOperationException("Package SDK preparation requires host build-execution approval.");
        var request = inspection.Request;
        ValidateIdentity(request.Name, request.Version);
        var bytes = await AcquireAsync(request, cancellationToken);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != inspection.ContentHash)
            throw new InvalidOperationException("Package contents changed after inspection.");
        using var archive = new ZipArchive(new MemoryStream(bytes));
        var metadata = ReadMetadata(archive, request);
        var work = Path.Combine(workDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // Every process writes its own staging tree. A crashed owner cannot leave a child writing a later operation's output.
            var settings = nugetSettings;
            if (settings is not null)
            {
                using var input = new MemoryStream(bytes, writable: false);
                await SeedInspectedRootAsync(
                    settings,
                    work,
                    request.Source,
                    request.Name,
                    request.Version,
                    input,
                    cancellationToken);
            }
            else
            {
                var feed = Directory.CreateDirectory(Path.Combine(work, "feed")).FullName;
                await File.WriteAllBytesAsync(
                    Path.Combine(feed, request.Name + "." + request.Version + ".nupkg"),
                    bytes,
                    cancellationToken);
                await WriteNuGetConfigAsync(work, request.Name, feed, cancellationToken);
            }

            var projectPath = await WriteRestoreProjectAsync(
                work,
                request.Name,
                "[" + request.Version + "]",
                cancellationToken);
            var sourceArguments = RestoreSourceArguments(work, settings, out var acquisitionEnvironment);
            var runRecord = Path.Combine(profileDirectory, ".cordis", "package-run.json");
            await RunPreparationSdkAsync(
                [
                    "restore", projectPath, .. sourceArguments,
                    "-p:ExcludeRestorePackageImports=true"
                ],
                work,
                runRecord,
                output,
                cancellationToken,
                acquisitionEnvironment);
            var restoredArchive = Path.Combine(
                work,
                "cache",
                request.Name.ToLowerInvariant(),
                request.Version.ToLowerInvariant(),
                request.Name.ToLowerInvariant() + "." + request.Version.ToLowerInvariant() + ".nupkg");
            await VerifyInspectedRootAsync();
            var outputDirectory = Path.Combine(work, "bundle");
            await RunPreparationSdkAsync(
                ["publish", projectPath, "--no-restore", "-c", "Release", "-o", outputDirectory],
                work,
                runRecord,
                output,
                cancellationToken);
            await VerifyInspectedRootAsync();
            await WritePluginBundleAsync(outputDirectory, request, metadata, inspection.Description, cancellationToken);
            return new(request.Name, request.Version, outputDirectory)
            {
                PublicationDirectory = PackageDirectory(request.Name, request.Version)
            };

            async Task VerifyInspectedRootAsync()
            {
                using var restored = File.OpenRead(restoredArchive);
                var hash = await SHA256.HashDataAsync(restored, cancellationToken);
                if (Convert.ToHexString(hash) != inspection.ContentHash)
                    throw new InvalidOperationException(
                        "The restored root package differs from the inspected archive.");
            }
        }
        catch (Exception error) when (error is not PackageToolException)
        {
            throw new PackageToolException(error.Message, work, cancelled: error is OperationCanceledException);
        }
    }

    private static async Task WritePluginBundleAsync(
        string outputDirectory,
        PackageRequest request,
        EntryOptions metadata,
        string description,
        CancellationToken cancellationToken)
    {
        var assembly = RequiredString(metadata, "assembly");
        _ = ReadExports(metadata);
        if (Path.GetFileName(assembly) != assembly ||
            !assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Path.Combine(outputDirectory, assembly)))
            throw new FormatException("The declared plugin assembly must be a published DLL filename.");
        object patches = metadata.GetValueOrDefault("patches") is IEnumerable<object?> rows
            ? Data.Entries(rows)
            : ClrBundleMetadata.DefaultPatches(request.Name);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "cordis.patch.yml"),
            ConfigurationFile.Write(patches),
            cancellationToken);
        var manifest = ClrBundleMetadata.Manifest(request.Name, request.Version, description, metadata);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "package.json"),
            ConfigurationFile.Write(manifest, true),
            cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "cordis.plugin.json"),
            ConfigurationFile.Write(metadata, true),
            cancellationToken);
        // ADR starts from the declared plugin DLL, not the SDK's preparation project.
        File.Copy(
            Path.Combine(outputDirectory, "PluginDeployment.deps.json"),
            Path.Combine(outputDirectory, Path.ChangeExtension(assembly, ".deps.json")),
            overwrite: true);
    }

    /// <inheritdoc />
    public Task PublishAsync(PreparedPackage package, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateIdentity(package.Name, package.Version);
        RequireOwned(package.Directory, workDirectory);
        var destination = PackageDirectory(package.Name, package.Version);
        var receipt = BundleFiles.ReceiptPath(destination);
        RequireOwned(destination, packagesDirectory);
        RequireOwned(receipt, packagesDirectory);
        if (Directory.Exists(destination))
        {
            var retained = BundleFiles.Verify(destination);
            VerifyDeploymentIdentity(package.Name, destination);
            if (!BundleFiles.Matches(package.Directory, retained))
                throw new DeploymentRestartRequiredException(
                    "The retained immutable deployment differs from the prepared package; use another exact version.",
                    "package-moved");
            try
            {
                if (!activeRoutes.ContainsKey(package.Name))
                    Register(package.Name, new(destination, BundleSource.ProfileVersionDirectory));
                Directory.Delete(package.Directory, recursive: true);
            }
            catch (Exception error)
            {
                throw new PackageToolException(error.Message, destination, published: true);
            }

            return Task.CompletedTask;
        }

        if (File.Exists(destination))
            throw new PackageToolException(
                "A deployment directory already exists; inspect its residual state before retrying.",
                destination);
        if (File.Exists(receipt) || Directory.Exists(receipt))
            throw new PackageToolException(
                "A deployment receipt already exists; inspect its residual state before retrying.",
                receipt);
        var published = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(package.Directory, destination);
            published = true;
            BundleFiles.Record(destination);
            // Existing routes stay bound to their running version until a fresh resolver reads the saved dependency.
            if (!activeRoutes.ContainsKey(package.Name))
                Register(package.Name, new(destination, BundleSource.ProfileVersionDirectory));
            else
                BundleFiles.Verify(destination);
        }
        catch (Exception error)
        {
            // Files may already have moved even when route registration fails. Preserve the real
            // location so callers can report a partially published deployment without retrying it.
            throw new PackageToolException(
                error.Message,
                published ? destination : package.Directory,
                published: published);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task RemoveAsync(string name, CancellationToken cancellationToken = default)
    {
        if (!activeRoutes.TryGetValue(name, out var route))
        {
            if (!withdrawn.Contains(name))
                throw new KeyNotFoundException("No profile-owned CLR deployment is registered.");
            cancellationToken.ThrowIfCancellationRequested();
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        VerifyRegisteredBundle(name, route);
        foreach (var specifier in route.RegisteredSpecifiers)
        {
            // Once withdrawal begins, finish every export even if the caller cancels.
            await resolver.RemoveAsync(specifier, CancellationToken.None);
        }

        var registeredName = activeRoutes.Keys.First(existing => string.Equals(
            existing,
            name,
            StringComparison.OrdinalIgnoreCase));
        activeRoutes.Remove(name);
        withdrawn.Add(registeredName);
        // Keep artifacts: other processes, lazy loads and Workers may still use the files.
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ResolvedModule>> GetLoadedModulesAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!activeRoutes.TryGetValue(name, out var route))
            return Task.FromResult<IReadOnlyList<ResolvedModule>>([]);
        return resolver.GetLoadedModulesAsync(route.RegisteredSpecifiers, cancellationToken);
    }

    private void VerifyDeploymentIdentity(string name, string directory)
    {
        var identity = PackageManifest.Read(Path.Combine(directory, "package.json"));
        if (!string.Equals(
                identity.Raw.GetValueOrDefault("name") as string,
                name,
                StringComparison.OrdinalIgnoreCase) ||
            identity.Raw.GetValueOrDefault("version") is not string version ||
            !string.Equals(
                Path.GetFullPath(directory),
                PackageDirectory(name, version),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("The deployed package identity differs from its version directory.");
    }

    // The selected local build and restore graph validate their identities while resolving their outputs.
    // A version directory must instead match its profile-owned location and manifest version.
    private enum BundleSource
    {
        ProfileVersionDirectory,
        LockedRestoreGraph,
        CompletedLocalBuild
    }

    private sealed record BundleRoute(string Directory, BundleSource Source, LocalSourceFacts? LocalSource = null)
    {
        public string[] RegisteredSpecifiers
        {
            get;
            init;
        } = [];
    }

    // ProfileLaunch holds this live view while installs and removals update the route table.
    private sealed class BundleDirectories(Dictionary<string, BundleRoute> routes)
        : IReadOnlyDictionary<string, string>
    {
        public int Count => routes.Count;
        public IEnumerable<string> Keys => routes.Keys;
        public IEnumerable<string> Values => routes.Values.Select(route => route.Directory);
        public string this[string name] => routes[name].Directory;
        public bool ContainsKey(string name) => routes.ContainsKey(name);

        public bool TryGetValue(string name, [MaybeNullWhen(false)] out string directory)
        {
            if (routes.TryGetValue(name, out var route))
            {
                directory = route.Directory;
                return true;
            }

            directory = null;
            return false;
        }

        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() =>
            routes.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Directory)).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private void VerifyRegisteredBundle(string name, BundleRoute route)
    {
        var directory = route.Directory;
        if (route.Source == BundleSource.ProfileVersionDirectory)
        {
            RequireOwned(directory, packagesDirectory);
            VerifyVersionDirectory(name, directory);
            return;
        }

        if (route.LocalSource?.OutputIdentity is { } identity)
        {
            CheckPhysicalPath(directory);
            LocalBuildFiles.VerifyIdentity(directory, identity);
        }
        else
            BundleFiles.Verify(directory);

        if (!string.Equals(
                PackageManifest.Read(Path.Combine(directory, "package.json")).Raw.GetValueOrDefault("name") as string,
                name,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The registered bundle has a different package identity.");
    }

    private void VerifyVersionDirectory(string name, string directory)
    {
        BundleFiles.Verify(directory);
        VerifyDeploymentIdentity(name, directory);
    }

    private void Register(string name, BundleRoute route)
    {
        var directory = route.Directory;
        if (route.LocalSource is { } facts)
            VerifySourceSelection(facts);
        if (route.Source == BundleSource.ProfileVersionDirectory)
            VerifyVersionDirectory(name, directory);

        RegisterPrepared(name, route, ExportDefinitions(name, directory));
    }

    private static Dictionary<string, ClrModuleDefinition> ExportDefinitions(string name, string directory)
    {
        var metadata = (EntryOptions)ConfigurationFile.Parse(
            File.ReadAllText(Path.Combine(directory, "cordis.plugin.json")),
            true)!;
        var assembly = RequiredString(metadata, "assembly");
        return ReadExports(metadata)
            .ToDictionary(
                export => ModuleName(name, export.Subpath),
                export => new ClrModuleDefinition(directory, assembly, export.EntryType),
                StringComparer.Ordinal);
    }

    private void RegisterPrepared(string name, BundleRoute route, Dictionary<string, ClrModuleDefinition> definitions)
    {
        foreach (var (specifier, definition) in definitions)
            resolver.Register(specifier, definition);
        activeRoutes.Add(
            name,
            route with
            {
                RegisteredSpecifiers = definitions.Keys.ToArray()
            });
        withdrawn.Remove(name);
    }

    /// <summary>Physically delete one unreferenced exact version or restore graph after all hosts, Workers and other owners have stopped.</summary>
    /// <remarks>This is an explicit offline deployment operation, not an ALC cleanup hook. It refuses an active
    /// profile writer under the existing lock protocol. The caller excludes other consumers and uncoordinated writers.
    /// A still-recorded version is refused. Failure may
    /// leave files and reports the retained path; no GC, automatic scan or whole-filesystem rollback occurs.</remarks>
    public static Task DeleteRetainedArtifactAsync(
        string profileDirectory,
        string name,
        string version,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var graph = IsGraph(version);
        ValidateIdentity(name, graph ? "0.0.0" : version);
        var profile = Path.GetFullPath(profileDirectory);
        var directory = Path.Combine(
            profile,
            ".cordis",
            graph ? "nuget" : "packages",
            name.ToLowerInvariant(),
            graph ? version : version.ToLowerInvariant());
        RequireOwned(directory, profile);
        var receipt = graph ? null : BundleFiles.ReceiptPath(directory);
        if (receipt is not null)
            RequireOwned(receipt, profile);
        var manifestPath = Path.Combine(profile, "package.json");
        using var writer = new FileStream(
            manifestPath + ".cordis-lock",
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            1,
            FileOptions.DeleteOnClose);
        var manifest = PackageManifest.Read(manifestPath);
        if (graph && manifest.RestoreGraphs.Any(binding =>
                binding.Key.Equals(name, StringComparison.OrdinalIgnoreCase) && binding.Value == version))
            throw new InvalidOperationException("The profile still references this restore graph.");
        if (!graph && manifest.Raw.TryGetValue("dependencies", out var declaration))
        {
            if (declaration is not IDictionary<string, object?> dependencies)
                throw new FormatException("Profile dependencies must be an object when declared.");
            foreach (var (dependencyName, dependencyValue) in dependencies)
            {
                if (!string.Equals(dependencyName, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dependencyValue is not string dependencyVersion)
                    throw new FormatException("The package dependency must declare a version string.");
                if (string.Equals(dependencyVersion, version, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The profile still references this package version.");
            }
        }

        try
        {
            if (File.Exists(directory))
                throw new IOException("The retained artifact path is not a directory.");
            if (Directory.Exists(directory))
            {
                BundleFiles.ValidateTree(directory);
                Directory.Delete(directory, recursive: true);
            }

            if (receipt is not null)
                File.Delete(receipt);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new PackageToolException(
                error.Message,
                Directory.Exists(directory) || File.Exists(directory) ? directory : receipt ?? directory);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetRetainedDirectories(string name)
    {
        ValidateIdentity(name, "0.0.0");
        var retained = new List<string>();
        foreach (var root in new[] { packagesDirectory, Path.Combine(profileDirectory, ".cordis", "nuget") })
        {
            var directory = Path.Combine(root, name.ToLowerInvariant());
            RequireOwned(directory, profileDirectory);
            if (Directory.Exists(directory))
                retained.AddRange(Directory.GetDirectories(directory).Order(StringComparer.Ordinal));
        }

        return retained;
    }

    private async Task<byte[]> AcquireAsync(PackageRequest request, CancellationToken token)
    {
        var source = SelectedSource(request.Source);
        if (nugetSettings is { } settings)
            return await ReadConfiguredPackageAsync(
                QuerySource(settings, request.Name, source),
                request.Name,
                request.Version,
                token);
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.IsFile)
        {
            foreach (var file in Directory.EnumerateFiles(source, "*.nupkg"))
            {
                token.ThrowIfCancellationRequested();
                using var archive = ZipFile.OpenRead(file);
                var identity = ReadIdentity(archive);
                if (string.Equals(identity.Name, request.Name, StringComparison.OrdinalIgnoreCase) &&
                    identity.Version == request.Version)
                    return await File.ReadAllBytesAsync(file, token);
            }

            throw new FileNotFoundException(
                $"Package {request.Name}@{request.Version} is absent from the selected feed.");
        }

        var address = await PackageBaseAddressAsync(uri, token);
        var name = request.Name.ToLowerInvariant();
        var version = request.Version.ToLowerInvariant();
        return await http.GetByteArrayAsync(new Uri(address, $"{name}/{version}/{name}.{version}.nupkg"), token);
    }

    private async Task<Uri> PackageBaseAddressAsync(Uri source, CancellationToken token)
    {
        using var document = JsonDocument.Parse(await http.GetByteArrayAsync(source, token));
        var resource = document
            .RootElement.GetProperty("resources")
            .EnumerateArray()
            .First(value => value.GetProperty("@type").GetString() == "PackageBaseAddress/3.0.0");
        var address = new Uri(resource.GetProperty("@id").GetString()!);
        if (address.Scheme is not ("https" or "http"))
            throw new FormatException("NuGet resources must use HTTP(S).");
        return address;
    }

    private string SelectedSource(string source)
    {
        source = NormalizeSource(source);
        return sources.FirstOrDefault(endpoint => SameEndpoint(endpoint, source)) ??
            throw new ArgumentException("The source is not in the host-selected source list.", nameof(source));
    }

    private static string NormalizeSource(string source)
    {
        if (!Path.IsPathFullyQualified(source) && Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            if (!uri.IsFile)
                return uri.Scheme is "https" or "http"
                    ? uri.AbsoluteUri
                    : throw new ArgumentException("A feed must be a directory or HTTP(S) NuGet v3 index.");
            source = uri.LocalPath;
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
    }

    private static bool SameEndpoint(string left, string right) =>
        left == right || (Path.IsPathFullyQualified(left) && Path.IsPathFullyQualified(right) &&
            SameLocalPath(left, right));

    private static bool SameLocalPath(string left, string right)
    {
        if (left == right)
            return true;
        if (!OperatingSystem.IsWindows() || !string.Equals(left, right, StringComparison.OrdinalIgnoreCase) ||
            !Path.Exists(left) || !Path.Exists(right))
            return false;

        // Check each spelling against the directory that owns it. An NTFS directory or UNC
        // server can contain distinct case variants even when its parent is case-insensitive.
        var first = new DirectoryInfo(left);
        var second = new DirectoryInfo(right);
        while (first.Parent is { } parent && second.Parent is { } otherParent)
        {
            if (first.Name != second.Name && parent
                    .EnumerateFileSystemInfos()
                    .Count(entry => string.Equals(entry.Name, first.Name, StringComparison.OrdinalIgnoreCase)) != 1)
                return false;
            first = parent;
            second = otherParent;
        }

        // Drive letters are case-insensitive. Keep the server/share spelling for UNC roots.
        return first.FullName == second.FullName || (first.FullName.Length == 3 && first.FullName[1] == ':');
    }

    private static (string Name, string Version) ReadIdentity(ZipArchive archive)
    {
        var entry = archive.Entries.Single(item =>
            item.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        using var stream = entry.Open();
        var metadata = XDocument.Load(stream).Root!.Elements().Single(element => element.Name.LocalName == "metadata");
        return (metadata.Elements().Single(element => element.Name.LocalName == "id").Value,
            metadata.Elements().Single(element => element.Name.LocalName == "version").Value);
    }

    private static EntryOptions ReadMetadata(ZipArchive archive, PackageRequest request)
    {
        var identity = ReadIdentity(archive);
        if (!string.Equals(identity.Name, request.Name, StringComparison.OrdinalIgnoreCase) ||
            identity.Version != request.Version)
            throw new FormatException("The package identity differs from the requested exact version.");
        var entry = archive.GetEntry("cordis.plugin.json") ??
            throw new FormatException("The NuGet package declares no cordis.plugin.json.");
        using var reader = new StreamReader(entry.Open());
        var metadata = ConfigurationFile.Parse(reader.ReadToEnd(), true) as EntryOptions ??
            throw new FormatException("Plugin metadata must be an object.");
        _ = RequiredString(metadata, "assembly");
        _ = ReadExports(metadata);
        return metadata;
    }

    private static string RequiredString(EntryOptions metadata, string key) =>
        metadata.GetValueOrDefault(key) is string value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new FormatException($"Plugin metadata requires {key}.");

    private static IReadOnlyList<(string Subpath, string EntryType)> ReadExports(EntryOptions metadata)
    {
        var result = new List<(string Subpath, string EntryType)>
        {
            (".", RequiredString(metadata, "entryType"))
        };
        if (!metadata.TryGetValue("exports", out var exports))
            return result;
        if (exports is not IDictionary<string, object?> entries)
            throw new FormatException("Plugin exports must map explicit './subpath' names to CLR entry type names.");
        foreach (var (subpath, entryType) in entries)
        {
            if (!subpath.StartsWith("./", StringComparison.Ordinal) ||
                subpath[2..].Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or "..") ||
                subpath.IndexOfAny(['\\', '?', '#', ':']) >= 0 ||
                entryType is not string type || string.IsNullOrWhiteSpace(type))
                throw new FormatException(
                    "Plugin exports require explicit './subpath' names and nonempty CLR entry type names.");
            result.Add((subpath, type));
        }

        return result;
    }

    private static string ModuleName(string name, string subpath = ".") =>
        "nuget:" + name.ToLowerInvariant() + (subpath == "." ? "" : subpath[1..]);

    private string PackageDirectory(string name, string version)
    {
        ValidateIdentity(name, version);
        return Path.Combine(packagesDirectory, name.ToLowerInvariant(), version.ToLowerInvariant());
    }

    private static void ValidateIdentity(string name, string version)
    {
        if (!ValidIdentity(name, version))
            throw new ArgumentException("An exact NuGet package ID and three-part version are required.");
    }

    private static bool ValidIdentity(string name, string version) =>
        Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9_.-]{0,99}$", RegexOptions.CultureInvariant) && Regex.IsMatch(
            version,
            @"^\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?$",
            RegexOptions.CultureInvariant);

    private static void RequireOwned(string directory, string owner)
    {
        var path = Path.GetFullPath(directory);
        var relative = Path.GetRelativePath(Path.GetFullPath(owner), path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(
                ".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal))
            throw new InvalidOperationException("A deployment operation escaped its owned directory.");
        for (var current = new DirectoryInfo(path);current is not null;current = current.Parent)
        {
            if (current.LinkTarget is not null)
                throw new InvalidOperationException("Deployment directories may not traverse symbolic links.");
            if (current.FullName == Path.GetFullPath(owner))
                break;
        }
    }

    /// <summary>Close source connections. The borrowed CLR resolver and session must be disposed by their owner.</summary>
    public void Dispose() => http.Dispose();
}

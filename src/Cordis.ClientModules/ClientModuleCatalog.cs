using Cordis.Application;
using Cordis.Loading;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cordis.ClientModules;

/// <summary>One captured browser plugin and its declared package dependencies.</summary>
public sealed record ClientModuleEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("rev")] string Revision,
    [property: JsonPropertyName("inject")] IReadOnlyList<string> Inject,
    [property: JsonPropertyName("external")]
    IReadOnlyList<string> External,
    [property: JsonPropertyName("immediately")]
    bool Immediately);

/// <summary>An initial script resource. A resource registers factories before plugin activation.</summary>
public sealed record ClientModuleBatch(
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("rev")] string Revision,
    [property: JsonPropertyName("entries")]
    IReadOnlyList<string> Entries);

/// <summary>A stable host-selected release identity, independent of the captured module revision.</summary>
public sealed record ClientModuleRelease(
    [property: JsonPropertyName("version")]
    string Version,
    [property: JsonPropertyName("commit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Commit = null);

/// <summary>A complete roster compatible with the fixed DSH browser module consumer.</summary>
/// <remarks>Replacing a graph retracts absent plugins. Its revision binds artifacts and dependency declarations, not application configuration.</remarks>
public sealed record ClientModuleGraph(
    [property: JsonPropertyName("rev")] string Revision,
    [property: JsonPropertyName("entries")]
    IReadOnlyList<ClientModuleEntry> Entries,
    [property: JsonPropertyName("batches")]
    IReadOnlyList<ClientModuleBatch> Batches)
{
    /// <summary>The host release, omitted when the host publishes no identity.</summary>
    [JsonPropertyName("release")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClientModuleRelease? Release
    {
        get;
        init;
    }
}

/// <summary>Captures a selected browser roster through existing deployment routing.</summary>
/// <remarks>
/// Each export must be a precompiled lazy factory registration consumed by the TypeScript client module package.
/// This catalog neither builds code nor owns plugin lifetimes. The host replaces a completed catalog and publishes
/// its full graph; old revision URLs may serve their original captured bytes or return unavailable, never newer bytes.
/// One-resource batches are a .NET delivery adaptation. Arbitrary npm resolution and package-local chunks are not supplied.
/// </remarks>
public sealed class ClientModuleCatalog
{
    private static readonly HashSet<string> DefaultPlatformModules = new(StringComparer.Ordinal)
    {
        "@cordis-net/client-modules",
        "@cordis-net/client-modules/slots",
        "@cordis-net/client-modules/access",
        "@deepseek-ai/cordis",
        "@deepseek-ai/cosmokit",
    };

    private readonly IReadOnlyDictionary<string, ClientArtifact> artifacts;

    private readonly IReadOnlyDictionary<string, DeploymentPackage> packages;

    private ClientModuleCatalog(
        ClientModuleGraph graph,
        IReadOnlyDictionary<string, ClientArtifact> artifacts,
        IReadOnlyDictionary<string, DeploymentPackage> packages) =>
        (Graph, this.artifacts, this.packages) = (graph, artifacts, packages);

    /// <summary>The captured full graph. Serialize this object directly; wire names are explicit.</summary>
    public ClientModuleGraph Graph
    {
        get;
    }

    /// <summary>Find bytes belonging to this catalog and revision; a retired or unknown identity returns null.</summary>
    public ClientArtifact? FindArtifact(string packageName, string revision) =>
        artifacts.TryGetValue(packageName, out var artifact) && artifact.Revision == revision ? artifact : null;

    /// <summary>Capture selected packages, validate their declarations, and order their module requests.</summary>
    /// <remarks>
    /// The caller selects active package names using its existing Loader. Every declared non-platform dependency
    /// must be present when withdrawUnavailableDependencies is false. When true, consumers of unavailable
    /// dependencies are recursively withdrawn from this delivery graph without changing profile selection.
    /// Import cycles fail before publication. Capture failure leaves the caller's
    /// previous catalog intact. A host must serialize selection and deployment changes through its existing owner.
    /// </remarks>
    public static Task<ClientModuleCatalog> CaptureAsync(
        DeploymentPackageResolver packages,
        IEnumerable<string> packageNames,
        Uri parent,
        string artifactBasePath = "/client/artifacts",
        CancellationToken cancellationToken = default,
        bool withdrawUnavailableDependencies = false,
        ClientModuleRelease? release = null) =>
        CaptureAsync(
            packages,
            packageNames,
            parent,
            Array.Empty<string>(),
            artifactBasePath,
            cancellationToken,
            withdrawUnavailableDependencies,
            release);

    /// <summary>Capture a roster whose external requests may also be supplied by the page shell.</summary>
    /// <param name="packages">The existing deployment resolver; capture does not change deployments.</param>
    /// <param name="packageNames">Active client package names selected by the caller's Loader.</param>
    /// <param name="parent">The resolution origin for selected packages.</param>
    /// <param name="platformModules">Exact additional request names supplied through browser bootstrap's staticModules.
    /// Declare subpaths separately. The catalog retains names only; the shell owns the module objects and must supply them.</param>
    /// <param name="artifactBasePath">An absolute same-origin path serving the captured revisioned artifacts.</param>
    /// <param name="cancellationToken">Cancellation of capture; an incomplete catalog is never returned.</param>
    /// <param name="withdrawUnavailableDependencies">Project selection to a closed delivery roster instead of failing on missing dependencies.</param>
    /// <param name="release">Stable identity selected by the host build; independent of the artifact graph hash.</param>
    /// <remarks>SDK platform modules remain available. Additional names are not npm aliases or package resolution rules.
    /// Capture failures leave the caller's previously published catalog intact; selection and publication use its existing owner.</remarks>
    public static async Task<ClientModuleCatalog> CaptureAsync(
        DeploymentPackageResolver packages,
        IEnumerable<string> packageNames,
        Uri parent,
        IEnumerable<string> platformModules,
        string artifactBasePath = "/client/artifacts",
        CancellationToken cancellationToken = default,
        bool withdrawUnavailableDependencies = false,
        ClientModuleRelease? release = null)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(packageNames);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(platformModules);
        artifactBasePath = ArtifactBasePath(artifactBasePath);
        var locations = new Dictionary<string, DeploymentPackage>(StringComparer.Ordinal);
        var captured = new Dictionary<string, ClientArtifact>(StringComparer.Ordinal);
        var rows = new Dictionary<string, ClientModuleEntry>(StringComparer.Ordinal);
        foreach (var name in packageNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsPackageName(name) || DefaultPlatformModules.Contains(name))
                throw new ArgumentException("A client row must name a non-platform package.", nameof(packageNames));
            if (rows.ContainsKey(name))
                throw new FormatException("Duplicate client package: " + name);
            var package = ReadPackage(packages.PackageDirectory(name, parent), name) ??
                throw new FileNotFoundException("No deployed client package: " + name);
            var artifact = await ClientArtifact.CaptureAsync(package, cancellationToken);
            if (artifact.PackageName != name)
                throw new FormatException("Client package identity differs from its selected name: " + name);
            captured.Add(name, artifact);
            rows.Add(name, Row(package, artifact, artifactBasePath));
            locations.Add(name, package);
        }

        return Compose(rows, captured, locations, platformModules, withdrawUnavailableDependencies, release);
    }

    internal ClientModuleCatalog WithAssetSources(IReadOnlyDictionary<string, DeploymentPackage> active) =>
        new(Graph, artifacts, active);

    /// <summary>Resolve an image exported by a package in this catalog. The returned path is for the authorized transport.</summary>
    public (string File, string MediaType)? FindPackageAsset(string name, string relativePath)
    {
        if (!packages.TryGetValue(name, out var package) ||
            !package.Manifest.TryGetProperty("exports", out var exports) ||
            exports.ValueKind != JsonValueKind.Object || !exports.TryGetProperty("./assets/*", out var target) ||
            target.ValueKind != JsonValueKind.String || target.GetString() != "./lib/assets/*")
            return null;
        if (relativePath
            .Split('/')
            .Any(part => part is "" or "." or ".." || part.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains('\\') || part.Contains(':')))
            return null;
        if (relativePath.IndexOfAny(['%', '#', '?']) >= 0)
            return null;
        // A more specific export may exclude or redirect this request. Only the standard asset mapping is served.
        var request = "./assets/" + relativePath;
        foreach (var field in exports.EnumerateObject())
        {
            if (field.Name == "./assets/*" || !field.Name.StartsWith("./assets/", StringComparison.Ordinal))
                continue;
            var star = field.Name.IndexOf('*');
            if (field.Name == request || star >= 0 &&
                request.StartsWith(field.Name[..star], StringComparison.Ordinal) &&
                request.EndsWith(field.Name[(star + 1)..], StringComparison.Ordinal))
                return null;
        }

        var root = Path.Combine(DeploymentPackageResolver.Canonical(package.Directory), "lib", "assets");
        var file = DeploymentPackageResolver.Canonical(Path.Combine(root, relativePath));
        var mediaType = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => null
        };
        if (mediaType is null)
            return null;
        return file.StartsWith(
            root + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal) && File.Exists(file)
            ? (file, mediaType)
            : null;
    }

    internal static string ArtifactBasePath(string artifactBasePath)
    {
        if (!artifactBasePath.StartsWith('/') || artifactBasePath.StartsWith("//", StringComparison.Ordinal) ||
            artifactBasePath.Contains('?') || artifactBasePath.Contains('#') || artifactBasePath.Contains('\\'))
            throw new ArgumentException("An absolute same-origin artifact path is required.", nameof(artifactBasePath));
        return artifactBasePath.TrimEnd('/');
    }

    internal static DeploymentPackage? ReadPackage(string? directory, string? fallbackName)
    {
        if (directory is null)
            return null;
        var path = Path.Combine(directory, "package.json");
        if (!File.Exists(path))
            return null;
        var manifest = DeploymentGeneration.ReadManifest(path);
        var name = DeploymentGeneration.Text(manifest, "name") ?? fallbackName;
        return name is null
            ? null
            : new(name, DeploymentGeneration.Text(manifest, "version"), directory, path, manifest);
    }

    internal static ClientModuleEntry Row(DeploymentPackage package, ClientArtifact artifact, string artifactBasePath)
    {
        var name = package.Name;
        var manifest = package.Manifest;
        if (!manifest.TryGetProperty("dsh", out var dsh) || dsh.ValueKind != JsonValueKind.Object ||
            !dsh.TryGetProperty("client", out var declaration) || declaration.ValueKind != JsonValueKind.Object)
            throw new FormatException("The package must declare dsh.client: " + name);
        var inject = Strings(declaration, "inject", name);
        var external = Strings(declaration, "external", name);
        var immediately = false;
        if (declaration.TryGetProperty("immediately", out var immediate))
        {
            if (immediate.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new FormatException("dsh.client.immediately must be a boolean: " + name);
            immediately = immediate.GetBoolean();
        }

        var url = artifactBasePath.TrimEnd('/') + "/" + Uri.EscapeDataString(name) + "?rev=" + artifact.Revision;
        return new(name, url, artifact.Revision, inject, external, immediately);
    }

    internal static ClientModuleCatalog Compose(
        Dictionary<string, ClientModuleEntry> rows,
        Dictionary<string, ClientArtifact> captured,
        Dictionary<string, DeploymentPackage> locations,
        IEnumerable<string> platformModules,
        bool withdrawUnavailableDependencies,
        ClientModuleRelease? release)
    {
        var suppliedModules = new HashSet<string>(DefaultPlatformModules, StringComparer.Ordinal);
        foreach (var request in platformModules)
        {
            if (string.IsNullOrEmpty(request))
                throw new ArgumentException("A platform module request must not be empty.", nameof(platformModules));
            suppliedModules.Add(request);
        }

        // A host may project selected packages to their closed client roster. Selection still belongs
        // to the profile; this only prevents a consumer retaining a withdrawn client dependency.
        if (withdrawUnavailableDependencies)
        {
            var removed = true;
            while (removed)
            {
                removed = false;
                foreach (var row in rows.Values.ToArray())
                    if (row.External.Any(request =>
                            !suppliedModules.Contains(request) && !rows.ContainsKey(StripClient(request))) ||
                        row.Inject.Any(dependency => !rows.ContainsKey(dependency)))
                    {
                        rows.Remove(row.Id);
                        captured.Remove(row.Id);
                        locations.Remove(row.Id);
                        removed = true;
                    }
            }
        }

        foreach (var row in rows.Values)
        {
            foreach (var request in row.External)
            {
                var dependency = StripClient(request);
                if (!suppliedModules.Contains(request) && !rows.ContainsKey(dependency))
                    throw new FormatException($"Client module '{row.Id}' requests unavailable module '{request}'.");
            }

            foreach (var dependency in row.Inject)
                if (!rows.ContainsKey(dependency))
                    throw new FormatException($"Client module '{row.Id}' injects unavailable package '{dependency}'.");
        }

        var ordered = new List<ClientModuleEntry>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var open = new List<string>();

        void Visit(ClientModuleEntry row)
        {
            if (placed.Contains(row.Id))
                return;
            var cycle = open.IndexOf(row.Id);
            if (cycle >= 0)
                throw new FormatException(
                    "Client module graph cycle: " + string.Join(" -> ", open.Skip(cycle).Append(row.Id)));
            open.Add(row.Id);
            foreach (var request in row.External)
                if (!suppliedModules.Contains(request) && rows.TryGetValue(StripClient(request), out var dependency))
                    Visit(dependency);
            open.RemoveAt(open.Count - 1);
            placed.Add(row.Id);
            ordered.Add(row);
        }

        foreach (var row in rows.Values)
            Visit(row);
        var entries = ordered.AsReadOnly();
        var batches = Array.AsReadOnly(
            ordered
                .Select(row => new ClientModuleBatch(
                    "application",
                    row.Url,
                    row.Revision,
                    Array.AsReadOnly(new[] { row.Id })))
                .ToArray());
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        void HashText(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(
                Encoding.UTF8.GetBytes(bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"));
            hash.AppendData(bytes);
        }

        foreach (var row in entries)
        {
            HashText(row.Id);
            HashText(row.Url);
            HashText(row.Revision);
            HashText(row.Immediately ? "true" : "false");
            HashText(row.Inject.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var value in row.Inject)
                HashText(value);
            HashText(row.External.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var value in row.External)
                HashText(value);
        }

        var revision = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        return new(
            new(revision, entries, batches)
            {
                Release = release
            },
            captured,
            locations);
    }

    private static IReadOnlyList<string> Strings(JsonElement declaration, string field, string name)
    {
        if (!declaration.TryGetProperty(field, out var values))
            return Array.Empty<string>();
        if (values.ValueKind != JsonValueKind.Array ||
            values.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.String))
            throw new FormatException($"dsh.client.{field} must be a string array: {name}");
        var result = values.EnumerateArray().Select(value => value.GetString()!).ToArray();
        // Upstream external declarations are literal string requests. Availability belongs
        // to the dependency pass, so an absent shell subpath can be refused or withdrawn there.
        if (field == "inject" && result.Any(value => !IsPackageName(value)))
            throw new FormatException("dsh.client.inject must contain package names: " + name);
        return Array.AsReadOnly(result);
    }

    private static string StripClient(string request) =>
        request.EndsWith("/client", StringComparison.Ordinal) ? request[..^7] : request;

    internal static bool IsPackageName(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        var parts = value.Split('/');
        return (value.StartsWith('@') ? parts.Length == 2 && parts[0].Length > 1 : parts.Length == 1) &&
            parts.All(part => part.Length > 0 && part.All(character =>
                char.IsAsciiLetterOrDigit(character) || character is '@' or '-' or '_' or '.')) &&
            parts.All(part => part is not ("." or ".."));
    }
}

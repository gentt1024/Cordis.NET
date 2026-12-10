using Cordis.Application;
using Cordis.Loading;
using System.Text.Json;

namespace Cordis.ClientModules;

/// <summary>Publishes the browser packages contributed by entries in a Loader and its included trees.</summary>
/// <remarks>Construct inside the owning Context. Its effects own the Loader subscription and queued reconciliation.
/// A rebuild signal comes from the producer of a selected client artifact.</remarks>
public sealed class ClientModuleRegistry
{
    private readonly Context owner;
    private readonly Loader loader;
    private readonly DeploymentPackageResolver packages;
    private readonly string artifactBasePath;
    private readonly string[] platformModules;
    private readonly ClientModuleRelease? release;
    private readonly HashSet<string> dirty = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Specifier, Uri Parent), DeploymentPackage> sources = [];

    private sealed record Record(
        (string Specifier, Uri Parent) Source,
        ClientModuleEntry Row,
        ClientArtifact Artifact,
        DeploymentPackage Package);

    private readonly Dictionary<string, Record>
        table = new(StringComparer.Ordinal);

    private volatile ClientModuleCatalog current;
    private bool disposed;
    private Task? pending;

    /// <summary>Capture the initial Loader entries. Missing or conflicting web artifacts fail startup.</summary>
    public ClientModuleRegistry(
        Context owner,
        Loader loader,
        DeploymentPackageResolver packages,
        IEnumerable<string>? platformModules = null,
        string artifactBasePath = "/client/artifacts",
        ClientModuleRelease? release = null)
    {
        this.owner = owner;
        this.loader = loader;
        this.packages = packages;
        this.platformModules = platformModules?.ToArray() ?? [];
        this.artifactBasePath = ClientModuleCatalog.ArtifactBasePath(artifactBasePath);
        this.release = release;
        var entries = loader.Entries().ToArray();
        current = Compose();
        Flush(
            entries.Select(entry => entry.Options.Name).Distinct(StringComparer.Ordinal).ToArray(),
            entries,
            startup: true);
        owner.On(
            "internal/plugin",
            (_, args) =>
            {
                if (args[0] is Fiber fiber && Entry.FromContext(fiber.Parent) is { } entry)
                    Mark(entry.Options.Name);
                return null;
            },
            new EventOptions
            {
                Global = true
            });
        owner.Effect(() => () =>
        {
            disposed = true;
            dirty.Clear();
            table.Clear();
            sources.Clear();
            current = Compose();
        });
    }

    /// <summary>The most recent orderable graph and captured files. Retain this snapshot for the duration of a request.</summary>
    public ClientModuleCatalog Current => current;

    /// <summary>Raised when the published browser graph changes.</summary>
    public event Action<ClientModuleCatalog>? Changed;

    /// <summary>Join the current batch of Loader changes on its owning Context.</summary>
    public Task WaitAsync() => pending ?? Task.CompletedTask;

    /// <summary>Inspect the completed artifact of one selected package again after its producer reports a rebuild.</summary>
    public Task RebuiltAsync(string packageName) => owner.RunAsync(_ =>
    {
        if (!disposed && table.TryGetValue(packageName, out var record))
        {
            var artifact = ClientArtifact.Capture(record.Package);
            if (artifact.Revision != record.Artifact.Revision)
            {
                table[packageName] = record with
                {
                    Row = ClientModuleCatalog.Row(record.Package, artifact, artifactBasePath),
                    Artifact = artifact
                };
                Publish();
            }
        }

        return Task.CompletedTask;
    });

    private void Mark(string name)
    {
        if (disposed)
            return;
        dirty.Add(name);
        pending ??= FlushLater();
    }

    private async Task FlushLater()
    {
        await Task.Yield();
        pending = null;
        if (disposed)
            return;
        var names = dirty.ToArray();
        dirty.Clear();
        Flush(names, loader.Entries().ToArray(), startup: false);
    }

    private void Flush(string[] names, Entry[] entries, bool startup)
    {
        var errors = new List<Exception>();
        var affected = new HashSet<string>(StringComparer.Ordinal);
        var byName = entries.ToLookup(entry => entry.Options.Name, StringComparer.Ordinal);
        foreach (var name in names)
        {
            try
            {
                var next = new Dictionary<(string Specifier, Uri Parent), DeploymentPackage>();
                foreach (var entry in byName[name].Where(entry => entry.Fiber is not null && !entry.Disabled))
                {
                    var key = (name, entry.Parent.Tree.BaseUri);
                    if (!next.ContainsKey(key) && Resolve(entry) is { } package)
                        next.Add(key, package);
                }

                foreach (var key in sources.Keys.Where(key => key.Specifier == name).ToArray())
                {
                    affected.Add(sources[key].Name);
                    sources.Remove(key);
                }

                foreach (var (key, package) in next)
                {
                    sources.Add(key, package);
                    affected.Add(package.Name);
                }
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        var changed = false;
        foreach (var id in affected)
        {
            try
            {
                var candidates = sources.Where(pair => pair.Value.Name == id).ToArray();
                if (candidates.Length == 0)
                    changed |= table.Remove(id);
                else if (candidates.Length == 1)
                {
                    var package = candidates[0].Value;
                    var artifact = ClientArtifact.Capture(package);
                    var source = candidates[0].Key;
                    if (table.TryGetValue(id, out var previous) && previous.Source == source &&
                        previous.Package.Directory == package.Directory &&
                        JsonElement.DeepEquals(previous.Package.Manifest, package.Manifest) &&
                        previous.Artifact.Revision == artifact.Revision)
                        continue;
                    table[id] = new(
                        source,
                        ClientModuleCatalog.Row(package, artifact, artifactBasePath),
                        artifact,
                        package);
                    changed = true;
                }
                else
                    throw new InvalidDataException(
                        $"Client package '{id}' has multiple active Loader sources: " +
                        string.Join(", ", candidates.Select(pair => $"{pair.Key.Specifier} from {pair.Key.Parent}")));
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        if (changed)
        {
            try
            {
                Publish();
            }
            catch (Exception error)
            {
                // A graph composition failure preserves its captured scripts. Live assets follow the current table.
                current = current.WithAssetSources(AssetSources());
                errors.Add(error);
            }
        }

        if (startup && errors.Count != 0)
            throw new AggregateException("Client module composition failed.", errors);
        foreach (var error in errors)
            owner.Logger.Warn(error);
    }

    private void Publish()
    {
        current = Compose();
        if (Changed is not { } handlers)
            return;
        foreach (Action<ClientModuleCatalog> notify in handlers.GetInvocationList())
        {
            try
            {
                notify(current);
            }
            catch (Exception error)
            {
                owner.Logger.Warn(error);
            }
        }
    }

    private Dictionary<string, DeploymentPackage> AssetSources() =>
        table.ToDictionary(pair => pair.Key, pair => pair.Value.Package, StringComparer.Ordinal);

    private ClientModuleCatalog Compose() => ClientModuleCatalog.Compose(
        table.ToDictionary(pair => pair.Key, pair => pair.Value.Row, StringComparer.Ordinal),
        table.ToDictionary(pair => pair.Key, pair => pair.Value.Artifact, StringComparer.Ordinal),
        AssetSources(),
        platformModules,
        false,
        release);

    private DeploymentPackage? Resolve(Entry entry)
    {
        var name = entry.Options.Name;
        if (name.StartsWith("cordis:", StringComparison.Ordinal))
            return null;
        var exact = ClientModuleCatalog.IsPackageName(name);
        var filename = entry.Module?.Filename;
        DeploymentPackage? package;
        if (filename is not null && Path.IsPathFullyQualified(filename))
        {
            package = null;
            for (var dir = Directory.GetParent(filename);dir is not null;dir = dir.Parent)
            {
                package = ClientModuleCatalog.ReadPackage(dir.FullName, null);
                if (package is not null && (!exact || package.Name == name))
                    break;
                package = null;
            }
        }
        else
            package = exact
                ? ClientModuleCatalog.ReadPackage(packages.PackageDirectory(name, entry.Parent.Tree.BaseUri), null)
                : null;

        return package is not null && package.Manifest.TryGetProperty("dsh", out var dsh) &&
            dsh.ValueKind == JsonValueKind.Object &&
            dsh.TryGetProperty("client", out var client) && client.ValueKind == JsonValueKind.Object &&
            client.TryGetProperty("platform", out var platform) && platform.GetString() == "web"
                ? package
                : null;
    }
}

using Cordis.Loading;

namespace Cordis.Application;

/// <summary>A library-owned proposal for one coordinated profile commit. Approval cannot mutate its saved inputs.</summary>
public sealed class ProfileCandidate
{
    private readonly ProfileRefresh composition;

    internal ProfileCandidate(
        string revision,
        string manifestJson,
        string baseSource,
        string baseText,
        ProfileRefresh composition,
        PreparedPackage? package)
    {
        Revision = revision;
        ManifestJson = manifestJson;
        BaseSource = baseSource;
        BaseText = baseText;
        Package = package;
        this.composition = Copy(composition);
        ConfigurationJson = ConfigurationFile.Write(
            EntryPatches.Apply(
                ConfigurationFile.ParseEntries(baseText, Path.GetExtension(baseSource) == ".json"),
                ProfileComposition.Flatten(composition.Layers)),
            true);
    }

    /// <summary>Revision of the complete captured inputs, before this operation's own planned writes.</summary>
    public string Revision
    {
        get;
    }

    /// <summary>The proposed profile manifest serialized as JSON; entry enablement does not rewrite the manifest.</summary>
    public string ManifestJson
    {
        get;
    }

    /// <summary>Complete raw root configuration after the existing patch composer; expressions are not evaluated.</summary>
    public string ConfigurationJson
    {
        get;
    }

    /// <summary>The base configuration's source path.</summary>
    public string BaseSource
    {
        get;
    }

    internal string BaseText
    {
        get;
    }

    /// <summary>The prepared package and planned destination for installation admission; null for other operations.</summary>
    public PreparedPackage? Package
    {
        get;
    }

    /// <summary>A detached copy of the proposed layers and selection, including skipped-bundle diagnostics.</summary>
    public ProfileRefresh Composition => Copy(composition);

    private static ProfileRefresh Copy(ProfileRefresh value) => value with
    {
        Layers = value
            .Layers.Select(layer => layer with
            {
                Patches = ProfileComposition.Flatten([layer])
            })
            .ToArray(),
        CurrentBundles = value.CurrentBundles.ToArray(),
        SelectedBundles = value.SelectedBundles.ToArray(),
        SkippedBundles = value.SkippedBundles.ToArray()
    };
}

/// <summary>A detached manifest and the input revision required by coordinated metadata saving.</summary>
public sealed record ProfileDocument(string ManifestJson, string Revision);

/// <summary>Work about to change the running profile.</summary>
public enum ProfileApplyKind
{
    /// <summary>Reconcile the captured root profile and its includes.</summary>
    Configuration,

    /// <summary>Replace modules affected by changed source paths.</summary>
    Modules,

    /// <summary>Request a host restart.</summary>
    Restart
}

/// <summary>Inputs presented to the application before the session changes the graph.</summary>
/// <param name="Kind">The operation the session is about to perform.</param>
/// <param name="Candidate">The exact effective root configuration for a configuration apply.</param>
/// <param name="Paths">The watcher trigger or code batch. Explicit configuration refresh has no watcher path.</param>
public sealed record ProfileApplyRequest(
    ProfileApplyKind Kind,
    ProfileCandidate? Candidate,
    IReadOnlyList<string> Paths);

/// <summary>Application resources held throughout one coordinated change. Dispose releases them on every exit.</summary>
public interface IProfileApplyLease : IAsyncDisposable
{
    /// <summary>Publish the prepared application state after the running change succeeds. A restart only releases the lease.</summary>
    Task CommittedAsync();
}

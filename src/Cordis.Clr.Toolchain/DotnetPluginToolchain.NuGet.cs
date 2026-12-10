using Cordis.Application;
using Cordis.Loading;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Packaging.Signing;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Cordis.Clr.Toolchain;

public sealed partial class DotnetPluginToolchain
{
    private sealed record NuGetContext(ISettings Settings, string? DiscoveryRoot);

    private NuGetContext? nugetContext;

    /// <summary>Use the application's trusted standard NuGet settings for package acquisition within this toolchain's
    /// existing source allowlist. Configure once at startup, before serving requests.</summary>
    public void UseNuGetSettings(ISettings settings) => ConfigureNuGet(settings, null);

    /// <summary>Use settings loaded by NuGet from the given absolute, trusted directory.
    /// Pass the same directory used for Settings.LoadDefaultSettings, including any trailing separator.</summary>
    public void UseNuGetSettings(ISettings settings, string discoveryRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(discoveryRoot);
        if (!Path.IsPathFullyQualified(discoveryRoot))
            throw new ArgumentException("NuGet discovery requires an absolute directory.", nameof(discoveryRoot));
        ConfigureNuGet(settings, discoveryRoot);
    }

    private void ConfigureNuGet(ISettings settings, string? discoveryRoot)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Interlocked.CompareExchange(ref nugetContext, new NuGetContext(settings, discoveryRoot), null) is not null)
            throw new InvalidOperationException("NuGet settings have already been configured for this toolchain.");
    }

    private static PackageSource[] AdmittedSources(ISettings settings, IReadOnlyList<string> endpoints)
    {
        var configured = new PackageSourceProvider(settings).LoadPackageSources().ToArray();
        return endpoints.Select(Resolve).DistinctBy(source => source.Source, StringComparer.Ordinal).ToArray();

        PackageSource Resolve(string endpoint)
        {
            var matches = configured.Where(source => SameEndpoint(NormalizeSource(source.Source), endpoint)).ToArray();
            if (matches.Length > 1)
                throw new InvalidOperationException("Multiple NuGet source names identify the approved endpoint.");
            var selected = matches.SingleOrDefault() ?? new PackageSource(endpoint, endpoint);
            if (!selected.IsEnabled)
                throw new InvalidOperationException("The selected NuGet source is disabled.");
            return selected;
        }
    }

    private static void RequireSecureTransport(PackageSource source)
    {
        if (source.IsHttp && (source.SourceUri.Scheme != Uri.UriSchemeHttps ||
                source.DisableTLSCertificateValidation || source.SourceUri.UserInfo.Length != 0))
            throw new InvalidOperationException(
                "The selected NuGet source requires HTTPS, certificate validation and credentials outside the URL.");
    }

    private PackageSource QuerySource(ISettings settings, string name, string endpoint)
    {
        var source = AdmittedSources(settings, [SelectedSource(endpoint)]).Single();
        RequireSecureTransport(source);
        var mapping = PackageSourceMapping.GetPackageSourceMapping(settings);
        if (mapping.IsEnabled &&
            !mapping.GetConfiguredPackageSources(name).Contains(source.Name, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Package source mapping does not admit " + name + " on this source.");
        return source;
    }

    private static async Task<FindPackageByIdResource> FindPackagesAsync(PackageSource source, CancellationToken token)
    {
        var repo = new SourceRepository(source, Repository.Provider.GetCoreV3());
        return await repo.GetResourceAsync<FindPackageByIdResource>(token) ??
            throw new InvalidOperationException("The selected feed does not support exact package queries.");
    }

    private static async Task<byte[]> ReadConfiguredPackageAsync(
        PackageSource source,
        string name,
        string version,
        CancellationToken token)
    {
        var resource = await FindPackagesAsync(source, token);
        using var cache = new SourceCacheContext
        {
            NoCache = true,
            DirectDownload = true
        };
        using var stream = new MemoryStream();
        if (!await resource.CopyNupkgToStreamAsync(
                name,
                NuGetVersion.Parse(version),
                stream,
                cache,
                NullLogger.Instance,
                token))
            throw new FileNotFoundException($"Package {name}@{version} is absent from the selected feed.");
        return stream.ToArray();
    }

    // Seed only the inspected root into this operation's empty packages folder. NuGet verifies signatures
    // before extraction. The SDK resolves dependencies with the original mappings and trusted settings.
    private static async Task SeedInspectedRootAsync(
        ISettings settings,
        string work,
        string source,
        string name,
        string version,
        Stream bytes,
        CancellationToken token)
    {
        var policy = ClientPolicyContext.GetClientPolicy(settings, NullLogger.Instance);
        if (!policy.VerifierSettings.AllowUnsigned)
        {
            // On Unix NuGet's in-process extractor may skip verification when the host hasn't enabled it.
            using (var reader = new PackageArchiveReader(bytes, leaveStreamOpen: true))
                if (!reader.CanVerifySignedPackages(policy.VerifierSettings))
                    throw new InvalidDataException(
                        "NuGet signature verification is disabled in this Host. Enable DOTNET_NUGET_SIGNATURE_VERIFICATION before starting it.");
            bytes.Position = 0;
        }

        var context = new PackageExtractionContext(
            PackageSaveMode.Defaultv3,
            XmlDocFileSaveMode.None,
            policy,
            NullLogger.Instance);
        try
        {
            await PackageExtractor.InstallFromSourceAsync(
                source,
                new PackageIdentity(name, NuGetVersion.Parse(version)),
                target => bytes.CopyToAsync(target, token),
                new VersionFolderPathResolver(Path.Combine(work, "cache")),
                context,
                token,
                Guid.NewGuid());
        }
        catch (SignatureException error)
        {
            // A NuGet signature result can carry its diagnostics only in Results, with an empty Message.
            var issues = error
                .Results?.SelectMany(result => result.GetErrorIssues())
                .Select(issue => $"{issue.Code}: {issue.Message}") ?? [];
            throw new InvalidDataException(
                $"NuGet signature verification failed for {name}@{version}. {error.Message} {string.Join(" ", issues)}"
                    .TrimEnd(),
                error);
        }
    }

    private string[] RestoreSourceArguments(
        string work,
        NuGetContext? context,
        out Dictionary<string, string?>? environment,
        PackageSource[]? restoreSources = null)
    {
        environment = null;
        if (context is null)
            return ["--configfile", Path.Combine(work, "NuGet.Config")];
        var settings = context.Settings;
        var files = settings.GetConfigFilePaths();
        if (files.Count == 0)
            throw new InvalidOperationException("SDK restore requires file-backed NuGet settings.");
        List<string> args = [];
        if (context.DiscoveryRoot is null && files.Count == 1)
            args.AddRange(["--configfile", files[0]]);
        else
        {
            // A file list cannot identify the original directory. Keep the exact-list
            // compatibility check for callers that supplied only ISettings.
            var root = context.DiscoveryRoot ?? Path.GetDirectoryName(files[0])!;
            var discovered = Settings.LoadDefaultSettings(root).GetConfigFilePaths();
            if (discovered.Count != files.Count || !discovered.Zip(files, LocalPath.SameFeed).All(same => same))
                throw new InvalidOperationException("SDK restore cannot reproduce this NuGet configuration hierarchy.");
            // MSBuild parses property switches before NuGet sees the path.
            var propertyValue = root.Replace("%", "%25").Replace(";", "%3B").Replace(",", "%2C").Replace("$", "%24");
            args.Add("-p:RestoreRootConfigDirectory=" + propertyValue);
        }

        environment = new()
        {
            ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(work, "http-cache")
        };
        if (!ClientPolicyContext.GetClientPolicy(settings, NullLogger.Instance).VerifierSettings.AllowUnsigned ||
            string.Equals(
                Environment.GetEnvironmentVariable("DOTNET_NUGET_SIGNATURE_VERIFICATION"),
                "true",
                StringComparison.OrdinalIgnoreCase))
            environment["DOTNET_NUGET_SIGNATURE_VERIFICATION"] = "true";

        // On Windows the SDK normalizes the entire --source list as a file path if it begins
        // with a directory. Put URLs first so NuGet receives the approved endpoints verbatim.
        restoreSources ??= AdmittedSources(settings, sources);
        foreach (var source in restoreSources.OrderByDescending(source => source.IsHttp))
        {
            RequireSecureTransport(source);
            args.AddRange(["--source", source.Source]);
            var key = "NuGetPackageSourceCredentials_" + source.Name;
            if (Environment.GetEnvironmentVariable(key) is { } credential)
                environment.Add(key, credential);
        }

        // Never interpret an empty allowlist as the SDK's default list.
        if (restoreSources.Length == 0)
            args.AddRange(["--source", Directory.CreateDirectory(Path.Combine(work, "empty-feed")).FullName]);
        args.Add("-p:RestoreFallbackFolders=" + Directory.CreateDirectory(Path.Combine(work, "empty-feed")).FullName);
        return args.ToArray();
    }
}

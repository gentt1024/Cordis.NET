using Cordis.Loading;

namespace Cordis.Remote.Loader;

/// <summary>Reads the Typert contribution owned by the selected module generation.</summary>
public sealed class ModuleExportTypertArtifactResolver(IModuleExportAccessor accessor) : ITypertArtifactResolver
{
    /// <inheritdoc />
    public ValueTask<TypertContribution?> ResolveAsync(
        string specifier,
        Uri baseUri,
        CancellationToken cancellationToken = default) =>
        accessor.GetOrCreateExportFacetAsync<TypertContribution>(
            specifier,
            baseUri,
            ExtractContribution,
            cancellationToken);

    /// <summary>Creates a contribution for a new facet, including a candidate being checked before publication.</summary>
    public static TypertContribution? ExtractContribution(object entry) => entry is ITypertArtifactProvider provider
        ? provider.CreateTypertContribution() ??
        throw new InvalidOperationException("The CLR Typert module returned no contribution.")
        : null;
}

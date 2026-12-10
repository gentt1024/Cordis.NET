namespace Cordis.Loading;

/// <summary>Reads a facet of a resolved module from the same generation as its entry.</summary>
public interface IModuleExportAccessor
{
    /// <summary>Use the resolver-owned facet for this module and type, or create it from the entry.</summary>
    ValueTask<T?> GetOrCreateExportFacetAsync<T>(
        string specifier,
        Uri baseUri,
        Func<object, T?> factory,
        CancellationToken cancellationToken = default) where T : class;
}

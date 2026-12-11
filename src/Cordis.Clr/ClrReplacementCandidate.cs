namespace Cordis.Clr;

/// <summary>Borrowed access to the actual prepared exports of one replacement.</summary>
/// <remarks>Only usable during the admission callback. Retaining returned CLR objects can keep their load
/// context alive after retirement. Copy strings and JSON when retaining an admission decision.</remarks>
public sealed class ClrReplacementCandidate
{
    private readonly object gate = new();
    private readonly IReadOnlyList<string> specifiers;
    private Func<string, Type, Func<object, object?>, object?>? getFacet;

    internal ClrReplacementCandidate(
        IEnumerable<string> specifiers,
        Func<string, Type, Func<object, object?>, object?> getFacet)
    {
        this.specifiers = Array.AsReadOnly(specifiers.ToArray());
        this.getFacet = getFacet;
    }

    /// <summary>Every registered specifier being replaced, including aliases and inactive exports.</summary>
    public IReadOnlyList<string> Specifiers
    {
        get
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(getFacet is null, this);
                return specifiers;
            }
        }
    }

    /// <summary>Get the candidate entry's facet. After a successful switch the live resolver
    /// returns this exact object. A factory exception propagates to admission.</summary>
    public T? GetOrCreateExportFacet<T>(string specifier, Func<object, T?> factory) where T : class
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(getFacet is null, this);
            ArgumentNullException.ThrowIfNull(factory);
            return (T?)getFacet(specifier, typeof(T), factory);
        }
    }

    internal void Close()
    {
        lock (gate)
        {
            getFacet = null;
        }
    }
}

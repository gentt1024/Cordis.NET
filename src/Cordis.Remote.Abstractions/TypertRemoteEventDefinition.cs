namespace Cordis.Remote;

/// <summary>One host-selected emit event and the explicit codec for each original argument.</summary>
public sealed record TypertRemoteEventDefinition(string Event, IReadOnlyList<TypertCodec> Args)
{
    /// <summary>Optional emit resource readers over positional wire JSON values, boxed as JsonElement.</summary>
    public IReadOnlyDictionary<string, TypertResourceReader>? ResourceReaders
    {
        get;
        init;
    }

    /// <summary>The projected request codec for a scoped waterfall; null for an emit.</summary>
    public TypertCodec? Request
    {
        get;
        internal init;
    }

    /// <summary>The business result codec for a scoped waterfall.</summary>
    public TypertCodec? Result
    {
        get;
        internal init;
    }

    internal Func<Context, string, Action<TypertRemoteEventDispatch>, EffectHandle>? Subscribe
    {
        get;
        init;
    }
}

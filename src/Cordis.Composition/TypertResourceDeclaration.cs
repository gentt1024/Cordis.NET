namespace Cordis.Composition;

/// <summary>Validated named arguments and the method's ordered parameters, before receiver or lookup resolution.</summary>
public sealed record TypertResourceResolveInput(
    IReadOnlyDictionary<string, object?> Arguments,
    IReadOnlyList<TypertInvocationParameter> Parameters);

/// <summary>Extract one resource identity, or return null when this method does not touch this kind.</summary>
public delegate string? TypertResourceResolver(TypertResourceResolveInput input);

/// <summary>Declare the default wire field or resolver for one resource kind.</summary>
public sealed record TypertResourceDeclaration(string? Field)
{
    /// <summary>Create a resolver declaration. An exception or an empty identity refuses admission.</summary>
    public static TypertResourceDeclaration FromResolver(TypertResourceResolver resolve) =>
        new((string?)null)
        {
            Resolve = resolve ?? throw new ArgumentNullException(nameof(resolve))
        };

    /// <summary>Optional default extractor for this kind.</summary>
    public TypertResourceResolver? Resolve
    {
        get;
        private init;
    }
}

/// <summary>A registered kind and its default extraction rule.</summary>
public sealed record TypertResourceEntry(string Kind, string? Field)
{
    /// <summary>Optional default extractor captured by this snapshot.</summary>
    public TypertResourceResolver? Resolve
    {
        get;
        internal init;
    }
}

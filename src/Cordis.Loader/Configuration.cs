using Cordis;

namespace Cordis.Loading;

/// <summary>A raw expression transport node, equivalent to the JSON __jsExpr mapping.</summary>
/// <param name="Source">Expression source text; raw comparison never evaluates it.</param>
public sealed record JsExpression(string Source) : IReadOnlyDictionary<string, object?>
{
    object? IReadOnlyDictionary<string, object?>.this[string key] =>
        key == "__jsExpr" ? Source : throw new KeyNotFoundException(key);

    IEnumerable<string> IReadOnlyDictionary<string, object?>.Keys => ["__jsExpr"];
    IEnumerable<object?> IReadOnlyDictionary<string, object?>.Values => [Source];
    int IReadOnlyCollection<KeyValuePair<string, object?>>.Count => 1;
    bool IReadOnlyDictionary<string, object?>.ContainsKey(string key) => key == "__jsExpr";

    bool IReadOnlyDictionary<string, object?>.TryGetValue(string key, out object? value)
    {
        value = key == "__jsExpr" ? Source : null;
        return key == "__jsExpr";
    }

    IEnumerator<KeyValuePair<string, object?>> IEnumerable<KeyValuePair<string, object?>>.GetEnumerator() =>
        ((IEnumerable<KeyValuePair<string, object?>>)[KeyValuePair.Create<string, object?>("__jsExpr", Source)])
        .GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
        ((IEnumerable<KeyValuePair<string, object?>>)this).GetEnumerator();
}

/// <summary>
/// Evaluates expressions embedded in Cordis configuration.
/// </summary>
public interface IExpressionEvaluator
{
    /// <summary>
    /// Evaluates an expression against the supplied Cordis context.
    /// </summary>
    object? Evaluate(string expression, Context context);
}

/// <summary>Marks a plugin whose raw config contains other entries' configurations.</summary>
public interface ITreeCarrierPlugin : IPlugin
{
}

/// <summary>
/// Represents the tree carrier plugin component.
/// </summary>
/// <param name="plugin">The plugin value.</param>
public sealed class TreeCarrierPlugin(IPlugin plugin) : ITreeCarrierPlugin, IConfigurationPlugin
{
    /// <summary>
    /// Gets the identity value.
    /// </summary>
    public object Identity => plugin.Identity;

    /// <summary>
    /// Gets the name value.
    /// </summary>
    public string? Name => plugin.Name;

    /// <summary>
    /// Gets the dependencies value.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Dependencies => plugin.Dependencies;

    /// <summary>
    /// Resolves config.
    /// </summary>
    public object? ResolveConfig(object? configuration) => plugin.ResolveConfig(configuration);

    /// <summary>Retains the wrapped plugin's optional captured configuration contract.</summary>
    public PluginConfiguration? CaptureConfiguration() => (plugin as IConfigurationPlugin)?.CaptureConfiguration();

    /// <summary>
    /// Applies async.
    /// </summary>
    public Task ApplyAsync(Context context, object? configuration) => plugin.ApplyAsync(context, configuration);
}

/// <summary>
/// Resolves a request to its import identity in the current runtime generation.
/// </summary>
public interface IModuleResolver
{
    /// <summary>
    /// Returns the same module reference for repeated imports in one generation.
    /// Aliases may retain distinct module references while sharing an exported plugin.
    /// </summary>
    ValueTask<ResolvedModule> ResolveAsync(
        string specifier,
        Uri baseUri,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Represents the static module resolver component.
/// </summary>
public sealed class StaticModuleResolver : IModuleResolver
{
    private readonly Dictionary<string, ResolvedModule> modules = new(StringComparer.Ordinal);

    /// <summary>
    /// Performs the register operation.
    /// </summary>
    public StaticModuleResolver Register(string specifier, IPlugin plugin)
    {
        modules[specifier] = new(plugin);
        return this;
    }

    /// <summary>
    /// Resolves async.
    /// </summary>
    public ValueTask<ResolvedModule> ResolveAsync(
        string specifier,
        Uri baseUri,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (modules.TryGetValue(specifier, out var plugin) || modules.TryGetValue(
                new Uri(baseUri, specifier).AbsoluteUri,
                out plugin))
            return ValueTask.FromResult(plugin);
        throw new FileNotFoundException($"Cannot resolve plugin module '{specifier}' from {baseUri}.");
    }
}

/// <summary>Raw entry fields. Missing fields remain distinct from explicit null.</summary>
public class EntryOptions : Dictionary<string, object?>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EntryOptions"/> type.
    /// </summary>
    public EntryOptions() : base(StringComparer.Ordinal)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="EntryOptions"/> type.
    /// </summary>
    public EntryOptions(IEnumerable<KeyValuePair<string, object?>> values) : base(values, StringComparer.Ordinal)
    {
    }

    /// <summary>
    /// Gets the id value.
    /// </summary>
    public string Id
    {
        get => GetValueOrDefault("id") as string ?? "";
        set => this["id"] = value;
    }

    /// <summary>
    /// Gets the name value.
    /// </summary>
    public string Name
    {
        get => GetValueOrDefault("name") as string ?? "";
        set => this["name"] = value;
    }

    /// <summary>
    /// Gets the config value.
    /// </summary>
    public object? Config
    {
        get => GetValueOrDefault("config");
        set => this["config"] = value;
    }

    internal object? RawConfig => TryGetValue("config", out var value) ? value : Undefined.Value;

    /// <summary>
    /// Gets the disabled value.
    /// </summary>
    public object? Disabled
    {
        get => GetValueOrDefault("disabled");
        set => this["disabled"] = value;
    }

    /// <summary>
    /// Gets the group value.
    /// </summary>
    public bool Group
    {
        get => Data.Truthy(GetValueOrDefault("group"));
        set => this["group"] = value;
    }

    private object? GetValueOrDefault(string key) => TryGetValue(key, out var value) ? value : null;
}

/// <summary>
/// Represents the data component.
/// </summary>
public static class Data
{
    /// <summary>
    /// Performs the deep equals operation.
    /// </summary>
    public static bool DeepEquals(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left is IDictionary<string, object?> a && right is IDictionary<string, object?> b)
            return a.Count == b.Count &&
                a.All(pair => b.TryGetValue(pair.Key, out var value) && DeepEquals(pair.Value, value));
        if (left is IEnumerable<object?> x && right is IEnumerable<object?> y)
        {
            using var first = x.GetEnumerator();
            using var second = y.GetEnumerator();
            while (first.MoveNext())
                if (!second.MoveNext() || !DeepEquals(first.Current, second.Current))
                    return false;
            return !second.MoveNext();
        }

        return Equals(left, right);
    }

    /// <summary>
    /// Applies JavaScript truthiness to configuration values, including CLR numeric scalars.
    /// </summary>
    public static bool Truthy(object? value) =>
        value switch
        {
            null or Undefined or false or "" => false,
            (sbyte)0 or (byte)0 or (short)0 or (ushort)0 or 0 or 0u or 0L or 0UL or 0m => false,
            0f or float.NaN or 0d or double.NaN => false,
            _ => true
        };

    /// <summary>
    /// Performs the clone operation.
    /// </summary>
    public static object? Clone(object? value) =>
        Clone(value, new Dictionary<object, object>(ReferenceEqualityComparer.Instance));

    private static object? Clone(object? value, Dictionary<object, object> seen)
    {
        if (value is null or JsExpression)
            return value;
        if (seen.TryGetValue(value, out var existing))
            return existing;
        if (value is IDictionary<string, object?> or IReadOnlyDictionary<string, object?>)
        {
            var result = new EntryOptions();
            seen[value] = result;
            foreach (var pair in (IEnumerable<KeyValuePair<string, object?>>)value)
                result[pair.Key] = Clone(pair.Value, seen);
            return result;
        }

        if (value is IEnumerable<object?> list)
        {
            var result = new List<object?>();
            seen[value] = result;
            foreach (var item in list)
                result.Add(Clone(item, seen));
            return result;
        }

        return value;
    }

    /// <summary>
    /// Performs the entries operation.
    /// </summary>
    public static List<EntryOptions> Entries(object? value) =>
        value is List<EntryOptions> entries
            ? entries
            : value is IEnumerable<object?> list
                ? list
                    .Select(item => item as EntryOptions ?? (item is IDictionary<string, object?> map
                        ? new EntryOptions(map)
                        : throw new FormatException("Entry must be a mapping.")))
                    .ToList()
                : throw new FormatException("Config file must be a top-level array of entries.");

    /// <summary>
    /// Performs the interpolate operation.
    /// </summary>
    public static object? Interpolate(object? value, Context context, IExpressionEvaluator? evaluator) =>
        value switch
        {
            JsExpression expression => (evaluator ??
                throw new NotSupportedException("A JavaScript evaluator is required for !!js expressions.")).Evaluate(
                expression.Source,
                context),
            IDictionary<string, object?> map when map.TryGetValue("__jsExpr", out var source) => (evaluator ??
                throw new NotSupportedException("A JavaScript evaluator is required for !!js expressions.")).Evaluate(
                (string)source!,
                context),
            IDictionary<string, object?> map => new EntryOptions(
                map.Select(kv => KeyValuePair.Create(kv.Key, Interpolate(kv.Value, context, evaluator)))),
            IEnumerable<object?> list => list.Select(item => Interpolate(item, context, evaluator)).ToList(),
            _ => value
        };
}

/// <summary>
/// Represents the entry patches component.
/// </summary>
public static class EntryPatches
{
    private static string Quote(string text) => $"\"{System.Text.Json.JsonEncodedText.Encode(text)}\"";

    /// <summary>Apply ordered patches to a private copy of the file rows and inserted subtrees.</summary>
    public static List<EntryOptions> Apply(
        IReadOnlyList<EntryOptions> data,
        IReadOnlyList<EntryOptions>? patches,
        Action<string>? warn = null) => Apply(data, patches, warn, null);

    internal static List<EntryOptions> Apply(
        IReadOnlyList<EntryOptions> data,
        IReadOnlyList<EntryOptions>? patches,
        Action<string>? warn,
        Action<EntryOptions, List<EntryOptions>>? onPatchRows)
    {
        var result = Data.Entries(Data.Clone(data));
        if (patches is null || patches.Count == 0)
            return result;
        var index = new Dictionary<string, EntryOptions>(StringComparer.Ordinal);

        void Index(IEnumerable<EntryOptions> rows)
        {
            foreach (var row in rows)
            {
                if (row.Id.Length > 0)
                    index[row.Id] = row;
                if (row.Group && row.Config is IEnumerable<object?>)
                    Index(Data.Entries(row.Config));
            }
        }

        Index(result);
        foreach (var patch in patches)
        {
            if (patch.TryGetValue("insert", out var insertion) && Data.Truthy(insertion))
            {
                EntryOptions? target = null;
                if (patch.Id.Length > 0)
                {
                    if (!index.TryGetValue(patch.Id, out target))
                    {
                        warn?.Invoke($"patch insert: entry {Quote(patch.Id)} not found");
                        continue;
                    }

                    if (!target.Group)
                    {
                        warn?.Invoke($"patch insert: entry {Quote(patch.Id)} is not a group");
                        continue;
                    }
                }

                var inserted = Data.Entries(Data.Clone(insertion));
                if (target is null)
                    result.AddRange(inserted);
                else
                {
                    var children = target.Config is IEnumerable<object?> ? Data.Entries(target.Config) : [];
                    children.AddRange(inserted);
                    target.Config = children;
                }

                onPatchRows?.Invoke(patch, inserted);
                Index(inserted);
                continue;
            }

            if (patch.Id.Length == 0)
            {
                warn?.Invoke("patch: id is required for non-insert patches");
                continue;
            }

            if (!index.TryGetValue(patch.Id, out var existing))
            {
                warn?.Invoke($"patch: entry {Quote(patch.Id)} not found");
                continue;
            }

            if (patch.Name.Length > 0 && patch.Name != existing.Name)
            {
                warn?.Invoke(
                    $"patch: name mismatch for {Quote(patch.Id)} (expected {Quote(existing.Name)}, got {Quote(patch.Name)}), skipping");
                continue;
            }

            foreach (var pair in patch)
                if (pair.Key is not ("id" or "name" or "insert"))
                    existing[pair.Key] = pair.Value;
            if (onPatchRows is not null && existing.Group && patch.Config is IEnumerable<object?>)
                onPatchRows(patch, Data.Entries(existing.Config));
        }

        return result;
    }
}

using System.Collections.ObjectModel;

namespace Cordis;

/// <summary>A readonly reference whose identity survives compatible configuration commits.</summary>
/// <typeparam name="T">The projected immutable value type.</typeparam>
public sealed class ConfigReference<T> : IConfigReference
{
    private readonly ConfigurationCell _cell;
    private readonly string _path;
    internal ConfigReference(ConfigurationCell cell, string path) => (_cell, _path) = (cell, path);
    internal ConfigurationCell Cell => _cell;
    object? IConfigReference.UntypedValue => Value;

    /// <summary>The value in the Fiber's latest atomically committed configuration state.</summary>
    public T Value => (T)_cell.State.Values[_path]!;
}

internal interface IConfigReference
{
    object? UntypedValue
    {
        get;
    }
}

internal class ConfigBinding
{
    internal ConfigBinding(IReadOnlyList<string> path)
    {
        Keys = System.Array.AsReadOnly(path.ToArray());
        Path = DisplayPath(path);
    }

    internal IReadOnlyList<string> Keys
    {
        get;
    }

    internal string Path
    {
        get;
    }

    internal static string DisplayPath(IReadOnlyList<string> keys) =>
        keys.Count switch
        {
            0 => "",
            1 when keys[0].Length > 0 && !keys[0].StartsWith('/') => keys[0],
            _ => "/" + string.Join(
                "/",
                keys.Select(key =>
                    key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)))
        };

    internal virtual Type ValueType => typeof(object);

    internal ConfigReference<object?>? ReadReference(object? value)
    {
        foreach (var key in Keys)
        {
            if (!ConfigSnapshots.TryMembers(value, out var members) || !members.TryGetValue(key, out value))
                return null;
        }

        return value as ConfigReference<object?>;
    }

    internal virtual bool TryProject(object? config, out object? value)
    {
        var reference = ReadReference(config);
        value = reference?.Value;
        return reference is not null;
    }

    internal virtual object CreateReference(ConfigurationCell cell) => new ConfigReference<object?>(cell, Path);
}

internal sealed class ConfigBinding<T>(IReadOnlyList<string> path, Func<object?, T> project) : ConfigBinding(path)
{
    internal override Type ValueType => typeof(T);

    internal override bool TryProject(object? config, out object? value)
    {
        if (!ConfigSnapshots.TryCreate(project(config), out value))
            throw new ConfigurationValidationException(
                [$"Volatile configuration '{Path}' must be an acyclic plain value."]);
        return value is T || value is null && default(T) is null;
    }

    internal override object CreateReference(ConfigurationCell cell)
    {
        return new ConfigReference<T>(cell, Path);
    }
}

internal sealed record CapturedConfigSchema(
    ConfigDescriptor Descriptor,
    IReadOnlyList<ConfigBinding> Bindings,
    Func<object?, object?, bool>? OrdinaryEquality,
    Func<object?, object?>? Simplify,
    Func<object?, object?>? DescriptionData,
    Func<object?, bool> IsTypedValue,
    bool DataReferences)
{
    internal object? Resolve(object? raw, object? validated)
    {
        Descriptor.ResolveLazy(DescriptionData is null ? raw : DescriptionData(validated));
        if (!DataReferences)
            return validated;
        if (Descriptor.HasBlockedVolatilePlacement())
            throw new ConfigurationValidationException(["Volatile fields require a fixed object path."]);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var cell = new ConfigurationCell(new(new ReadOnlyDictionary<string, object?>(values)));

        object? Wrap(object? value, ConfigBinding[] paths, int depth)
        {
            if (paths.Length == 0)
                return value;
            var first = paths[0];
            if (first.Keys.Count == depth)
            {
                if (!ConfigSnapshots.TryCreate(value, out var snapshot))
                    throw new ConfigurationValidationException(
                        [$"Volatile configuration '{first.Path}' must be an acyclic plain value."]);
                values.Add(first.Path, snapshot);
                return first.CreateReference(cell);
            }

            if (!ConfigSnapshots.TryMembers(value, out var source))
                return value;
            Dictionary<string, object?>? result = null;
            foreach (var group in paths.GroupBy(path => path.Keys[depth], StringComparer.Ordinal))
            {
                var item = source.GetValueOrDefault(group.Key, Undefined.Value);
                var wrapped = Wrap(item, group.ToArray(), depth + 1);
                if (ReferenceEquals(item, wrapped))
                    continue;
                result ??= new Dictionary<string, object?>(source, StringComparer.Ordinal);
                result[group.Key] = wrapped;
            }

            return result is null ? value : new ReadOnlyDictionary<string, object?>(result);
        }

        return Wrap(validated, Bindings.ToArray(), 0);
    }

    internal ConfigurationCell? DataCell(object? config)
    {
        foreach (var binding in Bindings)
            if (binding.ReadReference(config) is { } reference)
                return reference.Cell;
        return null;
    }

    internal bool TryProject(object? config, out IReadOnlyDictionary<string, object?> values)
    {
        if (DataReferences)
        {
            values = DataCell(config)?.State.Values ?? ReadOnlyDictionary<string, object?>.Empty;
            return true;
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var binding in Bindings)
        {
            if (!binding.TryProject(config, out var value))
            {
                values = result;
                return false;
            }

            result.Add(binding.Path, value);
        }

        values = new ReadOnlyDictionary<string, object?>(result);
        return true;
    }
}

// References own only detached field snapshots. The Fiber owns the effective config
// and plugin delegates, so retaining a scalar reference cannot keep their ALC alive.
internal sealed record ConfigurationState(IReadOnlyDictionary<string, object?> Values);

internal sealed class ConfigurationCell(ConfigurationState initial)
{
    private ConfigurationState _state = initial;

    internal ConfigurationState State
    {
        get => Volatile.Read(ref _state);
        set => Volatile.Write(ref _state, value);
    }
}

/// <summary>A validated, detached candidate bound to one active Fiber and one committed state.</summary>
public sealed class ConfigurationUpdate
{
    private readonly Fiber _fiber;
    private readonly long _revision;
    private readonly ConfigurationState _previous;
    private readonly ConfigurationState _next;
    private readonly ConfigurationCell _cell;
    private int _used;

    internal ConfigurationUpdate(
        Fiber fiber,
        long revision,
        ConfigurationCell cell,
        ConfigurationState previous,
        IReadOnlyDictionary<string, object?> projectedValues,
        object? effective,
        object? raw,
        CapturedConfigSchema schema)
    {
        _revision = revision;
        (_fiber, _cell, _previous, RawConfig) = (fiber, cell, previous, raw);
        Config = effective;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var changed = new List<IReadOnlyList<string>>();
        foreach (var (path, value) in projectedValues)
        {
            if (ConfigSnapshots.Equal(previous.Values[path], value))
                values.Add(path, previous.Values[path]);
            else
            {
                values.Add(path, value);
                changed.Add(schema.Bindings.First(binding => binding.Path == path).Keys);
            }
        }

        _next = new(new ReadOnlyDictionary<string, object?>(values));
        ChangedKeyPaths = System.Array.AsReadOnly(changed.ToArray());
    }

    /// <summary>The raw input supplied to the single validation attempt.</summary>
    public object? RawConfig
    {
        get;
    }

    /// <summary>The candidate's validated effective value.</summary>
    public object? Config
    {
        get;
    }

    /// <summary>Projected path names for callers using the original string API.</summary>
    public IReadOnlyList<string> ChangedPaths =>
        Array.AsReadOnly(ChangedKeyPaths.Select(ConfigBinding.DisplayPath).ToArray());

    /// <summary>Volatile field paths whose detached values differ.</summary>
    public IReadOnlyList<IReadOnlyList<string>> ChangedKeyPaths
    {
        get;
    }

    /// <summary>Atomically publish references, retaining effective identity, without update hooks, saving, or reapplying.</summary>
    /// <returns>False when stale or no longer active. A candidate can be consumed only once.</returns>
    public bool Commit()
    {
        _fiber.Context.VerifyAccess();
        if (Interlocked.Exchange(ref _used, 1) != 0)
            throw new InvalidOperationException("This configuration candidate has already been consumed.");
        return _fiber.CommitConfiguration(_revision, _cell, _previous, _next);
    }
}

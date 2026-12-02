namespace Cordis;

public sealed partial class Context
{
    internal Context? ShadowProvider
    {
        get;
        set;
    }

    /// <summary>
    /// Returns a string representation of this instance.
    /// </summary>
    public override string ToString() => $"Context <{Fiber.Name}>";

    /// <summary>
    /// Determines whether is.
    /// </summary>
    public static bool Is(object? value) => value is Context;

    private string? _baseUrl;
    private bool _hasBaseUrl;
    private Func<Context, bool>? _filter;
    private bool _hasFilter;

    /// <summary>
    /// Gets the base url value.
    /// </summary>
    public string? BaseUrl
    {
        get => _hasBaseUrl ? _baseUrl : _scopeParent?.BaseUrl;
        set
        {
            _hasBaseUrl = true;
            _baseUrl = value;
        }
    }

    /// <summary>
    /// Gets the filter value.
    /// </summary>
    public Func<Context, bool>? Filter
    {
        get => _hasFilter ? _filter : _scopeParent?.Filter;
        set
        {
            _hasFilter = true;
            _filter = value;
        }
    }

    /// <summary>
    /// Gets the metadata value.
    /// </summary>
    public IDictionary<string, object?> Metadata
    {
        get;
    } = new Dictionary<string, object?>();

    /// <summary>
    /// Gets the registry value.
    /// </summary>
    public RegistryService Registry => new(this);

    /// <summary>
    /// Gets the reflect value.
    /// </summary>
    public ReflectService Reflect => new(this);

    /// <summary>
    /// Gets the events value.
    /// </summary>
    public EventsService Events => new(this);

    /// <summary>
    /// Gets the logger value.
    /// </summary>
    public LoggerService Logger => new(this);

    /// <summary>
    /// Creates the requested value.
    /// </summary>
    public Context Extend() => new(_runtime, this);

    /// <summary>
    /// Determines whether isolate.
    /// </summary>
    public Context Isolate(string name, object? label = null)
    {
        var context = Extend();
        context._realms[name] = label ?? new object();
        return context;
    }

    /// <summary>
    /// Intercepts the requested value.
    /// </summary>
    public Context Intercept(string name, object? config)
    {
        var context = Extend();
        context._intercepts[name] = config;
        return context;
    }

    /// <summary>
    /// Gets the scope parent value.
    /// </summary>
    public Context? ScopeParent => _scopeParent;

    /// <summary>
    /// Performs the reparent operation.
    /// </summary>
    public void Reparent(Context parent)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(parent);
        ChangeScope(parent, _realms)?.Invoke();
    }

    /// <summary>Replace the isolation labels declared on this context.</summary>
    public void SetIsolations(IReadOnlyDictionary<string, object> realms)
    {
        VerifyAccess();
        ChangeScope(_scopeParent, realms)?.Invoke();
    }

    // Loader changes the parent and local labels in one turn. Its config update
    // runs against that scope before provisions migrate and dependents are notified.
    internal Action? ChangeScope(Context? parent, IReadOnlyDictionary<string, object> realms)
    {
        if (parent is not null && !ReferenceEquals(parent.Root, Root))
            throw new ArgumentException("Contexts must share a root.", nameof(parent));
        var reparent = !ReferenceEquals(_scopeParent, parent);
        if (reparent)
            for (var ancestor = parent;ancestor is not null;ancestor = ancestor._scopeParent)
                if (ReferenceEquals(ancestor, this))
                    throw new ArgumentException("Context ancestry cannot contain a cycle.", nameof(parent));

        var changeLabels = !ReferenceEquals(_realms, realms) && (realms.Count != _realms.Count || realms.Any(pair =>
            !_realms.TryGetValue(pair.Key, out var previous) || !ReferenceEquals(previous, pair.Value)));
        if (!reparent && !changeLabels)
            return null;

        var names = new HashSet<string>(_realms.Keys, StringComparer.Ordinal);
        names.UnionWith(realms.Keys);
        if (reparent)
        {
            // A move can also change labels inherited from either group.
            for (var scope = _scopeParent;scope?._scopeParent is not null;scope = scope._scopeParent)
                names.UnionWith(scope._realms.Keys);
            for (var scope = parent;scope?._scopeParent is not null;scope = scope._scopeParent)
                names.UnionWith(scope._realms.Keys);
        }

        var previousRealms = names.ToDictionary(name => name, Realm, StringComparer.Ordinal);
        _scopeParent = parent;
        if (changeLabels)
        {
            _realms.Clear();
            foreach (var pair in realms)
                _realms.Add(pair.Key, pair.Value);
        }

        // A nested isolation owns its service scope even when it names the same label.
        bool Inside(Context scope, string name)
        {
            for (Context? current = scope;current is not null;current = current._scopeParent)
            {
                if (ReferenceEquals(current, this))
                    return true;
                if (current._realms.ContainsKey(name))
                    break;
            }

            return false;
        }

        var changes = new Dictionary<string, (object Old, object New, ServiceEntry? Source, bool Inside)>();
        foreach (var (name, oldRealm) in previousRealms)
        {
            var newRealm = Realm(name);
            if (ReferenceEquals(oldRealm, newRealm))
                continue;
            var source = _runtime.Services.GetValueOrDefault(oldRealm);
            var target = _runtime.Services.GetValueOrDefault(newRealm);
            if (source is null && target is null)
                continue;
            var movesWithScope = (source is null || Inside(source.Context, name)) &&
                (target is null || Inside(target.Context, name));
            changes.Add(name, (oldRealm, newRealm, source, movesWithScope));
        }

        if (changes.Count == 0)
            return null;
        return () =>
        {
            foreach (var change in changes.Values)
            {
                if (change.Inside && change.Source is { } source &&
                    ReferenceEquals(_runtime.Services.GetValueOrDefault(change.Old), source) &&
                    _runtime.Services.TryAdd(change.New, source))
                {
                    _runtime.Services.Remove(change.Old);
                    source.Realm = change.New;
                }
            }

            _runtime.Notify(
                Root,
                changes.Keys.ToArray(),
                (context, name) =>
                {
                    var change = changes[name];
                    var realm = context.Realm(name);
                    return (ReferenceEquals(realm, change.Old) || ReferenceEquals(realm, change.New)) &&
                        Inside(context, name) != change.Inside;
                });
        };
    }

    /// <summary>
    /// Sets intercepts.
    /// </summary>
    public void SetIntercepts(IReadOnlyDictionary<string, object?> configs)
    {
        VerifyAccess();
        _intercepts.Clear();
        foreach (var pair in configs)
            _intercepts[pair.Key] = pair.Value;
    }

    /// <summary>
    /// Finds metadata.
    /// </summary>
    public object? FindMetadata(string name) =>
        Metadata.TryGetValue(name, out var value) ? value : _scopeParent?.FindMetadata(name);

    internal object Realm(string name) =>
        _realms.TryGetValue(name, out var label) ? label :
        _scopeParent is not null ? _scopeParent.Realm(name) : _realms[name] = new object();

    /// <summary>
    /// Intercepts s.
    /// </summary>
    public IEnumerable<object?> Intercepts(string name)
    {
        if (_scopeParent is not null)
            foreach (var item in _scopeParent.Intercepts(name))
                yield return item;
        if (_intercepts.TryGetValue(name, out var config))
            yield return config;
    }

    internal void AddIntercept(string name, object? config) => _intercepts[name] = config;

    /// <summary>
    /// Performs the plugin operation.
    /// </summary>
    public Fiber Plugin(IPlugin plugin, object? configuration = null)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(plugin);
        return _runtime.Register(this, plugin, configuration);
    }

    /// <summary>
    /// Injects the requested value.
    /// </summary>
    public Fiber Inject(IReadOnlyDictionary<string, object?> dependencies, Action<Context> callback) =>
        Plugin(
            new Plugin<object?>
            {
                InjectConfig = dependencies,
                Apply = (ctx, _) => callback(ctx)
            });

    /// <summary>
    /// Injects the requested value.
    /// </summary>
    public Fiber Inject(IReadOnlyDictionary<string, object?> dependencies, Func<Context, Task> callback) =>
        Plugin(
            new Plugin<object?>
            {
                InjectConfig = dependencies,
                ApplyAsync = (ctx, _) => callback(ctx)
            });

    /// <summary>
    /// Gets the requested value.
    /// </summary>
    public object? Get(string name, bool strict = true) => Reflect.Get(name, strict);

    /// <summary>
    /// Sets the requested value.
    /// </summary>
    public void Set(string name, object? value) => Reflect.Set(name, value);

    /// <summary>
    /// Performs the on operation.
    /// </summary>
    public EffectHandle On(string name, CordisEventHandler callback, EventOptions? options = null) =>
        Events.On(name, callback, options);

    /// <summary>
    /// Performs the once operation.
    /// </summary>
    public EffectHandle Once(string name, CordisEventHandler callback, EventOptions? options = null) =>
        Events.Once(name, callback, options);

    /// <summary>
    /// Emits the requested value.
    /// </summary>
    public void Emit(string name, params object?[] args) => Events.Emit(name, args);

    /// <summary>
    /// Performs the parallel async operation.
    /// </summary>
    public Task ParallelAsync(string name, params object?[] args) => Events.ParallelAsync(name, args);

    /// <summary>
    /// Performs the serial async operation.
    /// </summary>
    public Task<object?> SerialAsync(string name, params object?[] args) => Events.SerialAsync(name, args);

    /// <summary>
    /// Performs the bail operation.
    /// </summary>
    public object? Bail(string name, params object?[] args) => Events.Bail(name, args);

    /// <summary>
    /// Performs the waterfall operation.
    /// </summary>
    public object? Waterfall(string name, Func<object?> next, params object?[] args) =>
        Events.Waterfall(name, next, args);
}

/// <summary>Registry identity is the entry callback, never the display name.</summary>
public sealed class RegistryService(Context context)
{
    /// <summary>
    /// Gets the count value.
    /// </summary>
    public int Count => context._runtime.Plugins.Count;

    /// <summary>
    /// Gets the values value.
    /// </summary>
    public IEnumerable<PluginRuntime> Values => context._runtime.Plugins.Values;

    /// <summary>
    /// Gets the requested value.
    /// </summary>
    public PluginRuntime? Get(IPlugin plugin) => context._runtime.Plugins.GetValueOrDefault(plugin.Identity);

    /// <summary>
    /// Determines whether has.
    /// </summary>
    public bool Has(IPlugin plugin) => Get(plugin) is not null;

    /// <summary>
    /// Deletes async.
    /// </summary>
    public async Task<bool> DeleteAsync(IPlugin plugin)
    {
        bool removed = false;
        await context.RunAsync(async _ =>
        {
            if (!context._runtime.Plugins.Remove(plugin.Identity, out var runtime))
                return;
            removed = true;
            await Task.WhenAll(runtime.Fibers.ToArray().Select(fiber => fiber.DisposeAsync().AsTask()));
        });
        return removed;
    }
}

/// <summary>
/// Represents the plugin runtime component.
/// </summary>
public sealed class PluginRuntime
{
    internal PluginRuntime(PluginDefinition definition) => Definition = definition;

    internal PluginDefinition Definition
    {
        get;
    }

    internal List<Fiber> MutableFibers
    {
        get;
    } = [];

    /// <summary>
    /// Gets the name value.
    /// </summary>
    public string? Name => Definition.Name;

    /// <summary>
    /// Gets the identity value.
    /// </summary>
    public object Identity => Definition.Identity;

    /// <summary>
    /// Gets the fibers value.
    /// </summary>
    public IReadOnlyList<Fiber> Fibers => MutableFibers;
}

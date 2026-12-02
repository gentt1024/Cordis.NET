namespace Cordis;

internal sealed class Runtime
{
    internal readonly CordisExecutionContext Execution = new();
    internal readonly Dictionary<object, ServiceEntry> Services = new(ReferenceEqualityComparer.Instance);
    internal readonly Dictionary<string, Accessor> Accessors = new(StringComparer.Ordinal);
    internal readonly HashSet<string> ServiceNames = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, List<EventHook>> Hooks = new(StringComparer.Ordinal);
    internal readonly Dictionary<object, PluginRuntime> Plugins = new(ReferenceEqualityComparer.Instance);
    internal readonly SortedList<long, ILogExporter> Exporters = [];
    internal readonly List<LogMessage> LogBuffer = [];
    internal long ExporterCounter, MessageCounter;
    internal int BufferSize = 1000;
    internal Context Root = null!;
    private long _counter;

    internal IEnumerable<ILogExporter> RegisteredExporters()
    {
        int index = 0;
        while (index < Exporters.Count)
        {
            long id = Exporters.GetKeyAtIndex(index);
            yield return Exporters.GetValueAtIndex(index);
            // Callbacks may remove themselves or earlier exporters. New IDs always append.
            index = Math.Min(index + 1, Exporters.Count);
            while (index > 0 && Exporters.GetKeyAtIndex(index - 1) > id)
                index--;
        }
    }

    internal long NextServiceId() => ++_serviceId;
    private long _serviceId;
    private readonly Action<Exception>? _report;
    internal Runtime(Action<Exception>? report) => _report = report;

    internal void Report(Exception error)
    {
        _report?.Invoke(error);
        Root.Logger.Error(error);
    }

    internal Fiber Register(Context parent, IPlugin author, object? config)
    {
        parent.Fiber.AssertCanCreateEffect();
        var identity = author.Identity;
        var inject = author.Dependencies;
        if (!Plugins.TryGetValue(identity, out PluginRuntime? plugin))
        {
            var captured = (author as IConfigurationPlugin)?.CaptureConfiguration();
            plugin = new PluginRuntime(
                new(
                    identity,
                    author.Name,
                    captured?.Validate ?? author.ResolveConfig,
                    author.ApplyAsync,
                    captured?.Schema));
            Plugins.Add(identity, plugin);
        }

        var fiber = new Fiber(this, parent, plugin, inject, ++_counter, config);
        plugin.MutableFibers.Add(fiber);
        fiber.AttachOwnership();
        try
        {
            parent.Events.Emit("internal/plugin", fiber);
        }
        catch
        {
            // Task-backed rollback starts immediately; preserve the original synchronous exception.
#pragma warning disable CA2012
            _ = fiber.DisposeAsync();
#pragma warning restore CA2012
            throw;
        }

        foreach (var pair in fiber.Inject)
            if (pair.Value is not null)
                fiber.Context.AddIntercept(pair.Key, pair.Value);
        if (fiber.Uid is not null && parent.Fiber.State != FiberState.Unloading)
        {
            foreach (string name in fiber.Inject.Keys)
                fiber.CheckImpl(name);
            fiber.Refresh();
        }

        return fiber;
    }

    internal void Remove(Fiber fiber)
    {
        var registration = fiber.Registration!;
        registration.MutableFibers.Remove(fiber);
        var identity = registration.Definition.Identity;
        if (registration.Fibers.Count == 0 && ReferenceEquals(Plugins.GetValueOrDefault(identity), registration))
            Plugins.Remove(identity);
    }

    internal Fiber[] Notify(Context context, params string[] names) =>
        Notify(context, names, (target, name) => ReferenceEquals(target.Realm(name), context.Realm(name)));

    internal Fiber[] Notify(Context context, string[] names, Func<Context, string, bool> filter)
    {
        var affected = new List<Fiber>();
        foreach (var fiber in Plugins.Values.SelectMany(plugin => plugin.Fibers).ToArray())
        {
            bool changed = false;
            foreach (string name in names)
            {
                if (!fiber.Inject.ContainsKey(name) || !filter(fiber.Context, name))
                    continue;
                fiber.CheckImpl(name);
                changed = true;
            }

            if (changed)
            {
                fiber.Refresh();
                affected.Add(fiber);
            }
        }

        foreach (string name in names)
        {
            var receiver = context.Extend();
            receiver.Filter = target => filter(target, name);
            context.Events.EmitWith(receiver, "internal/service", name, Resolve(context, name, false)?.Value);
        }

        return affected.ToArray();
    }

    internal void NotifyOwner(Fiber owner)
    {
        foreach (var entry in owner.Provisions.ToArray())
            if (ReferenceEquals(Services.GetValueOrDefault(entry.Realm), entry))
                Notify(entry.Context.Isolate(entry.Name, entry.Realm), entry.Name);
    }

    internal ServiceEntry? Resolve(Context context, string name, bool strict)
    {
        if (!Services.TryGetValue(context.Realm(name), out ServiceEntry? service))
            return null;
        return !strict || service.Owner.State == FiberState.Active ? service : null;
    }
}

internal sealed class ServiceEntry(long id, string name, Context context, object? value, Func<Context, bool>? check)
{
    // The registered slot can differ from the provider's current scope after a blocked move.
    internal object Realm
    {
        get;
        set;
    } = context.Realm(name);

    internal long Id
    {
        get;
    } = id;

    internal HashSet<Fiber> Dependents
    {
        get;
    } = [];

    private TaskCompletionSource? _released;

    internal Task WhenReleased() => Dependents.Count == 0
        ? Task.CompletedTask
        : (_released ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    internal void Release(Fiber fiber)
    {
        if (!Dependents.Remove(fiber) || Dependents.Count != 0)
            return;
        _released?.TrySetResult();
        _released = null;
    }

    internal string Name
    {
        get;
    } = name;

    internal Context Context
    {
        get;
    } = context;

    internal Fiber Owner
    {
        get;
    } = context.Fiber;

    internal object? Value
    {
        get;
        set;
    } = value;

    internal Func<Context, bool>? Check
    {
        get;
    } = check;
}

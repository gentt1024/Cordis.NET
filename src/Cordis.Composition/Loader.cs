using Cordis;

namespace Cordis.Composition;

/// <summary>A tree-local edit, reported after the group's rows have changed.</summary>
/// <param name="Id">The id local to the receiving tree.</param>
/// <param name="Group">The group containing the edited row, or its former group on removal.</param>
/// <param name="Options">Current options on create or update.</param>
/// <param name="Legacy">Previous options on update or removal.</param>
/// <param name="From">Previous group for a move within this tree.</param>
public sealed record EntryChange(
    string Id,
    EntryGroup Group,
    EntryOptions? Options = null,
    EntryOptions? Legacy = null,
    EntryGroup? From = null);

/// <summary>
/// Represents the entry tree component.
/// </summary>
public class EntryTree
{
    /// <summary>
    /// Gets the separator value.
    /// </summary>
    public const char Separator = ':';

    /// <summary>
    /// Gets the context value.
    /// </summary>
    public Context Context
    {
        get;
    }

    /// <summary>
    /// Gets the loader value.
    /// </summary>
    public Loader Loader
    {
        get;
        protected set;
    } = null!;

    /// <summary>
    /// Gets the owner value.
    /// </summary>
    public Entry? Owner
    {
        get;
    }

    /// <summary>
    /// Gets the base uri value.
    /// </summary>
    public Uri BaseUri
    {
        get;
    }

    /// <summary>
    /// Gets the root value.
    /// </summary>
    public EntryGroup Root
    {
        get;
    }

    /// <summary>
    /// Gets the store value.
    /// </summary>
    public Dictionary<string, Entry> Store
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the enable logs value.
    /// </summary>
    public bool EnableLogs
    {
        get;
        set;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="EntryTree"/> type.
    /// </summary>
    public EntryTree(Context context, Loader loader, Uri baseUri, Entry? owner = null)
    {
        Context = context;
        Loader = loader;
        BaseUri = baseUri;
        Owner = owner;
        Root = new EntryGroup(context, this, owner);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="EntryTree"/> type.
    /// </summary>
    protected EntryTree(Context context, Uri baseUri)
    {
        Context = context;
        BaseUri = baseUri;
        Root = new EntryGroup(context, this);
    }

    /// <summary>
    /// Performs the entries operation.
    /// </summary>
    public IEnumerable<Entry> Entries()
    {
        foreach (var entry in Store.Values.ToArray())
        {
            yield return entry;
            if (entry.Subtree is not null)
                foreach (var child in entry.Subtree.Entries())
                    yield return child;
        }
    }

    /// <summary>
    /// Waits for async.
    /// </summary>
    public async Task WaitAsync()
    {
        while (true)
        {
            var entries = Entries().ToArray();
            var tasks = entries.Select(e => e.Initializing).Where(t => t is not null).Cast<Task>().ToArray();
            foreach (var task in tasks)
                try
                {
                    await task;
                }
                catch (Exception error)
                {
                    Loader.Report(error);
                }

            var observed = entries
                .Select(entry => (Entry: entry, Fiber: entry.Fiber, State: entry.Fiber?.State))
                .ToArray();
            foreach (var item in observed)
                if (item.Fiber is { } fiber)
                    try
                    {
                        await fiber.WaitAsync();
                        item.Entry.LastError = null;
                    }
                    catch (Exception error)
                    {
                        item.Entry.LastError = error;
                    }

            var current = Entries().ToArray();
            if (entries.SequenceEqual(current) &&
                current.All(entry =>
                    entry.Initializing is null &&
                    entry.Fiber?.State is not (FiberState.Loading or FiberState.Unloading)) && observed.All(item =>
                    ReferenceEquals(item.Fiber, item.Entry.Fiber) && item.State == item.Entry.Fiber?.State))
                return;
        }
    }

    /// <summary>
    /// Performs the ensure id operation.
    /// </summary>
    public string EnsureId(EntryOptions options)
    {
        if (options.Id.Length == 0)
        {
            do
            {
                options.Id = Guid.NewGuid().ToString("N")[..8];
            } while (Store.ContainsKey(options.Id));
        }

        return options.Id;
    }

    /// <summary>
    /// Resolves the requested value.
    /// </summary>
    public Entry Resolve(string id)
    {
        var parts = id.Split(Separator);
        var tree = this;
        foreach (var part in parts[..^1])
            tree = tree.Store.GetValueOrDefault(part)?.Subtree ??
                throw new KeyNotFoundException($"Cannot resolve entry {id}.");
        return tree.Store.GetValueOrDefault(parts[^1]) ?? throw new KeyNotFoundException($"Cannot resolve entry {id}.");
    }

    /// <summary>
    /// Resolves group.
    /// </summary>
    public EntryGroup ResolveGroup(string? id) =>
        string.IsNullOrEmpty(id)
            ? Root
            : Resolve(id).Subgroup ?? throw new InvalidOperationException($"Entry {id} is not a group.");

    /// <summary>
    /// Creates async.
    /// </summary>
    public Task<string> CreateAsync(EntryOptions options, string? parent = null, int position = int.MaxValue) =>
        InDomain(async () =>
        {
            var group = ResolveGroup(parent);
            var id = group.Tree.EnsureId(options);
            group.Data.Insert(Math.Clamp(position, 0, group.Data.Count), options);
            group.Tree.Commit(new(id, group, options));
            return await group.CreateAsync(options);
        });

    /// <summary>
    /// Removes async.
    /// </summary>
    public Task RemoveAsync(string id) =>
        Context.RunAsync(async _ =>
        {
            var entry = Resolve(id);
            var group = entry.Parent;
            var legacy = entry.Options;
            var removal = group.RemoveAsync(legacy.Id);
            group.Tree.Commit(new(legacy.Id, group, Legacy: legacy));
            await removal;
        });

    /// <summary>
    /// Updates async.
    /// </summary>
    public Task UpdateAsync(
        string id,
        EntryOptions options,
        string? parent = null,
        int position = int.MaxValue,
        bool move = false) =>
        Context.RunAsync(async _ =>
        {
            var entry = Resolve(id);
            var source = entry.Parent;
            var legacy = new EntryOptions(entry.Options);
            if (move)
            {
                var target = ResolveGroup(parent);
                for (var owner = target.Owner;owner is not null;owner = owner.Parent.Owner)
                    if (ReferenceEquals(entry, owner))
                        throw new ArgumentException(
                            "An entry cannot move into its own group or descendant.",
                            nameof(parent));
                var moved = target.Tree == source.Tree ? [] : SameTreeMembers(entry).ToArray();
                foreach (var member in moved)
                    if (target.Tree.Store.ContainsKey(member.Options.Id))
                        throw new InvalidOperationException(
                            $"Entry {member.Options.Id} already exists in the target tree.");
                source.Data.Remove(entry.Options);
                target.Data.Insert(Math.Clamp(position, 0, target.Data.Count), entry.Options);
                entry.Parent = target;
                foreach (var member in moved)
                {
                    source.Tree.Store.Remove(member.Options.Id);
                    target.Tree.Store.Add(member.Options.Id, member);
                    if (member.Subgroup is { } subgroup && subgroup.Tree == source.Tree)
                        subgroup.Tree = target.Tree;
                }
            }

            var update = entry.UpdateAsync(options, force: true);
            if (entry.Parent.Tree != source.Tree)
            {
                source.Tree.Commit(new(legacy.Id, source, Legacy: legacy));
                entry.Parent.Tree.Commit(new(legacy.Id, entry.Parent, entry.Options));
            }
            else
                source.Tree.Commit(
                    new(legacy.Id, entry.Parent, entry.Options, legacy, entry.Parent == source ? null : source));

            await update;
        });

    private static IEnumerable<Entry> SameTreeMembers(Entry entry)
    {
        yield return entry;
        if (entry.Subgroup is not { } group || group.Tree != entry.Parent.Tree)
            yield break;
        foreach (var row in group.Data)
            if (group.Tree.Store.TryGetValue(row.Id, out var child) && child.Parent == group)
                foreach (var member in SameTreeMembers(child))
                    yield return member;
    }

    private async Task<T> InDomain<T>(Func<Task<T>> action)
    {
        T result = default!;
        await Context.RunAsync(async _ => result = await action());
        return result;
    }

    /// <summary>
    /// Reports one applied explicit mutation. Legacy persistence subclasses may override Write.
    /// </summary>
    public virtual void Commit(EntryChange change) => Write();

    /// <summary>Request persistence from a tree implementing the original write hook.</summary>
    public virtual void Write()
    {
    }
}

/// <summary>
/// Represents the entry group component.
/// </summary>
/// <param name="context">The context value.</param>
/// <param name="tree">The tree value.</param>
/// <param name="owner">The owner value.</param>
public sealed class EntryGroup(Context context, EntryTree tree, Entry? owner = null)
{
    /// <summary>
    /// Gets the context value.
    /// </summary>
    public Context Context
    {
        get;
    } = context;

    /// <summary>
    /// Gets the tree value.
    /// </summary>
    public EntryTree Tree
    {
        get;
        internal set;
    } = tree;

    /// <summary>
    /// Gets the owner value.
    /// </summary>
    public Entry? Owner
    {
        get;
    } = owner;

    /// <summary>
    /// Gets the data value.
    /// </summary>
    public List<EntryOptions> Data
    {
        get;
        private set;
    } = [];

    /// <summary>
    /// Creates async.
    /// </summary>
    public async Task<string> CreateAsync(EntryOptions options)
    {
        var id = Tree.EnsureId(options);
        if (!Tree.Store.TryGetValue(id, out var entry))
            Tree.Store[id] = entry = new Entry(Tree.Loader, this);
        entry.Parent = this;
        await entry.UpdateAsync(options, create: true, force: true);
        return entry.Id;
    }

    /// <summary>
    /// Removes async.
    /// </summary>
    public Task RemoveAsync(string id, bool disposing = false) =>
        Context.RunAsync(_ => RemoveOwnedAsync(id, disposing));

    private async Task RemoveOwnedAsync(string id, bool disposing)
    {
        if (!Tree.Store.TryGetValue(id, out var entry) || !ReferenceEquals(entry.Parent, this))
            return;
        Tree.Store.Remove(id);
        entry.Removing = true;
        var options = entry.Options;
        var cleanup = entry.Fiber?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        try
        {
            if (!disposing)
                Data.Remove(options);
            Context.Emit("loader/partial-dispose", entry, options, false);
        }
        finally
        {
            await cleanup;
        }
    }

    /// <summary>
    /// Updates async.
    /// </summary>
    public Task UpdateAsync(List<EntryOptions> data) =>
        Context.RunAsync(async _ =>
        {
            var old = Data.ToArray();
            Data = data;
            var changes = new Dictionary<string, EntryOptions?>(StringComparer.Ordinal);
            foreach (var row in old)
                changes[row.Id] = null;
            foreach (var row in data)
                changes[Tree.EnsureId(row)] = row;
            await Task.WhenAll(
                changes.Select(async pair =>
                {
                    if (pair.Value is null)
                    {
                        await RemoveAsync(pair.Key);
                        return;
                    }

                    try
                    {
                        await CreateAsync(pair.Value);
                    }
                    catch (Exception error)
                    {
                        Tree.Loader.Report(error);
                    }
                }));
        });

    /// <summary>
    /// Stops async.
    /// </summary>
    public Task StopAsync() =>
        Context.RunAsync(_ => Task.WhenAll(Data.ToArray().Select(row => RemoveOwnedAsync(row.Id, true))));
}

/// <summary>
/// Represents the entry component.
/// </summary>
public sealed class Entry
{
    internal const string MetadataKey = "cordis.entry";
    private readonly Dictionary<string, object> localRealms = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the loader value.
    /// </summary>
    public Loader Loader
    {
        get;
    }

    /// <summary>
    /// Gets the context value.
    /// </summary>
    public Context Context
    {
        get;
        private set;
    }

    /// <summary>
    /// Gets the parent value.
    /// </summary>
    public EntryGroup Parent
    {
        get;
        internal set;
    }

    /// <summary>
    /// Gets the options value.
    /// </summary>
    public EntryOptions Options
    {
        get;
        private set;
    } = new();

    /// <summary>
    /// Gets the fiber value.
    /// </summary>
    public Fiber? Fiber
    {
        get;
        internal set;
    }

    /// <summary>The actual import used by the current Fiber; later name resolution does not replace it.</summary>
    public ResolvedModule? Module
    {
        get;
        internal set;
    }

    /// <summary>
    /// Gets the subgroup value.
    /// </summary>
    public EntryGroup? Subgroup
    {
        get;
        internal set;
    }

    /// <summary>
    /// Gets the subtree value.
    /// </summary>
    public EntryTree? Subtree
    {
        get;
        internal set;
    }

    /// <summary>
    /// Gets the last error value.
    /// </summary>
    public Exception? LastError
    {
        get;
        internal set;
    }

    internal Task? Initializing
    {
        get;
        private set;
    }

    internal bool Removing
    {
        get;
        set;
    }

    internal bool IsRemoving => Removing || Parent.Owner?.IsRemoving is true;

    internal bool IsTreeCarrier
    {
        get;
        private set;
    }

    /// <summary>
    /// Gets the id value.
    /// </summary>
    public string Id => Parent.Tree.Owner is { } owner ? owner.Id + EntryTree.Separator + Options.Id : Options.Id;

    /// <summary>
    /// Gets the disabled value.
    /// </summary>
    public bool Disabled
    {
        get
        {
            if (Options.Group)
                return false;
            for (Entry? row = this;row is not null;row = row.Parent.Owner)
                if (Data.Truthy(Data.Interpolate(row.Options.Disabled, row.Context, Loader.ExpressionEvaluator)))
                    return true;
            return false;
        }
    }

    internal Entry(Loader loader, EntryGroup parent)
    {
        Loader = loader;
        Parent = parent;
        Context = parent.Context.Extend();
        Context.Metadata[MetadataKey] = this;
        Context.Emit("loader/entry-init", this);
    }

    private Task PatchContextAsync(IReadOnlyList<string> changes)
    {
        return EventsService.AwaitResult(
            Context.Events.WaterfallWith(Context, "loader/patch-context", ApplyAsync, this));

        async Task ApplyAsync()
        {
            var realms = new Dictionary<string, object>(StringComparer.Ordinal);
            if (Options.GetValueOrDefault("isolate") is IDictionary<string, object?> isolates)
                foreach (var pair in isolates)
                {
                    if (!Data.Truthy(pair.Value))
                        continue;
                    if (pair.Value is true)
                    {
                        if (!localRealms.TryGetValue(pair.Key, out var realm))
                            localRealms[pair.Key] = realm = new object();
                        realms[pair.Key] = realm;
                    }
                    else
                        realms[pair.Key] = Loader.NamedRealm(
                            pair.Key,
                            Convert.ToString(pair.Value, System.Globalization.CultureInfo.InvariantCulture)!);
                }

            var finish = Context.ChangeScope(Parent.Context, realms);
            Context.SetIntercepts(
                Options.GetValueOrDefault("intercept") as IReadOnlyDictionary<string, object?> ??
                new Dictionary<string, object?>());
            if (Fiber?.Uid is not null && (changes.Contains("config") || Options.Group))
            {
                foreach (var name in Fiber.Inject.Keys)
                    Fiber.CheckImpl(name);
                await Fiber.UpdateAsync(Options.RawConfig, true);
            }

            finish?.Invoke();
        }
    }

    /// <summary>
    /// Refreshes async.
    /// </summary>
    public Task RefreshAsync() =>
        Context.RunAsync(async _ =>
        {
            if (Fiber is null && !Disabled)
                await InitAsync();
        });

    /// <summary>
    /// Apply partial options, committing compatible snapshots or following the ordinary lifecycle.
    /// </summary>
    public Task UpdateAsync(EntryOptions options, bool create = false, bool force = false) =>
        Context.RunAsync(_ => UpdateCoreAsync(options, create, force));

    private async Task UpdateCoreAsync(EntryOptions options, bool create, bool force)
    {
        var previous = new EntryOptions(Options);
        if (create)
            Options = options;
        else
        {
            foreach (var pair in options)
            {
                if (pair.Value is null or Undefined)
                    Options.Remove(pair.Key);
                else
                    Options[pair.Key] = pair.Value;
            }
        }

        if (Subgroup?.Tree == Parent.Tree && Options.Config is IEnumerable<object?>)
            Options.Config = Data.Entries(Options.Config);
        if (Disabled)
        {
            if (Fiber is not null)
            {
                Removing = true;
                var previousFiber = Fiber;
                await previousFiber.DisposeAsync();
                // Self-disposal removes the registration before its effects have finished.
                // Keep the owner and its diagnostics if a resource did not retire.
                await WaitForRetirementAsync(previousFiber);
                if (previousFiber.CleanupErrors.Count != 0)
                    return;
                Fiber = null;
                Removing = false;
            }

            return;
        }

        if (Fiber?.Uid is not null)
        {
            var changes = previous
                .Keys.Concat(Options.Keys)
                .Distinct(StringComparer.Ordinal)
                .Where(key => !(key == "config"
                    ? ConfigDescriptor.StrictEquals(
                        previous.GetValueOrDefault(key, Undefined.Value),
                        Options.GetValueOrDefault(key, Undefined.Value))
                    : Data.DeepEquals(
                        previous.GetValueOrDefault(key, Undefined.Value),
                        Options.GetValueOrDefault(key, Undefined.Value))))
                .ToArray();
            var volatileOnly = changes.Length == 1 && changes[0] == "config" && Fiber.State == FiberState.Active &&
                ReferenceEquals(Context.ScopeParent, Parent.Context) &&
                Fiber.ConfigDescription?.IsVolatileOnly(previous.RawConfig, Options.RawConfig) == true;
            var pending = volatileOnly && CommitVolatile() ? Array.Empty<string>() : changes;
            if (pending.Length == 0 && !force)
                return;
            Context.Events.EmitWith(Context, "loader/partial-dispose", this, previous, true);
            await PatchContextAsync(pending);
        }
        else
            await InitAsync();
    }

    private bool CommitVolatile()
    {
        var fiber = Fiber!;
        // Raw input belongs to the next activation even when this live validation fails.
        fiber.RetainRawConfiguration(Options.RawConfig);
        if (!fiber.HasConfigReferences)
            return true;
        ConfigurationUpdate? candidate;
        try
        {
            if (!fiber.TryPrepareConfigurationUpdate(Options.RawConfig, out candidate))
                return false;
        }
        catch (Exception error)
        {
            Context.Logger.Warn($"volatile config update failed for {Options.Id}");
            Context.Logger.Warn(error);
            return true;
        }

        if (!candidate!.Commit())
            return false;
        if (candidate.ChangedKeyPaths.Count == 0)
            return true;
        var receiver = fiber.Context.Extend();
        receiver.Filter = owner => ReferenceEquals(owner.Fiber, fiber);
        // Every field is already published. Observer failures cannot roll back a
        // subset of the snapshots or change this into an ordinary lifecycle update.
        try
        {
            fiber.Context.Events.EmitWith(receiver, "loader/volatile-update", candidate.ChangedKeyPaths);
        }
        catch (Exception error)
        {
            Context.Logger.Warn(error);
        }

        return true;
    }

    /// <summary>
    /// Performs the init async operation.
    /// </summary>
    public async Task InitAsync()
    {
        if (Fiber is { Uid: null } previous)
        {
            await WaitForRetirementAsync(previous);
            if (previous.CleanupErrors.Count > 0)
            {
                LastError = new AggregateException($"Resources for entry {Id} did not retire.", previous.CleanupErrors);
                throw LastError;
            }
        }

        try
        {
            await (Initializing ??= InitializeAsync());
        }
        finally
        {
            Initializing = null;
        }

        if (Fiber is not null)
            _ = NotifySettledAsync(Fiber);
    }

    private static async Task WaitForRetirementAsync(Fiber fiber)
    {
        try
        {
            await fiber.WaitAsync();
        }
        catch (Exception error) when (fiber.State == FiberState.Disposed && ReferenceEquals(error, fiber.Error))
        {
            // An earlier activation failure does not prevent clean teardown.
        }
    }

    private async Task NotifySettledAsync(Fiber fiber)
    {
        try
        {
            await fiber.WaitAsync();
        }
        catch (Exception error)
        {
            LastError = error;
        }

        try
        {
            await Loader.Context.RunAsync(_ =>
            {
                if (!Loader.HasTasks)
                    Loader.Context.Reflect.Notify("loader");
                return Task.CompletedTask;
            });
        }
        catch (ObjectDisposedException)
        {
            /* Root shutdown owns the final notification boundary. */
        }
    }

    private async Task InitializeAsync()
    {
        ResolvedModule module;
        try
        {
            module = await Loader.ResolveAsync(Options.Name, Parent.Tree.BaseUri);
        }
        catch (Exception error)
        {
            LastError = error;
            Loader.Report(error);
            return;
        }

        var plugin = module.Plugin;
        // Upstream awaits the scope patch before registering the Fiber, even on a cached import.
        // Keep that turn on the owner context so a sibling withdrawal can publish its change first.
        await PatchContextAsync([])
            .ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.ContinueOnCapturedContext);
        LastError = null;
        Removing = false;
        IsTreeCarrier = plugin is ITreeCarrierPlugin;
        if (ReferenceEquals(plugin, Loader.Builtins["group"]))
            Options.Config = Data.Entries(Options.Config);
        Module = module;
        Fiber = Context.Plugin(plugin, Options.RawConfig);
        // A resolved import still crosses the JavaScript import/activation checkpoint.
        // Do not await the entire apply: a plugin may intentionally remain Loading.
        await Task.Yield();
    }
}

/// <summary>
/// Represents the loader component.
/// </summary>
public sealed class Loader : EntryTree
{
    private readonly IModuleResolver resolver;
    private readonly Dictionary<IPlugin, ResolvedModule> builtinModules = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, string), object> realms = [];
    private readonly Dictionary<Fiber, Entry> roots = [];

    /// <summary>
    /// Gets the expression evaluator value.
    /// </summary>
    public IExpressionEvaluator? ExpressionEvaluator
    {
        get;
    }

    /// <summary>
    /// Gets the diagnostic value.
    /// </summary>
    public Action<Exception>? Diagnostic
    {
        get;
    }

    /// <summary>
    /// Gets the builtins value.
    /// </summary>
    public Dictionary<string, IPlugin> Builtins
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="Loader"/> type.
    /// </summary>
    public Loader(
        Context context,
        IModuleResolver resolver,
        Uri? baseUri = null,
        IExpressionEvaluator? expressionEvaluator = null,
        Action<Exception>? diagnostic = null) : base(
        context,
        baseUri ?? new Uri(Path.GetFullPath(Environment.CurrentDirectory) + Path.DirectorySeparatorChar))
    {
        Loader = this;
        this.resolver = resolver;
        ExpressionEvaluator = expressionEvaluator;
        Diagnostic = diagnostic;
        Builtins["group"] = new TreeCarrierPlugin(
            new Plugin<object?>
            {
                Name = "group",
                ApplyAsync = async (ctx, raw) =>
                {
                    var row = roots[ctx.Fiber];
                    var group = new EntryGroup(ctx, row.Parent.Tree, row);
                    row.Subgroup = group;
                    ctx.Effect(() => new Cleanup(group.StopAsync));
                    ctx.On("internal/update", (_, args) => group.UpdateAsync(Data.Entries(args[0])));
                    await group.UpdateAsync(Data.Entries(raw));
                }
            });
        Builtins["include"] = new TreeCarrierPlugin(
            new Plugin<object?>
            {
                Name = "include",
                ApplyAsync = async (ctx, raw) =>
                {
                    var row = roots[ctx.Fiber];
                    var config = IncludeOptions.From(raw);
                    var include = new Include(ctx, this, config, row.Parent.Tree.BaseUri, row);
                    row.Subtree = include;
                    row.Subgroup = include.Root;
                    ctx.Effect(() => new Cleanup(include.StopAsync));
                    ctx.On(
                        "internal/update",
                        (e, args) =>
                        {
                            var updated = IncludeOptions.From(args[0]);
                            if (updated.Path != include.Options.Path)
                                return e.Next();
                            return include.UpdateOptionsAsync(updated);
                        });
                    await include.StartAsync();
                }
            });
        context.Provide(
            "loader",
            this,
            caller => !caller
                .Intercepts("loader")
                .OfType<IReadOnlyDictionary<string, object?>>()
                .Any(config => config.GetValueOrDefault("await") is true) || !HasTasks);
        context.On(
            "loader/partial-dispose",
            (_, args) =>
            {
                var previous = (EntryOptions)args[1]!;
                if (previous.GetValueOrDefault("isolate") is IDictionary<string, object?> isolates)
                    foreach (var (name, value) in isolates)
                        if (value is string label && realms.ContainsKey((name, label)) &&
                            !Entries()
                                .Concat(roots.Values)
                                .Any(entry => !entry.IsRemoving &&
                                    entry.Options.GetValueOrDefault("isolate") is IDictionary<string, object?> labels &&
                                    Equals(labels.GetValueOrDefault(name), label)))
                            realms.Remove((name, label));
                return null;
            },
            new EventOptions
            {
                Global = true
            });
        context.On(
            "internal/plugin",
            (_, args) =>
            {
                if (args[0] is not Fiber fiber ||
                    !fiber.Parent.Metadata.TryGetValue(Entry.MetadataKey, out var value) || value is not Entry entry)
                    return null;
                if (fiber.Uid is null)
                {
                    bool selfDisposal = entry.Module is { } module &&
                        context.Registry.Get(module.Plugin)?.Fibers.Contains(fiber) == true;
                    if (ReferenceEquals(entry.Fiber, fiber))
                        entry.Module = null;
                    if (roots.Remove(fiber) && selfDisposal && !entry.IsRemoving && !entry.Disabled &&
                        entry.Parent.Context.Fiber.State != FiberState.Unloading &&
                        entry.Parent.Tree.Store.GetValueOrDefault(entry.Options.Id) == entry &&
                        entry.Parent.Tree.Context.Fiber.State is not (FiberState.Unloading or FiberState.Disposed))
                    {
                        var legacy = new EntryOptions(entry.Options);
                        entry.Options.Disabled = true;
                        entry.Parent.Tree.Commit(new(legacy.Id, entry.Parent, entry.Options, legacy));
                    }

                    return null;
                }

                if (roots.TryGetValue(fiber.Parent.Fiber, out var parentEntry) && ReferenceEquals(parentEntry, entry))
                    return null;
                roots[fiber] = entry;
                if (entry.Options.GetValueOrDefault("inject") is IEnumerable<object?> list)
                    foreach (var name in list.Cast<string>())
                        fiber.Inject[name] = null;
                else if (entry.Options.GetValueOrDefault("inject") is IDictionary<string, object?> map)
                    foreach (var pair in map)
                        fiber.Inject[pair.Key] = pair.Value;
                return null;
            },
            new EventOptions
            {
                Global = true
            });
        context.On(
            "internal/config",
            (e, args) =>
            {
                var config = e.Next();
                return args[0] is Fiber fiber && roots.TryGetValue(fiber, out var entry) && !entry.IsTreeCarrier
                    ? Data.Interpolate(config, fiber.Context, ExpressionEvaluator)
                    : config;
            },
            new EventOptions
            {
                Global = true
            });
        context.On(
            "internal/commit",
            (_, args) =>
            {
                if (args[0] is Fiber fiber && roots.TryGetValue(fiber, out var entry))
                {
                    var legacy = new EntryOptions(entry.Options);
                    entry.Options.Config = fiber.SimplifyRawConfiguration(args[1]);
                    entry.Parent.Tree.Commit(new(legacy.Id, entry.Parent, entry.Options, legacy));
                }

                return null;
            },
            new EventOptions
            {
                Global = true,
                Prepend = true
            });
    }

    /// <summary>
    /// Gets the has tasks value.
    /// </summary>
    public bool HasTasks =>
        Entries()
            .Any(entry => entry.Initializing is not null ||
                entry.Fiber?.State is FiberState.Loading or FiberState.Unloading);

    /// <summary>Replace a prepared module only after its owned cleanup completes without failure.</summary>
    /// <remarks>Original exceptions carry PluginReplacementFailure details. The caller owns admission,
    /// business-quiescence verification and failure closure; disposal cannot stop untracked plugin work.</remarks>
    public Task ReplacePluginAsync(IPlugin previous, IPlugin replacement) => Context.RunAsync(async _ =>
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(replacement);
        var modules = Entries()
            .Select(entry => entry.Module)
            .OfType<ResolvedModule>()
            .Where(module => ReferenceEquals(module.Plugin.Identity, previous.Identity))
            .Distinct()
            .ToArray();
        if (modules.Length == 0)
            modules = [new(previous)];
        await ReplacePluginsAsync(
            modules
                .Select(module =>
                    new ModuleReplacement(module, new(replacement, module.Filename)))
                .ToArray());
    });

    /// <summary>Switch a prepared module group together, restoring all previous plugins if candidate activation fails.</summary>
    /// <remarks>Reuses each Fiber's parent and raw configuration. Cleanup and reactivation are cooperative;
    /// external plugin effects are not a product-wide transaction.</remarks>
    public Task ReplacePluginsAsync(IReadOnlyList<ModuleReplacement> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        var pairs = replacements.ToArray();
        foreach (var pair in pairs)
        {
            ArgumentNullException.ThrowIfNull(pair);
            ArgumentNullException.ThrowIfNull(pair.Previous);
            ArgumentNullException.ThrowIfNull(pair.Replacement);
        }

        var imports = new Dictionary<ResolvedModule, ResolvedModule>();
        foreach (var pair in pairs)
        {
            if (imports.TryGetValue(pair.Previous, out var existing) && !ReferenceEquals(existing, pair.Replacement))
                throw new ArgumentException(
                    "One loaded import cannot have conflicting successors.",
                    nameof(replacements));
            imports[pair.Previous] = pair.Replacement;
        }

        return Context.RunAsync(async _ =>
        {
            var rows = pairs
                .GroupBy(pair => pair.Previous.Plugin.Identity, ReferenceEqualityComparer.Instance)
                .SelectMany(group =>
                    (Context.Registry.Get(group.First().Previous.Plugin)?.Fibers.ToArray() ?? []).Select(f =>
                    {
                        var entry = roots.GetValueOrDefault(f);
                        ResolvedModule replacement;
                        if (entry is not null)
                        {
                            if (entry.Module is not { } module || !imports.TryGetValue(module, out replacement!))
                                throw new InvalidOperationException(
                                    "No replacement was supplied for a loaded Loader import.");
                        }
                        else
                        {
                            var candidates = group
                                .Select(pair => pair.Replacement.Plugin.Identity)
                                .Distinct(ReferenceEqualityComparer.Instance)
                                .ToArray();
                            if (candidates.Length != 1)
                                throw new InvalidOperationException(
                                    "HMR replacement is ambiguous for a plugin instance without a Loader entry.");
                            replacement = group.First().Replacement;
                        }

                        return (Fiber: f, Entry: entry, Parent: f.Parent,
                            Raw: entry is not null ? entry.Options.RawConfig : f.RawConfig,
                            Previous: entry?.Module?.Plugin ?? group.First().Previous.Plugin,
                            Replacement: replacement.Plugin,
                            PreviousModule: entry?.Module, ReplacementModule: replacement);
                    }))
                .ToArray();
            foreach (var row in rows)
                if (row.Entry is not null)
                    row.Entry.Removing = true;
            try
            {
                var retirementErrors = await StopReplacementFibersAsync(rows.Select(row => row.Fiber));
                var previousPlugins = pairs.Select(pair => pair.Previous.Plugin);
                CheckRetiredPlugins(previousPlugins, retirementErrors);
                if (retirementErrors.Count != 0)
                {
                    var primary = retirementErrors[0];
                    new PluginReplacementFailure(
                        PluginReplacementPhase.Retirement,
                        PluginRecoveryState.NotAttempted,
                        retirementErrors,
                        []).Attach(primary);
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primary).Throw();
                }

                var candidates = rows
                    .Select(row => row.Replacement)
                    .DistinctBy(plugin => plugin.Identity, ReferenceEqualityComparer.Instance)
                    .ToArray();
                // An independently registered candidate can predate this replacement.
                var existing = candidates.SelectMany(plugin => Context.Registry.Get(plugin)?.Fibers ?? []).ToHashSet();
                var activated = new List<(Fiber Fiber, Entry? Entry)>();
                try
                {
                    foreach (var row in rows)
                    {
                        if (row.Parent.Fiber.Uid is null)
                            continue;
                        if (row.Entry is not null)
                            row.Entry.Module = row.ReplacementModule;
                        var fiber = row.Parent.Plugin(row.Replacement, row.Raw);
                        activated.Add((fiber, row.Entry));
                        if (row.Entry is not null)
                            row.Entry.Fiber = fiber;
                    }

                    await Task.WhenAll(activated.Select(row => row.Fiber.WaitAsync()));
                }
                catch (Exception primary)
                {
                    var cleanupErrors = await StopReplacementFibersAsync(activated.Select(row => row.Fiber));
                    CheckRetiredPlugins(candidates.Concat(previousPlugins), cleanupErrors, existing);
                    var recoveryErrors = new List<Exception>();
                    var recovery = PluginRecoveryState.NotAttempted;
                    // A candidate with unconfirmed cleanup must not overlap a newly restored V1.
                    if (cleanupErrors.Count == 0)
                    {
                        var restored = new List<Fiber>();
                        foreach (var row in rows)
                        {
                            if (row.Parent.Fiber.Uid is null)
                            {
                                if (!rows.Any(candidate => ReferenceEquals(candidate.Fiber, row.Parent.Fiber)))
                                {
                                    var error = new InvalidOperationException(
                                        "The original plugin owner is no longer live.");
                                    recoveryErrors.Add(error);
                                    ReportReplacementFailure(error);
                                }

                                continue;
                            }

                            try
                            {
                                if (row.Entry is not null)
                                    row.Entry.Module = row.PreviousModule;
                                var fiber = row.Parent.Plugin(row.Previous, row.Raw);
                                restored.Add(fiber);
                                if (row.Entry is not null)
                                    row.Entry.Fiber = fiber;
                            }
                            catch (Exception error)
                            {
                                recoveryErrors.Add(error);
                                ReportReplacementFailure(error);
                            }
                        }

                        foreach (var fiber in restored)
                        {
                            try
                            {
                                await fiber.WaitAsync();
                                if (fiber.State != FiberState.Active)
                                    throw new InvalidOperationException($"Recovery left a fiber {fiber.State}.");
                                if (fiber.CleanupErrors.Count != 0)
                                {
                                    recoveryErrors.AddRange(fiber.CleanupErrors);
                                    foreach (var error in fiber.CleanupErrors)
                                        ReportReplacementFailure(error);
                                }
                            }
                            catch (Exception error)
                            {
                                recoveryErrors.Add(error);
                                ReportReplacementFailure(error);
                            }
                        }

                        recovery = recoveryErrors.Count == 0
                            ? PluginRecoveryState.Succeeded
                            : PluginRecoveryState.Failed;
                        if (recovery == PluginRecoveryState.Failed)
                            cleanupErrors.AddRange(await StopReplacementFibersAsync(restored));
                    }

                    new PluginReplacementFailure(
                        PluginReplacementPhase.Activation,
                        recovery,
                        cleanupErrors,
                        recoveryErrors).Attach(primary);
                    throw;
                }
            }
            finally
            {
                foreach (var row in rows)
                    if (row.Entry is not null)
                        row.Entry.Removing = false;
            }
        });
    }

    private void CheckRetiredPlugins(
        IEnumerable<IPlugin> plugins,
        List<Exception> failures,
        IReadOnlySet<Fiber>? existing = null)
    {
        foreach (var plugin in plugins.DistinctBy(plugin => plugin.Identity, ReferenceEqualityComparer.Instance))
        {
            var remaining = Context
                .Registry.Get(plugin)
                ?.Fibers.FirstOrDefault(fiber => existing?.Contains(fiber) != true);
            if (remaining is null)
                continue;
            var error = new InvalidOperationException(
                $"Plugin {plugin.Name ?? "(unnamed)"} is still registered as fiber {remaining.Uid} after retirement.");
            failures.Add(error);
            ReportReplacementFailure(error);
        }
    }

    private async Task<List<Exception>> StopReplacementFibersAsync(IEnumerable<Fiber> fibers)
    {
        var failures = new List<Exception>();
        foreach (var fiber in fibers)
        {
            Exception? disposalError = null;
            try
            {
                await fiber.DisposeAsync();
            }
            catch (Exception error)
            {
                disposalError = error;
                ReportReplacementFailure(error);
            }

            // As in fixed HMR, requesting disposal and joining lifecycle settlement are separate.
            // A repeated public disposer may return before an earlier caller's cleanup finishes.
            try
            {
                await fiber.WaitAsync();
            }
            catch (Exception error) when (fiber.State == FiberState.Disposed && ReferenceEquals(error, fiber.Error))
            {
                // Wait rethrows retained startup errors after settlement. Candidate retirement
                // follows upstream's allSettled path; these are not new cleanup failures.
            }
            catch (Exception error)
            {
                failures.Add(error);
                ReportReplacementFailure(error);
            }

            failures.AddRange(fiber.CleanupErrors);
            if (disposalError is not null && !failures.Contains(disposalError, ReferenceEqualityComparer.Instance))
                failures.Add(disposalError);
        }

        return failures;
    }

    private void ReportReplacementFailure(Exception error)
    {
        try
        {
            Report(error);
        }
        catch
        {
            /* Diagnostic observers cannot replace an activation error or interrupt recovery. */
        }
    }

    internal object NamedRealm(string name, string label)
    {
        if (!realms.TryGetValue((name, label), out var realm))
            realms[(name, label)] = realm = new object();
        return realm;
    }

    internal void Report(Exception error)
    {
        Diagnostic?.Invoke(error);
    }

    internal ValueTask<ResolvedModule> ResolveAsync(string name, Uri baseUri)
    {
        if (!name.StartsWith("cordis:", StringComparison.Ordinal))
            return resolver.ResolveAsync(name, baseUri);
        var plugin = Builtins.GetValueOrDefault(name[7..]) ??
            throw new FileNotFoundException($"Unknown builtin {name}.");
        if (!builtinModules.TryGetValue(plugin, out var module))
            builtinModules[plugin] = module = new(plugin);
        return ValueTask.FromResult(module);
    }

    /// <summary>
    /// Locates the requested value.
    /// </summary>
    public string? Locate(Fiber fiber)
    {
        while (true)
        {
            if (roots.TryGetValue(fiber, out var entry))
                return entry.Id;
            if (fiber.Parent.Fiber == fiber)
                return null;
            fiber = fiber.Parent.Fiber;
        }
    }

    private sealed class Cleanup(Func<Task> cleanup) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(cleanup());
    }
}

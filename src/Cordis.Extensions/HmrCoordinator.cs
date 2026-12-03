using System.Diagnostics;
using Cordis.Composition;

namespace Cordis.Extensions;

/// <summary>Serializes mutations and file reloads. The host decides how code is replaced or restarted.</summary>
public sealed class HmrCoordinator : IAsyncDisposable
{
    private readonly Func<string, FileSystemWatcher> createWatcher;
    private readonly Func<string, FileAttributes> readAttributes;

    /// <summary>
    /// Initializes a new instance of the <see cref="HmrCoordinator"/> type.
    /// </summary>
    public HmrCoordinator(
        Func<string, FileSystemWatcher>? watcherFactory = null,
        Func<string, FileAttributes>? readAttributes = null)
    {
        createWatcher = watcherFactory ?? (directory => new FileSystemWatcher(directory));
        this.readAttributes = readAttributes ?? File.GetAttributes;
    }

    private readonly object _gate = new();
    private readonly AsyncLocal<bool> _executing = new();

    internal Func<ProfileApplyRequest, Task<IProfileApplyLease>>? PrepareApplyAsync
    {
        get;
        set;
    }

    internal bool IsExecuting => _executing.Value;
    private Task _tail = Task.CompletedTask;
    private volatile bool _closing;
    // Kept usable for pending readiness callbacks and repeated disposal after cancellation.
#pragma warning disable CA2213
    private readonly CancellationTokenSource _stopReadiness = new();
#pragma warning restore CA2213
    private readonly Dictionary<string, ConfigWatch> _watches = new(PathComparer);
    private static readonly ActivitySource WatchActivities = new("Cordis.Extensions.Hmr");

    private sealed record Module(Func<Task> Replace);

    private readonly Dictionary<string, Module> _modules = new(PathComparer);
    private readonly Dictionary<string, HashSet<string>> _dependencies = new(PathComparer);

    private sealed record LoaderBinding(Loader Loader, Func<string, Uri, ValueTask<string?>> Locate);

    private readonly List<LoaderBinding> _loaders = [];
    private readonly HashSet<string> _framework = new(PathComparer);
    private readonly List<FileSystemWatcher> _moduleWatchers = [];
    private readonly HashSet<string> _changed = new(PathComparer);
    private Timer? _dispatchTimer;

    /// <summary>
    /// Gets the debounce value.
    /// </summary>
    public TimeSpan Debounce
    {
        get;
        set;
    } = TimeSpan.FromMilliseconds(100);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Gets the error value.
    /// </summary>
    public event Action<Exception>? Error;

    /// <summary>
    /// Gets the warning value.
    /// </summary>
    public event Action<object?>? Warning;

    /// <summary>
    /// Gets the changed value.
    /// </summary>
    public event Action<string>? Changed;

    /// <summary>
    /// Gets the reloaded value.
    /// </summary>
    public event Action<string>? Reloaded;

    /// <summary>
    /// Gets the restart host value.
    /// </summary>
    public Func<Task>? RestartHost
    {
        get;
        set;
    }

    /// <summary>
    /// Gets the application ready value.
    /// </summary>
    public Task<bool> ApplicationReady
    {
        get;
        set;
    } = Task.FromResult(true);

    /// <summary>
    /// Runs exclusive async.
    /// </summary>
    public Task RunExclusiveAsync(Func<Task> operation) => EnqueueAsync(operation, skipIfClosing: false);

    private Task EnqueueAsync(Func<Task> operation, bool skipIfClosing)
    {
        if (_executing.Value)
            return Task.FromException(new InvalidOperationException("HMR transactions cannot be nested"));
        lock (_gate)
        {
            var predecessor = _tail;
            var task = Run();
            _tail = IgnoreFailure(task);
            return task;

            async Task Run()
            {
                // Always enqueue: no user code executes under the gate.
                await Task.Yield();
                await predecessor.ConfigureAwait(false);
                if (_closing)
                {
                    if (skipIfClosing)
                        return;
                    throw new ObjectDisposedException(nameof(HmrCoordinator));
                }

                _executing.Value = true;
                try
                {
                    await operation().ConfigureAwait(false);
                }
                finally
                {
                    _executing.Value = false;
                }
            }
        }
    }

    private static async Task IgnoreFailure(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
        }
    }

    /// <summary>
    /// Watches config.
    /// </summary>
    /// <remarks>
    /// Registration propagates path and watcher activation failures. Matching change and deletion
    /// events queue a refresh without reading the changed file's metadata. Alias resolution failures
    /// are reported through <see cref="Warning"/> and <see cref="Error"/>; later events can recover.
    /// An existing target parent is watched without its subdirectories; missing ancestors require
    /// recursive observation. A native buffer overflow reports the original error and queues a
    /// refresh because individual change notifications may have been lost.
    /// Disposing the watch stops new refreshes. Outside a coordinator transaction, disposal also
    /// waits for any refresh already in progress.
    /// </remarks>
    public IAsyncDisposable WatchConfig(string filename, Func<Task> refresh, bool refreshExisting = true) =>
        RegisterWatch(ResolvePath(filename, readAttributes), refresh, refreshExisting, null);

    internal IAsyncDisposable WatchCompletion(string sourceRoot, string filename, Func<Task> refresh) =>
        RegisterWatch(Path.GetFullPath(filename), refresh, true, Path.GetFullPath(sourceRoot));

    // Explicit refresh repairs native watches even when an OS drops an event without reporting overflow.
    internal void RearmCompletionWatches()
    {
        ConfigWatch[] watches;
        lock (_gate)
            watches = [.. _watches.Values];
        foreach (var watch in watches)
            watch.BindCompletion(rearm: true);
    }

    private IAsyncDisposable RegisterWatch(string path, Func<Task> refresh, bool refreshExisting, string? sourceRoot)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            if (_watches.ContainsKey(path))
                throw new InvalidOperationException($"config path already registered: {path}");
            var watch = new ConfigWatch(this, path, refresh, sourceRoot);
            _watches.Add(path, watch);
            try
            {
                watch.Start(refreshExisting);
            }
            catch
            {
                _watches.Remove(path);
                watch.Close();
                throw;
            }

            return watch;
        }
    }

    /// <summary>
    /// Performs the register module operation.
    /// </summary>
    public void RegisterModule(string filename, Func<Task> replace, IEnumerable<string>? dependencies = null)
    {
        var path = CanonicalPath(filename);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            _modules[path] = new(replace);
            if (dependencies is not null || !_dependencies.ContainsKey(path))
                RegisterDependencies(path, dependencies ?? []);
        }
    }

    /// <summary>Declare direct native dependencies, including nodes that do not export a plugin. Cycles are supported.</summary>
    public void RegisterDependencies(string filename, IEnumerable<string> dependencies)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            _dependencies[CanonicalPath(filename)] = new(dependencies.Select(CanonicalPath), PathComparer);
        }
    }

    /// <summary>Returns the explicitly declared direct dependencies; unknown modules have none.</summary>
    public IReadOnlyList<string> GetLinked(string filename)
    {
        lock (_gate)
            return _dependencies.TryGetValue(CanonicalPath(filename), out var linked) ? linked.ToArray() : [];
    }

    /// <summary>
    /// Performs the register framework operation.
    /// </summary>
    public void RegisterFramework(string filename)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            _framework.Add(CanonicalPath(filename));
        }
    }

    /// <summary>
    /// Check Loader imports during reload, preferring each loaded module's source filename.
    /// The host supplies a non-loading fallback locator; null denotes an uncached/non-plugin module.
    /// Paths use the same explicit
    /// native graph as RegisterModule. Resolution errors warn without disturbing running fibers.
    /// </summary>
    public IDisposable TrackLoader(Loader loader, Func<string, Uri, ValueTask<string?>> locateModule)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(locateModule);
        var binding = new LoaderBinding(loader, locateModule);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            _loaders.Add(binding);
        }

        return new Registration(() =>
        {
            lock (_gate)
                _loaders.Remove(binding);
        });
    }

    private sealed class Registration(Action remove) : IDisposable
    {
        private Action? remove = remove;
        public void Dispose() => Interlocked.Exchange(ref remove, null)?.Invoke();
    }

    private async Task CheckEntriesAsync()
    {
        LoaderBinding[] bindings;
        lock (_gate)
            bindings = [.. _loaders];
        foreach (var binding in bindings)
        {
            (string Name, Uri Base, ResolvedModule? Module)[] entries = [];
            await binding.Loader.Context.RunAsync(_ =>
            {
                entries = binding
                    .Loader.Entries()
                    .Select(entry => (entry.Options.Name, entry.Parent.Tree.BaseUri, entry.Module))
                    .Distinct()
                    .ToArray();
                return Task.CompletedTask;
            });
            foreach (var (name, basis, module) in entries)
            {
                if (module?.Filename is null && name.StartsWith("cordis:", StringComparison.Ordinal))
                    continue;
                try
                {
                    var path = module?.Filename ?? await binding.Locate(name, basis).ConfigureAwait(false);
                    if (path is null)
                        continue;
                    _ = CanonicalPath(path);
                }
                catch (Exception error)
                {
                    HmrDiagnostics.Report(Warn, error);
                }
            }
        }
    }

    private HashSet<string> DependencyClosure(string filename)
    {
        var result = new HashSet<string>(PathComparer);
        var pending = new Stack<string>();
        pending.Push(filename);
        while (pending.TryPop(out var path))
        {
            if (_framework.Contains(path) || !result.Add(path))
                continue;
            if (_dependencies.TryGetValue(path, out var linked))
                foreach (var child in linked)
                    pending.Push(child);
        }

        return result;
    }

    /// <summary>
    /// Watches modules.
    /// </summary>
    public IDisposable WatchModules(string directory)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            var watcher = createWatcher(CanonicalPath(directory));
            try
            {
                ObjectDisposedException.ThrowIf(_closing, this);
                watcher.IncludeSubdirectories = true;
                watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName;
                watcher.Changed += (_, e) => Stash(e.FullPath);
                watcher.Created += (_, e) => Stash(e.FullPath);
                watcher.Deleted += (_, e) => Stash(e.FullPath);
                watcher.Renamed += (_, e) =>
                {
                    Stash(e.OldFullPath);
                    Stash(e.FullPath);
                };
                watcher.Error += (_, e) => Report(e.GetException());
                ActivateWatcher(watcher);
                _moduleWatchers.Add(watcher);
                return watcher;
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }
    }

    private void ActivateWatcher(FileSystemWatcher watcher)
    {
        // EnableRaisingEvents is non-virtual and a missing root does not fail uniformly on
        // every OS. Validate the named root after construction, before publishing an active
        // watch, so initialization errors retain the same ownership/cleanup contract.
        if ((readAttributes(watcher.Path) & FileAttributes.Directory) == 0)
            throw new IOException($"Watch root is not a directory: {watcher.Path}");
        watcher.EnableRaisingEvents = true;
    }

    private void Stash(string path)
    {
        lock (_gate)
        {
            if (_closing)
                return;
            _changed.Add(path);
            _dispatchTimer ??= new Timer(_ =>
            {
                string[] files;
                lock (_gate)
                {
                    files = [.. _changed];
                    _changed.Clear();
                }

                Observe(NotifyChangedAsync(files));
            });
            _dispatchTimer.Change(Debounce, System.Threading.Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Performs the notify changed async operation.
    /// </summary>
    public Task NotifyChangedAsync(string filename) => NotifyChangedAsync([filename]);

    /// <summary>
    /// Performs the notify changed async operation.
    /// </summary>
    public Task NotifyChangedAsync(IEnumerable<string> filenames) =>
        RunExclusiveAsync(async () =>
        {
            if (!await ReadyAsync().ConfigureAwait(false))
                return;
            await CheckEntriesAsync().ConfigureAwait(false);
            var paths = new HashSet<string>(filenames.Select(CanonicalPath), PathComparer);
            bool frameworkChanged;
            (string Entry, Module Module, HashSet<string> Dependencies)[] modules;
            lock (_gate)
            {
                paths.ExceptWith(_watches.Keys);
                frameworkChanged = paths.Overlaps(_framework);
                modules = _modules.Select(pair => (pair.Key, pair.Value, DependencyClosure(pair.Key))).ToArray();
            }

            if (paths.Count == 0)
                return;
            await using var scope = await ProfileApplyScope.PrepareAsync(
                PrepareApplyAsync,
                new(frameworkChanged ? ProfileApplyKind.Restart : ProfileApplyKind.Modules, null, paths.ToArray()),
                Report);
            if (frameworkChanged)
            {
                if (RestartHost is null)
                    throw new InvalidOperationException("A framework change requires the host restart hook.");
                await RestartHost().ConfigureAwait(false);
                return;
            }

            List<string>? reloaded = scope is null ? null : [];
            try
            {
                foreach (var (entry, module, dependencies) in modules)
                {
                    if (_closing)
                        return;
                    if (!dependencies.Overlaps(paths))
                        continue;
                    await module.Replace().ConfigureAwait(false);
                    if (reloaded is null)
                        Reloaded?.Invoke(entry);
                    else
                        reloaded.Add(entry);
                }

                if (scope is not null)
                    await scope.CommittedAsync();
            }
            finally
            {
                // Successful replacements remain active even when a later module fails.
                if (reloaded is not null)
                    foreach (var entry in reloaded)
                    {
                        try
                        {
                            Reloaded?.Invoke(entry);
                        }
                        catch (Exception error)
                        {
                            Report(
                                new InvalidOperationException(
                                    $"Module '{entry}' reloaded, but its notification failed.",
                                    error));
                        }
                    }
            }

            try
            {
                foreach (var path in paths)
                    if (!modules.Any(module => module.Dependencies.Contains(path)))
                        Changed?.Invoke(path);
            }
            catch (Exception error) when (scope is not null)
            {
                Report(
                    new InvalidOperationException(
                        "The module batch committed, but change notification failed.",
                        error));
            }
        });

    internal static string CanonicalPath(string filename) => ResolvePath(filename, File.GetAttributes);

    private static string ResolvePath(string filename, Func<string, FileAttributes> read)
    {
        var full = Path.GetFullPath(filename);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        foreach (var part in full[root.Length..]
                     .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileAttributes attributes;
            try
            {
                attributes = read(current);
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }

            FileSystemInfo info = (attributes & FileAttributes.Directory) != 0
                ? new DirectoryInfo(current)
                : new FileInfo(current);
            if (info.LinkTarget is not null)
                current = info.ResolveLinkTarget(true)!.FullName;
        }

        return current;
    }

    private void Warn(object? value)
    {
        try
        {
            Warning?.Invoke(value);
        }
        catch
        {
            /* Diagnostic observers cannot poison the reload queue. */
        }
    }

    private void Report(Exception error)
    {
        HmrDiagnostics.Report(Warn, error);
        try
        {
            Error?.Invoke(error);
        }
        catch
        {
            /* Diagnostic observers cannot poison the reload queue. */
        }
    }

    private async void Observe(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Report(error);
        }
    }

    private async Task<bool> ReadyAsync()
    {
        try
        {
            return await ApplicationReady.WaitAsync(_stopReadiness.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stopReadiness.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Releases resources used by this instance.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        ConfigWatch[] watches;
        Task tail;
        lock (_gate)
        {
            _closing = true;
            watches = [.. _watches.Values];
            tail = _tail;
        }

        await _stopReadiness.CancelAsync();
        _dispatchTimer?.Dispose();
        foreach (var watcher in _moduleWatchers)
            watcher.Dispose();
        foreach (var watcher in watches)
            await watcher.DisposeAsync().ConfigureAwait(false);
        if (!_executing.Value)
            await tail.ConfigureAwait(false);
        _modules.Clear();
        _dependencies.Clear();
        _loaders.Clear();
        _framework.Clear();
        _moduleWatchers.Clear();
        _changed.Clear();
        RestartHost = null;
        Changed = null;
        Reloaded = null;
        Error = null;
        Warning = null;
    }

    private sealed class ConfigWatch(HmrCoordinator owner, string filename, Func<Task> refresh, string? sourceRoot)
        : IAsyncDisposable
    {
        private FileSystemWatcher? _watcher;
        private readonly List<FileSystemWatcher> _pathWatches = [];
        private bool _bindPath = true;
        private readonly object _sync = new();
        private Task _running = Task.CompletedTask;
        private bool _dirty;
        private bool _closed;
        private bool _processing;

        internal void Start(bool refreshExisting)
        {
            if (sourceRoot is not null)
            {
                var relative = Path.GetRelativePath(sourceRoot, filename);
                if (Path.IsPathRooted(relative) || relative == "." || relative == ".." ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new ArgumentException(
                        "The completion pointer must be inside the source root.",
                        nameof(filename));
                // Install the path watches before the initial reconciliation, even if current is absent.
                Signal();
                return;
            }

            var directory = Path.GetDirectoryName(filename) ?? Path.GetPathRoot(filename)!;
            while (true)
            {
                try
                {
                    if ((owner.readAttributes(directory) & FileAttributes.Directory) == 0)
                        throw new IOException($"Config watch parent is not a directory: {directory}");
                    break;
                }
                catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                {
                    var parent = Path.GetDirectoryName(directory);
                    if (parent is null)
                        throw;
                    directory = parent;
                }
            }

            var created = owner.createWatcher(directory);
            // Native watcher activation is synchronous, but a factory can reenter teardown.
            // Do not publish or enable a resource whose owner closed while it was being created.
            lock (_sync)
            {
                if (_closed || owner._closing)
                {
                    created.Dispose();
                    throw new ObjectDisposedException(nameof(HmrCoordinator));
                }

                _watcher = created;
            }

            _watcher.IncludeSubdirectories = !PathComparer.Equals(directory, Path.GetDirectoryName(filename));
            _watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite;
            _watcher.Changed += OnChange;
            _watcher.Created += OnChange;
            _watcher.Deleted += OnChange;
            _watcher.Renamed += (_, e) =>
            {
                Check(e.FullPath);
                Check(e.OldFullPath);
            };
            _watcher.Error += OnError;
            owner.ActivateWatcher(_watcher);
            if (refreshExisting && File.Exists(filename))
                Signal();
        }

        private void OnChange(object sender, FileSystemEventArgs e) => Check(e.FullPath);

        internal bool BindCompletion(bool rearm = false)
        {
            if (sourceRoot is null)
                return true;
            try
            {
                lock (_sync)
                {
                    if (_closed)
                        return false;
                    if (rearm || _bindPath)
                        BindCompletionPath();
                }
            }
            catch (Exception error)
            {
                // The profile must still recheck its selection and authorization.
                // An installed prefix can observe a repaired child; explicit refresh can rearm the root.
                owner.Report(error);
            }

            return true;
        }

        private void BindCompletionPath()
        {
            ClosePathWatches();
            _bindPath = false;
            var directory = sourceRoot!;
            var relative = Path.GetRelativePath(directory, filename);
            var parts = relative.Split(Path.DirectorySeparatorChar);
            for (var i = 0;i < parts.Length;i++)
            {
                var name = parts[i];
                try
                {
                    if ((owner.readAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException($"Completion watch directory is a link: {directory}");
                    // Windows can watch a subtree with one kernel handle; holding handles in obj
                    // prevents renaming its ancestors. On Unix, watch only the next component at
                    // each level instead of recursively enumerating the author's working tree.
                    if (OperatingSystem.IsWindows())
                    {
                        BindName(directory, relative, isFile: true, subtreeNames: parts);
                        break;
                    }

                    BindName(directory, name, isFile: i == parts.Length - 1);
                }
                catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                {
                    // The preceding watch is live before looking for its child.
                    break;
                }

                directory = Path.Combine(directory, name);
            }
        }

        private void BindName(string directory, string name, bool isFile, string[]? subtreeNames = null)
        {
            var watcher = owner.createWatcher(directory);
            try
            {
                ObjectDisposedException.ThrowIf(_closed || owner._closing, this);
                if (subtreeNames is null)
                    watcher.Filter = name;
                else
                    foreach (var component in subtreeNames.Distinct(PathComparer))
                        watcher.Filters.Add(component);
                watcher.IncludeSubdirectories = subtreeNames is not null;
                watcher.NotifyFilter = NotifyFilters.FileName;
                if (isFile)
                    watcher.NotifyFilter |= NotifyFilters.LastWrite;
                if (!isFile || subtreeNames is not null)
                    watcher.NotifyFilter |= NotifyFilters.DirectoryName;
                watcher.Created += Changed;
                watcher.Deleted += Changed;
                watcher.Renamed += (_, e) =>
                {
                    if (Relevant(e.OldName, topology: true) || Relevant(e.Name, topology: true))
                        Invalidate();
                };
                if (isFile)
                    watcher.Changed += Changed;
                watcher.Error += OnError;
                _pathWatches.Add(watcher);
                owner.ActivateWatcher(watcher);
            }
            catch
            {
                _pathWatches.Remove(watcher);
                watcher.Dispose();
                throw;
            }

            void Changed(object sender, FileSystemEventArgs e)
            {
                if (Relevant(e.Name, topology: e.ChangeType != WatcherChangeTypes.Changed))
                    Invalidate();
            }

            // FileSystemWatcher passes relative names. No stat or link resolution for unrelated events.
            bool Relevant(string? changed, bool topology) =>
                PathComparer.Equals(changed, name) || (subtreeNames is not null && topology && changed is not null &&
                    name.StartsWith(changed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

            void Invalidate()
            {
                lock (_sync)
                {
                    if (_closed || !_pathWatches.Contains(watcher))
                        return;
                    _bindPath |= !isFile;
                    Signal();
                }
            }
        }

        private void OnError(object sender, ErrorEventArgs e)
        {
            lock (_sync)
            {
                if (_closed)
                    return;
                if (sourceRoot is not null)
                {
                    if (!_pathWatches.Contains((FileSystemWatcher)sender))
                        return;
                    _bindPath = true;
                }
            }

            var error = e.GetException();
            owner.Report(error);
            if (sourceRoot is not null || error is InternalBufferOverflowException)
                Signal();
        }

        private void Check(string path)
        {
            lock (_sync)
                if (_closed)
                    return;
            try
            {
                // An unlink event must not depend on metadata for the file being removed.
                var full = Path.GetFullPath(path);
                if (Matches(full) || Matches(ResolvePath(full, owner.readAttributes)))
                    Signal();
            }
            catch (Exception error)
            {
                owner.Report(error);
            }
        }

        private bool Matches(string path) =>
            PathComparer.Equals(path, filename) || filename.StartsWith(
                path + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        private void Signal()
        {
            lock (_sync)
            {
                if (_closed)
                    return;
                _dirty = true;
                if (_processing)
                    return;
                _processing = true;
                // Explicitly remove the caller transaction from background watch work.
                using (ExecutionContext.SuppressFlow())
                    _running = Task.Run(Process);
            }
        }

        private async Task Process()
        {
            while (true)
            {
                lock (_sync)
                {
                    if (!_dirty)
                    {
                        _processing = false;
                        return;
                    }

                    _dirty = false;
                }

                try
                {
                    using var activity =
                        sourceRoot is null ? null : WatchActivities.StartActivity("complete.reconcile");
                    activity?.SetTag("file.path", filename);
                    await owner
                        .EnqueueAsync(
                            async () =>
                            {
                                activity?.AddEvent(new ActivityEvent("dequeued"));
                                if (!await owner.ReadyAsync().ConfigureAwait(false))
                                    return;
                                if (BindCompletion())
                                    await refresh().ConfigureAwait(false);
                            },
                            skipIfClosing: true)
                        .ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    owner.Warn(
                        sourceRoot is null
                            ? $"failed to refresh config: {filename}"
                            : $"failed to reconcile local output: {filename}");
                    owner.Report(error);
                }
            }
        }

        internal void Close()
        {
            lock (_sync)
            {
                _closed = true;
                _watcher?.Dispose();
                ClosePathWatches();
            }
        }

        private void ClosePathWatches()
        {
            foreach (var watcher in _pathWatches)
                watcher.Dispose();
            _pathWatches.Clear();
        }

        public async ValueTask DisposeAsync()
        {
            Close();
            lock (owner._gate)
                if (owner._watches.TryGetValue(filename, out var registered) && ReferenceEquals(registered, this))
                    owner._watches.Remove(filename);
            if (!owner._executing.Value)
                await _running.ConfigureAwait(false);
        }
    }
}

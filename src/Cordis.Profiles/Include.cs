using Cordis.Loading;
using Cordis;

namespace Cordis.Application;

/// <summary>
/// Represents the include options component.
/// </summary>
/// <param name="Path">The path value.</param>
/// <param name="Initial">The initial value.</param>
/// <param name="Patches">The patches value.</param>
/// <param name="EnableLogs">The enable logs value.</param>
public sealed record IncludeOptions(
    string Path,
    List<EntryOptions>? Initial = null,
    List<EntryOptions>? Patches = null,
    bool EnableLogs = false)
{
    /// <summary>Optional host-owned preparation of complete effective rows before import. File content remains unchanged.</summary>
    public Func<List<EntryOptions>, Uri, List<EntryOptions>>? PrepareEntries
    {
        get;
        init;
    }

    /// <summary>
    /// Performs the from operation.
    /// </summary>
    public static IncludeOptions From(object? raw)
    {
        if (raw is IncludeOptions options)
            return options;
        if (raw is not IDictionary<string, object?> map || map.GetValueOrDefault("path") is not string path)
            throw new FormatException("Include config requires a path.");
        return new(
            path,
            map.TryGetValue("initial", out var initial) && initial is not null ? Data.Entries(initial) : null,
            map.TryGetValue("patches", out var patches) && patches is not null ? Data.Entries(patches) : null,
            map.GetValueOrDefault("enableLogs") is true);
    }
}

/// <summary>File-backed tree with last-good parse caching and serialized durable writes.</summary>
public sealed class Include : EntryTree, IAsyncDisposable
{
    /// <summary>Install the file-backed include carrier on a Loader that manages profile files.</summary>
    public static void Register(Loader loader)
    {
        if (loader.Builtins.ContainsKey("include"))
            return;
        loader.Builtins["include"] = new TreeCarrierPlugin(
            new Plugin<object?>
            {
                Name = "include",
                ApplyAsync = async (ctx, raw) =>
                {
                    var row = loader.EntryFor(ctx.Fiber);
                    var config = IncludeOptions.From(raw);
                    var include = new Include(ctx, loader, config, row.Parent.Tree.BaseUri, row);
                    row.Subtree = include;
                    row.Subgroup = include.Root;
                    ctx.Effect(() => (IAsyncDisposable)include);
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
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(StopAsync());

    private sealed record Snapshot(string Text, List<EntryOptions> Rows);

    private sealed record Anonymous(string? Parent, EntryOptions Row);

    private sealed class StaleWriteException : Exception;

    private Snapshot? snapshot;
    private IncludeJournal journal = new();
    private Dictionary<string, Anonymous> anonymous = new(StringComparer.Ordinal);
    private bool dirtyRead;
    private bool dirtyWrite;
    private bool stopping;
    private Task? draining;
    private Task? applying;
    private bool pendingApply;
    private Exception? persistenceError;

    /// <summary>The current Include configuration, including changes to patch-owned entries.</summary>
    public IncludeOptions Options
    {
        get;
        private set;
    }

    /// <summary>Absolute path of the included file.</summary>
    public string Filename
    {
        get;
    }

    /// <summary>Injectable filesystem rename boundary for hosts and fault tests.</summary>
    public Func<string, string, Task> ReplaceFileAsync
    {
        get;
        set;
    } = (source, destination) =>
    {
        File.Move(source, destination, true);
        return Task.CompletedTask;
    };

    /// <summary>Constructs a file-backed subtree relative to the containing tree's base URI.</summary>
    public Include(Context context, Loader loader, IncludeOptions options, Uri baseUri, Entry? owner = null) : base(
        context,
        loader,
        new Uri(new Uri(baseUri, options.Path), "."),
        owner)
    {
        Options = options;
        Filename = new Uri(baseUri, options.Path).LocalPath;
        EnableLogs = options.EnableLogs;
        if (Path.GetExtension(Filename) is not (".yml" or ".yaml" or ".json"))
            throw new NotSupportedException($"Extension '{Path.GetExtension(Filename)}' is not supported.");
        EnsureInsertIds(options.Patches);
    }

    private bool Json => Path.GetExtension(Filename) == ".json";

    private void EnsureInsertIds(List<EntryOptions>? patches)
    {
        foreach (var patch in patches ?? [])
            if (patch.GetValueOrDefault("insert") is IEnumerable<object?> rows)
                EnsureIds(Data.Entries(rows));
    }

    private void EnsureIds(List<EntryOptions> rows)
    {
        foreach (var row in rows)
        {
            EnsureId(row);
            if (row.Group && row.Config is IEnumerable<object?>)
                EnsureIds(Data.Entries(row.Config));
        }
    }

    private void AssignFileIds(List<EntryOptions> rows)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var pending = new List<Anonymous>();
        Walk(rows, null);
        var previous = anonymous;
        anonymous = new(StringComparer.Ordinal);
        foreach (var entry in pending)
        {
            var id = previous.FirstOrDefault(pair =>
                    !used.Contains(pair.Key) && pair.Value.Parent == entry.Parent &&
                    ConfigSnapshots.Equal(pair.Value.Row, entry.Row, strict: false))
                .Key;
            if (id is null)
            {
                do
                {
                    id = Guid.NewGuid().ToString("N")[..8];
                } while (used.Contains(id) || Store.ContainsKey(id));
            }

            previous.Remove(id);
            used.Add(id);
            anonymous.Add(id, new(entry.Parent, (EntryOptions)Data.Clone(entry.Row)!));
            entry.Row.Id = id;
        }

        void Walk(List<EntryOptions> entries, string? parent)
        {
            foreach (var row in entries)
            {
                if (row.Id.Length == 0)
                    pending.Add(new(parent, row));
                else
                    used.Add(row.Id);
                if (row.Group && row.Config is IEnumerable<object?>)
                    Walk(Data.Entries(row.Config), row.Id.Length == 0 ? null : row.Id);
            }
        }
    }

    internal bool AcceptSource(string source)
    {
        if (snapshot?.Text == source)
            return false;
        object? raw;
        try
        {
            raw = ConfigurationFile.Parse(source, Json);
        }
        catch (Exception error)
        {
            throw new FormatException($"Failed to parse config file {Filename}.", error);
        }

        List<EntryOptions> rows;
        try
        {
            rows = Data.Entries(raw);
        }
        catch (FormatException error)
        {
            throw new FormatException($"Failed to validate config file {Filename}.", error);
        }

        AssignFileIds(rows);
        if (snapshot is { } previous)
            journal.Reconcile(
                previous.Rows,
                rows,
                Options.Patches,
                reason => Report($"Config conflict in {Filename}: {reason}"));
        snapshot = new(source, rows);
        return true;
    }

    private void Report(string message) => Loader.Report(new InvalidOperationException(message));

    private List<EntryOptions> EffectiveRows()
    {
        var rows = EntryPatches.Apply(snapshot!.Rows, Options.Patches, Report);
        journal.Apply(rows, null, Report);
        return Options.PrepareEntries?.Invoke(rows, BaseUri) ?? rows;
    }

    /// <summary>Read the file or create it from Initial if it is absent.</summary>
    public Task StartAsync() => Context.RunAsync(async _ =>
    {
        string text;
        try
        {
            text = await File.ReadAllTextAsync(Filename);
        }
        catch (FileNotFoundException) when (Options.Initial is not null)
        {
            var initial = Data.Entries(Data.Clone(Options.Initial));
            EnsureIds(initial);
            await WriteTextAsync(ConfigurationFile.Write(initial, Json), null);
            text = await File.ReadAllTextAsync(Filename);
        }

        AcceptSource(text);
        await ScheduleApplyAsync();
    });

    private Task ScheduleApplyAsync()
    {
        if (stopping || snapshot is null)
            return Task.CompletedTask;
        pendingApply = true;
        return applying ??= ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        await Task.Yield();
        try
        {
            while (pendingApply)
            {
                pendingApply = false;
                await Root.UpdateAsync(EffectiveRows());
            }
        }
        finally
        {
            applying = null;
        }
    }

    /// <summary>Re-read the file, merge pending runtime edits and wait for the mounted tree.</summary>
    public Task RefreshAsync() => Context.RunAsync(async _ =>
    {
        dirtyRead = true;
        StartDrain();
        await FlushAsync();
    });

    /// <summary>Apply a new set of overlays to the current file.</summary>
    public Task UpdateOptionsAsync(IncludeOptions options) => Context.RunAsync(async _ =>
    {
        if (Options.Path != options.Path)
            throw new InvalidOperationException("A changed include path requires a new Include instance.");
        Options = options;
        EnsureInsertIds(options.Patches);
        await ScheduleApplyAsync();
    });

    /// <summary>Capture a mutation from the Loader before subsequent reconciliation can replace its rows.</summary>
    public override void Commit(EntryChange change)
    {
        Context.Emit("loader/config-update");
        var parent = ReferenceEquals(change.Group, Root) ? null : change.Group.Owner!.Options.Id;
        var index = change.Options is null ? 0 : change.Group.Data.IndexOf(change.Options);
        journal.RecordChange(change.Id, change.Legacy, change.Options, change.From is not null, parent, index);
        dirtyWrite = true;
        StartDrain();
    }

    /// <summary>Capture explicit edits made directly to the mounted rows.</summary>
    public override void Write() => _ = Context.RunAsync(_ =>
    {
        var previous = IncludeJournal.Index(EffectiveRows());
        var current = IncludeJournal.Index(Root.Data);
        foreach (var (id, old) in previous)
            if (!current.ContainsKey(id))
                journal.RecordChange(id, old.Row, null, false, null, 0);
        foreach (var (id, location) in current)
        {
            previous.TryGetValue(id, out var old);
            var before = old?.Row;
            // Nested rows have their own owners. Recording the whole group config here would copy
            // inserted children back into the base file when a caller edits one child directly.
            if (before is { Group: true, Config: IEnumerable<object?> } &&
                location.Row is { Group: true, Config: IEnumerable<object?> })
                before = new EntryOptions(before)
                {
                    Config = location.Row.Config
                };
            journal.RecordChange(
                id,
                before,
                location.Row,
                old?.Parent != location.Parent,
                location.Parent,
                location.Position);
        }

        dirtyWrite = true;
        StartDrain();
        return Task.CompletedTask;
    });

    private void StartDrain() => draining ??= DrainAsync();

    private async Task DrainAsync()
    {
        await Task.Yield();
        try
        {
            while (dirtyRead || dirtyWrite)
            {
                if (dirtyRead)
                {
                    dirtyRead = false;
                    try
                    {
                        if (AcceptSource(await File.ReadAllTextAsync(Filename)))
                            _ = ScheduleApplyAsync();
                        dirtyWrite |= journal.HasChanges;
                    }
                    catch (Exception error)
                    {
                        persistenceError = error;
                        Loader.Report(error);
                        if (dirtyRead)
                            continue;
                        return;
                    }
                }

                if (!dirtyWrite)
                    continue;
                dirtyWrite = false;
                try
                {
                    await PersistAsync();
                }
                catch (Exception error)
                {
                    persistenceError = error;
                    Loader.Report(error);
                }
            }
        }
        finally
        {
            draining = null;
        }
    }

    private async Task PersistAsync()
    {
        if (snapshot is not { } baseline || !journal.HasChanges)
            return;
        string current;
        try
        {
            current = await File.ReadAllTextAsync(Filename);
        }
        catch (FileNotFoundException error)
        {
            persistenceError = new IOException($"Config file {Filename} is missing; unsaved changes remain.", error);
            Loader.Report(persistenceError);
            return;
        }

        if (current != baseline.Text || !ReferenceEquals(baseline, snapshot))
        {
            dirtyRead = dirtyWrite = true;
            return;
        }

        // New commits during a rename go into the next batch. On error merge them after this one.
        var batch = journal;
        journal = new();
        try
        {
            var data = Data.Entries(Data.Clone(baseline.Rows));
            var patches = Data.Entries(Data.Clone(Options.Patches ?? []));
            bool routed = batch.Apply(data, patches, Report);
            if (routed)
                PublishPatches(patches);
            if (!ConfigSnapshots.Equal(data, baseline.Rows, strict: false))
            {
                // Rename may succeed on POSIX even if the file itself is read-only.
                using (File.Open(Filename, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                }

                string text = ConfigurationFile.Write(data, Json);
                await WriteTextAsync(text, baseline.Text);
                snapshot = new(text, data);
            }

            _ = ScheduleApplyAsync();
        }
        catch (Exception error)
        {
            batch.Append(journal);
            journal = batch;
            if (error is not StaleWriteException)
                throw;
            dirtyRead = dirtyWrite = true;
        }
    }

    private void PublishPatches(List<EntryOptions> patches)
    {
        Options = Options with
        {
            Patches = patches
        };
        if (Owner?.Fiber is not { } fiber)
        {
            Report($"Patches of {Filename} changed at runtime but have no parent entry to persist them.");
            return;
        }

        object config;
        if (Owner.Options.Config is IDictionary<string, object?> raw)
        {
            config = new EntryOptions(raw)
            {
                ["patches"] = patches
            };
        }
        else
            config = Options;

        _ = SaveOwnerAsync();

        async Task SaveOwnerAsync()
        {
            try
            {
                await fiber.UpdateAsync(config);
            }
            catch (Exception error)
            {
                Loader.Report(error);
            }
        }
    }

    private async Task WriteTextAsync(string text, string? expected)
    {
        string temp = Path.Combine(
            Path.GetDirectoryName(Filename)!,
            $".{Path.GetFileName(Filename)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temp, text);
            for (int attempt = 0;;attempt++)
            {
                if (expected is not null)
                {
                    try
                    {
                        if (await File.ReadAllTextAsync(Filename) != expected)
                            throw new StaleWriteException();
                    }
                    catch (FileNotFoundException)
                    {
                        throw new StaleWriteException();
                    }
                }

                try
                {
                    await ReplaceFileAsync(temp, Filename);
                    return;
                }
                catch (Exception error) when (attempt < 10 && Retryable(error))
                {
                    await Task.Delay((attempt + 1) * 20);
                }
            }
        }
        catch
        {
            // Keep the original write/rename failure if cleanup of the owned temp file also fails.
            try
            {
                File.Delete(temp);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Loader.Report(error);
            }

            throw;
        }
    }

    private static bool Retryable(Exception error) =>
        error is UnauthorizedAccessException || error is IOException io && (io.HResult & 0xffff) is 5 or 16 or 32 or 33;

    /// <summary>Retry unsaved changes and wait until all reads, writes and tree applications have settled.</summary>
    public Task FlushWriteAsync() => Context.RunAsync(_ => FlushAsync());

    private async Task FlushAsync()
    {
        if (journal.HasChanges && draining is null)
        {
            dirtyWrite = true;
            StartDrain();
        }

        while (draining is not null || applying is not null)
        {
            if (draining is { } fileTask)
                await fileTask;
            if (applying is { } treeTask)
                await treeTask;
        }

        if (journal.HasChanges)
            throw persistenceError ?? new IOException($"Config file {Filename} has unsaved changes.");
        persistenceError = null;
    }

    /// <summary>Make a last attempt to persist changes and tear down all owned rows.</summary>
    public Task StopAsync() => Context.RunAsync(async _ =>
    {
        stopping = true;
        pendingApply = false;
        try
        {
            await FlushAsync();
        }
        finally
        {
            await Root.StopAsync();
        }
    });
}

internal static class MappingExtensions
{
    internal static object? GetValueOrDefault(this IDictionary<string, object?> map, string key) =>
        map.TryGetValue(key, out var value) ? value : null;
}

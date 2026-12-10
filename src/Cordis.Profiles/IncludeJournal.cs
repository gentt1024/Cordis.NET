using Cordis.Loading;
using Cordis;

namespace Cordis.Application;

// Deltas are captured at commit time. The mounted tree may already lag a new file snapshot.
internal sealed class IncludeJournal
{
    private sealed class Record
    {
        internal bool Removed;
        internal bool Created;
        internal bool Relocated;
        internal string? Parent;
        internal int Position;
        internal EntryOptions Fields = new();
    }

    internal sealed record Location(EntryOptions Row, List<EntryOptions> List, string? Parent, int Position);

    private readonly OrderedDictionary<string, Record> records = new(StringComparer.Ordinal);
    internal bool HasChanges => records.Count != 0;

    internal void RecordChange(
        string id,
        EntryOptions? before,
        EntryOptions? after,
        bool relocated,
        string? parent,
        int position)
    {
        var next = new Record
        {
            Created = before is null,
            Removed = after is null,
            Relocated = before is null || relocated,
            Parent = parent,
            Position = position
        };
        if (after is not null)
        {
            foreach (var key in after.Keys.Union(before?.Keys.AsEnumerable() ?? []))
            {
                if (key == "id")
                    continue;
                var value = after.GetValueOrDefault(key, Undefined.Value);
                if (before is null || !ConfigSnapshots.Equal(
                        before.GetValueOrDefault(key, Undefined.Value),
                        value,
                        strict: false))
                    next.Fields[key] = Data.Clone(value);
            }

            if (!next.Created && !next.Relocated && next.Fields.Count == 0)
                return;
        }

        Merge(id, next);
    }

    internal void Append(IncludeJournal later)
    {
        foreach (var (id, next) in later.records)
            Merge(id, next);
    }

    private void Merge(string id, Record next)
    {
        if (!records.TryGetValue(id, out var old))
        {
            records.Add(id, next);
            return;
        }

        if (next.Removed)
        {
            if (old.Created)
                records.Remove(id);
            else
                records[id] = next;
            return;
        }

        if (old.Removed)
        {
            next.Created = false;
            records[id] = next;
            return;
        }

        if (next.Relocated)
        {
            old.Relocated = true;
            old.Parent = next.Parent;
            old.Position = next.Position;
        }

        foreach (var field in next.Fields)
            old.Fields[field.Key] = field.Value;
    }

    internal static Dictionary<string, Location> Index(List<EntryOptions> rows)
    {
        var entries = new Dictionary<string, Location>(StringComparer.Ordinal);
        Walk(rows, null);
        return entries;

        void Walk(List<EntryOptions> list, string? parent)
        {
            for (int i = 0;i < list.Count;i++)
            {
                var row = list[i];
                if (row.Id.Length > 0)
                    entries[row.Id] = new(row, list, parent, i);
                if (row.Group && row.Config is IEnumerable<object?>)
                    Walk(Children(row), row.Id);
            }
        }
    }

    private static List<EntryOptions> Children(EntryOptions row)
    {
        var list = row.Config is null ? [] : Data.Entries(row.Config);
        row.Config = list;
        return list;
    }

    // The last overriding patch owns a key. An insert owns its entire subtree.
    private sealed class PatchIndex
    {
        internal readonly Dictionary<(string, string), EntryOptions> Fields = [];
        internal readonly Dictionary<string, Location> Inserts = new(StringComparer.Ordinal);

        internal PatchIndex(List<EntryOptions>? patches)
        {
            foreach (var patch in patches ?? [])
            {
                if (patch.GetValueOrDefault("insert") is IEnumerable<object?> insertion)
                {
                    var rows = Data.Entries(insertion);
                    patch["insert"] = rows;
                    foreach (var (id, location) in Index(rows))
                        Inserts[id] = location.Parent is null
                            ? location with
                            {
                                Parent = patch.Id.Length == 0 ? null : patch.Id
                            }
                            : location;
                }
                else if (patch.Id.Length != 0)
                {
                    foreach (var key in patch.Keys)
                        if (key is not ("id" or "insert" or "name"))
                            Fields[(patch.Id, key)] = patch;
                }
            }
        }
    }

    internal void Reconcile(
        List<EntryOptions> baseline,
        List<EntryOptions> theirs,
        List<EntryOptions>? patches,
        Action<string> warn)
    {
        var oldIndex = Index(baseline);
        var incoming = Index(theirs);
        var owners = new PatchIndex(patches);
        foreach (var (id, record) in records.ToArray())
        {
            if (owners.Inserts.ContainsKey(id))
                continue;
            oldIndex.TryGetValue(id, out var old);
            incoming.TryGetValue(id, out var current);
            if (record.Removed)
            {
                if (current is null || old is null || !ConfigSnapshots.Equal(current.Row, old.Row, strict: false))
                {
                    if (current is not null)
                        Conflict(
                            old is null ? "added in file, removed at runtime" : "modified in file, removed at runtime");
                    records.Remove(id);
                }

                continue;
            }

            if (current is null)
            {
                if (old is not null)
                {
                    Conflict("removed in file, modified at runtime");
                    records.Remove(id);
                }

                continue;
            }

            record.Created = false;
            foreach (var (key, value) in record.Fields.ToArray())
            {
                if (owners.Fields.ContainsKey((id, key)))
                    continue;
                var previous = old is null ? Undefined.Value : old.Row.GetValueOrDefault(key, Undefined.Value);
                var now = current.Row.GetValueOrDefault(key, Undefined.Value);
                if (ConfigSnapshots.Equal(previous, now, strict: false) ||
                    ConfigSnapshots.Equal(now, value, strict: false))
                    continue;
                Conflict($"key \"{key}\" modified both in file and at runtime");
                record.Fields.Remove(key);
            }

            if (record.Relocated && old is not null && current.Parent != old.Parent && current.Parent != record.Parent)
            {
                Conflict("moved both in file and at runtime");
                record.Relocated = false;
            }

            if (record.Fields.Count == 0 && (!record.Relocated || record.Parent == current.Parent))
                records.Remove(id);

            void Conflict(string reason) => warn($"entry {id} {reason}; file wins");
        }
    }

    // With no patch list this overlays the journal on a private copy of the effective tree.
    internal bool Apply(List<EntryOptions> data, List<EntryOptions>? patches, Action<string> warn)
    {
        var owners = new PatchIndex(patches);
        bool changedPatches = false;
        foreach (var (id, record) in records)
        {
            var file = Index(data);
            bool inserted = owners.Inserts.TryGetValue(id, out var location);
            if (!inserted)
                file.TryGetValue(id, out location);
            if (record.Removed)
            {
                location?.List.Remove(location.Row);
                changedPatches |= inserted;
                continue;
            }

            bool moving = location is not null && record.Relocated && location.Parent != record.Parent;
            var row = location?.Row ?? new EntryOptions
            {
                Id = id
            };
            foreach (var (key, value) in record.Fields)
            {
                var target = row;
                if (location is not null && !moving && !inserted && owners.Fields.TryGetValue((id, key), out var patch))
                {
                    target = patch;
                    changedPatches = true;
                }

                if (value == Undefined.Value)
                    target.Remove(key);
                else
                    target[key] = Data.Clone(value);
            }

            changedPatches |= inserted;
            if (!moving && location is not null)
                continue;

            var destination = data;
            if (record.Parent is { } parent)
            {
                bool targetInserted = owners.Inserts.TryGetValue(parent, out var group);
                if (!targetInserted)
                    file.TryGetValue(parent, out group);
                if (group?.Row.Group != true)
                {
                    warn($"Cannot place entry {id}: group {parent} not found.");
                    continue;
                }

                destination = Children(group.Row);
                changedPatches |= targetInserted;
            }

            location?.List.Remove(row);
            destination.Insert(Math.Clamp(record.Position, 0, destination.Count), row);
            // Subsequent records may refer to an entry moved across the ownership boundary.
            if (patches is not null)
                owners = new PatchIndex(patches);
        }

        return changedPatches;
    }
}

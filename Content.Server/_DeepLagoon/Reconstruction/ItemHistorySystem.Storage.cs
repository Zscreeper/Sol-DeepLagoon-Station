using System.Diagnostics;
using Content.Shared._DeepLagoon.Reconstruction;
using Robust.Shared.EntitySerialization.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._DeepLagoon.Reconstruction;

/// <summary>
/// A process-local correspondence for one *committed* snapshot. Neither entity names nor
/// collection order are identity. A YAML id is meaningful only inside its own snapshot.
/// </summary>
internal sealed class ItemManifest
{
    internal readonly Dictionary<int, EntityUid> Originals = new();
    public void Add(int yamlId, EntityUid original) => Originals[yamlId] = original;
    public bool TryResolve(int yamlId, out EntityUid original) => Originals.TryGetValue(yamlId, out original);
}

public sealed partial class ItemHistorySystem
{
    private readonly Dictionary<Guid, (ItemManifest Manifest, long Link, bool Split)> _stored = new();
    private readonly Queue<IEnumerator<bool>> _publications = new();

    internal ItemManifest? BeginManifest() => Enabled ? new() : null;

    internal void Remember(ItemManifest? manifest, int yamlId, EntityUid original)
    {
        if (manifest != null && (Tracked(original) || HasComp<MapGridComponent>(original)))
            manifest.Add(yamlId, original);
    }

    /// <summary>Bind only after SQL/file commit, never when creating a preview or a recovery backup.</summary>
    internal void Stored(Guid key, ItemManifest? manifest, string origin, EntityUid root,
        EntityUid? actor = null, EntityUid? terminal = null)
    {
        if (!Enabled)
            return;
        var link = _trace.NewLink();
        if (manifest != null)
            _stored[key] = (manifest, link, false);
        _trace.Record(TraceKind.Store, actor, root, terminal, detail: origin, link: link,
            count: manifest?.Originals.Count ?? 0);
        if (manifest is { Originals.Count: > 1 })
            _publications.Enqueue(StoredContents(manifest, link, origin, root, actor, terminal).GetEnumerator());
    }

    private IEnumerable<bool> StoredContents(ItemManifest manifest, long link, string origin, EntityUid root,
        EntityUid? actor, EntityUid? terminal)
    {
        foreach (var old in manifest.Originals.Values)
        {
            if (old != root)
                _trace.Record(TraceKind.Store, actor, old, root, terminal, origin, link: link);
            yield return true;
        }
    }

    /// <summary>Move the exact same persisted graph into a delivery. A partial stack branches.</summary>
    internal void Rebind(Guid from, Guid to, bool retainOriginal = false)
    {
        if (from == to || !_stored.TryGetValue(from, out var saved))
            return;
        if (!retainOriginal)
            _stored.Remove(from);
        _stored[to] = (saved.Manifest, saved.Link, retainOriginal || saved.Split);
    }

    /// <summary>The caller owns the frozen load result; no live world enumeration is necessary.</summary>
    internal void Published(Guid key, string origin, EntityUid root, IReadOnlyCollection<EntityUid> loaded,
        EntityUid? actor = null, EntityUid? terminal = null)
    {
        _stored.Remove(key, out var saved);
        if (!Enabled)
            return;
        var link = saved.Link != 0 ? saved.Link : _trace.NewLink();
        PublishOne(root, saved.Manifest, origin, link, actor, terminal, null, saved.Split);
        _publications.Enqueue(PublishedContents(loaded, saved.Manifest, origin, link, actor, terminal, root).GetEnumerator());
    }

    private IEnumerable<bool> PublishedContents(IReadOnlyCollection<EntityUid> loaded, ItemManifest? manifest,
        string origin, long link, EntityUid? actor, EntityUid? terminal, EntityUid root)
    {
        foreach (var uid in loaded)
        {
            if (uid != root && !TerminatingOrDeleted(uid))
            {
                if (Tracked(uid) || HasComp<MapGridComponent>(uid))
                    PublishOne(uid, manifest, origin, link, actor, terminal, root);
                else
                    _trace.Observe(uid);
            }
            yield return true;
        }
    }

    private void PublishOne(EntityUid uid, ItemManifest? manifest, string origin, long link, EntityUid? actor,
        EntityUid? terminal, EntityUid? root, bool split = false)
    {
        _trace.Observe(uid);
        if (manifest != null && TryComp<YamlUidComponent>(uid, out var yaml) &&
            manifest.TryResolve(yaml.Uid, out var old) && old != uid)
        {
            if (split)
                _trace.Record(TraceKind.Split, actor, uid, source: old, detail: origin, link: link,
                    count: CompOrNull<Content.Shared.Stacks.StackComponent>(uid)?.Count ?? 1);
            else
                _trace.Record(TraceKind.Alias, actor, uid, old, terminal, origin, link: link);
        }
        _trace.Record(TraceKind.Restore, actor, uid, root ?? terminal, root == null ? null : terminal, origin, link: link);
    }

    // Large ships and regions can contain tens of thousands of components. Charge the
    // manifest replay to a separate, bounded slice, never to the atomic publication tick.
    public override void Update(float frameTime)
    {
        if (_publications.Count == 0)
            return;
        if (!Enabled)
        {
            ClearStorage();
            return;
        }
        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < 96 && _publications.TryPeek(out var job); i++)
        {
            if (!job.MoveNext())
                _publications.Dequeue().Dispose();
            if ((i & 3) == 3 && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 0.045)
                break;
        }
    }

    private void ClearStorage()
    {
        _stored.Clear();
        while (_publications.TryDequeue(out var job))
            job.Dispose();
    }
}

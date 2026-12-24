using System.Linq;
using Content.Server._DeepLagoon.Performance;
using Content.Shared.CartridgeLoader;
using Content.Shared.Damage;
using Content.Shared.PDA;
using Content.Shared.Power.Components;
using Content.Shared.Stacks;
using Content.Shared.StationRecords;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Components;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._DeepLagoon.LostFound;

public sealed partial class LostFoundStorageSystem
{
    [Dependency] private IDependencyCollection _dependencies = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private MapLoaderSystem _loader = default!;
    [Dependency] private StationRecordKeyStorageSystem _keys = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    private sealed record Snapshot(MappingDataNode Document, int RootId, Dictionary<int, Part> Parts)
    {
        public Part Root => Parts[RootId];
    }

    private sealed record Part(string? Prototype, string Name, int? Parent, string? Slot, int Count,
        float? Charge, double? Damage, int? Rounds, PdaState? Pda, InstallationStatus? Installation,
        StationRecordKey? RecordKey, StoreState? Store);
    private sealed record StoreState(EntityUid? StartingMap, EntityUid? AccountOwner, ListingDataWithCostModifiers[] Catalog);
    private sealed record PdaState(string? Owner, EntityUid? Character, int Number, bool Light,
        string? Station, string? Alert, Color Color, string? War, int? Active, int[] Background);

    private int? Rounds(EntityUid uid)
    {
        if (!HasComp<BallisticAmmoProviderComponent>(uid) && !HasComp<RevolverAmmoProviderComponent>(uid))
            return null;
        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(uid, ref ammo);
        return ammo.Count;
    }

    private static ListingDataWithCostModifiers CopyListing(ListingDataWithCostModifiers listing)
    {
        var copy = new ListingDataWithCostModifiers(listing);
        foreach (var (source, modifiers) in listing.CostModifiersBySourceId)
            copy.AddCostModifier(source, new(modifiers));
        return copy;
    }

    private IEnumerable<MappingDataNode?> PrepareStore(EntitySerializer writer, StoreComponent source)
    {
        // The catalog is a large runtime cache. Keep its purchase counters and
        // discounts in memory, separate from the map and owner references.
        // Never temporarily clear those fields on an actual, usable PDA.
        var portable = new StoreComponent
        {
            Name = source.Name, Categories = source.Categories, Balance = source.Balance,
            CurrencyWhitelist = source.CurrencyWhitelist, BalanceSpent = source.BalanceSpent,
            RefundAllowed = source.RefundAllowed, OwnerOnly = source.OwnerOnly, BuySuccessSound = source.BuySuccessSound,
        };
        yield return _serialization.WriteValueAs<MappingDataNode>(typeof(StoreComponent), portable,
            alwaysWrite: true, context: writer);
    }

    private IEnumerable<bool> CaptureSteps(EntityUid item, HashSet<EntityUid> graph, Action<Snapshot> complete)
    {
        var writer = new EntitySerializer(_dependencies, new SerializationOptions
        {
            Category = FileCategory.Entity,
            MissingEntityBehaviour = MissingEntityBehaviour.Ignore,
            RejectExternalReferences = true,
            ErrorOnOrphan = false,
        });
        // Only the root needs the map writer's parent truncation. Reserve the entire
        // graph first so every child reference resolves while serializing one entity per step.
        var rootOnly = true;
        writer.OnIsSerializeable += (Entity<MetaDataComponent> entity, ref bool allowed) =>
            allowed &= rootOnly ? entity.Owner == item : graph.Contains(entity.Owner);
        writer.ReserveYamlIds(graph);
        var stores = new Dictionary<EntityUid, StoreState>();
        foreach (var uid in graph)
        {
            if (TryComp<StoreComponent>(uid, out var store))
            {
                var catalog = new List<ListingDataWithCostModifiers>();
                foreach (var listing in store.FullListingsCatalog)
                {
                    if (Exists(listing.ProductActionEntity))
                        throw new InvalidOperationException("Store has live purchased actions");
                    catalog.Add(CopyListing(listing));
                    yield return true;
                }
                stores.Add(uid, new StoreState(store.StartingMap, store.AccountOwner, catalog.ToArray()));
                foreach (var _ in writer.PrepareComponentSteps(uid, "Store", context => PrepareStore(context, store))) yield return true;
            }
            if (TryComp<DamageableComponent>(uid, out var damaged) && damaged.TotalDamage > 0)
                foreach (var _ in writer.PrepareComponentSteps(uid, "Damageable",
                             context => RuntimeSnapshotDamage.Prepare(damaged, _serialization, context))) yield return true;
            yield return true;
        }
        writer.SerializeEntityRecursive(item);
        rootOnly = false;
        yield return true;
        // The native map writer skips save:false action entities. Their ids
        // are already reserved by this closed graph and the parent still needs
        // both action references after loading a handheld light or PDA.
        foreach (var uid in graph)
        {
            if (uid == item) continue;
            if (MetaData(uid).EntityPrototype is { MapSavable: false } && IsAction(uid))
                writer.SerializeRuntimeEntity(uid, graph);
            else
                writer.SerializeEntity(uid);
            yield return true;
        }
        if (writer.ErroringEntities.Count != 0 || writer.EntityData.Count != graph.Count)
            throw new InvalidOperationException("Incomplete snapshot");

        var ids = writer.YamlUidMap;
        var parts = new Dictionary<int, Part>();
        foreach (var uid in graph)
        {
            PdaState? state = null;
            if (TryComp<PdaComponent>(uid, out var pda))
            {
                var loader = Comp<CartridgeLoaderComponent>(uid);
                state = new PdaState(pda.OwnerName, pda.PdaOwner, pda.MessengerNumber, pda.FlashlightOn,
                    pda.StationName, pda.StationAlertLevel, pda.StationAlertColor, pda.WarLevel,
                    loader.ActiveProgram is { } active ? ids[active] : null,
                    loader.BackgroundPrograms.Select(program => ids[program]).ToArray());
            }
            var meta = MetaData(uid);
            parts.Add(ids[uid], new Part(meta.EntityPrototype?.ID, meta.EntityName,
                uid == item ? null : ids[Transform(uid).ParentUid],
                _containers.TryGetContainingContainer(uid, out var container) ? container.ID : null,
                CompOrNull<StackComponent>(uid)?.Count ?? 1, CompOrNull<BatteryComponent>(uid)?.CurrentCharge,
                CompOrNull<DamageableComponent>(uid)?.TotalDamage.Double(), Rounds(uid), state,
                CompOrNull<CartridgeComponent>(uid)?.InstallationStatus,
                CompOrNull<StationRecordKeyStorageComponent>(uid)?.Key, stores.GetValueOrDefault(uid)));
            yield return true;
        }

        // Native TimeOffsetSerializer saves offsets relative to capture and
        // resolves them relative to load. No update ticks run on stored food.
        complete(new Snapshot(writer.Write(), ids[item], parts));
    }

    private EntityUid Restore(Snapshot data)
    {
        var options = new MapLoadOptions
        {
            ExpectedCategory = FileCategory.Entity,
            DeserializationOptions = new DeserializationOptions { LogInvalidEntities = false, StoreYamlUids = true },
        };
        if (!_loader.TryLoadGeneric(data.Document.Copy(), "lost property", out var loaded, options))
            throw new InvalidOperationException("Unreadable snapshot");

        try
        {
            if (loaded.Orphans.Count != 1 || !loaded.RootNodes.SetEquals(loaded.Orphans))
                throw new InvalidOperationException("Unexpected root or missing contents");
            var root = loaded.Orphans.Single();
            foreach (var _ in RestoreParts(data, root, loaded.Entities)) { }
            return root;
        }
        catch
        {
            foreach (var uid in loaded.Entities)
                if (!TerminatingOrDeleted(uid)) Del(uid);
            throw;
        }
    }

    private IEnumerable<bool> RestoreParts(Snapshot data, EntityUid root, IReadOnlyCollection<EntityUid> entities)
    {
        if (entities.Count != data.Parts.Count || Comp<YamlUidComponent>(root).Uid != data.RootId)
            throw new InvalidOperationException("Unexpected restored graph");
        var ids = new Dictionary<int, EntityUid>();
        var members = new HashSet<EntityUid>();
        foreach (var uid in entities)
        {
            members.Add(uid);
            ids.Add(Comp<YamlUidComponent>(uid).Uid, uid);
            yield return true;
        }

        foreach (var (id, part) in data.Parts)
        {
            var uid = ids[id];
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                MetaData(uid).EntityPrototype?.ID != part.Prototype || MetaData(uid).EntityName != part.Name ||
                (part.Parent is { } parent && Transform(uid).ParentUid != ids[parent]) ||
                (_containers.TryGetContainingContainer(uid, out var container) ? container.ID : null) != part.Slot ||
                (CompOrNull<StackComponent>(uid)?.Count ?? 1) != part.Count ||
                CompOrNull<BatteryComponent>(uid)?.CurrentCharge != part.Charge ||
                Rounds(uid) != part.Rounds ||
                CompOrNull<DamageableComponent>(uid)?.TotalDamage.Double() != part.Damage)
                throw new InvalidOperationException($"Changed item or slot: {part.Prototype}");

            var children = Transform(uid).ChildEnumerator;
            while (children.MoveNext(out var child))
                if (!members.Contains(child)) throw new InvalidOperationException("Unexpected extra contents");

            if (part.Installation is { } status)
                Comp<CartridgeComponent>(uid).InstallationStatus = status;
            if (part.RecordKey is { } key)
                _keys.AssignKey(uid, key, Comp<StationRecordKeyStorageComponent>(uid));
            if (part.Store is { } saved)
            {
                var store = Comp<StoreComponent>(uid);
                store.StartingMap = saved.StartingMap;
                store.AccountOwner = saved.AccountOwner;
                var catalog = new HashSet<ListingDataWithCostModifiers>();
                foreach (var listing in saved.Catalog)
                {
                    catalog.Add(CopyListing(listing));
                    yield return true;
                }
                store.FullListingsCatalog = catalog;
            }

            yield return true;
            if (part.Pda is not { } state) continue;
            // These round-local fields are deliberately not map data.
            var pda = Comp<PdaComponent>(uid);
            pda.ContainedId = _slots.GetItemOrNull(uid, PdaComponent.PdaIdSlotId);
            _appearance.SetData(uid, PdaVisuals.IdCardInserted, pda.ContainedId != null);
            pda.OwnerName = state.Owner;
            pda.PdaOwner = state.Character;
            pda.MessengerNumber = state.Number;
            pda.FlashlightOn = state.Light;
            pda.StationName = state.Station;
            pda.StationAlertLevel = state.Alert;
            pda.StationAlertColor = state.Color;
            pda.WarLevel = state.War;
            var loader = Comp<CartridgeLoaderComponent>(uid);
            loader.ActiveProgram = state.Active is { } active ? ids[active] : null;
            loader.BackgroundPrograms.Clear();
            foreach (var program in state.Background) loader.BackgroundPrograms.Add(ids[program]);
        }
    }
}

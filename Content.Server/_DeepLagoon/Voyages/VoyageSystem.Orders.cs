using System.Linq;
using Content.Server.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared._DeepLagoon.Voyages;

namespace Content.Server._DeepLagoon.Voyages;

public sealed partial class VoyageSystem
{
    /// <summary>One offline reserve; assignments survive polling and cover all initial delivery ports.</summary>
    private void EnsureOrderReserve()
    {
        if (!_economy.Enabled || !_allowWorld || _world.Closed) return;
        var stations = new List<(EntityUid Uid, StationCargoBountyDatabaseComponent Database)>();
        var query = EntityQueryEnumerator<StationCargoBountyDatabaseComponent>();
        while (query.MoveNext(out var uid, out var database))
            if (database.AvailableBounties.Count > 0 || database.Bounties.Count > 0) stations.Add((uid, database));
        if (stations.Count == 0) return;
        var available = stations.SelectMany(s => s.Database.AvailableBounties).Select(id => id.Id).ToHashSet();
        var candidates = _prototypes.EnumeratePrototypes<CargoBountyPrototype>().Where(p =>
            VoyageOrderPolicy.Applies(p) && p.Reward > 0 && p.Entries.Count > 0 &&
            (available.Contains(p.ID) || p.FoodProcurement || p.ID.StartsWith("DL", StringComparison.Ordinal) && p.VoyageCategory.Length > 0)).ToArray();
        var ports = _galaxy.Systems.Where(VoyageOrderPolicy.InitiallyAvailable)
            .Where(n => candidates.Any(p => VoyageOrderPolicy.Accepts(n, p))).ToArray();
        if (ports.Length == 0) return;
        var counts = ports.ToDictionary(n => n.Id, _ => 0);
        var prototypeCounts = new Dictionary<string, int>();
        var assignedOrders = _jobs.Values.Select(job => job.Order).ToHashSet(StringComparer.Ordinal);
        var total = 0;
        var changed = false;
        foreach (var station in stations)
            for (var i = 0; i < station.Database.Bounties.Count; i++)
            {
                var bounty = station.Database.Bounties[i];
                if (!_prototypes.TryIndex(bounty.Bounty, out var prototype) || !VoyageOrderPolicy.Applies(prototype) ||
                    prototype.Reward <= 0 || prototype.Entries.Count == 0 ||
                    assignedOrders.Contains(GetNetEntity(station.Uid) + ":" + bounty.Instance.ToString("N"))) continue;
                var compatible = ports.Where(n => VoyageOrderPolicy.Accepts(n, prototype)).ToArray();
                if (compatible.Length == 0) continue;
                var port = compatible.FirstOrDefault(n => n.Id == bounty.VoyageDestination) ??
                    compatible.OrderBy(n => counts[n.Id]).ThenBy(n => n.Id, StringComparer.Ordinal).First();
                var reward = AdvertisedReward(bounty, prototype);
                if (bounty.VoyageDestination != port.Id || bounty.VoyageReward != reward)
                {
                    station.Database.Bounties[i] = bounty with { VoyageDestination = port.Id, VoyageReward = reward };
                    changed = true;
                }
                counts[port.Id]++;
                prototypeCounts[prototype.ID] = prototypeCounts.GetValueOrDefault(prototype.ID) + 1;
                total++;
            }
        // A database without a catalog may host manually issued contracts, but cannot publish random demand.
        var publishers = stations.Where(s => s.Database.AvailableBounties.Count > 0).ToArray();
        if (publishers.Length == 0) { if (changed) _cargo.UpdateBountyConsoles(); return; }
        var target = Math.Max(VoyageOrderPolicy.Reserve, total + counts.Values.Count(count => count == 0));
        var host = publishers.OrderByDescending(s => s.Database.AvailableBounties.Count).ThenBy(s => s.Uid.Id).First();
        host.Database.MaxBounties = Math.Max(host.Database.MaxBounties, host.Database.Bounties.Count + Math.Max(0, target - total));
        while (total < target)
        {
            var port = ports.OrderBy(n => counts[n.Id]).ThenBy(n => n.Id, StringComparer.Ordinal).First();
            var prototype = candidates.Where(p => VoyageOrderPolicy.Accepts(port, p))
                .OrderBy(p => prototypeCounts.GetValueOrDefault(p.ID)).ThenBy(p => p.ID, StringComparer.Ordinal).First();
            if (!_cargo.TryAddBounty(host.Uid, prototype, host.Database, deferMealFunding: true)) break;
            var bounty = host.Database.Bounties[^1];
            host.Database.Bounties[^1] = bounty with { VoyageDestination = port.Id, VoyageReward = AdvertisedReward(bounty, prototype) };
            counts[port.Id]++;
            prototypeCounts[prototype.ID] = prototypeCounts.GetValueOrDefault(prototype.ID) + 1;
            total++;
            changed = true;
        }
        if (changed) _cargo.UpdateBountyConsoles();
    }
}

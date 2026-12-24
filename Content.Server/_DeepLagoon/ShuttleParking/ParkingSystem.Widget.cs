using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;

namespace Content.Server._DeepLagoon.ShuttleParking;

public sealed partial class ParkingSystem
{
    internal sealed record WidgetVessel(string name, string status);

    internal async Task<WidgetVessel[]> WidgetVessels(Guid owner, int profile)
    {
        if (owner == Guid.Empty || profile <= 0)
            return [];

        var stored = await _store.WidgetStoredNames(owner, profile);
        var active = _activeShips.Values.Where(grid => TryComp<ParkingShuttleComponent>(grid, out var ship) &&
            !ship.Parked && ship.OwnerAccount == owner && ship.ParkingProfile == profile && !TerminatingOrDeleted(grid))
            .Select(grid =>
            {
                var name = TryComp<LagoonVesselProfileComponent>(grid, out var vessel) && vessel.OwnerAccount == owner &&
                           vessel.OwnerProfile == profile && vessel.Title.Length > 0 ? vessel.Title : Name(grid);
                var travelling = TryComp<FTLComponent>(grid, out var flight) &&
                    flight.State is FTLState.Starting or FTLState.Travelling or FTLState.Arriving;
                return new WidgetVessel(name, travelling ? "flight" : "active");
            }).OrderBy(row => row.name, StringComparer.Ordinal).Take(8);
        return active.Concat(stored.Select(name => new WidgetVessel(name, "parked"))).Take(8).ToArray();
    }
}

public sealed partial class ParkingStore
{
    internal Task<string[]> WidgetStoredNames(Guid owner, int profile) => Task.Run(() =>
    {
        using var db = FreeParkingConnection();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(json_extract(summary,'$.Name'),json_extract(ship,'$.Name'),'') FROM parking_slots
            WHERE owner=$owner AND phase IN ('stored','redeeming') AND json_extract(ship,'$.OwnerProfile')=$profile
            ORDER BY rowid LIMIT 8
            """;
        command.Parameters.AddWithValue("$owner", owner.ToString());
        command.Parameters.AddWithValue("$profile", profile);
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
            names.Add(reader.GetString(0));
        return names.ToArray();
    });
}

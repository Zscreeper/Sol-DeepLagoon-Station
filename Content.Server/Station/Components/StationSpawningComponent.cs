using Content.Server.Station.Systems;

namespace Content.Server.Station.Components;

/// <summary>
/// Controls spawning on the given station, tracking spawners present on it.
/// </summary>
[RegisterComponent, Access(typeof(StationSpawningSystem))]
public sealed partial class StationSpawningComponent : Component
{
    /// <summary>
    /// Crew must enter through an available cryosleeper assigned to their job on this station.
    /// A failed placement leaves the player in the lobby with their job slot unspent.
    /// </summary>
    [DataField]
    public bool RequireJobCryosleep;
}

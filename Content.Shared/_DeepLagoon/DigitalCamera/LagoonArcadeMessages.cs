using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.DigitalCamera;

// Gameplay input is independent of the site's asynchronous database requests.
// A browser can request actions, but can never publish a board or choose points.
[Serializable, NetSerializable]
public sealed class LagoonArcadeInput(int round, string action) : BoundUserInterfaceMessage
{
    public readonly int Round = round;
    public readonly string Action = action;

    public bool IsValid => Round == 0 ? Action == "close" : Round > 0 && Action is
        "left" or "leftup" or "right" or "rightup" or "down" or "downup" or
        "rotate" or "drop" or "pause" or "resume" or "close";
}

[Serializable, NetSerializable]
public sealed class LagoonArcadeFrame(string json) : BoundUserInterfaceMessage
{
    public readonly string Json = json;
}

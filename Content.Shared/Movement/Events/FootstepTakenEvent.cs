namespace Content.Shared.Movement.Events;

/// <summary>Raised on the mover once per grounded stride, before footwear replaces the floor sound.</summary>
[ByRefEvent]
public readonly record struct FootstepTakenEvent;

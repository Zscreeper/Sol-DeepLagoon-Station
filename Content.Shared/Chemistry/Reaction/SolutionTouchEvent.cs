using Content.Shared.FixedPoint;

namespace Content.Shared.Chemistry.Reaction;

/// <summary>Actual external contact with a nonempty solution, before chemical resistance/effects.</summary>
[ByRefEvent]
public readonly record struct SolutionTouchEvent(FixedPoint2 Volume);

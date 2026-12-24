using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._NF.GameRule;
using NUnit.Framework;
using Robust.Shared.Random;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonNetworkRelayPlacementTests
{
    [Test]
    public void RelayRingCoversTheInnerSectorAndClearsPublicPois()
    {
        var center = new Vector2(231, -649);
        var obstacles = new (Vector2 Center, float Radius)[]
        {
            (center + new Vector2(7500, 0), 1200),
            (center + new Vector2(0, -7600), 1250),
            (center + new Vector2(-4500, 6000), 1400),
        };
        var positions = new Vector2[PointOfInterestSystem.RelayCount];
        var random = new RobustRandom();
        var orientations = new HashSet<int>();

        for (var seed = 0; seed < 100; seed++)
        {
            random.SetSeed(seed);
            Assert.That(PointOfInterestSystem.TryPlaceLagoonNetworkRelays(center, obstacles, random, positions), Is.True);
            var spokes = positions.Select(position => position - center).ToArray();
            orientations.Add((int) MathF.Floor(MathF.Atan2(spokes[0].Y, spokes[0].X) * 10));

            for (var index = 0; index < positions.Length; index++)
            {
                // Both authored relay offsets are under 4 m. Include that margin on the outer bounds.
                Assert.That(spokes[index].Length(), Is.InRange(7004, 7996));
                Assert.That(obstacles.All(obstacle => Vector2.Distance(positions[index], obstacle.Center) >= obstacle.Radius));
                var next = spokes[(index + 1) % positions.Length];
                var gap = MathF.Acos(Vector2.Dot(Vector2.Normalize(spokes[index]), Vector2.Normalize(next))) * 180 / MathF.PI;
                Assert.That(gap, Is.InRange(25.99f, 46.01f));
            }

            // The center is covered by every relay. Check the boundary of the continuous 16 km disk.
            for (var step = 0; step < 360; step++)
            {
                var angle = step * MathF.Tau / 360;
                var edge = 16000 * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                Assert.That(spokes.Min(spoke => Vector2.Distance(spoke, edge)),
                    Is.LessThanOrEqualTo(LagoonNetworkBeaconComponent.RelayRadius - 4f));
            }
        }

        Assert.That(orientations.Count, Is.GreaterThan(10));
    }
}

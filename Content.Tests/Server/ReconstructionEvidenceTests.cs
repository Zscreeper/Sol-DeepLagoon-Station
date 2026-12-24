using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Reconstruction;
using Content.Shared._DeepLagoon.Reconstruction;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture, NonParallelizable]
public sealed class ReconstructionEvidenceTests
{
    [Test]
    public async Task OnlyExportApprovedAreaAndTime()
    {
        SQLitePCL.Batteries_V2.Init();
        var dir = Directory.CreateTempSubdirectory("evidence-");
        try
        {
            const long now = 1800000000000;
            var account = Guid.NewGuid();
            var root = dir.FullName;
            await using (var journal = new TraceArchive(root, reserveCheck: () => true))
            {
                void Add(TraceFact f) => Assert.That(journal.TryWrite(12, f), Is.True);
                Add(new(now, 1, TraceKind.Spawn, Subject: 1, Map: 1, Count: (int)TraceShape.Person, Detail: "Witness"));
                Add(new(now, 1, TraceKind.Spawn, Subject: 2, Map: 1, Count: (int)TraceShape.Item, Detail: "Pistol"));
                Add(new(now, 1, TraceKind.Insert, Subject: 2, Target: 1, Detail: "left"));
                Add(new(now, 1, TraceKind.Attach, Subject: 1, User: account, Detail: "PRIVATE_ACCOUNT"));
                Add(new(now, 1, TraceKind.Spawn, Subject: 33, Map: 1, Count: (int)TraceShape.Ghost, Detail: "GHOST_LOGIN"));
                Add(new(now, 1, TraceKind.Grid, Subject: 66, Map: 1, X: 300, Count: (int)TraceShape.Grid));
                Add(new(now, 1, TraceKind.Spawn, Subject: 99, Map: 1, Target: 66, Count: (int)TraceShape.Item));
                Add(new(now, 1, TraceKind.Checkpoint));
                Add(new(now + 100, 2, TraceKind.Chat, Actor: 1, Map: 1, Detail: "BEFORE_CLIP"));
                Add(new(now + 9000, 3, TraceKind.Chat, Actor: 1, Map: 1, Detail: "IN_CLIP"));
                Add(new(now + 9001, 3, TraceKind.Chat, Actor: 9, Map: 1, Detail: "NON_PARTICIPANT"));
                Add(new(now + 9002, 3, TraceKind.Document, Actor: 1, Map: 2, Detail: "ANOTHER_MAP"));
                Add(new(now + 9003, 3, TraceKind.Log, Actor: 1, Map: 1, Detail: "STAFF_ONLY"));
                Add(new(now + 9004, 3, TraceKind.Action, Actor: 1, Map: 1, X: 50, Detail: "OUTSIDE"));
                Add(new(now + 9005, 3, TraceKind.Chat, Actor: 1, Map: 1, Detail: "OOC · PRIVATE_OOC", User: account));
                Add(new(now + 9006, 3, TraceKind.Chat, Actor: 33, Map: 1, Detail: "GHOST_SPEECH"));
                Add(new(now + 9007, 3, TraceKind.Relocate, Subject: 99, Target: 66, Map: 1, X: 1, Detail: "DISTANT_SHIP"));
                Add(new(now + 9500, 4, TraceKind.Ray, Actor: 1, Map: 1, X: 2, EndX: 100, Detail: "RAY"));
                Add(new(now + 9501, 4, TraceKind.FlightSegment, Actor: 8, Map: 1, X: -55, EndX: 48, Detail: "CROSSING"));
                Add(new(now + 9502, 4, TraceKind.FlightSegment, Actor: 8, Map: 1, X: -55, EndX: 48, Y: 22, EndY: 22, Detail: "OUTSIDE_SHOT"));
                Add(new(now + 9503, 4, TraceKind.Projectile, Actor: 8, Map: 1, X: -55, EndX: 48, Detail: "OUTSIDE_DIRECTION_ONLY"));
                Add(new(now + 11000, 5, TraceKind.Chat, Actor: 1, Map: 1, Detail: "AFTER_CLIP"));
            }
            var reader = new TraceReader(root);
            var q = new TraceRequest(TraceAction.Preview) { Round = 12, At = now + 10000, Map = 1, Radius = 10, Seconds = 2 };
            var clip = reader.Prepare(q);
            Assert.That(clip.Frames.SelectMany(f => f.Events).Single(r => r.Kind == TraceKind.Ray).EndX, Is.EqualTo(10).Within(.0001));
            var crossing=clip.Frames.SelectMany(f=>f.Events).Single(r=>r.Kind==TraceKind.FlightSegment);
            Assert.That((crossing.X,crossing.EndX), Is.EqualTo((-10f,10f)));
            Assert.Throws<InvalidDataException>(() => TraceEvidence.Publish(root, clip, 169, now));
            var link = TraceEvidence.Publish(root, clip, 24, now);
            Assert.That(link.Expires, Is.EqualTo(now + 86400000));
            var token = link.Url[TraceEvidence.Prefix.Length..];
            Assert.That(token, Has.Length.EqualTo(43));
            Assert.That(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), Is.EqualTo(link.Id));
            var file = Path.Combine(root, link.Id + ".json");
            var json = File.ReadAllText(file);
            foreach (var missing in new[] { "BEFORE_CLIP","NON_PARTICIPANT","ANOTHER_MAP","STAFF_ONLY","PRIVATE_ACCOUNT",
                         "OUTSIDE","AFTER_CLIP","GHOST_LOGIN","PRIVATE_OOC","GHOST_SPEECH","DISTANT_SHIP",account.ToString(),token })
                Assert.That(json, Does.Not.Contain(missing));
            Assert.That(json, Does.Contain("IN_CLIP").And.Contain("Pistol").And.Contain("inventory"));
            Assert.Throws<InvalidDataException>(() => TraceEvidence.Revoke(root, "../bad"));
            TraceEvidence.Prune(root, link.Expires - 1);
            Assert.That(File.Exists(file), Is.True);
            TraceEvidence.Prune(root, link.Expires);
            Assert.That(File.Exists(file), Is.False);
            var newLink = TraceEvidence.Publish(root, clip, 1, now);
            Assert.That(newLink.Id, Is.Not.EqualTo(link.Id));
            TraceEvidence.Revoke(root, newLink.Id);
            Assert.That(File.Exists(Path.Combine(root, newLink.Id + ".json")), Is.False);
        }
        finally { dir.Delete(true); }
    }
}

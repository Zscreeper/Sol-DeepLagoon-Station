using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Voyages;
using Content.Server.DeviceLinking.Systems;
using Content.Shared.DeviceLinking;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using YamlDotNet.RepresentationModel;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class PlanetSnapshotTests
{
    private static MappingDataNode Read(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return new MappingDataNode((YamlMappingNode) stream.Documents[0].RootNode);
    }

    [Test]
    public void StreamPreservesLegacyTagsKeysAndNulls()
    {
        var root = Read("""
            !type:Planet
            !type:Key origin: !type:Vector { x: 1, y: 2 }
            components: !type:Parts [!type:Item crowbar, {}, []]
            """);
        root.Add("null", new ValueDataNode("NULL"));
        root.Add("", new ValueDataNode(" "));
        root.Add("special", new SequenceDataNode(ValueDataNode.Null(), new ValueDataNode("null"),
            new ValueDataNode(""), new ValueDataNode("склад: #1\nпалуба\n"), new ValueDataNode("  Null  ")));
        using var output = new StringWriter();
        SectorExpeditionSystem.WritePlanetYaml(output, root);
        // Normalize both documents through the same loader and legacy writer.
        var restored = Read(output.ToString());
        Assert.That(restored.ToString(), Is.EqualTo(Read(root.ToString()).ToString()));
        var values = restored.Cast<SequenceDataNode>("special");
        Assert.That(values[0].IsNull, Is.True);
        Assert.That(values[1].IsNull, Is.False);
        Assert.That(values[2].IsNull, Is.False);
        Assert.That(restored.GetKeyNode("origin").Tag, Is.EqualTo("!type:Key"));
        Assert.That(restored["components"].Tag, Is.EqualTo("!type:Parts"));
    }

    [Test]
    public void StreamAllocatesLessThanBuildingASecondDocument()
    {
        const int count = 2048;
        var entities = new SequenceDataNode(count);
        for (var i = 0; i < count; i++)
        {
            entities.Add(new MappingDataNode
            {
                { "uid", new ValueDataNode(i.ToString()) },
                { "components", new SequenceDataNode(new MappingDataNode
                    {
                        { "type", new ValueDataNode("Transform") },
                        { "parent", new ValueDataNode("1") },
                        { "pos", new ValueDataNode($"{i},0") },
                    }) },
            });
        }
        var root = new MappingDataNode { { "entities", entities } };
        root.Write(TextWriter.Null);
        SectorExpeditionSystem.WritePlanetYaml(TextWriter.Null, root);

        var start = GC.GetAllocatedBytesForCurrentThread();
        root.Write(TextWriter.Null);
        var legacy = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        SectorExpeditionSystem.WritePlanetYaml(TextWriter.Null, root);
        var streamed = GC.GetAllocatedBytesForCurrentThread() - start;
        TestContext.Out.WriteLine($"PLANET_YAML entities={count} legacy_bytes={legacy} streamed_bytes={streamed}");
        Assert.That(streamed, Is.LessThan(legacy));
    }

    [Test]
    public async Task ForeignLinksAreFilteredOnlyDuringSerializationEvenOnFailure()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var links = em.System<DeviceLinkSystem>();
            var source = em.EnsureComponent<DeviceLinkSourceComponent>(map.Grid);
            var original = source.LinkedPorts;
            HashSet<EntityUid> graph = [map.Grid, map.MapUid];
            original.Add(map.MapUid, new());
            original.Add(EntityUid.Invalid, new());
            Assert.Throws<IOException>(() => links.SerializeInternalLinksForEntity(graph, map.Grid, uid =>
            {
                Assert.That(uid, Is.EqualTo(map.Grid.Owner));
                Assert.That(source.LinkedPorts.Keys, Is.EquivalentTo(new[] { map.MapUid }));
                throw new IOException("Simulate a failed snapshot");
            }));
            Assert.That(source.LinkedPorts, Is.SameAs(original));
            Assert.That(source.LinkedPorts.Count, Is.EqualTo(2));
            original.Clear();
        });
        await pair.CleanReturnAsync();
    }
}

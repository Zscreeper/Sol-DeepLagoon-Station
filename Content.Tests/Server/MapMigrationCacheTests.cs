using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Content.Server.Maps;
using Moq;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Map.Events;
using Robust.Shared.Utility;

namespace Content.Tests.Server;

[TestFixture]
public sealed class MapMigrationCacheTests
{
    private delegate bool OpenResource(ResPath? path, out Stream stream);

    [Test]
    public void RepeatedLoadsSeeTheCurrentFilesAndOwnTheirMappings()
    {
        var files = new Dictionary<string, string>
        {
            ["/migration.yml"] = "Old: Foo\nGone: null\n",
            ["/nf_migration.yml"] = "Ship: Boat\n",
        };
        bool Open(ResPath? path, out Stream stream)
        {
            stream = null;
            if (!files.TryGetValue(path.ToString(), out var yaml))
                return false;
            stream = new MemoryStream(Encoding.UTF8.GetBytes(yaml));
            return true;
        }

        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.TryContentFileRead(It.IsAny<ResPath?>(), out It.Ref<Stream>.IsAny))
            .Returns((OpenResource) Open);
        var system = new MapMigrationSystem();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapMigrationSystem).GetField("_resMan", flags).SetValue(system, resources.Object);
        var apply = typeof(MapMigrationSystem).GetMethod("OnBeforeReadEvent", flags)
            .CreateDelegate<Action<BeforeEntityReadEvent>>(system);

        var first = new BeforeEntityReadEvent();
        apply(first);
        Assert.That(first.RenamedPrototypes["Old"], Is.EqualTo("Foo"));
        Assert.That(first.DeletedPrototypes, Does.Contain("Gone"));
        first.RenamedPrototypes.Clear();
        var second = new BeforeEntityReadEvent();
        apply(second);
        Assert.That(second.RenamedPrototypes["Old"], Is.EqualTo("Foo"));
        Assert.That(second.RenamedPrototypes["Ship"], Is.EqualTo("Boat"));

        files["/migration.yml"] = "Old: Bar\nGone: null\n";
        files.Remove("/nf_migration.yml");
        files["/mono_migration.yml"] = "Extra: Added\n";
        var third = new BeforeEntityReadEvent();
        apply(third);
        Assert.That(third.RenamedPrototypes["Old"], Is.EqualTo("Bar"));
        Assert.That(third.RenamedPrototypes.ContainsKey("Ship"), Is.False);
        Assert.That(third.RenamedPrototypes["Extra"], Is.EqualTo("Added"));
        Assert.That(second.RenamedPrototypes["Old"], Is.EqualTo("Foo"));
    }
}

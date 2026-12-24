using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Log;

namespace Content.Tests._DeepLagoon;

[TestFixture]
public sealed class SafetyDepositMediaTests
{
    private const string Before = "20261219120000_PrivateLoadouts";
    private const string Migration = "20261222100000_SafetyDepositMedia";

    [Test]
    public void PostgresAddsOnlyTheOwnedPartsTable()
    {
        using var db = new PostgresServerDbContext(new DbContextOptionsBuilder<PostgresServerDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
        Assert.That(db.Database.HasPendingModelChanges(), Is.False);
        var sql = db.GetService<IMigrator>().GenerateScript(Before, Migration);
        Assert.That(sql, Does.Contain("CREATE TABLE safety_deposit_parts"));
        Assert.That(sql, Does.Contain("data bytea NOT NULL"));
        Assert.That(sql, Does.Contain("ON DELETE CASCADE"));
        Assert.That(sql, Does.Not.Contain("DROP TABLE"));
    }

    [Test]
    public async Task LegacyBoxesSurviveUpgradeAndOnlySuccessfulWithdrawalFreesSpace()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteServerDbContext>().UseSqlite(connection).Options;
        var owner = Guid.NewGuid();
        var oldId = Guid.NewGuid();
        await using (var context = new SqliteServerDbContext(options))
        {
            await context.GetService<IMigrator>().MigrateAsync(Before);
            context.WayfarerSafetyDepositBox.Add(new WayfarerSafetyDepositBox
            {
                BoxId = oldId, OwnerUserId = owner, OwnerName = "Test", ProtoId = "SafetyDepositBoxSmall",
                Items = [new WayfarerSafetyDepositBoxItem { EntityData = "legacy" }],
            });
            await context.SaveChangesAsync();
            await context.Database.MigrateAsync();
            Assert.That(context.Database.HasPendingModelChanges(), Is.False);
        }

        ServerDbSqlite Open() => new(() => options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        var db = Open();
        Assert.That((await db.GetSafetyDepositBox(oldId))!.Items.Single().EntityData, Is.EqualTo("legacy"));
        var next = await db.PurchaseSafetyDepositBox(owner, 0, "Test", "SafetyDepositBoxSmall");
        Assert.That(await db.ClearSafetyDepositBoxItems(oldId, 1), Is.True);
        Assert.That(await db.ClearSafetyDepositBoxItems(next.BoxId, 2), Is.True);
        var bytes = new byte[8 * 1024 * 1024];
        bytes[^1] = 87;
        WayfarerSafetyDepositBoxItem NewItem() => new()
        {
            EntityData = "device",
            Parts = [new SafetyDepositPart { Part = 1, Data = bytes }],
        };
        Assert.That(await db.DepositSafetyDepositBoxItems(oldId, [NewItem()], bytes.Length), Is.True);
        db = Open();
        var stored = (await db.GetSafetyDepositBox(oldId))!.Items.Single();
        Assert.That(stored.Parts, Is.Empty);
        Assert.That((await db.GetSafetyDepositParts(stored.Id, default)).Single().Data.AsSpan().SequenceEqual(bytes), Is.True);
        Assert.That(await db.DepositSafetyDepositBoxItems(next.BoxId, [NewItem()], 2L * bytes.Length - 1), Is.False);
        Assert.That((await db.GetSafetyDepositBox(next.BoxId))!.LastWithdrawnRoundId, Is.EqualTo(2));
        Assert.That(await db.ClearSafetyDepositBoxItems(oldId, 3), Is.True);
        Assert.That(await db.ClearSafetyDepositBoxItems(oldId, 3), Is.False);
        Assert.That(await db.GetSafetyDepositParts(stored.Id, default), Is.Empty);
        Assert.That(await db.DepositSafetyDepositBoxItems(next.BoxId, [NewItem()], bytes.Length), Is.True);
    }
}

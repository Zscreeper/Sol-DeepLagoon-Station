using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared.Preferences;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.Tests.Server;

public sealed partial class SectorEconomyTests
{
    private EconomyProcurement ParkingRequest(int profile) => new(Guid.NewGuid(), _user, profile, 8000, 0,
        new Dictionary<string, long> { ["Industry"] = 8000 }, null, WaitForFunding: true);

    private async Task<EconomyPayment> PayParking(EconomyProcurement request, int slot = 0)
    {
        await using var db = new SqliteServerDbContext(_options);
        return await EconomyOperations.ProcureParking(db, request, slot, new(), 3600000);
    }

    private async Task DeleteParkingCharacter(int profile)
    {
        await using var db = new SqliteServerDbContext(_options);
        db.Profile.Remove(await db.Profile.SingleAsync(p => p.Id == profile));
        await db.SaveChangesAsync();
    }

    private async Task ReplaceParkingCharacter()
    {
        var backend = new ServerDbSqlite(() => _options, true, Mock.Of<IConfigurationManager>(), true, Mock.Of<ISawmill>());
        await backend.SaveCharacterSlotAsync(new NetUserId(_user), new HumanoidCharacterProfile().WithBankBalance(75000), 0);
    }

    [Test]
    public async Task ParkingDebtFollowsReplacementInSameOwnerSlotAndConcurrentRetriesPayOnce()
    {
        await Fund();
        var old = await ProfileId(_user);
        var request = ParkingRequest(old);
        await DeleteParkingCharacter(old);
        await ReplaceParkingCharacter();
        var replacement = await ProfileId(_user);
        var results = await Task.WhenAll(Task.Run(() => PayParking(request)), Task.Run(() => PayParking(request)));
        Assert.That(results.All(r => r.Accepted), Is.True);
        Assert.That(results.Count(r => r.Applied), Is.EqualTo(1));
        await using var check = new SqliteServerDbContext(_options);
        Assert.That((await EconomyOperations.Read(check, _user, 0)).Bank, Is.EqualTo(83000));
        Assert.That((await EconomyOperations.Read(check, _user, 1)).Bank, Is.EqualTo(500000));
        Assert.That(await check.BankFinancialOperations.CountAsync(r => r.Kind == "procurement_sale"), Is.EqualTo(1));
        var audit = await check.LagoonEconomyRecords.SingleAsync(r => r.Id.StartsWith("economy:npc-audit:"));
        using var json = JsonDocument.Parse(audit.Data);
        Assert.That(json.RootElement.GetProperty("Profile").GetInt32(), Is.EqualTo(replacement));
        Assert.That(request.Profile, Is.EqualTo(old), "The durable request fingerprint must retain the original profile.");
    }

    [Test]
    public async Task EmptyParkingSlotWaitsWithoutReceiptOrSpendingAndResumesWhenCharacterExists()
    {
        await Fund();
        var old = await ProfileId(_user);
        var request = ParkingRequest(old);
        await DeleteParkingCharacter(old);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var result = await PayParking(request);
            Assert.That(result.Accepted || result.Applied, Is.False);
            Assert.That(result.Reason, Is.EqualTo("character_missing"));
        }
        await using (var check = new SqliteServerDbContext(_options))
        {
            Assert.That(await check.LagoonEconomyRecords.CountAsync(r => r.Id.StartsWith("economy:npc:")), Is.Zero);
            Assert.That((await EconomyOperations.Read(check, _user, 1)).Finance.Spent, Is.Zero);
            Assert.That((await EconomyOperations.Read(check, _user, 1)).Bank, Is.EqualTo(500000));
        }
        await ReplaceParkingCharacter();
        Assert.That((await PayParking(request)).Applied, Is.True);
    }

    [Test]
    public async Task LegacyCommittedParkingReceiptIsReconciledWithoutPayingReplacementAgain()
    {
        await Fund();
        var old = await ProfileId(_user);
        var request = ParkingRequest(old);
        Assert.That((await Pay(request)).Applied, Is.True);
        await DeleteParkingCharacter(old);
        // A crash between PostgreSQL payment and the local Paid update must still replay the old receipt.
        var replayWithoutCharacter = await PayParking(request);
        Assert.That(replayWithoutCharacter.Accepted, Is.True);
        Assert.That(replayWithoutCharacter.Applied, Is.False);
        await ReplaceParkingCharacter();
        var replay = await PayParking(request);
        Assert.That(replay.Accepted, Is.True);
        Assert.That(replay.Applied, Is.False);
        await using var check = new SqliteServerDbContext(_options);
        Assert.That((await EconomyOperations.Read(check, _user, 0)).Bank, Is.EqualTo(75000));
        Assert.That(await check.BankFinancialOperations.CountAsync(r => r.Kind == "procurement_sale"), Is.EqualTo(1));
    }

    [Test]
    public async Task NextParkingInstallmentPaysReplacementAndCannotRepeatAnEarlierInstallment()
    {
        await Fund();
        var old = await ProfileId(_user);
        var first = ParkingRequest(old);
        Assert.That((await PayParking(first)).Applied, Is.True);
        await DeleteParkingCharacter(old);
        await ReplaceParkingCharacter();
        var next = first with { Operation = Guid.NewGuid() };
        Assert.That((await PayParking(next)).Applied, Is.True);
        Assert.That((await PayParking(first)).Applied, Is.False);
        Assert.That((await PayParking(next)).Applied, Is.False);
        await using var check = new SqliteServerDbContext(_options);
        Assert.That((await EconomyOperations.Read(check, _user, 0)).Bank, Is.EqualTo(83000));
    }

    [Test]
    public async Task OrdinaryProcurementStillRequiresItsOriginalCharacter()
    {
        await Fund();
        var old = await ProfileId(_user);
        var request = ParkingRequest(old);
        await DeleteParkingCharacter(old);
        await ReplaceParkingCharacter();
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await Pay(request));
        Assert.That(error!.Message, Is.EqualTo("character_missing"));
    }

    [Test]
    public async Task ParkingRejectsNonDurableRequestsAndChangedReceiptFingerprints()
    {
        await Fund();
        var request = ParkingRequest(await ProfileId(_user));
        Assert.ThrowsAsync<ArgumentException>(async () => await PayParking(request with { WaitForFunding = false }));
        Assert.ThrowsAsync<ArgumentException>(async () => await PayParking(request, -1));
        await PayParking(request);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await PayParking(request with { Profile = await ProfileId(_user, 1) }));
    }
}

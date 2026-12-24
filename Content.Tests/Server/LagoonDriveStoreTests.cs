#nullable enable

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class LagoonDriveStoreTests
{
    private static readonly DriveOwner Pilot = new(Guid.NewGuid(), 1);
    private static readonly DriveOwner Bystander = new(Guid.NewGuid(), 1);

    [OneTimeSetUp]
    public void Init()
    {
#if USE_SYSTEM_SQLITE
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
#else
        SQLitePCL.Batteries_V2.Init();
#endif
    }

    private static long Write(LagoonSitesStore store, DriveOwner owner, string kind, byte[] payload,
        int tier = 0, long parent = 0, ArtworkCredit[]? credits = null, Func<bool>? allowed = null) =>
        store.WriteDrive(owner, "Pilot", tier, parent, 0, "Test file", kind, payload, 0, false, credits ?? [], allowed ?? (() => true));

    [Test]
    public async Task QuotasStaySeparateAndLowerTiersCanReadAndDeleteTheirFiles()
    {
        const int mib = 1024 * 1024;
        using var store = new LagoonSitesStore(":memory:") { DriveCapacity = 12 * mib };
        await store.Run(() =>
        {
            Assert.That(store.DriveLimit(0), Is.EqualTo(8L * mib));
            Assert.That(store.DriveLimit(1), Is.EqualTo(16L * mib));
            Assert.That(store.DriveLimit(2), Is.EqualTo(64L * mib));
            Assert.That(store.DriveLimit(3), Is.EqualTo(256L * mib));
            Assert.That(store.DriveLimit(4), Is.EqualTo(1024L * mib));

            var old = Write(store, Pilot, "video", new byte[7 * mib], tier: 1);
            var recent = Write(store, Pilot, "video", new byte[4 * mib], tier: 1);
            Assert.That(store.ReadDrive(Pilot, old).Bytes.Length, Is.EqualTo(7 * mib));
            Assert.That(Assert.Throws<ArgumentException>(() => Write(store, Pilot, "photo", new byte[4]))?.Message,
                Is.EqualTo("drive_quota"));
            Assert.That(Assert.Throws<ArgumentException>(() => Write(store, Bystander, "video", new byte[2 * mib]))?.Message,
                Is.EqualTo("drive_full"));
            Assert.Throws<ArgumentException>(() => store.ReadDrive(Pilot with { Profile = 2 }, old));
            Assert.Throws<ArgumentException>(() => store.ReadDrive(Bystander, recent));

            store.MutateDrive(Pilot, 0, new SiteRequest("drive_delete", Id: recent), () => true);
            Assert.That(Write(store, Pilot, "photo", [1, 2, 3]), Is.GreaterThan(recent));
            Assert.That(Write(store, Bystander, "video", new byte[2 * mib]), Is.GreaterThan(recent));
            return true;
        });
    }

    [Test]
    public async Task RevokingLinksAndArtworkPreventsReadsWithoutChangingOwnerQuota()
    {
        var artwork = new ArtworkVisibility { Ready = true };
        using var store = new LagoonSitesStore(":memory:") { Artwork = artwork };
        await store.Run(() =>
        {
            var work = new ArtworkCredit(Guid.NewGuid(), new string('A', 64), "Painting", "Artist");
            var photo = Write(store, Pilot, "photo", [1, 2, 3], credits: [work]);
            var open = new SiteRequest("drive_link", Id: photo, Enabled: true);
            var result = JsonSerializer.SerializeToElement(store.MutateDrive(Pilot, 0, open, () => true));
            var token = result.GetProperty("link").GetString()!;
            Assert.That(store.ReadDrive(Bystander, 0, token).Credits, Is.EqualTo(new[] { work }));
            store.MutateDrive(Pilot, 0, open with { Enabled = false }, () => true);
            Assert.Throws<ArgumentException>(() => store.ReadDrive(Bystander, photo, token));

            artwork.Hide(work.Work, work.Hash);
            Assert.That(Assert.Throws<ArgumentException>(() => store.ReadDrive(Pilot, photo))?.Message, Is.EqualTo("media_unavailable"));
            var list = JsonSerializer.SerializeToElement(store.ListDrive(Pilot, 0, 0, 0));
            Assert.That(list.GetProperty("used").GetInt64(), Is.EqualTo(3));
            return true;
        });
    }

    [Test]
    public async Task CloudNoteLimitFollowsTheCharacterAndRetainsReadAndEditAfterDowngrade()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            Assert.That(new[] { store.DriveNoteLimit(0), store.DriveNoteLimit(1), store.DriveNoteLimit(2),
                store.DriveNoteLimit(3), store.DriveNoteLimit(4) }, Is.EqualTo(new[] { 5, 10, 30, 100, 250 }));
            long note = 0;
            for (var index = 0; index < 6; index++)
                note = Write(store, Pilot, "note", Encoding.UTF8.GetBytes("Original"), tier: 1);

            Assert.That(Assert.Throws<ArgumentException>(() => Write(store, Pilot, "note", []))?.Message, Is.EqualTo("drive_note_limit"));
            Assert.That(Write(store, Pilot, "document", [1]), Is.GreaterThan(note));
            Write(store, Pilot, "video", new byte[8 * 1024 * 1024], tier: 1);

            var renamed = new SiteRequest("drive_text", Id: note, Title: "Changed", Kind: "note", Text: "Revised text");
            store.StoreDriveText(Pilot, "Pilot", 0, renamed, () => true);
            Assert.That(store.ReadDrive(Pilot, note).Entry.Name, Is.EqualTo("Changed"));
            Assert.That(LagoonSitesStore.DecodeDriveText(store.ReadDrive(Pilot, note).Bytes), Is.EqualTo("Revised text"));

            var other = Pilot with { Profile = 2 };
            Assert.That(Write(store, other, "note", [1]), Is.GreaterThan(note));
            Assert.Throws<ArgumentException>(() => store.ReadDrive(other, note));
            return true;
        });
    }

    [Test]
    public async Task WidgetLimitsUseRulesAndRetainedSlotsRemainEditableAfterDowngrade()
    {
        using var store = new LagoonSitesStore(":memory:")
        {
            Plans = new LagoonPlans("""{"desktop_widgets":[2,3,5,8,12],"drive_notes":[1,2,3,4,5]}"""),
        };
        await store.Run(() =>
        {
            Assert.That(new[] { store.DriveWidgetLimit(0), store.DriveWidgetLimit(1), store.DriveWidgetLimit(2),
                store.DriveWidgetLimit(3), store.DriveWidgetLimit(4) }, Is.EqualTo(new[] { 2, 3, 5, 8, 12 }));
            Assert.That(store.DriveNoteLimit(4), Is.EqualTo(5));

            var original = new[] { new DriveWidget(1, "clock"), new DriveWidget(2, "clock"), new DriveWidget(3, "gallery") };
            SiteRequest Save(DriveWidget[] slots, long version = 0) =>
                new("drive_settings_save", Text: JsonSerializer.Serialize(slots), Version: version);
            var upgraded = store.SetDriveDesktop(Pilot, 1, Save(original), () => true);
            Assert.That(upgraded.Layout, Is.EqualTo(original));
            Assert.That(store.DriveDesktop(Pilot, 0).Layout, Is.EqualTo(original));
            Assert.That(store.DriveDesktop(Pilot with { Profile = 2 }, 1).Layout, Is.Empty);

            DriveWidget[] revised = [original[0], original[1], original[2] with { Kind = "calendar" }];
            var downgraded = store.SetDriveDesktop(Pilot, 0, Save(revised, upgraded.Version), () => true);
            Assert.That(downgraded.Layout, Is.EqualTo(revised));
            Assert.That(downgraded.Limit, Is.EqualTo(2));
            revised[2] = new DriveWidget(4, "notes");
            Assert.That(Assert.Throws<ArgumentException>(() =>
                    store.SetDriveDesktop(Pilot, 0, Save(revised, downgraded.Version), () => true))?.Message,
                Is.EqualTo("drive_widget_limit"));
            Assert.That(Assert.Throws<ArgumentException>(() =>
                    store.SetDriveDesktop(Pilot, 0, Save(revised, upgraded.Version), () => true))?.Message,
                Is.EqualTo("drive_stale"));
            var reduced = store.SetDriveDesktop(Pilot, 0, Save([original[0]], downgraded.Version), () => true);
            Assert.That(store.SetDriveDesktop(Pilot, 0,
                Save([original[0], new DriveWidget(5, "notes")], reduced.Version), () => true).Layout.Length, Is.EqualTo(2));
            return true;
        });
    }

    [Test]
    public async Task WidgetFeedStopsIncludingPrivateAndModeratedTwinkerPosts()
    {
        using var store = new LagoonSitesStore(":memory:");
        var actor = new SiteActor(Pilot.User.ToString("D"), "Pilot", "Pilot");
        var account = await store.Authenticate(12, "register", "pilot", "Fixture password only", "", actor);
        await store.Run(() =>
        {
            void WriteTwinker(SiteRequest req) => store.Social(req, account, actor, TwinkerImages.Empty, []);
            JsonElement Feed() => JsonSerializer.SerializeToElement(store.DriveWidgetTwinker());
            WriteTwinker(new SiteRequest("post", Site: 12, Text: "Public publication"));
            var post = Feed()[0].GetProperty("id").GetInt64();
            Assert.That(Feed()[0].GetProperty("title").GetString(), Is.EqualTo("Public publication"));

            WriteTwinker(new SiteRequest("privacy", Site: 12, Enabled: true));
            Assert.That(Feed().GetArrayLength(), Is.Zero);
            WriteTwinker(new SiteRequest("privacy", Site: 12, Enabled: false));
            Assert.That(Feed().GetArrayLength(), Is.EqualTo(1));
            store.Moderate(new SiteRequest("hide", Site: 12, Id: post, Text: "Moderation fixture"), "moderator", false);
            Assert.That(Feed().GetArrayLength(), Is.Zero);
            return true;
        });
    }

    private static void BuyPrint(LagoonSitesStore store, DriveOwner owner)
    {
        var actor = new SiteActor(owner.User.ToString("D"), "Pilot", "Pilot");
        store.Workshop(actor, owner.Profile, new SiteRequest("buy", Kind: "photo",
            Units: store.Plans.Price("photo"), Nonce: Guid.NewGuid().ToString("N")));
    }

    private static long PrintCredits(LagoonSitesStore store, DriveOwner owner) =>
        JsonSerializer.SerializeToElement(store.DrivePrintCredits(owner)).GetProperty("photo").GetInt64();

    [Test]
    public async Task PrintingConsumesOneCreditAndRetriesDoNotDuplicateDelivery()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            BuyPrint(store, Pilot);
            var first = new DrivePrintTicket(Pilot, Guid.NewGuid(), Guid.NewGuid());
            Assert.That(store.ReserveDrivePrint(first, "photo", () => true), Is.True);
            Assert.That(PrintCredits(store, Pilot), Is.Zero);
            Assert.Throws<ArgumentException>(() => store.ReserveDrivePrint(first, "photo", () => true));
            store.RefundDrivePrint(first);
            store.RefundDrivePrint(first);
            Assert.That(PrintCredits(store, Pilot), Is.EqualTo(1));
            Assert.That(store.CompleteDrivePrint(first), Is.False);

            var final = first with { Attempt = Guid.NewGuid() };
            Assert.That(store.ReserveDrivePrint(final, "photo", () => true), Is.True);
            store.RefundDrivePrint(first);
            Assert.That(store.CompleteDrivePrint(first), Is.False);
            Assert.That(store.CompleteDrivePrint(final), Is.True);
            Assert.That(store.CompleteDrivePrint(final), Is.True);
            Assert.That(store.ReserveDrivePrint(final with { Attempt = Guid.NewGuid() }, "photo", () => true), Is.False);
            store.RefundDrivePrint(final);
            Assert.That(PrintCredits(store, Pilot), Is.Zero);
            Assert.That(Assert.Throws<ArgumentException>(() => store.ReserveDrivePrint(
                new DrivePrintTicket(Pilot, Guid.NewGuid(), Guid.NewGuid()), "photo", () => true))?.Message,
                Is.EqualTo("drive_print_credit"));
            return true;
        });
    }

    [Test]
    public async Task RestartReturnsIncompletePrintAndRejectsItsOldPhysicalStamp()
    {
        var folder = Directory.CreateTempSubdirectory("lagoon-print-restart-");
        try
        {
            var path = Path.Combine(folder.FullName, "sites.db");
            var interrupted = new DrivePrintTicket(Pilot, Guid.NewGuid(), Guid.NewGuid());
            var printed = new DrivePrintTicket(Pilot, Guid.NewGuid(), Guid.NewGuid());
            var retried = interrupted with { Attempt = Guid.NewGuid() };

            using (var first = new LagoonSitesStore(path))
                await first.Run(() =>
                {
                    BuyPrint(first, Pilot);
                    BuyPrint(first, Pilot);
                    Assert.That(first.ReserveDrivePrint(interrupted, "photo", () => true), Is.True);
                    Assert.That(first.ReserveDrivePrint(printed, "photo", () => true), Is.True);
                    Assert.That(first.CompleteDrivePrint(printed), Is.True);
                    Assert.That(first.ReadDrivePrintState(interrupted), Is.EqualTo(DrivePrintState.Reserved));
                    Assert.That(PrintCredits(first, Pilot), Is.Zero);
                    return true;
                });

            using (var restarted = new LagoonSitesStore(path))
                await restarted.Run(() =>
                {
                    Assert.That(PrintCredits(restarted, Pilot), Is.EqualTo(1));
                    Assert.That(restarted.ReadDrivePrintState(printed), Is.EqualTo(DrivePrintState.Delivered));
                    Assert.That(restarted.DrivePrintIsReplay(Pilot, "photo", printed.Nonce), Is.True);
                    Assert.That(restarted.ReadDrivePrintState(interrupted), Is.EqualTo(DrivePrintState.Missing));
                    Assert.That(restarted.ReserveDrivePrint(retried, "photo", () => true), Is.True);

                    // A persisted paper from the interrupted run has the old
                    // stamp even if its owner retries the original nonce.
                    Assert.That(restarted.CompleteDrivePrint(interrupted), Is.False);
                    restarted.RefundDrivePrint(interrupted);
                    Assert.That(restarted.CompleteDrivePrint(retried), Is.True);
                    Assert.That(PrintCredits(restarted, Pilot), Is.Zero);
                    return true;
                });

            using var final = new LagoonSitesStore(path);
            await final.Run(() =>
            {
                Assert.That(PrintCredits(final, Pilot), Is.Zero);
                Assert.That(final.ReadDrivePrintState(printed), Is.EqualTo(DrivePrintState.Delivered));
                Assert.That(final.ReadDrivePrintState(retried), Is.EqualTo(DrivePrintState.Delivered));
                Assert.That(final.ReadDrivePrintState(interrupted), Is.EqualTo(DrivePrintState.Missing));
                return true;
            });
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task CharacterChangesRollBackTheWriteAndFoldersRejectCycles()
    {
        using var store = new LagoonSitesStore(":memory:");
        await store.Run(() =>
        {
            var checks = 0;
            Assert.Throws<ArgumentException>(() => Write(store, Pilot, "document", Encoding.UTF8.GetBytes("private"),
                allowed: () => ++checks == 1));
            var root = JsonSerializer.SerializeToElement(store.ListDrive(Pilot, 0, 0, 0));
            Assert.That(root.GetProperty("entries").GetArrayLength(), Is.Zero);
            Assert.That(root.GetProperty("used").GetInt64(), Is.Zero);
            var folder = Write(store, Pilot, "folder", []);
            var child = Write(store, Pilot, "folder", [], parent: folder);
            Assert.Throws<ArgumentException>(() =>
                store.MutateDrive(Pilot, 0, new SiteRequest("drive_move", Id: folder, Before: child), () => true));
            Assert.Throws<ArgumentException>(() =>
                store.MutateDrive(Pilot, 0, new SiteRequest("drive_delete", Id: folder), () => true));
            return true;
        });
    }
}

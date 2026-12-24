using System.Linq;
using System.IO;
using System.Security.Cryptography;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.Art;
using Content.Shared.Examine;
using Content.Shared.Interaction.Events;
using Robust.Shared.Containers;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Content.Server._DeepLagoon.Art;

[RegisterComponent]
public sealed partial class ArtPhotoPrintComponent : Component
{
    [DataField] public List<Guid> Works = new();
    [DataField] public List<string> Hashes = new();
    [DataField] public string Credit = "";
    [DataField] public Guid PrintOwner;
    [DataField] public int PrintProfile;
    [DataField] public Guid PrintNonce;
    [DataField] public Guid PrintAttempt;
    public bool PrintAuthorized;
    public bool PrintStaged;

    internal DrivePrintTicket? Ticket =>
        PrintOwner == Guid.Empty && PrintProfile == 0 && PrintNonce == Guid.Empty && PrintAttempt == Guid.Empty
            ? null
            : new DrivePrintTicket(new DriveOwner(PrintOwner, PrintProfile), PrintNonce, PrintAttempt);
}

public sealed partial class ArtSystem
{
    private readonly HashSet<EntityUid> _pendingPrints = new();
    private readonly HashSet<EntityUid> _pendingPrintReceipts = new();
    private readonly Queue<EntityUid> _printReceiptQueue = new();
    private readonly Dictionary<DrivePrintTicket, EntityUid> _activePrintReceipts = new();
    private TimeSpan _nextPrintReceiptCheck;
    private bool _checkingPrintReceipt;

    internal sealed record PrintPixels(string Preview, string Hash);

    internal static PrintPixels RenderPrint(byte[] bytes)
    {
        using var source = Image.Load<Rgba32>(new DecoderOptions { MaxFrames = 1, SkipMetadata = true }, bytes);
        if (source.Width is <= 0 or > 1024 || source.Height is <= 0 or > 1024)
            throw new ArgumentException("invalid_photo");
        var size = ArtLimits.ThumbnailSize;
        source.Mutate(context => context.Resize(new ResizeOptions { Size = new Size(size, size), Mode = ResizeMode.Max }));
        using var preview = new Image<Rgba32>(size, size);
        preview.Mutate(context => context.DrawImage(source, new Point((size - source.Width) / 2, (size - source.Height) / 2), 1f));
        using var output = new MemoryStream();
        preview.SaveAsPng(output);
        var data = output.ToArray();
        return new PrintPixels(Convert.ToBase64String(data), Convert.ToHexString(SHA256.HashData(data)));
    }

    internal void FillPhotoPrint(EntityUid uid, PrintPixels pixels, string title, string name, ArtworkCredit[] credits,
        DrivePrintTicket ticket)
    {
        var paper = Comp<ArtPhotoPrintComponent>(uid);
        paper.Works = credits.Select(credit => credit.Work).ToList();
        paper.Hashes = credits.Select(credit => credit.Hash).ToList();
        paper.Credit = string.Join("; ", credits.Select(credit => $"{credit.Title} — {credit.Author}"));
        paper.PrintOwner = ticket.Owner.User;
        paper.PrintProfile = ticket.Owner.Profile;
        paper.PrintNonce = ticket.Nonce;
        paper.PrintAttempt = ticket.Attempt;
        paper.PrintStaged = true;
        var canvas = Comp<ArtCanvasComponent>(uid);
        canvas.Title = title;
        canvas.SavedPreview = pixels.Preview;
        canvas.RevisionHash = pixels.Hash;
        canvas.AuthorName = credits.Length == 0 ? name : string.Join(", ", credits.Select(credit => credit.Author).Distinct());
        EntityManager.System<MetaDataSystem>().SetEntityName(uid, $"{Name(uid)} · {title}");
        SetPreview(uid, "");
    }

    internal bool ActivatePhotoPrint(EntityUid uid, DrivePrintTicket ticket)
    {
        if (!TryComp<ArtPhotoPrintComponent>(uid, out var print) || print.Ticket != ticket ||
            !TryComp<ArtCanvasComponent>(uid, out var canvas))
            return false;
        if (_activePrintReceipts.TryGetValue(ticket, out var previous) && previous != uid && !TerminatingOrDeleted(previous))
            return false;
        _activePrintReceipts[ticket] = uid;
        print.PrintAuthorized = true;
        print.PrintStaged = false;
        if (PrintVisible(uid))
            SetPrintPreview(uid, canvas.SavedPreview);
        else if (!EntityManager.System<DigitalCameraSystem>().PrintVisibilityReady)
            _pendingPrints.Add(uid);
        return true;
    }

    internal void RevokePrintReceipt(DrivePrintTicket ticket)
    {
        if (_activePrintReceipts.Remove(ticket, out var print) && !TerminatingOrDeleted(print))
            DiscardUnconfirmedPrint(print);
    }

    private static bool CanUsePrint(ArtPhotoPrintComponent print) =>
        print.Ticket == null || print.PrintAuthorized;

    internal bool PrintVisible(EntityUid uid)
    {
        if (!TryComp<ArtPhotoPrintComponent>(uid, out var print))
            return true;
        if (!CanUsePrint(print))
            return false;
        if (print.Works.Count == 0)
            return true;
        if (print.Works.Count != print.Hashes.Count || print.Works.Count > ArtworkCredits.MaxSources)
            return false;
        var media = EntityManager.System<DigitalCameraSystem>();
        for (var index = 0; index < print.Works.Count; index++)
            if (!media.VisiblePrintWork(print.Works[index], print.Hashes[index]))
                return false;
        return true;
    }

    private void InitPrints()
    {
        SubscribeLocalEvent<ArtPhotoPrintComponent, MapInitEvent>((uid, print, _) =>
        {
            if (print.PrintStaged)
                return;
            if (print.Ticket != null)
                QueuePrintReceiptCheck(uid);
            else if (print.Works.Count > 0)
            {
                _pendingPrints.Add(uid);
                SetPrintPreview(uid, "");
            }
        });
        SubscribeLocalEvent<ArtPhotoPrintComponent, ComponentStartup>((uid, print, _) =>
        {
            if (print.Ticket != null && !print.PrintStaged)
                QueuePrintReceiptCheck(uid);
        });
        SubscribeLocalEvent<ArtPhotoPrintComponent, ComponentShutdown>((uid, print, _) =>
        {
            _pendingPrints.Remove(uid);
            _pendingPrintReceipts.Remove(uid);
            if (print.Ticket is { } ticket && _activePrintReceipts.GetValueOrDefault(ticket) == uid)
                _activePrintReceipts.Remove(ticket);
        });
        SubscribeLocalEvent<ArtPhotoPrintComponent, GettingInteractedWithAttemptEvent>(
            (Entity<ArtPhotoPrintComponent> print, ref GettingInteractedWithAttemptEvent args) =>
            {
                if (!CanUsePrint(print.Comp))
                    args.Cancelled = true;
            });
        SubscribeLocalEvent<ArtPhotoPrintComponent, GettingUsedAttemptEvent>((_, print, args) =>
        {
            if (!CanUsePrint(print))
                args.Cancel();
        });
        SubscribeLocalEvent<ArtPhotoPrintComponent, ExaminedEvent>((uid, print, args) =>
        {
            if (print.Credit.Length != 0 && PrintVisible(uid))
                args.PushText(print.Credit);
        });
    }

    private void RefreshPrints()
    {
        var media = EntityManager.System<DigitalCameraSystem>();
        media.RetryPendingPrintSettlements();
        if (!_checkingPrintReceipt && _timing.RealTime >= _nextPrintReceiptCheck)
        {
            while (_printReceiptQueue.TryDequeue(out var pending))
            {
                if (!_pendingPrintReceipts.Remove(pending))
                    continue;
                CheckRestoredPrint(media, pending);
                break;
            }
        }
        if (_pendingPrints.Count == 0 || !media.PrintVisibilityReady)
            return;
        foreach (var uid in _pendingPrints)
        {
            if (!TryComp<ArtCanvasComponent>(uid, out var canvas))
                continue;
            if (PrintVisible(uid))
                SetPrintPreview(uid, canvas.SavedPreview);
            else
                ClearRemovedCanvas(uid, canvas);
        }
        _pendingPrints.Clear();
    }

    private void QueuePrintReceiptCheck(EntityUid uid)
    {
        if (_pendingPrintReceipts.Add(uid))
            _printReceiptQueue.Enqueue(uid);
        SetPrintPreview(uid, "");
    }

    private async void CheckRestoredPrint(DigitalCameraSystem media, EntityUid uid)
    {
        if (!TryComp<ArtPhotoPrintComponent>(uid, out var print) || print.Ticket is not { } ticket)
            return;

        _checkingPrintReceipt = true;
        try
        {
            var receipt = await media.CheckPrintReceipt(ticket);
            if (receipt == DrivePrintState.Reserved && !TerminatingOrDeleted(uid))
            {
                // A save loaded in the same process may contain a print whose
                // acknowledgement is still running. Startup already refunds
                // all reservations left behind by a previous process.
                _nextPrintReceiptCheck = _timing.RealTime + TimeSpan.FromSeconds(1);
                QueuePrintReceiptCheck(uid);
                return;
            }
            if (!TerminatingOrDeleted(uid) && (receipt != DrivePrintState.Delivered || !ActivatePhotoPrint(uid, ticket)))
                DiscardUnconfirmedPrint(uid);
        }
        catch (Exception ex)
        {
            // An unavailable database doesn't make a valid saved print
            // counterfeit. Leave it unavailable until we can confirm it.
            if (!TerminatingOrDeleted(uid))
                QueuePrintReceiptCheck(uid);
            _nextPrintReceiptCheck = _timing.RealTime + TimeSpan.FromSeconds(5);
            Log.Warning($"Lagoon print receipt check failed ({ex.GetType().Name}).");
        }
        finally
        {
            _checkingPrintReceipt = false;
        }
    }

    private void DiscardUnconfirmedPrint(EntityUid uid)
    {
        if (TryComp<ArtPhotoPrintComponent>(uid, out var print))
            print.PrintAuthorized = false;
        SetPrintPreview(uid, "");
        QueueDel(uid);
    }

    private void SetPrintPreview(EntityUid uid, string preview)
    {
        SetPreview(uid, preview);
        if (_containers.TryGetContainingContainer(uid, out var container) && HasComp<ArtFrameComponent>(container.Owner))
            SetFramedPreview(container.Owner, uid, preview);
    }

    private void SetFramedPreview(EntityUid frame, EntityUid canvas, string preview)
    {
        if (TryComp<ArtDisplayComponent>(frame, out var frameDisplay) &&
            TryComp<ArtDisplayComponent>(canvas, out var canvasDisplay))
        {
            frameDisplay.DrawingSize = canvasDisplay.DrawingSize;
            Dirty(frame, frameDisplay);
        }
        SetPreview(frame, preview);
    }

    private bool PrintedSource(EntityUid uid, Guid work, string hash)
    {
        if (!TryComp<ArtPhotoPrintComponent>(uid, out var print))
            return false;
        for (var index = 0; index < Math.Min(print.Works.Count, print.Hashes.Count); index++)
            if (print.Works[index] == work && print.Hashes[index] == hash)
                return true;
        return false;
    }
}

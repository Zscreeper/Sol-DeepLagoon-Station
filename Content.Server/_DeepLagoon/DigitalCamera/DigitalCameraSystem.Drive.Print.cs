using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.Art;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared.Database;
using Robust.Shared.Map;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private readonly SemaphoreSlim _drivePrintCodecs = new(2);
    private readonly Dictionary<DrivePrintTicket, bool> _pendingPrintSettlements = new();
    private TimeSpan _nextPrintSettlement;
    private bool _settlingPrints;

    internal Task<DrivePrintState> CheckPrintReceipt(DrivePrintTicket ticket)
    {
        var store = Sites;
        return store.Run(() => store.ReadDrivePrintState(ticket));
    }

    internal async void RetryPendingPrintSettlements()
    {
        if (_siteShutdown || _settlingPrints || _pendingPrintSettlements.Count == 0 ||
            _timing.RealTime < _nextPrintSettlement)
            return;
        _settlingPrints = true;
        _nextPrintSettlement = _timing.RealTime + TimeSpan.FromSeconds(5);
        try
        {
            var pending = _pendingPrintSettlements.Take(8).ToArray();
            var store = Sites;
            var rejected = await store.Run(() =>
            {
                var invalid = new HashSet<DrivePrintTicket>();
                foreach (var (ticket, issued) in pending)
                {
                    if (issued)
                    {
                        if (!store.CompleteDrivePrint(ticket))
                            invalid.Add(ticket);
                    }
                    else
                        store.RefundDrivePrint(ticket);
                }
                return invalid;
            });
            foreach (var (ticket, _) in pending)
            {
                _pendingPrintSettlements.Remove(ticket);
                if (rejected.Contains(ticket))
                    EntityManager.System<ArtSystem>().RevokePrintReceipt(ticket);
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"Lagoon print settlement retry failed ({ex.GetType().Name}).");
        }
        finally
        {
            _settlingPrints = false;
        }
    }

    private async Task<object> PrintDriveFile(EntityUid device, UiSession session, DriveOwner owner, string author,
        SiteRequest cmd, Func<bool> current, Func<bool> alive)
    {
        if (cmd.Kind is not ("photo" or "poster") || !Guid.TryParseExact(cmd.Nonce, "N", out var nonce) ||
            nonce == Guid.Empty || (cmd.Id > 0) == (cmd.File > 0) || !current())
            throw SiteRequest.Invalid();
        var store = Sites;
        if (await store.Run(() => store.DrivePrintIsReplay(owner, cmd.Kind, nonce)))
            return new { ok = true, repeated = true };
        if (!_drivePrintCodecs.Wait(0))
            throw new ArgumentException("busy");

        EntityUid? paper = null;
        var ticket = new DrivePrintTicket(owner, nonce, Guid.NewGuid());
        var attempted = false;
        var issued = false;
        try
        {
            byte[] jpeg;
            ArtworkCredit[] credits;
            string title;
            if (cmd.Id > 0)
            {
                var source = await store.Run(() => store.ReadDrive(owner, cmd.Id));
                if (!source.Entry.Owned || source.Entry.Kind is not ("photo" or "wallpaper"))
                    throw new ArgumentException("forbidden");
                jpeg = source.Bytes;
                credits = source.Credits;
                title = source.Entry.Name;
            }
            else
            {
                if (!TryGetMedia(device, cmd.File, out var item) || item.Video)
                    throw new ArgumentException("not_found");
                jpeg = item.Bytes;
                credits = item.HasArtworkCredits ? ArtworkCredits.Read(jpeg) : [];
                title = credits.Length == 0 ? $"IMG_{cmd.File:0000}" : credits[0].Title;
            }

            var pixels = await Task.Run(() => ArtSystem.RenderPrint(jpeg));
            if (!current() || IsRemovedArtwork(jpeg))
                throw new ArgumentException("media_unavailable");

            attempted = true;
            if (!await store.Run(() => store.ReserveDrivePrint(ticket, cmd.Kind, alive)))
            {
                attempted = false;
                return new { ok = true, repeated = true };
            }
            if (!current() || IsRemovedArtwork(jpeg) || TerminatingOrDeleted(device))
                throw new ArgumentException("media_unavailable");

            // A reservation is refundable until the stamped print is placed
            // and usable in the world. Map saves without a completed receipt
            // cannot resurrect it after restart or validate a later retry.
            paper = Spawn(cmd.Kind == "poster" ? "DLLagoonPhotoPoster" : "DLLagoonPhotoPrint", MapCoordinates.Nullspace);
            var art = EntityManager.System<ArtSystem>();
            art.FillPhotoPrint(paper.Value, pixels, title, author, credits, ticket);
            _transform.SetCoordinates(paper.Value, Transform(device).Coordinates);
            if (TerminatingOrDeleted(paper.Value) || Transform(paper.Value).MapUid == null ||
                IsRemovedArtwork(jpeg) || !art.ActivatePhotoPrint(paper.Value, ticket))
                throw new ArgumentException("media_unavailable");

            issued = true;
            try
            {
                _hands.TryPickupAnyHand(session.Actor, paper.Value);
            }
            catch (Exception ex)
            {
                Log.Warning($"Lagoon print remains by the printer ({ex.GetType().Name}).");
            }

            bool completed;
            try
            {
                completed = await store.Run(() => store.CompleteDrivePrint(ticket));
            }
            catch (Exception ex)
            {
                // A failed acknowledgement may still have committed. Keep
                // the one live copy and retry its exact stamp, never refund
                // or spawn again while the acknowledgement is uncertain.
                _pendingPrintSettlements[ticket] = true;
                Log.Warning($"Lagoon print acknowledgement deferred ({ex.GetType().Name}).");
                throw new ArgumentException("drive_print_pending");
            }
            if (!completed)
            {
                art.RevokePrintReceipt(ticket);
                throw new ArgumentException("media_unavailable");
            }
            _adminLog.Add(LogType.Action, LogImpact.Low,
                $"Lagoon OS {cmd.Kind} printed by {ToPrettyString(session.Actor):user} on {ToPrettyString(device):device}");
            return await store.Run(() => store.DrivePrintCredits(owner));
        }
        finally
        {
            _drivePrintCodecs.Release();
            if (!issued && paper is { } pending && !TerminatingOrDeleted(pending))
                QueueDel(pending);
            if (!issued && attempted)
            {
                try
                {
                    await store.Run(() => { store.RefundDrivePrint(ticket); return true; });
                }
                catch (Exception ex)
                {
                    _pendingPrintSettlements[ticket] = false;
                    Log.Warning($"Lagoon print refund deferred ({ex.GetType().Name}).");
                }
            }
        }
    }
}

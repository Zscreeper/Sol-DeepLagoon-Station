using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.CrashRecovery;
using Content.Server._NF.Market.Components;
using Content.Server.Cargo.Components;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Cargo.Components;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.PersonalStorage;

public sealed partial class PersonalStorageSystem
{
    private sealed class PurchaseNote(string scope, Guid run, Guid user, Guid product, EntityUid source)
    {
        public readonly string Scope = scope;
        public readonly Guid Run = run, User = user, Product = product;
        public readonly EntityUid Source = source;
        public Task? Commit;
        public TimeSpan RetryAt;
    }
    private readonly Dictionary<Guid, PurchaseNote> _purchaseNotes = new();
    private readonly Dictionary<Guid, EntityUid> _spawnCandidates = new();
    private readonly HashSet<(Guid User, Guid Run)> _issuedVouchers = new();
    private readonly HashSet<Guid> _issuingVouchers = new();
    private readonly Dictionary<Guid, TimeSpan> _voucherRetryAfter = new();

    private void InitializePurchasesAndVouchers()
    {
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(ev => _spawnCandidates[ev.Player.UserId.UserId] = ev.Mob);
        SubscribeLocalEvent<PersonalStorageVoucherComponent, AfterInteractEvent>(OnVoucherUse);
    }

    /// <summary>Called by the ordinary cargo/market delivery binder, after its existing bank receipt.</summary>
    public void RecordPurchasedBox(EntityUid bundle, string scope, Guid run, Guid user, Guid product)
    {
        if (!HasComp<PersonalStoragePurchaseBundleComponent>(bundle)) return;
        _purchaseNotes.TryAdd(product, new(scope, run, user, product, bundle));
    }

    private void UpdatePurchaseNotes()
    {
        foreach (var note in _purchaseNotes.Values.Take(4).ToArray())
        {
            if (_recovery.RunIdentity != note.Run) { _purchaseNotes.Remove(note.Product); continue; }
            if (note.Commit == null)
            {
                if (_timing.RealTime < note.RetryAt) continue;
                note.Commit = _db.RecordPaidPersonalStorageBoxAsync(note.Scope, note.Run, note.User, note.Product);
            }
            if (!note.Commit.IsCompleted) continue;
            try
            {
                note.Commit.GetAwaiter().GetResult();
                if (!TerminatingOrDeleted(note.Source)) _recovery.Persisted([note.Source]);
                _purchaseNotes.Remove(note.Product);
            }
            catch (Exception error)
            {
                note.Commit = null; note.RetryAt = _timing.RealTime + TimeSpan.FromSeconds(5);
                Log.Warning($"Box purchase {note.Product} registration pending: {error.Message}");
            }
        }
        foreach (var (user, actor) in _spawnCandidates.Take(4).ToArray())
        {
            if (TerminatingOrDeleted(actor)) { _spawnCandidates.Remove(user); continue; }
            if (!Available || !_recovery.CanPublishDelivery(actor) || !TryComp<RecoveryBodyComponent>(actor, out _) || _voucherRetryAfter.GetValueOrDefault(user) > _timing.RealTime) continue;
            if (_issuingVouchers.Add(user)) _ = IssueCrashVoucher(actor, user);
        }
    }

    private async Task IssueCrashVoucher(EntityUid actor, Guid user)
    {
        var run = _recovery.RunIdentity;
        try
        {
            if (_issuedVouchers.Contains((user, run))) { _spawnCandidates.Remove(user); return; }
            var account = await _db.GetPersonalStorageAsync(_cfg.GetCVar(RecoveryCVars.Scope), run, user);
            if (!Available || _recovery.RunIdentity != run || !_recovery.CanPublishDelivery(actor)) return;
            if (account.CrashVoucher && account.BoxDelivery != Guid.Empty && (_recovery.InsuranceEnabled || account.TransactionBoxPending))
            {
                var voucher = Spawn("DLPersonalStorageCrashVoucher", Transform(actor).Coordinates);
                var component = Comp<PersonalStorageVoucherComponent>(voucher);
                component.User = user; component.Run = run; component.Claim = account.BoxDelivery;
                _popup.PopupEntity(Loc.GetString("dl-storage-crash-voucher-issued"), actor, actor);
            }
            _issuedVouchers.Add((user, run)); _spawnCandidates.Remove(user);
        }
        catch (Exception error)
        {
            _voucherRetryAfter[user] = _timing.RealTime + TimeSpan.FromSeconds(5);
            Log.Warning($"Storage crash voucher pending for {user}: {error.Message}");
        }
        finally { _issuingVouchers.Remove(user); }
    }

    private void OnVoucherUse(EntityUid uid, PersonalStorageVoucherComponent component, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target ||
            (!HasComp<MarketConsoleComponent>(target) && !HasComp<CargoOrderConsoleComponent>(target)) ||
            GetContext(target, args.User, requireTerminal: false) is not { } context) return;
        args.Handled = true;
        if (component.User != context.User || component.Run != context.Run || component.Claim == Guid.Empty)
        { Notice(context, "dl-storage-invalid-voucher"); return; }
        Start(context, Guid.NewGuid(), work => RedeemBox(work, uid, component.Claim));
    }

    private IEnumerable<bool> RedeemBox(Work work, EntityUid voucher, Guid claim)
    {
        var accountRead = _db.GetPersonalStorageAsync(work.Context.Scope, work.Context.Run, work.Context.User);
        work.Waiting = accountRead; yield return true;
        if (!_recovery.InsuranceEnabled && !accountRead.GetAwaiter().GetResult().TransactionBoxPending)
            throw new InvalidOperationException("storage_invalid_voucher");
        work.Original = Transform(work.Context.Console).Coordinates;
        var staging = Stage(work);
        var bundle = Spawn("DLPersonalStorageUpgradeBundle", new EntityCoordinates(staging, 0, 0));
        work.Source = bundle;
        // Fixed trusted kit; initialize while paused before consuming the only voucher.
        _maps.InitializeMap(staging, unpause: false);
        var removal = _recovery.ConsumedItems([voucher]) ?? throw new InvalidOperationException("storage_run_closed");
        while (!work.Committed)
        {
            if (work.CancelRequested || !StillValid(work.Context) || TerminatingOrDeleted(voucher))
                throw new InvalidOperationException("storage_invalid_voucher");
            var commit = _db.ClaimPersonalStorageBoxAsync(work.Context.Scope, work.Context.Run, work.Context.User,
                claim, removal, delivery: work.Request);
            work.Waiting = commit; yield return true;
            Exception? failure = null;
            try { commit.GetAwaiter().GetResult(); work.Committed = true; }
            catch (Exception error) { failure = error; }
            if (failure is InvalidOperationException invalid && invalid.Message.StartsWith("storage_")) throw invalid;
            if (failure != null)
            {
                Log.Warning($"Box voucher acknowledgement pending: {failure.Message}");
                var retry = _timing.RealTime + TimeSpan.FromSeconds(2);
                while (_timing.RealTime < retry) yield return true;
            }
        }
        _recovery.Persisted([voucher]);
        if (!TerminatingOrDeleted(voucher)) Del(voucher);
        if (!work.CancelRequested)
        {
            ReleaseWithdrawal(work);
            if (work.Released) _recovery.BoxDeliveryPublished(claim, work.Context.User);
        }
    }
}

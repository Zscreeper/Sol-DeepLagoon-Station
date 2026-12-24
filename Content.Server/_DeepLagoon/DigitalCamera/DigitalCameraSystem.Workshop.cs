using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._DeepLagoon.Loadouts;
using Content.Shared.PDA;
using Content.Server._DeepLagoon.Currency;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    private TimeSpan _workshopDue;
    private bool _workshopRunning;
    private readonly Dictionary<Guid,(int Tier,TimeSpan Due)> _planObserved = new();
    private readonly HashSet<(Guid,string)> _planDebits = new();

    private void ObserveAccess(UiSession session) => ObserveAccess(session.Player);
    private void OnPlanRefresh(Robust.Shared.Player.ICommonSession player)
    {
        if (!_siteShutdown && _siteStore != null)
            ObserveAccess(player);
    }

    private void ObserveAccess(Robust.Shared.Player.ICommonSession player)
    {
        var user = player.UserId;
        var tier = _chatSupporters.GetProductTier(player);
        var now = _timing.RealTime;
        if (_planObserved.TryGetValue(user.UserId, out var previous) && previous.Tier == tier && previous.Due > now)
            return;
        var economy = EntityManager.System<LagoonEconomySystem>();
        var status = economy.Cached(user)?.State;
        // A transient cache miss during login must not erase the previous owner's active lease.
        if (status == null && tier == 0)
            return;
        var utc = DateTime.UtcNow;
        var seconds = tier == 0 ? 0 : 90L;
        if (status != null)
        {
            if (tier == status.PassTier && status.PassTier > status.ExternalTier)
                seconds = Math.Max(0, status.PassTicks / TimeSpan.TicksPerSecond - (long)(utc - status.PassAccountedAt).TotalSeconds);
            else if (tier == status.ExternalTier && status.ExternalExpiresAt is { } expires)
                seconds = Math.Max(0, (long)(expires - utc).TotalSeconds);
        }
        var uid = user.UserId.ToString();
        _planObserved[user.UserId] = (tier, now + TimeSpan.FromSeconds(30));
        var end = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds;
        // Avoid a durable write every 30 s for accounts without any purchased time.
        PushAccess(Sites, uid, tier, tier==0 ? 0 : end, (status?.SupportDurationTicks ?? 0) / TimeSpan.TicksPerSecond);
    }

    private async void PushAccess(LagoonSitesStore store, string uid, int tier, long end, long tenure)
    {
        try
        {
            await store.Run(() => { store.UpdateAccess(uid,tier,end,tenure); return true; });
        }
        catch (Exception e) { Log.Warning($"Lagoon rights refresh failed ({e.GetType().Name})."); }
    }

    private async void TickWorkshop(TimeSpan now)
    {
        if (_siteShutdown || _workshopRunning || now < _workshopDue)
            return;
        _workshopDue = now + TimeSpan.FromSeconds(15);
        _workshopRunning = true;
        try
        {
            foreach (var key in _planObserved.Where(kv => kv.Value.Due <= now).Select(kv => kv.Key).ToArray())
                _planObserved.Remove(key);
            foreach (var (_,session) in _sessions)
                if (session.NetworkConnected)
                    ObserveAccess(session);
            if (_siteStore is not { } store)
                return;
            var (changes,pageUpdates) = await store.Run(() =>
            {
                var stamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var updates = store.TickSocial(stamp);
                store.TickClubs(stamp);
                store.TickPageAliases(stamp);
                return (updates,store.TakePageGuestUpdates());
            });
            foreach (var update in changes)
                RefreshDLChatReaders(update);
            RefreshWorkshopPages(pageUpdates);

            // The wallet and LagoonNet have separate databases. Recover a crash between
            // debit and delivery from the immutable wallet operation, never by charging again.
            var orders = await store.Run(()=>store.UnfinishedOrders(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-90));
            foreach (var order in orders)
            {
                if (_siteShutdown) break;
                var user = Guid.Parse(order.User);
                if (!_planDebits.Add((user,order.Nonce))) continue;
                try
                {
                    var paid = await _sitesDatabase.HasLagoonDebitAsync(new Robust.Shared.Network.NetUserId(user),
                        "lagoonnet:"+order.Nonce,"lagoonnet:"+order.Sku+":"+order.Target,order.Price);
                    await store.Run(()=>
                    {
                        if (paid) store.RecoverOrder(order);
                        else store.CancelOrder(order.User,order.Nonce);
                        return true;
                    });
                }
                finally { _planDebits.Remove((user,order.Nonce)); }
            }
        }
        catch (Exception e) { Log.Error($"Lagoon schedule failed ({e.GetType().Name})."); }
        finally { _workshopRunning=false; }
    }

    // One idempotency key binds the debit to the *actual* user's wallet, server SKU and object.
    // Replaying the same receipt is safe at both the account database and the feature store.
    private async Task<bool> SpendPremium(EntityUid device, UiSession session, string sku, string nonce, string target)
    {
        if (!Guid.TryParseExact(nonce,"N",out var receipt) || receipt == Guid.Empty || target.Length > 120 ||
            !HasSiteAccess(device,session) || GuestProfile(session) <= 0)
            throw SiteRequest.Invalid();
        var user = session.Player.UserId;
        var pair = (user.UserId,receipt.ToString("N"));
        if (!_planDebits.Add(pair))
            throw new ArgumentException("busy");
        try
        {
            var price = Sites.Plans.Price(sku);
            await _sitesDatabase.AwardLagoonCoinsAsync(user, "lagoonnet:"+pair.Item2, -price,
                "lagoonnet:"+sku+":"+target);
            EntityManager.System<LagoonEconomySystem>().Refresh(session.Player);
            return true;
        }
        catch (InsufficientLagoonCoinsException) { return false; }
        catch (InvalidOperationException) { throw new ArgumentException("conflict"); }
        finally { _planDebits.Remove(pair); }
    }

    private async Task HandleWorkshop(EntityUid device, UiSession session, SiteRequest req)
    {
        var store = Sites;
        var epoch = session.SiteEpoch;
        var actor = CurrentActor(session);
        var profile = GuestProfile(session);
        if (profile <= 0)
            throw new ArgumentException("forbidden");
        var tube = _siteSessions.GetValueOrDefault((device,13));
        if (req.Action == "buy")
        {
            var price = store.Plans.Price(req.Kind);
            if (req.Units != price || !LagoonSitesStore.ValidProduct(req.Kind, req.Target))
                throw SiteRequest.Invalid();
            var required=await store.Run(()=>store.ReserveOrder(actor.Uid,req));
            if (session.SiteEpoch!=epoch || !HasSiteAccess(device,session) || GuestProfile(session)!=profile)
                throw new ArgumentException("offline");
            if (required && !await SpendPremium(device,session,req.Kind,req.Nonce,req.Target))
            {
                await store.Run(()=>{store.CancelOrder(actor.Uid,req.Nonce); return true;});
                ReplySite(device,session,req.Request,new { ok=false,error="balance" });
                return;
            }
        }
        if (req.Action is "tube_switch" or "tube_bind")
        {
            await SwitchWorkshopSource(device, session, req, tube);
            return;
        }
        EntityUid? paint = null;
        if (req.Action=="style" && req.Kind is "pda" or "laptop" or "camera")
        {
            if(req.Kind=="laptop" && HasComp<LagoonLaptopComponent>(device))
                paint=device;
            else if (_hands.TryGetActiveItem(session.Actor,out var held) &&
                (req.Kind=="camera" && HasComp<DigitalCameraComponent>(held) ||
                 req.Kind=="pda" && HasComp<PdaComponent>(held) ||
                 req.Kind=="laptop" && HasComp<LagoonLaptopComponent>(held)))
                paint=held;
            if(paint==null) throw new ArgumentException("not_ready");
        }
        var (result,pageUpdates) = await store.Run(() =>
        {
            if (req.Action != "buy" && (session.SiteEpoch != epoch || _siteShutdown))
                throw new ArgumentException("offline");
            var login = tube is { Revoked:false } && store.IsCurrent(tube.Account) ? tube.Account : null;
            var answer=store.Workshop(actor,profile,req,login);
            return (answer,store.TakePageGuestUpdates());
        });
        if (paint is { } item && !TerminatingOrDeleted(item) && session.SiteEpoch==epoch &&
            profile==GuestProfile(session) && HasSiteAccess(device,session) && (item==device || IsActiveHand(session.Actor,item)))
        {
            var color = await store.Run(()=>store.SelectedStyle(actor.Uid,profile,req.Kind));
            if (HasSiteAccess(device,session) && !TerminatingOrDeleted(item) && (item==device || IsActiveHand(session.Actor,item)))
            {
                string[] palette = ["#6bcdee","#eb97ff","#9df9ff","#ffdb76","#a8a2ff","#ff978b",
                    "#c498b3","#7bf8c4","#8abaff","#ffb976","#d0edff","#fb8578"];
                EnsureComp<PersonalLoadoutVisualsComponent>(item);
                EnsureComp<AppearanceComponent>(item);
                _appearance.SetData(item,PersonalLoadoutVisuals.Color,color<0 ? Color.White : Color.FromHex(palette[color]));
            }
        }
        RefreshWorkshopPages(pageUpdates);
        if (session.SiteEpoch == epoch && profile == GuestProfile(session) &&
            (!req.Action.StartsWith("tube_",StringComparison.Ordinal) || CurrentTubeUser(device,session,tube,epoch)))
            ReplySite(device,session,req.Request,result);
    }

    private void RefreshWorkshopPages(long[] ids)
    {
        foreach(var id in ids)
        {
            var json=JsonSerializer.Serialize(new {site=19,id},SiteJson);
            foreach(var (uid,reader) in _sessions)
                if(reader.NetworkConnected && !HasComp<DigitalCameraComponent>(uid))
                    _ui.ServerSendUiMessage(uid,UiKey,new LagoonSiteReply(0,json),reader.Actor);
        }
    }
}

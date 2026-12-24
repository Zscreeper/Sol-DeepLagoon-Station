using Content.Shared.Examine;
using Content.Server.Chat.Systems;
using System.Linq;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using static Content.Shared._DeepLagoon.LustWish.StudioKind;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{

    private void InitializeStudio()
    {
        SubscribeLocalEvent<LustWishParticipantComponent, PlayerDetachedEvent>((uid, _, _) => RevokeStudio(uid, false));
        InitializeItemActions();
        InitializeDouble();
        InitializeCrop();
        InitializePillows();
        InitializeHandTools();
        InitializePortalDevices();
        SubscribeLocalEvent<LustWishStudioComponent, MapInitEvent>((uid, c, _) => SyncStudio(uid, c));
        SubscribeLocalEvent<LustWishStudioComponent, ComponentShutdown>(ShutdownStudio);
        SubscribeLocalEvent<LustWishStudioComponent, GetVerbsEvent<AlternativeVerb>>(StudioVerbs);
        SubscribeLocalEvent<LustWishStudioComponent, AfterInteractEvent>((uid, c, e) =>
        {
            if (e.Handled || !e.CanReach || e.Target is not { } target || !Alive(target)) return;
            if (c.Kind == Pillow)
            {
                if (CanOperate(e.User, uid)) PillowHit(e.User, target, c);
                e.Handled = true;
                return;
            }
            if (TimedGear(c.Kind))
            {
                e.Handled = true;
                Apply(e.User, target, uid, uid, "attach", "", "", false, direct: true);
                return;
            }
            if (!IsHandTool(c.Kind) && c.Kind != Clicker) return;
            e.Handled = true;
            UseStudioTool(e.User, target, uid, c);
        });
        SubscribeLocalEvent<LustWishStudioComponent, InteractUsingEvent>(InsertStudio, before: BeforeStorage);
        SubscribeLocalEvent<LustWishStudioComponent, AnchorStateChangedEvent>((uid, c, ev) =>
        {
            if (c.Furniture && c.Enabled && !ev.Anchored) StopStudio(uid, c);
        });
        SubscribeLocalEvent<LustWishStudioComponent, ExaminedEvent>((uid, c, e) =>
        {
            if (!e.IsInDetailsRange) return;
            var status = StudioStatus(uid, c);
            if (status.Length > 0) e.PushText(status);
        });
        SubscribeLocalEvent<LustWishStudioComponent, StrappedEvent>((Entity<LustWishStudioComponent> ent, ref StrappedEvent ev) =>
        {
            if (!ent.Comp.Furniture) return;
            ent.Comp.Participant = ev.Buckle.Owner;
            SyncStudio(ent.Owner, ent.Comp);
            EnsureComp<LustWishParticipantComponent>(ev.Buckle.Owner);
        });
        SubscribeLocalEvent<LustWishStudioComponent, UnstrappedEvent>((Entity<LustWishStudioComponent> ent, ref UnstrappedEvent ev) =>
        {
            if (!ent.Comp.Furniture) return;
            ent.Comp.Participant = null;
            StopStudio(ent.Owner, ent.Comp);
        });
        SubscribeLocalEvent<LustWishParticipantComponent, StrapAttemptEvent>((Entity<LustWishParticipantComponent> ent, ref StrapAttemptEvent ev) =>
        {
            if (ent.Comp.Harness is { } harness && (!TryComp<LustWishStudioComponent>(harness, out var h) ||
                h.Participant != ev.Buckle.Owner)) ev.Cancelled = true;
        });
        SubscribeLocalEvent<LustWishParticipantComponent, GetVerbsEvent<AlternativeVerb>>((uid, _, ev) =>
        {
            if (ev.User != uid) return;
            ev.Verbs.Add(new AlternativeVerb { Text = L("stop"), Act = () => RevokeStudio(uid) });
        });
        SubscribeLocalEvent<LustWishParticipantComponent, ExaminedEvent>((uid, c, e) =>
        {
            if (!e.IsInDetailsRange) return;
            if (c.WaxUntil > _timing.CurTime) e.PushText(L("wax-mark"));
            if (c.Lipstick > 0) e.PushText(L("painted"));
        });
        SubscribeLocalEvent<LustWishParticipantComponent, InteractUsingEvent>(WipeStudio, before: BeforeStorage);
        SubscribeLocalEvent<LustWishWornEffectsComponent, TransformSpeechEvent>((uid, _, ev) =>
        {
            if (At(uid, "mask") is { } mask && TryComp<LustWishStudioComponent>(mask, out var c) && c.Kind == FilterMask && c.Open)
                ev.Message = L("muffled");
        });

    }

    private string L(string key) => Loc.GetString("dl-studio-" + key);

    private bool HandleStudioRequest(EntityUid user, EntityUid target, LustWishGearRequestEvent args)
    {
        switch (args.Operation)
        {
            case "studio-stop":
                if (user == target) RevokeStudio(user);
                return true;
            case "studio-portal":
                if (_hands.GetActiveItem(user) is { } held && At(target, args.Slot) is { } device &&
                    TryComp<LustWishStudioComponent>(device, out var portal))
                    UseThroughPortal(device, portal, user, held);
                return true;
            case "studio-held":
                if (_hands.GetActiveItem(user) is { } tool && TryComp<LustWishStudioComponent>(tool, out var c))
                {
                    if (IsHandTool(c.Kind) || c.Kind == Clicker) UseStudioTool(user, target, tool, c);
                }
                return true;
            default: return false;
        }
    }

    private bool CanRunStudio(EntityUid user, EntityUid target, EntityUid item) =>
        Alive(user) && Alive(target) && Exists(item) && !Terminating(item);

    private void RunWithParticipants(EntityUid user, EntityUid target, EntityUid item, Action perform)
    {
        if (!CanRunStudio(user, target, item)) return;
        EnsureComp<LustWishParticipantComponent>(user);
        EnsureComp<LustWishParticipantComponent>(target);
        perform();
    }

    private void RevokeStudio(EntityUid user, bool notify = true)
    {
        var query = EntityQueryEnumerator<LustWishStudioComponent>();
        while (query.MoveNext(out var uid, out var c))
        {
            TryComp<LustWishAccessoryComponent>(uid, out var gear);
            if (c.Participant != user && c.Controller != user && gear?.Wearer != user && gear?.ActiveController != user) continue;
            StopStudio(uid, c);
            if (gear?.Wearer == user && c.Kind == Sleepbag)
                c.Armed = false;
        }
        if (notify) _popup.PopupEntity(L("stopped"), user, user);
    }
}

using Content.Shared.Actions;
using Content.Shared.Alert;
using Content.Shared._DeepLagoon.LustWish;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.LustWish;

public sealed partial class LustWishEquipmentSystem
{
    [Dependency] private AlertsSystem _alerts = default!;

    private void InitializeHypnoGlasses()
    {
        SubscribeNetworkEvent<SetHypnoSettingsEvent>(OnSetHypnoSettings);
        SubscribeLocalEvent<LustWishAccessoryComponent, GetItemActionsEvent>((Entity<LustWishAccessoryComponent> ent, ref GetItemActionsEvent ev) =>
        {
            if (ev.InHands && ent.Comp.Hypnosis)
                ev.AddAction(ref ent.Comp.SettingsAction, "ActionLustWishHypnoSettings");
        });
        SubscribeLocalEvent<LustWishAccessoryComponent, LustWishHypnoSettingsActionEvent>(OnHypnoSettingsAction);
    }

    private bool CanConfigure(EntityUid user, EntityUid item, LustWishAccessoryComponent gear) =>
        gear.Hypnosis && gear.Wearer == null && Alive(user) && _blocker.CanConsciouslyPerformAction(user) &&
        _hands.IsHolding(user, item, out _);

    private void OnHypnoSettingsAction(Entity<LustWishAccessoryComponent> ent, ref LustWishHypnoSettingsActionEvent ev)
    {
        if (ev.Handled || !CanConfigure(ev.Performer, ent, ent.Comp) || !TryComp<ActorComponent>(ev.Performer, out var actor))
            return;

        ev.Handled = true;
        RaiseNetworkEvent(new OpenHypnoSettingsEvent(GetNetEntity(ent.Owner), ent.Comp.HypnoHue, ent.Comp.Suggestion),
            actor.PlayerSession);
    }

    private void OnSetHypnoSettings(SetHypnoSettingsEvent ev, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user ||
            !TryGetEntity(ev.Item, out var item) || item is not { } uid ||
            !TryComp<LustWishAccessoryComponent>(uid, out var gear) || !CanConfigure(user, uid, gear) ||
            ev.Hue > HypnoHue.Turquoise || ev.Suggestion is not { Length: <= HypnoVisionComponent.MaxLength })
            return;

        foreach (var ch in ev.Suggestion)
        {
            if (char.IsControl(ch) || ch is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')
                return;
        }

        gear.HypnoHue = ev.Hue;
        gear.Suggestion = ev.Suggestion.Trim();
    }

    private void RefreshHypnoVision(EntityUid wearer, LustWishAccessoryComponent? glasses)
    {
        if (glasses == null)
        {
            if (RemComp<HypnoVisionComponent>(wearer))
                _alerts.ClearAlert(wearer, HypnoVisionComponent.AlertId);
            return;
        }

        var vision = EnsureComp<HypnoVisionComponent>(wearer);
        vision.Hue = glasses.HypnoHue;
        vision.Active = glasses.Active;
        vision.Suggestion = glasses.Active ? glasses.Suggestion : string.Empty;
        Dirty(wearer, vision);
        if (vision.Suggestion.Length > 0)
            _alerts.ShowAlert(wearer, HypnoVisionComponent.AlertId);
        else
            _alerts.ClearAlert(wearer, HypnoVisionComponent.AlertId);
    }
}

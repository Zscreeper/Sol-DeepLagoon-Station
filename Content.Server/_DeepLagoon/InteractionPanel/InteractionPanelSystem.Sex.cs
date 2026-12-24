using System.Linq;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared.Humanoid;

namespace Content.Server._DeepLagoon.InteractionPanel;

public sealed partial class InteractionPanelSystem
{
    private InteractionPanelSexTraits BodySexTraits(EntityUid uid) => TryComp<HumanoidAppearanceComponent>(uid, out var appearance)
        ? InteractionPanelSexRules.GetTraits(appearance.Sex, appearance.BodyFeatures) : InteractionPanelSexTraits.None;

    internal bool WearingStrap(EntityUid uid) =>
        TryComp<LustWishWornEffectsComponent>(uid, out var worn) && worn.Items.TryGetValue("belt", out var belt) &&
        TryGetEntity(belt, out var item) && TryComp<LustWishStudioComponent>(item, out var c) && c.Kind == StudioKind.Strap &&
        TryComp<LustWishAccessoryComponent>(item, out var gear) && gear.Wearer == uid;

    public void RefreshAvailability(EntityUid changed)
    {
        foreach (var (user, panel) in _panels)
        {
            if (user != changed && panel.Target != changed || panel.Expires <= _timing.CurTime ||
                panel.Session.AttachedEntity != user || !Exists(panel.Target)) continue;
            var actions = AvailableActions(user, panel.Target);
            // Once blocked, a repeat must not resume if the obstruction disappears before its next tick.
            var stopped = false;
            foreach (var category in RepeatCategories)
            {
                if (!_repeats.TryGetValue((user, category), out var repeat) ||
                    repeat.Action.StartsWith("custom:", StringComparison.Ordinal) || actions.Contains(repeat.Action))
                    continue;
                _repeats.Remove((user, category));
                stopped = true;
            }
            if (stopped)
                Status(user, "dl-interaction-panel-stopped");
            RaiseNetworkEvent(new InteractionPanelAvailabilityEvent(GetNetEntity(panel.Target), actions, BodySexTraits(user), BodySexTraits(panel.Target)), panel.Session);
        }
    }
}

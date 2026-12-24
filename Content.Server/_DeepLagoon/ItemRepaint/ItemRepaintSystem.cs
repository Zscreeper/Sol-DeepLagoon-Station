using Content.Shared._DeepLagoon.DiscordLink;
using Content.Shared._DeepLagoon.ItemRepaint;
using Content.Shared._DeepLagoon.Radial;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._DeepLagoon.ItemRepaint;

public sealed partial class ItemRepaintSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedDiscordBoostSystem _supporters = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    private const ItemRepaintUiKey Key = ItemRepaintUiKey.Key;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ItemRepaintComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<ItemRepaintComponent, GotUnequippedHandEvent>(OnRemovedFromHand);
        Subs.BuiEvents<ItemRepaintComponent>(Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<RadialSelection>(OnSelected);
        });
    }

    private bool CanRepaint(Entity<ItemRepaintComponent> item, EntityUid user)
    {
        // Radiance is product tier 3, corresponding to game feature tier 2.
        return item.Comp.Variants.Count > 1 && _hands.IsHolding(user, item.Owner) &&
               TryComp<ActorComponent>(user, out var actor) && _supporters.GetSupporterTier(actor.PlayerSession) >= 2 &&
               _blocker.CanInteract(user, item.Owner);
    }

    private void OnVerbs(Entity<ItemRepaintComponent> item, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanRepaint(item, user))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("dl-item-repaint-verb"),
            Act = () => _ui.TryOpenUi(item.Owner, Key, user),
        });
    }

    private void OnOpened(Entity<ItemRepaintComponent> item, ref BoundUIOpenedEvent args)
    {
        if (!CanRepaint(item, args.Actor))
        {
            _ui.CloseUi(item.Owner, Key, args.Actor);
            return;
        }

        var player = GetNetEntity(args.Actor);
        var choices = new RadialChoice[item.Comp.Variants.Count];
        for (var i = 0; i < choices.Length; i++)
        {
            var variant = item.Comp.Variants[i];
            choices[i] = new RadialChoice(i, Loc.GetString(variant.Name),
                new SpriteSpecifier.Rsi(variant.Sprite, "icon"), i == item.Comp.Selected);
        }

        _ui.SetUiState(item.Owner, Key, new AnchoredRadialState(player, player, choices));
    }

    private void OnSelected(Entity<ItemRepaintComponent> item, ref RadialSelection args)
    {
        if (!_ui.IsUiOpen(item.Owner, Key, args.Actor))
            return;

        _ui.CloseUi(item.Owner, Key, args.Actor);
        if (!CanRepaint(item, args.Actor) || args.Choice < 0 || args.Choice >= item.Comp.Variants.Count ||
            args.Choice == item.Comp.Selected)
            return;

        item.Comp.Selected = args.Choice;
        Dirty(item);
    }

    private void OnRemovedFromHand(Entity<ItemRepaintComponent> item, ref GotUnequippedHandEvent args)
        => _ui.CloseUi(item.Owner, Key, args.User);
}

using Content.Server.Body.Components;
using Content.Server._DeepLagoon.InteractionPanel;
using Content.Shared.IdentityManagement.Components;
using Robust.Shared.Timing;
using Content.Server.Popups;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;

namespace Content.Server._DeepLagoon.Species.Ariral;

public sealed partial class AriralContactSystem : EntitySystem
{
    private static readonly TimeSpan SalivaCooldown = TimeSpan.FromSeconds(15);
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HumanoidAppearanceComponent, InteractionSuccessEvent>(OnHug);
    }

    public bool IsProtected(EntityUid body) => HasComp<ArinaxImmunityComponent>(body);

    public void ApplyArinax(EntityUid body, Solution source)
    {
        source.RemoveReagent("AriralSweat", FixedPoint2.MaxValue, ignoreReagentData: true);
        source.RemoveReagent("AriralBlood", FixedPoint2.MaxValue, ignoreReagentData: true);
        if (IsProtected(body))
            return;

        AddComp<ArinaxImmunityComponent>(body);
        _popup.PopupEntity(Loc.GetString("arinax-protection-active"), body, body);
    }

    private void OnHug(EntityUid uid, HumanoidAppearanceComponent body, ref InteractionSuccessEvent args)
        => TryContact(args.User, uid, InteractionPanelContact.Hug);

    public bool TryContact(EntityUid user, EntityUid target, InteractionPanelActionDefinition action) =>
        TryContact(user, target, action.Contact, action);

    private bool TryContact(EntityUid user, EntityUid target, InteractionPanelContact contact,
        InteractionPanelActionDefinition? action = null)
    {
        if (user == target || contact == InteractionPanelContact.None ||
            !TryComp<HumanoidAppearanceComponent>(user, out var first) ||
            !TryComp<HumanoidAppearanceComponent>(target, out var second))
            return false;

        var userIsAriral = first.Species.Id == "Ariral";
        if (userIsAriral == (second.Species.Id == "Ariral"))
            return false;

        var exposed = userIsAriral ? target : user;
        // Only the participant using their mouth can expose the other person to saliva.
        var burn = action != null && (userIsAriral ? action.UserNeedsMouth : action.TargetNeedsMouth)
            ? action.SalivaDamage
            : 0f;

        if (!TryComp<BloodstreamComponent>(exposed, out var blood) || Protected(user, target, contact) ||
            (burn <= 0 && IsProtected(exposed)) ||
            !_interaction.InRangeAndAccessible(user, target))
            return false;

        if (burn > 0)
        {
            // All saliva contacts share the recipient's cooldown, even across different partners.
            // A refused or blocked burn must never fall through to sweat transfer.
            if (!AllowsSaliva(user) || !AllowsSaliva(target) ||
                !TryComp<BlueMoonPhysiologyComponent>(exposed, out var physiology) ||
                _timing.CurTime < physiology.NextSalivaBurn)
                return false;

            var damage = new DamageSpecifier { DamageDict = { ["Caustic"] = FixedPoint2.New(burn) } };
            var source = userIsAriral ? user : target;
            if (_damage.TryChangeDamage(exposed, damage, interruptsDoAfters: false, origin: source, canSever: false)?.AnyPositive() != true)
                return false;

            physiology.NextSalivaBurn = _timing.CurTime + SalivaCooldown;
            _popup.PopupEntity(Loc.GetString("ariral-saliva-contact"), exposed, exposed);
            return true;
        }

        // Let normal metabolism handle both damage and symptoms, including partial transfers.
        if (!_solutions.ResolveSolution(exposed, blood.ChemicalSolutionName, ref blood.ChemicalSolution))
            return false;

        _solutions.TryAddReagent(blood.ChemicalSolution.Value, "AriralSweat", FixedPoint2.New(1), out var added);
        if (added <= 0)
            return false;

        _popup.PopupEntity(Loc.GetString("ariral-hug-toxic-contact"), exposed, exposed);
        return true;
    }

    private bool AllowsSaliva(EntityUid uid) =>
        TryComp<InteractionPanelPreferencesComponent>(uid, out var prefs) &&
        prefs.Profile.ERPConsent == InteractionPanelConsent.Yes;

    private bool Protected(EntityUid user, EntityUid target, InteractionPanelContact contact) => contact switch
    {
        InteractionPanelContact.Hug => HasGloves(user) || HasBodyCover(user) || HasBodyCover(target),
        InteractionPanelContact.UserHand => HasGloves(user),
        InteractionPanelContact.Shoulder => HasGloves(user) || HasBodyCover(target),
        InteractionPanelContact.Head => HasGloves(user) || HasHeadCover(target),
        InteractionPanelContact.BothHands => HasGloves(user) || HasGloves(target),
        InteractionPanelContact.UserFeet => HasFootwear(user),
        InteractionPanelContact.TargetFeet => HasFootwear(target),
        InteractionPanelContact.Direct => false,
        _ => true,
    };

    // A folded MOD on the back has no chestplate in the outer clothing slot.
    private bool HasBodyCover(EntityUid uid) =>
        _inventory.TryGetSlotEntity(uid, "outerClothing", out var suit) &&
        TryComp<InteractionPanelCoverageComponent>(suit, out var cover) && cover.CoversBody;

    private bool HasHeadCover(EntityUid uid) =>
        _inventory.TryGetSlotEntity(uid, "head", out var helmet) &&
        TryComp<IdentityBlockerComponent>(helmet, out var face) && face.Enabled &&
        face.Coverage == IdentityBlockerCoverage.FULL;

    private bool HasGloves(EntityUid uid) => _inventory.TryGetSlotEntity(uid, "gloves", out _);

    private bool HasFootwear(EntityUid uid) =>
        _inventory.TryGetSlotEntity(uid, "shoes", out _) || _inventory.TryGetSlotEntity(uid, "socks", out _);
}

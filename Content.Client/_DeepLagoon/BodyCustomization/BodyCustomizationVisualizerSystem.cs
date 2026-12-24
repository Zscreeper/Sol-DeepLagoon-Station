using System.Linq;
using Content.Client.Inventory;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Shared.Utility;
using Robust.Shared.Prototypes;

namespace Content.Client._DeepLagoon.BodyCustomization;

/// <summary>Directional source overlays, ordered behind the body / under or above clothing.</summary>
public sealed partial class BodyCustomizationVisualizerSystem : EntitySystem
{
    private static readonly ResPath HumanBodyRsi = new("/Textures/Mobs/Species/Human/parts.rsi");

    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private InventorySystem _inventory = default!;
    private readonly Dictionary<EntityUid, List<string>> _layers = new();
    private readonly HashSet<EntityUid> _reducedLayers = new();
    private readonly HashSet<EntityUid> _openChest = new();
    private readonly Dictionary<EntityUid, object[]> _movedHands = new();
    private const string BreastFront = "dl-body/breasts/FRONT";

    public override void Initialize()
    {
        SubscribeLocalEvent<HumanoidAppearanceComponent, ComponentRemove>((uid, _, _) => Clear(uid));
    }

    public void Refresh(EntityUid uid, HumanoidAppearanceComponent humanoid, SpriteComponent sprite)
    {
        Clear(uid);
        if (!sprite.LayerMapTryGet(HumanoidVisualLayers.Chest, out var torso)) return;
        var usesHumanPalette = sprite[torso] is SpriteComponent.Layer { ActualState: { } body }
            && body.RSI.Path == HumanBodyRsi;
        var layers = new List<string>();
        _layers[uid] = layers;
        var openChest = HasOpenChest(uid);
        if (openChest) _openChest.Add(uid);
        foreach (var feature in BodyCustomizationCatalog.Sanitize(humanoid.BodyFeatures))
        {
            if (!feature.Enabled || feature.Part == "womb" || feature.Visibility == 0) continue;
            var palette = usesHumanPalette && feature.MatchSkin && feature.Part is "butt" or "belly" or "breasts"
                ? "human/"
                : "";
            var rsiPath = new ResPath($"_DeepLagoon/BodyCustomization/{palette}{feature.Part}.rsi");
            foreach (var side in BodyCustomizationCatalog.Parts[feature.Part][feature.Shape][feature.Size])
            {
                sprite.LayerMapTryGet(HumanoidVisualLayers.Chest, out var chest);
                var insertion = chest;
                if (side == "FRONT")
                {
                    // Insert just below the first clothing layer, above all base body parts before it.
                    insertion = FirstGarmentLayer(sprite, chest);
                    if (feature.Visibility == 2 || feature.Part == "breasts" && openChest)
                        insertion = LastGarmentLayer(uid, sprite, chest);
                    foreach (var previous in layers.Where(k => !k.EndsWith("/BEHIND")
                        && humanoid.BodyFeatures.FirstOrDefault(f => f.Part == k.Split('/')[1])?.Visibility == feature.Visibility))
                        if (sprite.LayerMapTryGet(previous, out var index)) insertion = Math.Max(insertion, index + 1);
                }
                var state = BodyCustomizationCatalog.SpriteState(feature, side, humanoid.GenitalAroused);
                var specifier = new SpriteSpecifier.Rsi(rsiPath, state);
                var layerIndex = _sprites.AddLayer((uid, sprite), specifier, insertion);
                var key = $"dl-body/{feature.Part}/{side}";
                sprite.LayerMapSet(key, layerIndex);
                sprite.LayerSetColor(layerIndex, feature.MatchSkin ? humanoid.SkinColor : Color.FromHex(feature.Color));
                layers.Add(key);
                if (side == "FRONT" && feature.Part == "breasts" && feature.Shape == "pair"
                    && feature.SecondaryEnabled && BodyCustomizationCatalog.BreastSecondarySizes.Contains(feature.Size))
                {
                    var secondary = new SpriteSpecifier.Rsi(new ResPath("_DeepLagoon/BodyCustomization/breasts.rsi"), $"nipples_pair_{feature.Size}_0_FRONT");
                    var secondaryIndex = _sprites.AddLayer((uid, sprite), secondary, layerIndex + 1);
                    var secondaryKey = "dl-body/breasts/SECONDARY";
                    sprite.LayerMapSet(secondaryKey, secondaryIndex);
                    sprite.LayerSetColor(secondaryIndex, Color.FromHex(feature.SecondaryColor));
                    layers.Add(secondaryKey);
                }
            }
        }
        // A visible bust takes precedence over hands in both visibility modes. With no
        // bust, retain the existing order for other anatomy drawn above clothing.
        if (!layers.Contains(BreastFront) && humanoid.BodyFeatures.Any(f => f.Enabled && f.Visibility == 2 && f.Part != "womb")
            && layers.Count > 0)
        {
            var anchor = layers.OrderBy(key => sprite.LayerMapGet(key)).Last();
            MoveHands(uid, humanoid, sprite, anchor, after: true);
        }
        // Genitals must remain in front of hands, including species built from limb markings.
        var limbs = new HashSet<HumanoidVisualLayers>
        {
            HumanoidVisualLayers.LArm, HumanoidVisualLayers.RArm,
            HumanoidVisualLayers.LHand, HumanoidVisualLayers.RHand,
        };
        var limbKeys = limbs.Cast<object>().Append("gloves").ToList();
        foreach (var marking in humanoid.MarkingSet.Markings.Values.SelectMany(markings => markings))
        {
            if (!_prototypes.TryIndex<MarkingPrototype>(marking.MarkingId, out var prototype)
                || !limbs.Contains(prototype.BodyPart)) continue;
            foreach (var spec in prototype.Sprites)
                if (spec is SpriteSpecifier.Rsi rsi) limbKeys.Add($"{prototype.ID}-{rsi.RsiState}");
        }
        var limbAnchor = limbKeys.Where(key => sprite.LayerMapTryGet(key, out _))
            .OrderBy(key => { sprite.LayerMapTryGet(key, out var index); return index; }).LastOrDefault();
        if (limbAnchor != null)
        {
            foreach (var key in layers.Where(key => key.EndsWith("/FRONT")
                && key.Split('/')[1] is "vagina" or "anus" or "testicles" or "penis"))
            {
                sprite.LayerMapTryGet(key, out var index);
                sprite.LayerMapTryGet(limbAnchor, out var anchorIndex);
                if (index <= anchorIndex) MoveLayer(uid, sprite, key, limbAnchor, after: true);
                limbAnchor = key;
            }
        }
        // Tails are anchored above the native body, but must not cut into front-facing
        // genitals. Keep rear anatomy (including the anus) at its existing depth.
        var tailKeys = new List<object> { HumanoidVisualLayers.Tail, HumanoidVisualLayers.TailExtras };
        foreach (var marking in humanoid.MarkingSet.Markings.Values.SelectMany(markings => markings))
        {
            if (!_prototypes.TryIndex<MarkingPrototype>(marking.MarkingId, out var prototype)
                || prototype.BodyPart is not (HumanoidVisualLayers.Tail or HumanoidVisualLayers.TailExtras)) continue;
            foreach (var spec in prototype.Sprites)
                if (spec is SpriteSpecifier.Rsi rsi) tailKeys.Add($"{prototype.ID}-{rsi.RsiState}");
        }
        var tailAnchor = tailKeys.Where(key => sprite.LayerMapTryGet(key, out var index)
                && sprite[index] is SpriteComponent.Layer { ActualState: not null })
            .OrderBy(key => { sprite.LayerMapTryGet(key, out var index); return index; }).LastOrDefault();
        if (tailAnchor != null)
        {
            foreach (var key in layers.Where(key => key.EndsWith("/FRONT")
                && key.Split('/')[1] is "vagina" or "testicles" or "penis"))
            {
                sprite.LayerMapTryGet(key, out var index);
                sprite.LayerMapTryGet(tailAnchor, out var anchorIndex);
                if (index <= anchorIndex) MoveLayer(uid, sprite, key, tailAnchor, after: true);
                tailAnchor = key;
            }
        }
        EntityManager.System<ClothingBodyFitSystem>().ApplyAnatomyDisplacement(uid, humanoid, sprite, layers);
        UpdateVisibility(uid, humanoid, sprite);
        EntityManager.System<ClothingBodyFitSystem>().Refresh(uid, humanoid, sprite);
    }

    public void UpdateVisibility(EntityUid uid, HumanoidAppearanceComponent humanoid, SpriteComponent sprite)
    {
        if (!_layers.TryGetValue(uid, out var layers)) return;
        var openChest = _openChest.Contains(uid);
        if (layers.Contains(BreastFront) && openChest != HasOpenChest(uid))
        {
            // Moving across an equipped layer also moves any displacement helpers.
            Refresh(uid, humanoid, sprite);
            return;
        }
        var clothed = HasTorsoClothing(uid, out var partial, out var disabled);
        var restore = !partial && _reducedLayers.Remove(uid);
        if (partial) _reducedLayers.Add(uid);
        foreach (var key in layers)
        {
            if (!sprite.LayerMapTryGet(key, out var index)) continue;
            var fields = key.Split('/');
            var feature = humanoid.BodyFeatures.FirstOrDefault(f => f.Part == fields[1]);
            var exposed = openChest && fields[1] == "breasts";
            var visible = feature is { Enabled: true } && feature.Visibility != 0
                && !humanoid.PermanentlyHidden.Contains(HumanoidVisualLayers.Chest)
                && (!clothed || exposed || !disabled && feature.Visibility == 2 && feature.ShowThroughClothing)
                && (feature.Visibility == 2 || !humanoid.HiddenLayers.ContainsKey(HumanoidVisualLayers.Chest));

            // Open outfits need skin in their cut-outs. Use the same reduced size as the fabric,
            // never the larger bare sprite. A normal uniform or coat still hides the entire layer.
            if (!exposed && (partial || restore) && feature is { Enabled: true, Visibility: 1 } && sprite[index] is SpriteComponent.Layer layer)
            {
                var fit = partial ? BodyCustomizationCatalog.ForClothing(feature) : null;
                var side = fields[2];
                var shown = fit ?? feature;
                var supported = side == "SECONDARY"
                    ? BodyCustomizationCatalog.BreastSecondarySizes.Contains(shown.Size)
                    : BodyCustomizationCatalog.Parts[shown.Part][shown.Shape][shown.Size].Contains(side);
                if (supported)
                {
                    var state = side == "SECONDARY" ? $"nipples_pair_{shown.Size}_0_FRONT"
                        : BodyCustomizationCatalog.SpriteState(shown, side, humanoid.GenitalAroused);
                    if (layer.ActualState?.StateId.Name != state)
                        sprite.LayerSetState(index, state);
                }
                if (partial)
                    visible = fit != null && supported && !humanoid.PermanentlyHidden.Contains(HumanoidVisualLayers.Chest)
                        && !humanoid.HiddenLayers.ContainsKey(HumanoidVisualLayers.Chest);
            }
            sprite.LayerSetVisible(index, visible);
        }

        if (!sprite.LayerMapTryGet(BreastFront, out var front)) return;
        if (sprite[front].Visible && sprite.LayerMapTryGet("gloves", out var gloves) && gloves > front)
        {
            var anchor = sprite.LayerMapTryGet(BreastFront + "-body-fit-source", out _)
                ? BreastFront + "-body-fit-source" : BreastFront;
            MoveHands(uid, humanoid, sprite, anchor, after: false);
        }
        else if (!sprite[front].Visible)
            RestoreLayerOrder(uid, sprite);
    }

    private bool HasOpenChest(EntityUid uid)
    {
        if (!_inventory.TryGetSlotEntity(uid, "outerClothing", out var outer) ||
            !TryComp<ClothingComponent>(outer, out var corset) || !corset.AdaptationEnabled || corset.BodyFit != ClothingBodyFit.OpenChest ||
            _inventory.TryGetSlotEntity(uid, "underweartop", out _))
            return false;

        return !_inventory.TryGetSlotEntity(uid, "jumpsuit", out var inner) ||
               TryComp<ClothingComponent>(inner, out var jumpsuit) &&
               (jumpsuit.BodyFit == ClothingBodyFit.Transparent ||
                jumpsuit.AdaptationEnabled && jumpsuit.BodyFit is ClothingBodyFit.Loincloth or ClothingBodyFit.LegsOnly);
    }

    private static int FirstGarmentLayer(SpriteComponent sprite, int chest)
    {
        var insertion = -1;
        foreach (var key in new object[] { "socks", "underwearbottom", "underweartop", "jumpsuit", "outerClothing" })
            if (sprite.LayerMapTryGet(key, out var index))
                insertion = insertion < 0 ? index : Math.Min(insertion, index);
        return insertion >= 0 ? insertion : chest + 1;
    }

    private int LastGarmentLayer(EntityUid uid, SpriteComponent sprite, int chest)
    {
        var insertion = chest + 1;
        foreach (var key in new object[] { "socks", "underwearbottom", "underweartop", "jumpsuit", "outerClothing" })
            if (sprite.LayerMapTryGet(key, out var index))
                insertion = Math.Max(insertion, index + 1);
        // An already equipped coat has its actual sprite layers after the slot bookmark.
        if (TryComp<InventorySlotsComponent>(uid, out var slots) &&
            slots.VisualLayerKeys.TryGetValue("outerClothing", out var keys))
            foreach (var key in keys)
                if (sprite.LayerMapTryGet(key, out var index)) insertion = Math.Max(insertion, index + 1);
        return insertion;
    }

    internal bool HasTorsoClothing(EntityUid uid) => HasTorsoClothing(uid, out _, out _);

    private bool HasTorsoClothing(EntityUid uid, out bool partial, out bool disabled)
    {
        partial = false;
        disabled = false;
        var covered = false;
        var closed = false;
        if (!TryComp<InventoryComponent>(uid, out var inventory)) return false;
        var slots = _inventory.GetSlotEnumerator((uid, inventory));
        while (slots.NextItem(out var item, out var slot))
        {
            if (slot.Name is not ("jumpsuit" or "outerClothing") || !TryComp<ClothingComponent>(item, out var clothing) ||
                clothing.BodyFit == ClothingBodyFit.Transparent) continue;
            covered = true;
            disabled |= !clothing.AdaptationEnabled;
            closed |= !clothing.BodyFit.IsPartial();
        }
        partial = covered && !closed && !disabled;
        return covered;
    }

    /// <summary>Ink must draw after every anatomy overlay, including parts drawn above clothing.</summary>
    public int LastLayerIndex(EntityUid uid, SpriteComponent sprite)
    {
        if (!_layers.TryGetValue(uid, out var layers)) return -1;
        var last = -1;
        foreach (var key in layers)
            if (sprite.LayerMapTryGet(key, out var index)) last = Math.Max(last, index);
        return last;
    }

    public int[] LayerIndices(EntityUid uid, SpriteComponent sprite, HumanoidVisualLayers part)
    {
        // Every imported organ belongs to the torso/pelvis, not the head or limbs.
        if (part != HumanoidVisualLayers.Chest || !_layers.TryGetValue(uid, out var layers)) return [];
        return layers.Select(key => sprite.LayerMapTryGet(key, out var index) ? index : -1)
            .Where(index => index >= 0).Order().ToArray();
    }

    private void Clear(EntityUid uid)
    {
        _reducedLayers.Remove(uid);
        _openChest.Remove(uid);
        EntityManager.System<ClothingBodyFitSystem>().ClearAnatomyDisplacement(uid);
        if (!TryComp<SpriteComponent>(uid, out var sprite))
        { _layers.Remove(uid); _movedHands.Remove(uid); return; }
        RestoreLayerOrder(uid, sprite);
        if (!_layers.Remove(uid, out var layers)) return;
        foreach (var key in layers)
            if (sprite.LayerMapTryGet(key, out var index)) _sprites.RemoveLayer((uid, sprite), index);
    }

    private void MoveHands(EntityUid uid, HumanoidAppearanceComponent humanoid, SpriteComponent sprite, object anchor, bool after)
    {
        if (!sprite.LayerMapTryGet("gloves", out _) || !sprite.LayerMapTryGet("shoes", out _)) return;
        var keys = new List<object> { HumanoidVisualLayers.LHand, HumanoidVisualLayers.RHand };
        foreach (var marking in humanoid.MarkingSet.Markings.Values.SelectMany(list => list))
        {
            if (!_prototypes.TryIndex<MarkingPrototype>(marking.MarkingId, out var prototype)
                || prototype.BodyPart is not (HumanoidVisualLayers.LHand or HumanoidVisualLayers.RHand)) continue;
            foreach (var spec in prototype.Sprites.OfType<SpriteSpecifier.Rsi>())
                keys.Add($"{prototype.ID}-{spec.RsiState}");
        }
        var hands = keys.Distinct().Where(key => sprite.LayerMapTryGet(key, out _))
            .OrderBy(key => sprite.LayerMapGet(key)).ToArray();
        _movedHands[uid] = hands;
        foreach (var key in HandLayers(uid, sprite, hands))
        {
            MoveLayer(uid, sprite, key, anchor, after);
            if (after) anchor = key;
        }
    }

    private object[] HandLayers(EntityUid uid, SpriteComponent sprite, object[] hands)
    {
        var group = hands.Append("gloves");
        if (TryComp<InventorySlotsComponent>(uid, out var slots) && slots.VisualLayerKeys.TryGetValue("gloves", out var keys))
            group = group.Concat(keys.Where(k => sprite.LayerMapTryGet(k, out _)).OrderBy(k => sprite.LayerMapGet(k)));
        return group.ToArray();
    }

    public void RestoreLayerOrder(EntityUid uid, SpriteComponent sprite)
    {
        if (_movedHands.Remove(uid, out var hands))
            foreach (var key in HandLayers(uid, sprite, hands))
                MoveLayer(uid, sprite, key, "shoes", after: false);
    }

    private void MoveLayer(EntityUid uid, SpriteComponent sprite, object key, object anchor, bool after)
    {
        if (!sprite.LayerMapTryGet(key, out var index) || !sprite.LayerMapTryGet(anchor, out _)) return;
        if (!_sprites.RemoveLayer((uid, sprite), index, out var layer)) return;
        sprite.LayerMapTryGet(anchor, out var insertion);
        var moved = _sprites.AddLayer((uid, sprite), layer, insertion + (after ? 1 : 0));
        sprite.LayerMapSet(key, moved);
    }

    public override void Shutdown()
    {
        foreach (var uid in _layers.Keys.ToArray()) Clear(uid);
        base.Shutdown();
    }
}

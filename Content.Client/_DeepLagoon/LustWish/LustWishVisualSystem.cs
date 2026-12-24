using Content.Shared.Camera;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Content.Shared.Clothing.EntitySystems;
using Robust.Shared.Utility;
using Content.Client._CE.ZLevels.Core;
using Content.Shared._CE.ZLevels.Core.Components;
using Robust.Shared.Graphics.RSI;
using Robust.Client.Utility;
using System.Numerics;
using System.Linq;
using Content.Client.Clothing;
using Content.Shared._DeepLagoon.LustWish;
using Content.Shared.Clothing.Components;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Audio.Components;

namespace Content.Client._DeepLagoon.LustWish;

public sealed partial class LustWishVisualSystem : EntitySystem
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    private float _shakeIntensity;
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ClothingSystem _wearables = default!;
    private readonly Dictionary<EntityUid, string> _portalStyles = new();
    [Dependency] private ClientClothingSystem _clothing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    private LustWishLeashOverlay? _leashOverlay;
    private readonly Dictionary<EntityUid, (Color Color, Color? Trim)> _palette = new();
    private readonly Dictionary<EntityUid, string> _signatures = new();
    private readonly Dictionary<EntityUid, List<string>> _layers = new();
    private bool _wasDeaf;

    public override void Initialize()
    {
        UpdatesAfter.Add(typeof(Robust.Client.Audio.AudioSystem));
        UpdatesAfter.Add(typeof(CEClientZLevelsPostAnimSystem));
        Subs.CVar(_config, CCVars.ScreenShakeIntensity, value => _shakeIntensity = Math.Clamp(value, 0f, 1f), true);
        SubscribeLocalEvent<LustWishCropEffectComponent, GetEyeOffsetEvent>(OnCropDizziness);
        _leashOverlay = new LustWishLeashOverlay();
        _overlays.AddOverlay(_leashOverlay);
        SubscribeLocalEvent<LustWishStudioComponent, AfterAutoHandleStateEvent>((Entity<LustWishStudioComponent> ent, ref AfterAutoHandleStateEvent _) =>
        {
            if (ent.Comp.Kind is StudioKind.Remote or StudioKind.Collar || !TryComp<SpriteComponent>(ent.Owner, out var sprite)) return;
            if (ent.Comp.Kind == StudioKind.PortalBriefs)
            {
                var style = ent.Comp.Worn;
                if ((_portalStyles.GetValueOrDefault(ent.Owner) ?? "") == style) return;
                var proto = style.Length == 0 ? MetaData(ent.Owner).EntityPrototype : _prototypes.Index<EntityPrototype>(style);
                if (proto == null || !proto.TryComp<ClothingComponent>(out var clothes, Factory) ||
                    !proto.TryComp<SpriteComponent>(out var icon, Factory)) return;
                _portalStyles[ent.Owner] = style;
                sprite.CopyFrom(icon);
                _palette.Remove(ent.Owner);
                _wearables.CopyVisuals(ent.Owner, clothes);
                return;
            }
            sprite.LayerSetState(0, ent.Comp.State);
            if (ent.Comp.Kind == StudioKind.PortalHandset)
            {
                var c = ent.Comp;
                sprite.LayerSetVisible(1, c.PortalSleeve.Length > 0);
                if (c.PortalSleeve.Length > 0) sprite.LayerSetState(1, c.PortalSleeve);
                sprite.LayerSetColor(1, c.SleeveTint);
                sprite.LayerSetVisible(2, c.PortalTip == "mouth_lips");
                sprite.LayerSetVisible(3, c.PortalTip.Length > 0);
                if (c.PortalTip.Length > 0) sprite.LayerSetState(3, c.PortalTip);
                sprite.LayerSetColor(3, c.TipTint);
                sprite.LayerSetVisible(4, c.Worn.Length > 0);
                if (c.Worn.Length > 0)
                    _sprites.LayerSetTexture((ent.Owner, sprite), 4, _sprites.GetPrototypeIcon(c.Worn).Default);
            }
            if (ent.Comp.Furniture && sprite.LayerMapTryGet("lustwish-overlay", out var overlay))
            {
                if (ent.Comp.Worn.Length != 0) sprite.LayerSetState(overlay, ent.Comp.Worn);
                sprite.LayerSetVisible(overlay, ent.Comp.Worn.Length != 0);
            }
        });
        SubscribeLocalEvent<LustWishStudioComponent, ComponentShutdown>((uid, _, _) => _portalStyles.Remove(uid));
        SubscribeLocalEvent<LustWishPaletteComponent, ComponentShutdown>((uid, _, _) => _palette.Remove(uid));
        SubscribeLocalEvent<LustWishWornEffectsComponent, ComponentShutdown>((uid, _, _) => Clear(uid));
    }

    private void OnCropDizziness(Entity<LustWishCropEffectComponent> ent, ref GetEyeOffsetEvent ev)
    {
        if (_players.LocalEntity != ent.Owner || _shakeIntensity <= 0f) return;
        var now = _timing.CurTime;
        var remaining = (float) (ent.Comp.DizzyUntil - now).TotalSeconds;
        if (remaining <= 0f) return;

        // MOLOT shifts the camera for 3 × 0.3 s per two-second status tick.
        // Ease the motion back to zero instead of moving the camera in discrete pixel steps.
        var elapsed = (float) (now - ent.Comp.LastHit).TotalSeconds;
        var phase = elapsed % 2f;
        if (phase <= 0f || phase >= .9f) return;
        if (ent.Comp.Resting) remaining *= LustWishCropEffectComponent.RestRate;
        var amplitude = Math.Min(.25f, remaining / 80f) * _shakeIntensity * MathF.Sin(MathF.PI * phase / .9f);
        ev.Offset += new Vector2(MathF.Sin(elapsed * 4f), MathF.Cos(elapsed * 4f)) * amplitude;
    }

    public static void ApplyPalette(SpriteComponent sprite, Color color, Color? trim)
    {
        if (sprite.LayerMapTryGet("lustwish-hypno-display", out var display))
        {
            // Use the unmodified two-frame artwork at its original highlight color.
            var original = color == Color.FromHex("#DC7EF4");
            sprite.LayerSetColor(display, original ? Color.White : color);
            if (original)
                sprite.LayerSetShader(display, null, null);
            else
                sprite.LayerSetShader(display, "DLHypnoLensDye");
            return;
        }

        if (!sprite.LayerMapTryGet("lustwish-dye", out var main))
        {
            sprite.Color = color;
            return;
        }

        sprite.LayerSetColor(main, color);
        if (trim is { } detail && sprite.LayerMapTryGet("lustwish-trim", out var index))
            sprite.LayerSetColor(index, detail);
    }

    public override void FrameUpdate(float frameTime)
    {
        UpdateHops();
        var paletteQuery = EntityQueryEnumerator<LustWishPaletteComponent, SpriteComponent>();
        while (paletteQuery.MoveNext(out var uid, out var tint, out var sprite))
        {
            var colors = (tint.Color, tint.TrimColor);
            if (_palette.TryGetValue(uid, out var old) && old == colors) continue;
            _palette[uid] = colors;
            ApplyPalette(sprite, tint.Color, tint.TrimColor);
            if (TryComp<ClothingComponent>(uid, out var clothing) && clothing.InSlot != null)
                _clothing.RefreshLegShape(Transform(uid).ParentUid);
        }
        var query = EntityQueryEnumerator<LustWishWornEffectsComponent, SpriteComponent>();
        while (query.MoveNext(out var wearer, out var gear, out var sprite))
        {
            var signature = string.Join(";", gear.Items.Select(p => p.Key + p.Value +
                (TryGetEntity(p.Value, out var item) && TryComp<LustWishPaletteComponent>(item, out var tint) ? tint.Color.ToHex() : "") +
                (TryComp<LustWishStudioComponent>(item, out var effect) ? effect.Worn + effect.Glow + effect.Variant : "")));
            if (_signatures.GetValueOrDefault(wearer) == signature && _layers.TryGetValue(wearer, out var previous) &&
                previous.All(key => sprite.LayerMapTryGet(key, out _)))
            {
                AlignTail(wearer, gear, sprite);
                continue;
            }
            Clear(wearer);
            var ready = true;
            var keys = new List<string>(); _layers[wearer] = keys;
            foreach (var (slot, netEntity) in gear.Items)
            {
                if (!TryGetEntity(netEntity, out var item) || item == null) { ready = false; continue; }
                if (!TryComp<LustWishAccessoryComponent>(item, out var accessory) || accessory.InventorySlots.Length > 0) continue;
                var graphic = accessory.WornSprite;
                if (TryComp<LustWishStudioComponent>(item, out var studio) && studio.Kind != StudioKind.PortalHandset && studio.Worn.Length > 0)
                {
                    var rsi = studio.Kind switch
                    {
                        StudioKind.Massager => "Massager",
                        StudioKind.Sleepbag => "Studio/SleepbagWorn",
                        _ => $"Studio/{studio.Kind}",
                    };
                    graphic = new SpriteSpecifier.Rsi(new ResPath($"_DeepLagoon/LustWish/{rsi}.rsi"), studio.Worn);
                }
                if (graphic == null) continue;
                var index = studio?.Kind == StudioKind.Massager && sprite.LayerMapTryGet("underwearbottom", out var bottom)
                    ? bottom : sprite.AllLayers.Count();
                var layer = _sprites.AddLayer((wearer, sprite), graphic, index);
                if (studio?.Glow == true) sprite.LayerSetShader(layer, "unshaded");
                var key = "lustwish/" + slot; sprite.LayerMapSet(key, layer); keys.Add(key);
                if (TryComp<LustWishPaletteComponent>(item, out var tint)) sprite.LayerSetColor(layer, tint.Color);
            }
            AlignTail(wearer, gear, sprite);
            if (ready) _signatures[wearer] = signature;
        }
        var deaf = TryComp<LustWishWornEffectsComponent>(_players.LocalEntity, out var worn) && worn.Deaf;
        if (deaf || _wasDeaf)
        {
            var audioQuery = EntityQueryEnumerator<AudioComponent>();
            while (audioQuery.MoveNext(out _, out var audio))
                if (!audio.Global && audio.Gain > 0) audio.Volume = audio.Params.Volume + (deaf ? -30 : 0);
        }
        _wasDeaf = deaf;
    }

    private void AlignTail(EntityUid wearer, LustWishWornEffectsComponent gear, SpriteComponent sprite)
    {
        if (!gear.Items.TryGetValue("plug", out var net) || !TryGetEntity(net, out var item) ||
            !TryComp<LustWishStudioComponent>(item, out var studio) || studio.Kind != StudioKind.TailPlug ||
            !sprite.LayerMapTryGet("lustwish/plug", out var layer)) return;

        var angle = (_transform.GetWorldRotation(wearer) + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
        var direction = sprite.EnableDirectionOverride
            ? sprite.DirectionOverride.Convert(RsiDirectionType.Dir4)
            : SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle);
        var pixels = direction switch { RsiDirection.East => 1, RsiDirection.West => -1, _ => 0 };
        var offset = new Vector2(pixels / 32f, 0);
        if (_sprites.TryGetLayer((wearer, sprite), layer, out var current, false) && current.Offset != offset)
            sprite.LayerSetOffset(layer, offset);
    }

    private void UpdateHops()
    {
        var query = EntityQueryEnumerator<LustWishSleepbagMovementComponent, SpriteComponent, CEZPhysicsComponent>();
        while (query.MoveNext(out var uid, out var bag, out var sprite, out _))
        {
            if (bag.Direction == Vector2.Zero) continue;
            var t = (float) (_timing.CurTime - bag.Started).TotalSeconds / LustWishSleepbagMovementComponent.AirTime;
            if (t is < 0 or >= 1.4f) continue;
            var pixels = t < 1 ? 16f * t * (1 - t) : -MathF.Sin((t - 1) * MathF.PI / .4f);
            _sprites.SetOffset((uid, sprite), sprite.Offset + new Vector2(0, pixels / 32f));
        }
    }

    private void Clear(EntityUid uid)
    {
        _signatures.Remove(uid);
        if (!_layers.Remove(uid, out var layers) || !TryComp<SpriteComponent>(uid, out var sprite)) return;
        foreach (var key in layers)
            if (sprite.LayerMapTryGet(key, out var index)) _sprites.RemoveLayer((uid, sprite), index);
    }

    public override void Shutdown()
    {
        if (_leashOverlay != null) { _overlays.RemoveOverlay(_leashOverlay); _leashOverlay.Dispose(); _leashOverlay = null; }
        base.Shutdown();
    }
}

public sealed partial class LustWishLeashOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _players = default!;
    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public LustWishLeashOverlay() => IoCManager.InjectDependencies(this);
    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_entities.TryGetComponent(_players.LocalEntity, out EyeComponent? eye) || args.Viewport.Eye != eye.Eye) return;
        var transforms = _entities.System<SharedTransformSystem>();
        var query = _entities.EntityQueryEnumerator<LustWishWornEffectsComponent, TransformComponent>();
        while (query.MoveNext(out var wearer, out var gear, out var xform))
        {
            if (gear.LeashHolder is not { } net || !_entities.TryGetEntity(net, out var holder) || holder == null ||
                wearer != _players.LocalEntity && holder != _players.LocalEntity || xform.MapID != args.MapId ||
                !_entities.TryGetComponent(holder, out TransformComponent? holderTransform)) continue;
            args.WorldHandle.DrawLine(transforms.GetWorldPosition(wearer), transforms.GetWorldPosition(holder.Value), Color.FromHex("#AC70D4"));
        }
    }
}

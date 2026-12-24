using Content.Shared._DeepLagoon.Medical;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client.UserInterface.Systems.DamageOverlays.Overlays;

/// <summary>Local skull fracture distortion, independent of actual drunkenness.</summary>
public sealed partial class SkullTraumaOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    private readonly ShaderInstance _shader;
    private float _power;

    public SkullTraumaOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypes.Index<ShaderPrototype>("Drunk").InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _power = 0f;
        if (_players.LocalEntity is not { } uid
            || !_entities.TryGetComponent<DeepLagoonTraumaPainComponent>(uid, out var pain)
            || pain.SkullDizziness <= 0f
            || !_entities.TryGetComponent<MobStateComponent>(uid, out var mob)
            || mob.CurrentState != MobState.Alive
            || !_entities.TryGetComponent<EyeComponent>(uid, out var eye)
            || args.Viewport.Eye != eye.Eye)
            return false;

        _power = Math.Clamp(pain.SkullDizziness, 0f, 0.18f);
        return true;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || _power <= 0f)
            return;

        var handle = args.WorldHandle;
        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("boozePower", _power);
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}

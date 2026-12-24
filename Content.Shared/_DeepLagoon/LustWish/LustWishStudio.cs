using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.LustWish;

public enum StudioKind
{
    Sybian, Privacy, Poly, Binder, Test, DualHarness, VibroRing, Wax, Lipstick, TagCollar,
    Clicker, Invitation, Sleepbag, FilterMask, Filter, Collector, Drive, Horse, Motor,
    LatexJacket, Crop, Paddle, TailPlug, Strap, Handle, Double, Clips, SynTech, Daki,
    StageDisk, PortalBriefs, PortalHandset, Signal, Bindings, Remote, Collar, Pillow, Massager
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class LustWishStudioComponent : Component
{
    [DataField(required: true)] public StudioKind Kind;
    [DataField] public string[] Variants = [];
    [DataField] public string[] Labels = [];
    [DataField, AutoNetworkedField] public int Variant;
    [DataField, AutoNetworkedField] public string State = "icon";
    [DataField, AutoNetworkedField] public string Worn = "";
    [DataField, AutoNetworkedField] public bool Glow;
    [AutoNetworkedField] public string PortalSleeve = "";
    [AutoNetworkedField] public string PortalTip = "";
    [AutoNetworkedField] public Color SleeveTint = Color.White;
    [AutoNetworkedField] public Color TipTint = Color.White;
    [DataField] public int Level = 1;
    [DataField] public int Pattern;
    [DataField] public int Timer;
    [DataField] public int Remaining;
    [DataField] public bool Enabled;
    // The chosen setting is distinct from running an effect on an actual wearer.
    [DataField] public bool Armed;
    [DataField] public int ScaleStep;
    [ViewVariables] public readonly Dictionary<string, EntityUid> ItemActions = new();
    [DataField] public bool Open;
    [DataField] public string Label = "";
    [DataField] public Dictionary<EntityUid, string> Outfit = new();
    [DataField] public string Part = "";
    [DataField] public EntityUid? Peer;
    [DataField] public EntityUid? Participant;
    [DataField] public EntityUid? Controller;
    [DataField] public EntityUid? Remote;
    [DataField] public int Ticks;
    [ViewVariables] public TimeSpan NextUse;
    [ViewVariables] public readonly List<EntityUid> Signs = new();

    // Only true during the synchronous inventory commit of a finished do-after.
    public bool CompletingEquip;
    public bool IsCollar => Kind is StudioKind.Collar or StudioKind.TagCollar;
    public bool Furniture => Kind is StudioKind.Sybian or StudioKind.Horse or StudioKind.Drive or StudioKind.Collector;
    public string Shape => Variant >= 0 && Variant < Variants.Length ? Variants[Variant] : "icon";
}

public sealed class LustWishChangeEvent(EntityUid user, EntityUid target, bool equip) : EntityEventArgs
{
    public readonly EntityUid User = user;
    public readonly EntityUid Target = target;
    public readonly bool Equip = equip;
}

[Serializable, NetSerializable]
public sealed partial class LustWishWearEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class LustWishSeatEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class LustWishRemoveJacketEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class LustWishProjectEvent : DoAfterEvent
{
    [DataField] public NetCoordinates Location;
    [DataField] public string Sign = "";

    public LustWishProjectEvent(NetCoordinates location, string sign)
    {
        Location = location;
        Sign = sign;
    }

    public override DoAfterEvent Clone() => new LustWishProjectEvent(Location, Sign);
}

[RegisterComponent]
public sealed partial class LustWishParticipantComponent : Component
{
    [ViewVariables] public TimeSpan WaxUntil;
    [ViewVariables] public int Lipstick;
    [ViewVariables] public EntityUid? Harness;
}

public sealed partial class LustWishCommandEvent : InstantActionEvent;
public sealed partial class LustWishHypnoSettingsActionEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed class LustWishEditLabelEvent(NetEntity item, string title, string text, bool invitation) : EntityEventArgs
{
    public NetEntity Item = item;
    public string Title = title;
    public string Text = text;
    public bool Invitation = invitation;
}

[Serializable, NetSerializable]
public sealed class LustWishSetLabelEvent(NetEntity item, string text) : EntityEventArgs
{
    public NetEntity Item = item;
    public string Text = text;
}

[Serializable, NetSerializable]
public sealed class PortalDeviceStateEvent(NetEntity item, Guid session, string data, bool open) : EntityEventArgs
{
    public readonly NetEntity Item = item;
    public readonly Guid Session = session;
    public readonly string Data = data;
    public readonly bool Open = open;
}

[Serializable, NetSerializable]
public sealed class PortalDeviceActionEvent(Guid session, string action, string payload) : EntityEventArgs
{
    public readonly Guid Session = session;
    public readonly string Action = action;
    public readonly string Payload = payload;
}

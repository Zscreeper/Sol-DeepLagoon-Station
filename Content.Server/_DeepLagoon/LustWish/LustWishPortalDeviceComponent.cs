using Content.Shared._DeepLagoon.LustWish;

namespace Content.Server._DeepLagoon.LustWish;

// This component is server-only. Other clients never receive the access lists, code or safeword.
[RegisterComponent]
public sealed partial class LustWishPortalDeviceComponent : Component
{
    public readonly Guid Id = Guid.NewGuid();
    public string Nick = "";
    public string Mode = "private";
    public string Target = "anus";
    public bool Mount;
    public string Disguise = "";
    public bool ShowNames;
    public bool Dnd;
    public bool PublicEmotes = true;
    public bool Edging;
    public bool RemoteControl;
    public bool Locked;
    public bool Vibrating;
    public string Pattern = "constant";
    public int Intensity = 5;
    public int Minimum;
    public int Maximum = 10;
    public int Relay = 100;
    public bool RelayVibration = true;
    public bool RelayEdging = true;
    public bool RelayClimax = true;
    public string Safeword = "красный";
    public bool Listen;
    public TimeSpan BlockUntil;
    public TimeSpan NextMessage;
    public TimeSpan NextEmote;
    public TimeSpan NextRelay;
    public TimeSpan LastRecovery;
    public int Seconds;
    public readonly HashSet<EntityUid> Links = new();
    public readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<(TimeSpan Time, string Nick, string Action)> History = new();
    public readonly string[] Quick = ["Мммм~", "Ещё!", "Помедленнее...", "Не останавливайся!", "Я близко...", "*стон*", "Сильнее, {partner}!", "Так хорошо~"];
    public PortalGroup? Group;
    public string Alias => Nick.Length == 0 ? $"Аноним-{Id.ToString("N")[..5]}" : Nick;
}

public sealed class PortalGroup(string name, string password, EntityUid owner)
{
    public readonly Guid Id = Guid.NewGuid();
    public readonly string Name = name;
    public readonly string Password = password;
    public EntityUid Owner = owner;
    public readonly HashSet<EntityUid> Members = [owner];
}

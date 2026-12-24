using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.LagoonSites;

[CVarDefs]
public sealed class DLChatCVars
{
    public static readonly CVarDef<int> Group = CVarDef.Create("lagoon_sites.dlchat_group", 200, CVar.SERVERONLY);
    public static readonly CVarDef<int> Channel = CVarDef.Create("lagoon_sites.dlchat_channel", 1000, CVar.SERVERONLY);
    public static readonly CVarDef<int> Messages = CVarDef.Create("lagoon_sites.dlchat_messages", 5, CVar.SERVERONLY);
    public static readonly CVarDef<int> Directs = CVarDef.Create("lagoon_sites.dlchat_directs", 10, CVar.SERVERONLY);
    public static readonly CVarDef<int> Invites = CVarDef.Create("lagoon_sites.dlchat_invites", 10, CVar.SERVERONLY);

    public static readonly CVarDef<int> MessageSeconds = CVarDef.Create("lagoon_sites.dlchat_message_seconds", 5, CVar.SERVERONLY);
    public static readonly CVarDef<int> DirectSeconds = CVarDef.Create("lagoon_sites.dlchat_direct_seconds", 600, CVar.SERVERONLY);
    public static readonly CVarDef<int> InviteSeconds = CVarDef.Create("lagoon_sites.dlchat_invite_seconds", 600, CVar.SERVERONLY);

    public static DLChatLimits Options(IConfigurationManager config) => new(
        Math.Clamp(config.GetCVar(Group), 2, 10000), Math.Clamp(config.GetCVar(Channel), 2, 10000),
        Math.Clamp(config.GetCVar(Messages), 1, 1000), Math.Clamp(config.GetCVar(Directs), 1, 1000),
        Math.Clamp(config.GetCVar(Invites), 1, 1000),
        Math.Clamp(config.GetCVar(MessageSeconds), 1, 86400), Math.Clamp(config.GetCVar(DirectSeconds), 1, 86400),
        Math.Clamp(config.GetCVar(InviteSeconds), 1, 86400));
}

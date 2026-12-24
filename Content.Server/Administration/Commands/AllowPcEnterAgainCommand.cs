using Content.Server._NF.CryoSleep;
using Content.Server.GameTicking;
using Content.Server.Administration.Logs;
using Content.Shared.Administration;
using Content.Shared.Database;
using Robust.Server.Player;
using Robust.Shared.Console;

namespace Content.Server.Administration.Commands;

[AdminCommand(AdminFlags.Admin)]
public sealed partial class AllowPcEnterAgainCommand : LocalizedEntityCommands
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private CryoSleepSystem _cryo = default!;
    [Dependency] private IAdminLogManager _adminLogger = default!;

    public override string Command => "allow_pc_enter_again";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (!_players.TryGetSessionByUsername(args[0], out var player))
        {
            shell.WriteError(Loc.GetString("shell-target-player-does-not-exist"));
            return;
        }

        _cryo.AllowCharacterReentry(player.UserId);
        _ticker.RespawnToCharacterLobby(player);
        _adminLogger.Add(LogType.Respawn, LogImpact.Medium,
            $"{shell.Player?.Name ?? "Server console"} granted {player.Name} ({player.UserId}) one character reentry and returned them to the lobby, preserving the previous body.");
        shell.WriteLine(Loc.GetString("cmd-allow_pc_enter_again-success", ("username", player.Name)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.SessionNames(players: _players),
                Loc.GetString("cmd-allow_pc_enter_again-hint"))
            : CompletionResult.Empty;
    }
}

using Content.Client._DeepLagoon.WebUI;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Client._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraBoundUserInterface
{
    private bool _appearanceStarted;
    private bool _pickingWallpaper;

    private static string AppearanceScript(int request, string json) =>
        $"window.lagoonStyle?.reply({request},JSON.parse({GameWebView.Quote(json)}))";

    private static string PromptScript(LagoonSitePrompt prompt, string json) => prompt.Site == 0
        ? AppearanceScript(prompt.Request, json)
        : SiteScript(prompt.Request, json);

    private bool ReceiveAppearance(BoundUserInterfaceMessage message)
    {
        if (message is LagoonSitePrompt { Site: 0, Action: "external" } prompt)
        {
            if (_ready && _state is { Computer: true })
                ChooseExternalImage(prompt);
            return true;
        }

        if (message is not LagoonAppearanceReply reply)
            return false;
        if (!_ready || _state is not { Computer: true })
            return true;
        if (reply.Transfer > 0)
            _window?.ReceiveSitePhoto(reply.Request, reply.Transfer, reply.Size, wallpaper: true);
        else
            Execute(AppearanceScript(reply.Request, reply.Json));
        return true;
    }

    private bool OnAppearanceCommand(string command)
    {
        if (!command.StartsWith("style.", StringComparison.Ordinal))
            return false;
        if (!_ready || _state is not { Computer: true } || command.Length > 80)
            return true;
        var parts = command.Split('.');
        if (parts.Length != 12)
            return true;

        var fields = new int[12];
        for (var i = 1; i < fields.Length; i++)
        {
            if (!int.TryParse(parts[i], out fields[i]))
                return true;
        }
        if (fields[2] is < 0 or > 4 || fields[8] is < 0 or > 1 || fields[9] is < 0 or > 1)
            return true;
        var request = new LagoonAppearanceCommand(fields[1], (LagoonAppearanceAction) fields[2],
            fields[3], fields[4], fields[5], fields[6], fields[7], fields[8] != 0, fields[9] != 0,
            fields[10], fields[11]);
        if (request.Valid(4))
            SendMessage(request);
        return true;
    }
}

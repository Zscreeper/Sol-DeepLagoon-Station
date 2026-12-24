using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Client._DeepLagoon.DigitalCamera;

internal static class LagoonBrowserCommands
{
    public const string ArcadePrefix = "web-arcade.";

    public static bool TryReadArcade(string payload, out LagoonArcadeInput? input)
    {
        input = null;
        if (payload.Length is < 17 or > 29 || !payload.StartsWith(ArcadePrefix, StringComparison.Ordinal))
            return false;
        var dot = payload.IndexOf('.', ArcadePrefix.Length);
        if (dot <= ArcadePrefix.Length || dot > ArcadePrefix.Length + 10)
            return false;
        var id = payload[ArcadePrefix.Length..dot];
        if (id.Length > 1 && id[0] == '0')
            return false;
        foreach (var ch in id)
            if (ch is < '0' or > '9')
                return false;
        if (!int.TryParse(id, out var round))
            return false;
        var parsed = new LagoonArcadeInput(round, payload[(dot + 1)..]);
        if (!parsed.IsValid)
            return false;
        input = parsed;
        return true;
    }

    public static bool TryRead(string payload, out LagoonBrowserCommand command)
    {
        command = default;
        if (payload is "web-open" or "web-sync" or "web-close" or "web-activity"
            or "web-net-enable" or "web-net-disable" or "web-net-check")
        {
            command = new LagoonBrowserCommand(payload switch
            {
                "web-open" => LagoonBrowserAction.Open,
                "web-close" => LagoonBrowserAction.Close,
                "web-activity" => LagoonBrowserAction.TradeActivity,
                "web-net-enable" => LagoonBrowserAction.NetworkEnable,
                "web-net-disable" => LagoonBrowserAction.NetworkDisable,
                "web-net-check" => LagoonBrowserAction.NetworkCheck,
                _ => LagoonBrowserAction.Sync,
            });
            return true;
        }

        if (payload.Length is < 9 or > 13)
            return false;

        var dot = payload.IndexOf('.');
        if (dot < 0)
            return false;

        var action = payload[..dot] switch
        {
            "web-page" => LagoonBrowserAction.Page,
            "web-add" => LagoonBrowserAction.Add,
            "web-remove" => LagoonBrowserAction.Remove,
            _ => (LagoonBrowserAction?) null,
        };

        if (action == null || !TryReadPage(payload[(dot + 1)..], out var page))
            return false;

        command = new LagoonBrowserCommand(action.Value, page);
        return true;
    }

    private static bool TryReadPage(string id, out LagoonBrowserPage page)
    {
        page = default;
        if (id.Length == 1 && id[0] is >= '0' and <= '9')
        {
            page = (LagoonBrowserPage) (id[0] - '0');
            return true;
        }

        if (id.Length == 2 && id[0] == '1' && id[1] is >= '0' and <= '9')
        {
            page = (LagoonBrowserPage) (10 + id[1] - '0');
            return true;
        }

        if (id.Length == 2 && id[0] == '2' && id[1] is >= '0' and <= '2')
        {
            page = (LagoonBrowserPage) (20 + id[1] - '0');
            return true;
        }

        return false;
    }
}

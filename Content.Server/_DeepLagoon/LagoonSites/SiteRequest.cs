using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Content.Server._DeepLagoon.LagoonSites;

// Routes are split at the point of entry. Site, account and acting player are
// never taken from the same untrusted object.
public sealed partial record SiteRequest(
    string Action,
    int Request = 0,
    int Site = 0,
    long Id = 0,
    long Before = 0,
    string Text = "",
    string Target = "",
    int Minutes = 0,
    string Query = "",
    string Uid = "",
    string ActorName = "",
    string Display = "",
    string Bio = "",
    bool Enabled = false,
    string Reaction = "",
    long ReplyId = 0,
    int[]? Photos = null,
    int Avatar = 0,
    int Cover = 0,
    int AvatarX = 500,
    int AvatarY = 500,
    int AvatarZoom = 100,
    int CoverX = 500,
    int CoverY = 500,
    int CoverZoom = 100,
    int Slot = 0,
    bool Preview = false,
    string Title = "",
    int File = 0,
    long After = 0,
    string Kind = "",
    long Version = 0,
    long Category = 0,
    long Until = 0,
    long[]? Videos = null,
    string Board = "",
    bool Signed = false,
    bool Sage = false,
    bool Spoiler = false,
    string Token = "",
    string Nonce = "",
    string Asset = "",
    long Units = 0,
    string Address = "",
    string Material = "",
    int Period = 0,
    long From = 0,
    long To = 0,
    int Offset = 0,
    long[]? Posts = null)
{
    internal const int TwinkerReachBatch = 16;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 2,
    };

    public static SiteRequest Parse(string json, bool control = false)
    {
        const int standardLimit = 18_432;
        var maximum = control ? GuestControlLimit : standardLimit;
        if (json.Length == 0 || json.Length > maximum)
            throw Invalid();
        var byteCount = Encoding.UTF8.GetByteCount(json);
        if (byteCount > maximum)
            throw Invalid();

        // Check the route before deserializing a larger Control payload.
        if (byteCount > standardLimit)
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("site", out var site) ||
                site.ValueKind != JsonValueKind.Number || !site.TryGetInt32(out var number) || number != 19 ||
                !root.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String ||
                action.GetString() != "draft")
                throw Invalid();
            return (root.Deserialize<SiteRequest>(Options) ?? throw Invalid()).ValidateGuest(root, control);
        }
        var command = JsonSerializer.Deserialize<SiteRequest>(json, Options) ?? throw Invalid();
        if (command.Action == "reach" || command.Posts != null)
        {
            if (control || command.Site != 12 || command.Action != "reach" || command.Request <= 0 ||
                command.Posts is not { Length: > 0 and <= TwinkerReachBatch } ||
                command.Posts.Any(id => id <= 0) || command.Posts.Distinct().Count() != command.Posts.Length ||
                command != new SiteRequest("reach", command.Request, 12, Posts: command.Posts))
                throw Invalid();
            return command;
        }
        if (command.Site == 20)
            return command.ValidateWorkshop(control);
        if (command.Site == 19)
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            return command.ValidateGuest(document.RootElement, control);
        }
        if (command.Site == 18)
            return json.Length <= 4096 ? command.ValidateArcade(control) : throw Invalid();
        if (command.Site == 17)
            return !control && json.Length <= 1024 ? command.ValidateDeepTrade() : throw Invalid();
        var chatMaterial = !control && command.Site == 15 && (command.Action switch
        {
            "business_save" => command.Material is { Length: <= 1200 },
            "chat_style" or "group_style" => command.Material is "" or "lagoon" or "orbit" or "dawn",
            _ => false,
        });
        if (command.Asset != "" || command.Units != 0 || command.Address != "" || command.Material != "" && !chatMaterial ||
            command.Period != 0 || command.From != 0 || command.To != 0 || command.Offset != 0)
            throw Invalid();

        var news = command.Site == 16;
        var draft = news && !control && command.Action == "save";
        var breddit = command.Site == 14;
        var post = breddit && !control && command.Action is "create" or "reply";
        var chat = command.Site == 15 && !control;
        var message = chat && command.Action is "send" or "edit" or "schedule_save";
        var twinker = command.Site == 12 && !control;
        var twinkerText = twinker && command.Action is "post" or "repost" or "draft_save" or "schedule_save" or "work_publish" or "editor_post";
        var promotion = twinker && command.Action == "promote";
        if (!draft && !post && !message && !twinkerText && json.Length > 8192 ||
            command.Token is not { Length: <= 96 } || command.Nonce is not { Length: <= 64 } ||
            command.Token != "" && (!chat || command.Action is not ("join" or "unlink")) ||
            promotion && !Guid.TryParseExact(command.Nonce, "N", out _) ||
            command.Nonce != "" && !promotion && (!chat || command.Action is not ("send" or "forward" or "sticker_send" or "org_sticker_send")) ||
            command.Board is not { Length: <= 16 } ||
            !breddit && command.Board != "" ||
            !post && (command.Signed || command.Sage || command.Spoiler) ||
            command.Sage && command.Action != "reply" ||
            command.Spoiler && command.Photos is not { Length: > 0 } ||
            breddit && !post && command.Photos != null ||
            !news && (command.Version != 0 || command.Category != 0 || command.Until != 0 || command.Videos != null) ||
            command.Version < 0 || command.Category < 0 || command.Until < 0 ||
            command.Videos is { Length: > 3 } ||
            command.Videos is { } videos && (videos.Any(id => id <= 0) || videos.Distinct().Count() != videos.Length) ||
            command.Action is not { Length: > 0 and <= 24 } || command.Id < 0 || command.Before < 0 ||
            command.Text == null ||
            (draft ? Encoding.UTF8.GetByteCount(command.Text) > 12_288 :
                message ? command.Text.Length > 8192 || command.Text.EnumerateRunes().Count() > 4096 :
                twinkerText ? command.Text.Length > 8000 || command.Text.EnumerateRunes().Count() > 4000 :
                post ? command.Text.Length > 4000 || command.Text.EnumerateRunes().Count() > 2000 :
                command.Text.Length > 1000) ||
            command.Target is not { Length: <= 10 } ||
            command.Query is not { Length: <= 120 } || command.Uid is not { Length: <= 36 } ||
            command.ActorName is not { Length: <= 128 } || command.ActorName.Any(char.IsControl) ||
            command.Minutes is < 0 or > 5256000 || command.ReplyId < 0 ||
            command.Display is not { Length: <= 96 } || command.Bio is not { Length: <= 600 } ||
            command.Reaction is not { Length: <= 12 } || command.Slot < 0 || command.Slot > (news ? 7 : 3) ||
            command.Photos?.Length > (draft ? 7 : 4) ||
            command.Photos is { } files && (files.Any(id => id <= 0) || files.Distinct().Count() != files.Length) ||
            command.Title is not { Length: <= 128 } || command.File < 0 || command.After < 0 ||
            command.Kind is not { Length: <= 10 } || command.Avatar < -1 ||
            command.Cover < (command.Site == 13 && command.Action is "publish" or "edit" ? -2 : -1) ||
            command.AvatarX is < 0 or > 1000 || command.AvatarY is < 0 or > 1000 ||
            command.CoverX is < 0 or > 1000 || command.CoverY is < 0 or > 1000 ||
            command.AvatarZoom is < 100 or > 400 || command.CoverZoom is < 100 or > 400)
            throw Invalid();

        if (control)
        {
            if (command.Site is not (0 or >= 12 and <= 16) || string.IsNullOrWhiteSpace(command.ActorName))
                throw Invalid();
        }
        else if (command.Request <= 0 || command.Site is < 12 or > 16 || command.Uid != "" ||
                 command.Query != "" && !((command.Site is 12 or 14 or 15 or 16 && command.Action == "search") ||
                    (command.Site == 13 && command.Action == "page" && command.Target == "search") ||
                    (command.Site == 15 && command.Action == "business_save")) ||
                 command.ActorName != "")
            throw Invalid();
        if (twinker && command.Action is "editors" or "editor_profiles" or "editor_set" or "editor_post")
        {
            var plain = new SiteRequest(command.Action, command.Request, 12);
            var permitted = command.Action switch
            {
                "editor_set" => plain with { Display = command.Display, Enabled = command.Enabled },
                "editor_post" when command.Id > 0 => plain with { Id = command.Id, Text = command.Text, Photos = command.Photos },
                "editors" or "editor_profiles" => plain with { Before = command.Before },
                _ => throw Invalid(),
            };
            if (permitted != command)
                throw Invalid();
        }
        return command;
    }

    private SiteRequest ValidateArcade(bool control)
    {
        // The playing identity, character, score and timestamp are never part of a request.
        if (control ? Request != 0 || string.IsNullOrWhiteSpace(ActorName) || ActorName.Length > 128
                    : Request <= 0 || ActorName != "")
            throw Invalid();

        var plain = new SiteRequest(Action, Request, 18, ActorName: ActorName);
        var valid = Action switch
        {
            "state" or "start" or "board" => !control && this == plain,
            "submit" or "rename" => !control && Id > 0 && (Action != "submit" || Id <= int.MaxValue) &&
                Text is { Length: <= 128 } && this == (plain with { Id = Id, Text = Text }),
            "scores" or "reports" or "bans" or "journal" => Before >= 0 && Query is { Length: <= 120 } &&
                this == (plain with { Before = Before, Query = Query }),
            "report" or "hide" or "restore" or "resolve" or "unban" or "ban" =>
                (!control || Action != "report") && Id > 0 && Text is { Length: > 0 and <= 1000 } &&
                (Minutes == 0 || Action == "ban" && Minutes is > 0 and <= 5256000) &&
                this == (plain with { Id = Id, Text = Text, Minutes = Minutes }),
            _ => false,
        };
        return valid ? this : throw Invalid();
    }

    // DeepTrade never uses social accounts or accepts a wallet identity, owner or
    // price from the page. Only login and recipient selection take an address.
    private SiteRequest ValidateDeepTrade()
    {
        if (Request <= 0 || Address is not { Length: <= 6 } || Address.Any(c => !char.IsAsciiLetterOrDigit(c)) ||
            Material is not { Length: <= 40 } || Material.Any(c => !char.IsAsciiLetterOrDigit(c)) ||
            Asset is not ("" or "contrib" or "ideas" or "goida") || Units is < 0 or > 1_000_000 ||
            (this with { Asset = "", Units = 0, Address = "", Material = "", Period = 0, From = 0, To = 0,
                Offset = 0, Token = "", Kind = "", Id = 0, Enabled = false, Slot = 0, Title = "" }) != new SiteRequest(Action, Request, 17))
            throw Invalid();

        if (Action is not ("history" or "alert_save" or "chart_prefs" or "chart_save") && (Kind != "" || From != 0 || To != 0 || Offset != 0) ||
            Action is not ("market" or "watch" or "alert_save" or "chart_prefs" or "chart_save" or "trade_report") && (Material != "" || Period != 0) ||
            Action != "alert_delete" && Id != 0 || Action != "watch" && Enabled ||
            Action != "confirm" && Token != "" || Action is not ("chart_save" or "chart_delete") && Slot != 0 ||
            Action != "chart_save" && Title != "" ||
            Action is not ("login" or "first" or "transfer") && Address != "")
            throw Invalid();

        var valid = Action switch
        {
            "market" => Asset != "" && Units > 0 && Period is 1 or 6 or 24 or 168,
            "buy" or "sell" => Asset != "" && Units > 0,
            "transfer" => Asset != "" && Units > 0 && Address.Length == 6,
            "deposit" => Asset != "",
            "history" => Units == 0 && Kind is { Length: <= 12 } && From >= 0 && To >= 0 &&
                (To == 0 || From <= To) && Offset is >= 0 and <= 100_000,
            "watch" => Units == 0 && Period == 0 && (Asset.Length > 0) != (Material.Length > 0),
            "chart_prefs" => Asset.Length > 0 && Period is 1 or 6 or 24 or 168 && Units is >= 0 and <= 7 &&
                Kind is ("" or "ocean" or "ember" or "mono") && From == 0 && To == 0 && Offset == 0,
            "chart_save" => Slot is >= 1 and <= 8 && Title is { Length: > 0 and <= 32 } && !Title.Any(char.IsControl) &&
                Asset.Length > 0 && Period is 1 or 6 or 24 or 168 && Units is >= 0 and <= 7 &&
                Kind is ("" or "ocean" or "ember" or "mono") && From == 0 && To == 0 && Offset == 0,
            "chart_delete" => Units == 0 && Asset == "" && Slot is >= 1 and <= 8,
            "trade_report" => Units == 0 && Asset == "" && Material == "" && Period is 7 or 30 or 90,
            "alert_save" => Units == 0 && Period == 0 && (Asset.Length > 0) != (Material.Length > 0) &&
                Kind is ("above" or "below") && From is > 0 and <= 1_000_000_000_000 && To == 0 && Offset == 0,
            "alert_delete" => Units == 0 && Asset == "" && Id > 0,
            "confirm" => Units == 0 && Asset == "" && Token is { Length: 32 } && Guid.TryParseExact(Token, "N", out _),
            "login" or "first" => Units == 0 && Asset == "" && Address.Length == 6,
            "wallet" or "create" or "change" or "logout" or "portfolio" => Units == 0 && Asset == "",
            _ => false,
        };
        return valid ? this with { Address = Address.ToUpperInvariant() } : throw Invalid();
    }

    public string Body(bool reason = true)
    {
        var trimmed = Text.Trim();
        if (trimmed.Length == 0 || Text.EnumerateRunes().Count() > 500 ||
            Text.Any(c => char.IsControl(c) && c != '\n' && c != '\r' && c != '\t'))
            throw new ArgumentException(reason ? "invalid_reason" : "invalid_request");

        return trimmed;
    }

    public static ArgumentException Invalid() => new("invalid_request");
}

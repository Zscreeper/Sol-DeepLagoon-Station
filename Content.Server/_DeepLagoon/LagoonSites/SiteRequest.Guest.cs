using System.Linq;
using System.Text.Json;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial record SiteRequest
{
    private const int GuestDocumentEncodedLimit = (LagoonSitesStore.GuestDocumentLimit + 2) / 3 * 4;
    private const int GuestSaveEncodedLimit = (LagoonSitesStore.GuestSaveLimit + 2) / 3 * 4;
    // The loopback Control endpoint allows up to 8 MB on the wire. Escaping
    // changes the JSON byte count, so cap the decoded base64 field separately.
    private const int GuestControlLimit = 8_000_000;

    private SiteRequest ValidateGuest(JsonElement root, bool control)
    {
        if (control ? Request != 0 || ActorName is not { Length: > 0 and <= 128 } ||
                string.IsNullOrWhiteSpace(ActorName) || ActorName.Any(char.IsControl)
            : Request <= 0 || ActorName != "")
            throw Invalid();

        var slug = LagoonSitesStore.IsGuestSlug(Address);
        var validOffset = Offset is >= 0 and <= 100_000;
        var reason = Text is { Length: > 0 and <= 1000 };
        var fields = Action switch
        {
            "search" when !control && Query is { Length: <= 120 } && validOffset => "query offset",
            "open" when !control && slug && Version >= 0 => "address version",
            "check" when !control && slug => "address",
            "save" when !control && Id > 0 && Version > 0 && After is >= 0 and < long.MaxValue &&
                Text is { Length: > 0 and <= GuestSaveEncodedLimit } => "id version after text",
            "report" when !control && Id > 0 && Version > 0 && reason => "id version text",
            "bookmarks" when !control => "",
            "bookmark" when !control && slug => "address enabled",
            "list" or "reports" or "journal" when validOffset => "offset",
            "versions" when Id > 0 && validOffset => "id offset",
            "hide" when Id > 0 && Version > 0 && reason => "id version text",
            "resolve" when Id > 0 && reason => "id text",
            "draft" when control && Id >= 0 && Version >= 0 && (Id != 0 || Version == 0) && slug &&
                Title is { Length: > 0 and <= 80 } && Bio is { Length: <= 500 } && Query is { Length: <= 120 } &&
                Text is { Length: > 0 and <= GuestDocumentEncodedLimit } =>
                "id version address title bio query enabled text",
            "publish" or "unpublish" or "restore" or "rollback"
                when control && Id > 0 && Version > 0 && After >= 0 && reason => "id version after text",
            _ => null,
        };
        if (fields == null)
            throw Invalid();

        var allowed = new HashSet<string>(fields.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal)
        {
            "site", "action", control ? "actor_name" : "request",
        };
        foreach (var property in root.EnumerateObject())
        {
            if (!allowed.Remove(property.Name) || property.Value.ValueKind == JsonValueKind.Null)
                throw Invalid();
        }
        return this;
    }
}

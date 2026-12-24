using System.Linq;

namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private object ReadSocialEditors(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        if (!IsCreator(identity, actor.Uid))
            throw new ArgumentException("forbidden");
        var rows = ContentRows("""
            SELECT a.id,a.login FROM tw_editors e JOIN accounts a ON a.id=e.editor_id
            WHERE e.profile_id=$p0 AND a.site=12 AND a.password_hash IS NOT NULL AND a.id<$p1
            ORDER BY a.id DESC LIMIT 20
            """, row => new { id = row.GetInt64(0), login = row.GetString(1) }, identity.Id, Cursor(req.Before));
        return new { rows };
    }

    private void SetSocialEditor(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        if (!IsCreator(identity, actor.Uid) || req.Enabled && OwnerTier(identity.Id) < 4)
            throw new ArgumentException("forbidden");
        var login = req.Display.Trim();
        if (login.StartsWith('@'))
            login = login[1..];
        if (login.Length is < 3 or > 32 || login.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
            throw SiteRequest.Invalid();

        var editor = Number("""
            SELECT id FROM accounts WHERE site=12 AND login_key=$p0 AND password_hash IS NOT NULL
                AND owner_uid<>$p1
            """, login.ToUpperInvariant(), actor.Uid);
        if (editor == 0)
            throw new ArgumentException("not_found");
        var changed = req.Enabled
            ? ExecuteContent("INSERT OR IGNORE INTO tw_editors VALUES($p0,$p1)", identity.Id, editor)
            : ExecuteContent("DELETE FROM tw_editors WHERE profile_id=$p0 AND editor_id=$p1", identity.Id, editor);
        if (changed != 0)
            AuditSocial(actor, req.Enabled ? "editor_grant" : "editor_revoke", identity.Id, editor, "editor");
    }

    private const string ActiveSocialEditorialProfile = """
        a.site=12 AND a.password_hash IS NOT NULL AND COALESCE(pr.private,0)=0
        AND rights.tier>=4 AND rights.until>$p1
        """;

    private object ReadSocialEditorProfiles(SiteRequest req, SiteIdentity identity, SiteActor actor)
    {
        if (!IsCreator(identity, actor.Uid))
            throw new ArgumentException("forbidden");
        var rows = ContentRows($"""
            SELECT a.id,a.login FROM tw_editors e JOIN accounts a ON a.id=e.profile_id
            LEFT JOIN tw_profiles pr ON pr.account_id=a.id JOIN plus_access rights ON rights.uid=a.owner_uid
            WHERE e.editor_id=$p0 AND {ActiveSocialEditorialProfile} AND a.id<$p2
            ORDER BY a.id DESC LIMIT 20
            """, row => new { id = row.GetInt64(0), login = row.GetString(1) }, identity.Id, Now, Cursor(req.Before));
        return new { rows, text_limit = PremiumLimit("twinker.text", 4, 500, 500, 1000, 2000, 4000) };
    }

    private void PublishSocialEditorialPost(SiteRequest req, SiteIdentity editor, SiteActor actor, TwinkerImages images)
    {
        if (!IsCreator(editor, actor.Uid) || Number($"""
                SELECT 1 FROM tw_editors e JOIN accounts a ON a.id=e.profile_id
                LEFT JOIN tw_profiles pr ON pr.account_id=a.id JOIN plus_access rights ON rights.uid=a.owner_uid
                WHERE e.editor_id=$p0 AND {ActiveSocialEditorialProfile} AND a.id=$p2
                """, editor.Id, Now, req.Id) == 0)
            throw new ArgumentException("forbidden");

        if (PublicationBlocked(editor, actor.Uid) || PublicationBlocked(Twinker, req.Id, actor.Uid))
            throw new ArgumentException("blocked");
        PublishSocialPost(req, req.Id, actor, images);
    }
}

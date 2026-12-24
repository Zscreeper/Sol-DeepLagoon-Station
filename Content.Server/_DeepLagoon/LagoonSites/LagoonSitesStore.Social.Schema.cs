namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private void InitializeSocial()
    {
        ExecuteContent("""
            CREATE TABLE IF NOT EXISTS tw_profiles (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
                version_id INTEGER NOT NULL DEFAULT 0,
                private INTEGER NOT NULL DEFAULT 0,
                pinned INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS tw_versions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                account_id INTEGER NOT NULL REFERENCES accounts(id),
                display TEXT NOT NULL,
                bio TEXT NOT NULL,
                avatar INTEGER NOT NULL DEFAULT 0,
                cover INTEGER NOT NULL DEFAULT 0,
                created INTEGER NOT NULL,
                actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL,
                character TEXT NOT NULL,
                hidden INTEGER NOT NULL DEFAULT 0,
                retired INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tw_version_retention ON tw_versions(retired) WHERE retired>0;
            CREATE TABLE IF NOT EXISTS tw_comments (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                post_id INTEGER NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id),
                reply_id INTEGER NOT NULL DEFAULT 0,
                body TEXT NOT NULL,
                created INTEGER NOT NULL,
                actor_uid TEXT NOT NULL,
                actor_name TEXT NOT NULL,
                character TEXT NOT NULL,
                hidden INTEGER NOT NULL DEFAULT 0,
                deleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tw_post_comments ON tw_comments(post_id,id);
            CREATE INDEX IF NOT EXISTS tw_comment_replies ON tw_comments(reply_id) WHERE reply_id>0;
            CREATE INDEX IF NOT EXISTS tw_comment_retention ON tw_comments(deleted) WHERE deleted>0;
            CREATE INDEX IF NOT EXISTS tw_profile_posts ON posts(account_id,id) WHERE site=12 AND hidden=0 AND deleted=0;
            CREATE TABLE IF NOT EXISTS tw_follows (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                follower_id INTEGER NOT NULL REFERENCES accounts(id),
                followed_id INTEGER NOT NULL REFERENCES accounts(id),
                accepted INTEGER NOT NULL,
                created INTEGER NOT NULL,
                UNIQUE(follower_id,followed_id),
                CHECK(follower_id<>followed_id)
            );
            CREATE INDEX IF NOT EXISTS tw_follows_inbound ON tw_follows(followed_id,accepted,id);
            CREATE INDEX IF NOT EXISTS tw_follows_outbound ON tw_follows(follower_id,accepted,id);
            CREATE TABLE IF NOT EXISTS tw_reactions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL,
                item_id INTEGER NOT NULL,
                post_id INTEGER NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
                comment_id INTEGER REFERENCES tw_comments(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id),
                reaction TEXT NOT NULL,
                UNIQUE(kind,item_id,account_id)
            );
            CREATE INDEX IF NOT EXISTS tw_reactors ON tw_reactions(kind,item_id,id);
            CREATE INDEX IF NOT EXISTS tw_post_reactions ON tw_reactions(post_id);
            CREATE INDEX IF NOT EXISTS tw_comment_reactions ON tw_reactions(comment_id);
            CREATE TABLE IF NOT EXISTS tw_reaction_counts (
                kind TEXT NOT NULL,
                item_id INTEGER NOT NULL,
                reaction TEXT NOT NULL,
                count INTEGER NOT NULL,
                PRIMARY KEY(kind,item_id,reaction)
            ) WITHOUT ROWID;
            CREATE TRIGGER IF NOT EXISTS tw_count_added_reaction AFTER INSERT ON tw_reactions BEGIN
                INSERT INTO tw_reaction_counts VALUES(NEW.kind,NEW.item_id,NEW.reaction,1)
                ON CONFLICT(kind,item_id,reaction) DO UPDATE SET count=count+1;
            END;
            CREATE TRIGGER IF NOT EXISTS tw_count_removed_reaction AFTER DELETE ON tw_reactions BEGIN
                UPDATE tw_reaction_counts SET count=count-1
                WHERE kind=OLD.kind AND item_id=OLD.item_id AND reaction=OLD.reaction;
                DELETE FROM tw_reaction_counts
                WHERE kind=OLD.kind AND item_id=OLD.item_id AND reaction=OLD.reaction AND count=0;
            END;
            CREATE TRIGGER IF NOT EXISTS tw_count_changed_reaction AFTER UPDATE OF reaction ON tw_reactions
            WHEN OLD.reaction<>NEW.reaction BEGIN
                UPDATE tw_reaction_counts SET count=count-1
                WHERE kind=OLD.kind AND item_id=OLD.item_id AND reaction=OLD.reaction;
                DELETE FROM tw_reaction_counts
                WHERE kind=OLD.kind AND item_id=OLD.item_id AND reaction=OLD.reaction AND count=0;
                INSERT INTO tw_reaction_counts VALUES(NEW.kind,NEW.item_id,NEW.reaction,1)
                ON CONFLICT(kind,item_id,reaction) DO UPDATE SET count=count+1;
            END;
            CREATE TABLE IF NOT EXISTS tw_notifications (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                recipient_id INTEGER NOT NULL REFERENCES accounts(id),
                author_id INTEGER NOT NULL REFERENCES accounts(id),
                kind TEXT NOT NULL,
                post_id INTEGER NOT NULL DEFAULT 0,
                comment_id INTEGER NOT NULL DEFAULT 0,
                created INTEGER NOT NULL,
                count INTEGER NOT NULL DEFAULT 1,
                read INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tw_inbox ON tw_notifications(recipient_id,id);
            CREATE INDEX IF NOT EXISTS tw_unread_inbox ON tw_notifications(recipient_id,id) WHERE read=0;
            CREATE INDEX IF NOT EXISTS tw_reaction_groups ON tw_notifications(recipient_id,post_id,comment_id,id)
                WHERE kind='reaction' AND read=0;
            CREATE INDEX IF NOT EXISTS tw_notification_retention ON tw_notifications(created);
            CREATE INDEX IF NOT EXISTS tw_post_notifications ON tw_notifications(post_id,comment_id);
            CREATE TABLE IF NOT EXISTS tw_reaction_notifiers (
                notification_id INTEGER NOT NULL REFERENCES tw_notifications(id) ON DELETE CASCADE,
                author_id INTEGER NOT NULL REFERENCES accounts(id),
                PRIMARY KEY(notification_id,author_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tw_reposts (
                post_id INTEGER PRIMARY KEY REFERENCES posts(id) ON DELETE CASCADE,
                original_id INTEGER REFERENCES posts(id) ON DELETE SET NULL,
                account_id INTEGER NOT NULL REFERENCES accounts(id), UNIQUE(account_id,original_id)
            );
            CREATE INDEX IF NOT EXISTS tw_repost_original ON tw_reposts(original_id);
            CREATE TABLE IF NOT EXISTS tw_pins (
                post_id INTEGER PRIMARY KEY REFERENCES posts(id) ON DELETE CASCADE,
                account_id INTEGER NOT NULL REFERENCES accounts(id), created INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS tw_pins_account ON tw_pins(account_id,created DESC,post_id DESC);
            INSERT OR IGNORE INTO tw_pins(post_id,account_id,created)
                SELECT p.id,t.account_id,p.created FROM tw_profiles t JOIN posts p ON p.id=t.pinned AND p.account_id=t.account_id;
            UPDATE tw_profiles SET pinned=0 WHERE pinned<>0;
            CREATE TABLE IF NOT EXISTS tw_work (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
                actor_uid TEXT NOT NULL, actor_name TEXT NOT NULL, character TEXT NOT NULL,
                body TEXT NOT NULL, due INTEGER NOT NULL, touched INTEGER NOT NULL, failed INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS tw_work_owner ON tw_work(account_id,due,id);
            CREATE INDEX IF NOT EXISTS tw_work_due ON tw_work(due,id) WHERE due>0 AND failed=0;
            CREATE TABLE IF NOT EXISTS tw_work_photos (
                work_id INTEGER NOT NULL REFERENCES tw_work(id) ON DELETE CASCADE, slot INTEGER NOT NULL,
                media_id INTEGER NOT NULL REFERENCES tw_media(id), PRIMARY KEY(work_id,slot)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS tw_work_photo_refs ON tw_work_photos(media_id);
            CREATE TABLE IF NOT EXISTS tw_profile_styles (
                account_id INTEGER PRIMARY KEY REFERENCES accounts(id), style TEXT NOT NULL,
                frame TEXT NOT NULL, theme TEXT NOT NULL, animate INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS tw_impressions (
                post_id INTEGER NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, PRIMARY KEY(post_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tw_feed_reach (
                post_id INTEGER NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
                uid TEXT NOT NULL, PRIMARY KEY(post_id,uid)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS tw_promotions (
                nonce TEXT PRIMARY KEY, post_id INTEGER NOT NULL, creator TEXT NOT NULL,
                account_id INTEGER NOT NULL REFERENCES accounts(id), spender TEXT NOT NULL, started INTEGER NOT NULL,
                expires INTEGER NOT NULL DEFAULT 0, paid INTEGER NOT NULL, placement TEXT NOT NULL DEFAULT 'promote'
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS tw_promoted_post ON tw_promotions(post_id,expires);
            CREATE INDEX IF NOT EXISTS tw_promoted_owner ON tw_promotions(creator,started);
            CREATE TABLE IF NOT EXISTS tw_editors (
                profile_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
                editor_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
                PRIMARY KEY(profile_id,editor_id), CHECK(profile_id<>editor_id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS tw_editors_by_editor ON tw_editors(editor_id,profile_id);
            """);
        if (Number("SELECT COUNT(*) FROM pragma_table_info('tw_promotions') WHERE name='placement'") == 0)
            ExecuteContent("ALTER TABLE tw_promotions ADD COLUMN placement TEXT NOT NULL DEFAULT 'promote'");
        ExecuteContent("CREATE INDEX IF NOT EXISTS tw_active_promotions ON tw_promotions(placement,expires) WHERE expires>0");
    }

    private void PruneSocial(long cutoff)
    {
        ExecuteContent("DELETE FROM tw_notifications WHERE created<=$p0", cutoff);
        ExecuteContent("DELETE FROM tw_promotions WHERE started<=$p0 AND expires<>0", cutoff);
        ExecuteContent("DELETE FROM tw_work WHERE touched<=$p0 AND (due=0 OR failed<>0)", cutoff);
        ExecuteContent("""
            DELETE FROM tw_versions WHERE retired>0 AND retired<=$p0
            AND NOT EXISTS (SELECT 1 FROM tw_cases WHERE kind='profile' AND item_id=tw_versions.id)
            """, cutoff);
        ExecuteContent("""
            DELETE FROM tw_comments WHERE deleted>0 AND deleted<=$p0
            AND NOT EXISTS (SELECT 1 FROM tw_cases WHERE kind='comment' AND item_id=tw_comments.id)
            AND NOT EXISTS (SELECT 1 FROM tw_comments reply WHERE reply.reply_id>0 AND reply.reply_id=tw_comments.id)
            """, cutoff);
        ExecuteContent("""
            DELETE FROM tw_reactions WHERE comment_id IN (
                SELECT c.id FROM tw_comments c WHERE c.deleted>0 AND c.deleted<=$p0
                AND NOT EXISTS (SELECT 1 FROM tw_cases WHERE kind='comment' AND item_id=c.id)
            )
            """, cutoff);
        ExecuteContent("""
            UPDATE tw_comments SET body='',actor_uid='',actor_name='',character=''
            WHERE deleted>0 AND deleted<=$p0 AND (body<>'' OR actor_uid<>'' OR actor_name<>'' OR character<>'')
            AND NOT EXISTS (SELECT 1 FROM tw_cases WHERE kind='comment' AND item_id=tw_comments.id)
            """, cutoff);
    }
}

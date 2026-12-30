-- Kreyol Music playlists: comments and emoji reactions on fans' playlists, like on articles and events. Every comment is
-- stored 'inactive' until a moderator approves it (002_social.sql). Deleting a playlist deletes what was said under it.
-- Requires 002_social.sql and 023_playlists.sql. Additive only: two checks also accept 'playlist', and one trigger is
-- added, so the site's previous version keeps working: run it BEFORE deploying the new version. Safe to run twice.
-- Rollback: database/fans/031_playlist_comments.down.sql

begin;

alter table fans.comment drop constraint if exists comment_target_type;
alter table fans.comment add constraint comment_target_type check (target_type in ('news', 'event', 'thread', 'playlist'));
alter table fans.reaction drop constraint if exists reaction_target_type;
alter table fans.reaction add constraint reaction_target_type check (target_type in ('news', 'event', 'thread', 'playlist'));

-- Also runs when a playlist goes because its fan deleted their account.
create or replace function fans.fn_playlist_social_delete()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
    delete from fans.comment c where c.target_type = 'playlist' and c.target_id = old.playlist_id;
    delete from fans.reaction r where r.target_type = 'playlist' and r.target_id = old.playlist_id;
    return null;
end $$;
revoke all on function fans.fn_playlist_social_delete() from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on function fans.fn_playlist_social_delete() from anon, authenticated;
    end if;
end $$;

create or replace trigger playlist_social_delete after delete on fans.playlist
    for each row execute function fans.fn_playlist_social_delete();

commit;

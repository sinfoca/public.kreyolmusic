-- Rollback of 031_playlist_comments.sql: DELETES every comment and reaction on playlists (the playlists stay).
-- Deploy the site's previous version first.
begin;
drop trigger if exists playlist_social_delete on fans.playlist;
drop function if exists fans.fn_playlist_social_delete();
delete from fans.comment where target_type = 'playlist';
delete from fans.reaction where target_type = 'playlist';
alter table fans.comment drop constraint if exists comment_target_type;
alter table fans.comment add constraint comment_target_type check (target_type in ('news', 'event', 'thread'));
alter table fans.reaction drop constraint if exists reaction_target_type;
alter table fans.reaction add constraint reaction_target_type check (target_type in ('news', 'event', 'thread'));
commit;

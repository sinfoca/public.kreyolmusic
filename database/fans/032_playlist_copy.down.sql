-- Rollback of 032_playlist_copy.sql: removes its function. Playlists made with it stay.
-- Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_playlist_copy(uuid, bigint, text, integer[], timestamptz);
commit;

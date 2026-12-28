-- Rollback of 008_music_search_functions.sql.
drop function if exists public.fn_public_track_search(text, integer, integer);

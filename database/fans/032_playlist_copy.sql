-- Kreyol Music playlists: "Start from this playlist". A fan makes a playlist of their own from the songs they picked on
-- someone's shared one (/{lang}/playlists/copy). It starts unreviewed, like any new playlist.
-- Requires 023_playlists.sql. Additive only: one new function, so the site's previous version keeps working: run it
-- BEFORE deploying the new version. Safe to run twice. Rollback: database/fans/032_playlist_copy.down.sql

begin;

-- Returns the new playlist's id and 'ok', or null and 'not_found' (the fan can't open the source), 'invalid' (no song
-- picked, or a bad name), 'too_many' or 'not_allowed'. Songs that aren't in the source are ignored; its order is kept.
create or replace function fans.fn_public_playlist_copy(p_member_id uuid, p_source_id bigint, p_title text,
    p_track_ids integer[], p_now timestamptz)
returns table (playlist_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare v_id bigint; v_outcome text;
begin
    if not exists (select from fans.fn_public_playlist_item(p_source_id, p_member_id)) then
        return query select null::bigint, 'not_found'::text; return;
    end if;
    if not exists (select from fans.playlist_track t where t.playlist_id = p_source_id and t.track_id = any (p_track_ids)
                   and fans.fn_public_playlist_track_ok(t.track_id)) then
        return query select null::bigint, 'invalid'::text; return;
    end if;
    select s.playlist_id, s.outcome into v_id, v_outcome
    from fans.fn_public_playlist_save(p_member_id, null, p_title, null, 'link', p_now) s;
    if v_outcome = 'ok' then
        insert into fans.playlist_track (playlist_id, track_id, position, added_at)
        select v_id, t.track_id, row_number() over (order by t.position), p_now
        from fans.playlist_track t
        where t.playlist_id = p_source_id and t.track_id = any (p_track_ids) and fans.fn_public_playlist_track_ok(t.track_id);
    end if;
    return query select v_id, v_outcome;
end $$;

do $$ begin
    revoke all on function fans.fn_public_playlist_copy(uuid, bigint, text, integer[], timestamptz) from public;
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on function fans.fn_public_playlist_copy(uuid, bigint, text, integer[], timestamptz) from anon, authenticated;
    end if;
    if exists (select from pg_roles where rolname = 'kreyol_web') then
        grant execute on function fans.fn_public_playlist_copy(uuid, bigint, text, integer[], timestamptz) to kreyol_web;
    end if;
end $$;

commit;

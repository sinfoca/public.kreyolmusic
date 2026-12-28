-- Music search: tracks whose title or a credited public artist matches, with their album, for the search box on
-- /{lang}/music and on each label page. Only active tracks of public releases (release and label 'ac').
-- The track number is the track's place on its album page (active tracks with a title, by track id), so a result
-- links straight to the album and plays that track.
-- Additive only: one new read-only function. Rollback: database/public/008_music_search_functions.down.sql

begin;

-- p_label_id: 0 = every label.
create or replace function public.fn_public_track_search(p_pattern text, p_label_id integer, p_limit integer)
returns table (track_id integer, track_title text, track_number integer, duration_seconds integer, platform_url text,
               artists text, release_id bigint, release_title text, cover_url text, release_date date, label_id integer)
language sql stable security definer set search_path = '' as $$
    with tracks as (
        select t.track_id, btrim(t.track_title) as title, t.track_duration_seconds, t.track_external_platform_url1,
               t.release_id,
               row_number() over (partition by t.release_id order by t.track_id)::integer as track_number
        from public.ttrack t
        where t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> ''
    )
    select tr.track_id::integer, tr.title::text, tr.track_number, tr.track_duration_seconds::integer,
           tr.track_external_platform_url1::text,
           (select string_agg(distinct btrim(a.artist_name), ', ')
            from public.ttrackartist ta join public.tartist a on a.artist_id = ta.artist_id
            where ta.track_id = tr.track_id and public.fn_public_artist_is_public(a.artist_id))::text,
           rel.release_id::bigint, btrim(rel.release_title)::text, rel.release_cover_url::text, rel.release_date,
           rel.label_id::integer
    from tracks tr
    join public.trelease rel on rel.release_id = tr.release_id
    where p_pattern <> ''
      and (p_label_id = 0 or rel.label_id = p_label_id)
      and public.fn_public_release_is_public(rel.release_id)
      and (tr.title ilike p_pattern
           or exists (select 1 from public.ttrackartist ta join public.tartist a on a.artist_id = ta.artist_id
                      where ta.track_id = tr.track_id and a.artist_name ilike p_pattern
                        and public.fn_public_artist_is_public(a.artist_id)))
    order by (tr.title ilike p_pattern) desc,
             case when rel.release_date >= date '1900-01-01' then rel.release_date end desc nulls last,
             rel.release_id desc, tr.track_number
    limit greatest(p_limit, 0)
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname = 'fn_public_track_search'
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;

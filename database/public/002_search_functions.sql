-- Site search (/{lang}/search?q=). Read-only, same visibility rules as 001_public_functions.sql.
-- News and artists reuse fn_public_news_page and fn_public_artist_page (they take p_pattern).
-- p_pattern is an ILIKE pattern built by the app with \ % _ escaped. Safe to run more than once.

-- Visible events whose title or summary (in p_lang, else the original text) matches; upcoming first,
-- then the most recent. p_today is the site's "today" (the app passes it so tests can fix the date).
create or replace function public.fn_public_event_search(p_lang text, p_pattern text, p_today date, p_limit integer)
returns table (event_id bigint, site_id smallint, date_start timestamp, date_end timestamp, kind text,
               event_media text, event_media_content text, lang text, title text, summary text, english_title text)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, e.site_id::smallint, e.event_date_start::timestamp, e.event_date_end::timestamp,
           coalesce(lower(e.object_category), 'event')::text,
           e.event_media::text, e.event_media_content::text,
           coalesce(l.el_lang, o.el_lang)::text, coalesce(l.el_title, o.el_title)::text,
           coalesce(l.el_short_description, o.el_short_description)::text, en.el_title::text
    from public.tevent e
    left join public.tevent_localized l
           on l.event_id = e.event_id and l.el_lang = p_lang and nullif(btrim(l.el_title), '') is not null
    left join lateral (
        select x.el_lang, x.el_title, x.el_short_description
        from public.tevent_localized x
        where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
        order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id
        limit 1) o on true
    left join public.tevent_localized en on en.event_id = e.event_id and en.el_lang = 'en'
    where e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
      and e.event_date_start is not null
      and coalesce(l.el_title, o.el_title) is not null
      and p_pattern <> ''
      and (coalesce(l.el_title, o.el_title) ilike p_pattern
           or coalesce(l.el_short_description, o.el_short_description) ilike p_pattern)
    order by (coalesce(e.event_date_end, e.event_date_start) >= p_today) desc,
             case when coalesce(e.event_date_end, e.event_date_start) >= p_today then e.event_date_start end asc,
             e.event_date_start desc, e.event_id desc
    limit p_limit
$$;

-- Public releases whose title, one of their active track titles, or a credited public artist matches.
create or replace function public.fn_public_release_search(p_pattern text, p_limit integer)
returns table (release_id bigint, label_id integer, release_title text, cover_url text, release_date date)
language sql stable security definer set search_path = '' as $$
    select rel.release_id::bigint, rel.label_id::integer, btrim(rel.release_title)::text, rel.release_cover_url::text,
           rel.release_date
    from public.trelease rel
    where public.fn_public_release_is_public(rel.release_id)
      and p_pattern <> ''
      and (rel.release_title ilike p_pattern
           or exists (select 1 from public.ttrack t
                      where t.release_id = rel.release_id and t.track_status = 'ac' and t.track_title ilike p_pattern)
           or exists (select 1 from public.ttrack t
                      join public.ttrackartist ta on ta.track_id = t.track_id
                      join public.tartist a on a.artist_id = ta.artist_id
                      where t.release_id = rel.release_id and t.track_status = 'ac'
                        and a.artist_name ilike p_pattern and public.fn_public_artist_is_public(a.artist_id)))
    order by (rel.release_title ilike p_pattern) desc,
             case when rel.release_date >= date '1900-01-01' then rel.release_date end desc nulls last,
             rel.release_id desc
    limit p_limit
$$;

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname in ('fn_public_event_search', 'fn_public_release_search')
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

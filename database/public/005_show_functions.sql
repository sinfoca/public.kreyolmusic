-- Shows (/{lang}/shows): radio shows and podcasts from tshow, their episodes, and the events
-- that belong to them (tevent.object_category = 'show' and object_category_id = show_id). Read-only.
-- Safe to run more than once.

-- Active shows of a culture (p_site_id > 0) or of every culture (0), with their published episode counts.
create or replace function public.fn_public_show_list(p_site_id integer)
returns table (show_id integer, site_id integer, show_type text, show_title text, show_desc text,
               cover_url text, show_language text, episode_count bigint)
language sql stable security definer set search_path = '' as $$
    select s.show_id::integer, s.site_id::integer, nullif(btrim(s.show_type), '')::text, btrim(s.show_title)::text,
           nullif(btrim(s.show_desc), '')::text, nullif(btrim(s.show_cover_url), '')::text,
           nullif(btrim(s.show_language), '')::text,
           (select count(*) from public.tshow_episode e
            where e.show_id = s.show_id and lower(e.episode_status) in ('ac', 'published'))
    from public.tshow s
    where s.show_status = 'ac' and nullif(btrim(s.show_title), '') is not null
      and (p_site_id = 0 or s.site_id = p_site_id)
    order by s.show_id
$$;

-- One active show with its host. The host's profile link is only offered when the profile is public.
create or replace function public.fn_public_show_item(p_show_id integer)
returns table (show_id integer, site_id integer, show_type text, show_title text, show_desc text,
               cover_url text, show_language text, show_url text,
               host_id integer, host_name text, host_image_url text, host_position text, host_is_public boolean)
language sql stable security definer set search_path = '' as $$
    select s.show_id::integer, s.site_id::integer, nullif(btrim(s.show_type), '')::text, btrim(s.show_title)::text,
           nullif(btrim(s.show_desc), '')::text, nullif(btrim(s.show_cover_url), '')::text,
           nullif(btrim(s.show_language), '')::text, nullif(btrim(s.show_url), '')::text,
           a.artist_id::integer, btrim(a.artist_name)::text, nullif(btrim(a.artist_img_url), '')::text,
           nullif(btrim(a.artist_position), '')::text,
           coalesce(public.fn_public_artist_is_public(a.artist_id), false)
    from public.tshow s
    left join public.tartist a on a.artist_id = s.host_artist_id and a.artist_status = 'ac'
    where s.show_id = p_show_id and s.show_status = 'ac' and nullif(btrim(s.show_title), '') is not null
$$;

-- A show's published episodes, newest first.
create or replace function public.fn_public_show_episode_list(p_show_id integer)
returns table (episode_id integer, episode_title text, episode_desc text, episode_number integer,
               season_number integer, audio_url text, video_url text, cover_url text,
               published_at timestamp, duration_seconds integer)
language sql stable security definer set search_path = '' as $$
    select e.episode_id::integer, btrim(e.episode_title)::text, nullif(btrim(e.episode_desc), '')::text,
           e.episode_number::integer, e.season_number::integer, nullif(btrim(e.audio_url), '')::text,
           nullif(btrim(e.video_url), '')::text, nullif(btrim(e.cover_url), '')::text,
           e.published_at::timestamp, e.duration_seconds::integer
    from public.tshow_episode e
    join public.tshow s on s.show_id = e.show_id and s.show_status = 'ac'
    where e.show_id = p_show_id and lower(e.episode_status) in ('ac', 'published')
      and nullif(btrim(e.episode_title), '') is not null
    order by e.published_at desc nulls last, e.season_number desc nulls last, e.episode_number desc nulls last,
             e.episode_id desc
$$;

-- A show's visible events (same columns and rules as fn_public_event_list), newest first.
create or replace function public.fn_public_show_event_list(p_show_id integer, p_lang text)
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
      and lower(e.object_category) = 'show' and e.object_category_id = p_show_id
      and coalesce(l.el_title, o.el_title) is not null
    order by e.event_date_start desc, e.event_id desc
$$;

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname in ('fn_public_show_list', 'fn_public_show_item',
            'fn_public_show_episode_list', 'fn_public_show_event_list')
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

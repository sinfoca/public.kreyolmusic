-- Read functions for the public website (kreyolmusic.com). The web app calls only these:
-- it has no inline SQL. Naming: fn_public_<subject>_<item|list|page>, parameters p_<name>.
--
-- Every function is STABLE, SECURITY DEFINER and runs with an empty search_path, so every name
-- is schema-qualified and the web's database role needs only EXECUTE (no table rights).
-- Each returns published, active content only; visibility rules live here, in one place.
--
-- Idempotent: safe to run again after an edit (create or replace).
-- Undo: 001_public_functions.down.sql.

-- ---- Shared rules ------------------------------------------------------------------------------

-- Category and subcategory translations use 'cn' and 'jp' where articles use 'zh' and 'ja'.
create or replace function public.fn_public_taxonomy_lang(p_lang text)
returns text language sql immutable set search_path = '' as $$
    select case p_lang when 'zh' then 'cn' when 'ja' then 'jp' else p_lang end
$$;

-- Public artist: active, marked as collaborating, and without an active staff role.
create or replace function public.fn_public_artist_is_public(p_artist_id bigint)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (
        select 1 from public.tartist a
        where a.artist_id = p_artist_id and a.artist_status = 'ac' and coalesce(a.artist_collaborating, false)
          and not exists (select 1 from public.tartistrolelink sl
                          join public.tartistrole sr on sr.ar_id = sl.ar_id
                          where sl.artist_id = a.artist_id and sl.arlink_status = 'active'
                            and coalesce(sr.ar_is_staff, false)))
$$;

-- Public release: active, on an active label.
create or replace function public.fn_public_release_is_public(p_release_id bigint)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (
        select 1 from public.trelease rel
        join public.tlabel lb on lb.label_id = rel.label_id and lb.label_status = 'ac'
        where rel.release_id = p_release_id and rel.release_status = 'ac')
$$;

-- ---- Cultures ----------------------------------------------------------------------------------

create or replace function public.fn_public_site_list()
returns table (site_id integer, site_key text, site_name text, site_logo_url text)
language sql stable security definer set search_path = '' as $$
    select s.site_id::integer, s.site_key::text, btrim(s.site_name)::text, s.site_logo_url::text
    from public.tsite s
    where s.site_status = 'ac'
    order by s.site_id
$$;

-- ---- News --------------------------------------------------------------------------------------

-- One published article: a row per translation, with category names in p_lang (else English).
create or replace function public.fn_public_news_item(p_news_id bigint, p_lang text)
returns table (news_id bigint, site_id smallint, news_media text, news_media_content text, published_at timestamptz,
               subcategory_id integer, category_id integer, lang text, title text, summary text, body text,
               is_original boolean, subcategory_title text, category_title text, author_name text)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::smallint, n.news_media::text, n.news_media_content::text, n.published_at,
           n.article_subcategory_id::integer, sc.articlecategory_id::integer,
           l.nl_lang::text, l.nl_title::text, l.nl_short_description::text, l.nl_description::text,
           coalesce(l.is_original_text, false),
           coalesce(scl.asc_title, scl_en.asc_title, sc.articlesubcategory_name)::text,
           coalesce(cl.cl_title, cl_en.cl_title, c.articlecategory_name)::text,
           p.display_name::text
    from public.tnews n
    join public.tnews_localized l on l.news_id = n.news_id
    left join public.tarticlesubcategory sc on sc.articlesubcategory_id = n.article_subcategory_id
    left join public.tarticlecategory c on c.articlecategory_id = sc.articlecategory_id
    left join public.tarticlesubcategory_localized scl
           on scl.articlesubcategory_id = sc.articlesubcategory_id and scl.asc_lang = public.fn_public_taxonomy_lang(p_lang)
    left join public.tarticlesubcategory_localized scl_en
           on scl_en.articlesubcategory_id = sc.articlesubcategory_id and scl_en.asc_lang = 'en'
    left join public.tarticlecategory_localized cl
           on cl.articlecategory_id = c.articlecategory_id and cl.cl_lang = public.fn_public_taxonomy_lang(p_lang)
    left join public.tarticlecategory_localized cl_en
           on cl_en.articlecategory_id = c.articlecategory_id and cl_en.cl_lang = 'en'
    left join public.tprofile p on p.id = n.author_id
    where n.news_id = p_news_id and n.news_status = 'published' and n.review_status = 'published'
    order by l.nl_id
$$;

-- A page of published articles, newest first. 0 / '' mean "no filter". p_pattern is an ILIKE
-- pattern built by the app with wildcards escaped. total is the full count for paging.
create or replace function public.fn_public_news_page(p_site_id integer, p_lang text, p_category_id integer,
    p_subcategory_id integer, p_pattern text, p_limit integer, p_offset integer)
returns table (news_id bigint, site_id smallint, news_media text, news_media_content text, published_at timestamptz,
               lang text, title text, summary text, english_title text, total bigint)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::smallint, n.news_media::text, n.news_media_content::text, n.published_at,
           coalesce(l.nl_lang, o.nl_lang)::text, coalesce(l.nl_title, o.nl_title)::text,
           coalesce(l.nl_short_description, o.nl_short_description)::text,
           en.nl_title::text,
           count(*) over ()
    from public.tnews n
    left join public.tarticlesubcategory sc on sc.articlesubcategory_id = n.article_subcategory_id
    left join public.tnews_localized l on l.news_id = n.news_id and l.nl_lang = p_lang
    left join lateral (
        select x.nl_lang, x.nl_title, x.nl_short_description
        from public.tnews_localized x
        where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) o on true
    left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
    where n.news_status = 'published' and n.review_status = 'published'
      and (p_site_id = 0 or n.site_id = p_site_id)
      and (p_category_id = 0 or sc.articlecategory_id = p_category_id)
      and (p_subcategory_id = 0 or n.article_subcategory_id = p_subcategory_id)
      and coalesce(l.nl_title, o.nl_title) is not null
      and (p_pattern = '' or coalesce(l.nl_title, o.nl_title) ilike p_pattern
           or coalesce(l.nl_short_description, o.nl_short_description) ilike p_pattern)
    order by n.published_at desc nulls last, n.news_id desc
    limit p_limit offset p_offset
$$;

-- Active categories and their active subcategories, titled in p_lang, with published counts for a culture.
create or replace function public.fn_public_news_category_list(p_site_id integer, p_lang text)
returns table (category_id integer, category_title text, subcategory_id integer, subcategory_title text, article_count bigint)
language sql stable security definer set search_path = '' as $$
    with counts as (
        select n.article_subcategory_id as sub_id, count(*) as n
        from public.tnews n
        where n.news_status = 'published' and n.review_status = 'published'
          and (p_site_id = 0 or n.site_id = p_site_id)
        group by n.article_subcategory_id)
    select c.articlecategory_id::integer,
           btrim(coalesce(cl.cl_title, cl_en.cl_title, c.articlecategory_name))::text,
           sc.articlesubcategory_id::integer,
           btrim(coalesce(scl.asc_title, scl_en.asc_title, sc.articlesubcategory_name))::text,
           coalesce(k.n, 0)
    from public.tarticlecategory c
    join public.tarticlesubcategory sc
      on sc.articlecategory_id = c.articlecategory_id and sc.articlesubcategory_status = 'ac'
    left join counts k on k.sub_id = sc.articlesubcategory_id
    left join public.tarticlecategory_localized cl
           on cl.articlecategory_id = c.articlecategory_id and cl.cl_lang = public.fn_public_taxonomy_lang(p_lang)
    left join public.tarticlecategory_localized cl_en
           on cl_en.articlecategory_id = c.articlecategory_id and cl_en.cl_lang = 'en'
    left join public.tarticlesubcategory_localized scl
           on scl.articlesubcategory_id = sc.articlesubcategory_id and scl.asc_lang = public.fn_public_taxonomy_lang(p_lang)
    left join public.tarticlesubcategory_localized scl_en
           on scl_en.articlesubcategory_id = sc.articlesubcategory_id and scl_en.asc_lang = 'en'
    where c.articlecategory_status = 'ac'
    order by c.articlecategory_id, sc.articlesubcategory_id
$$;

-- ---- Events ------------------------------------------------------------------------------------
-- Visible: review_status 'published' and event_status 'ac' or 'published' (any case), with a start date.

create or replace function public.fn_public_event_item(p_event_id bigint)
returns table (event_id bigint, site_id smallint, date_start timestamp, date_end timestamp, kind text,
               event_media text, event_media_content text, action_url text,
               x_url text, instagram_url text, facebook_url text, tiktok_url text,
               lang text, title text, summary text, body text, action_text text, is_original boolean)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, e.site_id::smallint, e.event_date_start::timestamp, e.event_date_end::timestamp,
           coalesce(lower(e.object_category), 'event')::text,
           e.event_media::text, e.event_media_content::text, e.event_action_url::text,
           e.event_x_url::text, e.event_instagram_url::text, e.event_facebook_url::text, e.event_tiktok_url::text,
           l.el_lang::text, l.el_title::text, l.el_short_description::text, l.el_description::text, l.el_action_text::text,
           coalesce(l.is_original_version, false)
    from public.tevent e
    join public.tevent_localized l on l.event_id = e.event_id
    where e.event_id = p_event_id
      and e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
      and e.event_date_start is not null
      and nullif(btrim(l.el_title), '') is not null
    order by l.el_id
$$;

create or replace function public.fn_public_event_list(p_site_id integer, p_lang text, p_limit integer)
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
      and (p_site_id = 0 or e.site_id = p_site_id)
      and coalesce(l.el_title, o.el_title) is not null
    order by e.event_date_start desc, e.event_id desc
    limit p_limit
$$;

-- ---- Artists -----------------------------------------------------------------------------------

-- Non-staff roles that public artists have, titled in p_lang, with counts for a culture.
create or replace function public.fn_public_artist_role_list(p_site_id integer, p_lang text)
returns table (role_id integer, role_key text, title text, artist_count bigint)
language sql stable security definer set search_path = '' as $$
    select r.ar_id::integer, lower(btrim(r.ar_key))::text, btrim(coalesce(rl.arl_title, r.ar_title))::text,
           count(distinct a.artist_id)
    from public.tartistrole r
    join public.tartistrolelink l on l.ar_id = r.ar_id and l.arlink_status = 'active'
    join public.tartist a on a.artist_id = l.artist_id
    left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = p_lang
    where r.ar_status = 'active' and not coalesce(r.ar_is_staff, false)
      and (p_site_id = 0 or a.site_id = p_site_id)
      and public.fn_public_artist_is_public(a.artist_id)
    group by r.ar_id, r.ar_key, rl.arl_title, r.ar_title, r.ar_order
    order by r.ar_order, r.ar_id
$$;

-- A page of public artists by name. 0 / '' mean "no filter". role_title is the main role in p_lang.
create or replace function public.fn_public_artist_page(p_site_id integer, p_lang text, p_role_id integer,
    p_pattern text, p_limit integer, p_offset integer)
returns table (artist_id integer, site_id integer, artist_name text, image_url text, role_title text, total bigint)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, a.site_id::integer, btrim(a.artist_name)::text, a.artist_img_url::text,
           btrim(role.title)::text, count(*) over ()
    from public.tartist a
    left join lateral (
        select coalesce(rl.arl_title, r.ar_title) as title
        from public.tartistrolelink l
        join public.tartistrole r on r.ar_id = l.ar_id and r.ar_status = 'active'
        left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = p_lang
        where l.artist_id = a.artist_id and l.arlink_status = 'active'
        order by coalesce(l.arlink_is_primary, false) desc, r.ar_order, r.ar_id
        limit 1) role on true
    where public.fn_public_artist_is_public(a.artist_id)
      and (p_site_id = 0 or a.site_id = p_site_id)
      and (p_role_id = 0 or exists (select 1 from public.tartistrolelink f
                                    where f.artist_id = a.artist_id and f.ar_id = p_role_id and f.arlink_status = 'active'))
      and (p_pattern = '' or a.artist_name ilike p_pattern)
    order by upper(btrim(a.artist_name)), a.artist_id
    limit p_limit offset p_offset
$$;

-- One public artist: profile, links, roles in p_lang, and the biography in p_lang (else original, else English).
create or replace function public.fn_public_artist_item(p_artist_id integer, p_lang text)
returns table (artist_id integer, site_id integer, artist_name text, image_url text, artist_position text,
               artist_type text, is_solo boolean,
               spotify_url text, youtube_url text, applepodcast_url text, instagram_url text, facebook_url text,
               tiktok_url text, x_url text, linkedin_url text, website_url text,
               bio_lang text, bio text, artist_desc text, role_titles text[], role_keys text[])
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, a.site_id::integer, btrim(a.artist_name)::text, a.artist_img_url::text,
           a.artist_position::text, lower(coalesce(a.artist_type, ''))::text, a.artist_is_solo,
           a.artist_spotify_url::text, a.artist_youtube_url::text, a.artist_applepodcast_url::text,
           a.artist_instagram_url::text, a.artist_facebook_url::text, a.artist_tiktok_url::text, a.artist_x_url::text,
           a.artist_linkedin::text, a.artist_website_url::text,
           bio.al_lang::text, bio.al_description::text, a.artist_desc::text,
           (select array_agg(btrim(coalesce(rl.arl_title, r.ar_title))::text
                             order by coalesce(l.arlink_is_primary, false) desc, r.ar_order)
            from public.tartistrolelink l
            join public.tartistrole r on r.ar_id = l.ar_id and r.ar_status = 'active'
            left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = p_lang
            where l.artist_id = a.artist_id and l.arlink_status = 'active'),
           (select array_agg(lower(btrim(r.ar_key))::text)
            from public.tartistrolelink l join public.tartistrole r on r.ar_id = l.ar_id
            where l.artist_id = a.artist_id and l.arlink_status = 'active')
    from public.tartist a
    left join lateral (
        select x.al_lang, x.al_description
        from public.tartist_localized x
        where x.artist_id = a.artist_id and btrim(coalesce(x.al_description, '')) <> ''
        order by (x.al_lang = p_lang) desc, coalesce(x.is_original_version, false) desc, (x.al_lang = 'en') desc, x.al_id
        limit 1) bio on true
    where a.artist_id = p_artist_id and public.fn_public_artist_is_public(a.artist_id)
$$;

-- An artist's songs on public releases, numbered as on the release page.
create or replace function public.fn_public_artist_song_list(p_artist_id integer)
returns table (track_id integer, title text, release_id bigint, release_title text, release_date date, track_number integer)
language sql stable security definer set search_path = '' as $$
    select t.track_id::integer, t.title::text, t.release_id::bigint, btrim(rel.release_title)::text, rel.release_date,
           t.n::integer
    from (select tr.track_id, btrim(tr.track_title) as title, tr.release_id,
                 row_number() over (partition by tr.release_id order by tr.track_id) as n
          from public.ttrack tr
          where tr.track_status = 'ac' and btrim(coalesce(tr.track_title, '')) <> '') t
    join public.ttrackartist ta on ta.track_id = t.track_id
    join public.trelease rel on rel.release_id = t.release_id
    where ta.artist_id = p_artist_id and public.fn_public_release_is_public(rel.release_id)
$$;

-- ---- Music -------------------------------------------------------------------------------------

create or replace function public.fn_public_label_list()
returns table (label_id integer, label_name text, label_desc text, logo_url text, release_count bigint)
language sql stable security definer set search_path = '' as $$
    select l.label_id::integer, btrim(l.label_name)::text, btrim(l.label_desc)::text, l.label_logo_url::text,
           (select count(*) from public.trelease rel where rel.label_id = l.label_id and rel.release_status = 'ac')
    from public.tlabel l
    where l.label_status = 'ac'
    order by l.label_order nulls last, l.label_id
$$;

-- Public releases, newest first. p_label_id 0 = every label. p_featured_on (or null): only releases
-- whose featuring window includes that day, most recently featured first.
create or replace function public.fn_public_release_list(p_label_id integer, p_featured_on date, p_limit integer)
returns table (release_id bigint, label_id integer, release_title text, cover_url text, release_date date)
language sql stable security definer set search_path = '' as $$
    select rel.release_id::bigint, rel.label_id::integer, btrim(rel.release_title)::text, rel.release_cover_url::text,
           rel.release_date
    from public.trelease rel
    where public.fn_public_release_is_public(rel.release_id)
      and (p_label_id = 0 or rel.label_id = p_label_id)
      and (p_featured_on is null or (rel.release_featuring_start_date <= p_featured_on
                                     and rel.release_featuring_end_date >= p_featured_on))
    order by case when p_featured_on is not null then rel.release_featuring_start_date end desc nulls last,
             case when rel.release_date >= date '1900-01-01' then rel.release_date end desc nulls last,
             rel.release_id desc
    limit p_limit
$$;

create or replace function public.fn_public_release_item(p_release_id bigint)
returns table (release_id bigint, release_title text, release_desc text, cover_url text, release_date date,
               primary_url text, label_id integer)
language sql stable security definer set search_path = '' as $$
    select rel.release_id::bigint, btrim(rel.release_title)::text, btrim(rel.release_desc)::text,
           rel.release_cover_url::text, rel.release_date, rel.release_primary_url::text, rel.label_id::integer
    from public.trelease rel
    where rel.release_id = p_release_id and public.fn_public_release_is_public(rel.release_id)
$$;

-- A release's active tracks in order, one row per credited public artist (or one row with no artist).
create or replace function public.fn_public_release_track_list(p_release_id bigint)
returns table (track_id integer, track_title text, duration_seconds integer, platform_url text,
               artist_id integer, artist_name text, is_featured boolean)
language sql stable security definer set search_path = '' as $$
    select t.track_id::integer, btrim(t.track_title)::text, t.track_duration_seconds::integer,
           t.track_external_platform_url1::text,
           a.artist_id::integer, btrim(a.artist_name)::text, coalesce(ta.is_featured, false)
    from public.ttrack t
    left join public.ttrackartist ta on ta.track_id = t.track_id
    left join public.tartist a on a.artist_id = ta.artist_id and public.fn_public_artist_is_public(a.artist_id)
    where t.release_id = p_release_id and t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> ''
      and public.fn_public_release_is_public(p_release_id)
    order by t.track_id, coalesce(ta.is_featured, false), ta.ta_id
$$;

-- ---- Sitemaps ----------------------------------------------------------------------------------

create or replace function public.fn_public_sitemap_news_list()
returns table (item_id bigint, published_at timestamptz, lang text, title text, is_original boolean)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.published_at, l.nl_lang::text, btrim(l.nl_title)::text, coalesce(l.is_original_text, false)
    from public.tnews n
    join public.tnews_localized l on l.news_id = n.news_id and nullif(btrim(l.nl_title), '') is not null
    where n.news_status = 'published' and n.review_status = 'published'
    order by n.published_at desc nulls last, n.news_id desc, l.nl_id
$$;

create or replace function public.fn_public_sitemap_event_list()
returns table (item_id bigint, published_at timestamptz, lang text, title text, is_original boolean)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, null::timestamptz, l.el_lang::text, btrim(l.el_title)::text,
           coalesce(l.is_original_version, false)
    from public.tevent e
    join public.tevent_localized l on l.event_id = e.event_id and nullif(btrim(l.el_title), '') is not null
    where e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
      and e.event_date_start is not null
    order by e.event_date_start desc nulls last, e.event_id desc, l.el_id
$$;

create or replace function public.fn_public_sitemap_artist_list()
returns table (item_id bigint, artist_name text)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::bigint, btrim(a.artist_name)::text
    from public.tartist a
    where public.fn_public_artist_is_public(a.artist_id)
    order by a.artist_id
$$;

-- ---- Who may call them -------------------------------------------------------------------------
-- Not callable through the Supabase REST API (anon / authenticated); only the web's own role.
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname in (
            'fn_public_taxonomy_lang', 'fn_public_artist_is_public', 'fn_public_release_is_public',
            'fn_public_site_list', 'fn_public_news_item', 'fn_public_news_page', 'fn_public_news_category_list',
            'fn_public_event_item', 'fn_public_event_list', 'fn_public_artist_role_list', 'fn_public_artist_page',
            'fn_public_artist_item', 'fn_public_artist_song_list', 'fn_public_label_list', 'fn_public_release_list',
            'fn_public_release_item', 'fn_public_release_track_list', 'fn_public_sitemap_news_list',
            'fn_public_sitemap_event_list', 'fn_public_sitemap_artist_list')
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

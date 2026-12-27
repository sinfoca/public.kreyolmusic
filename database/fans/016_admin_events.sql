-- Admin portal: Events (/admin/events): the list with filters and counts, and creating and editing events.
-- Writes public.tevent and public.tevent_localized the way the current kreyolmusic.com editor does, so both
-- admins and the public site keep working: publishing sets event_status 'ac' and review_status 'published',
-- saving for review sets review_status 'pending', taking offline sets both to 'unpublished_by_admin'.
-- The current site's automatic translations fill the other languages of published events.
-- Categories are the ones the current editor offers: event (Concerts), historical, show (Podcast, linked to a
-- show through object_category_id) and cultural.
-- Requires 012_admin.sql. Additive only: new functions in the "fans" schema. Only admins with the Events
-- section (or owners) can save; the function checks it.
-- Rollback: database/fans/016_admin_events.down.sql

begin;

-- One word for an event's state, from its two status columns (the public site shows only 'live').
create or replace function fans.fn_public_admin_event_state(p_event_status text, p_review_status text)
returns text language sql immutable set search_path = '' as $$
    select case
        when lower(p_review_status) = 'deleted' or lower(p_event_status) = 'deleted' then 'removed'
        when lower(p_review_status) = 'published' and lower(p_event_status) in ('ac', 'published') then 'live'
        when lower(p_review_status) = 'pending' then 'pending'
        else 'offline' end;
$$;

-- Events for the admin list, newest start date first, with the total for paging.
-- p_site_id: null or -1 = every culture, 0 = General. p_kind: null = every category.
create or replace function fans.fn_public_admin_event_list(p_state text, p_site_id integer, p_kind text, p_pattern text,
    p_from date, p_to date, p_limit integer, p_offset integer)
returns table (event_id bigint, site_id integer, site_name text, kind text, show_title text, title text,
               original_lang text, langs text[], date_start date, date_end date, hero_date date, state text,
               author_name text, created_at timestamptz, media_url text, total bigint)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(e.site_id, 0)::integer, coalesce(btrim(s.site_name), 'General')::text,
           coalesce(lower(e.object_category), 'event')::text, sh.show_title::text, t.el_title::text, t.el_lang::text,
           (select coalesce(array_agg(distinct x.el_lang order by x.el_lang), '{}')::text[]
            from public.tevent_localized x where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null),
           e.event_date_start::date, e.event_date_end::date, e.hero_date,
           fans.fn_public_admin_event_state(e.event_status, e.review_status),
           nullif(btrim(p.display_name), '')::text, e.created_at, nullif(btrim(e.event_media_content), '')::text,
           count(*) over ()
    from public.tevent e
    left join public.tsite s on s.site_id = e.site_id
    left join public.tprofile p on p.id = e.author_id
    left join public.tshow sh on lower(e.object_category) = 'show' and sh.show_id = e.object_category_id
    left join lateral (
        select x.el_title, x.el_lang from public.tevent_localized x
        where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
        order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) t on true
    where (p_state is null or fans.fn_public_admin_event_state(e.event_status, e.review_status) = p_state)
      and (p_site_id is null or p_site_id = -1 or coalesce(e.site_id, 0) = p_site_id)
      and (p_kind is null or coalesce(lower(e.object_category), 'event') = p_kind)
      and (p_pattern is null or exists (select from public.tevent_localized x
                                        where x.event_id = e.event_id and x.el_title ilike p_pattern))
      and (p_from is null or e.event_date_start >= p_from)
      and (p_to is null or e.event_date_start < p_to + 1)
    order by e.event_date_start desc nulls last, e.event_id desc
    limit greatest(p_limit, 0) offset greatest(p_offset, 0);
$$;

create or replace function fans.fn_public_admin_event_counts()
returns table (state text, event_count bigint)
language sql stable security definer set search_path = '' as $$
    select fans.fn_public_admin_event_state(e.event_status, e.review_status), count(*)
    from public.tevent e group by 1;
$$;

-- Active shows, for the Podcast category.
create or replace function fans.fn_public_admin_show_options()
returns table (show_id integer, site_id integer, title text)
language sql stable security definer set search_path = '' as $$
    select s.show_id::integer, s.site_id::integer, btrim(s.show_title)::text
    from public.tshow s where s.show_status = 'ac' and nullif(btrim(s.show_title), '') is not null
    order by 3;
$$;

-- One event for the editor, with its text in p_lang (else in its original language).
create or replace function fans.fn_public_admin_event_item(p_event_id bigint, p_lang text)
returns table (event_id bigint, site_id integer, kind text, show_id integer, state text, date_start date, date_end date,
               hero_date date, media_url text, action_url text, x_url text, instagram_url text, facebook_url text,
               tiktok_url text, author_name text, created_at timestamptz, lang text, title text, summary text,
               body text, action_text text, original_lang text, langs text[])
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(e.site_id, 0)::integer, coalesce(lower(e.object_category), 'event')::text,
           case when lower(e.object_category) = 'show' then e.object_category_id end::integer,
           fans.fn_public_admin_event_state(e.event_status, e.review_status),
           e.event_date_start::date, e.event_date_end::date, e.hero_date,
           nullif(btrim(e.event_media_content), '')::text, nullif(btrim(e.event_action_url), '')::text,
           nullif(btrim(e.event_x_url), '')::text, nullif(btrim(e.event_instagram_url), '')::text,
           nullif(btrim(e.event_facebook_url), '')::text, nullif(btrim(e.event_tiktok_url), '')::text,
           nullif(btrim(p.display_name), '')::text, e.created_at,
           l.el_lang::text, l.el_title::text, l.el_short_description::text, l.el_description::text, l.el_action_text::text,
           o.el_lang::text,
           (select coalesce(array_agg(distinct x.el_lang order by x.el_lang), '{}')::text[]
            from public.tevent_localized x where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null)
    from public.tevent e
    left join public.tprofile p on p.id = e.author_id
    left join lateral (
        select x.el_lang from public.tevent_localized x where x.event_id = e.event_id
        order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) o on true
    left join lateral (
        select x.* from public.tevent_localized x where x.event_id = e.event_id
        order by (x.el_lang = p_lang) desc, (x.el_lang = o.el_lang) desc, x.el_id limit 1) l on true
    where e.event_id = p_event_id;
$$;

-- Creates (p_event_id null) or updates an event and its text in p_lang.
-- p_action: 'publish', 'review' (awaiting review), 'offline', or 'keep' (no status change; new events await review).
-- p_set_media: false keeps the current image; true sets it to p_media_url (null removes it).
-- p_refresh_translations: when the original text changes, drop the other languages so they are translated again.
-- Returns the event id and 'ok', or null and 'not_allowed' / 'not_found' / 'invalid'.
create or replace function fans.fn_public_admin_event_save(p_actor_id uuid, p_event_id bigint, p_site_id integer,
    p_kind text, p_show_id integer, p_date_start date, p_date_end date, p_hero_date date, p_lang text, p_title text,
    p_summary text, p_body text, p_action_text text, p_action_url text, p_x_url text, p_instagram_url text,
    p_facebook_url text, p_tiktok_url text, p_set_media boolean, p_media_url text, p_action text,
    p_refresh_translations boolean, p_now timestamptz)
returns table (event_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint := p_event_id;
    v_site smallint := coalesce(p_site_id, 0)::smallint;
    v_original text;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'events') then
        return query select null::bigint, 'not_allowed'::text; return;
    end if;
    if p_action not in ('publish', 'review', 'offline', 'keep')
       or p_kind not in ('event', 'historical', 'show', 'cultural')
       or p_lang not in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')
       or nullif(btrim(p_title), '') is null or length(p_title) > 300
       or nullif(btrim(p_summary), '') is null
       or p_date_start is null or (p_date_end is not null and p_date_end < p_date_start)
       or (p_kind = 'show' and not exists (select from public.tshow s where s.show_id = p_show_id))
       or (v_site <> 0 and not exists (select from public.tsite s where s.site_id = v_site)) then
        return query select null::bigint, 'invalid'::text; return;
    end if;

    if v_id is null then
        insert into public.tevent (site_id, event_status, review_status, event_is_breaking, event_date_start,
                                   event_date_end, object_category, object_category_id, event_media, event_media_content,
                                   event_action_url, event_x_url, event_instagram_url, event_facebook_url, event_tiktok_url,
                                   event_date_day, event_date_month, author_id, hero_date, created_at)
        values (v_site,
                case p_action when 'offline' then 'unpublished_by_admin' else 'ac' end,
                case p_action when 'publish' then 'published' when 'offline' then 'unpublished_by_admin' else 'pending' end,
                false, p_date_start, p_date_end, p_kind, case when p_kind = 'show' then p_show_id end,
                case when p_set_media and p_media_url is not null then 'image' end,
                case when p_set_media then p_media_url end,
                nullif(btrim(p_action_url), ''), nullif(btrim(p_x_url), ''), nullif(btrim(p_instagram_url), ''),
                nullif(btrim(p_facebook_url), ''), nullif(btrim(p_tiktok_url), ''),
                extract(day from p_date_start)::smallint, extract(month from p_date_start)::smallint,
                p_actor_id, p_hero_date, p_now)
        returning tevent.event_id into v_id;
        insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                             el_action_text, is_original_version, created_at)
        values (v_site, v_id, p_lang, btrim(p_title), btrim(p_summary), nullif(btrim(coalesce(p_body, '')), ''),
                nullif(btrim(coalesce(p_action_text, '')), ''), true, p_now);
        return query select v_id, 'ok'::text; return;
    end if;

    update public.tevent e set
        site_id = v_site,
        object_category = p_kind,
        object_category_id = case when p_kind = 'show' then p_show_id
                                  when lower(e.object_category) = 'show' then null else e.object_category_id end,
        event_date_start = p_date_start,
        event_date_end = p_date_end,
        event_date_day = extract(day from p_date_start)::smallint,
        event_date_month = extract(month from p_date_start)::smallint,
        hero_date = p_hero_date,
        event_action_url = nullif(btrim(p_action_url), ''),
        event_x_url = nullif(btrim(p_x_url), ''),
        event_instagram_url = nullif(btrim(p_instagram_url), ''),
        event_facebook_url = nullif(btrim(p_facebook_url), ''),
        event_tiktok_url = nullif(btrim(p_tiktok_url), ''),
        event_media = case when p_set_media then case when p_media_url is not null then 'image' end else e.event_media end,
        event_media_content = case when p_set_media then p_media_url else e.event_media_content end,
        event_status = case p_action when 'publish' then 'ac' when 'offline' then 'unpublished_by_admin'
                                     when 'review' then case when lower(e.event_status) = 'deleted' then 'ac' else e.event_status end
                                     else e.event_status end,
        review_status = case p_action when 'publish' then 'published' when 'offline' then 'unpublished_by_admin'
                                      when 'review' then 'pending' else e.review_status end
    where e.event_id = v_id;
    if not found then return query select null::bigint, 'not_found'::text; return; end if;

    select x.el_lang into v_original from public.tevent_localized x where x.event_id = v_id
    order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1;

    update public.tevent_localized x set el_title = btrim(p_title), el_short_description = btrim(p_summary),
           el_description = nullif(btrim(coalesce(p_body, '')), ''),
           el_action_text = nullif(btrim(coalesce(p_action_text, '')), ''), site_id = v_site
    where x.event_id = v_id and x.el_lang = p_lang;
    if not found then
        insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                             el_action_text, is_original_version, created_at)
        values (v_site, v_id, p_lang, btrim(p_title), btrim(p_summary), nullif(btrim(coalesce(p_body, '')), ''),
                nullif(btrim(coalesce(p_action_text, '')), ''), v_original is null, p_now);
    end if;
    update public.tevent_localized x set site_id = v_site where x.event_id = v_id and x.site_id is distinct from v_site;

    if p_refresh_translations and (v_original is null or v_original = p_lang) then
        delete from public.tevent_localized x where x.event_id = v_id and x.el_lang <> p_lang;
    end if;
    return query select v_id, 'ok'::text;
end $$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_admin\_event\_%' or p.proname = 'fn_public_admin_show_options')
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

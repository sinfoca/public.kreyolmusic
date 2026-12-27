-- Admin portal: event figures that help event managers on /admin and filters behind them on /admin/events.
--   * health: past events (not historical, which come back every year) still awaiting review, events with no
--     image or no ticket/info link, historical events awaiting review whose anniversary is within 30 days,
--     and the hero dates (the latest one on or before today, and the next one).
--   * upcoming events per culture.
--   * taking every past event that still awaits review offline in one go.
--   * the event list gains p_flag ('stale', 'no_image', 'no_link', 'anniversary') so each figure links to its events.
-- Requires 015_admin_dashboard.sql and 016_admin_events.sql. Additive: new functions in the "fans" schema; the
-- list function is replaced with one that takes the extra filter.
-- Rollback: database/fans/017_admin_event_health.down.sql

begin;

-- Whether an event matches one of the dashboard's flags. Removed events never do.
create or replace function fans.fn_public_admin_event_flag(p_flag text, p_kind text, p_event_status text,
    p_review_status text, p_start timestamp, p_end timestamp, p_media text, p_action_url text, p_today date)
returns boolean language sql immutable set search_path = '' as $$
    select fans.fn_public_admin_event_state(p_event_status, p_review_status) <> 'removed' and case p_flag
        when 'stale' then fans.fn_public_admin_event_state(p_event_status, p_review_status) = 'pending'
                          and coalesce(lower(p_kind), 'event') <> 'historical'
                          and coalesce(p_end, p_start)::date < p_today
        when 'no_image' then nullif(btrim(p_media), '') is null
        when 'no_link' then nullif(btrim(p_action_url), '') is null
        when 'anniversary' then fans.fn_public_admin_event_state(p_event_status, p_review_status) = 'pending'
                          and lower(p_kind) = 'historical' and p_start is not null
                          and exists (select from generate_series(p_today, p_today + 30, interval '1 day') d
                                      where extract(month from d) = extract(month from p_start)
                                        and extract(day from d) = extract(day from p_start))
        else false end;
$$;

drop function if exists fans.fn_public_admin_event_list(text, integer, text, text, date, date, integer, integer);

-- Events for the admin list, newest start date first, with the total for paging.
-- p_site_id: null or -1 = every culture, 0 = General. p_kind: null = every category. p_flag: null = no flag filter.
create or replace function fans.fn_public_admin_event_list(p_state text, p_site_id integer, p_kind text, p_pattern text,
    p_from date, p_to date, p_flag text, p_today date, p_limit integer, p_offset integer)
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
      and (p_flag is null or fans.fn_public_admin_event_flag(p_flag, e.object_category, e.event_status, e.review_status,
                                 e.event_date_start, e.event_date_end, e.event_media_content, e.event_action_url, p_today))
    order by e.event_date_start desc nulls last, e.event_id desc
    limit greatest(p_limit, 0) offset greatest(p_offset, 0);
$$;

-- The dashboard's event figures, in one row.
create or replace function fans.fn_public_admin_event_health(p_today date)
returns table (stale bigint, no_image bigint, no_link bigint, anniversary bigint,
               hero_id bigint, hero_title text, hero_date date, next_hero_id bigint, next_hero_title text, next_hero_date date)
language sql stable security definer set search_path = '' as $$
    with f as (
        select
            count(*) filter (where fans.fn_public_admin_event_flag('stale', e.object_category, e.event_status, e.review_status,
                e.event_date_start, e.event_date_end, e.event_media_content, e.event_action_url, p_today)) as stale,
            count(*) filter (where fans.fn_public_admin_event_flag('no_image', e.object_category, e.event_status, e.review_status,
                e.event_date_start, e.event_date_end, e.event_media_content, e.event_action_url, p_today)) as no_image,
            count(*) filter (where fans.fn_public_admin_event_flag('no_link', e.object_category, e.event_status, e.review_status,
                e.event_date_start, e.event_date_end, e.event_media_content, e.event_action_url, p_today)) as no_link,
            count(*) filter (where fans.fn_public_admin_event_flag('anniversary', e.object_category, e.event_status, e.review_status,
                e.event_date_start, e.event_date_end, e.event_media_content, e.event_action_url, p_today)) as anniversary
        from public.tevent e),
    heroes as (
        select e.event_id, e.hero_date,
               (select x.el_title from public.tevent_localized x
                where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
                order by (x.el_lang = 'en') desc, coalesce(x.is_original_version, false) desc, x.el_id limit 1) as title
        from public.tevent e
        where e.hero_date is not null
          and fans.fn_public_admin_event_state(e.event_status, e.review_status) = 'live'),
    cur as (select * from heroes where hero_date <= p_today order by hero_date desc, event_id desc limit 1),
    nxt as (select * from heroes where hero_date > p_today order by hero_date, event_id limit 1)
    select f.stale, f.no_image, f.no_link, f.anniversary,
           cur.event_id::bigint, cur.title::text, cur.hero_date, nxt.event_id::bigint, nxt.title::text, nxt.hero_date
    from f left join cur on true left join nxt on true;
$$;

-- Live events coming up within p_days days (historical ones on their anniversary), per culture, every culture listed.
create or replace function fans.fn_public_admin_event_by_culture(p_today date, p_days integer)
returns table (site_id integer, site_name text, upcoming bigint)
language sql stable security definer set search_path = '' as $$
    with up as (
        select coalesce(e.site_id, 0) as site_id, count(*) as n
        from fans.fn_public_admin_dash_upcoming(p_today, p_days) u
        join public.tevent e on e.event_id = u.event_id
        group by 1),
    sites as (
        select 0 as site_id, 'General'::text as site_name, 0 as ord
        union all
        select s.site_id, btrim(s.site_name), 1 from public.tsite s where s.site_status = 'ac')
    select sites.site_id::integer, sites.site_name, coalesce(up.n, 0)::bigint
    from sites left join up on up.site_id = sites.site_id
    order by coalesce(up.n, 0) desc, sites.ord, sites.site_name;
$$;

-- Takes every past event (not historical) that still awaits review offline. Returns how many changed, or -1 when
-- the admin may not manage events.
create or replace function fans.fn_public_admin_event_offline_stale(p_actor_id uuid, p_today date)
returns integer language plpgsql security definer set search_path = '' as $$
declare v_count integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'events') then return -1; end if;
    update public.tevent e set event_status = 'unpublished_by_admin', review_status = 'unpublished_by_admin'
    where fans.fn_public_admin_event_flag('stale', e.object_category, e.event_status, e.review_status,
              e.event_date_start, e.event_date_end, e.event_media_content, e.event_action_url, p_today);
    get diagnostics v_count = row_count;
    return v_count;
end $$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_admin_event_flag', 'fn_public_admin_event_list',
            'fn_public_admin_event_health', 'fn_public_admin_event_by_culture', 'fn_public_admin_event_offline_stale')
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

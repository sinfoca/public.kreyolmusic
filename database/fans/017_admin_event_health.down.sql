-- Rolls back 017_admin_event_health.sql: drops the new functions and puts back the event list from 016.
begin;
drop function if exists fans.fn_public_admin_event_offline_stale(uuid, date);
drop function if exists fans.fn_public_admin_event_by_culture(date, integer);
drop function if exists fans.fn_public_admin_event_health(date);
drop function if exists fans.fn_public_admin_event_list(text, integer, text, text, date, date, text, date, integer, integer);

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

revoke all on function fans.fn_public_admin_event_list(text, integer, text, text, date, date, integer, integer) from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on function fans.fn_public_admin_event_list(text, integer, text, text, date, date, integer, integer) from anon, authenticated';
    end if;
    if exists (select from pg_roles where rolname = 'kreyol_web') then
        execute 'grant execute on function fans.fn_public_admin_event_list(text, integer, text, text, date, date, integer, integer) to kreyol_web';
    end if;
end $$;
drop function if exists fans.fn_public_admin_event_flag(text, text, text, text, timestamp, timestamp, text, text, date);
commit;

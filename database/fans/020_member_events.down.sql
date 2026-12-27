-- Rollback of 020_member_events.sql: drops the member event functions and table (the events stay in
-- public.tevent) and puts back the admin list and editor functions from 016_admin_events.sql.
begin;
drop function if exists fans.fn_public_member_event_withdraw(uuid, bigint);
drop function if exists fans.fn_public_member_event_save(uuid, bigint, integer, text, date, date, text, text, text, text, text, text, boolean, text, timestamptz);
drop function if exists fans.fn_public_member_event_item(uuid, bigint);
drop function if exists fans.fn_public_member_event_list(uuid);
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
drop table if exists fans.member_event;
commit;

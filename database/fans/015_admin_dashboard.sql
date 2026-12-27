-- Admin portal: dashboard figures on /admin.
--  * fans.article_view: one row per article per day with a view count (no visitor data at all),
--    filled by the public article page through fn_public_article_view_add.
--  * Read-only functions for fan sign-ups and follows, most-read articles, articles missing a
--    translation or an image, upcoming events and business trials that end soon.
-- Requires 012_admin.sql. Additive only: one new table and new functions in the "fans" schema;
-- reads public tables, writes only fans.article_view.
-- Rollback: database/fans/015_admin_dashboard.down.sql

begin;

create table if not exists fans.article_view (
    news_id bigint  not null,
    day     date    not null,
    views   integer not null default 0 check (views >= 0),
    primary key (news_id, day)
);
create index if not exists article_view_day_idx on fans.article_view (day);
alter table fans.article_view enable row level security;
revoke all on fans.article_view from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on fans.article_view from anon, authenticated';
    end if;
end $$;

-- Adds one view of a published article on p_day. Unknown or unpublished articles are ignored.
create or replace function fans.fn_public_article_view_add(p_news_id bigint, p_day date)
returns void language sql volatile security definer set search_path = '' as $$
    insert into fans.article_view (news_id, day, views)
    select n.news_id, p_day, 1 from public.tnews n
    where n.news_id = p_news_id and n.news_status = 'published' and n.review_status = 'published'
    on conflict (news_id, day) do update set views = fans.article_view.views + 1;
$$;

-- Fan figures: totals and the last 7 days against the 7 before.
create or replace function fans.fn_public_admin_dash_fans(p_now timestamptz)
returns table (members_total bigint, members_week bigint, members_prev_week bigint,
               follows_total bigint, follows_week bigint, follows_prev_week bigint)
language sql stable security definer set search_path = '' as $$
    select
        (select count(*) from fans.member m where m.status <> 'pending'),
        (select count(*) from fans.member m where m.status <> 'pending' and m.created_at >= p_now - interval '7 days'),
        (select count(*) from fans.member m where m.status <> 'pending'
            and m.created_at >= p_now - interval '14 days' and m.created_at < p_now - interval '7 days'),
        (select count(*) from fans.artist_follow f),
        (select count(*) from fans.artist_follow f where f.created_at >= p_now - interval '7 days'),
        (select count(*) from fans.artist_follow f
            where f.created_at >= p_now - interval '14 days' and f.created_at < p_now - interval '7 days');
$$;

-- Sign-ups, follows and article views per day (UTC) from p_from to p_to, every day listed.
create or replace function fans.fn_public_admin_dash_daily(p_from date, p_to date)
returns table (day date, signups bigint, follows bigint, views bigint)
language sql stable security definer set search_path = '' as $$
    select d::date,
        (select count(*) from fans.member m where m.status <> 'pending' and (m.created_at at time zone 'UTC')::date = d::date),
        (select count(*) from fans.artist_follow f where (f.created_at at time zone 'UTC')::date = d::date),
        (select coalesce(sum(v.views), 0) from fans.article_view v where v.day = d::date)
    from generate_series(p_from, p_to, interval '1 day') d
    order by 1;
$$;

-- Most-read live articles since p_since.
create or replace function fans.fn_public_admin_dash_top_articles(p_since date, p_limit integer)
returns table (news_id bigint, site_name text, title text, views bigint)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, coalesce(btrim(s.site_name), 'General')::text, t.title::text, sum(v.views)::bigint
    from fans.article_view v
    join public.tnews n on n.news_id = v.news_id
    left join public.tsite s on s.site_id = n.site_id
    left join lateral (
        select x.nl_title as title from public.tnews_localized x
        where x.news_id = n.news_id and nullif(btrim(x.nl_title), '') is not null
        order by (x.nl_lang = 'en') desc, coalesce(x.is_original_text, false) desc, x.nl_id limit 1) t on true
    where v.day >= p_since and n.news_status = 'published' and n.review_status = 'published'
    group by n.news_id, s.site_name, t.title
    order by 4 desc, 1 desc
    limit greatest(p_limit, 0);
$$;

-- Live articles without an image or without one of p_langs, newest first, with the totals of each gap.
create or replace function fans.fn_public_admin_dash_gaps(p_langs text[], p_limit integer)
returns table (news_id bigint, site_name text, title text, missing_image boolean, missing_langs text[],
               no_image_total bigint, untranslated_total bigint)
language sql stable security definer set search_path = '' as $$
    with live as (
        select n.news_id, n.site_id, n.created_at,
               nullif(btrim(coalesce(n.news_media_content, '')), '') is null as missing_image,
               coalesce((select array_agg(l order by array_position(p_langs, l)) from unnest(p_langs) l
                         where not exists (select from public.tnews_localized x
                                           where x.news_id = n.news_id and x.nl_lang = l
                                             and nullif(btrim(x.nl_title), '') is not null)), '{}')::text[] as missing_langs
        from public.tnews n
        where n.news_status = 'published' and n.review_status = 'published'
    ), gaps as (
        select * from live where missing_image or cardinality(missing_langs) > 0
    )
    select g.news_id::bigint, coalesce(btrim(s.site_name), 'General')::text, t.title::text, g.missing_image, g.missing_langs,
           (select count(*) from gaps where gaps.missing_image),
           (select count(*) from gaps where cardinality(gaps.missing_langs) > 0)
    from gaps g
    left join public.tsite s on s.site_id = g.site_id
    left join lateral (
        select x.nl_title as title from public.tnews_localized x
        where x.news_id = g.news_id and nullif(btrim(x.nl_title), '') is not null
        order by (x.nl_lang = 'en') desc, coalesce(x.is_original_text, false) desc, x.nl_id limit 1) t on true
    order by g.created_at desc nulls last, g.news_id desc
    limit greatest(p_limit, 0);
$$;

-- Published events in the next p_days days from p_today: shows by their start date, historical
-- events by the anniversary of their date.
create or replace function fans.fn_public_admin_dash_upcoming(p_today date, p_days integer)
returns table (event_id bigint, kind text, site_name text, title text, on_date date, years integer)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(lower(e.object_category), 'event')::text, coalesce(btrim(s.site_name), 'General')::text,
           t.title::text, x.on_date,
           case when lower(e.object_category) = 'historical'
                then (extract(year from x.on_date) - extract(year from e.event_date_start))::integer end
    from public.tevent e
    left join public.tsite s on s.site_id = e.site_id
    cross join lateral (
        select case
            when lower(e.object_category) = 'historical' then (
                select a from (
                    select make_date(y, extract(month from e.event_date_start)::int,
                                     least(extract(day from e.event_date_start)::int,
                                           extract(day from (make_date(y, extract(month from e.event_date_start)::int, 1)
                                                             + interval '1 month - 1 day'))::int)) as a
                    from unnest(array[extract(year from p_today)::int, extract(year from p_today)::int + 1]) y) c
                where a >= p_today order by a limit 1)
            else e.event_date_start::date end as on_date) x
    left join lateral (
        select l.el_title as title from public.tevent_localized l
        where l.event_id = e.event_id and nullif(btrim(l.el_title), '') is not null
        order by (l.el_lang = 'en') desc, coalesce(l.is_original_version, false) desc, l.el_id limit 1) t on true
    where e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
      and e.event_date_start is not null
      and x.on_date between p_today and p_today + greatest(p_days, 0)
    order by x.on_date, e.event_id;
$$;

-- Active businesses whose free trial ends within p_days days and that have not paid past it.
create or replace function fans.fn_public_admin_dash_trials(p_now timestamptz, p_days integer)
returns table (store_id bigint, name text, city text, owner_email text, trial_ends_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select st.store_id, st.name, st.city, m.email, st.trial_ends_at
    from fans.store st
    join fans.member m on m.member_id = st.member_id
    where st.status = 'active'
      and st.trial_ends_at >= p_now and st.trial_ends_at < p_now + make_interval(days => greatest(p_days, 0))
      and (st.paid_until is null or st.paid_until <= st.trial_ends_at)
    order by st.trial_ends_at, st.store_id;
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_admin\_dash\_%' or p.proname = 'fn_public_article_view_add')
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

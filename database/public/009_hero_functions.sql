-- What the home page hero shows today: articles and events whose hero dates fall on today's month and day.
-- Run before deploying the site version that uses it. Safe to run twice. Undo: 009_hero_functions.down.sql.
--
-- hero_date to hero_date_end is the period; an empty hero_date_end means one day. Articles and historical events come
-- back every year (the year of hero_date doesn't matter). Other events (a show, a party) show in their own year only,
-- so last year's show never looks like a new one.

begin;

-- tnews has this column already; tevent did not.
alter table public.tnews add column if not exists hero_date_end date;
alter table public.tevent add column if not exists hero_date_end date;

-- Is p_today inside the period, in any year? A period can run over New Year; 29 February falls on the 28th in other years.
create or replace function public.fn_public_hero_in_season(p_from date, p_to date, p_today date)
returns boolean language sql immutable set search_path = '' as $$
    select coalesce(bool_or(p_today between s.d and s.d + greatest(coalesce(p_to, p_from) - p_from, 0)), false)
    from (select (p_from + make_interval(years => extract(year from p_today)::integer - extract(year from p_from)::integer - back))::date as d
          from generate_series(0, 1) back) s
$$;

-- Today's events and articles in one list, in p_lang (else the original). source is 'event' or 'news'; the columns that only
-- one of them has are null for the other. A historical event without a hero date shows on its own day.
create or replace function public.fn_public_hero_list(p_lang text, p_today date)
returns table (source text, item_id bigint, site_id smallint, media text, media_content text,
               lang text, title text, summary text, english_title text,
               date_start timestamp, date_end timestamp, kind text,
               published_at timestamptz, subcategory_id integer, is_breaking boolean)
language sql stable security definer set search_path = '' as $$
    select 'event'::text, e.event_id::bigint, e.site_id::smallint, e.event_media::text, e.event_media_content::text,
           t.el_lang::text, t.el_title::text, t.el_short_description::text, en.el_title::text,
           e.event_date_start::timestamp, e.event_date_end::timestamp, coalesce(lower(e.object_category), 'event')::text,
           null::timestamptz, null::integer, coalesce(e.event_is_breaking, false)
    from public.tevent e
    join lateral (
        select x.el_lang, x.el_title, x.el_short_description
        from public.tevent_localized x
        where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
        order by (x.el_lang = p_lang) desc nulls last, coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id
        limit 1) t on true
    left join lateral (
        select x.el_title from public.tevent_localized x
        where x.event_id = e.event_id and x.el_lang = 'en' order by x.el_id limit 1) en on true
    where e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
      and e.event_date_start is not null
      and case when lower(e.object_category) = 'historical'
               then public.fn_public_hero_in_season(coalesce(e.hero_date, e.event_date_start::date),
                                                    case when e.hero_date is not null then e.hero_date_end end, p_today)
               else p_today between e.hero_date and greatest(e.hero_date_end, e.hero_date) end
    union all
    select 'news'::text, n.news_id::bigint, n.site_id::smallint, n.news_media::text, n.news_media_content::text,
           t.nl_lang::text, t.nl_title::text, t.nl_short_description::text, en.nl_title::text,
           null::timestamp, null::timestamp, null::text,
           n.published_at, coalesce(n.article_subcategory_id, 0)::integer, coalesce(n.news_is_breaking, false)
    from public.tnews n
    join lateral (
        select x.nl_lang, x.nl_title, x.nl_short_description
        from public.tnews_localized x
        where x.news_id = n.news_id
        order by (x.nl_lang = p_lang) desc nulls last, coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) t on true
    left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
    where n.news_status = 'published' and n.review_status = 'published'
      and n.hero_date is not null
      and public.fn_public_hero_in_season(n.hero_date, n.hero_date_end, p_today)
    order by 1, 2
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public'
          and p.proname in ('fn_public_hero_in_season', 'fn_public_hero_list')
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

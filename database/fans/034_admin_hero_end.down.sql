-- Rollback of 034_admin_hero_end.sql: the editors' functions as they were. Deploy the site's previous version first.
-- The dates already saved in hero_date_end stay.
begin;
drop function if exists fans.fn_public_admin_article_save(uuid, bigint, integer, integer, text, text, text, text, boolean, text, date, date, boolean, text, boolean, timestamptz);
drop function if exists fans.fn_public_admin_event_save(uuid, bigint, integer, text, integer, date, date, date, date, text, text, text, text, text, text, text, text, text, text, boolean, text, text, boolean, timestamptz);
drop function if exists fans.fn_public_admin_article_item(bigint, text);
drop function if exists fans.fn_public_admin_event_item(bigint, text);

create or replace function fans.fn_public_admin_article_item(p_news_id bigint, p_lang text)
returns table (news_id bigint, site_id integer, subcategory_id integer, news_status text, review_status text,
               media_path text, hero_date date, is_breaking boolean, author_name text, created_at timestamptz,
               published_at timestamptz, lang text, title text, summary text, body text, original_lang text, langs text[])
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::integer, n.article_subcategory_id::integer, n.news_status::text,
           n.review_status::text, case when n.news_media = 'i' then n.news_media_content end::text, n.hero_date,
           coalesce(n.news_is_breaking, false), nullif(btrim(p.display_name), '')::text, n.created_at, n.published_at,
           l.nl_lang::text, l.nl_title::text, l.nl_short_description::text, l.nl_description::text, o.nl_lang::text,
           (select coalesce(array_agg(distinct x.nl_lang order by x.nl_lang), '{}')::text[]
            from public.tnews_localized x where x.news_id = n.news_id and nullif(btrim(x.nl_title), '') is not null)
    from public.tnews n
    left join public.tprofile p on p.id = n.author_id
    left join lateral (
        select x.nl_lang from public.tnews_localized x where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id limit 1) o on true
    left join lateral (
        select x.* from public.tnews_localized x where x.news_id = n.news_id
        order by (x.nl_lang = p_lang) desc, (x.nl_lang = o.nl_lang) desc, x.nl_id limit 1) l on true
    where n.news_id = p_news_id;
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
           coalesce(nullif(btrim(p.display_name), ''), nullif(btrim(m.display_name), '') || ' (member)', m.email || ' (member)')::text, e.created_at,
           l.el_lang::text, l.el_title::text, l.el_short_description::text, l.el_description::text, l.el_action_text::text,
           o.el_lang::text,
           (select coalesce(array_agg(distinct x.el_lang order by x.el_lang), '{}')::text[]
            from public.tevent_localized x where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null)
    from public.tevent e
    left join public.tprofile p on p.id = e.author_id
    left join fans.member_event me on me.event_id = e.event_id
    left join fans.member m on m.member_id = me.member_id
    left join lateral (
        select x.el_lang from public.tevent_localized x where x.event_id = e.event_id
        order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) o on true
    left join lateral (
        select x.* from public.tevent_localized x where x.event_id = e.event_id
        order by (x.el_lang = p_lang) desc, (x.el_lang = o.el_lang) desc, x.el_id limit 1) l on true
    where e.event_id = p_event_id;
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_admin_article_item', 'fn_public_admin_article_save',
            'fn_public_admin_event_item', 'fn_public_admin_event_save')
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

-- Admin portal: the Articles list (/admin/articles). Read-only: lists the articles of public.tnews with their
-- state, culture, category, author and translations, for admins who manage News.
-- Requires 012_admin.sql. Additive only: two new functions in the "fans" schema; reads public tables, writes nothing.
-- Rollback: database/fans/013_admin_articles.down.sql

begin;

-- One word for an article's state, from its two status columns (the public site shows only 'live').
create or replace function fans.fn_public_admin_article_state(p_news_status text, p_review_status text)
returns text language sql immutable set search_path = '' as $$
    select case
        when p_review_status = 'deleted' then 'removed'
        when p_news_status = 'published' and p_review_status = 'published' then 'live'
        when p_review_status = 'pending' then 'pending'
        else 'offline'
    end;
$$;

-- A page of articles, newest first. '' / 0 / null mean "no filter". p_pattern is an ILIKE pattern on any title.
create or replace function fans.fn_public_admin_article_list(p_state text, p_site_id integer, p_subcategory_id integer,
    p_lang text, p_pattern text, p_from timestamptz, p_to timestamptz, p_author text, p_limit integer, p_offset integer)
returns table (news_id bigint, site_id integer, site_name text, title text, original_lang text, langs text[],
               subcategory_id integer, subcategory_title text, category_title text, author_name text,
               state text, created_at timestamptz, published_at timestamptz, total bigint)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::integer, coalesce(btrim(s.site_name), 'General')::text,
           o.nl_title::text, o.nl_lang::text, t.langs,
           n.article_subcategory_id::integer, btrim(sc.articlesubcategory_name)::text, btrim(c.articlecategory_name)::text,
           nullif(btrim(p.display_name), '')::text,
           fans.fn_public_admin_article_state(n.news_status, n.review_status),
           n.created_at, n.published_at,
           count(*) over ()
    from public.tnews n
    left join public.tsite s on s.site_id = n.site_id
    left join public.tarticlesubcategory sc on sc.articlesubcategory_id = n.article_subcategory_id
    left join public.tarticlecategory c on c.articlecategory_id = sc.articlecategory_id
    left join public.tprofile p on p.id = n.author_id
    left join lateral (
        select x.nl_lang, x.nl_title from public.tnews_localized x
        where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) o on true
    left join lateral (
        select coalesce(array_agg(distinct x.nl_lang order by x.nl_lang), '{}')::text[] as langs
        from public.tnews_localized x where x.news_id = n.news_id and nullif(btrim(x.nl_title), '') is not null) t on true
    where (coalesce(p_state, '') = '' or fans.fn_public_admin_article_state(n.news_status, n.review_status) = p_state)
      and (coalesce(p_site_id, -1) < 0 or n.site_id = p_site_id)
      and (coalesce(p_subcategory_id, 0) = 0 or n.article_subcategory_id = p_subcategory_id)
      and (coalesce(p_lang, '') = '' or o.nl_lang = p_lang)
      and (coalesce(p_pattern, '') = '' or exists (
            select from public.tnews_localized x where x.news_id = n.news_id and x.nl_title ilike p_pattern))
      and (p_from is null or n.created_at >= p_from)
      and (p_to is null or n.created_at < p_to)
      and (coalesce(p_author, '') = '' or p.display_name ilike p_author)
    order by n.created_at desc nulls last, n.news_id desc
    limit p_limit offset p_offset
$$;

-- How many articles are in each state.
create or replace function fans.fn_public_admin_article_counts()
returns table (state text, article_count bigint)
language sql stable security definer set search_path = '' as $$
    select fans.fn_public_admin_article_state(n.news_status, n.review_status), count(*)
    from public.tnews n group by 1;
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_admin\_article\_%'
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

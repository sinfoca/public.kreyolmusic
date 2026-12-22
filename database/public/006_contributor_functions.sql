-- Contributors (/{lang}/contributors): the writers, DJs, podcasters and musicians who publish on
-- Kreyol Music. A contributor is a tprofile whose role is 'contributor' or 'admin' and that has a
-- display name, as on the live site. Only public profile fields are returned. Read-only.
-- Safe to run more than once.

-- Every contributor with their published-article count, by name.
create or replace function public.fn_public_contributor_list()
returns table (profile_id uuid, display_name text, avatar_url text, bio text, categories text[], article_count bigint)
language sql stable security definer set search_path = '' as $$
    select p.id, btrim(p.display_name)::text, nullif(btrim(p.avatar_url), '')::text, nullif(btrim(p.bio), '')::text,
           coalesce(p.category, '{}')::text[],
           (select count(*) from public.tnews n
            where n.author_id = p.id and n.news_status = 'published' and n.review_status = 'published')
    from public.tprofile p
    where p.role in ('contributor', 'admin') and nullif(btrim(p.display_name), '') is not null
    order by lower(btrim(p.display_name)), p.id
$$;

-- One contributor (same columns), or no row.
create or replace function public.fn_public_contributor_item(p_profile_id uuid)
returns table (profile_id uuid, display_name text, avatar_url text, bio text, categories text[], article_count bigint)
language sql stable security definer set search_path = '' as $$
    select c.* from public.fn_public_contributor_list() c where c.profile_id = p_profile_id
$$;

-- A page of one contributor's published articles, newest first (same columns as fn_public_news_page).
create or replace function public.fn_public_contributor_news_page(p_profile_id uuid, p_lang text,
    p_limit integer, p_offset integer)
returns table (news_id bigint, site_id smallint, news_media text, news_media_content text, published_at timestamptz,
               lang text, title text, summary text, english_title text, total bigint)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::smallint, n.news_media::text, n.news_media_content::text, n.published_at,
           coalesce(l.nl_lang, o.nl_lang)::text, coalesce(l.nl_title, o.nl_title)::text,
           coalesce(l.nl_short_description, o.nl_short_description)::text,
           en.nl_title::text,
           count(*) over ()
    from public.tnews n
    left join public.tnews_localized l on l.news_id = n.news_id and l.nl_lang = p_lang
    left join lateral (
        select x.nl_lang, x.nl_title, x.nl_short_description
        from public.tnews_localized x
        where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) o on true
    left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
    where n.author_id = p_profile_id
      and n.news_status = 'published' and n.review_status = 'published'
      and coalesce(l.nl_title, o.nl_title) is not null
    order by n.published_at desc nulls last, n.news_id desc
    limit p_limit offset p_offset
$$;

-- The author of a published article when that author is a listed contributor, so the article can
-- link to the profile. No row otherwise.
create or replace function public.fn_public_news_contributor(p_news_id bigint)
returns table (profile_id uuid, display_name text)
language sql stable security definer set search_path = '' as $$
    select c.profile_id, c.display_name
    from public.tnews n
    join public.fn_public_contributor_list() c on c.profile_id = n.author_id
    where n.news_id = p_news_id and n.news_status = 'published' and n.review_status = 'published'
$$;

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname in ('fn_public_contributor_list', 'fn_public_contributor_item',
            'fn_public_contributor_news_page', 'fn_public_news_contributor')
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

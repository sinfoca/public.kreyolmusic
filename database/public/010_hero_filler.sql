-- Stories that fill the home page hero on quiet days: published articles without a hero_date, newest first. An article dated
-- for another day waits for its day (fn_public_hero_list, 009).
-- Run before deploying the site version that uses it. Safe to run twice. Undo: 010_hero_filler.down.sql.

begin;

create or replace function public.fn_public_hero_filler(p_lang text, p_limit integer)
returns table (item_id bigint, site_id smallint, media text, media_content text,
               lang text, title text, summary text, english_title text, published_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::smallint, n.news_media::text, n.news_media_content::text,
           t.nl_lang::text, t.nl_title::text, t.nl_short_description::text, en.nl_title::text, n.published_at
    from public.tnews n
    join lateral (
        select x.nl_lang, x.nl_title, x.nl_short_description
        from public.tnews_localized x
        where x.news_id = n.news_id
        order by (x.nl_lang = p_lang) desc nulls last, coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) t on true
    left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
    where n.news_status = 'published' and n.review_status = 'published' and n.hero_date is null
    order by n.published_at desc nulls last, n.news_id desc
    limit greatest(p_limit, 0)
$$;

revoke all on function public.fn_public_hero_filler(text, integer) from public;
do $$
begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on function public.fn_public_hero_filler(text, integer) from anon, authenticated;
    end if;
    if exists (select from pg_roles where rolname = 'kreyol_web') then
        grant execute on function public.fn_public_hero_filler(text, integer) to kreyol_web;
    end if;
end $$;

commit;

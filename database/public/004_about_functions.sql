-- About page (/{lang}/about). Read-only. Safe to run more than once.

-- The team: active artists linked to an active staff role (ar_is_staff), one row each, in role order.
-- role_title is in p_lang when translated.
create or replace function public.fn_public_team_list(p_lang text)
returns table (artist_id integer, artist_name text, image_url text, role_title text)
language sql stable security definer set search_path = '' as $$
    select t.artist_id, t.artist_name, t.image_url, t.role_title
    from (
        select distinct on (a.artist_id)
               a.artist_id::integer as artist_id, btrim(a.artist_name)::text as artist_name,
               nullif(btrim(a.artist_img_url), '')::text as image_url,
               btrim(coalesce(rl.arl_title, r.ar_title))::text as role_title,
               r.ar_order as role_order
        from public.tartist a
        join public.tartistrolelink l on l.artist_id = a.artist_id and l.arlink_status = 'active'
        join public.tartistrole r on r.ar_id = l.ar_id and r.ar_status = 'active' and coalesce(r.ar_is_staff, false)
        left join public.tartistrole_localized rl on rl.ar_id = r.ar_id and rl.arl_lang = p_lang
        where a.artist_status = 'ac' and nullif(btrim(a.artist_name), '') is not null
        order by a.artist_id, coalesce(l.arlink_is_primary, false) desc, r.ar_order, r.ar_id) t
    order by t.role_order, t.artist_id
$$;

-- Of the given artist ids, the ones with a public profile (so the page links only to pages that exist).
create or replace function public.fn_public_artist_link_list(p_artist_ids integer[])
returns table (artist_id integer, artist_name text)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, btrim(a.artist_name)::text
    from public.tartist a
    where a.artist_id = any (p_artist_ids) and public.fn_public_artist_is_public(a.artist_id)
$$;

-- A photo gallery from one subcategory's published articles that have an image, e.g. the live-productions
-- archive (subcategory 31). Title in p_lang, else the original text. Newest first; same day in id order.
create or replace function public.fn_public_news_gallery_list(p_subcategory_id integer, p_lang text, p_limit integer)
returns table (news_id bigint, image_path text, title text, english_title text, total bigint)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, btrim(n.news_media_content)::text,
           btrim(coalesce(l.nl_title, o.nl_title))::text, btrim(en.nl_title)::text,
           count(*) over ()
    from public.tnews n
    left join public.tnews_localized l on l.news_id = n.news_id and l.nl_lang = p_lang
    left join lateral (
        select x.nl_title
        from public.tnews_localized x
        where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) o on true
    left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
    where n.news_status = 'published' and n.review_status = 'published'
      and n.article_subcategory_id = p_subcategory_id
      and n.news_media = 'i' and nullif(btrim(n.news_media_content), '') is not null
      and coalesce(l.nl_title, o.nl_title) is not null
    order by n.published_at::date desc nulls last, n.news_id
    limit p_limit
$$;

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public'
          and p.proname in ('fn_public_team_list', 'fn_public_artist_link_list', 'fn_public_news_gallery_list')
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

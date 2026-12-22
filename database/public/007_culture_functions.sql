-- Cultures overview (/{lang}/cultures): every active culture with its description and a few counts.
-- An overload of fn_public_site_list: called with p_lang it returns the richer rows; the menu still
-- calls fn_public_site_list() with no arguments. Read-only. Safe to run more than once.

-- Active cultures in site_id order. Title and description in p_lang, else English, else any
-- translation, else tsite.site_desc. site_languages is the raw "{'ht','en'}" text; the app parses it.
-- p_today decides which events count as upcoming (still running on or after that day).
create or replace function public.fn_public_site_list(p_lang text, p_today date)
returns table (site_id integer, site_key text, site_name text, site_logo_url text, hero_url text,
               title text, description text, description_lang text, site_languages text,
               article_count bigint, artist_count bigint, upcoming_event_count bigint)
language sql stable security definer set search_path = '' as $$
    select s.site_id::integer, s.site_key::text, btrim(s.site_name)::text, nullif(btrim(s.site_logo_url), '')::text,
           nullif(btrim(s.site_logo_hero_url), '')::text,
           coalesce(nullif(btrim(d.sl_title), ''), btrim(s.site_name))::text,
           coalesce(nullif(btrim(d.sl_description), ''), nullif(btrim(s.site_desc), ''))::text,
           case when nullif(btrim(d.sl_description), '') is not null then d.sl_lang end::text,
           nullif(btrim(s.site_languages), '')::text,
           (select count(*) from public.tnews n
            where n.site_id = s.site_id and n.news_status = 'published' and n.review_status = 'published'),
           (select count(*) from public.tartist a
            where a.site_id = s.site_id and public.fn_public_artist_is_public(a.artist_id)),
           (select count(*) from public.tevent e
            where e.site_id = s.site_id and e.review_status = 'published'
              and lower(e.event_status) in ('ac', 'published') and e.event_date_start is not null
              and coalesce(e.event_date_end, e.event_date_start)::date >= p_today)
    from public.tsite s
    left join lateral (
        select l.sl_lang, l.sl_title, l.sl_description
        from public.tsite_localized l
        where l.site_id = s.site_id and nullif(btrim(l.sl_description), '') is not null
        order by (l.sl_lang = p_lang) desc, (l.sl_lang = 'en') desc, l.sl_id
        limit 1) d on true
    where s.site_status = 'ac'
    order by s.site_id
$$;

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname = 'fn_public_site_list' and p.pronargs = 2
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

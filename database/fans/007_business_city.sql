-- Kreyol Music business directory: filter by city. Requires 006_business.sql. Additive only: two new
-- functions in the "fans" schema; no table changes. Safe to run twice.
-- Rollback: database/fans/007_business_city.down.sql

begin;

-- The cities that have listed businesses in a country (or a culture's businesses there), with how many,
-- for the directory's City menu. Cities are grouped without regard to case or surrounding spaces; the shown
-- spelling is the same on every server (capitalized spellings first, by byte order).
create or replace function fans.fn_public_market_city_list(p_country_code text, p_site_id integer, p_now timestamptz)
returns table (city text, business_count bigint)
language sql stable security definer set search_path = '' as $$
    select (array_agg(btrim(s.city) order by btrim(s.city) collate "C"))[1], count(*)
    from fans.store s
    where s.country_code = p_country_code and coalesce(btrim(s.city), '') <> ''
      and fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
    group by lower(btrim(s.city))
    order by 1;
$$;

-- Listed businesses, newest first, with the total for paging: fn_public_market_business_search plus an
-- optional city (matched without regard to case or surrounding spaces).
create or replace function fans.fn_public_market_business_search_city(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_pattern text, p_now timestamptz,
    p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, count(*) over ()
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
      and (p_category_id is null or s.category_id = p_category_id)
      and (p_subcategory_id is null or s.subcategory_id = p_subcategory_id)
      and (p_country_code is null or s.country_code = p_country_code)
      and (p_city is null or lower(btrim(s.city)) = lower(btrim(p_city)))
      and (coalesce(p_pattern, '') = '' or s.name ilike p_pattern or s.tagline ilike p_pattern
           or s.description ilike p_pattern or s.city ilike p_pattern)
    order by s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_market_city_list', 'fn_public_market_business_search_city')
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

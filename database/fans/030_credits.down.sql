-- Rollback of 030_credits.sql: puts back the directory functions of 004 and 021 and drops everything about credits.
-- LOSES every balance, the credit history and the record of packs sold: export fans.credit_order and fans.credit_entry first.
-- Put back the site version from before 030 first.
begin;
create or replace function fans.fn_public_market_status_set(p_store_id bigint, p_status text, p_moderator_id uuid,
    p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    update fans.store set status = p_status, updated_at = p_now,
        approved_at = case when p_status = 'active' then coalesce(approved_at, p_now) else approved_at end,
        approved_by = case when p_status = 'active' and approved_at is null then p_moderator_id else approved_by end,
        trial_ends_at = case when p_status = 'active' then coalesce(trial_ends_at, p_now + interval '6 months') else trial_ends_at end
    where store_id = p_store_id;
    get diagnostics n = row_count;
    return n = 1;
end $$;

create or replace function fans.fn_public_market_business_search_way(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_now timestamptz,
    p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint,
    ways text[], main_way text, visit_mode text, worldwide boolean, serves text[], main_link text, hours text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, count(*) over (),
           s.ways, s.main_way, s.visit_mode, s.worldwide, s.serves, fans.fn_public_market_main_link(s), s.hours
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
      and (p_category_id is null or s.category_id = p_category_id)
      and (p_subcategory_id is null or s.subcategory_id = p_subcategory_id)
      and fans.fn_public_market_sells_in(s, p_country_code)
      and (p_city is null or (lower(btrim(s.city)) = lower(btrim(p_city)) and s.country_code = p_country_code))
      and (p_way is null or p_way = any (s.ways))
      and (coalesce(p_pattern, '') = '' or s.name ilike p_pattern or s.tagline ilike p_pattern
           or s.description ilike p_pattern or s.city ilike p_pattern)
    order by s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

create or replace function fans.fn_public_market_business_map_way(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_now timestamptz)
returns table (store_id bigint, name text, category_id integer, subcategory_id integer, country_code text,
    city text, latitude double precision, longitude double precision)
language sql stable security definer set search_path = '' as $$
    select m.* from fans.fn_public_market_business_map(p_site_id, p_category_id, p_subcategory_id, p_country_code,
        p_city, p_pattern, p_now) m
    join fans.store s on s.store_id = m.store_id
    where p_way is null or p_way = any (s.ways)
    order by s.approved_at desc, s.store_id desc;
$$;

do $$
declare f record;
begin
    for f in select p.oid::regprocedure as sig from pg_proc p join pg_namespace n on n.oid = p.pronamespace
             where n.nspname = 'fans' and (p.proname like 'credit\_%' or p.proname like 'fn\_public\_credit\_%')
    loop execute format('drop function %s cascade', f.sig); end loop;
end $$;
drop table if exists fans.credit_promotion, fans.credit_plan, fans.credit_entry, fans.credit_order, fans.credit_account,
    fans.credit_pack, fans.credit_service, fans.credit_setting;
commit;

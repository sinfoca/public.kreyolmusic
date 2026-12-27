-- Kreyol Music business directory: map pins. Requires 007_business_city.sql. Additive only: two nullable
-- columns on fans.store and three new functions in the "fans" schema. Safe to run twice.
-- Rollback: database/fans/008_business_map.down.sql

begin;

alter table fans.store add column if not exists latitude double precision;
alter table fans.store add column if not exists longitude double precision;
do $$
begin
    if not exists (select from pg_constraint where conname = 'store_location_range') then
        alter table fans.store add constraint store_location_range check (
            (latitude is null and longitude is null)
            or (latitude between -90 and 90 and longitude between -180 and 180));
    end if;
end $$;

-- A business's pin, for its owner's edit page (null when it has none).
create or replace function fans.fn_public_market_business_location(p_store_id bigint)
returns table (latitude double precision, longitude double precision)
language sql stable security definer set search_path = '' as $$
    select s.latitude, s.longitude from fans.store s
    where s.store_id = p_store_id and s.latitude is not null;
$$;

-- Sets (or, with nulls, clears) the pin of a business the member owns. False when it isn't theirs.
create or replace function fans.fn_public_market_business_set_location(p_store_id bigint, p_member_id uuid,
    p_latitude double precision, p_longitude double precision)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if (p_latitude is null) <> (p_longitude is null) then return false; end if;
    update fans.store s set latitude = p_latitude, longitude = p_longitude
    where s.store_id = p_store_id and s.member_id = p_member_id;
    return found;
end $$;

-- Listed businesses that have a pin, with the same filters as fn_public_market_business_search_city,
-- for the directory's map (at most 2000, newest first).
create or replace function fans.fn_public_market_business_map(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_pattern text, p_now timestamptz)
returns table (store_id bigint, name text, category_id integer, subcategory_id integer, country_code text,
    city text, latitude double precision, longitude double precision)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.name, s.category_id, s.subcategory_id, s.country_code, s.city, s.latitude, s.longitude
    from fans.store s
    where s.latitude is not null
      and fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
      and (p_category_id is null or s.category_id = p_category_id)
      and (p_subcategory_id is null or s.subcategory_id = p_subcategory_id)
      and (p_country_code is null or s.country_code = p_country_code)
      and (p_city is null or lower(btrim(s.city)) = lower(btrim(p_city)))
      and (coalesce(p_pattern, '') = '' or s.name ilike p_pattern or s.tagline ilike p_pattern
           or s.description ilike p_pattern or s.city ilike p_pattern)
    order by s.approved_at desc, s.store_id desc
    limit 2000;
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_market_business_location',
            'fn_public_market_business_set_location', 'fn_public_market_business_map')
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

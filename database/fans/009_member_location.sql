-- Kreyol Music fan profile: where a fan lives and their time zone. Requires 003_functions.sql. Additive only:
-- four nullable columns on fans.member and two new functions in the "fans" schema. Safe to run twice.
-- Rollback: database/fans/009_member_location.down.sql

begin;

alter table fans.member add column if not exists country_code text;
alter table fans.member add column if not exists region text;
alter table fans.member add column if not exists city text;
alter table fans.member add column if not exists time_zone text;
do $$
begin
    if not exists (select from pg_constraint where conname = 'member_location_fields') then
        alter table fans.member add constraint member_location_fields check (
            (country_code is null or country_code ~ '^[A-Z]{2}$')
            and (region is null or length(region) between 1 and 80)
            and (city is null or length(city) between 1 and 80)
            and (time_zone is null or length(time_zone) between 3 and 64));
    end if;
end $$;

-- The fan's country, state or province, city and time zone (nulls when not given).
create or replace function fans.fn_public_fan_member_location(p_member_id uuid)
returns table (country_code text, region text, city text, time_zone text)
language sql stable security definer set search_path = '' as $$
    select m.country_code, m.region, m.city, m.time_zone from fans.member m where m.member_id = p_member_id;
$$;

create or replace function fans.fn_public_fan_member_location_save(p_member_id uuid, p_country_code text,
    p_region text, p_city text, p_time_zone text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.member
    set country_code = p_country_code, region = p_region, city = p_city, time_zone = p_time_zone, updated_at = p_now
    where member_id = p_member_id;
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_fan_member_location', 'fn_public_fan_member_location_save')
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

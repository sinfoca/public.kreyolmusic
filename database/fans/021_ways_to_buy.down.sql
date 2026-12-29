-- Rollback of 021_ways_to_buy.sql: puts back the free period rule, drops the ways-to-buy functions and columns
-- (what businesses entered there is lost). Deploy the site's previous version first.
begin;
create or replace function fans.fn_public_market_is_listed(p_status text, p_trial_ends_at timestamptz,
    p_paid_until timestamptz, p_now timestamptz)
returns boolean language sql immutable security definer set search_path = '' as $$
    select p_status = 'active' and p_now < greatest(coalesce(p_trial_ends_at, '-infinity'), coalesce(p_paid_until, '-infinity'));
$$;
drop function if exists fans.fn_public_market_business_set_pin(bigint, uuid, double precision, double precision, boolean);
drop function if exists fans.fn_public_market_business_open(bigint, text, text, timestamptz);
drop function if exists fans.fn_public_market_business_save_ways(bigint, uuid, integer, integer, integer, text, text, text,
    text, text, text, text, text, text, text, text, text, text, bytea, text, boolean, text[], text, text, boolean, text[],
    text, text, text, text, text, text, text, text, timestamptz);
drop function if exists fans.fn_public_market_business_mine_detail(uuid, timestamptz);
drop function if exists fans.fn_public_market_business_detail(bigint, timestamptz);
drop function if exists fans.fn_public_market_business_map_way(integer, integer, integer, text, text, text, text, timestamptz);
drop function if exists fans.fn_public_market_business_search_way(integer, integer, integer, text, text, text, text, timestamptz, integer, integer);
drop function if exists fans.fn_public_market_main_link(fans.store);
drop function if exists fans.fn_public_market_sells_in(fans.store, text);
alter table fans.store
    drop constraint if exists store_ways,
    drop constraint if exists store_way_links,
    drop constraint if exists store_hours,
    drop column if exists hours, drop column if exists pin_placed,
    drop column if exists ways, drop column if exists main_way, drop column if exists visit_mode,
    drop column if exists worldwide, drop column if exists serves, drop column if exists app_store_url,
    drop column if exists google_play_url, drop column if exists delivery_url, drop column if exists delivery_url2,
    drop column if exists remote_url, drop column if exists instagram_url, drop column if exists facebook_url;
commit;

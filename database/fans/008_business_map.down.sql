-- Rollback of 008_business_map.sql. Drops the pins.
begin;
drop function if exists fans.fn_public_market_business_location(bigint);
drop function if exists fans.fn_public_market_business_set_location(bigint, uuid, double precision, double precision);
drop function if exists fans.fn_public_market_business_map(integer, integer, integer, text, text, text, timestamptz);
alter table fans.store drop constraint if exists store_location_range;
alter table fans.store drop column if exists latitude;
alter table fans.store drop column if exists longitude;
commit;

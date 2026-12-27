-- Rollback of 007_business_city.sql.
begin;
drop function if exists fans.fn_public_market_city_list(text, integer, timestamptz);
drop function if exists fans.fn_public_market_business_search_city(integer, integer, integer, text, text, text, timestamptz, integer, integer);
commit;

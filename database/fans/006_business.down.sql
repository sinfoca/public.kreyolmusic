-- Rollback of 006_business.sql. Removes the business functions, columns, tables and photos; the stores stay
-- (as they were in 004_market.sql), but their category, location and contact details are lost.
-- Run only when no store lacks a website (shop_url), or set one first: 004 requires it.
begin;
drop function if exists fans.fn_public_market_category_list();
drop function if exists fans.fn_public_market_subcategory_list();
drop function if exists fans.fn_public_market_price(integer, text);
drop function if exists fans.fn_public_market_business_search(integer, integer, integer, text, text, timestamptz, integer, integer);
drop function if exists fans.fn_public_market_business_featured(integer, timestamptz);
drop function if exists fans.fn_public_market_business_mine(uuid, timestamptz);
drop function if exists fans.fn_public_market_business_item(bigint, timestamptz);
drop function if exists fans.fn_public_market_business_save(bigint, uuid, integer, integer, integer, text, text, text,
    text, text, text, text, text, text, text, text, text, text, bytea, text, boolean, timestamptz);
drop function if exists fans.fn_public_market_business_go(bigint, text, text, timestamptz);
drop function if exists fans.fn_public_market_business_moderation_list(text, timestamptz, integer);
drop function if exists fans.fn_public_market_photo_list(bigint);
drop function if exists fans.fn_public_market_photo_image(bigint, uuid, boolean, timestamptz);
drop function if exists fans.fn_public_market_photo_add(bigint, uuid, bytea, text, timestamptz);
drop function if exists fans.fn_public_market_photo_delete(bigint, uuid);
drop table if exists fans.store_photo;
alter table fans.store_click drop column if exists action;
alter table fans.store drop constraint if exists store_business_fields;
alter table fans.store drop column if exists category_id, drop column if exists subcategory_id,
    drop column if exists country_code, drop column if exists city, drop column if exists address,
    drop column if exists phone, drop column if exists whatsapp, drop column if exists email,
    drop column if exists booking_url, drop column if exists menu_url, drop column if exists video_url;
alter table fans.store alter column shop_url set not null;
drop table if exists fans.business_price;
drop table if exists fans.business_subcategory;
drop table if exists fans.business_category;
commit;

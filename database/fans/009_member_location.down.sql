-- Rollback of 009_member_location.sql. Drops what fans entered.
begin;
drop function if exists fans.fn_public_fan_member_location(uuid);
drop function if exists fans.fn_public_fan_member_location_save(uuid, text, text, text, text, timestamptz);
alter table fans.member drop constraint if exists member_location_fields;
alter table fans.member drop column if exists country_code;
alter table fans.member drop column if exists region;
alter table fans.member drop column if exists city;
alter table fans.member drop column if exists time_zone;
commit;

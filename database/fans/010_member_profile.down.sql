-- Rollback of 010_member_profile.sql. Drops profile photos and favourite genres.
begin;
drop function if exists fans.fn_public_fan_member_export(uuid);
drop function if exists fans.fn_public_fan_member_delete(uuid);
drop function if exists fans.fn_public_fan_member_avatar(uuid);
drop function if exists fans.fn_public_fan_member_photo_save(uuid, bytea, text, timestamptz);
drop function if exists fans.fn_public_fan_member_genres(uuid);
drop function if exists fans.fn_public_fan_member_genres_save(uuid, text[], timestamptz);
drop table if exists fans.member_photo;
alter table fans.member drop constraint if exists member_genres_size;
alter table fans.member drop column if exists genres;
commit;

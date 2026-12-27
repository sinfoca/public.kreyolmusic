-- Rollback of 019_admin_profile.sql: drops its functions. Profiles are left as they are.
begin;
drop function if exists fans.fn_public_admin_profile_save(uuid, text, text, text, integer, boolean, boolean, text, timestamptz);
drop function if exists fans.fn_public_admin_profile_item(uuid);
commit;

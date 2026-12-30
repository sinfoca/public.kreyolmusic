-- Rollback of 028_admin_moderators.sql: removes its functions. Moderators keep their role.
-- Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_admin_moderator_list(uuid);
drop function if exists fans.fn_public_admin_moderator_search(uuid, text, integer);
drop function if exists fans.fn_public_admin_moderator_set(uuid, uuid, boolean, timestamptz);
commit;

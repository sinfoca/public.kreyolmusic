-- Rollback of 037_admin_security.sql: removes two-factor set-ups, pending invitations and reset links.
-- Admins added by invitation and changed passwords stay. Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_admin_security_item(uuid);
drop function if exists fans.fn_public_admin_security_list();
drop function if exists fans.fn_public_admin_totp_set(uuid, text, bigint, bytea[], boolean, timestamptz);
drop function if exists fans.fn_public_admin_totp_use(uuid, bigint);
drop function if exists fans.fn_public_admin_recovery_use(uuid, bytea);
drop function if exists fans.fn_public_admin_totp_reset(uuid, uuid);
drop function if exists fans.fn_public_admin_reset_create(text, bytea, timestamptz, timestamptz, timestamptz, integer);
drop function if exists fans.fn_public_admin_link_item(bytea, timestamptz);
drop function if exists fans.fn_public_admin_password_reset(bytea, text, timestamptz);
drop function if exists fans.fn_public_admin_invite_create(uuid, text, text, text[], boolean, bytea, timestamptz, timestamptz);
drop function if exists fans.fn_public_admin_invite_list();
drop function if exists fans.fn_public_admin_invite_cancel(uuid, bigint);
drop function if exists fans.fn_public_admin_invite_accept(bytea, text, text, timestamptz);
drop function if exists fans.fn_public_admin_is_owner(uuid);
drop table if exists fans.admin_link, fans.admin_security;
commit;

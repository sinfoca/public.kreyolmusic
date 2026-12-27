-- Rollback of 010_member_privacy.sql.
begin;
drop function if exists fans.fn_public_fan_member_export(uuid);
drop function if exists fans.fn_public_fan_member_delete(uuid);
commit;

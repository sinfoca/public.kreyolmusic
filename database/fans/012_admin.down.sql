-- Rolls back 012_admin.sql: drops the admin functions and tables (admin access, log and sign-in failures).
begin;
drop function if exists fans.fn_public_admin_item(uuid);
drop function if exists fans.fn_public_admin_list();
drop function if exists fans.fn_public_admin_access_save(uuid, uuid, text[], boolean, timestamptz);
drop function if exists fans.fn_public_admin_can(uuid, text);
drop function if exists fans.fn_public_admin_log_insert(uuid, text, text, text, inet, timestamptz);
drop function if exists fans.fn_public_admin_log_list(integer);
drop function if exists fans.fn_public_admin_failures_count(text, timestamptz);
drop function if exists fans.fn_public_admin_failure_insert(text, inet, timestamptz);
drop function if exists fans.fn_public_admin_failures_clear(text);
drop function if exists fans.fn_public_admin_social_status_set(uuid, text, bigint, text, timestamptz);
drop function if exists fans.fn_public_admin_business_status_set(uuid, bigint, text, timestamptz);
drop table if exists fans.admin_login_failure;
drop table if exists fans.admin_log;
drop table if exists fans.admin_access;
commit;

-- Rollback of 035_short_links.sql: removes every QR code's short link and its scans, so printed codes stop working.
-- Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_admin_short_link_delete(uuid, text);
drop function if exists fans.fn_public_admin_short_link_save(uuid, text, boolean, text, bigint, text, text, text, timestamptz);
drop function if exists fans.fn_public_admin_short_link_days(uuid, text, date);
drop function if exists fans.fn_public_admin_short_link_list(uuid, text, timestamptz);
drop function if exists fans.fn_public_short_link_open(text, boolean, timestamptz);
drop table if exists fans.short_link_day;
drop table if exists fans.short_link;
commit;

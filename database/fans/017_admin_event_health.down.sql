-- Rolls back 017_admin_event_health.sql: drops the new functions (the 016 event list was kept).
begin;
drop function if exists fans.fn_public_admin_event_offline_stale(uuid, date);
drop function if exists fans.fn_public_admin_event_by_culture(date, integer);
drop function if exists fans.fn_public_admin_event_health(date);
drop function if exists fans.fn_public_admin_event_list(text, integer, text, text, date, date, text, date, integer, integer);

drop function if exists fans.fn_public_admin_event_flag(text, text, text, text, timestamp, timestamp, text, text, date);
commit;

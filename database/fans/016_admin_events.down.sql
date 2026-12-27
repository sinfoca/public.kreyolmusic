-- Rolls back 016_admin_events.sql. Events saved meanwhile stay in public.tevent.
begin;
drop function if exists fans.fn_public_admin_event_save(uuid, bigint, integer, text, integer, date, date, date, text, text,
    text, text, text, text, text, text, text, text, boolean, text, text, boolean, timestamptz);
drop function if exists fans.fn_public_admin_event_item(bigint, text);
drop function if exists fans.fn_public_admin_show_options();
drop function if exists fans.fn_public_admin_event_counts();
drop function if exists fans.fn_public_admin_event_list(text, integer, text, text, date, date, integer, integer);
drop function if exists fans.fn_public_admin_event_state(text, text);
commit;
